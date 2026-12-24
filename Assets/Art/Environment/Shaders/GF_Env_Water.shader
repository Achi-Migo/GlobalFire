// 经典模式水面：控制图 1.R 水深决定岸线形状（不规则海岸）、浅滩→深水渐变、岸边白沫；
// 双层滚动波纹法线 + HDRI 天空等距柱状图反射 + 太阳高光。半透明，浅滩可透出湿沙。
Shader "GlobalFire/Env/Water"
{
    Properties
    {
        _Control1 ("Control 1 (water depth in R)", 2D) = "black" {}
        [Normal] _WaveN ("Wave normal", 2D) = "bump" {}
        _SkyTex ("Sky equirect (LDR)", 2D) = "gray" {}
        _Shallow ("Shallow color", Color) = (0.24, 0.52, 0.50, 1)
        _Deep ("Deep color", Color) = (0.08, 0.24, 0.34, 1)
        _Foam ("Foam color", Color) = (0.92, 0.95, 0.92, 1)
        _WaveTiling ("Wave tiling (a, b)", Vector) = (0.030, 0.013, 0, 0)
        _WaveSpeed ("Wave speed (a.xy, b.xy)", Vector) = (0.012, 0.007, -0.006, 0.010)
        _Reflect ("Sky reflection", Range(0, 1.5)) = 0.95
        _WaveStrength ("Wave normal strength", Range(0, 2)) = 0.7
        _ShoreFade ("Shore alpha band", Range(0.01, 0.5)) = 0.10
        _FoamBand ("Foam band", Range(0.01, 0.5)) = 0.09
        _WaterTime ("Time (driven by script)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-50" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Shallow; half4 _Deep; half4 _Foam;
                float4 _WaveTiling; float4 _WaveSpeed;
                half _Reflect; half _WaveStrength; half _ShoreFade; half _FoamBand; float _WaterTime;
            CBUFFER_END
            #include "GF_EnvCommon.hlsl"

            TEXTURE2D(_Control1); SAMPLER(sampler_Control1);
            TEXTURE2D(_WaveN); SAMPLER(sampler_WaveN);
            TEXTURE2D(_SkyTex); SAMPLER(sampler_SkyTex);

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half fogCoord : TEXCOORD1; };

            Varyings Vert(Attributes i)
            {
                Varyings o = (Varyings)0;
                VertexPositionInputs p = GetVertexPositionInputs(i.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS; o.fogCoord = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 w = i.positionWS.xz;
                half depth = SAMPLE_TEXTURE2D(_Control1, sampler_Control1, GFMapUV(i.positionWS)).r;
                clip(depth - 0.004h);
                float t = _WaterTime;
                half3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D(_WaveN, sampler_WaveN, w * _WaveTiling.x + _WaveSpeed.xy * t), _WaveStrength);
                half3 n2 = UnpackNormalScale(SAMPLE_TEXTURE2D(_WaveN, sampler_WaveN, w * _WaveTiling.y + _WaveSpeed.zw * t), _WaveStrength);
                half3 nTS = normalize(half3(n1.xy + n2.xy, n1.z * n2.z));
                half3 nWS = normalize(half3(nTS.x, nTS.z, nTS.y));

                half3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 R = reflect(-V, nWS);
                float2 skyUV = float2(atan2(R.x, R.z) * (0.5 * INV_PI) + 0.5, saturate(asin(clamp(R.y, -1.0, 1.0)) * INV_PI + 0.5));
                half3 sky = SAMPLE_TEXTURE2D(_SkyTex, sampler_SkyTex, skyUV).rgb;
                half fres = 0.18h + 0.82h * pow(1.0h - saturate(dot(nWS, V)), 4.0h);

                half dd = smoothstep(0.0h, 0.75h, depth);
                half3 body = lerp(_Shallow.rgb, _Deep.rgb, dd);

                float4 sc = TransformWorldToShadowCoord(i.positionWS);
                Light L = GetMainLight(sc);
                half shadow = L.shadowAttenuation;
                half ndl = saturate(dot(nWS, L.direction));
                half3 amb = SampleSH(half3(0, 1, 0));
                half3 col = body * (amb * 0.9h + L.color * (0.35h + 0.45h * ndl) * lerp(0.55h, 1.0h, shadow));
                col = lerp(col, sky, saturate(fres * _Reflect));
                half3 H = normalize(L.direction + V);
                half spec = pow(saturate(dot(nWS, H)), 180.0h) * 3.0h * shadow;
                col += L.color * spec;

                // 岸边白沫：水深很浅处，带噪声的动态泡沫线
                half foamNoise = (half)GFNoise(w * 0.12 + float2(t * 0.25, -t * 0.18)) * 0.6h + (n1.x * 0.5h + 0.5h) * 0.4h;
                half foamEdge = 1.0h - smoothstep(0.0h, _FoamBand, depth);
                half foam = saturate(foamEdge * 1.6h - foamNoise * 0.9h);
                foam = max(foam, saturate((1.0h - smoothstep(0.0h, _FoamBand * 0.35h, depth)) * 1.2h));
                col = lerp(col, _Foam.rgb * (amb + L.color * 0.8h), foam * 0.85h);

                half alpha = saturate(smoothstep(0.0h, _ShoreFade, depth) * 0.75h + dd * 0.25h + foam * 0.5h);
                col = GFEnvGrade(col);
                col = MixFog(col, i.fogCoord);
                return half4(col, saturate(alpha));
            }
            ENDHLSL
        }
    }
    FallBack Off
}
