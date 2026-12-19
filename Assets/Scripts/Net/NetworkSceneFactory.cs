using UnityEngine;
using Fusion;

namespace GlobalFire.Net
{
    /// <summary>
    /// 联网场景对象工厂。
    ///
    /// 放在 GlobalFire 主程序集（已引用 Fusion），供 Editor 程序集的 SceneBuilder 调用。
    /// 这样 Editor asmdef 不需要直接引用 Fusion.Runtime 预编译 DLL——
    /// Unity 的 asmdef 引用不会向预编译 DLL 传递，Editor 直接 AddComponent&lt;NetworkObject&gt;
    /// 会报 CS0234/CS0012。所有 Fusion 类型的接触点收敛到这里。
    /// </summary>
    public static class NetworkSceneFactory
    {
        /// <summary>
        /// 在给定 GameObject 上挂载 Fusion 网络对象组件：
        /// NetworkObject（同步身份）+ CommandRelay（指令收发）。
        /// 该对象作为【场景对象】保存进 Main.unity，Runner 接管场景时自动注册。
        /// </summary>
        public static GameObject AttachCommandRelay(GameObject go)
        {
            if (go.GetComponent<NetworkObject>() == null)
                go.AddComponent<NetworkObject>();
            if (go.GetComponent<CommandRelay>() == null)
                go.AddComponent<CommandRelay>();
            return go;
        }

        /// <summary>创建一个带完整联网组件的 relay 根对象。</summary>
        public static GameObject CreateCommandRelay(string name = "CommandRelay")
        {
            var go = new GameObject(name);
            return AttachCommandRelay(go);
        }
    }
}
