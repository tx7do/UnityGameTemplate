#nullable enable
using System.Collections.Generic;
using System.Threading.Tasks;
using Uba;
using Uba.Unity;
using UnityEngine;

namespace Common.Analytics
{
    /// <summary>
    /// GoWind UBA 埋点统一门面（Main 与 HotUpdate 共用）。
    /// 未配置 Resources/UbaConfig.asset 或未启用时自动禁用（全部调用 no-op）。
    /// </summary>
    public static class UbaAnalytics
    {
        private static UbaClient? _client;

        public static bool IsEnabled => _client != null;

        public static UbaClient? Client => _client;

        /// <summary>从 Resources/UbaConfig.asset 初始化（由 GameBootstrap.Start 调用）。</summary>
        public static void InitFromConfig(MonoBehaviour host)
        {
            var cfg = UbaAnalyticsConfig.Load();
            if (cfg == null || !cfg.IsConfigured)
            {
                Debug.Log("[UBA] disabled (Resources/UbaConfig.asset missing or unconfigured)");
                return;
            }

            try
            {
                Init(host, new UbaConfig
                {
                    Endpoint = cfg.endpoint,
                    AppId = cfg.appId,
                    AppSecret = cfg.appSecret,
                    Path = string.IsNullOrWhiteSpace(cfg.path) ? "/uba/v1/report" : cfg.path,
                    BatchSize = cfg.batchSize > 0 ? cfg.batchSize : 20,
                    FlushInterval = cfg.flushIntervalMs > 0 ? cfg.flushIntervalMs : 5000,
                    MaxRetries = cfg.maxRetries >= 0 ? cfg.maxRetries : 3,
                    Timeout = cfg.timeoutMs > 0 ? cfg.timeoutMs : 8000,
                    RetryBaseDelay = cfg.retryBaseDelayMs > 0 ? cfg.retryBaseDelayMs : 1000,
                    Debug = cfg.debug,
                });
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[UBA] init failed: {e.Message}");
            }
        }

        /// <summary>手动初始化 UBA 客户端。</summary>
        public static void Init(MonoBehaviour host, UbaConfig config, IHttpTransport? transport = null, IContextProvider? context = null)
        {
            Dispose();
            _client = new UbaClient(
                config,
                transport ?? new UnityWebRequestTransport(host),
                context ?? new UnityContextProvider());
            Debug.Log($"[UBA] initialized: endpoint={config.Endpoint} appId={config.AppId}");
        }

        public static void Track(string eventName, Dictionary<string, string>? properties = null, TrackOptions? options = null)
        {
            _client?.Track(eventName, properties, options);
        }

        public static void TrackRisk(string eventName, RiskEvent risk, TrackOptions? options = null)
        {
            _client?.TrackRisk(eventName, risk, options);
        }

        public static void Identify(uint userId) => _client?.Identify(userId);

        public static void ResetUser() => _client?.ResetUser();

        public static void SetSuperProperties(Dictionary<string, string> props) => _client?.SetSuperProperties(props);

        public static Task<FlushResult> FlushAsync() =>
            _client != null ? _client.FlushAsync() : Task.FromResult(new FlushResult { Success = true });

        public static void Dispose()
        {
            _client?.Dispose();
            _client = null;
        }
    }
}
