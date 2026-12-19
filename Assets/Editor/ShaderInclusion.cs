using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GlobalFire.EditorTools
{
    /// <summary>把关键着色器加入 Always Included Shaders，防止构建后被剥离导致 shader 缺失。</summary>
    public static class ShaderInclusion
    {
        public static void EnsureIncluded()
        {
            // 通过序列化修改 GraphicsSettings.asset 中的 m_AlwaysIncludedShaders
            var path = "ProjectSettings/GraphicsSettings.asset";
            var shaderNames = new[]
            {
                "Universal Render Pipeline/Lit",
                "Universal Render Pipeline/Unlit",
                "Sprites/Default",
                "UI/Default"
            };

            var shaders = new List<Object>();
            foreach (var name in shaderNames)
            {
                var sh = Shader.Find(name);
                if (sh != null) shaders.Add(sh);
            }

            var so = new SerializedObject(
                Resources.FindObjectsOfTypeAll<GraphicsSettings>().Length > 0
                    ? Resources.FindObjectsOfTypeAll<GraphicsSettings>()[0]
                    : null);

            var cls = AssetDatabase.LoadAllAssetsAtPath(path);
            if (cls.Length > 0)
            {
                var gsObj = new SerializedObject(cls[0]);
                var arr = gsObj.FindProperty("m_AlwaysIncludedShaders");
                if (arr != null)
                {
                    arr.ClearArray();
                    for (int i = 0; i < shaders.Count; i++)
                    {
                        arr.InsertArrayElementAtIndex(i);
                        arr.GetArrayElementAtIndex(i).objectReferenceValue = shaders[i];
                    }
                    gsObj.ApplyModifiedProperties();
                    AssetDatabase.SaveAssets();
                    Debug.Log($"SHADERS_INCLUDED: {shaders.Count} 个");
                    return;
                }
            }
            Debug.LogWarning("无法写入 Always Included Shaders，改用运行时回退");
        }
    }
}
