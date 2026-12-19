using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace GlobalFire.EditorTools
{
    /// <summary>
    /// 测试失败留证：注册到 TestRunner，测试结束自动把失败用例、
    /// 场景截图和日志摘要落到 Reports/failures/ 下，便于事后定位。
    /// </summary>
    [InitializeOnLoad]
    public static class TestArtifactCollector
    {
        const string OutDir = "Reports/failures";
        static bool _hooked;

        static TestArtifactCollector()
        {
            EditorApplication.delayCall += Hook;
        }

        static void Hook()
        {
            if (_hooked) return;
            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            if (api == null) return;
            api.RegisterCallbacks(new Callbacks());
            _hooked = true;
        }

        class Callbacks : ICallbacks
        {
            readonly List<string> _failed = new();
            readonly List<string> _passed = new();

            public void RunStarted(ITestAdaptor testsToRun) { }

            public void RunFinished(ITestResultAdaptor result)
            {
                try
                {
                    Directory.CreateDirectory(OutDir);

                    var name = result.Test.Name ?? "testrun";
                    var stamp = DateTime.Now.ToString("yyyy-MM-dd-HHmmss");
                    var safe = Sanitize(name);

                    var sb = new StringBuilder();
                    sb.AppendLine($"# 测试结果 {stamp}");
                    sb.AppendLine($"- 总用例: {result.PassCount + result.FailCount}");
                    sb.AppendLine($"- 通过: {result.PassCount}");
                    sb.AppendLine($"- 失败: {result.FailCount}");
                    sb.AppendLine($"- 耗时: {result.Duration:F1}s");
                    sb.AppendLine();

                    if (_failed.Count > 0)
                    {
                        sb.AppendLine("## 失败用例");
                        foreach (var f in _failed) sb.AppendLine($"- {f}");
                        sb.AppendLine();
                    }

                    var path = Path.Combine(OutDir, $"{safe}-{stamp}.md");
                    File.WriteAllText(path, sb.ToString());

                    if (result.FailCount > 0)
                    {
                        Debug.LogError($"[CI] 测试失败 {result.FailCount} 项，报告已写入 {path}");
                        CaptureEvidence(path);
                    }
                    else
                    {
                        Debug.Log($"[CI] 测试全部通过（{result.PassCount} 项）");
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[CI] 留证失败: {e.Message}");
                }
            }

            public void TestStarted(ITestAdaptor test) { }

            public void TestFinished(ITestResultAdaptor result)
            {
                if (result.HasChildren) return;   // 只记录叶子用例

                var line = $"{result.Test.Name} — {result.Message}".Replace("\n", " ");
                if (result.TestStatus == TestStatus.Failed) _failed.Add(line);
                else if (result.TestStatus == TestStatus.Passed) _passed.Add(line);
            }

            /// <summary>失败时抓一张当前画面，作为视觉证据</summary>
            static void CaptureEvidence(string reportPath)
            {
                try
                {
                    var tex = ScreenCapture.CaptureScreenshotAsTexture();
                    if (tex == null) return;
                    var png = tex.EncodeToPNG();
                    var outPath = Path.ChangeExtension(reportPath, ".png");
                    File.WriteAllBytes(outPath, png);
                    UnityEngine.Object.DestroyImmediate(tex);
                    Debug.Log($"[CI] 失败截图已保存: {outPath}");
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[CI] 截图失败: {e.Message}");
                }
            }

            static string Sanitize(string s)
            {
                foreach (var c in Path.GetInvalidFileNameChars())
                    s = s.Replace(c, '_');
                return s.Length > 40 ? s.Substring(0, 40) : s;
            }
        }
    }
}
