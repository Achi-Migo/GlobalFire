using System.Collections.Generic;
using GlobalFire.Core;
using GlobalFire.Net;
using GlobalFire.Presentation;
using UnityEngine;
using UnityEngine.Rendering;

namespace GlobalFire.UI
{
    /// <summary>Input and demo actions share the same ownership checks and submission path.</summary>
    public class PlayerController : MonoBehaviour
    {
        public Camera Cam;
        public event System.Action SelectionChanged;
        static readonly Plane Ground = new(Vector3.up, Vector3.zero);
        static readonly Color BoxFill = new(0.28f, 0.95f, 0.88f, 0.14f);
        static readonly Color BoxEdge = new(0.28f, 0.95f, 0.88f, 0.90f);

        readonly List<Transform> _rings = new();
        readonly List<int> _scratch = new();
        Transform _destination;
        Transform _buildGhost;
        Mesh _dial;
        Mesh _ghostCube;
        Material _selectInk, _orderInk, _attackInk, _buildOkInk, _buildBadInk;
        float _orderTime = -10f;
        bool _orderIsAttack;

        bool _dragging;
        Vector2 _dragStart, _dragEnd;
        float _lastClickTime = -10f;
        int _lastClickId = -1;

        // ---- 编队系统（ControlGroup）----
        // 键位决策（与造兵快捷键冲突规避）：
        //   裸数字 1-4 已被造兵占用（rifle/tank/sniper/miner），故编队走 Ctrl 组合键：
        //   Ctrl+数字(1-9/0)      = 把当前选中单位编入该组（替换）；
        //   Ctrl+Shift+数字       = 加入该组而不替换（保留旧成员）；
        //   裸数字                = 选中该组全部存活单位（跨地图全选，不切屏）。
        //   Ctrl+数字与裸数字在 GetKeyDown 层面互不冲突，造兵语义完整保留。
        // 组数来自数据表 gameplay.json（controlGroupCount），懒加载以适配 DataManager 启动时序。
        ControlGroups _controlGroups;

        ControlGroups Groups => _controlGroups ??= new ControlGroups(
            DataManager.Instance != null ? DataManager.Instance.Gameplay.controlGroupCount
                                         : ControlGroups.DefaultGroupCount);

        void Start()
        {
            if (Cam == null) Cam = Camera.main;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) return;
            _dial = DialMesh();
            _selectInk = Ink(shader, new Color(0.28f, 0.95f, 0.88f));
            _orderInk = Ink(shader, new Color(1f, 0.69f, 0.21f));
            _attackInk = Ink(shader, new Color(1f, 0.36f, 0.28f));
            _buildOkInk = Ink(shader, new Color(0.22f, 0.95f, 0.56f));
            _buildBadInk = Ink(shader, new Color(1f, 0.25f, 0.22f));
            _destination = Marker("Move target", _orderInk);
            _buildGhost = BuildGhostMarker(_buildOkInk);
        }

