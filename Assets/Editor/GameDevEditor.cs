using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace EditorTools
{
    /// <summary>
    /// 日常开发菜单：新建游戏、出包、打开存档/日志目录。
    ///
    /// 这些是"做游戏"最常按的按钮，热更链路的底层工具仍在 HotUpdate/ 菜单下。
    /// </summary>
    public static class GameDevEditor
    {
        private const string MenuRoot = "Game/";

        // ── 新建游戏 ──────────────────────────────────────────────

        [MenuItem(MenuRoot + "新建游戏…", priority = 0)]
        public static void NewGameDialog()
        {
            var id = EditorInputDialog.Show("新建游戏", "游戏 id（小写字母/数字/下划线，用作程序集与目录名）", "");
            if (string.IsNullOrWhiteSpace(id))
            {
                return;
            }

            var name = EditorInputDialog.Show("新建游戏", "显示名（游戏大厅里显示）", id);
            RunNewGameScript(id.Trim(), string.IsNullOrWhiteSpace(name) ? id : name);
        }

        /// <summary>调用 tools/new_game.py 生成程序集、入口类、场景占位并登记清单。</summary>
        private static void RunNewGameScript(string id, string displayName)
        {
            var script = Path.Combine(Directory.GetCurrentDirectory(), "tools", "new_game.py");
            if (!File.Exists(script))
            {
                EditorUtility.DisplayDialog("新建游戏失败", $"找不到脚本: {script}", "OK");
                return;
            }

            foreach (var python in new[] { "python", "python3" })
            {
                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo(python)
                    {
                        WorkingDirectory = Directory.GetCurrentDirectory(),
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8
                    };
                    psi.ArgumentList.Add(script);
                    psi.ArgumentList.Add(id);
                    psi.ArgumentList.Add(displayName);

                    using var process = System.Diagnostics.Process.Start(psi);
                    var output = process.StandardOutput.ReadToEnd();
                    var error = process.StandardError.ReadToEnd();
                    process.WaitForExit();

                    if (process.ExitCode != 0)
                    {
                        Debug.LogError($"[NewGame] 脚本失败:\n{output}\n{error}");
                        EditorUtility.DisplayDialog("新建游戏失败", error + output, "OK");
                        return;
                    }

                    Debug.Log($"[NewGame] {output}");
                    AssetDatabase.Refresh();
                    var scenePath = $"Assets/AddressableAssets/Games/{id}/Scenes/Main.unity";
                    if (File.Exists(scenePath))
                    {
                        EditorScenes.OpenSceneSafe(scenePath);
                    }

                    return;
                }
                catch (Exception)
                {
                    // 换下一个解释器名再试
                }
            }

            EditorUtility.DisplayDialog("新建游戏失败", "未找到 python，请确认已安装并加入 PATH。", "OK");
        }

        // ── 出包 ──────────────────────────────────────────────────

        [MenuItem(MenuRoot + "打包当前平台（开发包）", priority = 20)]
        public static void BuildPlayer()
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            var scene = "Assets/AddressableAssets/Scenes/Splash.unity";
            var ext = target == BuildTarget.StandaloneWindows64 ? ".exe"
                : target == BuildTarget.Android ? ".apk"
                : target == BuildTarget.StandaloneOSX ? ".app"
                : string.Empty;

            var output = Path.Combine(
                Directory.GetCurrentDirectory(), "Build",
                $"{PlayerSettings.productName}_{target}{ext}");

            Directory.CreateDirectory(Path.GetDirectoryName(output) ?? "Build");

            if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.FromBuildTargetGroup(
                    BuildPipeline.GetBuildTargetGroup(target))) != ScriptingImplementation.IL2CPP)
            {
                Debug.LogWarning("[Build] 当前后端不是 IL2CPP，HybridCLR 只在 IL2CPP 下生效。");
            }

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scene },
                locationPathName = output,
                target = target,
                options = BuildOptions.None
            });

            if (report.summary.result == BuildResult.Succeeded)
            {
                Debug.Log($"[Build] 完成: {output} ({report.summary.totalSize / 1024 / 1024} MB)");
                EditorUtility.RevealInFinder(output);
            }
            else
            {
                Debug.LogError($"[Build] 失败: {report.summary.result}");
            }
        }

        // ── 目录快捷方式 ──────────────────────────────────────────

        [MenuItem(MenuRoot + "打开部署配置", priority = 40)]
        public static void OpenConfig()
        {
            HotUpdateBuildEditor.SelectHotUpdateConfig();
        }

        [MenuItem(MenuRoot + "打开存档目录", priority = 41)]
        public static void OpenSaveDir()
        {
            var dir = Path.Combine(Application.persistentDataPath, "save");
            Directory.CreateDirectory(dir);
            EditorUtility.RevealInFinder(dir);
        }

        [MenuItem(MenuRoot + "清空本地存档", priority = 43)]
        public static void ClearLocalSave()
        {
            var dir = Path.Combine(Application.persistentDataPath, "save");
            if (!Directory.Exists(dir) || Directory.GetFiles(dir).Length == 0)
            {
                Debug.Log($"[Save] 存档目录为空: {dir}");
                return;
            }

            if (!EditorUtility.DisplayDialog("清空本地存档", $"删除 {dir} 下所有存档？\n（不影响 Addressables 缓存与已下载 DLL）", "清空", "取消"))
            {
                return;
            }

            Directory.Delete(dir, true);
            Debug.Log($"[Save] 已清空存档: {dir}");
        }

        [MenuItem(MenuRoot + "打开 Player 日志目录", priority = 42)]
        public static void OpenLogDir()
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "AppData", "LocalLow", Application.companyName, Application.productName);
            if (Directory.Exists(dir))
            {
                EditorUtility.RevealInFinder(dir);
            }
            else
            {
                Debug.Log($"日志目录尚未生成: {dir}");
            }
        }
    }
}
