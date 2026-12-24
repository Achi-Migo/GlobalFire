using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Presentation;
using GlobalFire.UI;
using GlobalFire.Net;

namespace GlobalFire.Runtime
{
    public partial class GameBootstrap
    {
        // Visual comparison presets for capture Only: 0=baseline, 1=classic HD, 2=perspective 2.5D, 3=cinematic realistic, 4=HD-2D slice (38deg/FOV30).
        public static int CaptureStyle = 0;
        public static bool SliceMode = false;
        public static bool Hd2dMode = true;

        string _scene;
        HudRenderer _hud;
        RtsCamera _cameraRig;
        UnitPool _pool;
        bool _legacy;

        void ConfigureCapture(string[] args)
        {
            CaptureStyle = 0;
            SliceMode = false;
            Hd2dMode = Array.IndexOf(args, "-gfnohd2d") < 0;

            bool explicitStyle = false;
            int styleAt = Array.IndexOf(args, "-gfstyle");
            if (styleAt >= 0 && styleAt + 1 < args.Length && int.TryParse(args[styleAt + 1], out CaptureStyle))
                explicitStyle = true;
            string styleEnv = Environment.GetEnvironmentVariable("GFSTYLE");
            if (!string.IsNullOrEmpty(styleEnv) && int.TryParse(styleEnv, out CaptureStyle))
                explicitStyle = true;

            if (Array.IndexOf(args, "-gfslice") >= 0) SliceMode = true;
            string sliceEnv = Environment.GetEnvironmentVariable("GFSLICE");
            if (sliceEnv == "1" || string.Equals(sliceEnv, "true", StringComparison.OrdinalIgnoreCase))
                SliceMode = true;
            else if (sliceEnv == "0" || string.Equals(sliceEnv, "false", StringComparison.OrdinalIgnoreCase))
                SliceMode = false;

            string mapId = Environment.GetEnvironmentVariable("GFMAP");
            int mapAt = Array.IndexOf(args, "-gfmap");
            if (mapAt >= 0 && mapAt + 1 < args.Length) mapId = args[mapAt + 1];
            if (!string.IsNullOrEmpty(mapId))
            {
                var mp = MapWeatherCatalog.GetMap(mapId);
                BattleView.ActiveMapId = mp.MapId;
                BattleView.ActiveWeatherId = mp.DefaultWeatherId;
            }

            string weatherId = Environment.GetEnvironmentVariable("GFWEATHER");
            int weatherAt = Array.IndexOf(args, "-gfweather");
            if (weatherAt >= 0 && weatherAt + 1 < args.Length) weatherId = args[weatherAt + 1];
            if (!string.IsNullOrEmpty(weatherId))
                BattleView.ActiveWeatherId = MapWeatherCatalog.GetWeather(weatherId).Id;

            if (SliceMode || CaptureStyle == 4 || Array.IndexOf(args, "-gfhd2d") >= 0)
                Hd2dMode = true;
            string hd2dEnv = Environment.GetEnvironmentVariable("GFHD2D");
            if (hd2dEnv == "1" || string.Equals(hd2dEnv, "true", StringComparison.OrdinalIgnoreCase))
                Hd2dMode = true;
            else if (hd2dEnv == "0" || string.Equals(hd2dEnv, "false", StringComparison.OrdinalIgnoreCase))
                Hd2dMode = false;

            _legacy = Array.IndexOf(args, "-gflegacy") >= 0 || _moveProbe != null || Application.isBatchMode;
            if (_pool != null)
                _pool.UseHd2dSprites = Hd2dMode && !_legacy;
            int at = Array.IndexOf(args, "-gfvisual");
            if (_netMode != NetMode.None || at < 0 || at + 1 >= args.Length || _legacy) return;
            _scene = args[at+1];
            if (_scene == "slice")
            {
                SliceMode = true;
                Hd2dMode = true;
                if (!explicitStyle) CaptureStyle = 4;
                if (_pool != null) _pool.UseHd2dSprites = true;
            }
            Application.runInBackground = true;
            AutoPlay = _scene == "end";
            bool classic = MapBuilder.ClassicMap(World) != null;
            if (_scene == "perf")
            {
                // Synthetic rendering fixture, never enabled in a normal match.
                for (int i=0;i<40;i++)
                    World.Combat.Spawn(classic ? (i%2==0 ? "ra2_gi" : "ra2_rhino") : (i%2==0 ? "rifle" : "tank"), i/20,
                        new Vector2((i%8-3.5f)*36f, (i/8-2)*40f));
            }
            if (classic && (_scene == "input" || _scene == "production"))
            {
                // Capture-only classic_ra2 fixture: deploy player 0's MCV with the real Deploy rule so the
                // sidebar has a construction yard, then add one more start unit to select / move.
                var spawn = MapBuilder.ClassicMap(World).Spawn(0);
                foreach (var u in World.Combat.Units)
                    if (!u.IsDead && u.OwnerId == 0 && !u.IsBuilding) { World.DeployUnit(0, u.Id); break; }
                if (spawn?.startUnits != null && spawn.startUnits.Length > 0)
                    World.Combat.Spawn(spawn.startUnits[0], 0, spawn.Position + new Vector2(0f, 90f));
            }
            if (classic && _scene == "end")
            {
                // Capture-only classic_ra2 fixture: remove player 1's start units so the real annihilation rule ends the match.
                foreach (var u in World.Combat.Units)
                    if (!u.IsDead && u.OwnerId == 1) u.ApplyDamage(u.Hp + 1f);
            }
            if (classic && _scene == "center") ConfigureVfxProof(); // capture-only, env GFVFXPROOF (VfxProof.cs)
            if (classic && (_scene == "showcase" || (_scene == "center" && Environment.GetEnvironmentVariable("GFARTPROOF") == "1")))
            {
                // Capture-only formal-art proof (docs/art/pipeline.md §6): the "showcase" golden scene, or "center" with GFARTPROOF=1.
                // The six style masters at the map centre — Allies screen-left, Soviets screen-right. Offsets are
                // screen-aligned (x right, y up, metres) and mapped through the active camera projection (works for both presets).
                var proj = CameraProjection.Active;
                Vector2 At(float sx, float sy) => proj.ScreenToGround(new Vector2(sx, sy));
                World.Combat.Spawn("ra2_allied_power_plant", 0, At(-48f, 30f));
                World.Combat.Spawn("ra2_tesla_reactor", 0, At(48f, 30f));
                World.Combat.Spawn("ra2_grizzly", 0, At(-30f, -36f));
                World.Combat.Spawn("ra2_rhino", 0, At(30f, -36f));
                for (int i = 0; i < 3; i++)
                {
                    World.Combat.Spawn("ra2_gi", 0, At(-62f + i * 9f, -72f));
                    World.Combat.Spawn("ra2_conscript", 0, At(44f + i * 9f, -72f));
                }
            }
        }

