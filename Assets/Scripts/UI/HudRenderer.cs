using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Net;
using GlobalFire.Presentation;
using GlobalFire.Units;

namespace GlobalFire.UI
{
    public class HudRenderer : MonoBehaviour
    {
        public HudModel Model = new();
        public Rect TrainRect => layout.Train;
        public Rect MapRect => layout.Map;

        public struct Layout
        {
            public Rect Map, Train, Info, Orders, Top, Tactical, Controls;
            public Layout(float w, float h)
            {
                float map = Mathf.Clamp(h * .223f, 136, 212);
                Map = new Rect(21, h - 21 - map, map, map);
                float button = Mathf.Clamp(w * .091f, 86, 148);
                Orders = new Rect(w - 58 - 3 * button, h - 132, 3 * button + 44, 118);
                Train = new Rect(Orders.x + 14, h - 96, button, 68);
                Info = new Rect(Map.xMax + 20, h - 114, Mathf.Min(410, Orders.x - Map.xMax - 32), 100);
                Top = new Rect(14, 12, w - 28, 48);
                Tactical = new Rect(Orders.x, Orders.y - 42, Orders.width, 36);
                float ctrlW = Mathf.Min(446f, w - 28f);
                Controls = new Rect(w - 14 - ctrlW, Top.yMax + 6, ctrlW, 28);
            }
        }

        Layout layout;
        readonly string[] types = { "rifle", "tank", "sniper" };
        readonly string[] codes = { "01   INF", "02   ARM", "03   REC" };
        readonly string[] cardIds = { "french_salute", "pasta_slip", "tea_time", "mis_fire" };
        readonly string[] cardLabels = { "军礼", "意面", "红茶", "炮火" };

        static readonly Color Ink = new Color32(17, 30, 37, 246), Slate = new Color32(37, 54, 61, 255),
            Rule = new Color32(86, 106, 107, 255), Cream = new Color32(244, 242, 215, 255),
            Dim = new Color32(167, 187, 187, 255), Gold = new Color32(255, 196, 81, 255),
            Blue = new Color32(85, 191, 255, 255), Red = new Color32(255, 113, 84, 255),
            Teal = new Color32(72, 242, 224, 255);

        GUIStyle label;
        Camera cam;
        RtsCamera rig;
        readonly Vector2[] corners = new Vector2[4];
        readonly Dictionary<string, int> _squadCounts = new();
        PresentationFrame f;
        bool _inspectField;
        int _lastTickChecked = -1;
        int _lobbyModeChoice;
        string _lobbyRoomDraft = "GlobalFireMatch";
        string _lobbyFactionDraft = "china";
        bool _lobbyHuman10HzDraft = true;

        void OnEnable() { BattleView.OverHud = Over; }
        void OnDisable() { if (BattleView.OverHud == Over) BattleView.OverHud = null; }
        void Start() { cam = Camera.main; if (cam) rig = cam.GetComponent<RtsCamera>(); }

        void LateUpdate()
        {
            layout = new Layout(Screen.width, Screen.height);
            f = BattleView.Frame;
            if (f != null)
            {
                if (!f.IsOver && f.Tick < _lastTickChecked) _inspectField = false;
                _lastTickChecked = f.Tick;
                Model.Apply(f);
            }
        }

        bool Over(Vector2 screen)
        {
            var p = new Vector2(screen.x, Screen.height - screen.y);
            if (BattleView.ShowLobby || (Model.IsOver && !_inspectField)) return true;
            if (layout.Top.Contains(p) || layout.Info.Contains(p) || layout.Orders.Contains(p) ||
                layout.Map.Contains(p) || layout.Tactical.Contains(p))
                return true;
            if (BattleView.CanControlMatch && Screen.width >= 760 && layout.Controls.Contains(p))
                return true;
            return false;
        }

        static void Box(Rect r, Color c)
        {
            GUI.color = c; GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = Color.white;
        }

