// 经典模式地表：6 层 Poly Haven CC0 材质（草地 A/B、泥地、沙滩、碎石、矿渍）按 CPU 生成的控制图做高度混合。
// 控制图 0：R 泥地 G 沙滩 B 碎石 A 矿渍；控制图 1：R 水深 G 接触暗部(AO) B 宏观变化 A 湿润。
Shader "GlobalFire/Env/TerrainSplat"
{
    Properties
    {
        _Control0 ("Control 0 (dirt, sand, rock, ore)", 2D) = "black" {}
        _Control1 ("Control 1 (water, ao, macro, wet)", 2D) = "black" {}
        _GrassA ("Grass A (RGB + height)", 2D) = "gray" {}
        _GrassB ("Grass B (RGB + height)", 2D) = "gray" {}
        _Dirt ("Dirt (RGB + height)", 2D) = "gray" {}
        _Sand ("Sand (RGB + height)", 2D) = "gray" {}
        _Rock ("Rock (RGB + height)", 2D) = "gray" {}
        _Ore ("Ore ground (RGB + height)", 2D) = "gray" {}
        [Normal] _GrassN ("Grass normal", 2D) = "bump" {}
        [Normal] _DirtN ("Dirt normal", 2D) = "bump" {}
        [Normal] _SandN ("Sand normal", 2D) = "bump" {}
        [Normal] _RockN ("Rock normal", 2D) = "bump" {}
        _TileA ("World tiling (grassA, grassB, dirt, sand)", Vector) = (0.0105, 0.0082, 0.0095, 0.012)
        _TileB ("World tiling (rock, ore, macro, detail)", Vector) = (0.011, 0.016, 0.0019, 0.11)
        _NormalStrength ("Normal strength", Range(0, 2)) = 1.35
        _BlendSharpness ("Height blend sharpness", Range(0.02, 1)) = 0.18
        _MacroStrength ("Macro variation", Range(0, 1)) = 0.55
        _Tint ("Global tint", Color) = (1, 1, 1, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry-10" "RenderPipeline" = "UniversalPipeline" }
        LOD 300

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _TileA;
            float4 _TileB;
            half4 _Tint;
            half _NormalStrength;
            half _BlendSharpness;
            half _MacroStrength;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            #include "GF_EnvCommon.hlsl"

            TEXTURE2D(_Control0); TEXTURE2D(_Control1);
            SAMPLER(sampler_Control0);
            TEXTURE2D(_GrassA); TEXTURE2D(_GrassB); TEXTURE2D(_Dirt); TEXTURE2D(_Sand); TEXTURE2D(_Rock); TEXTURE2D(_Ore);
            TEXTURE2D(_GrassN); TEXTURE2D(_DirtN); TEXTURE2D(_SandN); TEXTURE2D(_RockN);
            SAMPLER(sampler_GrassA);

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half fogCoord : TEXCOORD1;
            };

            Varyings Vert(Attributes i)
            {
                Varyings o = (Varyings)0;
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.fogCoord = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            // 旋转一层的采样坐标，打破多层同向平铺的网格感
            inline float2 Rot(float2 uv, float a) { float s = sin(a), c = cos(a); return float2(uv.x * c - uv.y * s, uv.x * s + uv.y * c); }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 w = i.positionWS.xz;
                float2 muv = GFMapUV(i.positionWS);
                half4 c0 = SAMPLE_TEXTURE2D(_Control0, sampler_Control0, muv);
                half4 c1 = SAMPLE_TEXTURE2D(_Control1, sampler_Control0, muv);

                float2 uvGA = w * _TileA.x;
                float2 uvGB = Rot(w, 0.9) * _TileA.y;
                float2 uvD = Rot(w, 0.4) * _TileA.z;
                float2 uvS = Rot(w, -0.6) * _TileA.w;
                float2 uvR = Rot(w, 1.3) * _TileB.x;
                float2 uvO = Rot(w, -1.1) * _TileB.y;

                half4 gA = SAMPLE_TEXTURE2D(_GrassA, sampler_GrassA, uvGA);
                half4 gB = SAMPLE_TEXTURE2D(_GrassB, sampler_GrassA, uvGB);
                half4 dI = SAMPLE_TEXTURE2D(_Dirt, sampler_GrassA, uvD);
                half4 sA = SAMPLE_TEXTURE2D(_Sand, sampler_GrassA, uvS);
                half4 rK = SAMPLE_TEXTURE2D(_Rock, sampler_GrassA, uvR);
                half4 oR = SAMPLE_TEXTURE2D(_Ore, sampler_GrassA, uvO);

                // 宏观变化（CPU 低频噪声 + GPU 中频噪声）：草地 A/B 混合与大块明暗
                half macro = c1.b;
                half mid = (half)GFNoise(w * _TileB.z * 6.0);
                half grassMix = saturate((macro * 0.7h + mid * 0.6h - 0.45h) * 2.2h);
                half4 grass = lerp(gA, gB, grassMix);
                // 草地降饱和 + 低频干草斑（橄榄 / 赭黄），避免整片荧光绿地毯
                half gl = dot(grass.rgb, half3(0.299h, 0.587h, 0.114h));
                grass.rgb = lerp(grass.rgb, gl.xxx * half3(1.02h, 1.08h, 0.80h), 0.22h) * 0.90h;
                half dryN = (half)GFNoise(w * 0.0023 + 17.0) * 0.65h + mid * 0.35h;
                half dry = saturate((dryN - 0.52h) * 3.0h);
                grass.rgb = lerp(grass.rgb, gl.xxx * half3(1.22h, 1.06h, 0.62h), dry * 0.55h);
                half lush = saturate((0.40h - dryN) * 3.0h);
                grass.rgb *= lerp(1.0h, 0.80h, lush);

                // 高度混合：权重 + 各层高度，取最高者附近的软带
                half wD = c0.r, wS = c0.g, wR = c0.b, wO = c0.a;
                half wG = saturate(1.0h - (wD + wS + wR + wO));
                half hG = grass.a + wG * 1.2h, hD = dI.a + wD * 1.2h, hS = sA.a + wS * 1.2h, hR = rK.a + wR * 1.2h, hO = oR.a + wO * 1.2h;
                half hMax = max(max(max(hG, hD), max(hS, hR)), hO) - _BlendSharpness;
                half bG = max(hG - hMax, 0.0h) * step(0.001h, wG);
                half bD = max(hD - hMax, 0.0h) * step(0.001h, wD);
                half bS = max(hS - hMax, 0.0h) * step(0.001h, wS);
                half bR = max(hR - hMax, 0.0h) * step(0.001h, wR);
                half bO = max(hO - hMax, 0.0h) * step(0.001h, wO);
                half bSum = max(bG + bD + bS + bR + bO, 1e-4h);
                bG /= bSum; bD /= bSum; bS /= bSum; bR /= bSum; bO /= bSum;

                half3 albedo = grass.rgb * bG + dI.rgb * bD + sA.rgb * bS + rK.rgb * bR + oR.rgb * bO;
                half height = grass.a * bG + dI.a * bD + sA.a * bS + rK.a * bR + oR.a * bO;

                half3 nG = UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassN, sampler_GrassA, uvGA), _NormalStrength);
                half3 nD = UnpackNormalScale(SAMPLE_TEXTURE2D(_DirtN, sampler_GrassA, uvD), _NormalStrength);
                half3 nS = UnpackNormalScale(SAMPLE_TEXTURE2D(_SandN, sampler_GrassA, uvS), _NormalStrength * 0.8h);
                half3 nR = UnpackNormalScale(SAMPLE_TEXTURE2D(_RockN, sampler_GrassA, uvR), _NormalStrength * 1.2h);
                half3 nTS = normalize(nG * bG + nD * (bD + bO) + nS * bS + nR * bR);
                half3 nWS = normalize(half3(nTS.x, nTS.z, nTS.y));

                // 宏观明暗 + 色相轻摆（大面积不呆板）+ 高度腔体暗部（笔触立体感）
                half macroShade = lerp(1.0h, 0.78h + 0.36h * macro, _MacroStrength);
                albedo *= macroShade;
                albedo = lerp(albedo, albedo * half3(1.06h, 1.0h, 0.86h), (mid - 0.5h) * 0.5h * bG);
                half cavity = lerp(0.72h, 1.04h, saturate(height * 1.4h));
                // 湿润（岸线）：变暗、略提光滑度；接触暗部（悬崖脚）
                half wet = c1.a;
                albedo *= lerp(1.0h, 0.62h, wet);
                half ao = (1.0h - c1.g * 0.6h) * cavity;
                albedo *= _Tint.rgb;

                InputData d = GFInputData(i.positionWS, nWS, i.positionCS, i.fogCoord);
                half smooth = lerp(0.08h, 0.45h, wet) + bS * 0.05h;
                half3 col = GFLit(d, albedo, smooth, ao, half3(0, 0, 0));
                col = GFEnvGrade(col);
                col = MixFog(col, i.fogCoord);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask 0
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex V
            #pragma fragment F
            struct A { float4 positionOS : POSITION; };
            float4 V(A i) : SV_POSITION { return TransformObjectToHClip(i.positionOS.xyz); }
            half4 F() : SV_Target { return 0; }
            ENDHLSL
        }
    }
    FallBack Off
}
