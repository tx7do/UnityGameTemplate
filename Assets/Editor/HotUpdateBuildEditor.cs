using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AddressablesCrypto;
using AddressablesCrypto.Editor;
using Common.Utilities;
using HybridCLR.Commands;
using Main.Config;
using Main.Games;
using UnityEditor;
using UnityEngine;

namespace EditorTools
{
    /// <summary>
    /// 热更新一键打包工具（容器模型）。
    ///
    /// 游戏清单的"定义"由开发者维护在 Assets/HotUpdate/games.json（不含版本/MD5），
    /// 本工具负责校验定义并发布：
    /// - HybridCLRData/ServerOutput/games.json      —— 服务器注册表（含每游戏版本/MD5/大小）
    /// - Assets/StreamingAssets/games.json          —— 内置兜底注册表（离线/首次安装用）
    /// - 全部被引用的热更 DLL 拷入上述两处根目录（平铺）
    ///
    /// 单游戏与多游戏矩阵是同一套流程：games.json 里 1 条 = 单游戏，N 条 = 矩阵。
    ///
    /// 其他约定：
    /// - AOT 元数据: HybridCLR 的裁剪输出目录/[平台]/ → StreamingAssets/AOT/（路径由包维护）
    /// - games.json 的 minAppVersion 取自 HotUpdateConfig 资产
    /// - 只发布 games.json 中声明的 DLL：CompileDll 输出目录里还有主包等程序集，不能混入
    /// </summary>
    public static class HotUpdateBuildEditor
    {
        /// <summary>热更源码根目录，其下 asmdef 会被自动登记为热更程序集。</summary>
        internal const string HotSourceRootPath = "Assets/Scripts/HotUpdate";

        private const string MenuRoot = "HotUpdate/";

        // ── 路径常量 ──────────────────────────────────────────────

        /// <summary>游戏清单定义（开发者维护，随工程版本管理）</summary>
        private const string GamesDefinitionPath = "Assets/HotUpdate/games.json";

        /// <summary>HybridCLR 编译热更 DLL 的输出目录（含平台子目录）</summary>
        private static string HotUpdateDllSourceDir =>
            HybridCLR.SettingsUtil.GetHotUpdateDllsOutputDirByTarget(EditorUserBuildSettings.activeBuildTarget);

        /// <summary>StreamingAssets/AOT 目录（随主包打入）</summary>
        private static string StreamingAOTDir =>
            Path.Combine(Directory.GetCurrentDirectory(), "Assets", "StreamingAssets", "AOT");

        /// <summary>StreamingAssets 根目录（热更 DLL 与内置注册表的所在）</summary>
        internal static string StreamingDir =>
            Path.Combine(Directory.GetCurrentDirectory(), "Assets", "StreamingAssets");

        /// <summary>服务器输出目录（Python serve 此目录）</summary>
        internal static string ServerOutputDir =>
            Path.Combine(Directory.GetCurrentDirectory(), "HybridCLRData", "ServerOutput");

        /// <summary>注册表文件名（服务器根目录与 StreamingAssets 各一份）</summary>
        private const string RegistryFileName = "games.json";

        /// <summary>最近一次打包生成的版本号。密钥按版本轮换时，加密与运行期都要用它。</summary>
        private static string _lastBuildVersion;

        /// <summary>
        /// 计算写进注册表的密钥。
        ///
        /// 关闭 UseRegistryKey 时返回空（不写字段，运行期走 Embedded）。
        /// 开启时：开启轮换则写 Hash(Key + version) 的派生结果，否则直接写 Key。
        /// 这里写进去的就是运行期拿到的，所以两边必然一致。
        ///
        /// 不启用注册表密钥时**主动清空** CurrentRegistryKey：它是个静态字段，
        /// 上一次打包（可能开着 UseRegistryKey）的值会残留。残留会让「内嵌密钥」
        /// 的配置实际用上一轮的注册表密钥加密 → 运行期解不开。
        /// </summary>
        private static string ResolveRegistryCryptoKey(string version)
        {
            var settings = CryptoSettings.Instance;
            if (settings == null || !settings.UseRegistryKey || string.IsNullOrEmpty(settings.Key))
            {
                CryptoFileEncryptor.CurrentRegistryKey = null;
                return null;
            }

            var key = settings.RotateKeyByVersion
                ? KeyDerivation.HashHex(settings.Key + "|" + version)
                : settings.Key;

            // 加密侧必须用同一个密钥
            CryptoFileEncryptor.CurrentRegistryKey = key;
            return key;
        }

