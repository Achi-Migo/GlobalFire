using System;
using System.Collections.Generic;
using UnityEngine;

namespace GlobalFire.Net
{
    // -gfmovetest only. Simulation, Fusion RPCs and Transform writes share Unity's main thread.
    internal sealed class MoveProbe
    {
        const int Count = NetRpcSelfTest.MoveCommands;
        const float Offset = 24f, Threshold = 0.1f;
        readonly int[] _ids = new int[Count];
        readonly Vector2[] _positions = new Vector2[Count];
        float _elapsed;
        int _applied, _applyTick, _snapshotTick, _frames;
        bool _failed, _started, _done;
        float _initial, _last;
        Vector3 _target;

        public void Spawn(GameWorld world)
        {
            // Open field, no navigation grid: MoveStep uses its straight-line path.
            for (int side = 0; side < 2; side++)
            for (int i = 0; i < Count; i++)
            {
                var pos = new Vector2((i - 4.5f) * 40f, side == 0 ? -160f : 160f);
                var unit = world.Combat.Spawn("rifle", side, pos);
                if (side == 1) _ids[i] = unit.Id;
            }
        }

        public void RecordApplied(int tick, int applied, int rejected, int late)
        {
            _failed |= rejected != 0 || late != 0 || (_applied > 0 && tick != _applyTick);
            _applied += applied;
            _applyTick = tick;
        }

        static Vector3 Visual(Vector2 p) => new Vector3(p.x, 0.5f, p.y);

        public void Update(GameWorld world, CommandRelay relay, Dictionary<int, Transform> visuals, Action pump)
        {
            _elapsed += Time.unscaledDeltaTime;
            while (_elapsed >= world.Clock.FixedStep)
            {
                _elapsed -= world.Clock.FixedStep;
                pump();
                // World.Step would auto-acquire enemies and issue rally orders even for human players.
                foreach (var u in world.Combat.Units)
                    if (u.HasMoveOrder && world.MoveStep(u, u.MoveTarget, 0.01f)) u.HasMoveOrder = false;
                world.Clock.Advance();
                if (relay.IsHost && world.Tick % 10 == 0)
                {
                    // Client sees its own squad only; never include the opposing formation.
                    for (int i = 0; i < Count; i++)
                    {
                        var unit = world.Combat.FindById(_ids[i]);
                        if (unit != null) _positions[i] = unit.Position;
                    }
                    relay.RpcMovePositions(world.Tick, _ids, _positions);
                    Debug.Log($"MOVE_SNAPSHOT tick={world.Tick} count={Count} owner=1 y0={_positions[0].y:F3}");
                }
            }

            if (relay.IsHost)
            {
                foreach (var u in world.Combat.Units)
                    if (!u.IsDead && visuals.TryGetValue(u.Id, out var t) && t != null)
                        t.position = Visual(u.Position);
                return;
            }
            if (relay.PositionTick == 0) return;
            var alpha = Mathf.Min(0.4f, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));
            for (int i = 0; i < Count; i++)
            {
                if (relay.PositionIds[i] != _ids[i]) { _failed = true; return; }
                if (!visuals.TryGetValue(_ids[i], out var t) || t == null) { _failed = true; continue; }
                var target = Visual(relay.Positions[i]);
                if (i == 0 && !_done)
                {
                    if (!_started && !_failed && _applied == Count && relay.PositionTick > _applyTick && target.z < 160f)
                    {
                        // Hold this actual post-movement snapshot until the measurement ends.
                        _target = target;
                        _snapshotTick = relay.PositionTick;
                        t.position += Vector3.right * Offset;
                        _initial = _last = Vector3.Distance(t.position, _target);
                        _started = true;
                        continue; // show the displaced Transform for a whole frame
                    }
                    if (_started) target = _target;
                }
                t.position = Vector3.Lerp(t.position, target, alpha);
                if (i == 0 && _started && !_done) Measure(t);
            }
        }

        void Measure(Transform t)
        {
            float residual = Vector3.Distance(t.position, _target);
            _frames++;
            _failed |= !(residual < _last);
            _last = residual;
            if (!_failed && residual > Threshold && _frames < 600) return;
            _done = true;
            Debug.Log(FormattableString.Invariant($"MOVE_PROBE offset={_initial:F4} residual={residual:F4} frames={_frames} unit={_ids[0]} tick={_snapshotTick} threshold=0.1 units=world layer=Transform injectedX={Offset}"));
            if (!_failed && _initial >= Offset && _frames >= 3 && residual <= Threshold)
                Debug.Log("MOVE_PROBE PASS");
            else Debug.LogError("MOVE_PROBE FAIL");
        }
    }
}
