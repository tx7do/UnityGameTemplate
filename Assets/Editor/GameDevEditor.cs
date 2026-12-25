using System;
using System.IO;
using System.Text;
using Main;
using Main.Config;
using Main.Games;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EditorTools
{
    /// <summary>
    /// 日常开发菜单：新建游戏、出包、环境切换、打开存档/日志目录、调试开关。
    ///
    /// 这些是"做游戏"最常按的按钮，热更链路的底层工具仍在 HotUpdate/ 菜单下。
    /// 新建游戏是纯 C# 实现，不依赖 Python；tools/new_game.py 保留给命令行使用。
    /// </summary>
    public static class GameDevEditor
    {
        private const string MenuRoot = "Game/";

        // ── 新建游戏（原生 C#，不依赖 Python） ────────────────────

        [MenuItem(MenuRoot + "新建游戏…", priority = 0)]
        public static void NewGameDialog()
        {
            var id = EditorInputDialog.Show("新建游戏", "游戏 id（小写字母/数字/下划线，用作程序集与目录名）", "");
            if (string.IsNullOrWhiteSpace(id))
            {
                return;
            }

            var name = EditorInputDialog.Show("新建游戏", "显示名（游戏大厅里显示）", id);
            CreateNewGame(id.Trim(), string.IsNullOrWhiteSpace(name) ? id.Trim() : name);
        }

        /// <summary>
        /// 生成热更程序集、入口类、入口场景占位与资源目录，并登记到 games.json / GameScenes.json。
        /// 与 tools/new_game.py 的产物保持一致（脚本留给命令行用户）。
        /// </summary>
        internal static void CreateNewGame(string gameId, string displayName)
        {
            try
            {
                // 当前场景有未保存改动时先问保存（NewScene/OpenScene 都会丢改动）；用户取消就中止
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                {
                    return;
                }

                var pascal = Pascal(gameId);
                var asm = $"Hot.Game.{pascal}";
                var scriptDir = $"Assets/Scripts/HotUpdate/Games/{pascal}";
                var assetDir = $"Assets/AddressableAssets/Games/{gameId}";

                Debug.Log($"[NewGame] 新建游戏 {gameId} ({displayName}) → 程序集 {asm}");

                // 1) asmdef（引用与 new_game.py 模板一致）
                WriteFileIfMissing($"{scriptDir}/{asm}.asmdef",
                    "{\"name\": \"" + asm + "\",\n" +
                    "    \"rootNamespace\": \"\",\n" +
                    "    \"references\": [\n" +
                    "        \"Common\",\n" +
                    "        \"HotUpdate\",\n" +
                    "        \"Unity.Addressables\",\n" +
                    "        \"Unity.ResourceManager\",\n" +
                    "        \"Unity.TextMeshPro\"\n" +
                    "    ],\n" +
                    "    \"includePlatforms\": [],\n" +
                    "    \"excludePlatforms\": [],\n" +
                    "    \"allowUnsafeCode\": false,\n" +
                    "    \"overrideReferences\": false,\n" +
                    "    \"precompiledReferences\": [],\n" +
                    "    \"autoReferenced\": false,\n" +
                    "    \"defineConstraints\": [],\n" +
                    "    \"versionDefines\": [],\n" +
                    "    \"noEngineReferences\": false\n" +
                    "}");

                // 2) 入口类
                WriteFileIfMissing($"{scriptDir}/GameEntry.cs",
                    "using HotUpdate.Home;\n" +
                    "using UnityEngine;\n\n" +
                    $"namespace Hot.Game.{pascal}\n" +
                    "{\n" +
                    $"    /// <summary>{displayName} 的游戏入口（games.json 的 entryClass/entryMethod 指向这里）。</summary>\n" +
                    "    public static class GameEntry\n" +
                    "    {\n" +
                    "        public static void Run()\n" +
                    "        {\n" +
                    $"            Debug.Log(\"[{pascal}] 进入游戏\");\n\n" +
                    "            // 玩法初始化写在这里；框架能力（事件总线 / 对象池 / Tween / 存档）见 docs/GAME_DEV.md\n" +
                    "            // 返回大厅：GameMain.ReturnToHall();\n" +
                    "        }\n\n" +
                    "        public static void Exit()\n" +
                    "        {\n" +
                    $"            Debug.Log(\"[{pascal}] 退出游戏\");\n" +
                    "        }\n" +
                    "    }\n" +
                    "}\n");

                // 3) 入口场景占位（带相机与平行光）
                var scenePath = $"{assetDir}/Scenes/Main.unity";
                if (!File.Exists(scenePath))
                {
                    var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                    Directory.CreateDirectory(Path.GetDirectoryName(scenePath));
                    EditorSceneManager.SaveScene(scene, scenePath);
                }
                else
                {
                    Debug.Log($"[NewGame] 跳过（已存在）: {scenePath}");
                }

                EnsureFolders($"{assetDir}/Prefabs", $"{assetDir}/Audio");

                // 4) 登记到 games.json
                RegisterGameInManifest(gameId, displayName, asm);

                // 5) 登记到 GameScenes.json（地址 + label，与目录约定一致）
                RegisterScene($"games/{gameId}/Scenes/Main", $"games/{gameId}");

                AssetDatabase.Refresh();

                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                Debug.Log($"[NewGame] 完成。搭好场景后执行 HotUpdate/1 + HotUpdate/Addressables/2 打包。");
            }
            catch (Exception e)
            {
                Debug.LogError($"[NewGame] 新建游戏失败: {e}");
                EditorUtility.DisplayDialog("新建游戏失败", e.Message, "OK");
            }
        }

        internal static string Pascal(string gameId)
        {
            var parts = gameId.Replace("-", "_").Split('_');
            var result = new StringBuilder();
            foreach (var part in parts)
            {
                if (part.Length == 0)
                {
                    continue;
                }

                result.Append(char.ToUpperInvariant(part[0])).Append(part.Substring(1));
            }

            return result.ToString();
        }

        private static void WriteFileIfMissing(string path, string content)
        {
            if (File.Exists(path))
            {
                Debug.Log($"[NewGame] 跳过（已存在）: {path}");
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, content, new UTF8Encoding(false));
            Debug.Log($"[NewGame] 创建: {path}");
        }

        private static void EnsureFolders(params string[] folders)
        {
            foreach (var folder in folders)
            {
                if (!AssetDatabase.IsValidFolder(folder))
                {
                    var parent = Path.GetDirectoryName(folder).Replace('\\', '/');
                    var leaf = Path.GetFileName(folder);
                    if (!AssetDatabase.IsValidFolder(parent))
                    {
                        EnsureFolders(parent);
                    }

                    AssetDatabase.CreateFolder(parent, leaf);
                }
            }
        }

        /// <summary>把新游戏登记进 Assets/HotUpdate/games.json（幂等）。</summary>
        private static void RegisterGameInManifest(string gameId, string displayName, string asm)
        {
            HotUpdateBuildEditor.GameDefinitionFile manifest;
            try
            {
                manifest = HotUpdateBuildEditor.LoadGameDefinitions();
            }
            catch (FileNotFoundException)
            {
                manifest = new HotUpdateBuildEditor.GameDefinitionFile();
            }

            if (manifest.games.Exists(g => g.id == gameId))
            {
                Debug.Log($"[NewGame] games.json 已有 {gameId}，跳过登记");
                return;
            }

            manifest.games.Add(new HotUpdateBuildEditor.GameDefinition
            {
                id = gameId,
                name = displayName,
                dlls = { "Hot.Game.Shared.dll", $"{asm}.dll" },
                entryAssembly = asm,
                entryClass = $"Hot.Game.{Pascal(gameId)}.GameEntry",
                entryMethod = "Run",
                exitMethod = "Exit",
                scene = $"games/{gameId}/Scenes/Main",
                label = $"games/{gameId}",
            });

            File.WriteAllText("Assets/HotUpdate/games.json", JsonUtility.ToJson(manifest, true), new UTF8Encoding(false));
            Debug.Log("[NewGame] 已登记到 Assets/HotUpdate/games.json");
        }

        [Serializable]
        private class SceneRegistry
        {
            public System.Collections.Generic.List<SceneEntry> scenes = new();
        }

        [Serializable]
        private class SceneEntry
        {
            public string address;
            public string label;
        }

        /// <summary>把场景登记进 Assets/Editor/GameScenes.json（幂等）。</summary>
        private static void RegisterScene(string address, string label)
        {
            const string path = "Assets/Editor/GameScenes.json";
            var registry = File.Exists(path)
                ? JsonUtility.FromJson<SceneRegistry>(File.ReadAllText(path))
                : new SceneRegistry();
            registry.scenes ??= new System.Collections.Generic.List<SceneEntry>();

            if (registry.scenes.Exists(s => s.address == address))
            {
                Debug.Log($"[NewGame] 场景已登记（跳过）: {address}");
                return;
            }

            registry.scenes.Add(new SceneEntry { address = address, label = label });
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(registry, true) + "\n", new UTF8Encoding(false));
            Debug.Log($"[NewGame] 已登记场景: {address} (label={label})");
        }

        // ── 出包 ──────────────────────────────────────────────────

        [MenuItem(MenuRoot + "打包当前平台（开发包）", priority = 20)]
        public static void BuildPlayer()
        {
            BuildPlayerCore();
        }

        /// <summary>
        /// 出当前平台的开发包（Splash 场景 → Build/）。不弹窗，CI 与菜单共用。
        /// </summary>
        internal static void BuildPlayerCore()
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
                Debug.Log("[Build] 出包冒烟：把 Build/ 下的可执行文件带 --smoke-test 启动（tools/player_smoke.py 一条命令搞定）");
                EditorUtility.RevealInFinder(output);
            }
            else
            {
                Debug.LogError($"[Build] 失败: {report.summary.result}");
                throw new Exception($"出包失败: {report.summary.result}");
            }
        }

        // ── 环境切换 ──────────────────────────────────────────────

        [MenuItem(MenuRoot + "切换环境…", priority = 30)]
        public static void SwitchEnvironment()
        {
            var config = Resources.Load<HotUpdateConfig>(HotUpdateConfig.ResourcePath);
            if (config == null)
            {
                EditorUtility.DisplayDialog("切换环境", "没有 HotUpdateConfig 资产（HotUpdate/0 可创建）。", "OK");
                return;
            }

            var envs = config.Environments;
            var current = string.IsNullOrEmpty(config.ActiveEnvironmentName) ? "默认（serverBaseUrl）" : config.ActiveEnvironmentName;
            if (envs == null || envs.Count == 0)
            {
                var add = EditorInputDialog.Show(
                    "切换环境",
                    $"当前环境: {current}\n该配置还没有环境列表。\n输入要新增的环境名（如 dev / test / prod）：",
                    "");
                if (string.IsNullOrWhiteSpace(add))
                {
                    return;
                }

                var url = EditorInputDialog.Show("切换环境", $"'{add}' 的服务器地址:", HotUpdateConfig.DefaultServerBaseUrl);
                if (string.IsNullOrWhiteSpace(url))
                {
                    return;
                }

                config.AddOrUpdateEnvironment(add.Trim(), url.Trim());
                config.SelectEnvironment(add.Trim());
                SaveConfig(config, add.Trim());
                return;
            }

            var names = new StringBuilder("可选环境:\n");
            foreach (var env in envs)
            {
                names.AppendLine($"  {env.name}  →  {env.url}");
            }

            names.AppendLine("  （留空 = 回到默认 serverBaseUrl）");
            var picked = EditorInputDialog.Show("切换环境", $"当前环境: {current}\n\n{names}\n输入环境名:", config.ActiveEnvironmentName);
            if (picked == null)
            {
                return;
            }

            picked = picked.Trim();
            if (picked.Length == 0)
            {
                config.SelectEnvironment(string.Empty);
                SaveConfig(config, "默认（serverBaseUrl）");
                return;
            }

            if (!config.SelectEnvironment(picked))
            {
                // 没有这个名字的环境：当作新增
                var url = EditorInputDialog.Show("切换环境", $"环境 '{picked}' 不存在，输入它的服务器地址:", HotUpdateConfig.DefaultServerBaseUrl);
                if (string.IsNullOrWhiteSpace(url))
                {
                    return;
                }

                config.AddOrUpdateEnvironment(picked, url.Trim());
                config.SelectEnvironment(picked);
            }

            SaveConfig(config, picked);
        }

        /// <summary>保存配置并提醒：资源 URL 烘焙在 catalog 里，切环境后要重跑 Addressables Setup + Build。</summary>
        private static void SaveConfig(HotUpdateConfig config, string name)
        {
            EditorUtility.SetDirty(config);
            AssetDatabase.SaveAssets();
            Debug.Log($"[GameDev] 环境已切换到: {name}（服务器 {config.ServerBaseUrl}）\n" +
                      "注意：资源加载 URL 烘焙在 catalog 里，切换环境后需重跑 HotUpdate/Addressables/0 + 2。");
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
            if (!Directory.Exists(dir) || Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length == 0)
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

        [MenuItem(MenuRoot + "打开构建产物目录（Build）", priority = 44)]
        public static void OpenBuildDir()
        {
            var dir = Path.Combine(Directory.GetCurrentDirectory(), "Build");
            if (!Directory.Exists(dir))
            {
                Debug.Log($"[Build] 构建产物目录还不存在（先执行 Game/打包当前平台）: {dir}");
                return;
            }

            EditorUtility.RevealInFinder(dir);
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

        // ── 调试 ──────────────────────────────────────────────────

        [MenuItem(MenuRoot + "调试/显示调试 HUD", priority = 50)]
        private static void ToggleDebugHud()
        {
            DebugHud.SetEditorEnabled(!DebugHud.EditorEnabled);
            Menu.SetChecked(MenuRoot + "调试/显示调试 HUD", DebugHud.EditorEnabled);
            Debug.Log($"[DebugHud] Play 时显示调试 HUD: {(DebugHud.EditorEnabled ? "开" : "关")}（FPS / 内存 / 清单与游戏版本）");
        }

        [MenuItem(MenuRoot + "调试/显示调试 HUD", true, priority = 50)]
        private static bool ToggleDebugHudValidate()
        {
            Menu.SetChecked(MenuRoot + "调试/显示调试 HUD", DebugHud.EditorEnabled);
            return true;
        }
    }
}
