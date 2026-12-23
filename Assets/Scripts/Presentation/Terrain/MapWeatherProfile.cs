using UnityEngine;

namespace GlobalFire.Presentation
{
    /// <summary>单张地图的天气与场景视觉绑定定义（纯表现层，不影响确定性模拟）。</summary>
    public readonly struct MapSceneDef
    {
        public readonly string MapId;
        public readonly string DisplayName;
        public readonly string ShortLabel;
        public readonly string DefaultWeatherId;

        public MapSceneDef(string mapId, string displayName, string shortLabel, string defaultWeatherId)
        {
            MapId = mapId;
            DisplayName = displayName;
            ShortLabel = shortLabel;
            DefaultWeatherId = defaultWeatherId;
        }
    }

    /// <summary>不同地图的差异化天气、地表 PBR 湿润度、光影与雾效预设。</summary>
    public readonly struct WeatherPreset
    {
        public readonly string Id;
        public readonly string DisplayName;
        public readonly string ShortLabel;
        public readonly Color GroundTint;
        public readonly Color RoadTint;
        public readonly Color MountainTint;
        public readonly Color RuinTint;
        public readonly Color RimTint;
        public readonly Color PadBlue;
        public readonly Color PadRed;
        public readonly Color PuddleTint;
        public readonly float SurfaceSmoothness;
        public readonly float PuddleSmoothness;
        public readonly Color SunColor;
        public readonly float SunIntensity;
        public readonly Vector3 SunEuler;
        public readonly Color AmbientSky;
        public readonly Color AmbientEquator;
        public readonly Color AmbientGround;
        public readonly Color FogColor;
        public readonly float FogDensity;
        public readonly Color CameraBg;
        public readonly float RainIntensity;
        public readonly float LightningStrength;

        public WeatherPreset(
            string id, string displayName, string shortLabel,
            Color groundTint, Color roadTint, Color mountainTint, Color ruinTint, Color rimTint,
            Color padBlue, Color padRed, Color puddleTint,
            float surfaceSmoothness, float puddleSmoothness,
            Color sunColor, float sunIntensity, Vector3 sunEuler,
            Color ambientSky, Color ambientEquator, Color ambientGround,
            Color fogColor, float fogDensity, Color cameraBg,
            float rainIntensity, float lightningStrength)
        {
            Id = id;
            DisplayName = displayName;
            ShortLabel = shortLabel;
            GroundTint = groundTint;
            RoadTint = roadTint;
            MountainTint = mountainTint;
            RuinTint = ruinTint;
            RimTint = rimTint;
            PadBlue = padBlue;
            PadRed = padRed;
            PuddleTint = puddleTint;
            SurfaceSmoothness = surfaceSmoothness;
            PuddleSmoothness = puddleSmoothness;
            SunColor = sunColor;
            SunIntensity = sunIntensity;
            SunEuler = sunEuler;
            AmbientSky = ambientSky;
            AmbientEquator = ambientEquator;
            AmbientGround = ambientGround;
            FogColor = fogColor;
            FogDensity = fogDensity;
            CameraBg = cameraBg;
            RainIntensity = rainIntensity;
            LightningStrength = lightningStrength;
        }
    }

    /// <summary>多地图天气目录：不同地图默认对应各自专属天气与光影场景。</summary>
    public static class MapWeatherCatalog
    {
        public static readonly MapSceneDef[] Maps =
        {
            new("mediterranean_sun", "阳光海岸 · 晴朗午后", "阳光海岸", "sunny_coast"),
            new("iron_storm_basin", "铁幕盆地 · 暴风雷电", "铁幕雷暴", "storm_thunder"),
            new("nordic_drizzle_port", "北海港湾 · 阴云微雨", "北海微雨", "overcast_drizzle"),
            new("crimson_dusk_ridge", "烽火高地 · 黄昏硝烟", "落日烽火", "dusk_ember"),
        };