        /// <summary>热更程序集源码根目录（assets 路径）。放进这里的 asmdef 自动成为热更程序集。</summary>
        private const string HotSourceRoot = HotSourceRootPath;

        /// <summary>
        /// 把 HotSourceRoot 下的 asmdef 自动登记为热更程序集，
        /// 省掉新建游戏时手工改 HybridCLR Settings 的一步（新增程序集即时生效）。
        /// </summary>
        internal static void SyncHotUpdateAssemblies()
        {
            if (!AssetDatabase.IsValidFolder(HotSourceRoot))
            {
                return;
            }

            var assets = new List<UnityEditorInternal.AssemblyDefinitionAsset>();
            var names = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:AssemblyDefinitionAsset", new[] { HotSourceRoot }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var asset = AssetDatabase.LoadAssetAtPath<UnityEditorInternal.AssemblyDefinitionAsset>(path);
                if (asset == null)
                {
                    continue;
                }

                assets.Add(asset);
                names.Add(Path.GetFileNameWithoutExtension(path));
            }

            if (assets.Count == 0)
            {
                return;
            }

            var settings = HybridCLR.Settings.HybridCLRSettings.instance;
            var defs = new List<UnityEditorInternal.AssemblyDefinitionAsset>(
                settings.hotUpdateAssemblyDefinitions ?? Array.Empty<UnityEditorInternal.AssemblyDefinitionAsset>());

            var added = new List<string>();
            for (var i = 0; i < assets.Count; i++)
            {
                if (defs.Contains(assets[i]))
                {
                    continue;
                }

                defs.Add(assets[i]);
                added.Add(names[i]);
            }

            if (added.Count == 0)
            {
                return;
            }

            // ExcludePreserved 会同时读取 definitions 与 names，这里只写 definitions 即可；
            // 用包提供的静态 Save() 落盘（ProjectFolder 下的 ScriptableSingleton）
            settings.hotUpdateAssemblyDefinitions = defs.ToArray();
            HybridCLR.Settings.HybridCLRSettings.Save();
            Debug.Log($"[HotUpdateBuild] 已自动登记热更程序集: {string.Join(", ", added)}");
        }

        // ── 菜单项 ────────────────────────────────────────────────

        /// <summary>
        /// 打开（或首次创建）HotUpdateConfig 部署配置资产。
        /// </summary>
        [MenuItem(MenuRoot + "0. HotUpdate Config (部署配置)")]
        public static void SelectHotUpdateConfig()
        {
            var path = $"Assets/Resources/{HotUpdateConfig.ResourcePath}.asset";
            var asset = AssetDatabase.LoadAssetAtPath<HotUpdateConfig>(path);
            if (asset == null)
            {
                if (!Directory.Exists("Assets/Resources"))
                {
                    Directory.CreateDirectory("Assets/Resources");
                }

                asset = ScriptableObject.CreateInstance<HotUpdateConfig>();
                AssetDatabase.CreateAsset(asset, path);
                Debug.Log($"[HotUpdateBuildEditor] 已创建配置资产: {path}");
            }

            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
        }

