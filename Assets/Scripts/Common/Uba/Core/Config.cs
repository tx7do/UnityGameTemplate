#nullable enable
using System.Collections.Generic;

namespace Uba
{
    /// <summary>日志级别</summary>
    public enum LogLevel
    {
        Info,
        Warn,
        Error,
    }

    /// <summary>SDK 配置</summary>
    public class UbaConfig
    {
        public string AppId { get; set; } = "";
        public string AppSecret { get; set; } = "";
        public string Endpoint { get; set; } = "";
        public string Path { get; set; } = "/uba/v1/report";
        public int BatchSize { get; set; } = 20;
        public int FlushInterval { get; set; } = 5000;
        public int MaxRetries { get; set; } = 3;
        public int Timeout { get; set; } = 8000;
        public int RetryBaseDelay { get; set; } = 1000;
        public bool Debug { get; set; } = false;
    }

    /// <summary>track 方法的可选参数</summary>
    public class TrackOptions
    {
        public string? EventCategory { get; set; }
        public uint? UserId { get; set; }
        public string? DeviceId { get; set; }
        public string? SessionId { get; set; }
        public string? Platform { get; set; }
        public string? EventAction { get; set; }
        public string? ObjectType { get; set; }
        public string? ObjectId { get; set; }
        public string? ObjectName { get; set; }
        public uint? DurationMs { get; set; }
        public string? Amount { get; set; }
        public uint? Quantity { get; set; }
        public int? Score { get; set; }
        public Dictionary<string, double>? Metrics { get; set; }
        public Dictionary<string, string>? Properties { get; set; }
        public string? ServerId { get; set; }
        public uint? Level { get; set; }
    }
}