        void Update()
        {
            var frame = BattleView.Frame;
            if (frame == null || frame.IsOver)
            {
                _dragging = false;
                BattleView.PendingCardId = null;
                BattleView.PendingBuildId = null;
                ClearSelection();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (BattleView.ShowLobby)
                    BattleView.ShowLobby = false;
                else if (BattleView.PendingAttackMove)
                    BattleView.PendingAttackMove = false;
                else if (!string.IsNullOrEmpty(BattleView.PendingBuildId))
                    BattleView.PendingBuildId = null;
                else if (!string.IsNullOrEmpty(BattleView.PendingCardId))
                    BattleView.PendingCardId = null;
                else
                    ClearSelection();
            }

            if (BattleView.ShowLobby)
            {
                _dragging = false;
                return;
            }

            if (BattleView.CanControlMatch && Input.GetKeyDown(KeyCode.P))
                BattleView.TogglePause?.Invoke();

            HandleHotkeys(frame);

            if (Cam == null) return;
            Vector2 pixel = Input.mousePosition;
            bool inside = Cam.pixelRect.Contains(pixel) && BattleView.OverHud?.Invoke(pixel) != true;

            // Left button: build placement OR card cast OR attack-move commit OR click/double-click/box-select
            if (Input.GetMouseButtonDown(0) && inside)
            {
                if (BattleView.PendingAttackMove)
                {
                    // 攻击移动模式：左键落点提交 AttackMove 指令（经 BattleView.Submit →
                    // CommandRelay/CommandScheduler 链路，联机语义与单机一致）
                    if (TryGround(pixel, out var amTarget))
                    {
                        BattleView.NotifyHumanInput?.Invoke();
                        OrderAttackMoveSelected(frame, amTarget);
                    }
                    BattleView.PendingAttackMove = false;
                    return;
                }
                if (!string.IsNullOrEmpty(BattleView.PendingBuildId))
                {
                    if (TryGround(pixel, out var buildPos))
                    {
                        BattleView.NotifyHumanInput?.Invoke();
                        PlaceBuilding(frame, BattleView.PendingBuildId, buildPos);
                    }
                    return;
                }
                if (!string.IsNullOrEmpty(BattleView.PendingCardId))
                {
                    if (TryGround(pixel, out var cardTarget))
                    {
                        BattleView.NotifyHumanInput?.Invoke();
                        CastCard(frame, BattleView.PendingCardId, cardTarget);
                        BattleView.PendingCardId = null;
                    }
                    return;
                }
                _dragging = true;
                _dragStart = _dragEnd = pixel;
            }

            if (_dragging)
            {
                _dragEnd = pixel;
                if (Input.GetMouseButtonUp(0))
                {
                    _dragging = false;
                    BattleView.NotifyHumanInput?.Invoke();
                    if (Vector2.Distance(_dragStart, _dragEnd) >= 10f)
                        BoxSelect(frame, _dragStart, _dragEnd);
                    else if (inside)
                        HandleSingleOrDoubleClick(frame, pixel);
                }
            }

            // Right button: cancel build/card/attack-move targeting OR issue move / attack order
            if (Input.GetMouseButtonDown(1) && inside)
            {
                if (BattleView.PendingAttackMove)
                {
                    BattleView.PendingAttackMove = false;
                    return;
                }
                if (!string.IsNullOrEmpty(BattleView.PendingBuildId))
                {
                    BattleView.PendingBuildId = null;
                    return;
                }
                if (!string.IsNullOrEmpty(BattleView.PendingCardId))
                {
                    BattleView.PendingCardId = null;
                    return;
                }
                BattleView.NotifyHumanInput?.Invoke();
                int enemyId = PickUnit(frame, pixel, friendly: false);
                if (enemyId >= 0 && TryFindUnit(frame, enemyId, out var enemy))
                    OrderAttackOrMoveSelected(frame, enemy.Position, enemyId);
                else if (TryGround(pixel, out var target))
                    OrderAttackOrMoveSelected(frame, target, -1);
            }
        }

        void HandleHotkeys(PresentationFrame frame)
        {
            if (BattleView.Submit == null || DataManager.Instance == null) return;

            // ---- 编队键位：Ctrl+数字 编入 / Ctrl+Shift+数字 加入 / 裸数字 选中组 ----
            // 数字键 1-9 与 0 映射为 0 基组号（Alpha1→0 … Alpha9→8, Alpha0→9）。
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (ctrl)
            {
                int assignGroup = DigitGroupKey(out bool digitPressed);
                if (digitPressed)
                {
                    bool additive = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                    AssignSelectionToGroup(assignGroup, additive);
                    return;
                }
            }

            // A 键武装攻击移动模式（与建造 B / 卡牌等现有热键不冲突）
            if (Input.GetKeyDown(KeyCode.A))
            {
                BattleView.PendingAttackMove = !BattleView.PendingAttackMove;
                BattleView.PendingCardId = null;
                BattleView.PendingBuildId = null;
                if (BattleView.PendingAttackMove)
                    BattleView.PushNotice(Loc.Get("notice.attack_move_ready"));
                return;
            }

            if (Input.GetKeyDown(KeyCode.B))
            {
                BattleView.PendingCardId = null;
                BattleView.PendingBuildId = BattleView.PendingBuildId == "bunker" ? null : "bunker";
                return;
            }

            // 裸数字：先尝试编队选中（组内有存活单位即消费该键），否则落到造兵。
            // 这样 1-4 造兵语义保留，同时组存在时数字键优先选组（红警惯例）。
            int selectGroup = DigitGroupKey(out bool selectDigit);
            if (selectDigit)
            {
                if (TrySelectControlGroup(selectGroup)) return;
            }

            string trainId = null;
            if (Input.GetKeyDown(KeyCode.Alpha1)) trainId = "rifle";
            else if (Input.GetKeyDown(KeyCode.Alpha2)) trainId = "tank";
            else if (Input.GetKeyDown(KeyCode.Alpha3)) trainId = "sniper";
            else if (Input.GetKeyDown(KeyCode.Alpha4)) trainId = "miner";
            if (trainId == null) return;

            var def = DataManager.Instance.Unit(trainId);
            if (frame.Resources < GameWorld.GetFactionUnitCost(frame.LocalFactionId, def)) return;
            BattleView.NotifyHumanInput?.Invoke();
            var spawn = MapBuilder.PlayerSpawn(frame.PlayerId);
            BattleView.Submit(new PlayerCommand
            {
                Kind = CommandKind.Train,
                PlayerId = frame.PlayerId,
                StrA = trainId,
                X = spawn.x,
                Y = spawn.y
            });
        }

