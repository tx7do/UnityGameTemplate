#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Uba
{
    public class FlushResult
    {
        public bool Success { get; set; }
        public PostReportResponse? Response { get; set; }
        public int Dropped { get; set; }
    }

    public class Batcher
    {
        private readonly UbaConfig _cfg;
        private readonly IHttpTransport _transport;
        private readonly Func<ClientInfo?> _getClientInfo;
        private readonly Action<LogLevel, string> _log;

        private const int MaxQueueSize = 500;
        private readonly List<ReportEvent> _queue = new List<ReportEvent>();
        private readonly object _lock = new object();
        private Timer? _timer;
        private int _flushing;

        public Batcher(UbaConfig cfg, IHttpTransport transport, Func<ClientInfo?> getClientInfo, Action<LogLevel, string> log)
        {
            _cfg = cfg;
            _transport = transport;
            _getClientInfo = getClientInfo;
            _log = log;
            StartTimer();
        }

        public void Enqueue(ReportEvent evt)
        {
            lock (_lock)
            {
                if (_queue.Count >= MaxQueueSize)
                {
                    _queue.RemoveAt(0);
                }
                _queue.Add(evt);
                if (_queue.Count >= _cfg.BatchSize)
                {
                    _ = FlushAsync();
                }
            }
        }

        public int Size
        {
            get { lock (_lock) return _queue.Count; }
        }

        public async Task<FlushResult> FlushAsync()
        {
            if (Interlocked.CompareExchange(ref _flushing, 1, 0) != 0)
                return new FlushResult { Success = true };

            List<ReportEvent> events;
            lock (_lock)
            {
                if (_queue.Count == 0)
                {
                    _flushing = 0;
                    return new FlushResult { Success = true };
                }
                events = new List<ReportEvent>(_queue);
                _queue.Clear();
            }

            try
            {
                return await SendWithRetryAsync(events).ConfigureAwait(false);
            }
            finally
            {
                _flushing = 0;
            }
        }

        private async Task<FlushResult> SendWithRetryAsync(List<ReportEvent> events)
        {
            var req = new PostReportRequest
            {
                AppId = _cfg.AppId,
                AppSecret = _cfg.AppSecret,
                Events = events,
                ClientInfo = _getClientInfo(),
            };
            string body = JsonSerializer.Serialize(req);
            string url = _cfg.Endpoint + _cfg.Path;

            FetchResult last;
            for (int attempt = 0; attempt <= _cfg.MaxRetries; attempt++)
            {
                last = await _transport.SendAsync(url, body, _cfg.Timeout).ConfigureAwait(false);

                if (last.Ok)
                {
                    if (last.Response != null && (last.Response.FailedCount ?? 0) > 0)
                    {
                        _log(LogLevel.Warn, $"upload partial failure: success={last.Response.SuccessCount} failed={last.Response.FailedCount}");
                    }
                    return new FlushResult { Success = true, Response = last.Response };
                }

                if (last.Status >= 400 && last.Status < 500 && last.Status != 429)
                {
                    _log(LogLevel.Error, $"upload rejected (no retry): {Summarize(last)}");
                    return new FlushResult { Success = false, Dropped = events.Count };
                }

                if (attempt < _cfg.MaxRetries)
                {
                    int delay = _cfg.RetryBaseDelay * (int)Math.Pow(2, attempt);
                    _log(LogLevel.Warn, $"upload failed (attempt {attempt + 1}), retry in {delay}ms: {Summarize(last)}");
                    await Task.Delay(delay).ConfigureAwait(false);
                }
                else
                {
                    _log(LogLevel.Error, $"dropping {events.Count} events after {_cfg.MaxRetries + 1} attempts: {Summarize(last)}");
                    return new FlushResult { Success = false, Dropped = events.Count };
                }
            }
            return new FlushResult { Success = false, Dropped = events.Count };
        }

        private static string Summarize(FetchResult r)
        {
            if (r.Exception != null) return r.Exception;
            if (r.Error != null) return $"status={r.Status} reason={r.Error.Reason} msg={r.Error.Message}";
            return $"status={r.Status}";
        }

        private void StartTimer()
        {
            _timer = new Timer(_ => { _ = FlushAsync(); }, null, _cfg.FlushInterval, _cfg.FlushInterval);
        }

        public void Dispose()
        {
            _timer?.Dispose();
            _timer = null;
        }
    }
}