        /// <summary>
        /// 对已发布的 DLL 做原地加密（StreamingAssets 内置兜底 + 服务器输出）。
        /// 加密后必须跟着 <see cref="RefreshPublishedDllHashes"/>：清单里的 MD5/大小是在加密**前**
        /// 按编译产物算的，而客户端校验的是下载到的（密文）字节——不回填的话一开加密，
        /// 下载校验和加载前复验就会全部失败。
        ///
        /// 注意只加密两处目录**顶层平铺**的热更 DLL：StreamingAssets/AOT/ 下的 AOT 补充元数据
        /// 运行时是原样字节直接交给 HybridCLR 的（从不解密），加密它们真机必挂。
        /// </summary>
        private static void EncryptPublishedDlls()
        {
            if (!CryptoFileEncryptor.TryGetBuildContext(out var key, out var provider, out var reason))
            {
                Debug.Log($"[HotUpdateBuildEditor] 跳过 DLL 加密：{reason}");
                return;
            }

            var settings = CryptoSettings.Instance;
            if (!settings.EncryptHotUpdateDlls)
            {
                Debug.Log("[HotUpdateBuildEditor] 跳过 DLL 加密：配置已关闭");
                return;
            }

            var count = EncryptTopLevelDlls(StreamingDir, key, provider);
            count += EncryptTopLevelDlls(ServerOutputDir, key, provider);
            Debug.Log($"[HotUpdateBuildEditor] 已加密 {count} 个热更 DLL（AOT 元数据不加密）");
        }

