// 经典模式环境精灵（Poly Haven 树木在 Blender 里按 30°/45° 斜视角预渲染的固有色 + 法线）：
// 正对相机的四边形，alpha 裁剪；游戏内实时打光（与单位同一太阳）；投影 pass 把四边形绕地面线立直，影子从树根长出。
Shader "GlobalFire/Env/Sprite"
{
    Properties
    {
        [MainTexture] _BaseMap ("Albedo (A = coverage)", 2D) = "white" {}
        [Normal] _NormalMap ("Normal (sprite tangent space)", 2D) = "bump" {}
        [MainColor] _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _Cutoff ("Alpha cutoff", Range(0.05, 0.95)) = 0.45
        _GroundLift ("Lift toward camera (depth only)", Float) = 0
        _Translucency ("Leaf translucency", Range(0, 1)) = 0.35
        _Grade ("Environment grade amount", Range(0, 1)) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half _Cutoff;
            float _GroundLift;
            half _Translucency;
            half _Grade;
        CBUFFER_END
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

        inline float3 GFLift(float3 positionWS)
        {
            float3 toCam = unity_OrthoParams.w > 0.5 ? UNITY_MATRIX_V[2].xyz : normalize(_WorldSpaceCameraPos - positionWS);
            return positionWS + toCam * _GroundLift;
        }
        inline float3 GFStandUp(float3 positionWS)
        {
            float3 up = normalize(TransformObjectToWorldDir(float3(0, 1, 0)));
            if (up.y < 0.2) return positionWS;
            float b = positionWS.y / up.y;
            return float3(positionWS.x - b * up.x, b, positionWS.z - b * up.z);
        }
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
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "GF_EnvCommon.hlsl"
            TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1;
                half3 rightWS : TEXCOORD2; half3 upWS : TEXCOORD3; half3 backWS : TEXCOORD4; half fogCoord : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes i)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_TRANSFER_INSTANCE_ID(i, o);
                float3 pw = TransformObjectToWorld(i.positionOS.xyz);
                o.positionWS = pw;
                o.positionCS = TransformWorldToHClip(GFLift(pw));
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                o.rightWS = normalize(TransformObjectToWorldDir(float3(1, 0, 0)));
                o.upWS = normalize(TransformObjectToWorldDir(float3(0, 1, 0)));
                o.backWS = normalize(TransformObjectToWorldDir(float3(0, 0, -1)));
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half4 a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                clip(a.a - _Cutoff);
                half3 nTS = UnpackNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, i.uv));
                half3 nWS = normalize(i.rightWS * nTS.x + i.upWS * nTS.y + i.backWS * nTS.z);
                half3 albedo = a.rgb * _BaseColor.rgb;
                // 阴影坐标取地面立直后的位置，避免整棵树被自己的影子盖住
                float3 shadowPos = i.positionWS;
                InputData d = GFInputData(shadowPos, nWS, i.positionCS, i.fogCoord);
                half3 col = GFLit(d, albedo, 0.08h, 1.0h, half3(0, 0, 0));
                // 叶片透光：背光面补一点主光色
                Light L = GetMainLight();
                col += albedo * L.color * _Translucency * saturate(-dot(nWS, L.direction)) * 0.5h;
                col = lerp(col, GFEnvGrade(col), _Grade);
                col = MixFog(col, i.fogCoord);
                return half4(col, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex VertShadow
            #pragma fragment FragShadow
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            float3 _LightPosition;
            struct A { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V2F { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            V2F VertShadow(A i)
            {
                V2F o;
                UNITY_SETUP_INSTANCE_ID(i);
                float3 pw = GFStandUp(TransformObjectToWorld(i.positionOS.xyz));
                float3 nw = normalize(TransformObjectToWorldDir(float3(0, 0, -1)));
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 ld = normalize(_LightPosition - pw);
                #else
                    float3 ld = _LightDirection;
                #endif
                float4 cs = TransformWorldToHClip(ApplyShadowBias(pw, nw, ld));
                #if UNITY_REVERSED_Z
                    cs.z = min(cs.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    cs.z = max(cs.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                o.positionCS = cs;
                o.uv = TRANSFORM_TEX(i.uv, _BaseMap);
                return o;
            }
            half4 FragShadow(V2F i) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a - _Cutoff);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask 0 Cull Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex V
            #pragma fragment F
            #pragma multi_compile_instancing
            struct A { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V2F { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            V2F V(A i) { V2F o; UNITY_SETUP_INSTANCE_ID(i); o.positionCS = TransformWorldToHClip(GFLift(TransformObjectToWorld(i.positionOS.xyz))); o.uv = TRANSFORM_TEX(i.uv, _BaseMap); return o; }
            half4 F(V2F i) : SV_Target { clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a - _Cutoff); return 0; }
            ENDHLSL
        }
    }
    FallBack Off
}
