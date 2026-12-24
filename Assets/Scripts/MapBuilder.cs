using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Economy;
using GlobalFire.Nav;

namespace GlobalFire
{
    public static class MapBuilder
    {
        public const float MapSize = 2048f;
        public const float Half = 1024f;

        public static List<CapturePoint> Build(GameWorld world)
        {
            var eco = world.Economy;

            // ---- 参照红警2 的资源分布原则 ----
            // 1. 主基地资源：紧贴 HQ，保证开局采集效率（SpawnResourceBias 偏向本方）
            // 2. 近点扩张：距 HQ 约 250 单位，第一个分矿
            // 3. 中央争夺点：超级油井，等价 RA2 中央宝石矿
            // 4. 远端扩张：靠近信标，鼓励向中路推进
            // 全部关于原点 180° 旋转对称（EnforceSymmetry = 2）

            // 超级油井（地图正中，双方等距争夺）
            eco.AddPoint(StructureKind.OilRig, Vector2.zero, 14f);

            for (int side = 0; side < 2; side++)
            {
                var s = side == 0 ? 1f : -1f;      // side 0 = 左下，side 1 = 右上

                // 主基地资源点：HQ 旁，靠近己方后墙
                eco.AddPoint(StructureKind.Expansion,
                    new Vector2(s * -20f, s * -640f), 10f);

                // 近点扩张：斜向中路，避开 (±300,±300) 废墟障碍，形成第一个争夺焦点
                eco.AddPoint(StructureKind.Expansion,
                    new Vector2(s * -400f, s * -180f), 10f);

                // 远端扩张：贴近上路/下路信标区
                eco.AddPoint(StructureKind.Expansion,
                    new Vector2(s * 60f, s * -760f), 10f);
            }

            // 三路信标（西路/中路南北/东路），错开中央油井且严格关于原点 180° 旋转对称
            // 西路高地信标 & 东路废墟信标（互补对称）
            eco.AddPoint(StructureKind.Beacon, new Vector2(-320f, -120f), 12f);
            eco.AddPoint(StructureKind.Beacon, new Vector2(320f, 120f), 12f);
            // 中路平原信标（南北分立，错开中央超级油井）
            eco.AddPoint(StructureKind.Beacon, new Vector2(0f, -340f), 12f);
            eco.AddPoint(StructureKind.Beacon, new Vector2(0f, 340f), 12f);

            if (world.Ore.Enabled) BuildOreFields(world);

            return eco.Points;
        }

        /// <summary>建造落位空间初筛（边界与静态障碍检查，供逻辑与 UI 预览复用）。</summary>
        /// <summary>classic_ra2 矿区：每方基地附近一片矿石，中线两侧各一片宝石矿（180° 对称）。</summary>
        public static void BuildOreFields(GameWorld world)
        {
            var ore = world.Ore;
            for (int side = 0; side < 2; side++)
            {
                var s = side == 0 ? 1f : -1f;
                AddOrePatch(ore, new Vector2(s * -300f, s * -700f), gem: false);
                AddOrePatch(ore, new Vector2(s * 360f, s * -40f), gem: true);
            }
        }

        static void AddOrePatch(OreFieldSystem ore, Vector2 center, bool gem)
        {
            const float spacing = 8f;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    ore.AddCell(center + new Vector2(dx * spacing, dy * spacing), gem);
        }

        public static bool IsBuildSpotClear(Vector2 pos)
        {
            if (Mathf.Abs(pos.x) > Half - 24f || Mathf.Abs(pos.y) > Half - 24f)
                return false;
            return !PointBlockedByObstacle(pos, 14f);
        }

        /// <summary>180 度旋转对称校验：每个点必须存在关于原点对称的同类点位。</summary>
        public static (bool ok, string detail) VerifySymmetry(IReadOnlyList<CapturePoint> points, float tol = 5f)
        {
            foreach (var p in points)
            {
                var mirror = -p.Position;
                bool found = false;
                foreach (var q in points)
                {
                    if (q.Kind != p.Kind) continue;
                    if ((q.Position - mirror).magnitude <= tol) { found = true; break; }
                }
                if (!found)
                    return (false, $"{p.Kind}@{p.Position} 缺少对称点位 {mirror}");
            }
            return (true, $"{points.Count} 个点位全部通过 180° 对称校验");
        }

