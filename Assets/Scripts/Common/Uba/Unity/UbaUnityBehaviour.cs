#nullable enable
using System.Collections;
using UnityEngine;

namespace Uba.Unity
{
    /// <summary>
    /// Unity 便捷封装：挂在场景中的持久 GameObject 上，自动初始化 SDK，
    /// 在 OnApplicationQuit / OnApplicationPause 时触发 flush。
    /// </summary>
    public class UbaUnityBehaviour : MonoBehaviour
    {
        private static UbaClient? _client;

        public static UbaClient Client => _client ?? throw new System.InvalidOperationException("UbaUnityBehaviour not initialized");

        [Header("SDK 配置")]
        [Tooltip("collector 服务地址，如 http://localhost:5700")]
        public string endpoint = "";
        public string appId = "";
        public string appSecret = "";
        [Tooltip("缓冲达到该数量触发批量上报")]
        public int batchSize = 20;
        [Tooltip("定时上报间隔（毫秒）")]
        public int flushIntervalMs = 5000;
        public bool debug = false;

        public void Init()
        {
            if (_client != null) return;
            if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(appSecret))
            {
                Debug.Log("[UBA] disabled (endpoint/appId/appSecret not configured)");
                return;
            }
            var transport = new UnityWebRequestTransport(this);
            var context = new UnityContextProvider();
            _client = new UbaClient(new UbaConfig
            {
                AppId = appId,
                AppSecret = appSecret,
                Endpoint = endpoint,
                BatchSize = batchSize,
                FlushInterval = flushIntervalMs,
                Debug = debug,
            }, transport, context);
            Debug.Log($"[UBA] initialized: endpoint={endpoint} appId={appId}");
        }

        void Awake()
        {
            DontDestroyOnLoad(gameObject);
            Init();
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) StartCoroutine(FlushCoroutine());
        }

        void OnApplicationQuit()
        {
            StartCoroutine(FlushCoroutine());
        }

        void OnDestroy()
        {
            _client?.Dispose();
            _client = null;
        }

        private IEnumerator FlushCoroutine()
        {
            if (_client == null) yield break;
            var task = _client.FlushAsync();
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted && task.Exception != null)
            {
                Debug.LogWarning($"[UBA] flush failed: {task.Exception}");
            }
        }

        public static void Track(string eventName, System.Collections.Generic.Dictionary<string, string>? properties = null, TrackOptions? options = null)
            => _client?.Track(eventName, properties, options);

        public static void TrackRisk(string eventName, RiskEvent risk, TrackOptions? options = null)
            => _client?.TrackRisk(eventName, risk, options);

        public static void Identify(uint userId) => _client?.Identify(userId);
    }
}