        void PlaceBuilding(PresentationFrame frame, string buildId, Vector2 pos)
        {
            if (BattleView.Submit == null || DataManager.Instance == null) return;
            if (!BattleView.CanPlaceBuilding(frame, pos))
            {
                BattleView.PushNotice(Loc.Get("notice.build_invalid"));
                return;
            }
            var def = DataManager.Instance.Unit(buildId);
            if (frame.Resources < def.cost)
            {
                BattleView.PushNotice(Loc.Get("notice.build_no_funds", def.DisplayName, def.cost));
                BattleView.PendingBuildId = null;
                return;
            }
            BattleView.Submit(new PlayerCommand
            {
                Kind = CommandKind.Build,
                PlayerId = frame.PlayerId,
                StrA = buildId,
                X = pos.x,
                Y = pos.y
            });
            BattleView.PushNotice(Loc.Get("notice.build_ordered", def.DisplayName));
            ShowOrderMarker(pos, isAttack: false);
            BattleView.PendingBuildId = null;
        }

        void HandleSingleOrDoubleClick(PresentationFrame frame, Vector2 pixel)
        {
            int picked = PickUnit(frame, pixel, friendly: true);
            float now = Time.unscaledTime;
            bool isDouble = picked >= 0 && picked == _lastClickId && (now - _lastClickTime) < 0.35f;
            _lastClickId = picked;
            _lastClickTime = now;

            if (isDouble && TryFindUnit(frame, picked, out var proto) && !proto.IsBuilding)
            {
                _scratch.Clear();
                for (int i = 0; i < frame.Units.Count; i++)
                {
                    var u = frame.Units[i];
                    if (u.OwnerId != frame.PlayerId || u.Hp <= 0 || u.DefId != proto.DefId) continue;
                    var vp = Cam.WorldToViewportPoint(new Vector3(u.Position.x, 0f, u.Position.y));
                    if (vp.z > 0 && vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f)
                        _scratch.Add(u.Id);
                }
                SetSelection(_scratch);
                return;
            }

            SelectUnit(picked);
        }

        void BoxSelect(PresentationFrame frame, Vector2 a, Vector2 b)
        {
            float minX = Mathf.Min(a.x, b.x), maxX = Mathf.Max(a.x, b.x);
            float minY = Mathf.Min(a.y, b.y), maxY = Mathf.Max(a.y, b.y);

            _scratch.Clear();
            bool hasCombat = false;
            for (int i = 0; i < frame.Units.Count; i++)
            {
                var u = frame.Units[i];
                if (u.OwnerId != frame.PlayerId || u.Hp <= 0) continue;
                var sp = Cam.WorldToScreenPoint(new Vector3(u.Position.x, 2f, u.Position.y));
                if (sp.z <= 0f) continue;
                if (sp.x >= minX && sp.x <= maxX && sp.y >= minY && sp.y <= maxY)
                {
                    if (!u.IsBuilding && u.DefId != "miner") hasCombat = true;
                    _scratch.Add(u.Id);
                }
            }

            if (hasCombat)
            {
                for (int i = _scratch.Count - 1; i >= 0; i--)
                {
                    if (TryFindUnit(frame, _scratch[i], out var u) && (u.IsBuilding || u.DefId == "miner"))
                        _scratch.RemoveAt(i);
                }
            }
            SetSelection(_scratch);
        }