        public static Vector2 PlayerHq(int playerId) => playerId == 0
            ? new Vector2(-120f, -800f)
            : new Vector2(120f, 800f);

        public static Vector2 PlayerSpawn(int playerId) => playerId == 0
            ? new Vector2(-60f, -700f)
            : new Vector2(60f, 700f);

        // ------------------------------------------------ 导航与障碍

        /// <summary>栅格边长：1 格 = 8 世界单位。2048 地图 → 256×256 格。</summary>
        public const float NavCellSize = 8f;

        /// <summary>
        /// 地图静态障碍。参照红警2 的地形语言：
        /// - 山脉（Mountain）：成片不可通行，构成天然分路
        /// - 废墟（Ruins）：小块可绕行，提供掩护
        /// - 中央区留空（CentralSpawnReservationFraction）：保证中路可直接对穿
        ///
        /// 铁律：所有障碍关于原点 180° 旋转对称（EnforceSymmetry = 2），
        /// 由 NavigationTests.地图障碍关于原点180度对称 守门，且不得压住任何点位。
        /// </summary>
        /// <summary>地图上的静态障碍（山脉/废墟），全部关于原点 180° 对称。</summary>
        public static readonly (Vector2 center, Vector2 size)[] Obstacles =
        {
            // 上路山脉（成对对称）
            (new Vector2(-260f,  260f), new Vector2(180f, 120f)),
            (new Vector2( 260f, -260f), new Vector2(180f, 120f)),
            // 下路废墟
            (new Vector2( 300f,  300f), new Vector2(140f, 140f)),
            (new Vector2(-300f, -300f), new Vector2(140f, 140f)),
            // 中路夹口，制造绕行
            (new Vector2(-200f,   40f), new Vector2(120f, 160f)),
            (new Vector2( 200f,  -40f), new Vector2(120f, 160f)),
        };

        /// <summary>任意点位是否被障碍覆盖（构建时自检用）。</summary>
        public static bool PointBlockedByObstacle(Vector2 point, float padding = 10f)
        {
            foreach (var (c, sz) in Obstacles)
            {
                if (Mathf.Abs(point.x - c.x) <= sz.x * 0.5f + padding &&
                    Mathf.Abs(point.y - c.y) <= sz.y * 0.5f + padding)
                    return true;
            }
            return false;
        }

        /// <summary>所有点位（不含 HQ）都被障碍压住时返回问题列表。</summary>
        public static List<string> ValidateLayout(List<CapturePoint> points)
        {
            var issues = new List<string>();
            foreach (var p in points)
                if (PointBlockedByObstacle(p.Position))
                    issues.Add($"{p.Kind}@{p.Position} 被障碍覆盖");

            foreach (var id in new[] { 0, 1 })
                if (PointBlockedByObstacle(PlayerHq(id)))
                    issues.Add($"HQ{id} 被障碍覆盖");

            return issues;
        }

        /// <summary>建立与该地图匹配的导航栅格（含障碍）。</summary>
        public static NavigationGrid BuildNav()
        {
            var half = Half;      // 1024
            var cells = Mathf.RoundToInt(MapSize / NavCellSize);   // 256
            var grid = new NavigationGrid(
                new Vector2(-half, -half), cells, cells, NavCellSize);

            // 四周留一圈边界，防止单位跑出地图
            for (int i = 0; i < cells; i++)
            {
                grid.SetBlocked(i, 0, true);
                grid.SetBlocked(i, cells - 1, true);
                grid.SetBlocked(0, i, true);
                grid.SetBlocked(cells - 1, i, true);
            }

            foreach (var (center, size) in Obstacles)
                grid.BlockRect(center, size);

            return grid;
        }

        /// <summary>建立地图并同时启用寻路。</summary>
        public static List<CapturePoint> BuildWithNav(GameWorld world, out NavigationGrid nav)
        {
            var points = Build(world);
            var issues = ValidateLayout(points);
            if (issues.Count > 0)
                throw new System.InvalidOperationException("地图布局非法: " + string.Join("; ", issues));
            nav = BuildNav();
            world.EnableNavigation(nav);
            return points;
        }
    }
}
