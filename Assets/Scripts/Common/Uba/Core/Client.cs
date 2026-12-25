#nullable enable
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Uba
{
    public interface IContextProvider
    {
        string GetDeviceId();
        string GetSessionId();
        string GetPlatform();
        ClientInfo? GetClientInfo();
    }

    public class DefaultContextProvider : IContextProvider
    {
        private readonly string _deviceId = Utils.NewUuid();
        private readonly string _sessionId = Utils.NewUuid();

        public string GetDeviceId() => _deviceId;
        public string GetSessionId() => _sessionId;
        public virtual string GetPlatform() => "dotnet";
        public virtual ClientInfo? GetClientInfo() => null;
    }

    public class UbaClient
    {
        private readonly UbaConfig _config;
        private readonly Batcher _batcher;
        private IContextProvider _context;
        private uint? _userId;
        private readonly object _superLock = new object();
        private Dictionary<string, string> _superProperties = new Dictionary<string, string>();

        public UbaClient(UbaConfig config, IHttpTransport? transport = null, IContextProvider? context = null)
        {
            Validate(config);
            _config = config;
            _config.Endpoint = (_config.Endpoint ?? "").TrimEnd('/');
            _context = context ?? new DefaultContextProvider();
            _batcher = new Batcher(_config, transport ?? new HttpClientTransport(), () => _context.GetClientInfo(), Log);
        }

        private static void Validate(UbaConfig c)
        {
            if (string.IsNullOrEmpty(c.AppId)) throw new System.ArgumentException("appId is required", nameof(c));
            if (string.IsNullOrEmpty(c.AppSecret)) throw new System.ArgumentException("appSecret is required", nameof(c));
            if (string.IsNullOrEmpty(c.Endpoint)) throw new System.ArgumentException("endpoint is required", nameof(c));
        }

        public void SetContextProvider(IContextProvider context) => _context = context;

        public void Track(string eventName, Dictionary<string, string>? properties = null, TrackOptions? options = null)
            => TrackBehavior(eventName, properties, options);

        public void TrackBehavior(string eventName, Dictionary<string, string>? properties = null, TrackOptions? options = null)
        {
            var evt = BuildEvent(EventType.Behavior, eventName, properties, options);
            evt.Behavior = new BehaviorEvent
            {
                EventAction = options?.EventAction,
                ObjectType = options?.ObjectType,
                ObjectId = options?.ObjectId,
                ObjectName = options?.ObjectName,
                DurationMs = options?.DurationMs,
                Amount = options?.Amount,
                Quantity = options?.Quantity,
                Score = options?.Score,
                Metrics = options?.Metrics,
                ServerId = options?.ServerId,
                Level = options?.Level,
            };
            _batcher.Enqueue(evt);
            if (_config.Debug) Log(LogLevel.Info, $"enqueued: {eventName} (queue={_batcher.Size})");
        }

        public void TrackRisk(string eventName, RiskEvent risk, TrackOptions? options = null)
        {
            var evt = BuildEvent(EventType.Risk, eventName, options?.Properties, options);
            evt.Risk = risk;
            _batcher.Enqueue(evt);
            if (_config.Debug) Log(LogLevel.Info, $"enqueued risk: {eventName} (queue={_batcher.Size})");
        }

        public void Identify(uint userId) => _userId = userId;

        public void ResetUser() => _userId = null;

        public void SetSuperProperties(Dictionary<string, string> props)
        {
            lock (_superLock)
            {
                foreach (var kv in props) _superProperties[kv.Key] = kv.Value;
            }
        }

        public void ClearSuperProperties()
        {
            lock (_superLock)
            {
                _superProperties.Clear();
            }
        }

        public Task<FlushResult> FlushAsync() => _batcher.FlushAsync();

        public int PendingCount => _batcher.Size;

        public void Dispose() => _batcher.Dispose();

        private ReportEvent BuildEvent(EventType type, string eventName, Dictionary<string, string>? properties, TrackOptions? options)
        {
            Dictionary<string, string> merged;
            lock (_superLock)
            {
                merged = Utils.MergeProperties(_superProperties, properties);
            }

            return new ReportEvent
            {
                EventType = type == EventType.Behavior ? "BEHAVIOR" : "RISK",
                EventId = Utils.NewUuid(),
                EventName = eventName,
                EventTime = Utils.ToRFC3339(),
                UserId = options?.UserId ?? _userId,
                DeviceId = options?.DeviceId ?? _context.GetDeviceId(),
                SessionId = options?.SessionId ?? _context.GetSessionId(),
                Platform = options?.Platform ?? _context.GetPlatform(),
                EventCategory = options?.EventCategory,
                EventAction = options?.EventAction,
                ObjectType = options?.ObjectType,
                ObjectId = options?.ObjectId,
                ObjectName = options?.ObjectName,
                DurationMs = options?.DurationMs,
                Amount = options?.Amount,
                Quantity = options?.Quantity,
                Score = options?.Score,
                Metrics = options?.Metrics,
                ServerId = options?.ServerId,
                Level = options?.Level,
                Properties = merged.Count > 0 ? merged : null,
            };
        }

        private void Log(LogLevel level, string msg)
        {
            if (!_config.Debug && level != LogLevel.Error) return;
            try
            {
                var prefix = level switch
                {
                    LogLevel.Error => "[UBA][ERROR]",
                    LogLevel.Warn => "[UBA][WARN]",
                    _ => "[UBA]",
                };
                System.Console.WriteLine($"{prefix} {msg}");
            }
            catch { }
        }
    }
}
