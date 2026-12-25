#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Uba.Unity
{
    /// <summary>
    /// 基于 UnityWebRequest 的 HTTP 传输实现（兼容 WebGL 与原生平台）。
    /// </summary>
    public class UnityWebRequestTransport : IHttpTransport
    {
        private readonly MonoBehaviour _host;
        private readonly int _mainThreadId;
        private readonly SynchronizationContext? _mainContext;

        public UnityWebRequestTransport(MonoBehaviour host)
        {
            _host = host ? host : throw new ArgumentNullException(nameof(host));
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
            _mainContext = SynchronizationContext.Current;
        }

        public Task<FetchResult> SendAsync(string url, string body, int timeoutMs, CancellationToken ct = default)
        {
            var tcs = new TaskCompletionSource<FetchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            void StartOnMainThread()
            {
                if (_host == null)
                {
                    tcs.TrySetResult(new FetchResult { Ok = false, Status = 0, Exception = "host destroyed" });
                    return;
                }
                _host.StartCoroutine(SendCoroutine(url, body, timeoutMs, tcs, ct));
            }

            if (Thread.CurrentThread.ManagedThreadId == _mainThreadId)
            {
                StartOnMainThread();
            }
            else if (_mainContext != null)
            {
                _mainContext.Post(_ => StartOnMainThread(), null);
            }
            else
            {
                tcs.TrySetResult(new FetchResult { Ok = false, Status = 0, Exception = "no main thread context" });
            }
            return tcs.Task;
        }

        private System.Collections.IEnumerator SendCoroutine(
            string url, string body, int timeoutMs,
            TaskCompletionSource<FetchResult> tcs, CancellationToken ct)
        {
            using (var req = new UnityWebRequest(url, "POST"))
            {
                byte[] bodyRaw = System.Text.Encoding.UTF8.GetBytes(body);
                req.uploadHandler = new UploadHandlerRaw(bodyRaw);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.SetRequestHeader("Accept", "application/json");
                req.timeout = Math.Max(1, timeoutMs / 1000);

                var op = req.SendWebRequest();
                float deadline = Time.realtimeSinceStartup + timeoutMs / 1000f;
                while (!op.isDone)
                {
                    if (ct.IsCancellationRequested || Time.realtimeSinceStartup > deadline)
                    {
                        req.Abort();
                        tcs.TrySetResult(new FetchResult { Ok = false, Status = 0, Exception = "request timeout or cancelled" });
                        yield break;
                    }
                    yield return null;
                }

                int status = (int)req.responseCode;
                string text = req.downloadHandler != null ? req.downloadHandler.text : string.Empty;

#if UNITY_2020_2_OR_NEWER
                bool isError = req.result == UnityWebRequest.Result.ConnectionError || req.result == UnityWebRequest.Result.ProtocolError;
#else
                bool isError = req.isHttpError || req.isNetworkError;
#endif

                FetchResult result = (isError && status == 0)
                    ? new FetchResult { Ok = false, Status = 0, Exception = req.error }
                    : HttpClientTransport.ParseResult(status, text);

                tcs.TrySetResult(result);
            }
        }
    }
}
