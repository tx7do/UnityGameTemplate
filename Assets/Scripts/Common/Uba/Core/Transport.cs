#nullable enable
using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Uba
{
    public class FetchResult
    {
        public bool Ok { get; set; }
        public int Status { get; set; }
        public PostReportResponse? Response { get; set; }
        public KratosError? Error { get; set; }
        public string? Exception { get; set; }
    }

    public interface IHttpTransport
    {
        Task<FetchResult> SendAsync(string url, string body, int timeoutMs, CancellationToken ct = default);
    }

    public class HttpClientTransport : IHttpTransport
    {
        private static readonly HttpClient _shared = new HttpClient();

        public async Task<FetchResult> SendAsync(string url, string body, int timeoutMs, CancellationToken ct = default)
        {
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(timeoutMs);
                try
                {
                    using (var content = new StringContent(body, Encoding.UTF8, "application/json"))
                    using (var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = content })
                    using (var resp = await _shared.SendAsync(req, cts.Token).ConfigureAwait(false))
                    {
                        var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        return ParseResult((int)resp.StatusCode, text);
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    return new FetchResult { Ok = false, Status = 0, Exception = $"request timeout ({timeoutMs}ms)" };
                }
                catch (Exception e)
                {
                    return new FetchResult { Ok = false, Status = 0, Exception = e.Message };
                }
            }
        }

        public static FetchResult ParseResult(int status, string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return new FetchResult { Ok = status >= 200 && status < 300, Status = status, Exception = status >= 300 ? "empty response" : null };
            }
            try
            {
                if (status >= 200 && status < 300)
                {
                    var resp = JsonSerializer.DeserializeResponse(text);
                    return new FetchResult { Ok = true, Status = status, Response = resp };
                }
                var err = JsonSerializer.DeserializeError(text);
                return new FetchResult { Ok = false, Status = status, Error = err };
            }
            catch (Exception e)
            {
                return new FetchResult { Ok = false, Status = status, Exception = "invalid JSON: " + e.Message };
            }
        }
    }
}
