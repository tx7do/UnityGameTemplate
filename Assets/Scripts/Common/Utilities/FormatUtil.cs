namespace Common.Utilities
{
    /// <summary>字节数与速度的显示格式（下载进度、缓存占用共用）。</summary>
    public static class FormatUtil
    {
        /// <summary>1023 → "1023 B"，1536 → "1.5 KB"，20 MB → "20.0 MB"。</summary>
        public static string Bytes(long bytes)
        {
            if (bytes < 1024)
            {
                return $"{bytes} B";
            }

            if (bytes < 1024 * 1024)
            {
                return $"{bytes / 1024.0:0.#} KB";
            }

            if (bytes < 1024L * 1024 * 1024)
            {
                return $"{bytes / (1024.0 * 1024):0.0} MB";
            }

            return $"{bytes / (1024.0 * 1024 * 1024):0.00} GB";
        }

        /// <summary>每秒字节数 → "1.2 MB/s"。速度未知（&lt; 0）返回空串。</summary>
        public static string Speed(float bytesPerSecond)
        {
            if (bytesPerSecond < 0f)
            {
                return string.Empty;
            }

            return Bytes((long)bytesPerSecond) + "/s";
        }
    }
}
