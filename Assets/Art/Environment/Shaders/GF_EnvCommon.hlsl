// GlobalFire 经典模式环境着色公共函数（地表 / 水面 / 道具共用）。只依赖 URP ShaderLibrary。
#ifndef GF_ENV_COMMON_INCLUDED
#define GF_ENV_COMMON_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

// 环境全局参数（TerrainView 用 Shader.SetGlobal* 设置；未设置时为 0 → 函数内取默认值）
float4 _GFEnvGrade;      // x 饱和度增量, y 暖色强度, z 暗部冷色强度, w 对比度增量
float4 _GFEnvMapRect;    // xy = 地图最小角 (x,z)，zw = 1 / 尺寸

inline float2 GFMapUV(float3 positionWS) { return (positionWS.xz - _GFEnvMapRect.xy) * _GFEnvMapRect.zw; }

// 红警2式“预渲染手绘”调色：提饱和、亮部偏暖、暗部偏冷紫，轻微 S 曲线。只作用于环境（单位保持原色，更跳）。
inline half3 GFEnvGrade(half3 c)
{
    half sat = 1.0h + _GFEnvGrade.x;
    half warm = _GFEnvGrade.y;
    half cool = _GFEnvGrade.z;
    half con = 1.0h + _GFEnvGrade.w;
    half l = dot(c, half3(0.299h, 0.587h, 0.114h));
    c = lerp(l.xxx, c, sat);
    half hi = smoothstep(0.25h, 0.9h, l);
    c *= lerp(half3(1.0h - cool * 0.10h, 1.0h - cool * 0.04h, 1.0h + cool * 0.10h), half3(1.0h + warm * 0.08h, 1.0h + warm * 0.03h, 1.0h - warm * 0.07h), hi);
    c = max(0.0h, (c - 0.5h) * con + 0.5h);
    return c;
}

inline InputData GFInputData(float3 positionWS, half3 normalWS, float4 positionCS, half fogCoord)
{
    InputData d = (InputData)0;
    d.positionWS = positionWS;
    d.normalWS = normalWS;
    d.viewDirectionWS = GetWorldSpaceNormalizeViewDir(positionWS);
    #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
        d.shadowCoord = TransformWorldToShadowCoord(positionWS);
    #else
        d.shadowCoord = float4(0, 0, 0, 0);
    #endif
    d.fogCoord = fogCoord;
    d.bakedGI = SampleSH(normalWS);
    d.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(positionCS);
    d.shadowMask = half4(1, 1, 1, 1);
    return d;
}

inline half3 GFLit(InputData d, half3 albedo, half smoothness, half occlusion, half3 emission)
{
    SurfaceData s = (SurfaceData)0;
    s.albedo = albedo;
    s.alpha = 1.0h;
    s.metallic = 0.0h;
    s.smoothness = smoothness;
    s.specular = half3(0, 0, 0);
    s.normalTS = half3(0, 0, 1);
    s.occlusion = occlusion;
    s.emission = emission;
    return UniversalFragmentPBR(d, s).rgb;
}

// 2D 值噪声（确定性，纯 GPU，不涉及模拟随机）
inline float GFHash(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
inline float GFNoise(float2 p)
{
    float2 i = floor(p); float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(GFHash(i), GFHash(i + float2(1, 0)), u.x), lerp(GFHash(i + float2(0, 1)), GFHash(i + float2(1, 1)), u.x), u.y);
}

#endif
