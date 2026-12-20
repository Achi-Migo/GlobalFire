using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GlobalFire.EditorTools
{
    /// <summary>
    /// 建立 URP 资产并注册为默认渲染管线；同时把场景材质切换到 URP Lit。
    /// 文档红线：禁止 HDRP，只用 URP Lit / URP Shader Graph。
    /// </summary>
    public static class UrpSetup
    {
        const string UrpDir = "Assets/Settings";
        const string AssetPath = UrpDir + "/GlobalFireURP.asset";
        const string RendererPath = UrpDir + "/GlobalFireRenderer.asset";

        [MenuItem("GlobalFire/配置 URP")]
        public static void Setup()
        {
            Directory.CreateDirectory(UrpDir);

            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (renderer == null)
            {
                renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, RendererPath);
            }

            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(AssetPath);
            if (pipeline == null)
            {
                pipeline = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(pipeline, AssetPath);
            }

            // 高清晰度写实档位（兼顾集显流畅度：原生分辨率 + HDR Bloom + 2x MSAA + 2 级软阴影）
            pipeline.supportsHDR = true;
            pipeline.msaaSampleCount = 2;
            pipeline.renderScale = 1f;
            pipeline.shadowDistance = 420f;
            pipeline.shadowCascadeCount = 2;

            // supportsSoftShadows 与 colorGradingMode 的 setter 在 URP 14 中为 internal，通过 SerializedObject 同步写入资产
            var so = new SerializedObject(pipeline);
            var softShadowsProp = so.FindProperty("m_SoftShadowsSupported");
            if (softShadowsProp != null) softShadowsProp.boolValue = true;
            var prefilterSoftProp = so.FindProperty("m_PrefilterSoftShadows");
            if (prefilterSoftProp != null) prefilterSoftProp.boolValue = true;
            var colorGradingProp = so.FindProperty("m_ColorGradingMode");
            if (colorGradingProp != null) colorGradingProp.intValue = (int)ColorGradingMode.HighDynamicRange;
            so.ApplyModifiedPropertiesWithoutUndo();

            GraphicsSettings.renderPipelineAsset = pipeline;
            QualitySettings.renderPipeline = pipeline;
            EditorUtility.SetDirty(pipeline);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"URP_CONFIGURED: pipeline={AssetPath} renderer={RendererPath}");
        }

        /// <summary>把场景里的材质换成 URP Lit，避免构建后着色器缺失</summary>
        public static void ConvertSceneMaterials()
        {
            var urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null)
            {
                Debug.LogError("找不到 URP Lit 着色器，URP 未配置");
                return;
            }

            int converted = 0;
            foreach (var r in Object.FindObjectsOfType<Renderer>())
            {
                var m = r.sharedMaterial;
                if (m == null) continue;
                var mat = new Material(urpLit) { name = m.name + "_URPLit" };
                if (m.HasProperty("_BaseColor") || m.color != default)
                    mat.SetColor("_BaseColor", m.color);
                mat.SetColor("_Color", m.color);
                r.sharedMaterial = mat;
                converted++;
            }
            Debug.Log($"SCENE_MATERIALS_CONVERTED: {converted}");
        }
    }
}