        void CastCard(PresentationFrame frame, string cardId, Vector2 target)
        {
            if (BattleView.Submit == null) return;
            target.x = Mathf.Clamp(target.x, -MapBuilder.Half + 4f, MapBuilder.Half - 4f);
            target.y = Mathf.Clamp(target.y, -MapBuilder.Half + 4f, MapBuilder.Half - 4f);
            BattleView.Submit(new PlayerCommand
            {
                Kind = CommandKind.Card,
                PlayerId = frame.PlayerId,
                StrA = cardId,
                X = target.x,
                Y = target.y
            });
            string cardName = DataManager.Instance != null && DataManager.Instance.Cards.TryGetValue(cardId, out var c)
                ? c.DisplayName : cardId;
            BattleView.PushNotice(Loc.Get("notice.card_cast", cardName));
            ShowOrderMarker(target, isAttack: true);
        }

        bool TryGround(Vector2 pixel, out Vector2 point)
        {
            var ray = Cam.ScreenPointToRay(pixel);
            if (!Ground.Raycast(ray, out float distance))
            {
                point = Vector2.zero;
                return false;
            }
            var p = ray.GetPoint(distance);
            point = new Vector2(p.x, p.z);
            return true;
        }

        // Mesh-only units: pick a screen capsule from ground to roof, with a minimum pixel target.
        int PickUnit(PresentationFrame frame, Vector2 pixel, bool friendly)
        {
            int id = -1;
            float best = float.PositiveInfinity;
            for (int i = 0; i < frame.Units.Count; ++i)
            {
                UnitView u = frame.Units[i];
                if (u.Hp <= 0) continue;
                if (friendly ? u.OwnerId != frame.PlayerId : u.OwnerId == frame.PlayerId) continue;
                float height = u.DefId == "hq" ? 33f : u.IsBuilding ? 13f : u.DefId == "miner" ? 13f : u.DefId == "tank" ? 11f : 18f;
                var root = new Vector3(u.Position.x, 0f, u.Position.y);
                var foot = Cam.WorldToScreenPoint(root);
                if (foot.z <= 0) continue;
                Vector2 span = Cam.WorldToScreenPoint(root + Vector3.up * height) - foot;
                Vector2 delta = pixel - (Vector2)foot;
                float t = Mathf.Clamp01(Vector2.Dot(delta, span) / Mathf.Max(0.001f, span.sqrMagnitude));
                float d = (delta - span * t).sqrMagnitude;
                float radius = Mathf.Max(11f, (Cam.WorldToScreenPoint(root + Cam.transform.right * Radius(u)) - foot).magnitude);
                if (d > radius * radius || d >= best) continue;
                best = d;
                id = u.Id;
            }
            return id;
        }

        static float Radius(UnitView u) => u.DefId == "hq" ? 37f : u.IsBuilding ? 21f :
            (u.DefId == "miner" || u.DefId == "tank") ? 17f : 9f;

        static bool TryFindUnit(PresentationFrame frame, int id, out UnitView unit)
        {
            if (id >= 0 && frame != null)
            {
                for (int i = 0; i < frame.Units.Count; ++i)
                {
                    var u = frame.Units[i];
                    if (u.Id == id && u.Hp > 0) { unit = u; return true; }
                }
            }
            unit = default;
            return false;
        }

        static bool Owned(int id, out UnitView unit)
        {
            var frame = BattleView.Frame;
            if (id >= 0 && frame != null && !frame.IsOver)
                for (int i = 0; i < frame.Units.Count; ++i)
                {
                    var u = frame.Units[i];
                    if (u.Id != id || u.OwnerId != frame.PlayerId || u.Hp <= 0) continue;
                    unit = u;
                    return true;
                }
            unit = default;
            return false;
        }

        public void SelectUnit(int id)
        {
            if (!Owned(id, out _)) { ClearSelection(); return; }
            bool changed = BattleView.SelectedId != id || BattleView.SelectedIds.Count != 1;
            BattleView.SelectedId = id;
            BattleView.SelectedIds.Clear();
            BattleView.SelectedIds.Add(id);
            Debug.Log($"VISUAL_ACTION kind=select id={id}");
            if (changed) SelectionChanged?.Invoke();
        }

