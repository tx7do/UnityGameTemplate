#nullable enable
using UnityEngine;

namespace Common.Analytics
{
    /// <summary>
    /// GoWind UBA 配置资产（Resources/UbaConfig.asset）。
    /// 模板默认不启用；在 Resources 下创建资产并填写 endpoint / appId / appSecret 后自动开启上报。
    /// </summary>
    [CreateAssetMenu(fileName = "UbaConfig", menuName = "Game/UBA Config")]
    public class UbaAnalyticsConfig : ScriptableObject
    {
        public const string ResourcePath = "UbaConfig";

        [Header("启用开关")]
        public bool enabled;

        [Header("鉴权与地址")]
        [Tooltip("collector 服务地址，如 http://localhost:5700")]
        public string endpoint = "";
        public string appId = "";
        public string appSecret = "";
        public string path = "/uba/v1/report";

        [Header("批量与重试")]
        public int batchSize = 20;
        public int flushIntervalMs = 5000;
        public int maxRetries = 3;
        public int timeoutMs = 8000;
        public int retryBaseDelayMs = 1000;
        public bool debug;

        public bool IsConfigured =>
            enabled &&
            !string.IsNullOrWhiteSpace(endpoint) &&
            !string.IsNullOrWhiteSpace(appId) &&
            !string.IsNullOrWhiteSpace(appSecret);

        public static UbaAnalyticsConfig? Load()
        {
            return Resources.Load<UbaAnalyticsConfig>(ResourcePath);
        }
    }
}
