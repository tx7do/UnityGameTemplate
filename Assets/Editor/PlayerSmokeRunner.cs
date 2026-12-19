using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Main;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace EditorTools
{
    /// <summary>
    /// 出包冒烟的编辑器侧：一条命令完成「出包 → 起本地服务器 → 带参数跑 Player → 按退出码判定」。
    ///
    /// 判定由 Main.SmokeTest 在 Player 里写出（进入游戏 0 / 流程失败 1 / 超时 2）。
    /// 这是 Editor 测不到的那条路径（读已下载 DLL → 解密 → Assembly.Load、AOT 元数据）的
    /// 自动化入口——文档里「出包验证」一节的自动化版。
    /// python 版（tools/player_smoke.py）保留给 CI；本类让编辑器里不依赖 Python 也能跑。
    /// </summary>
    public static class PlayerSmokeRunner
    {
        private const int DefaultTimeoutSeconds = 300;

        /// <summary>出包 → 自动起服务器 → 冒烟，全流程一条命令。</summary>
        [MenuItem("Game/出包并冒烟", priority = 21)]
        public static void BuildAndSmoke()
        {
            GameDevEditor.BuildPlayerCore(); // 失败会抛异常中断
            RunSmokeWithDialog();
        }

        /// <summary>只冒烟（用 Build/ 下最新的产物）。</summary>
        [MenuItem("Game/出包冒烟（已有产物）", priority = 22)]
        public static void RunSmokeMenu()
        {
            RunSmokeWithDialog();
        }

        private static void RunSmokeWithDialog()
        {
            var player = FindNewestPlayer(Path.Combine(Directory.GetCurrentDirectory(), "Build"));
            if (player == null)
            {
                EditorUtility.DisplayDialog("出包冒烟", "Build/ 下没有可执行文件。先执行 Game/打包当前平台（开发包）。", "OK");
                return;
            }

            // 冒烟必须能下载热更内容：本地服务器没起就替用户拉起，结束后关掉自己起的
            var startedHere = !HotUpdateLocalServer.IsRunning && HotUpdateLocalServer.StartWithSavedSettings();

            try
            {
                Debug.Log($"[SmokeRunner] 冒烟开始: {player}（超时 {DefaultTimeoutSeconds}s）");
                var sw = Stopwatch.StartNew();
                var code = Run(player, DefaultTimeoutSeconds);
                sw.Stop();

                if (code == 0)
                {
                    Debug.Log($"[SmokeRunner] ✔ 冒烟通过（{sw.Elapsed.TotalSeconds:0}s）");
                    EditorUtility.DisplayDialog("冒烟通过", $"Player 进入游戏并正常退出（{sw.Elapsed.TotalSeconds:0}s）。\n\n{player}", "OK");
                }
                else
                {
                    var reason = code switch
                    {
                        1 => "启动流程失败（清单/下载/加载/门禁/停服）",
                        2 => $"超时：{SmokeTest.TimeoutSeconds:0}s 未进入游戏",
                        _ => $"异常退出码 {code}",
                    };
                    Debug.LogError($"[SmokeRunner] ✗ 冒烟失败（{reason}，{sw.Elapsed.TotalSeconds:0}s）——详见 Player 日志");
                    EditorUtility.DisplayDialog("冒烟失败",
                        $"{reason}\n\n日志目录见菜单 Game/打开 Player 日志目录。\n{player}", "OK");
                }
            }
            finally
            {
                if (startedHere)
                {
                    HotUpdateLocalServer.Stop();
                }
            }
        }

        /// <summary>找 Build/ 下最新的可执行文件（模板的出包目标）。</summary>
        internal static string FindNewestPlayer(string buildDir)
        {
            if (!Directory.Exists(buildDir))
            {
                return null;
            }

            return Directory.GetFiles(buildDir, "*.exe")
                .OrderBy(File.GetLastWriteTime)
                .LastOrDefault();
        }

        /// <summary>
        /// 带 --smoke-test 启动 Player，阻塞等待退出。
        /// 返回退出码；超时杀进程并返回 -1。
        /// </summary>
        internal static int Run(string playerPath, int timeoutSeconds)
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = playerPath,
                    Arguments = Main.SmokeTest.ArgName,
                    WorkingDirectory = Path.GetDirectoryName(playerPath) ?? ".",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                },
                EnableRaisingEvents = false,
            };
            process.Start();
            if (!process.WaitForExit(timeoutSeconds * 1000))
            {
                process.Kill();
                return -1;
            }

            return process.ExitCode;
        }
    }
}
