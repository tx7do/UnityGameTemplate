using System;

namespace AddressablesCrypto
{
    /// <summary>
    /// 加密相关日志的统一出口。
    ///
    /// 为什么需要它：日志里会带路径、类名、密钥来源这些内部结构，
    /// 发布版被人翻日志面板就能看出「这里在做加密、密钥从哪来」。
    ///
    /// 配了 <see cref="CryptoSettings.QuietLogs"/> 后这些日志静默；
    /// 错误与警告不受影响 —— 出了问题还是要知道的。
    /// </summary>
    public static class CryptoLog
    {
        /// <summary>普通日志：受 QuietLogs 控制。</summary>
        public static void Info(string message)
        {
            if (IsQuiet())
            {
                return;
            }

            UnityEngine.Debug.Log(message);
        }

        /// <summary>警告：始终输出（除非调用方显式传了日志回调）。</summary>
        public static void Warn(string message)
        {
            UnityEngine.Debug.LogWarning(message);
        }

        /// <summary>错误：始终输出。</summary>
        public static void Error(string message)
        {
            UnityEngine.Debug.LogError(message);
        }

        /// <summary>把日志交给调用方的回调；回调为 null 时按 QuietLogs 决定是否打。</summary>
        public static void Info(string message, Action<string> callback)
        {
            if (callback != null)
            {
                callback(message);
                return;
            }

            Info(message);
        }

        private static bool IsQuiet()
        {
            var settings = CryptoSettings.Instance;
            return settings != null && settings.QuietLogs;
        }
    }
}