        void SetSelection(List<int> ids)
        {
            if (ids == null || ids.Count == 0) { ClearSelection(); return; }
            BattleView.SelectedIds.Clear();
            for (int i = 0; i < ids.Count; i++)
                if (Owned(ids[i], out _)) BattleView.SelectedIds.Add(ids[i]);

            if (BattleView.SelectedIds.Count == 0) { ClearSelection(); return; }
            BattleView.SelectedId = BattleView.SelectedIds[0];
            Debug.Log($"VISUAL_ACTION kind=select id={BattleView.SelectedId} count={BattleView.SelectedIds.Count}");
            SelectionChanged?.Invoke();
        }

        public void ClearSelection()
        {
            if (BattleView.SelectedId < 0 && BattleView.SelectedIds.Count == 0) return;
            BattleView.SelectedId = -1;
            BattleView.SelectedIds.Clear();
            SelectionChanged?.Invoke();
        }

        public void OrderMove(Vector2 target)
        {
            if (!Owned(BattleView.SelectedId, out var u) || u.IsBuilding || BattleView.Submit == null) return;
            if (!(Mathf.Abs(target.x) <= MapBuilder.Half && Mathf.Abs(target.y) <= MapBuilder.Half)) return;
            BattleView.Submit(new PlayerCommand
            {
                Kind = CommandKind.Move, PlayerId = u.OwnerId,
                Tick = 0, IntA = u.Id, StrA = "", X = target.x, Y = target.y
            });
            ShowOrderMarker(target, isAttack: false);
        }

        void OrderAttackOrMoveSelected(PresentationFrame frame, Vector2 target, int enemyId)
        {
            if (BattleView.Submit == null) return;
            _scratch.Clear();
            for (int i = 0; i < BattleView.SelectedIds.Count; i++)
            {
                int id = BattleView.SelectedIds[i];
                if (Owned(id, out var u) && !u.IsBuilding) _scratch.Add(id);
            }
            if (_scratch.Count == 0 && Owned(BattleView.SelectedId, out var single) && !single.IsBuilding)
                _scratch.Add(single.Id);
            if (_scratch.Count == 0) return;

            int count = _scratch.Count;
            int cols = Mathf.CeilToInt(Mathf.Sqrt(count));
            const float spacing = 26f;
            string orderMeta = enemyId >= 0 ? $"atk:{enemyId}" : "";

            for (int i = 0; i < count; i++)
            {
                Vector2 offset = Vector2.zero;
                if (count > 1 && enemyId < 0)
                {
                    int r = i / cols, c = i % cols;
                    offset = new Vector2((c - (cols - 1) * 0.5f) * spacing, (r - (cols - 1) * 0.5f) * spacing);
                }
                Vector2 dest = target + offset;
                dest.x = Mathf.Clamp(dest.x, -MapBuilder.Half + 8f, MapBuilder.Half - 8f);
                dest.y = Mathf.Clamp(dest.y, -MapBuilder.Half + 8f, MapBuilder.Half - 8f);

                BattleView.Submit(new PlayerCommand
                {
                    Kind = CommandKind.Move,
                    PlayerId = frame.PlayerId,
                    Tick = 0,
                    IntA = _scratch[i],
                    StrA = orderMeta,
                    X = dest.x,
                    Y = dest.y
                });
            }
            ShowOrderMarker(target, isAttack: enemyId >= 0);
        }

        // ---- 编队与攻击移动辅助 ----

        /// <summary>把当前数字键（Alpha1-9/Alpha0，含小键盘）映射为 0 基组号。</summary>
        static int DigitGroupKey(out bool pressed)
        {
            pressed = false;
            if (Input.GetKeyDown(KeyCode.Alpha1)) { pressed = true; return 0; }
            if (Input.GetKeyDown(KeyCode.Alpha2)) { pressed = true; return 1; }
            if (Input.GetKeyDown(KeyCode.Alpha3)) { pressed = true; return 2; }
            if (Input.GetKeyDown(KeyCode.Alpha4)) { pressed = true; return 3; }
            if (Input.GetKeyDown(KeyCode.Alpha5)) { pressed = true; return 4; }
            if (Input.GetKeyDown(KeyCode.Alpha6)) { pressed = true; return 5; }
            if (Input.GetKeyDown(KeyCode.Alpha7)) { pressed = true; return 6; }
            if (Input.GetKeyDown(KeyCode.Alpha8)) { pressed = true; return 7; }
            if (Input.GetKeyDown(KeyCode.Alpha9)) { pressed = true; return 8; }
            if (Input.GetKeyDown(KeyCode.Alpha0)) { pressed = true; return 9; }
            return -1;
        }

