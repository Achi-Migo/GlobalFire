using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace GlobalFire.EditorTools
{
    /// <summary>
    /// 三平台构建 + 冒烟校验入口。
    /// 用法：-executeMethod GlobalFire.EditorTools.CiPipeline.BuildAll
    /// </summary>
    public static class CiPipeline
    {
        const string ScenePath = "Assets/Scenes/Main.unity";

        public static void BuildAll()
        {
            bool ok = true;

            // 1. 场景
            SceneBuilder.Build();
            if (!File.Exists(ScenePath))
            {
                Debug.LogError($"BUILD_FAILED: 场景缺失 {ScenePath}");
                Finish(false);
                return;
            }

            Directory.CreateDirectory("Build");

            // 2. 三平台构建
            ok &= BuildOne(BuildTarget.StandaloneLinux64, "Build/Linux/GlobalFire.x86_64");
            ok &= BuildOne(BuildTarget.StandaloneWindows64, "Build/Windows/GlobalFire.exe");
            ok &= BuildOne(BuildTarget.StandaloneOSX, "Build/macOS/GlobalFire.app");

            Finish(ok);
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

        public static void BuildLinuxOnly()
        {
            SceneBuilder.Build();
            Finish(BuildOne(BuildTarget.StandaloneLinux64, "Build/Linux/GlobalFire.x86_64"));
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
