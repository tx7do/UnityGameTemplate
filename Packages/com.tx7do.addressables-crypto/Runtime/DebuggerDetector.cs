using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace AddressablesCrypto
{
    /// <summary>
    /// 反调试检测（尽力而为，不是安全边界）。
    ///
    /// 能挡的是「挂个调试器慢慢看」的路人；挡不住有耐心的人 ——
    /// 他可以直接跳过检测、改配置，或者干脆不调试、只 dump 内存。
    /// 所以这里只做「检测到就打日志/中断加载」，不指望它成为防线。
    ///
    /// 各平台能力不同：
    /// - Editor / Mono：Debugger.IsAttached 有效
    /// - IL2CPP：Debugger.IsAttached 恒为 false，只能靠平台特定手段
    /// - Android：读 /proc/self/status 的 TracerPid
    /// - iOS：无托管 API 可用，仅 Debugger.IsAttached
    ///
    /// 注意：IL2CPP 下 Debugger.IsAttached 恒为 false 是已知行为，
    /// 所以不要指望这个开关在真机上能挡住什么。
    /// </summary>
    public static class DebuggerDetector
    {
        /// <summary>
        /// 检测当前是否处于调试状态。
        /// </summary>
        public static bool IsDebuggerAttached()
        {
            if (Debugger.IsAttached)
            {
                return true;
            }

            return HasTracerPid();
        }

        /// <summary>
        /// 按配置执行检测：检测到就打日志，配置了 AbortOnDebugger 则返回 false。
        /// </summary>
        /// <param name="log">日志回调，null 则用 UnityEngine.Debug.Log</param>
        /// <returns>true 表示可以继续加载（未开启检测或未检测到）</returns>
        public static bool Check(Action<string> log = null)
        {
            var settings = CryptoSettings.Instance;
            if (settings == null || !settings.DetectDebugger)
            {
                return true;
            }

            if (!IsDebuggerAttached())
            {
                return true;
            }

            var message = "[Crypto] 检测到调试器";
            if (log != null)
            {
                log(message);
            }
            else
            {
                UnityEngine.Debug.LogWarning(message);
            }

            return !settings.AbortOnDebugger;
        }

        /// <summary>
        /// Android 上读 /proc/self/status 的 TracerPid：
        /// 非 0 表示有进程在跟踪本进程（调试器或 ptrace）。
        /// </summary>
        private static bool HasTracerPid()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                const string path = "/proc/self/status";
                if (!File.Exists(path))
                {
                    return false;
                }

                foreach (var line in File.ReadAllLines(path))
                {
                    if (!line.StartsWith("TracerPid:", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var value = line.Substring("TracerPid:".Length).Trim();
                    return int.TryParse(value, out var pid) && pid != 0;
                }
            }
            catch
            {
                // 读不到就算了，检测失败不影响正常流程
            }
#endif
            return false;
        }
    }
}
