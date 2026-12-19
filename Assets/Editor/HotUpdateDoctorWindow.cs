using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HybridCLR.Installer;
using Main.Config;
using Main.Games;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace EditorTools
{
    /// <summary>单条诊断结果。</summary>
    internal class DoctorIssue
    {
        public enum Level
        {
            Ok,
            Info,
            Warn,
            Error,
        }

        public string Section;
        public Level Severity;
        public string Message;
        public string Fix;

        public DoctorIssue(string section, Level severity, string message, string fix = null)
        {
            Section = section;
            Severity = severity;
            Message = message;
            Fix = fix;
        }
    }

    /// <summary>
    /// 热更诊断台（菜单 Game/热更诊断台）：一键体检整条热更链路，不用再按文档逐条人肉核对。
    ///
    /// 四个分区：
    /// - 环境：HybridCLR 安装、IL2CPP 后端、Addressables 初始化、部署配置资产
    /// - 清单：源清单 → 服务器清单 → 内置清单的一致性；**每个 DLL 的 MD5 与磁盘文件逐个比对**
    ///   （能抓到「开了加密但清单没按密文回填」这类真机上下载校验必挂、Editor 却测不出的问题）；
    ///   入口类能否在已编译程序集中找到（改名/断链一眼可见）
    /// - 本地缓存：各游戏 state.json 与本地 DLL 的校验、被中断更新留下的临时目录
    /// - 上线预检：CDN 地址、停服开关、加密密钥、验签配置、混淆产物
    ///
    /// 打开窗口自动跑一遍；「重新检查」随时重跑。
    /// </summary>
    public class HotUpdateDoctorWindow : EditorWindow
    {
        private readonly List<DoctorIssue> _issues = new();
        private Vector2 _scroll;
        private bool _hasRun;

        [MenuItem("Game/热更诊断台", priority = 10)]
        public static void Open()
        {
            var window = GetWindow<HotUpdateDoctorWindow>("热更诊断台");
            window.minSize = new Vector2(560f, 420f);
        }

        private void OnEnable()
        {
            RunAllChecks();
        }

        private void OnGUI()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("重新检查", EditorStyles.toolbarButton, GUILayout.Width(90)))
                {
                    RunAllChecks();
                }

                GUILayout.FlexibleSpace();
                var errors = _issues.Count(i => i.Severity == DoctorIssue.Level.Error);
                var warns = _issues.Count(i => i.Severity == DoctorIssue.Level.Warn);
                GUILayout.Label(
                    $"{'✔'} 通过 {_issues.Count(i => i.Severity == DoctorIssue.Level.Ok)}    " +
                    $"提示 {_issues.Count(i => i.Severity == DoctorIssue.Level.Info)}    " +
                    $"<color=#d7a22a>警告 {warns}</color>    " +
                    $"<color=#e04a3a>错误 {errors}</color>",
                    EditorStyles.toolbarButton);
            }

            _scroll = GUILayout.BeginScrollView(_scroll);

            if (!_hasRun)
            {
                GUILayout.Label("正在检查…", EditorStyles.centeredGreyMiniLabel);
                GUILayout.EndScrollView();
                return;
            }

            var currentSection = string.Empty;
            foreach (var issue in _issues)
            {
                if (issue.Section != currentSection)
                {
                    currentSection = issue.Section;
                    EditorGUILayout.Space(6);
                    EditorGUILayout.LabelField(currentSection, EditorStyles.boldLabel);
                }

                DrawIssue(issue);
            }

            EditorGUILayout.Space(8);
            GUILayout.EndScrollView();

            // 常用操作直达：检查完发现问题，一键跳到对应动作
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                if (GUILayout.Button("清本地热更缓存", EditorStyles.toolbarButton))
                {
                    HotUpdateCacheMenu.ClearLocalHotUpdateCache();
                    RunAllChecks();
                }

                if (GUILayout.Button("打开存档目录", EditorStyles.toolbarButton))
                {
                    GameDevEditor.OpenSaveDir();
                }

                if (GUILayout.Button("打开日志目录", EditorStyles.toolbarButton))
                {
                    GameDevEditor.OpenLogDir();
                }

                if (GUILayout.Button("打开服务器输出", EditorStyles.toolbarButton))
                {
                    HotUpdateBuildEditor.OpenServerOutputFolder();
                }
            }
        }

        private static void DrawIssue(DoctorIssue issue)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var icon = issue.Severity switch
                {
                    DoctorIssue.Level.Ok => "✔",
                    DoctorIssue.Level.Info => "ℹ",
                    DoctorIssue.Level.Warn => "⚠",
                    _ => "✘",
                };
                var color = issue.Severity switch
                {
                    DoctorIssue.Level.Ok => "#4a9e4a",
                    DoctorIssue.Level.Info => "#888888",
                    DoctorIssue.Level.Warn => "#d7a22a",
                    _ => "#e04a3a",
                };

                GUILayout.Label($"<color={color}>{icon}</color>", GUILayout.Width(18));
                var style = new GUIStyle(EditorStyles.wordWrappedLabel) { richText = true };
                GUILayout.Label(issue.Message, style);
            }

            if (!string.IsNullOrEmpty(issue.Fix))
            {
                EditorGUILayout.LabelField("    建议: " + issue.Fix, EditorStyles.miniLabel);
            }
        }

        // ── 检查逻辑 ──────────────────────────────────────────────

        private void RunAllChecks()
        {
            _issues.Clear();
            try
            {
                CheckEnvironment(_issues);
                CheckManifests(_issues);
                CheckLocalCache(_issues);
                CheckReleaseReadiness(_issues);
            }
            catch (Exception e)
            {
                _issues.Add(new DoctorIssue("诊断", DoctorIssue.Level.Error, "检查过程异常: " + e.Message));
            }

            _hasRun = true;
            Repaint();
        }

        private static void CheckEnvironment(List<DoctorIssue> issues)
        {
            const string section = "环境";

            var target = EditorUserBuildSettings.activeBuildTarget;
            issues.Add(new DoctorIssue(section, DoctorIssue.Level.Info, $"当前构建平台: {target}"));

            issues.Add(HotUpdateLocalServer.IsRunning
                ? new DoctorIssue(section, DoctorIssue.Level.Ok,
                    $"本地热更服务器运行中（端口 {HotUpdateLocalServer.Port}）")
                : new DoctorIssue(section, DoctorIssue.Level.Info,
                    "本地热更服务器未运行（菜单 Game/本地热更服务器，进 Play 会自动启动）"));

            var backend = PlayerSettings.GetScriptingBackend(
                NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(target)));
            issues.Add(backend == ScriptingImplementation.IL2CPP
                ? new DoctorIssue(section, DoctorIssue.Level.Ok, "Scripting Backend = IL2CPP")
                : new DoctorIssue(section, DoctorIssue.Level.Warn, "Scripting Backend 不是 IL2CPP",
                    "HybridCLR 的 AOT 元数据只在 IL2CPP 下生效；Project Settings → Player → Other Settings 里切换。"));

            try
            {
                var installer = new InstallerController();
                issues.Add(installer.HasInstalledHybridCLR()
                    ? new DoctorIssue(section, DoctorIssue.Level.Ok,
                        $"HybridCLR 已安装（il2cpp_plus {installer.Il2cppPlusLocalVersion ?? "?"}，包版本 {installer.PackageVersion}）")
                    : new DoctorIssue(section, DoctorIssue.Level.Error, "HybridCLR 本机环境未安装",
                        "菜单 HybridCLR/Installer… → Install（换 Unity 版本后必须重装，否则真机在热更初始化阶段直接崩）。"));
            }
            catch (Exception e)
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Warn,
                    "HybridCLR 安装状态检查失败: " + e.Message, "打开 HybridCLR/Installer… 确认一次。"));
            }

            var addressablesReady = AddressableAssetSettingsDefaultObject.SettingsExists
                                    && AddressableAssetSettingsDefaultObject.Settings != null;
            issues.Add(addressablesReady
                ? new DoctorIssue(section, DoctorIssue.Level.Ok, "Addressables 已初始化")
                : new DoctorIssue(section, DoctorIssue.Level.Error, "Addressables 未初始化",
                    "菜单 HotUpdate/Addressables/0. Setup Addressables Settings。"));

            if (addressablesReady)
            {
                var settings = AddressableAssetSettingsDefaultObject.Settings;
                try
                {
                    var profileId = settings.activeProfileId;
                    var loadPath = settings.profileSettings.EvaluateString(profileId, RemoteLoadPathVariable);
                    issues.Add(IsLocalUrl(loadPath)
                        ? new DoctorIssue(section, DoctorIssue.Level.Info, $"Remote.LoadPath = {loadPath}（本地开发配置）")
                        : new DoctorIssue(section, DoctorIssue.Level.Ok, $"Remote.LoadPath = {loadPath}"));
                }
                catch (Exception)
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Warn,
                        "Remote.LoadPath 无法求值（Profile 变量缺失？）", "重跑 HotUpdate/Addressables/0. Setup。"));
                }
            }

            var config = Resources.Load<HotUpdateConfig>(HotUpdateConfig.ResourcePath);
            issues.Add(config != null
                ? new DoctorIssue(section, DoctorIssue.Level.Ok,
                    $"部署配置就绪（服务器: {config.ServerBaseUrl}，环境: {(string.IsNullOrEmpty(config.ActiveEnvironmentName) ? "默认" : config.ActiveEnvironmentName)}）")
                : new DoctorIssue(section, DoctorIssue.Level.Warn, "Assets/Resources/HotUpdateConfig.asset 不存在",
                    "运行时会用代码内默认值兜底；菜单 HotUpdate/0 可创建。"));

            issues.Add(File.Exists(Path.Combine("Assets/HotUpdate", "games.json"))
                ? new DoctorIssue(section, DoctorIssue.Level.Ok, "源清单 Assets/HotUpdate/games.json 存在")
                : new DoctorIssue(section, DoctorIssue.Level.Error, "源清单 Assets/HotUpdate/games.json 不存在",
                    "菜单 Game/新建游戏… 会自动创建。"));
        }

        private const string RemoteLoadPathVariable = "<serverBaseUrl>/Addressables/[BuildTarget]";

        private static bool IsLocalUrl(string url)
        {
            return url.Contains("127.0.0.1") || url.Contains("localhost");
        }

        private static void CheckManifests(List<DoctorIssue> issues)
        {
            const string section = "清单";

            HotUpdateBuildEditor.GameDefinitionFile source;
            try
            {
                source = HotUpdateBuildEditor.LoadGameDefinitions();
            }
            catch (Exception e)
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Error, "源清单读取失败: " + e.Message));
                return;
            }

            issues.Add(new DoctorIssue(section, DoctorIssue.Level.Ok,
                $"源清单有效: {source.games.Count} 个游戏 ({string.Join(", ", source.games.ConvertAll(g => g.id))})"));

            var serverJson = Path.Combine(HotUpdateBuildEditor.ServerOutputDir, "games.json");
            var builtinJson = Path.Combine(HotUpdateBuildEditor.StreamingDir, "games.json");
            var hasServer = File.Exists(serverJson);
            var hasBuiltin = File.Exists(builtinJson);

            issues.Add(hasServer
                ? new DoctorIssue(section, DoctorIssue.Level.Ok, "服务器清单已生成（HybridCLRData/ServerOutput/games.json）")
                : new DoctorIssue(section, DoctorIssue.Level.Warn, "服务器清单不存在",
                    "菜单 HotUpdate/1. Build HotUpdate Package 一键打包。"));

            issues.Add(hasBuiltin
                ? new DoctorIssue(section, DoctorIssue.Level.Ok, "内置兜底清单已生成（Assets/StreamingAssets/games.json）")
                : new DoctorIssue(section, DoctorIssue.Level.Warn, "内置兜底清单不存在（离线/首次安装走不了内置版本）",
                    "菜单 HotUpdate/1. Build HotUpdate Package 一键打包。"));

            if (!hasServer)
            {
                return;
            }

            var server = TryLoadRegistry(serverJson);
            if (server == null)
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Error, "服务器清单解析失败（不是有效的 games.json）"));
                return;
            }

            if (hasBuiltin)
            {
                var builtin = TryLoadRegistry(builtinJson);
                if (builtin == null)
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Error, "内置清单解析失败"));
                }
                else
                {
                    issues.Add(builtin.version == server.version
                        ? new DoctorIssue(section, DoctorIssue.Level.Ok,
                            $"内置与服务器清单同批次（version={server.version}）")
                        : new DoctorIssue(section, DoctorIssue.Level.Error,
                            $"内置清单 version={builtin.version} 与服务器 version={server.version} 不一致",
                            "清单必须同批产出；菜单 HotUpdate/1 重新一键打包。"));

                    if (builtin.games.Count != server.games.Count)
                    {
                        issues.Add(new DoctorIssue(section, DoctorIssue.Level.Error,
                            $"内置 {builtin.games.Count} 个游戏 vs 服务器 {server.games.Count} 个游戏"));
                    }
                }
            }

            // 逐游戏核对：定义齐了没有、入口能不能找到、DLL 哈希对不对
            foreach (var def in source.games)
            {
                CheckGameManifest(section, issues, def, server, HotUpdateBuildEditor.ServerOutputDir, "服务器");
                if (hasBuiltin)
                {
                    CheckGameManifest(section, issues, def, TryLoadRegistry(builtinJson),
                        HotUpdateBuildEditor.StreamingDir, "内置");
                }
            }

            // catalog 版本与主包 bundleVersion 一致性：catalog 以 bundleVersion 命名，
            // 升了版本号没重打 Addressables，客户端就会拉不到新 catalog（v1.1.0 时差点踩）
            var catalogDir = Path.Combine("ServerData", EditorUserBuildSettings.activeBuildTarget.ToString());
            var catalogWarning = CatalogVersionWarning(catalogDir, PlayerSettings.bundleVersion);
            if (catalogWarning != null)
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Error, catalogWarning,
                    "菜单 HotUpdate/Addressables/2. Build Addressables 重新构建。"));
            }
            else if (Directory.Exists(catalogDir) && Directory.GetFiles(catalogDir, "catalog_*.bin").Length > 0)
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Ok,
                    $"Addressables catalog 与主包版本一致 (v{PlayerSettings.bundleVersion})"));
            }
        }

        /// <summary>
        /// 校验构建产物里的 catalog 版本与主包版本一致（catalog_{bundleVersion}.bin）。
        /// 目录不存在或还没有任何 catalog 时返回 null（交给其它检查报告「未打包」）；
        /// 有 catalog 但没有匹配版本的那份，返回错误文案。
        /// </summary>
        internal static string CatalogVersionWarning(string serverDataDir, string bundleVersion)
        {
            if (!Directory.Exists(serverDataDir))
            {
                return null;
            }

            var catalogs = Directory.GetFiles(serverDataDir, "catalog_*.bin")
                .Select(Path.GetFileName)
                .ToList();
            if (catalogs.Count == 0)
            {
                return null;
            }

            var expected = $"catalog_{bundleVersion}.bin";
            if (catalogs.Contains(expected))
            {
                return null;
            }

            return $"ServerData 里的 catalog（{string.Join(", ", catalogs.Take(2))}）与主包版本 v{bundleVersion} 不一致——" +
                   "改了 bundleVersion 后没有重打 Addressables，客户端会拉不到新 catalog";
        }

        private static void CheckGameManifest(string section, List<DoctorIssue> issues,
            HotUpdateBuildEditor.GameDefinition def, GameRegistry published, string dir, string tag)
        {
            if (published == null)
            {
                return;
            }

            var game = published.Find(def.id);
            if (game == null)
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Error,
                    $"[{tag}] 游戏 {def.id} 不在发布清单里", "菜单 HotUpdate/6 或 HotUpdate/1 重新生成清单。"));
                return;
            }

            if (string.IsNullOrEmpty(game.entryClass) || string.IsNullOrEmpty(game.entryMethod))
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Error,
                    $"[{tag}] 游戏 {def.id} 的入口字段为空"));
            }
            else if (!EntryTypeResolvable(def.entryClass))
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Error,
                    $"[{tag}] 入口类 {def.entryClass} 在已编译程序集中找不到（改名后没重编译？）",
                    "确认类名与命名空间；改过名的话重跑 HotUpdate/1。"));
            }
            else
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Ok,
                    $"[{tag}] {def.id}: 入口 {def.entryClass}.{def.entryMethod} 可解析"));
            }

            if (game.dlls == null || game.dlls.Count == 0)
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Error, $"[{tag}] 游戏 {def.id} 没有声明 DLL"));
                return;
            }

            foreach (var entry in game.dlls)
            {
                var dllPath = Path.Combine(dir, Path.GetFileName(entry.name));
                if (!File.Exists(dllPath))
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Error,
                        $"[{tag}] {def.id}: DLL 文件缺失 {entry.name}", "重跑 HotUpdate/1。"));
                    continue;
                }

                string actual;
                try
                {
                    actual = CryptoUtilsForDoctor(File.ReadAllBytes(dllPath));
                }
                catch (Exception e)
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Warn,
                        $"[{tag}] {def.id}: 读不了 {entry.name}（{e.Message}）"));
                    continue;
                }

                if (string.IsNullOrEmpty(entry.md5))
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Warn,
                        $"[{tag}] {def.id}: {entry.name} 清单里没有 MD5"));
                }
                else if (!string.Equals(actual, entry.md5, StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Error,
                        $"[{tag}] {def.id}: {entry.name} 清单 MD5 与磁盘文件不一致" +
                        $"（清单 {Short(entry.md5)} vs 实际 {Short(actual)}，大小 清单 {entry.size} vs 实际 {new FileInfo(dllPath).Length}）",
                        "开了 DLL 加密但清单没按密文回填就会这样（真机上下载校验必挂）。重跑 HotUpdate/1 一键打包。"));
                }
                else
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Ok,
                        $"[{tag}] {def.id}: {entry.name} 哈希一致 ({new FileInfo(dllPath).Length} B)"));
                }
            }
        }

        private static string CryptoUtilsForDoctor(byte[] data)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            var sb = new StringBuilder();
            foreach (var b in md5.ComputeHash(data))
            {
                sb.Append(b.ToString("x2"));
            }

            return sb.ToString();
        }

        private static string Short(string hash)
        {
            return string.IsNullOrEmpty(hash) || hash.Length <= 10 ? hash : hash.Substring(0, 10) + "…";
        }

        /// <summary>Editor 下入口按真名编译：清单里的（可能是混淆名的）入口最终能否落到这个类型。</summary>
        internal static bool EntryTypeResolvable(string sourceEntryClass)
        {
            if (string.IsNullOrEmpty(sourceEntryClass))
            {
                return false;
            }

            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetType(sourceEntryClass) != null)
                {
                    return true;
                }
            }

            return false;
        }

        private static void CheckLocalCache(List<DoctorIssue> issues)
        {
            const string section = "本地缓存";

            var dataDir = Path.Combine(Application.persistentDataPath, "Data");
            issues.Add(new DoctorIssue(section, DoctorIssue.Level.Info,
                $"缓存目录: {dataDir}（热更数据 {FormatBytes(Common.Storage.CacheManager.GameDataBytes)}，" +
                $"Bundle 缓存 {FormatBytes(Common.Storage.CacheManager.BundleCacheBytes)}）"));

            var gamesDir = Path.Combine(dataDir, "games");
            if (!Directory.Exists(gamesDir))
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Info, "还没有任何已下载的游戏缓存（相当于首次安装）"));
                return;
            }

            foreach (var gameDir in Directory.GetDirectories(gamesDir))
            {
                var gameId = Path.GetFileName(gameDir);
                var statePath = Path.Combine(gameDir, "state.json");
                if (!File.Exists(statePath))
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Warn,
                        $"{gameId}: 有目录但没有 state.json（上次更新被中断？）",
                        "客户端会按「未下载」处理；不放心就菜单 HotUpdate/8 清本地缓存。"));
                    continue;
                }

                var state = TryLoadGameInfo(statePath);
                if (state == null)
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Warn, $"{gameId}: state.json 解析失败"));
                    continue;
                }

                issues.Add(GameUpdateManager.VerifyLocal(state)
                    ? new DoctorIssue(section, DoctorIssue.Level.Ok,
                        $"{gameId}: 本地 DLL 与清单一致 (v{state.version})")
                    : new DoctorIssue(section, DoctorIssue.Level.Warn,
                        $"{gameId}: 本地 DLL 与清单 MD5 不一致 (v{state.version})",
                        "启动时会自动重新下载；要立刻处理就菜单 HotUpdate/8 清本地缓存。"));

                var staging = Path.Combine(gameDir, GameUpdateManager.StagingDirName);
                if (Directory.Exists(staging))
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Info,
                        $"{gameId}: 存在上次下载的临时目录 dlls.staging/（更新是事务化的，现有版本未受影响；下次更新会自动重建）"));
                }
            }
        }

        private static void CheckReleaseReadiness(List<DoctorIssue> issues)
        {
            const string section = "上线预检";

            var config = Resources.Load<HotUpdateConfig>(HotUpdateConfig.ResourcePath);
            if (config == null)
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Warn, "没有部署配置资产，上线预检跳过"));
                return;
            }

            if (IsLocalUrl(config.ServerBaseUrl))
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Warn,
                    $"serverBaseUrl 还是本地地址（{config.ServerBaseUrl}）",
                    "上线前在 HotUpdate/0. HotUpdate Config 里换成正式 CDN；资源 URL 烘焙在 catalog 里，改完要重跑 Addressables Setup + Build。"));
            }
            else
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Ok, $"服务器地址: {config.ServerBaseUrl}"));
            }

            issues.Add(config.Maintenance
                ? new DoctorIssue(section, DoctorIssue.Level.Warn, "停服维护开着——这次打包的服务器清单会让客户端停在维护提示",
                    "只是临时维护可以直接改服务器上的 games.json，不用重打包；确认要停服就忽略本条。")
                : new DoctorIssue(section, DoctorIssue.Level.Ok, "停服维护关闭"));

            if (string.IsNullOrEmpty(config.MinAppVersion))
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Info, "minAppVersion 为空（不启用版本门禁）"));
            }
            else
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Ok, $"minAppVersion = {config.MinAppVersion}"));
            }

            var crypto = AddressablesCrypto.CryptoSettings.Instance;
            if (crypto != null && crypto.EnableEncryption)
            {
                if (string.IsNullOrEmpty(crypto.Key))
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Error,
                        "加密开着但密钥为空——构建产物等于没加密", "AddressablesCrypto 设置里点「随机」生成密钥。"));
                }
                else
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Ok, "资源/DLL 加密已启用且有密钥"));
                }

                if (!crypto.QuietLogs)
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Info,
                        "QuietLogs 未开启（发布版日志会泄露内部结构）", "AddressablesCrypto 设置里勾上 QuietLogs。"));
                }
            }
            else
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Info, "加密未启用（模板默认，明文分发）"));
            }

            switch (config.SignaturePolicy)
            {
                case RegistrySignaturePolicy.Off:
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Info,
                        "清单验签关闭（games.json 可被篡改）",
                        "要加固：菜单 Game/清单签名/生成密钥对，再把策略设为 Warn 或 Enforce。"));
                    break;
                case RegistrySignaturePolicy.Warn:
                    issues.Add(string.IsNullOrEmpty(config.RegistryPublicKey)
                        ? new DoctorIssue(section, DoctorIssue.Level.Error, "验签策略是 Warn 但没有公钥（形同虚设）",
                            "菜单 Game/清单签名/生成密钥对。")
                        : new DoctorIssue(section, DoctorIssue.Level.Ok, "清单验签 Warn（验不过会警告）"));
                    break;
                case RegistrySignaturePolicy.Enforce:
                    if (string.IsNullOrEmpty(config.RegistryPublicKey))
                    {
                        issues.Add(new DoctorIssue(section, DoctorIssue.Level.Error,
                            "验签策略是 Enforce 但没有公钥——客户端会拒收一切远程清单", "菜单 Game/清单签名/生成密钥对。"));
                    }
                    else if (!HotUpdateSigning.HasPrivateKey)
                    {
                        issues.Add(new DoctorIssue(section, DoctorIssue.Level.Warn,
                            "Enforce 策略但打包机上没有签名私钥——打出来的清单会被客户端拒收",
                            "把 HybridCLRData/Signing/registry-signing-key.xml 放到本机，或重新生成密钥对（注意老客户端的公钥）。"));
                    }
                    else
                    {
                        issues.Add(new DoctorIssue(section, DoctorIssue.Level.Ok, "清单验签 Enforce（公钥 + 私钥齐备）"));
                    }

                    break;
            }

            if (crypto != null && crypto.ObfuscateHotUpdateDlls)
            {
                issues.Add(File.Exists("Assets/Obfuz/GeneratedEncryptionVirtualMachine.cs")
                    ? new DoctorIssue(section, DoctorIssue.Level.Ok, "Obfuz 混淆已启用且加密虚拟机已生成")
                    : new DoctorIssue(section, DoctorIssue.Level.Error, "混淆开着但虚拟机代码未生成",
                        "跑一次 HotUpdate/1 会自动生成；生成产物必须提交，否则旧包解不开。"));
            }

            // AOT 明文检查：运行时读 AOT 元数据是原样字节直接交给 HybridCLR 的（从不解密），
            // 历史上曾出现过「整目录加密把 AOT 也带上」的事故，真机必挂——这里把这类回归一眼拦住
            var aotDir = Path.Combine("Assets/StreamingAssets", "AOT");
            if (!Directory.Exists(aotDir))
            {
                issues.Add(new DoctorIssue(section, DoctorIssue.Level.Info,
                    "还没有 AOT 元数据（先跑一次 HotUpdate/1 打包）"));
            }
            else
            {
                var aotDlls = Directory.GetFiles(aotDir, "*.dll");
                var encrypted = new List<string>();
                foreach (var dll in aotDlls)
                {
                    if (IsEncryptedHeader(dll))
                    {
                        encrypted.Add(Path.GetFileName(dll));
                    }
                }

                if (encrypted.Count > 0)
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Error,
                        $"AOT 元数据被加密了 {encrypted.Count} 个（运行时读 AOT 从不解密，真机必挂）: " +
                        string.Join(", ", encrypted.Take(3)) + (encrypted.Count > 3 ? " …" : string.Empty),
                        "重跑菜单 HotUpdate/4. Copy AOT to StreamingAssets（或 HotUpdate/1）恢复明文。"));
                }
                else
                {
                    issues.Add(new DoctorIssue(section, DoctorIssue.Level.Ok,
                        $"AOT 元数据明文（{aotDlls.Length} 个）"));
                }
            }
        }

        /// <summary>文件头是否为加密格式（ACR1 / ACR2 魔数）。</summary>
        private static bool IsEncryptedHeader(string path)
        {
            try
            {
                using var stream = File.OpenRead(path);
                var head = new byte[4];
                if (stream.Read(head, 0, 4) != 4)
                {
                    return false;
                }

                return head[0] == 'A' && head[1] == 'C' && head[2] == 'R' && (head[3] == '1' || head[3] == '2');
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ── 辅助 ──────────────────────────────────────────────────

        private static GameRegistry TryLoadRegistry(string path)
        {
            try
            {
                return JsonUtility.FromJson<GameRegistry>(File.ReadAllText(path));
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static GameInfo TryLoadGameInfo(string path)
        {
            try
            {
                return JsonUtility.FromJson<GameInfo>(File.ReadAllText(path));
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024)
            {
                return $"{bytes} B";
            }

            if (bytes < 1024 * 1024)
            {
                return $"{bytes / 1024.0:0.#} KB";
            }

            return $"{bytes / (1024.0 * 1024):0.0} MB";
        }
    }
}
