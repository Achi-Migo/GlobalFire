// GlobalFire VFX particle / beam shader (URP, unlit, premultiplied alpha).
// Textures are premultiplied (rgb = emitted/lit colour x coverage, a = occlusion), so one blend mode
// (One, OneMinusSrcAlpha) renders both glowing fire (a ~ 0, additive) and occluding smoke.
// Supports Unity particle flipbook frame blending via custom vertex streams (UV, UV2, AnimBlend).
// Lives under a Resources folder so Shader.Find keeps it in player builds.
Shader "GlobalFire/VFX/Particle"
{
    Properties
    {
        _MainTex ("Premultiplied Texture", 2D) = "white" {}
        _Intensity ("HDR Intensity", Float) = 1.0
        _AlphaScale ("Occlusion Scale", Float) = 1.0
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 10
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Pass
        {
            Name "GFVfx"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite Off
            ZTest [_ZTest]
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            // Flipbook frame blending only for particle layers that emit the UV2 + AnimBlend streams; line renderers
            // and plain sprites supply TEXCOORD0.xy only, so they must never read .zw / TEXCOORD1.
            #pragma multi_compile_local __ GF_FLIPBOOK_BLEND
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half _Intensity;
                half _AlphaScale;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
            #if defined(GF_FLIPBOOK_BLEND)
                float4 uv : TEXCOORD0;      // xy = frame A, zw = frame B (particle UV2 stream)
                float animBlend : TEXCOORD1; // particle AnimBlend stream
            #else
                float2 uv : TEXCOORD0;
            #endif
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;
                half blend : TEXCOORD1;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.color = v.color;
            #if defined(GF_FLIPBOOK_BLEND)
                o.uv = float4(TRANSFORM_TEX(v.uv.xy, _MainTex), v.uv.zw);
                o.blend = saturate(v.animBlend);
            #else
                o.uv = float4(TRANSFORM_TEX(v.uv.xy, _MainTex), 0, 0);
                o.blend = 0;
            #endif
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv.xy);
            #if defined(GF_FLIPBOOK_BLEND)
                half4 b = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv.zw);
                t = lerp(t, b, i.blend);
            #endif
                half fade = saturate(i.color.a);
                half4 c;
                c.rgb = t.rgb * i.color.rgb * (_Intensity * fade);
                c.a = saturate(t.a * fade * _AlphaScale);
                return c;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