        /// <summary>把当前选中单位编入指定组。additive=true 加入不替换。</summary>
        void AssignSelectionToGroup(int group, bool additive)
        {
            if (group < 0) return;
            if (BattleView.SelectedIds.Count == 0 && BattleView.SelectedId < 0)
            {
                BattleView.PushNotice(Loc.Get("notice.group_empty_assign"));
                return;
            }

            _scratch.Clear();
            for (int i = 0; i < BattleView.SelectedIds.Count; i++)
                if (Owned(BattleView.SelectedIds[i], out _)) _scratch.Add(BattleView.SelectedIds[i]);
            if (_scratch.Count == 0 && Owned(BattleView.SelectedId, out var single))
                _scratch.Add(single.Id);
            if (_scratch.Count == 0)
            {
                BattleView.PushNotice(Loc.Get("notice.group_empty_assign"));
                return;
            }

            for (int i = 0; i < _scratch.Count; i++)
                Groups.Assign(group, _scratch[i], additive);
            BattleView.PushNotice(additive
                ? Loc.Get("notice.group_added", group + 1, _scratch.Count)
                : Loc.Get("notice.group_assigned", group + 1, _scratch.Count));
        }

        /// <summary>选中指定编队组的全部存活单位（跨地图，不切屏）。组空/全灭返回 false。</summary>
        bool TrySelectControlGroup(int group)
        {
            var members = Groups.Members(group);
            if (members.Count == 0) return false;

            _scratch.Clear();
            for (int i = 0; i < members.Count; i++)
                if (Owned(members[i], out _)) _scratch.Add(members[i]);

            if (_scratch.Count == 0)
            {
                // 组内单位全部阵亡：清组并给出提示，避免按键被静默吞掉
                Groups.ClearGroup(group);
                BattleView.PushNotice(Loc.Get("notice.group_dead", group + 1));
                return false;
            }

            SetSelection(_scratch);
            BattleView.PushNotice(Loc.Get("notice.group_selected", group + 1, _scratch.Count));
            return true;
        }

        /// <summary>
        /// 攻击移动指令：对当前选中的全部非建筑单位提交 AttackMove。
        /// 与 OrderAttackOrMoveSelected 同样的多单位散开编队，但指令走
        /// CommandKind.AttackMove，沿路主动索敌、到达后清除状态。
        /// </summary>
        void OrderAttackMoveSelected(PresentationFrame frame, Vector2 target)
        {
            if (BattleView.Submit == null) return;
            _scratch.Clear();
            for (int i = 0; i < BattleView.SelectedIds.Count; i++)
            {
                int id = BattleView.SelectedIds[i];
                if (Owned(id, out var u) && !u.IsBuilding) _scratch.Add(id);
            }
            if (_scratch.Count == 0 && Owned(BattleView.SelectedId, out var single) && !single.IsBuilding)
                _scratch.Add(single.Id);
            if (_scratch.Count == 0)
            {
                BattleView.PushNotice(Loc.Get("notice.attack_move_none"));
                return;
            }

            int count = _scratch.Count;
            int cols = Mathf.CeilToInt(Mathf.Sqrt(count));
            const float spacing = 26f;

            for (int i = 0; i < count; i++)
            {
                Vector2 offset = Vector2.zero;
                if (count > 1)
                {
                    int r = i / cols, c = i % cols;
                    offset = new Vector2((c - (cols - 1) * 0.5f) * spacing, (r - (cols - 1) * 0.5f) * spacing);
                }
                Vector2 dest = target + offset;
                dest.x = Mathf.Clamp(dest.x, -MapBuilder.Half + 8f, MapBuilder.Half - 8f);
                dest.y = Mathf.Clamp(dest.y, -MapBuilder.Half + 8f, MapBuilder.Half - 8f);

                BattleView.Submit(new PlayerCommand
                {
                    Kind = CommandKind.AttackMove,
                    PlayerId = frame.PlayerId,
                    Tick = 0,
                    IntA = _scratch[i],
                    StrA = "",
                    X = dest.x,
                    Y = dest.y
                });
            }
            ShowOrderMarker(target, isAttack: true);
            BattleView.PushNotice(Loc.Get("notice.attack_move_ordered", count));
        }