        /// <summary>加密某个目录顶层（非递归）的全部 *.dll。返回实际加密的个数。</summary>
        private static int EncryptTopLevelDlls(string dir, byte[] key, ICryptoProvider provider)
        {
            if (!Directory.Exists(dir))
            {
                return 0;
            }

            var count = 0;
            foreach (var file in Directory.GetFiles(dir, "*.dll", SearchOption.TopDirectoryOnly))
            {
                if (CryptoFileEncryptor.EncryptFile(file, key, provider))
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// 按磁盘上**最终的** DLL 文件回填两份发布清单里的 MD5 与大小。
        ///
        /// 两份清单是拷贝 DLL 的同时生成的，记的是加密前的哈希；而两处 DLL 加密时各带随机 salt，
        /// 密文互不相同，所以必须各自按自己目录里的文件重算。返回改动的条数。
        /// </summary>
        internal static int RefreshPublishedDllHashes()
        {
            var changed = RefreshDllHashesIn(StreamingDir);
            changed += RefreshDllHashesIn(ServerOutputDir);
            return changed;
        }

        /// <summary>回填某个目录里 games.json 的 DLL 哈希（文件缺失则保持原值）。返回改动的条数。</summary>
        internal static int RefreshDllHashesIn(string dir)
        {
            var jsonPath = Path.Combine(dir, RegistryFileName);
            if (!File.Exists(jsonPath))
            {
                return 0;
            }

            GameRegistry registry;
            try
            {
                registry = JsonUtility.FromJson<GameRegistry>(File.ReadAllText(jsonPath));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[HotUpdateBuildEditor] 读取 {jsonPath} 失败，跳过哈希回填: {e.Message}");
                return 0;
            }

            if (registry?.games == null)
            {
                return 0;
            }

            var changed = 0;
            foreach (var game in registry.games)
            {
                if (game.dlls == null)
                {
                    continue;
                }

                foreach (var entry in game.dlls)
                {
                    var dllPath = Path.Combine(dir, Path.GetFileName(entry.name));
                    if (!File.Exists(dllPath))
                    {
                        continue;
                    }

                    var bytes = File.ReadAllBytes(dllPath);
                    var md5 = ComputeMD5(bytes);
                    if (entry.md5 != md5 || entry.size != bytes.LongLength)
                    {
                        changed++;
                    }

                    entry.md5 = md5;
                    entry.size = bytes.LongLength;
                }
            }

            AtomicFile.WriteAllText(jsonPath, JsonUtility.ToJson(registry, true));
            return changed;
        }

        /// <summary>
        /// 一键打包：生成 AOT → 编译 DLL → 拷贝 → 生成注册表 → 打包资源。
        /// 这是日常使用的唯一入口，代码与资源一起出。
        /// </summary>
        [MenuItem(MenuRoot + "1. Build HotUpdate Package (一键打包)")]
        public static void BuildHotUpdatePackage()
        {
            BuildHotUpdatePackageCore(showDialogs: true);
        }

        /// <summary>
        /// 一键打包的核心流程（CI 与「一键出包」复用，不弹窗）。
        /// </summary>
        public static void BuildHotUpdatePackageCore(bool showDialogs = false)
        {
            try
            {
                Debug.Log("===== 开始热更新打包 =====");

                // 每次打包重新取版本号：一次打包内（两次 BuildRegistry）用同一个 version，
                // 保证两份 games.json 的 cryptoKey 一致
                _lastBuildVersion = null;

                // 静态字段也重置：上一次打包（可能开着 UseRegistryKey）的残留密钥
                // 会让这一次的「内嵌密钥」配置实际用上一轮的密钥加密 → 运行期解不开
                CryptoFileEncryptor.CurrentRegistryKey = null;

                // 1. 生成 HybridCLR 必要文件（link.xml、AOT 引用、方法桥接）
                Debug.Log("[1/6] 执行 HybridCLR Generate/All");
                GenerateHybridCLRAll();

                // 2. 编译热更 DLL
                Debug.Log("[2/6] 编译热更 DLL");
                CompileHotUpdateDll();

                // 3. 拷贝 AOT 元数据到 StreamingAssets
                Debug.Log("[3/6] 拷贝 AOT 元数据到 StreamingAssets");
                CopyAOTToStreamingAssets();

                // 4. 拷贝热更 DLL 到 StreamingAssets（内置兜底版本 + 内置注册表）
                Debug.Log("[4/6] 拷贝热更 DLL 到 StreamingAssets");
                CopyHotUpdateDllToStreamingAssets();

                // 5. 生成服务器输出（热更 DLL + games.json）
                Debug.Log("[5/6] 生成服务器输出目录");
                GenerateServerOutput();

                // 5.5 加密已发布的热更 DLL（插件关闭时为空操作）
                EncryptPublishedDlls();

                // 5.6 按最终文件回填两份清单里的 MD5/大小（开了加密时密文与加密前不同）
                var refreshed = RefreshPublishedDllHashes();
                if (refreshed > 0)
                {
                    Debug.Log($"[HotUpdateBuildEditor] 已按最终 DLL 回填 {refreshed} 条 MD5/大小");
                }

                // 5.7 清单签名（生成了签名密钥才会签）
                HotUpdateSigning.SignPublishedRegistries();

                // 6. 打包资源（标记 → 构建 → 拷到服务器目录）
                Debug.Log("[6/6] 打包 Addressables 资源");
                AddressablesBuildEditor.BuildAddressablesCore();

                AssetDatabase.Refresh();

                Debug.Log("===== 热更新打包完成 =====");
                Debug.Log($"服务器输出目录: {ServerOutputDir}");
                Debug.Log("本地服务器：菜单 Game/本地热更服务器（进入 Play 会自动启动），或 python tools/serve_hotupdate.py");
                if (showDialogs)
                {
                    EditorUtility.DisplayDialog("打包完成",
                        "热更新打包完成！\n\n" +
                        "服务器输出目录:\n" + ServerOutputDir + "\n\n" +
                        "本地服务器：菜单 Game/本地热更服务器，或 python tools/serve_hotupdate.py", "OK");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"打包失败: {e}");
                if (showDialogs)
                {
                    EditorUtility.DisplayDialog("打包失败", e.Message, "OK");
                }
                else
                {
                    // 不弹窗的调用方（CI / 一键出包）靠异常感知失败
                    throw;
                }
            }
        }

        /// <summary>
        /// 执行 HybridCLR Generate/All（相当于菜单 HybridCLR/Generate/All）。
        /// </summary>
        [MenuItem(MenuRoot + "2. HybridCLR Generate/All")]
        public static void GenerateHybridCLRAll()
        {
            // AOT 裁剪阶段会触发 Obfuz 的构建后钩子，配置必须先就绪
            HotUpdateObfuscator.Prepare();
            PrebuildCommand.GenerateAll();
            Debug.Log("HybridCLR Generate/All 完成");
        }

        /// <summary>
        /// 编译当前平台的热更 DLL。
        /// </summary>
        [MenuItem(MenuRoot + "3. Compile HotUpdate DLL")]
        public static void CompileHotUpdateDll()
        {
            CompileDllCommand.CompileDll(EditorUserBuildSettings.activeBuildTarget);
            Debug.Log($"热更 DLL 编译完成，输出目录: {HotUpdateDllSourceDir}");

            // 编译产物是否齐全在 GenerateServerOutput/拷贝时按 games.json 校验
            var definitions = LoadGameDefinitions();
            ValidateDefinitions(definitions);

            // 混淆必须在拷贝与 MD5 之前：它改变 DLL 内容。
            // 子开关：ObfuscateHotUpdateDlls 关掉时跳过（总开关与它都在 Obfuscate 内部判，
            // 这里只在关掉时省一次目录扫描）
            var targets = CollectRequiredDllNames(definitions)
                .Select(n => Path.GetFileNameWithoutExtension(n));
            if (HotUpdateObfuscator.Obfuscate(HotUpdateDllSourceDir, targets))
            {
                // 混淆会改写 DLL 内容，必须让 Unity 重新扫描；
                // 否则后续的拷贝与 MD5 可能读到旧缓存
                AssetDatabase.Refresh();
            }
        }

        /// <summary>
        /// 拷贝当前平台裁剪后的 AOT DLL 到 StreamingAssets/AOT/。
        /// </summary>
        [MenuItem(MenuRoot + "4. Copy AOT to StreamingAssets")]
        public static void CopyAOTToStreamingAssets()
        {
            // 裁剪后 AOT DLL 输出在按平台命名的子目录（由 HybridCLR 包维护）
            var aotSourceDir = HybridCLR.SettingsUtil.GetAssembliesPostIl2CppStripDir(
                EditorUserBuildSettings.activeBuildTarget);

            if (!Directory.Exists(aotSourceDir))
            {
                throw new DirectoryNotFoundException(
                    $"AOT DLL 源目录不存在: {aotSourceDir}\n" +
                    "请先执行 HybridCLR Generate/All。");
            }

            // 清空目标目录
            if (Directory.Exists(StreamingAOTDir))
            {
                Directory.Delete(StreamingAOTDir, true);
            }

            Directory.CreateDirectory(StreamingAOTDir);

            // 拷贝所有 .dll
            var dllFiles = Directory.GetFiles(aotSourceDir, "*.dll", SearchOption.TopDirectoryOnly);
            var aotFileNames = new List<string>();

            foreach (var dll in dllFiles)
            {
                var fileName = Path.GetFileName(dll);
                var destPath = Path.Combine(StreamingAOTDir, fileName);
                File.Copy(dll, destPath, true);
                aotFileNames.Add(fileName);
            }

            // 生成 Android 用的文件清单（Android 下 StreamingAssets 无法列举目录）
            var manifestPath = Path.Combine(StreamingAOTDir, "aot_files.txt");
            File.WriteAllLines(manifestPath, aotFileNames);

            Debug.Log($"AOT 元数据拷贝完成: {aotFileNames.Count} 个 DLL → {StreamingAOTDir}");
        }

        /// <summary>
        /// 拷贝全部被引用的热更 DLL 到 StreamingAssets（内置兜底版本），
        /// 并生成内置 games.json（离线/首次安装时客户端的兜底注册表）。
        /// </summary>
        [MenuItem(MenuRoot + "5. Copy HotUpdate DLL to StreamingAssets")]
        public static void CopyHotUpdateDllToStreamingAssets()
        {
            var definitions = LoadGameDefinitions();
            ValidateDefinitions(definitions);
            // 内置清单不带停服标记：它是离线兜底，断网时不能被停服误拦
            var registry = BuildRegistry(definitions, forServer: false);

            if (!Directory.Exists(StreamingDir))
            {
                Directory.CreateDirectory(StreamingDir);
            }

            // 清理上次构建可能残留在根目录的 DLL（不动 AOT/ 子目录）
            foreach (var stale in Directory.GetFiles(StreamingDir, "*.dll", SearchOption.TopDirectoryOnly))
            {
                File.Delete(stale);
            }

            var names = new List<string>();
            foreach (var dllName in CollectRequiredDllNames(definitions))
            {
                var src = Path.Combine(HotUpdateDllSourceDir, dllName);
                File.Copy(src, Path.Combine(StreamingDir, dllName), true);
                names.Add(dllName);
            }

            var json = JsonUtility.ToJson(registry, true);
            File.WriteAllText(Path.Combine(StreamingDir, RegistryFileName), json);

            Debug.Log($"热更 DLL 已拷贝到 StreamingAssets: {names.Count} 个 + {RegistryFileName}（内置注册表）");
        }

        /// <summary>
        /// 生成服务器输出目录（全部被引用的热更 DLL + games.json 注册表）。
        /// 单独执行时同样走加密 → 回填哈希 → 签名，和一键打包的产物保持一致。
        /// </summary>
        [MenuItem(MenuRoot + "6. Generate Server Output")]
        public static void GenerateServerOutput()
        {
            var definitions = LoadGameDefinitions();
            ValidateDefinitions(definitions);
            var registry = BuildRegistry(definitions, forServer: true);

            // 清空服务器输出目录
            if (Directory.Exists(ServerOutputDir))
            {
                Directory.Delete(ServerOutputDir, true);
            }

            Directory.CreateDirectory(ServerOutputDir);

            // 拷贝全部被引用的热更 DLL
            foreach (var dllName in CollectRequiredDllNames(definitions))
            {
                File.Copy(Path.Combine(HotUpdateDllSourceDir, dllName),
                    Path.Combine(ServerOutputDir, dllName), true);
            }

            var json = JsonUtility.ToJson(registry, true);
            File.WriteAllText(Path.Combine(ServerOutputDir, RegistryFileName), json);

            // 幂等：已加密的文件会跳过，哈希按最终文件回填，最后签名
            EncryptPublishedDlls();
            RefreshPublishedDllHashes();
            HotUpdateSigning.SignPublishedRegistries();

            Debug.Log($"games.json 已生成 (version={registry.version}, " +
                      $"games={registry.games.Count}, minAppVersion='{registry.minAppVersion}')");
        }

        /// <summary>
        /// 在 Finder/资源管理器中打开服务器输出目录。
        /// </summary>
        [MenuItem(MenuRoot + "7. Open Server Output Folder")]
        public static void OpenServerOutputFolder()
        {
            if (!Directory.Exists(ServerOutputDir))
            {
                EditorUtility.DisplayDialog("提示", "服务器输出目录不存在，请先执行打包。", "OK");
                return;
            }

            EditorUtility.RevealInFinder(ServerOutputDir);
        }

        // ── 游戏清单定义（Assets/HotUpdate/games.json）────────────

        /// <summary>项目内"定义"格式：dlls 是名字列表，版本/MD5 由打包时生成。</summary>
        [Serializable]
        internal class GameDefinition
        {
            public string id;
            public string name;
            public List<string> dlls = new();
            public string entryAssembly;
            public string entryClass;
            public string entryMethod;
            public string exitMethod;
            public string scene;
            public string label;
        }

        [Serializable]
        internal class GameDefinitionFile
        {
            public List<GameDefinition> games = new();
        }

        internal static GameDefinitionFile LoadGameDefinitions()
        {
            var path = Path.Combine(Directory.GetCurrentDirectory(), GamesDefinitionPath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    $"游戏清单定义不存在: {GamesDefinitionPath}\n" +
                    "请创建该文件并声明至少一个游戏（菜单 Game/新建游戏… 可自动生成）。");
            }

            var file = JsonUtility.FromJson<GameDefinitionFile>(File.ReadAllText(path));
            if (file?.games == null || file.games.Count == 0)
            {
                throw new InvalidDataException($"游戏清单定义无效（无 games 条目）: {GamesDefinitionPath}");
            }

            return file;
        }

        /// <summary>
        /// 校验游戏定义：id 唯一、DLL 必须是 HybridCLR Settings 声明的热更程序集、
        /// 入口/场景/label 字段齐全。问题直接抛异常阻止打包。
        /// </summary>
        private static void ValidateDefinitions(GameDefinitionFile file)
        {
            SyncHotUpdateAssemblies();
            // ExcludePreserved 已同时覆盖 hotUpdateAssemblyDefinitions 与 hotUpdateAssemblies 两个来源
            var hotUpdateNames = new HashSet<string>(
                HybridCLR.SettingsUtil.HotUpdateAssemblyNamesExcludePreserved, StringComparer.Ordinal);

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var game in file.games)
            {
                if (string.IsNullOrEmpty(game.id) || !seenIds.Add(game.id))
                {
                    throw new InvalidDataException($"游戏 id 缺失或重复: '{game.id}'");
                }

                if (game.dlls == null || game.dlls.Count == 0)
                {
                    throw new InvalidDataException($"游戏 {game.id} 未声明任何 dll");
                }

                foreach (var dll in game.dlls)
                {
                    var name = Path.GetFileNameWithoutExtension(dll);
                    if (!hotUpdateNames.Contains(name))
                    {
                        throw new InvalidDataException(
                            $"游戏 {game.id} 引用的 DLL '{dll}' 不在 HybridCLR Settings 的热更程序集中。\n" +
                            "请先在 HybridCLR/Settings 的 hotUpdateAssemblyDefinitions 里添加对应 asmdef。");
                    }

                    var path = Path.Combine(HotUpdateDllSourceDir, name + ".dll");
                    if (!File.Exists(path))
                    {
                        throw new FileNotFoundException(
                            $"热更 DLL 不存在: {path}\n请先执行编译（菜单 3）。", path);
                    }
                }

                if (string.IsNullOrEmpty(game.entryClass) || string.IsNullOrEmpty(game.scene) ||
                    string.IsNullOrEmpty(game.label))
                {
                    throw new InvalidDataException(
                        $"游戏 {game.id} 缺少 entryClass / scene / label 字段");
                }
            }
        }

