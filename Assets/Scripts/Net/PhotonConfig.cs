using System;
using System.IO;
using UnityEngine;

namespace GlobalFire.Net
{
    /// <summary>
    /// Photon 配置读取。
    ///
    /// AppId 不进版本库：优先读环境变量 PHOTON_APP_ID，
    /// 其次读 Application.persistentDataPath 下的 photon_appid.txt，
    /// 都没有则返回空串并让上层报错（而不是静默用错 AppId 连服务器）。
    ///
    /// 这样做的理由：AppId 泄露会让别人消耗你的 CCU 配额，
    /// 20 CCU 免费档被刷满后自己的测试会连不上。
    /// </summary>
    public static class PhotonConfig
    {
        public const string EnvVar = "PHOTON_APP_ID";
        public const string FileName = "photon_appid.txt";

        static string _cached;

        /// <summary>AppId。未配置时为空串。</summary>
        public static string AppId
        {
            get
            {
                if (!string.IsNullOrEmpty(_cached)) return _cached;
                _cached = Resolve();
                return _cached;
            }
        }

        public static bool IsConfigured => !string.IsNullOrEmpty(AppId);

        /// <summary>
        /// 固定区域代码，两端必须一致才能在同一云区找到房间。
        /// 国际版 AppId 没有 "cn" 区；默认 "asia"（新加坡，国内延迟友好）。
        /// 可用 PHOTON_REGION 覆盖（如 jp/usw/eu），设为 "best" 走最优区（不推荐，两端可能漂移）。
        /// </summary>
        public static string Region => Environment.GetEnvironmentVariable("PHOTON_REGION") ?? "asia";

        /// <summary>是否走 Host 模式（一个玩家当主机）。</summary>
        public static bool UseHostMode =>
            Environment.GetEnvironmentVariable("PHOTON_HOST_MODE") != "0";

        static string Resolve()
        {
            var fromEnv = Environment.GetEnvironmentVariable(EnvVar);
            if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv.Trim();

            try
            {
                var path = Path.Combine(Application.persistentDataPath, FileName);
                if (File.Exists(path))
                {
                    var text = File.ReadAllText(path).Trim();
                    if (!string.IsNullOrWhiteSpace(text)) return text;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Photon] 读取 AppId 文件失败: {e.Message}");
            }

            return "";
        }

        /// <summary>把 AppId 写入本地文件（运行时配置用，不进版本库）。</summary>
        public static bool WriteLocal(string appId)
        {
            if (string.IsNullOrWhiteSpace(appId)) return false;
            try
            {
                var path = Path.Combine(Application.persistentDataPath, FileName);
                File.WriteAllText(path, appId.Trim());
                _cached = appId.Trim();
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Photon] 写入 AppId 失败: {e.Message}");
                return false;
            }
        }

        /// <summary>AppId 是否形态合法（GUID 格式）。用于启动自检。</summary>
        public static bool LooksValid(string appId)
        {
            if (string.IsNullOrEmpty(appId) || appId.Length != 36) return false;
            for (int i = 0; i < appId.Length; i++)
            {
                var c = appId[i];
                if (i == 8 || i == 13 || i == 18 || i == 23)
                {
                    if (c != '-') return false;
                }
                else if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