        void ShowOrderMarker(Vector2 target, bool isAttack)
        {
            if (_destination == null) return;
            _destination.position = new Vector3(target.x, 0.95f, target.y);
            var rend = _destination.GetComponent<MeshRenderer>();
            if (rend != null) rend.sharedMaterial = isAttack ? _attackInk : _orderInk;
            _orderIsAttack = isAttack;
            _orderTime = Time.unscaledTime;
        }

        void LateUpdate()
        {
            // 编队组死亡清理：按当前帧存活名单（frame.Units 只含存活单位）
            // 移除组内已死亡单位，防止组内累积幽灵 id。
            if (Groups.HasAnyMember())
            {
                var alive = new HashSet<int>();
                var f = BattleView.Frame;
                if (f != null)
                    for (int i = 0; i < f.Units.Count; i++) alive.Add(f.Units[i].Id);
                Groups.PruneAlive(alive);
            }

            // Prune dead units from multi-selection
            if (BattleView.SelectedIds.Count > 0)
            {
                bool pruned = false;
                for (int i = BattleView.SelectedIds.Count - 1; i >= 0; i--)
                {
                    if (!Owned(BattleView.SelectedIds[i], out _))
                    {
                        BattleView.SelectedIds.RemoveAt(i);
                        pruned = true;
                    }
                }
                if (pruned)
                {
                    BattleView.SelectedId = BattleView.SelectedIds.Count > 0 ? BattleView.SelectedIds[0] : -1;
                    SelectionChanged?.Invoke();
                }
            }
            else if (BattleView.SelectedId >= 0)
            {
                if (!Owned(BattleView.SelectedId, out _)) ClearSelection();
                else BattleView.SelectedIds.Add(BattleView.SelectedId);
            }

            if (_dial == null || _selectInk == null) return;

            float minSize = Cam != null && Cam.orthographic ? 21f * Cam.orthographicSize / Mathf.Max(Cam.pixelHeight, 1) : 0f;
            int activeRings = 0;
            for (int i = 0; i < BattleView.SelectedIds.Count; i++)
            {
                if (!Owned(BattleView.SelectedIds[i], out var u)) continue;
                while (_rings.Count <= activeRings)
                    _rings.Add(Marker("Selection#" + _rings.Count, _selectInk));
                var ring = _rings[activeRings++];
                ring.gameObject.SetActive(true);
                ring.position = new Vector3(u.Position.x, 0.8f, u.Position.y);
                ring.localScale = Vector3.one * Mathf.Max(minSize, Radius(u));
            }
            for (int i = activeRings; i < _rings.Count; i++)
                _rings[i].gameObject.SetActive(false);

            UpdateBuildGhost(minSize);

            if (_destination == null) return;
            float age = (Time.unscaledTime - _orderTime) / 1.25f;
            bool showOrder = age >= 0f && age < 1f && BattleView.Frame != null && !BattleView.Frame.IsOver;
            _destination.gameObject.SetActive(showOrder);
            if (!showOrder) return;
            float baseSize = _orderIsAttack ? 15f : 11f;
            float scale = Mathf.Lerp(1.65f, 1f, Mathf.SmoothStep(0f, 1f, age * 3f));
            scale *= 1f - Mathf.SmoothStep(0f, 1f, (age - 0.8f) * 5f);
            _destination.localScale = Vector3.one * (Mathf.Max(minSize, baseSize) * scale);
            _destination.rotation = Quaternion.Euler(0, 45f + age * 90f, 0);
        }