        /// <summary>全部游戏引用的 DLL 名（去重、保持首次出现顺序，即近似依赖序）。</summary>
        private static List<string> CollectRequiredDllNames(GameDefinitionFile file)
        {
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var game in file.games)
            {
                foreach (var dll in game.dlls)
                {
                    var name = Path.GetFileName(dll);
                    if (seen.Add(name))
                    {
                        names.Add(name);
                    }
                }
            }

            return names;
        }

        /// <summary>
        /// 由定义构建发布用注册表：整体版本与每游戏版本 = 当前时间戳，
        /// minAppVersion / appUpdateUrl 取自 HotUpdateConfig，DLL 条目补 MD5 与大小
        /// （开加密时这两项随后会由 <see cref="RefreshPublishedDllHashes"/> 按密文回填）。
        /// </summary>
        /// <param name="forServer">服务器清单 true / 内置兜底清单 false。停服标记只写进服务器清单。</param>
        private static GameRegistry BuildRegistry(GameDefinitionFile file, bool forServer)
        {
            // 一次打包内 version 必须固定：
            //
            // BuildRegistry 在打包流程里被调两次（拷 StreamingAssets + 生成服务器输出）。
            // 每次现取时间戳 → 两份 games.json 的 version 不同 → 密钥按版本轮换时
            // 算出的 cryptoKey 也不同。而 DLL 加密用的是最后一次的密钥，
            // 于是 StreamingAssets 那份 games.json 里的 key 解不开自己的 DLL。
            var version = _lastBuildVersion ??= DateTime.Now.ToString("yyyyMMddHHmmss");

            var config = HotUpdateConfig.Load();
            var registry = new GameRegistry
            {
                version = version,
                minAppVersion = config.MinAppVersion,
                appUpdateUrl = config.AppUpdateUrl,
                maintenance = forServer && config.Maintenance,
                maintenanceMessage = forServer && config.Maintenance ? config.MaintenanceMessage : null,
                cryptoKey = ResolveRegistryCryptoKey(version),
                games = new List<GameInfo>()
            };

            var obfuscationEnabled = AddressablesCrypto.CryptoSettings.IsActive
                && AddressablesCrypto.CryptoSettings.Instance != null
                && AddressablesCrypto.CryptoSettings.Instance.ObfuscateHotUpdateDlls;

            foreach (var def in file.games)
            {
                // 仅在启用混淆时才从 Obfuz 映射表解析混淆入口名，避免残留的旧 symbol-mapping.xml
                // 在关闭混淆时把 games.json 写成混淆名而与未混淆 DLL 失配。
                var entryClass = def.entryClass;
                var entryMethod = def.entryMethod;
                var exitMethod = string.IsNullOrEmpty(def.exitMethod) ? "Exit" : def.exitMethod;
                if (obfuscationEnabled)
                {
                    (entryClass, entryMethod) =
                        ObfuzMappingReader.ResolveEntry(def.entryClass, def.entryMethod);
                    exitMethod = ObfuzMappingReader.ResolveMethodName(def.entryClass, exitMethod);
                }

                var game = new GameInfo
                {
                    id = def.id,
                    name = def.name,
                    version = version,
                    entryAssembly = def.entryAssembly,
                    entryClass = entryClass,
                    entryMethod = entryMethod,
                    exitMethod = exitMethod,
                    scene = def.scene,
                    label = def.label,
                    dlls = new List<DllEntry>()
                };

                foreach (var dll in def.dlls)
                {
                    var name = Path.GetFileName(dll);
                    var bytes = File.ReadAllBytes(Path.Combine(HotUpdateDllSourceDir, name));
                    game.dlls.Add(new DllEntry
                    {
                        name = name,
                        md5 = ComputeMD5(bytes),
                        size = bytes.Length
                    });
                }

                registry.games.Add(game);
            }

            return registry;
        }

        // ── 辅助方法 ──────────────────────────────────────────────

        /// <summary>
        /// 计算字节数组的 MD5（16 进制小写）。
        /// </summary>
        private static string ComputeMD5(byte[] data)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            var hash = md5.ComputeHash(data);
            var sb = new StringBuilder();
            foreach (var b in hash)
            {
                sb.Append(b.ToString("x2"));
            }

            return sb.ToString();
        }
    }

    /// <summary>
    /// 热更源码目录下的 asmdef 一有增删改就重新登记，
    /// 新建游戏/新建程序集后不必记得手动跑打包或点菜单。
    /// </summary>
    internal class HotUpdateAssemblySyncPostprocessor : AssetPostprocessor
    {
        private static bool _pending;

        private static void OnPostprocessAllAssets(
            string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (_pending)
            {
                return;
            }

            if (!IsRelevant(imported) && !IsRelevant(deleted)
                && !IsRelevant(moved) && !IsRelevant(movedFrom))
            {
                return;
            }

            // 导入过程中写 ProjectSettings 可能被后续导入覆盖，延到本轮导入全部结束后再做
            _pending = true;
            EditorApplication.delayCall += () =>
            {
                _pending = false;
                HotUpdateBuildEditor.SyncHotUpdateAssemblies();
            };
        }

        private static bool IsRelevant(string[] paths)
        {
            foreach (var path in paths)
            {
                if (path.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase)
                    && path.StartsWith(HotUpdateBuildEditor.HotSourceRootPath, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
