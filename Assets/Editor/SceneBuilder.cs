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
            var list = new System.Collections.Generic.List<EditorBuildSettingsScene>();
            if (File.Exists(ScenePath))
                list.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();

            Debug.Log($"SCENE_BUILT: {ScenePath} (scenes={EditorBuildSettings.scenes.Length})");
        }

        /// <summary>把 Assets/Data/*.json 复制到 Assets/Resources/Data/，供构建产物加载</summary>
        public static void SyncResources()
        {
            var src = Path.Combine(Application.dataPath, "Data");
            var dst = Path.Combine(Application.dataPath, "Resources/Data");
            Directory.CreateDirectory(dst);

            if (!Directory.Exists(src)) { Debug.LogError("缺少 Assets/Data 目录"); return; }

            foreach (var f in Directory.GetFiles(src, "*.json"))
            {
                var target = Path.Combine(dst, Path.GetFileName(f));
                File.Copy(f, target, overwrite: true);
            }
            AssetDatabase.Refresh();
            Debug.Log($"RESOURCES_SYNCED: {Directory.GetFiles(dst, "*.json").Length} 个数据文件");
        }
    }
}
