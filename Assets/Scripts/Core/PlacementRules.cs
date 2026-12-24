using System;
using UnityEngine;
using GlobalFire.Nav;
using GlobalFire.Presentation;

namespace GlobalFire.Core
{
    /// <summary>
    /// 无状态只读建造落位校验器：统一逻辑层与 UI 预览/落位判定，
    /// 彻底消除“UI 绿框可建、服务端拒建”分叉。
    /// </summary>
    public static class PlacementRules
    {
        public const float MinPointDistance = 24f;
        public const float MinBuildingDistance = 28f;

        public static bool IsPlayerBuildable(UnitDef def) =>
            def != null &&
            def.armor == "building" &&
            def.faction != "neutral" &&
            def.cost > 0 &&
            def.id != "hq";

        public static bool IsPlayerTrainable(UnitDef def) =>
            def != null &&
            def.armor != "building" &&
            def.faction != "neutral" &&
            def.cost > 0 &&
            def.speed > 0f;

        static readonly Lazy<NavigationGrid> DefaultMapNav = new(MapBuilder.BuildNav);

        /// <summary>校验世界坐标是否位于地图边界内、无静态障碍且导航网格可通行。</summary>
        public static bool IsSpotWalkableAndClear(Vector2 pos, NavigationGrid nav = null)
        {
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.y)) return false;
            if (!MapBuilder.IsBuildSpotClear(pos)) return false;
            var grid = nav ?? DefaultMapNav.Value;
            return grid == null || grid.IsWorldWalkable(pos);
        }

        /// <summary>基于只读表现帧的建造校验（供 HUD / PlayerController 预览与提交前检查使用）。</summary>
        public static bool CanBuildAt(
            PresentationFrame frame,
            Vector2 pos,
            NavigationGrid nav = null,
            string defId = null,
            DataManager data = null)
        {
            if (frame == null) return false;
            if (!string.IsNullOrEmpty(defId))
            {
                var dm = data ?? DataManager.Instance ?? DataManager.LatestValid;
                if (dm == null || !dm.Units.TryGetValue(defId, out var def) || !IsPlayerBuildable(def))
                    return false;
            }
            if (!IsSpotWalkableAndClear(pos, nav)) return false;

            float minPointSq = MinPointDistance * MinPointDistance;
            for (int i = 0; i < frame.Points.Count; i++)
            {
                if ((frame.Points[i].Position - pos).sqrMagnitude < minPointSq)
                    return false;
            }

            float minBuildingSq = MinBuildingDistance * MinBuildingDistance;
            for (int i = 0; i < frame.Units.Count; i++)
            {
                var u = frame.Units[i];
                if (!u.IsBuilding || u.Hp <= 0f) continue;
                if ((u.Position - pos).sqrMagnitude < minBuildingSq)
                    return false;
            }
            return true;
        }

        /// <summary>基于逻辑世界状态的权威建造校验（与 GameWorld.CanBuildAt 口径完全一致）。</summary>
        public static bool CanBuildAt(GameWorld world, int ownerId, string defId, Vector2 pos)
        {
            if (world == null || world.IsOver || string.IsNullOrEmpty(defId)) return false;
            if (world.FindPlayer(ownerId) == null) return false;
            if (!world.Data.Units.TryGetValue(defId, out var def) || !IsPlayerBuildable(def))
                return false;
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.y)) return false;
            if (!MapBuilder.IsBuildSpotClear(pos)) return false;
            if (world.Nav != null && !world.Nav.IsWorldWalkable(pos)) return false;

            float minPointSq = MinPointDistance * MinPointDistance;
            var points = world.Economy.Points;
            for (int i = 0; i < points.Count; i++)
            {
                if ((points[i].Position - pos).sqrMagnitude < minPointSq)
                    return false;
            }

            float minBuildingSq = MinBuildingDistance * MinBuildingDistance;
            var alive = world.Combat.AliveUnits;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (u.IsDead || !u.IsBuilding) continue;
                if ((u.Position - pos).sqrMagnitude < minBuildingSq)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// 红警2 经典放置校验（GF-P1-05）：占地每格在地图内、无静态障碍且可通行；不压占据点/矿格；
        /// 与任何存活建筑占地矩形不重叠；（requireAdjacency 时）与己方任一存活建筑的矩形间隙 ≤ buildings.json buildRadius。
        /// 基地车展开使用 requireAdjacency=false 并忽略自身。
        /// </summary>
        public static bool CanPlaceClassic(GameWorld world, int ownerId, BuildingDef def, Vector2 pos,
            bool requireAdjacency = true, int ignoreUnitId = -1)
        {
            if (world == null || world.IsOver || def == null) return false;
            if (world.FindPlayer(ownerId) == null) return false;
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.y)) return false;

            var table = world.Data.Construction;
            float cell = table.cellWorldSize > 0f ? table.cellWorldSize : MapBuilder.NavCellSize;
            var half = new Vector2(def.FootprintW * cell * 0.5f, def.FootprintH * cell * 0.5f);

            for (int ix = 0; ix < def.FootprintW; ix++)
            {
                for (int iy = 0; iy < def.FootprintH; iy++)
                {
                    var c = pos - half + new Vector2((ix + 0.5f) * cell, (iy + 0.5f) * cell);
                    if (!MapBuilder.IsBuildSpotClear(c)) return false;
                    if (world.Nav != null && !world.Nav.IsWorldWalkable(c)) return false;
                }
            }

            float pointPad = MinPointDistance * 0.5f;
            var points = world.Economy.Points;
            for (int i = 0; i < points.Count; i++)
            {
                var d = points[i].Position - pos;
                if (Mathf.Abs(d.x) < half.x + pointPad && Mathf.Abs(d.y) < half.y + pointPad) return false;
            }

            var cells = world.Ore.Cells;
            for (int i = 0; i < cells.Count; i++)
            {
                var d = cells[i].Position - pos;
                if (Mathf.Abs(d.x) < half.x + cell * 0.5f && Mathf.Abs(d.y) < half.y + cell * 0.5f) return false;
            }

            bool adjacent = !requireAdjacency;
            var alive = world.Combat.AliveUnits;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (u.IsDead || !u.IsBuilding || u.Id == ignoreUnitId) continue;
                var other = ClassicHalfExtents(u.Def, cell);
                var d = u.Position - pos;
                float gapX = Mathf.Abs(d.x) - (half.x + other.x);
                float gapY = Mathf.Abs(d.y) - (half.y + other.y);
                if (gapX < 0f && gapY < 0f) return false;
                if (!adjacent && u.OwnerId == ownerId && Mathf.Max(gapX, gapY) <= table.buildRadius)
                    adjacent = true;
            }
            return adjacent;
        }

        /// <summary>经典建筑按 footprint 求半尺寸；无占地数据的旧建筑按 MinBuildingDistance 视为方形。</summary>
        public static Vector2 ClassicHalfExtents(UnitDef def, float cell) =>
            def is BuildingDef b
                ? new Vector2(b.FootprintW * cell * 0.5f, b.FootprintH * cell * 0.5f)
                : new Vector2(MinBuildingDistance * 0.5f, MinBuildingDistance * 0.5f);
    }
}