        IEnumerator VisualRun()
        {
            for(int i=0;i<8;i++) yield return new WaitForEndOfFrame();
            if(_scene=="center" || _scene=="perf" || _scene=="showcase") _cameraRig.Focus(Vector2.zero);
            if(_scene=="slice") _cameraRig.Home();
            if(_scene=="end") while (!BattleView.Frame.IsOver) yield return null;
            bool classicFrame = BattleView.Frame.ClassicConstruction;
            if(_scene=="input" || _scene=="production")
            {
                // classic_ra2: first tab (HudTab.Defense slot) is the classic buildings tab.
                _hud.UguiView.SelectTab(classicFrame ? HudTab.Defense : HudTab.Production);
                yield return null;
                yield return new WaitForEndOfFrame();
            }
            var cam=Camera.main;
            var unit = FindTestUnit(cam);
            if(_scene=="move")
            {
                _player.SelectUnit(unit.Id);
                _player.OrderMove(new Vector2(-85,-720));
            }
            if(_scene=="production")
            {
                var pos=MapBuilder.PlayerSpawn(0);
                if(classicFrame)
                {
                    // classic_ra2: start the first unlocked, affordable building (real ConstructStart rule).
                    string pick=null;
                    foreach(var kv in GlobalFire.Core.DataManager.Instance.Buildings)
                        if(BattleView.Frame.IsClassicUnlocked(kv.Key) && kv.Value.cost>0 && kv.Value.cost<=BattleView.Frame.Resources) { pick=kv.Key; break; }
                    if(pick==null) { Debug.LogError("VISUAL_FAIL no classic building to construct"); yield break; }
                    SubmitIntent(new PlayerCommand{Kind=CommandKind.ConstructStart,StrA=pick});
                }
                else
                    SubmitIntent(new PlayerCommand{Kind=CommandKind.Train,StrA="rifle",X=pos.x,Y=pos.y});
                while(BattleView.Frame.Resources==800) yield return null;
            }
            for(int i=0;i<3;i++) yield return new WaitForEndOfFrame();
            var f=BattleView.Frame;
            var xy=cam.WorldToScreenPoint(new Vector3(unit.Position.x,6,unit.Position.y));
            var train = _hud.TrainRect.center;
            var map = _hud.MapRect.center;
            if(train == Vector2.zero || map==Vector2.zero) { Debug.LogError("VISUAL_FAIL missing layout"); yield break; }
            Trace($"VISUAL_INPUT unitX={Mathf.RoundToInt(xy.x)} unitY={Mathf.RoundToInt(Screen.height-xy.y)} trainX={Mathf.RoundToInt(train.x)} trainY={Mathf.RoundToInt(train.y)} mapX={Mathf.RoundToInt(map.x)} mapY={Mathf.RoundToInt(map.y)}");
            Trace($"VISUAL_READY scene={_scene} tick={f.Tick} width={Screen.width} height={Screen.height} hud=1");
            if (_scene!="perf") yield break;
            var durations=new List<float>(8192);
            var start=Time.realtimeSinceStartupAsDouble;
            var gc=GC.CollectionCount(0);
            int mats=Resources.FindObjectsOfTypeAll<Material>().Length;
            int onScreen=0;
            foreach(var u in f.Units)
            {
                var v=cam.WorldToViewportPoint(new Vector3(u.Position.x,1,u.Position.y));
                if(v.z>0 && v.x>=0 && v.y>=0 && v.x<=1 && v.y<=1) onScreen++;
            }
            while(Time.realtimeSinceStartupAsDouble-start < 60)
            {
                yield return null;
                durations.Add(Time.unscaledDeltaTime*1000f);
            }
            var seconds=Time.realtimeSinceStartupAsDouble-start;
            durations.Sort();
            int n=durations.Count;
            Trace(FormattableString.Invariant($"VISUAL_PERF seconds={seconds:F2} visible={onScreen} frames={n} fps={n/seconds:F2} p50ms={durations[n/2]:F2} p95ms={durations[n*95/100]:F2} p99ms={durations[n*99/100]:F2} gc0={GC.CollectionCount(0)-gc} materialsStart={mats} materialsEnd={Resources.FindObjectsOfTypeAll<Material>().Length} poolPeak={_pool.Peak} gpu={SystemInfo.graphicsDeviceName}"));
        }
        static UnitView FindTestUnit(Camera cam)
        {
            UnitView best=default;
            float dist=float.MaxValue;
            foreach(var u in BattleView.Frame.Units)
            {
                // Prefer the original-mode tank; classic_ra2 has no tank at start, so fall back to any own mobile unit.
                if(u.OwnerId!=0 || u.IsBuilding) continue;
                var v=cam.WorldToViewportPoint(new Vector3(u.Position.x,0,u.Position.y));
                float d=Vector2.Distance(new Vector2(v.x,v.y),new Vector2(.40f,.59f)) + (u.DefId=="tank" ? 0f : 10f);
                if(d<dist) {best=u;dist=d;}
            }
            return best;
        }
    }
}