        public static readonly WeatherPreset[] Weathers =
        {
            // 1. 方案 A：明快午后日光次时代 2.5D 写实
            new(
                "sunny_coast", "午后日光", "晴朗",
                new Color32(168, 164, 112, 255),
                new Color32(206, 184, 132, 255),
                new Color32(84, 92, 86, 255),
                new Color32(126, 120, 108, 255),
                new Color32(42, 54, 62, 255),
                new Color32(214, 208, 192, 255),
                new Color32(206, 188, 176, 255),
                new Color32(62, 118, 146, 196),
                0.24f, 0.72f,
                new Color32(255, 244, 214, 255), 1.38f, new Vector3(48f, -34f, 0f),
                new Color32(158, 194, 228, 255),
                new Color32(142, 152, 136, 255),
                new Color32(72, 76, 62, 255),
                new Color32(168, 194, 212, 255), 0.00018f,
                new Color32(28, 56, 82, 255),
                0f, 0f
            ),
            // 2. 暴风雨泥泞雷电大战场（对标 CEO 提供的 3 张雷雨红警大片 & HBK08）
            new(
                "storm_thunder", "暴风雷电", "雷暴",
                new Color32(58, 64, 56, 255),
                new Color32(82, 78, 68, 255),
                new Color32(48, 56, 62, 255),
                new Color32(68, 72, 76, 255),
                new Color32(24, 30, 38, 255),
                new Color32(60, 74, 88, 255),
                new Color32(78, 60, 62, 255),
                new Color32(38, 58, 78, 232),
                0.56f, 0.92f,
                new Color32(168, 198, 234, 255), 0.88f, new Vector3(54f, -22f, 0f),
                new Color32(72, 92, 118, 255),
                new Color32(52, 62, 72, 255),
                new Color32(30, 34, 38, 255),
                new Color32(42, 54, 68, 255), 0.00055f,
                new Color32(14, 20, 30, 255),
                1.0f, 1.0f
            ),
            // 3. 阴云微雨港口（冷灰高辨识度湿润地面）
            new(
                "overcast_drizzle", "阴云微雨", "微雨",
                new Color32(80, 92, 76, 255),
                new Color32(126, 122, 108, 255),
                new Color32(64, 72, 74, 255),
                new Color32(94, 96, 94, 255),
                new Color32(34, 42, 48, 255),
                new Color32(78, 94, 108, 255),
                new Color32(98, 78, 76, 255),
                new Color32(52, 74, 92, 212),
                0.44f, 0.84f,
                new Color32(204, 218, 232, 255), 1.05f, new Vector3(52f, -28f, 0f),
                new Color32(114, 130, 146, 255),
                new Color32(92, 100, 104, 255),
                new Color32(48, 52, 54, 255),
                new Color32(96, 110, 122, 255), 0.00036f,
                new Color32(22, 30, 40, 255),
                0.55f, 0f
            ),
            // 4. 黄昏硝烟高地（低角度暖金落日长影）
            new(
                "dusk_ember", "黄昏硝烟", "黄昏",
                new Color32(102, 92, 68, 255),
                new Color32(174, 136, 92, 255),
                new Color32(76, 68, 66, 255),
                new Color32(112, 94, 82, 255),
                new Color32(42, 34, 38, 255),
                new Color32(84, 90, 106, 255),
                new Color32(126, 82, 70, 255),
                new Color32(112, 84, 66, 180),
                0.30f, 0.78f,
                new Color32(255, 178, 108, 255), 1.24f, new Vector3(32f, -58f, 0f),
                new Color32(174, 122, 94, 255),
                new Color32(122, 88, 74, 255),
                new Color32(52, 42, 44, 255),
                new Color32(138, 96, 76, 255), 0.00034f,
                new Color32(38, 24, 28, 255),
                0f, 0f
            ),
        };

        public static MapSceneDef GetMap(string mapId)
        {
            if (!string.IsNullOrEmpty(mapId))
            {
                for (int i = 0; i < Maps.Length; i++)
                    if (Maps[i].MapId == mapId) return Maps[i];
            }
            return Maps[0];
        }

        public static WeatherPreset GetWeather(string weatherId)
        {
            if (!string.IsNullOrEmpty(weatherId))
            {
                for (int i = 0; i < Weathers.Length; i++)
                    if (Weathers[i].Id == weatherId) return Weathers[i];
            }
            return Weathers[0];
        }

        public static string NextWeatherId(string currentId)
        {
            for (int i = 0; i < Weathers.Length; i++)
                if (Weathers[i].Id == currentId)
                    return Weathers[(i + 1) % Weathers.Length].Id;
            return Weathers[0].Id;
        }
    }
}
