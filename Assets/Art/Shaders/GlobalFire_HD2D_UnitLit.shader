Shader "GlobalFire/HD2D/UnitLit"
{
    Properties
    {
        [MainTexture] _BaseMap ("Albedo Atlas (RGBA)", 2D) = "white" {}
        [Normal] _NormalMap ("Normal Atlas (Tangent Space)", 2D) = "bump" {}
        _MSTEMap ("MSTE Mask (R:Metal G:Smooth B:Team A:Emissive)", 2D) = "black" {}

        [MainColor] _BaseColor ("Base Tint", Color) = (1, 1, 1, 1)
        _TeamColor ("Team Color", Color) = (0.18, 0.52, 0.96, 1)
        _TeamColorStrength ("Team Color Strength", Range(0, 1.5)) = 1.0

        // (scaleX, scaleY, offsetX, offsetY) driven per-unit via MaterialPropertyBlock
        _FrameUV ("Frame UV Rect", Vector) = (1, 1, 0, 0)

        _NormalStrength ("Normal Strength", Range(0, 2)) = 1.0
        _MetallicScale ("Metallic Scale", Range(0, 1)) = 1.0
        _SmoothnessScale ("Smoothness Scale", Range(0, 1)) = 1.0

        [HDR] _EmissiveColor ("Emissive Tint", Color) = (1, 1, 1, 1)
        _EmissiveIntensity ("Emissive Intensity", Range(0, 8)) = 2.2

        _HitFlash ("Hit Flash", Range(0, 1)) = 0.0
        _DamageLevel ("Damage Level", Range(0, 1)) = 0.0
        _Cutoff ("Alpha Cutoff", Range(0.01, 0.99)) = 0.5
        [HideInInspector] _GroundLift ("Ground Lift (set per renderer)", Float) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }
        LOD 300
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);   SAMPLER(sampler_BaseMap);
        TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);
        TEXTURE2D(_MSTEMap);   SAMPLER(sampler_MSTEMap);

        // SRP Batcher compatible constant buffer (identical layout across all passes)
        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4  _BaseColor;
            half4  _TeamColor;
            half4  _EmissiveColor;
            float4 _FrameUV;
            half   _TeamColorStrength;
            half   _NormalStrength;
            half   _MetallicScale;
            half   _SmoothnessScale;
            half   _EmissiveIntensity;
            half   _HitFlash;
            half   _DamageLevel;
            half   _Cutoff;
            float  _GroundLift;
        CBUFFER_END

        inline float2 ComputeAtlasUV(float2 rawUV)
        {
            return rawUV * _FrameUV.xy + _FrameUV.zw;
        }

        // 正对相机的 billboard 以地面枢轴为中心，下半部分（占地前沿）会插到地面以下被地形深度遮挡；
        // 低俯角（红警2式 30° 斜视角）时更明显。整块四边形沿“指向相机”的方向平移 _GroundLift（UnitSpriteRig 按车身
        // 四边形底边算出、车身与炮塔共用同一个值）：正交下屏幕位置不变，只改深度；整体平移保持车身/炮塔的前后关系。
        inline float3 LiftBelowGround(float3 positionWS)
        {
            float3 toCam = unity_OrthoParams.w > 0.5 ? UNITY_MATRIX_V[2].xyz : normalize(_WorldSpaceCameraPos - positionWS);
            return positionWS + toCam * _GroundLift;
        }

        // 投影用“立牌”：相机朝向的 billboard 是后仰的（俯角越低越斜），直接投影会让影子离开脚底、单位像悬空。
        // 投影 pass 里把四边形绕地面线立直（去掉四边形“上”轴的水平分量），高度取精灵在平面内的高度，
        // 影子因此从地面枢轴（y = 0）长出。只依赖四边形自身的朝向，与相机预设无关；地面以下部分仍在地下，不投影。
        inline float3 StandUpForShadow(float3 positionWS)
        {
            float3 up = normalize(TransformObjectToWorldDir(float3(0, 1, 0)));
            if (up.y < 0.2) return positionWS;
            float b = positionWS.y / up.y;
            return float3(positionWS.x - b * up.x, b, positionWS.z - b * up.z);
        }
        ENDHLSL

        // ------------------------------------------------------------------
        // Pass 1: Universal Forward PBR Lit (receives sun, storm lightning, shadows)
        // ------------------------------------------------------------------
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite On
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex VertForward
            #pragma fragment FragForward

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                half3  normalWS    : TEXCOORD2;
                half4  tangentWS   : TEXCOORD3;
                half   fogCoord    : TEXCOORD4;
                float4 shadowCoord : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings VertForward(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS, input.tangentOS);

                output.positionCS = TransformWorldToHClip(LiftBelowGround(posInputs.positionWS));
                output.positionWS = posInputs.positionWS;
                output.normalWS = normInputs.normalWS;
                output.tangentWS = half4(normInputs.tangentWS, input.tangentOS.w * GetOddNegativeScale());
                output.uv = ComputeAtlasUV(input.uv);
                output.fogCoord = ComputeFogFactor(output.positionCS.z);
                output.shadowCoord = GetShadowCoord(posInputs);
                return output;
            }

            half4 FragForward(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                clip(baseSample.a - _Cutoff);

                half4 mste = SAMPLE_TEXTURE2D(_MSTEMap, sampler_MSTEMap, input.uv);
                half3 normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, input.uv), _NormalStrength);

                // Luminance-preserving team color remap on masked armor plates (B channel)
                half3 albedo = baseSample.rgb * _BaseColor.rgb;
                half luma = dot(albedo, half3(0.299h, 0.587h, 0.114h));
                half3 teamTinted = _TeamColor.rgb * saturate(luma * 1.45h + 0.08h);
                half teamMask = saturate(mste.b * _TeamColorStrength);
                albedo = lerp(albedo, teamTinted, teamMask);

                // Subtle battle-damage darkening & scorch tint as HP drops
                half damageDarken = lerp(1.0h, 0.58h, saturate(_DamageLevel));
                albedo *= damageDarken;

                // Construct world-space normal from billboard/card TBN + pre-rendered normal atlas
                half3 nWS = normalize(input.normalWS);
                half3 tWS = normalize(input.tangentWS.xyz);
                half3 bWS = normalize(cross(nWS, tWS) * input.tangentWS.w);
                half3 finalNormalWS = normalize(mul(normalTS, half3x3(tWS, bWS, nWS)));

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = finalNormalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                    inputData.shadowCoord = input.shadowCoord;
                #elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                #else
                    inputData.shadowCoord = float4(0, 0, 0, 0);
                #endif
                inputData.fogCoord = input.fogCoord;
                inputData.bakedGI = SampleSH(finalNormalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                // Emissive channel (A): coils, optics, thrusters, energy cores
                half3 emissive = baseSample.rgb * _EmissiveColor.rgb * (mste.a * _EmissiveIntensity);
                // Crisp hit-flash feedback without allocating materials
                emissive += half3(0.85h, 0.90h, 1.0h) * saturate(_HitFlash);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.alpha = baseSample.a;
                surfaceData.metallic = saturate(mste.r * _MetallicScale);
                surfaceData.smoothness = saturate(mste.g * _SmoothnessScale);
                surfaceData.specular = half3(0.0h, 0.0h, 0.0h);
                surfaceData.normalTS = normalTS;
                surfaceData.occlusion = 1.0h;
                surfaceData.emission = emissive;

                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, input.fogCoord);
                return half4(color.rgb, 1.0h);
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // Pass 2: Dynamic Alpha-Cutout Shadow Caster (tracks current _FrameUV)
        // ------------------------------------------------------------------
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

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

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings VertShadow(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 positionWS = StandUpForShadow(TransformObjectToWorld(input.positionOS.xyz));
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirWS));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                output.positionCS = positionCS;
                output.uv = ComputeAtlasUV(input.uv);
                return output;
            }

            half4 FragShadow(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a;
                clip(alpha - _Cutoff);
                return 0;
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------
        // Pass 3: DepthOnly Prepass (for URP depth texture / screen-space shadows)
        // ------------------------------------------------------------------
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex VertDepth
            #pragma fragment FragDepth
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings VertDepth(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                output.positionCS = TransformWorldToHClip(LiftBelowGround(TransformObjectToWorld(input.positionOS.xyz)));
                output.uv = ComputeAtlasUV(input.uv);
                return output;
            }

            half4 FragDepth(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a;
                clip(alpha - _Cutoff);
                return 0;
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Lit"
}
