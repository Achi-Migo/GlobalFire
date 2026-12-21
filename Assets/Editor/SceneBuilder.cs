using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GlobalFire.EditorTools
{
    /// <summary>
    /// 生成可运行的主场景 Main.unity，并把数据表同步到 Resources。
    /// </summary>
    public static class SceneBuilder
    {
        const string ScenePath = "Assets/Scenes/Main.unity";

        [MenuItem("GlobalFire/生成主场景")]
        public static void Build()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            SyncResources();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            // 地面
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            // Plane 原始尺寸 10x10 单位，要覆盖 MapBuilder 的 2048 地图需 ×204.8
            var groundSize = (GlobalFire.MapBuilder.MapSize / 10f);
            ground.transform.localScale = new Vector3(groundSize, 1f, groundSize);
            var urpLit = Shader.Find("Universal Render Pipeline/Lit");
            var gm = new Material(urpLit != null ? urpLit : Shader.Find("Sprites/Default"));
            if (gm.HasProperty("_BaseColor")) gm.SetColor("_BaseColor", new Color(0.22f, 0.24f, 0.2f));
            if (gm.HasProperty("_Color")) gm.SetColor("_Color", new Color(0.22f, 0.24f, 0.2f));
            ground.GetComponent<Renderer>().sharedMaterial = gm;

            // 把 URP Lit 显式加入 Always Included Shaders，防止构建被剥离
            var gs = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.GraphicsSettings>(
                "ProjectSettings/GraphicsSettings.asset");

            // 相机：只配置通用属性，位置/朝向由 RtsCamera 运行时接管
            var cam = Camera.main;
            if (cam != null)
            {
                cam.farClipPlane = 3000;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.05f, 0.06f, 0.09f);
                // 兜底初始视角；RtsCamera.Start() 会覆盖
                cam.transform.position = new Vector3(0, 220, -160);
                cam.transform.rotation = Quaternion.Euler(58, 0, 0);
            }
            else
            {
                Debug.LogWarning("场景中没有主相机，RTS 视角将不可用");
            }

            // 方向光
            var light = GameObject.Find("Directional Light");
            if (light != null)
            {
                light.transform.rotation = Quaternion.Euler(50, -30, 0);
                var l = light.GetComponent<Light>();
                if (l != null) l.intensity = 1.2f;
            }

            // 游戏入口
            var boot = new GameObject("GameBootstrap");
            boot.AddComponent<GlobalFire.Runtime.GameBootstrap>();

            // 联机指令中继：作为【场景对象】存在。
            // Runner 启动并接管本场景时自动注册（NetworkSceneManager.RegisterSceneObjects），
            // Host 端拿 StateAuthority、Client 端是 proxy，无需进 PrefabTable、无需运行时 Spawn。
            // 工厂放在 GlobalFire 主程序集，避免 Editor 直接引用 Fusion 预编译 DLL。
            GlobalFire.Net.NetworkSceneFactory.CreateCommandRelay("CommandRelay");

            EditorSceneManager.SaveScene(scene, ScenePath);

            // 注册到 Build Settings
            EnsureSceneInBuildSettings();

            Debug.Log($"SCENE_BUILT: {ScenePath} (scenes={EditorBuildSettings.scenes.Length})");
        }

        /// <summary>仅当主场景缺失或显式传入 forceRebuild 时才重建，避免每次构建刷新 fileID 弄脏 git。</summary>
        public static void EnsureBuilt(bool forceRebuild = false)
        {
            if (forceRebuild || !File.Exists(ScenePath))
            {
                Build();
                return;
            }

            SyncResources();
            EnsureSceneInBuildSettings();
            Debug.Log($"SCENE_REUSED: {ScenePath}");
        }

        static void EnsureSceneInBuildSettings()
        {
            var existing = EditorBuildSettings.scenes;
            for (int i = 0; i < existing.Length; i++)
            {
                if (existing[i].path == ScenePath && existing[i].enabled)
                    return;
            }

            var list = new System.Collections.Generic.List<EditorBuildSettingsScene>();
            if (File.Exists(ScenePath))
                list.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        /// <summary>把 Assets/Data/*.json 复制到 Assets/Resources/Data/，供构建产物加载</summary>
        public static void SyncResources()
        {
            var src = Path.Combine(Application.dataPath, "Data");
            var dst = Path.Combine(Application.dataPath, "Resources/Data");
            Directory.CreateDirectory(dst);

            if (!Directory.Exists(src)) { Debug.LogError("缺少 Assets/Data 目录"); return; }

            var files = Directory.GetFiles(src, "*.json");
            int updated = 0;
            foreach (var f in files)
            {
                var target = Path.Combine(dst, Path.GetFileName(f));
                if (File.Exists(target) && FileBytesEqual(f, target))
                    continue;
                File.Copy(f, target, overwrite: true);
                updated++;
            }
            if (updated > 0)
                AssetDatabase.Refresh();
            Debug.Log($"RESOURCES_SYNCED: {files.Length} 个数据文件 (updated={updated})");
        }

        static bool FileBytesEqual(string a, string b)
        {
            var infoA = new FileInfo(a);
            var infoB = new FileInfo(b);
            if (infoA.Length != infoB.Length) return false;
            var bytesA = File.ReadAllBytes(a);
            var bytesB = File.ReadAllBytes(b);
            for (int i = 0; i < bytesA.Length; i++)
                if (bytesA[i] != bytesB[i]) return false;
            return true;
        }
    }
}