        void OnGUI()
        {
            if (!_dragging || Vector2.Distance(_dragStart, _dragEnd) < 10f) return;
            float x = Mathf.Min(_dragStart.x, _dragEnd.x);
            float w = Mathf.Abs(_dragEnd.x - _dragStart.x);
            float y = Screen.height - Mathf.Max(_dragStart.y, _dragEnd.y);
            float h = Mathf.Abs(_dragEnd.y - _dragStart.y);
            var rect = new Rect(x, y, w, h);

            GUI.color = BoxFill;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = BoxEdge;
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 1.5f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - 1.5f, rect.width, 1.5f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.y, 1.5f, rect.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(rect.xMax - 1.5f, rect.y, 1.5f, rect.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        Transform Marker(string label, Material ink)
        {
            var go = new GameObject(label);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = _dial;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = ink;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.SetActive(false);
            return go.transform;
        }

        static Material Ink(Shader shader, Color tint)
        {
            var m = new Material(shader);
            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Smoothness", 0f);
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", tint.linear * 0.85f);
            return m;
        }

        // Four interrupted arcs with inward bearing marks, one mesh shared by both indicators.
        static Mesh DialMesh()
        {
            var vertices = new List<Vector3>(176);
            var triangles = new List<int>(480);
            for (int k = 0; k < 4; k++)
            {
                int start = vertices.Count;
                for (int j = 0; j <= 18; ++j)
                {
                    float a = (k * 90f + 9f + j * 4f) * Mathf.Deg2Rad;
                    var dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                    vertices.Add(dir * (j <= 2 || j >= 16 ? 0.86f : 0.925f));
                    vertices.Add(dir);
                    if (j == 0) continue;
                    int p = start + 2 * (j - 1);
                    triangles.Add(p); triangles.Add(p + 1); triangles.Add(p + 2);
                    triangles.Add(p + 2); triangles.Add(p + 1); triangles.Add(p + 3);
                }
                int mark = vertices.Count;
                var turn = Quaternion.Euler(0, k * 90f, 0);
                vertices.Add(turn * new Vector3(-0.11f, 0f, 1.13f));
                vertices.Add(turn * new Vector3(0.11f, 0f, 1.13f));
                vertices.Add(turn * new Vector3(0, 0f, 0.84f));
                triangles.Add(mark); triangles.Add(mark + 1); triangles.Add(mark + 2);
            }
            var mesh = new Mesh { name = "Bearing dial" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        void UpdateBuildGhost(float minSize)
        {
            if (_buildGhost == null) return;
            var frame = BattleView.Frame;
            bool active = !BattleView.ShowLobby && frame != null && !frame.IsOver &&
                          !string.IsNullOrEmpty(BattleView.PendingBuildId) && Cam != null;
            if (!active)
            {
                _buildGhost.gameObject.SetActive(false);
                return;
            }
            Vector2 pixel = Input.mousePosition;
            if (!TryGround(pixel, out var groundPos))
            {
                _buildGhost.gameObject.SetActive(false);
                return;
            }
            bool valid = BattleView.CanPlaceBuilding(frame, groundPos);
            if (DataManager.Instance != null && DataManager.Instance.Units.TryGetValue(BattleView.PendingBuildId, out var def))
                valid = valid && frame.Resources >= def.cost;
            _buildGhost.gameObject.SetActive(true);
            _buildGhost.position = new Vector3(groundPos.x, 4f, groundPos.y);
            _buildGhost.localScale = new Vector3(Mathf.Max(minSize, 22f), 8f, Mathf.Max(minSize, 22f));
            var rend = _buildGhost.GetComponent<MeshRenderer>();
            if (rend != null) rend.sharedMaterial = valid ? _buildOkInk : _buildBadInk;
        }

        Transform BuildGhostMarker(Material ink)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "BuildGhost";
            go.transform.SetParent(transform, false);
            var col = go.GetComponent<Collider>();
            if (col) Destroy(col);
            _ghostCube = go.GetComponent<MeshFilter>().sharedMesh;
            var rend = go.GetComponent<MeshRenderer>();
            rend.sharedMaterial = ink;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
            go.transform.localScale = new Vector3(22f, 10f, 22f);
            go.SetActive(false);
            return go.transform;
        }

        void OnDisable() => ClearSelection();
        void OnDestroy()
        {
            for (int i = 0; i < _rings.Count; i++)
                if (_rings[i] != null) Destroy(_rings[i].gameObject);
            if (_destination != null) Destroy(_destination.gameObject);
            if (_buildGhost != null) Destroy(_buildGhost.gameObject);
            if (_dial != null) Destroy(_dial);
            if (_selectInk != null) Destroy(_selectInk);
            if (_orderInk != null) Destroy(_orderInk);
            if (_attackInk != null) Destroy(_attackInk);
            if (_buildOkInk != null) Destroy(_buildOkInk);
            if (_buildBadInk != null) Destroy(_buildBadInk);
        }
    }
}