        static void Panel(Rect r, Color accent)
        {
            Box(new Rect(r.x + 3, r.y + 4, r.width, r.height), new Color(0, 0, 0, .23f));
            Box(r, Rule); Box(new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2), Ink);
            Box(new Rect(r.x, r.y, 36, 3), accent);
        }

        void Text(float x, float y, float w, string text, Color color, int size = 14, bool bold = false, bool center = false)
        {
            label.fontSize = size; label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            label.alignment = center ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
            label.normal.textColor = color;
            GUI.Label(new Rect(x, y, w, size + 10), text, label);
        }

        static void Line(Vector2 a, Vector2 b, Color c)
        {
            var old = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg, a);
            Box(new Rect(a.x, a.y, Vector2.Distance(a, b), 1.5f), c);
            GUI.matrix = old;
        }

        void OnGUI()
        {
            var data = DataManager.Instance;
            if (data == null || !data.IsLoaded || f == null || Screen.width < 600) return;
            label ??= new GUIStyle(GUI.skin.label) { wordWrap = false, clipping = TextClipping.Clip, padding = new RectOffset() };
            GUI.depth = -20;

            var top = layout.Top;
            Panel(top, BattleView.IsPaused ? Red : Gold);
            float w = top.width;
            Text(30, 22, 124, "全球烽火", Gold, 19, true);
            Text(14 + w * .127f, 24, w * .143f, $"资源  {Model.Resources}", Cream, 16, true);
            Text(14 + w * .27f, 24, w * .143f, $"战术点  {Model.TacticalPoints}", Gold, 15);
            string capStr = f.UnitCap > 0 ? $"{Model.AliveUnits}/{f.UnitCap}" : $"{Model.AliveUnits}";
            Text(14 + w * .405f, 24, w * .117f, $"兵力  {capStr}", Cream, 15);
            Text(14 + w * .52f, 24, w * .132f, $"信标  {Model.BeaconsOwned} / {Model.BeaconsTotal}", Dim, 15);
            float sx = 14 + w * .65f;
            Text(sx, 18, w * .225f, $"得分  {Model.Score}  /  {f.WinScore:0}", Cream, 14, true);
            Box(new Rect(sx, 45, w * .21f, 4), Slate);
            Box(new Rect(sx, 45, w * .21f * Mathf.Clamp01(f.Score / Mathf.Max(f.WinScore, 1)), 4), Gold);
            Text(top.xMax - 92, 22, 86, Model.TimeText, Cream, 18, true, true);

            if (BattleView.CanControlMatch && Screen.width >= 760)
                DrawControls();

            DrawNotices();
            DrawMap();
            DrawInfo(data);
            DrawOrders(data);
            DrawTacticalStrip(data);

            if (!string.IsNullOrEmpty(BattleView.PendingBuildId) && data.Units.TryGetValue(BattleView.PendingBuildId, out var pendingBuild))
            {
                var banner = new Rect(layout.Info.x, layout.Info.y - 30, layout.Info.width, 24);
                Panel(banner, Teal);
                Text(banner.x + 10, banner.y + 3, banner.width - 20,
                    $"建造定位 [{pendingBuild.name}]：左键落位 · 右键或 ESC 取消", Teal, 12, true);
            }
            else if (!string.IsNullOrEmpty(BattleView.PendingCardId) && data.Cards.TryGetValue(BattleView.PendingCardId, out var pending))
            {
                var banner = new Rect(layout.Info.x, layout.Info.y - 30, layout.Info.width, 24);
                Panel(banner, Gold);
                Text(banner.x + 10, banner.y + 3, banner.width - 20,
                    $"瞄准 [{pending.name}]：左键点击战场施放 · 右键或 ESC 取消", Gold, 12, true);
            }

            if (BattleView.ShowLobby)
                DrawLobbyModal(data);
            else if (f.IsOver)
            {
                if (!_inspectField) DrawResult();
                else DrawInspectReturnBar();
            }
        }

        void DrawControls()
        {
            var r = layout.Controls;
            Panel(r, BattleView.AiAssist ? Gold : Teal);
            float x = r.x + 6;
            float y = r.y + 4;
            float h = r.height - 8;

            if (Pill(new Rect(x, y, 56, h), BattleView.IsPaused ? "继续" : "暂停", BattleView.IsPaused, Red))
                BattleView.TogglePause?.Invoke();
            x += 60;

            float[] speeds = { 1f, 2f, 4f };
            for (int i = 0; i < speeds.Length; i++)
            {
                float sp = speeds[i];
                bool active = Mathf.Abs(BattleView.SimSpeed - sp) < 0.25f;
                if (Pill(new Rect(x, y, 36, h), $"{sp:0}x", active, Gold))
                {
                    BattleView.NotifyHumanInput?.Invoke();
                    BattleView.SetSpeed?.Invoke(sp);
                }
                x += 40;
            }

            if (Pill(new Rect(x, y, 76, h), BattleView.AiAssist ? "AI托管" : "手动指挥", !BattleView.AiAssist, Teal))
                BattleView.ToggleAiAssist?.Invoke();
            x += 80;

            if (Pill(new Rect(x, y, 56, h), BattleView.SoundEnabled ? "音效开" : "静音", BattleView.SoundEnabled, Gold))
                BattleView.ToggleSound?.Invoke();
            x += 60;

            if (Pill(new Rect(x, y, 56, h), "重开", false, Cream))
                BattleView.RestartMatch?.Invoke();
            x += 60;

            if (Pill(new Rect(x, y, 52, h), "大厅", BattleView.ShowLobby, Gold))
            {
                _lobbyRoomDraft = string.IsNullOrEmpty(BattleView.LobbySessionName) ? "GlobalFireMatch" : BattleView.LobbySessionName;
                _lobbyFactionDraft = string.IsNullOrEmpty(BattleView.LobbyFactionId) ? "china" : BattleView.LobbyFactionId;
                _lobbyHuman10HzDraft = BattleView.LobbyHuman10Hz;
                BattleView.ShowLobby = !BattleView.ShowLobby;
            }
        }

        bool Pill(Rect b, string caption, bool active, Color accent)
        {
            bool hover = b.Contains(Event.current.mousePosition);
            Box(b, active ? Rule : (hover ? new Color32(52, 72, 80, 255) : Slate));
            Box(new Rect(b.x, b.yMax - 2, b.width, 2), active ? accent : Rule);
            Text(b.x, b.y, b.width, caption, active ? accent : Cream, 11, active, true);
            return GUI.Button(b, GUIContent.none, GUIStyle.none);
        }

        void DrawNotices()
        {
            int count = BattleView.Notices.Count;
            if (count == 0) return;
            float h = count * 20 + 12;
            var r = new Rect(21, layout.Top.yMax + 8, 250, h);
            Panel(r, Teal);
            for (int i = 0; i < count; i++)
            {
                Color c = i == count - 1 ? Cream : Dim;
                Text(r.x + 10, r.y + 6 + i * 20, r.width - 20, BattleView.Notices[i], c, 11, i == count - 1);
            }
        }

        static Vector2 Pixel(Rect r, Vector2 p) => new Vector2(r.center.x + p.x * r.width / (2 * MapBuilder.Half), r.center.y - p.y * r.height / (2 * MapBuilder.Half));
        public static Vector2 MapWorld(Rect r, Vector2 p) => new Vector2((p.x - r.center.x) * 2 * MapBuilder.Half / r.width, (r.center.y - p.y) * 2 * MapBuilder.Half / r.height);

        void DrawMap()
        {
            var r = MapRect;
            Panel(new Rect(r.x - 7, r.y - 7, r.width + 14, r.height + 14), Gold);
            Box(r, new Color32(56, 76, 66, 255));
            for (int i = 1; i < 8; i++)
            {
                Box(new Rect(r.x + r.width * i / 8, r.y, 1, r.height), Rule);
                Box(new Rect(r.x, r.y + r.height * i / 8, r.width, 1), Rule);
            }
            for (int i = 0; i < f.Points.Count; i++)
            {
                var point = f.Points[i]; var v = Pixel(r, point.Position);
                float size = point.Kind == StructureKind.Expansion ? 3 : 6;
                Color c = point.ContestedBy >= 0 ? Gold : point.OwnerId == 0 ? Blue : point.OwnerId == 1 ? Red : Gold;
                Box(new Rect(v.x - size / 2, v.y - size / 2, size, size), c);
            }
            for (int i = 0; i < f.Units.Count; i++)
            {
                var u = f.Units[i]; var v = Pixel(r, u.Position); float s = u.IsBuilding ? 7 : 3;
                Box(new Rect(v.x - s / 2, v.y - s / 2, s, s), u.OwnerId == 0 ? Blue : Red);
            }
            if (cam)
            {
                for (int i = 0; i < 4; i++)
                {
                    var ray = cam.ViewportPointToRay(new Vector3(i == 1 || i == 2 ? 1 : 0, i >= 2 ? 1 : 0));
                    if (new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float distance))
                    {
                        var hit = ray.GetPoint(distance); var v = Pixel(r, new Vector2(hit.x, hit.z));
                        corners[i] = new Vector2(Mathf.Clamp(v.x, r.x, r.xMax), Mathf.Clamp(v.y, r.y, r.yMax));
                    }
                }
                for (int i = 0; i < 4; i++) Line(corners[i], corners[(i + 1) % 4], Cream);
            }
            if (!f.IsOver && rig && Event.current.type == EventType.MouseDown && Event.current.button == 0 && r.Contains(Event.current.mousePosition))
            {
                rig.Focus(MapWorld(r, Event.current.mousePosition)); Event.current.Use(); Debug.Log("VISUAL_ACTION kind=map");
            }
        }

        void DrawInfo(DataManager data)
        {
            var r = layout.Info; float x = r.x + 16, y = r.y;
            Color team = f.PlayerId == 0 ? Blue : Red;
            Panel(r, team);

            int selCount = BattleView.SelectedIds.Count;
            if (selCount > 1)
            {
                _squadCounts.Clear();
                float totalHp = 0f, totalMax = 0f;
                for (int i = 0; i < f.Units.Count; i++)
                {
                    var u = f.Units[i];
                    if (!BattleView.SelectedIds.Contains(u.Id)) continue;
                    totalHp += u.Hp;
                    totalMax += u.MaxHp;
                    var uName = data.Unit(u.DefId).name;
                    _squadCounts[uName] = _squadCounts.TryGetValue(uName, out var c) ? c + 1 : 1;
                }
                var mix = new System.Text.StringBuilder();
                foreach (var kv in _squadCounts)
                {
                    if (mix.Length > 0) mix.Append("  ");
                    mix.Append(kv.Key).Append("×").Append(kv.Value);
                }
                Text(x, y + 8, r.width - 32, $"编队指挥   ·   {selCount} 支作战单位", Cream, 17, true);
                Text(x, y + 38, r.width - 32, mix.ToString(), Gold, 13);
                Text(x, y + 66, r.width - 32, $"总生命 {totalHp:0} / {totalMax:0}   ·   右键阵型移动或集火", Teal, 12, true);
                return;
            }

            string modeTag = BattleView.IsPaused ? "已暂停 (P)" : BattleView.AiAssist ? "AI 托管中（点击战场即接管）" : "手动指挥中";
            string title = (f.PlayerId == 0 ? "蓝方指挥部  ·  " : "红方指挥部  ·  ") + modeTag;
            string hint = "左键单选/框选   ·   双击同兵种全选   ·   右键移动/集火";
            for (int i = 0; i < f.Units.Count; i++)
            {
                var u = f.Units[i];
                if (u.Id != BattleView.SelectedId) continue;
                var def = data.Unit(u.DefId);
                string stateText = u.DefId == "miner"
                    ? (u.State == UnitState.Mining ? "采矿中" : u.State == UnitState.ReturnToRefinery ? "运矿返航" : "前往矿区")
                    : (u.TargetUnitId >= 0 ? "接敌作战" : u.Velocity.sqrMagnitude > 0.1f ? "行军中" : "待命");
                title = $"{def.name}   #{u.Id}   [{stateText}]";
                hint = $"生命 {u.Hp:0}/{u.MaxHp:0}   攻击 {def.damage:0}   射程 {def.range:0}   ·   右键移动/集火";
                break;
            }
            Text(x, y + 8, r.width - 32, title, Cream, 17, true);
            Text(x, y + 40, r.width - 32, hint, Dim, 12);
            Text(x, y + 67, r.width - 32, "WASD 平移   HOME 基地   SPACE 全图   1-4 快捷造兵   P 暂停", team, 11, true);
        }

        void DrawOrders(DataManager data)
        {
            var r = layout.Orders;
            Panel(r, Gold);
            Text(r.x + 14, r.y + 7, r.width - 28, "部队生产    /    REINFORCEMENTS", Gold, 13, true);
            bool hasCap = f.UnitCap <= 0 || Model.AliveUnits < f.UnitCap;
            for (int i = 0; i < 3; i++)
            {
                var b = TrainRect; b.x += i * (b.width + 8);
                var d = data.Unit(types[i]);
                bool enabled = !f.IsOver && hasCap && f.Resources >= d.cost;
                bool hover = enabled && b.Contains(Event.current.mousePosition);
                Box(b, hover ? Rule : Slate);
                Box(new Rect(b.x, b.yMax - 3, b.width, 3), enabled ? Gold : Rule);
                Text(b.x, b.y + 1, b.width, codes[i], Dim, 10, true, true);
                Text(b.x, b.y + 19, b.width, d.name, enabled ? Cream : Dim, 15, true, true);
                Text(b.x, b.y + 41, b.width, d.cost.ToString(), enabled ? Gold : Dim, 13, true, true);
                if (enabled && GUI.Button(b, GUIContent.none, GUIStyle.none))
                {
                    BattleView.NotifyHumanInput?.Invoke();
                    var p = MapBuilder.PlayerSpawn(f.PlayerId);
                    BattleView.Submit?.Invoke(new PlayerCommand { Kind = CommandKind.Train, PlayerId = f.PlayerId, StrA = types[i], X = p.x, Y = p.y });
                }
            }
        }

        void DrawTacticalStrip(DataManager data)
        {
            var r = layout.Tactical;
            Panel(r, Teal);
            float pad = 5f;
            int totalSlots = 6; // miner + bunker + 4 tactical cards
            float slotW = (r.width - pad * (totalSlots + 1)) / totalSlots;
            float slotH = r.height - 8f;
            float y = r.y + 4f;

            // Slot 0: Miner train
            var minerDef = data.Unit("miner");
            bool canMiner = !f.IsOver && (f.UnitCap <= 0 || Model.AliveUnits < f.UnitCap) && f.Resources >= minerDef.cost;
            if (Pill(new Rect(r.x + pad, y, slotW, slotH), $"矿车 {minerDef.cost}", canMiner, Cream) && canMiner)
            {
                BattleView.NotifyHumanInput?.Invoke();
                var p = MapBuilder.PlayerSpawn(f.PlayerId);
                BattleView.Submit?.Invoke(new PlayerCommand { Kind = CommandKind.Train, PlayerId = f.PlayerId, StrA = "miner", X = p.x, Y = p.y });
            }

            // Slot 1: Bunker placement
            var bunkerDef = data.Unit("bunker");
            bool canBunker = !f.IsOver && f.Resources >= bunkerDef.cost;
            bool buildArmed = BattleView.PendingBuildId == "bunker";
            if (Pill(new Rect(r.x + pad + (slotW + pad), y, slotW, slotH), $"地堡 {bunkerDef.cost}", buildArmed || canBunker, buildArmed ? Teal : Cream) && canBunker)
            {
                BattleView.NotifyHumanInput?.Invoke();
                BattleView.PendingCardId = null;
                BattleView.PendingBuildId = buildArmed ? null : "bunker";
            }

            // Slots 2..5: Tactical cards
            for (int i = 0; i < cardIds.Length; i++)
            {
                string cid = cardIds[i];
                if (!data.Cards.TryGetValue(cid, out var card)) continue;
                bool canCast = !f.IsOver && f.TacticalPoints >= card.cost;
                bool armed = BattleView.PendingCardId == cid;
                var bx = r.x + pad + (i + 2) * (slotW + pad);
                if (Pill(new Rect(bx, y, slotW, slotH), $"{cardLabels[i]} {card.cost}", armed || canCast, armed ? Red : Gold) && canCast)
                {
                    BattleView.NotifyHumanInput?.Invoke();
                    BattleView.PendingBuildId = null;
                    if (cid == "tea_time")
                    {
                        var anchor = FindFriendlyCenter(f);
                        BattleView.Submit?.Invoke(new PlayerCommand { Kind = CommandKind.Card, PlayerId = f.PlayerId, StrA = cid, X = anchor.x, Y = anchor.y });
                        BattleView.PushNotice($"释放战术卡：{card.name}");
                        BattleView.PendingCardId = null;
                    }
                    else
                    {
                        BattleView.PendingCardId = armed ? null : cid;
                    }
                }
            }
        }

        static Vector2 FindFriendlyCenter(PresentationFrame frame)
        {
            Vector2 sum = Vector2.zero;
            int count = 0;
            for (int i = 0; i < frame.Units.Count; i++)
            {
                var u = frame.Units[i];
                if (u.OwnerId != frame.PlayerId || u.IsBuilding) continue;
                sum += u.Position;
                count++;
            }
            return count > 0 ? sum / count : MapBuilder.PlayerSpawn(frame.PlayerId);
        }

        public static string Result(int winner, int local) => winner < 0 ? "平局" : winner == local ? "胜利" : "失败";

        void DrawResult()
        {
            Box(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, .38f));
            bool canAct = BattleView.CanControlMatch;
            float h = canAct ? 268f : 222f;
            var r = new Rect(Screen.width / 2 - 220, Screen.height / 2 - h / 2, 440, h);
            Panel(r, Gold);
            Text(r.x, r.y + 17, r.width, "战  斗  简  报      /      AFTER ACTION", Gold, 14, true, true);
            Text(r.x, r.y + 49, r.width, Result(f.WinnerId, f.PlayerId), Cream, 40, true, true);
            string reason = f.EndReason switch
            {
                "beacon_score" => "信标积分达标",
                "beacon_draw" => "信标同帧达标（平局）",
                "time_limit" => f.WinnerId < 0 ? "对局时间结束（平局）" : "对局时间结束",
                "hq_destroyed" => "主基地被摧毁",
                "hq_draw" => "双方主基地同帧摧毁（平局）",
                _ => "战斗结束"
            };
            Text(r.x, r.y + 111, r.width, reason + "     ·     " + Model.TimeText, Dim, 15, false, true);
            Box(new Rect(r.x + 44, r.y + 151, r.width - 88, 1), Rule);
            Text(r.x, r.y + 166, r.width, $"我方  {f.Score:0}      :      {f.EnemyScore:0}  敌方", Cream, 20, true, true);

            if (canAct)
            {
                var restartRect = new Rect(r.x + 28, r.y + 210, 124, 38);
                var lobbyRect = new Rect(r.x + 160, r.y + 210, 120, 38);
                var inspectRect = new Rect(r.xMax - 152, r.y + 210, 124, 38);
                if (Pill(restartRect, "再来一局", true, Gold))
                    BattleView.RestartMatch?.Invoke();
                if (Pill(lobbyRect, "大厅 / 选边", false, Cream))
                    BattleView.ShowLobby = true;
                if (Pill(inspectRect, "复盘战场", false, Teal))
                    _inspectField = true;
            }
        }

        void DrawLobbyModal(DataManager data)
        {
            Box(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, .52f));
            var r = new Rect(Screen.width / 2 - 250, Screen.height / 2 - 190, 500, 380);
            Panel(r, Gold);
            Text(r.x + 20, r.y + 16, r.width - 40, "作战大厅   /   1v1 对战与房间部署", Gold, 16, true);
            Text(r.x + 20, r.y + 44, r.width - 40,
                string.IsNullOrEmpty(BattleView.LobbyStatusText) ? "选择对局模式、阵营与 10Hz 真人指挥参数" : BattleView.LobbyStatusText,
                Dim, 12);

            float y = r.y + 78;
            Text(r.x + 20, y, 100, "对战模式", Cream, 13, true);
            string[] modes = { "单机 1v1 AI", "联机建房 Host", "加入房间 Client" };
            for (int i = 0; i < 3; i++)
            {
                if (Pill(new Rect(r.x + 120 + i * 118, y - 2, 112, 26), modes[i], _lobbyModeChoice == i, Gold))
                    _lobbyModeChoice = i;
            }

            y += 44;
            Text(r.x + 20, y, 100, "房间代号", Cream, 13, true);
            _lobbyRoomDraft = GUI.TextField(new Rect(r.x + 120, y - 2, 220, 24), _lobbyRoomDraft ?? "GlobalFireMatch", 32);

            y += 44;
            Text(r.x + 20, y, 100, "我方阵营", Cream, 13, true);
            string[] fIds = { "china", "italy" };
            for (int i = 0; i < fIds.Length; i++)
            {
                var fd = data.Faction(fIds[i]);
                if (Pill(new Rect(r.x + 120 + i * 176, y - 2, 168, 26), $"{fd.name} ({fd.archetype})", _lobbyFactionDraft == fIds[i], Teal))
                    _lobbyFactionDraft = fIds[i];
            }
            var chosen = data.Faction(_lobbyFactionDraft);
            Text(r.x + 120, y + 30, 355, $"被动：{chosen.passive}", Dim, 11);

            y += 66;
            Text(r.x + 20, y, 100, "操控节拍", Cream, 13, true);
            if (Pill(new Rect(r.x + 120, y - 2, 230, 26),
                _lobbyHuman10HzDraft ? "10Hz 纯真人模式（禁用 AI 抢操作）" : "AI 辅助托管模式",
                _lobbyHuman10HzDraft, Teal))
                _lobbyHuman10HzDraft = !_lobbyHuman10HzDraft;

            y += 56;
            if (Pill(new Rect(r.x + 60, y, 180, 38), _lobbyModeChoice == 0 ? "立即开战" : "连接并准备开战", true, Gold))
            {
                BattleView.ShowLobby = false;
                BattleView.ApplyLobbyConfig?.Invoke(_lobbyModeChoice, _lobbyRoomDraft, _lobbyFactionDraft, _lobbyHuman10HzDraft);
            }
            if (Pill(new Rect(r.x + 260, y, 180, 38), "返回战场", false, Cream))
                BattleView.ShowLobby = false;
        }

        void DrawInspectReturnBar()
        {
            var r = new Rect(Screen.width / 2 - 140, layout.Top.yMax + 8, 280, 32);
            Panel(r, Gold);
            if (Pill(new Rect(r.x + 6, r.y + 4, 130, 24), "返回战报", true, Gold))
                _inspectField = false;
            if (Pill(new Rect(r.x + 144, r.y + 4, 130, 24), "再来一局", false, Teal))
                BattleView.RestartMatch?.Invoke();
        }
    }
}
