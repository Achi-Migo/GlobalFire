using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace GlobalFire.EditorTools
{
    /// <summary>
    /// 三平台构建 + 冒烟校验入口。
    /// 用法：-executeMethod GlobalFire.EditorTools.CiPipeline.BuildAll
    /// 传入 -gfRebuildScene 时强制重建 Assets/Scenes/Main.unity。
    /// </summary>
    public static class CiPipeline
    {
        const string ScenePath = "Assets/Scenes/Main.unity";
        const string ShaderCollectionPath = "Assets/Settings/GlobalFireShaders.shadervariants";

        static readonly string[] AlwaysIncludedSafeShaderNames =
        {
            "Sprites/Default",
            "UI/Default"
        };

        static readonly string[] CoreShaderNames =
        {
            "Universal Render Pipeline/Lit",
            "Universal Render Pipeline/Unlit",
            "Sprites/Default",
            "UI/Default"
        };

        static readonly PassType[] WarmupPassTypes =
        {
            PassType.ScriptableRenderPipeline,
            PassType.Normal,
            PassType.ShadowCaster
        };

        public static void BuildAll()
        {
            if (!PrepareBuild())
            {
                Finish(false);
                return;
            }

            bool ok = true;
            ok &= BuildOne(BuildTarget.StandaloneLinux64, "Build/Linux/GlobalFire.x86_64");
            ok &= BuildOne(BuildTarget.StandaloneWindows64, "Build/Windows/GlobalFire.exe");
            ok &= BuildOne(BuildTarget.StandaloneOSX, "Build/macOS/GlobalFire.app");

            Finish(ok);
        }

        public static void BuildLinuxOnly()
        {
            if (!PrepareBuild())
            {
                Finish(false);
                return;
            }

            Finish(BuildOne(BuildTarget.StandaloneLinux64, "Build/Linux/GlobalFire.x86_64"));
        }

        /// <summary>独立调用入口：确保 ShaderInclusion 与 ShaderVariantCollection 就绪并预热。</summary>
        public static void PrepareShaders()
        {
            EnsureShadersAndWarmup();
            if (Application.isBatchMode)
                EditorApplication.Exit(0);
        }

        static bool PrepareBuild()
        {
            bool rebuildScene = HasCommandLineArg("-gfRebuildScene");
            SceneBuilder.EnsureBuilt(rebuildScene);
            if (!File.Exists(ScenePath))
            {
                Debug.LogError($"BUILD_FAILED: 场景缺失 {ScenePath}");
                return false;
            }

            EnsureShadersAndWarmup();
            Directory.CreateDirectory("Build");
            return true;
        }

        static bool HasCommandLineArg(string flag)
        {
            foreach (var arg in Environment.GetCommandLineArgs())
            {
                if (string.Equals(arg, flag, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        static void EnsureShadersAndWarmup()
        {
            EnsureAlwaysIncludedShaders();
            var svc = EnsureShaderVariantCollection();
            if (svc != null)
            {
                EnsurePreloadedShaderCollection(svc);
                svc.WarmUp();
                Debug.Log($"SHADER_WARMUP: {ShaderCollectionPath} shaders={svc.shaderCount} variants={svc.variantCount}");
            }
        }

        static void EnsureAlwaysIncludedShaders()
        {
            // 注意：不得将 "Universal Render Pipeline/Lit" 直接加入 AlwaysIncludedShaders
            // （会触发 1179648 变体爆炸导致构建失败）；URP 着色器通过 ShaderVariantCollection 预热纳入。
            var graphicsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (graphicsAssets == null || graphicsAssets.Length == 0)
                return;

            var gsObj = new SerializedObject(graphicsAssets[0]);
            var arr = gsObj.FindProperty("m_AlwaysIncludedShaders");
            if (arr == null)
                return;

            bool dirty = false;
            foreach (var name in AlwaysIncludedSafeShaderNames)
            {
                var sh = Shader.Find(name);
                if (sh == null) continue;
                bool found = false;
                for (int i = 0; i < arr.arraySize; i++)
                {
                    if (arr.GetArrayElementAtIndex(i).objectReferenceValue == sh)
                    {
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    int idx = arr.arraySize;
                    arr.InsertArrayElementAtIndex(idx);
                    arr.GetArrayElementAtIndex(idx).objectReferenceValue = sh;
                    dirty = true;
                }
            }

            if (dirty)
            {
                gsObj.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssets();
            }
        }

        static ShaderVariantCollection EnsureShaderVariantCollection()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ShaderCollectionPath));
            var svc = AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(ShaderCollectionPath);
            bool created = svc == null;
            if (created)
            {
                svc = new ShaderVariantCollection();
                AssetDatabase.CreateAsset(svc, ShaderCollectionPath);
            }

            bool dirty = created;
            foreach (var shaderName in CoreShaderNames)
            {
                var shader = Shader.Find(shaderName);
                if (shader == null) continue;
                foreach (var passType in WarmupPassTypes)
                {
                    try
                    {
                        var variant = new ShaderVariantCollection.ShaderVariant(shader, passType);
                        if (!svc.Contains(variant))
                        {
                            svc.Add(variant);
                            dirty = true;
                        }
                    }
                    catch (ArgumentException)
                    {
                        // Shader 不包含该 PassType 时跳过
                    }
                }
            }

            if (dirty)
            {
                EditorUtility.SetDirty(svc);
                AssetDatabase.SaveAssets();
            }
            return svc;
        }

        static void EnsurePreloadedShaderCollection(ShaderVariantCollection svc)
        {
            var graphicsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (graphicsAssets == null || graphicsAssets.Length == 0) return;

            var gsObj = new SerializedObject(graphicsAssets[0]);
            var preloaded = gsObj.FindProperty("m_PreloadedShaders");
            if (preloaded == null) return;

            for (int i = 0; i < preloaded.arraySize; i++)
            {
                if (preloaded.GetArrayElementAtIndex(i).objectReferenceValue == svc)
                    return;
            }

            int idx = preloaded.arraySize;
            preloaded.InsertArrayElementAtIndex(idx);
            preloaded.GetArrayElementAtIndex(idx).objectReferenceValue = svc;
            gsObj.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        static bool BuildOne(BuildTarget target, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));

            var opts = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = path,
                target = target,
                options = BuildOptions.None
            };

            try
            {
                var r = BuildPipeline.BuildPlayer(opts);
                var s = r.summary;
                bool pass = s.result == BuildResult.Succeeded;
                Debug.Log($"BUILD {target}: result={s.result} errors={s.totalErrors} size={s.totalSize}");
                if (!pass)
                    Debug.LogError($"BUILD {target} 失败: {s.result}");
                return pass;
            }
            catch (Exception e)
            {
                Debug.LogError($"BUILD {target} 异常: {e}");
                return false;
            }
        }

        static void Finish(bool ok)
        {
            Debug.Log(ok ? "BUILD_RESULT: PASS" : "BUILD_RESULT: FAIL");
            Directory.CreateDirectory("Reports");
            File.WriteAllText("Reports/build_result.txt", ok ? "PASS" : "FAIL");
            if (Application.isBatchMode)
                EditorApplication.Exit(ok ? 0 : 1);
        }
    }
}
