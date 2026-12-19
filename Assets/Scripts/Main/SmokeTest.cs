using System.Collections;
using UnityEngine;

namespace Main
{
    /// <summary>
    /// 出包冒烟：给 Player 传 <c>--smoke-test</c> 启动，进入游戏后以退出码 0 退出；
    /// 启动流程任何一步失败以 1 退出；超时没进去以 2 退出。
    ///
    /// Editor 测不到的路径（读已下载 DLL → 解密 → Assembly.Load、AOT 元数据）只有出包才能验证，
    /// 这个开关让 CI 能自动判定出包是否还能跑（tools/player_smoke.py 负责启动并读退出码）。
    /// 日志里会打出 <c>[SmokeTest] PASS</c> / <c>[SmokeTest] FAIL: 原因</c>。
    /// </summary>
    public static class SmokeTest
    {
        public const string ArgName = "--smoke-test";

        /// <summary>这么久还没进入游戏就算失败。</summary>
        public const float TimeoutSeconds = 120f;

        private static bool _enabled;
        private static bool _finished;
        private static MonoBehaviour _host;

        /// <summary>是否带 --smoke-test 启动。</summary>
        public static bool IsEnabled => _enabled;

        /// <summary>启动时调一次：解析命令行，开了就挂上超时看门狗。</summary>
        public static void Configure(MonoBehaviour host)
        {
            _finished = false;
            _host = host;
            _enabled = false;
            foreach (var arg in System.Environment.GetCommandLineArgs())
            {
                if (string.Equals(arg, ArgName, System.StringComparison.OrdinalIgnoreCase))
                {
                    _enabled = true;
                }
            }

            if (!_enabled)
            {
                return;
            }

            Debug.Log($"[SmokeTest] 冒烟模式：{TimeoutSeconds:0}s 内未进入游戏视为失败");
            host.StartCoroutine(Watchdog());
        }

        /// <summary>启动流程里的可重试/阻断失败都调它。</summary>
        public static void Fail(string reason)
        {
            if (!_enabled || _finished)
            {
                return;
            }

            _finished = true;
            Debug.LogError($"[SmokeTest] FAIL: {reason}");
            Quit(1, 0.5f);
        }

        /// <summary>成功进入游戏场景后调它。</summary>
        public static void Pass()
        {
            if (!_enabled || _finished)
            {
                return;
            }

            _finished = true;
            Debug.Log("[SmokeTest] PASS: 已进入游戏");
            Quit(0, 3f);
        }

        private static IEnumerator Watchdog()
        {
            yield return new WaitForSecondsRealtime(TimeoutSeconds);
            Fail("超时：未在 " + TimeoutSeconds.ToString("0") + "s 内进入游戏");
        }

        private static void Quit(int code, float delaySeconds)
        {
            if (_host != null)
            {
                _host.StartCoroutine(QuitAfter(code, delaySeconds));
            }
        }

        private static IEnumerator QuitAfter(int code, float delaySeconds)
        {
            // 留一点时间把首帧渲染出来、日志刷出去
            yield return new WaitForSecondsRealtime(delaySeconds);
#if UNITY_EDITOR
            Debug.Log($"[SmokeTest] Editor 下不退出（退出码应为 {code}）");
#else
            Application.Quit(code);
#endif
        }
    }
}
