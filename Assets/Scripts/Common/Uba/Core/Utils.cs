#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Uba
{
    internal static class Utils
    {
        private static readonly Random _rng = new Random();
        private static readonly object _rngLock = new object();

        public static string NewUuid() => Guid.NewGuid().ToString("D", CultureInfo.InvariantCulture);

        public static string ToRFC3339(DateTimeOffset? t = null)
        {
            var time = t ?? DateTimeOffset.UtcNow;
            return time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        }

        public static Dictionary<string, string> MergeProperties(
            params Dictionary<string, string>?[] sources)
        {
            var result = new Dictionary<string, string>();
            foreach (var src in sources)
            {
                if (src == null) continue;
                foreach (var kv in src)
                {
                    result[kv.Key] = kv.Value;
                }
            }
            return result;
        }

        public static string TrimAndLimit(string? s, int max)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            string t = s.Trim();
            var info = new StringInfo(t);
            if (info.LengthInTextElements > max)
            {
                return info.SubstringByTextElements(0, max);
            }
            return t;
        }

        public static string RandomString(int length)
        {
            const string chars = "abcdefghijklmnopqrstuvwxyz0123456789";
            lock (_rngLock)
            {
                var sb = new StringBuilder(length);
                for (int i = 0; i < length; i++)
                    sb.Append(chars[_rng.Next(chars.Length)]);
                return sb.ToString();
            }
        }
    }
}
