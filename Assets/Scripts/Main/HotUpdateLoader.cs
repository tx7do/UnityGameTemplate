using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Main.Games;
using UnityEngine;
using UnityEngine.Networking;

namespace Main
{
    /// <summary>
    /// 热更程序集加载与入口调用（容器模型，按游戏按需加载）。
    ///
    /// 加载规则：
    /// - 每个游戏的 dlls 列表声明它依赖的全部程序集（含公共程序集，按依赖序）
    /// - 跨游戏去重：同名程序集只 Assembly.Load 一次（先进入的游戏先加载；
    ///   共享程序集的更新在本次会话内不生效，下次启动生效）
    /// - 来源优先级：已下载（Data/games/{id}/dlls/，损坏时回落 dlls.prev/）→ StreamingAssets 内置 → 失败
    /// - Editor 下热更程序集由 Unity 自动加载，EnsureLoaded 直接通过
    ///
    /// 入口调用按 GameInfo 的 entryAssembly/entryClass/entryMethod 反射执行。
    /// </summary>
    public static class HotUpdateLoader
    {
        /// <summary>已加载的热更程序集（按加载顺序，供入口查找）。</summary>
        private static readonly List<Assembly> LoadedOrder = new();

        /// <summary>已加载的程序集名集合（跨游戏去重）。</summary>
        private static readonly HashSet<string> LoadedNames = new(StringComparer.Ordinal);

        /// <summary>
        /// 确保某游戏依赖的全部热更 DLL 已加载。
        /// </summary>
        /// <returns>true 表示列表内 DLL 全部就绪</returns>
        public static bool EnsureLoaded(GameInfo game, Action<string> onLog = null)
        {
            // 默认走 CryptoLog：配了 QuietLogs 就静默，避免发布版日志泄露内部结构
            var log = onLog ?? AddressablesCrypto.CryptoLog.Info;

#if UNITY_EDITOR
            log($"[HotUpdateLoader] Editor 环境，热更程序集已由 Unity 加载（{game?.id}）");
            return true;
#else
            if (game?.dlls == null || game.dlls.Count == 0)
            {
                log($"[HotUpdateLoader] 游戏 {game?.id} 没有声明任何 DLL");
                return false;
            }

            // 加载前复验本地文件：本地目录里的 DLL 能被随手替换，
            // 下载时的 MD5 校验只覆盖「刚下下来那一次」
            if (!GameUpdateManager.VerifyLocal(game, log))
            {
                log($"[HotUpdateLoader] 本地 DLL 校验未通过，拒绝加载（{game.id}）");
                return false;
            }

            // 反调试检测（默认关闭；配置了 AbortOnDebugger 时检测到就拒绝加载）
            if (!AddressablesCrypto.DebuggerDetector.Check(log))
            {
                log($"[HotUpdateLoader] 检测到调试器，拒绝加载（{game.id}）");
                return false;
            }

            foreach (var entry in game.dlls)
            {
                var assemblyName = Path.GetFileNameWithoutExtension(entry.name);
                if (LoadedNames.Contains(assemblyName))
                {
                    continue;
                }

                var bytes = TryReadGameDll(game, entry, log);
                if (bytes == null)
                {
                    log($"[HotUpdateLoader] 热更 DLL 不可读: {entry.name}（{game.id}）");
                    return false;
                }

                // 解密失败（密钥对不上）时字节不是 PE，Assembly.Load 会报
                // “BadImageFormatException”，但消息看不出是密钥问题。
                // 这里先检查 PE 签名，给出能直接定位的提示。
                if (bytes.Length < 2 || bytes[0] != 0x4D || bytes[1] != 0x5A)
                {
                    log($"[HotUpdateLoader] 解密后不是 PE（密钥不对或文件损坏）: {entry.name}（{game.id}）");
                    Array.Clear(bytes, 0, bytes.Length);
                    return false;
                }

                try
                {
                    // 加载前钉住数组：这样才知道这块内存的地址，好在加载后擦 PE 头。
                    // 不用 Marshal.GetHINSTANCE —— 动态程序集没有模块句柄（实测返回 -1）
                    var pinned = System.Runtime.InteropServices.GCHandle.Alloc(
                        bytes, System.Runtime.InteropServices.GCHandleType.Pinned);
                    try
                    {
                        var assembly = Assembly.Load(bytes);

                        // 擦掉 "MZ" 头：内存扫描工具就是靠这个特征找明文 PE 的
                        AddressablesCrypto.PeHeaderWiper.Wipe(
                            pinned.AddrOfPinnedObject(), bytes.Length);

                        LoadedOrder.Add(assembly);
                        LoadedNames.Add(assemblyName);
                        log($"[HotUpdateLoader] 已加载程序集: {assemblyName}");
                    }
                    finally
                    {
                        pinned.Free();
                    }
                }
                catch (Exception e)
                {
                    log($"[HotUpdateLoader] 加载 {entry.name} 失败: {e.Message}");
                    return false;
                }
                finally
                {
                    // 抹掉明文：Assembly.Load 会拷贝一份，原数组留着就是一份可直接
                    // 内存搜索 "MZ" 抓走的完整 DLL 镜像
                    Array.Clear(bytes, 0, bytes.Length);
                }
            }

            return true;
#endif
        }

        /// <summary>
        /// 调用游戏的入口静态方法。
        /// </summary>
        public static bool InvokeEntry(GameInfo game, Action<string> onLog = null)
        {
            var log = onLog ?? AddressablesCrypto.CryptoLog.Info;
            if (game == null || string.IsNullOrEmpty(game.entryClass))
            {
                log("[HotUpdateLoader] 游戏未配置入口（entryClass 为空）");
                return false;
            }

            var methodName = string.IsNullOrEmpty(game.entryMethod) ? "Run" : game.entryMethod;

#if UNITY_EDITOR
            // Editor 下在已加载程序集中查找；入口声明的程序集优先
            var type = FindEntryType(game, log);
            if (type == null)
            {
                log($"[HotUpdateLoader] Editor 环境下未找到入口类: {game.entryClass}，请确认热更代码编译无误");
                return false;
            }

            // 清单里的入口方法名可能是混淆名（`$j`），Editor 加载的是未混淆程序集（`Run`），
            // 先按混淆名反查原名；查不到就按「public static 无参」的唯一候选兜底。
            var originalMethodName = ResolveOriginalMethodName(type.FullName, methodName) ?? methodName;
            var editorMethod = type.GetMethod(originalMethodName, BindingFlags.Public | BindingFlags.Static)
                               ?? FindEntryMethod(type, methodName);
            if (editorMethod == null)
            {
                log($"[HotUpdateLoader] Editor 环境下入口类 {type.FullName} 中未找到静态方法: {methodName}（{game.id}）");
                return false;
            }

            return InvokeOnType(type, editorMethod.Name, game, log);
#else
            foreach (var assembly in LoadedOrder)
            {
                var type = assembly.GetType(game.entryClass);
                if (type == null)
                {
                    continue;
                }

                return InvokeOnType(type, methodName, game, log);
            }

            log($"[HotUpdateLoader] 已加载的程序集中未找到入口类: {game.entryClass}");
            return false;
#endif
        }

#if UNITY_EDITOR
        /// <summary>
        /// Editor 下按类型名找入口类型：先精确匹配（未混淆），
        /// 再扫描全部已加载程序集做后缀匹配（入口被 Obfuz 改名成 `$A.$F` 这种，
        /// 映射表里原类型名只剩 `$A.$F` 时也能对上）。
        /// </summary>
        private static Type FindEntryType(GameInfo game, Action<string> log)
        {
            var all = AppDomain.CurrentDomain.GetAssemblies();
            var candidates = all.Where(a => a.GetName().Name == game.entryAssembly)
                .Concat(all.Where(a => a.GetName().Name != game.entryAssembly));

            foreach (var assembly in candidates)
            {
                var exact = assembly.GetType(game.entryClass);
                if (exact != null)
                {
                    log($"[HotUpdateLoader] Editor 环境，入口位于已加载程序集: {assembly.GetName().Name}");
                    return exact;
                }
            }

            // 按「清单里是混淆名 → 反查符号映射表」来找：映射表里 `$A.$F` 对应
            // `HotUpdate.Home.GameMain`，Editor 加载的是未混淆程序集，只能按原名找。
            // 映射表只在构建期存在（gitignore），找不到就退到后缀匹配。
            var originalName = ResolveOriginalTypeName(game.entryClass);
            if (!string.IsNullOrEmpty(originalName) && originalName != game.entryClass)
            {
                foreach (var assembly in candidates)
                {
                    var t = assembly.GetType(originalName);
                    if (t != null)
                    {
                        log($"[HotUpdateLoader] Editor 环境，按映射表还原入口: {originalName} @ {assembly.GetName().Name}");
                        return t;
                    }
                }
            }

            var suffix = game.entryClass;
            foreach (var assembly in candidates)
            {
                foreach (var t in assembly.GetTypes())
                {
                    if (!t.FullName.EndsWith("." + suffix) && t.FullName != suffix)
                    {
                        continue;
                    }

                    log($"[HotUpdateLoader] Editor 环境，按混淆名匹配到入口: {t.FullName} @ {assembly.GetName().Name}");
                    return t;
                }
            }

            return null;
        }

        /// <summary>
        /// 反查 Obfuz 符号映射表：把混淆后的类型全名（如 `$A.$F`）还原成原全名
        /// （如 `HotUpdate.Home.GameMain`）。映射表是构建期产物、不入库，找不到返回 null。
        /// </summary>
        private static string ResolveOriginalTypeName(string obfuscatedFullName)
        {
            try
            {
                var path = System.IO.Path.Combine(
                    System.IO.Directory.GetCurrentDirectory(), "Assets/Obfuz/SymbolObfus/symbol-mapping.xml");
                if (!System.IO.File.Exists(path))
                {
                    return null;
                }

                var doc = new System.Xml.XmlDocument();
                doc.Load(path);
                foreach (System.Xml.XmlNode node in doc.SelectNodes("//type"))
                {
                    if (node is System.Xml.XmlElement el && el.GetAttribute("newFullName") == obfuscatedFullName)
                    {
                        return el.GetAttribute("fullName");
                    }
                }
            }
            catch
            {
                // 映射表损坏/不可读不影响启动，退回原样
            }

            return null;
        }

        /// <summary>
        /// 反查 Obfuz 符号映射表：把混淆后的方法名（`$j`）还原成原名（`Run`）。
        /// 映射表按「原类名::原方法名」索引，这里用 newName 反查。
        /// </summary>
        private static string ResolveOriginalMethodName(string obfuscatedTypeName, string obfuscatedMethodName)
        {
            try
            {
                var path = System.IO.Path.Combine(
                    System.IO.Directory.GetCurrentDirectory(), "Assets/Obfuz/SymbolObfus/symbol-mapping.xml");
                if (!System.IO.File.Exists(path))
                {
                    return null;
                }

                var doc = new System.Xml.XmlDocument();
                doc.Load(path);
                foreach (System.Xml.XmlNode node in doc.SelectNodes("//type/method"))
                {
                    if (node is System.Xml.XmlElement el && el.GetAttribute("newName") == obfuscatedMethodName)
                    {
                        var sig = el.GetAttribute("signature"); // "void HotUpdate.Home.GameMain::Run()"
                        var idx = sig.IndexOf("::", StringComparison.Ordinal);
                        if (idx < 0)
                        {
                            continue;
                        }

                        var name = sig.Substring(idx + 2);
                        var paren = name.IndexOf('(');
                        if (paren >= 0)
                        {
                            name = name.Substring(0, paren);
                        }

                        // Obfuz 映射表的签名里方法名带 `@` 前缀（`::@Run()`），去掉
                        if (name.StartsWith("@", StringComparison.Ordinal))
                        {
                            name = name.Substring(1);
                        }

                        // 只认所属类型与清单对得上的（清单里是混淆名，映射表里是原名）
                        var ownerStart = sig.LastIndexOf(' ', idx) + 1;
                        var owner = ownerStart >= 0 && ownerStart < idx
                            ? sig.Substring(ownerStart, idx - ownerStart)
                            : string.Empty;
                        if (owner == obfuscatedTypeName || owner == ResolveOriginalTypeName(obfuscatedTypeName))
                        {
                            return name;
                        }
                    }
                }
            }
            catch
            {
                // 映射表损坏/不可读不影响启动，退回原样
            }

            return null;
        }

        /// <summary>
        /// 找不到原名时的兜底：按「public static 无参方法」的唯一候选取入口
        /// （入口约定为无参静态方法）。
        /// </summary>
        private static MethodInfo FindEntryMethod(Type type, string methodName)
        {
            var exact = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
            if (exact != null)
            {
                return exact;
            }

            var candidates = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.GetParameters().Length == 0)
                .ToArray();
            return candidates.Length == 1 ? candidates[0] : null;
        }
#endif

        private static bool InvokeOnType(Type entryType, string methodName, GameInfo game, Action<string> log)
        {
            var method = entryType.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
            if (method == null)
            {
                log($"[HotUpdateLoader] 入口类 {entryType.FullName} 中未找到静态方法: {methodName}（{game.id}）");
                return false;
            }

            try
            {
                method.Invoke(null, null);
                return true;
            }
            catch (Exception e)
            {
                log($"[HotUpdateLoader] 入口方法执行异常: {e}");
                return false;
            }
        }

        /// <summary>
        /// 调用游戏的退出静态方法（默认方法名 "Exit"；不声明则静默跳过）。
        /// 返回大厅前调用，用于让游戏自己释放运行期资源。
        /// </summary>
        public static void InvokeExit(GameInfo game, Action<string> log = null)
        {
            var l = log ?? AddressablesCrypto.CryptoLog.Info;
            if (game == null || string.IsNullOrEmpty(game.entryClass))
            {
                return;
            }

            var methodName = string.IsNullOrEmpty(game.exitMethod) ? "Exit" : game.exitMethod;

            // 与 InvokeEntry 一致：只在已加载的热更程序集里找。
            // 早先这里扫的是 AppDomain.CurrentDomain.GetAssemblies()（包含全部
            // 框架程序集），既慢又可能在无关程序集里撞到同名类型。
#if UNITY_EDITOR
            var type = FindEntryType(game, l);
            if (type == null)
            {
                l($"[HotUpdateLoader] 未找到入口类 {game.entryClass}，跳过退出处理");
                return;
            }

            // 清单里存的是混淆后的方法名（如 `$J`），Editor 加载的是未混淆程序集（`Exit`），
            // 精确匹配不到时按约定名（exitMethod 缺省 "Exit"）兜底。
            var method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static)
                         ?? type.GetMethod("Exit", BindingFlags.Public | BindingFlags.Static);
            if (method == null)
            {
                l($"[HotUpdateLoader] {game.entryClass} 未声明 {methodName}，跳过退出处理");
                return;
            }

            try
            {
                method.Invoke(null, null);
                l($"[HotUpdateLoader] 已执行 {game.entryClass}.{methodName}");
            }
            catch (Exception e)
            {
                l($"[HotUpdateLoader] 退出方法执行异常: {e}");
            }

            return;
#else
            foreach (var assembly in LoadedOrder)
            {
                var type = assembly.GetType(game.entryClass);
                if (type == null)
                {
                    continue;
                }

                var method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
                if (method == null)
                {
                    l($"[HotUpdateLoader] {game.entryClass} 未声明 {methodName}，跳过退出处理");
                    return;
                }

                try
                {
                    method.Invoke(null, null);
                    l($"[HotUpdateLoader] 已执行 {game.entryClass}.{methodName}");
                }
                catch (Exception e)
                {
                    l($"[HotUpdateLoader] 退出方法执行异常: {e}");
                }

                return;
            }

            l($"[HotUpdateLoader] 未找到入口类 {game.entryClass}，跳过退出处理");
#endif
        }

        // ── 文件读取 ──────────────────────────────────────────────

        /// <summary>
        /// 读取某游戏的一个热更 DLL：优先已下载目录，其次 StreamingAssets 内置。
        ///
        /// 已下载目录只认「内容与清单 MD5 一致」的文件：当前版本目录里那份坏了，
        /// 会自动改用上一版目录（dlls.prev）里完好的旧文件——这是热更事务留下的回退余地。
        /// </summary>
        private static byte[] TryReadGameDll(GameInfo game, DllEntry entry, Action<string> log)
        {
            var localPath = GameUpdateManager.ResolveVerifiedDllPath(game, entry);
            if (localPath != null)
            {
                log($"[HotUpdateLoader] 读取已下载的 DLL: {localPath}");
                return ReadAndDecrypt(File.ReadAllBytes(localPath));
            }

            var dllName = entry.name;
            var bytes = ReadAndDecrypt(ReadStreamingBytes(GetStreamingDllPath(dllName), log));
            if (bytes != null)
            {
                log($"[HotUpdateLoader] 从 StreamingAssets 内置读取: {dllName}");
            }

            return bytes;
        }

        /// <summary>
        /// 若 DLL 为加密格式则就地解密（插件关闭时原样返回）。
        /// 已下载的 DLL 与 StreamingAssets 内置 DLL 走同一条解密路径。
        ///
        /// 新方案解出来不是 PE 时，再试一次旧派生：性能优化前的构建产物
        /// （StreamingAssets 内置 DLL、上一版服务器包）还是「salt 进 PBKDF2」加密的。
        /// </summary>
        private static byte[] ReadAndDecrypt(byte[] bytes)
        {
            if (bytes == null)
            {
                return null;
            }

            // DecryptToBody 是就地解密（会改写传入的数组），旧派生回落要用原文，先留一份
            var original = (byte[])bytes.Clone();

            // 加密文件带 32 字节头部，DLL 要的是剥头后的纯 PE 字节
            var body = AddressablesCrypto.CryptoRuntime.DecryptToBody(bytes);

            // 新方案解出来不是 PE → 旧派生再试一次
            if (body != null && (body.Length < 2 || body[0] != 0x4D || body[1] != 0x5A))
            {
                var settings = AddressablesCrypto.CryptoSettings.Instance;
                if (settings != null)
                {
                    var key = settings.GetKeyBytes();
                    try
                    {
                        if (AddressablesCrypto.CryptoRuntime.TryDecryptToBodyLegacy(original, key, settings.GetProvider()))
                        {
                            var headerSize = AddressablesCrypto.CryptoFileFormat.HeaderSizeOf(original);
                            var legacy = new byte[original.Length - headerSize];
                            Buffer.BlockCopy(original, headerSize, legacy, 0, legacy.Length);
                            if (legacy.Length >= 2 && legacy[0] == 0x4D && legacy[1] == 0x5A)
                            {
                                return legacy;
                            }
                        }
                    }
                    finally
                    {
                        AddressablesCrypto.CryptoRuntime.Clear(key);
                    }
                }
            }

            return body;
        }

        /// <summary>
        /// 读取 StreamingAssets 下的文件（也可用于读内置 games.json）。
        /// Android 平台 StreamingAssets 在 apk 内，必须经 UnityWebRequest 读取。
        ///
        /// 注意：这里是同步 API，调用方必须在主线程（UnityWebRequest 的完成
        /// 靠引擎循环推进，而引擎循环就在主线程）。忙等期间引擎仍能推进请求，
        /// 所以能工作；但不要在工作线程调它。
        /// </summary>
        /// <param name="log">日志回调，传 null 则静默</param>
        public static byte[] ReadStreamingBytes(string path, Action<string> log)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using var request = UnityWebRequest.Get(path);
            request.timeout = 15;
            var op = request.SendWebRequest();
            var deadline = System.Diagnostics.Stopwatch.StartNew();
            while (!op.isDone)
            {
                if (deadline.ElapsedMilliseconds > 15000)
                {
                    request.Abort();
                    log?.Invoke($"[HotUpdateLoader] 读取 StreamingAssets 超时: {path}");
                    return null;
                }
                System.Threading.Thread.Sleep(1);
            }

            if (request.result != UnityWebRequest.Result.Success)
            {
                log?.Invoke($"[HotUpdateLoader] 读取 StreamingAssets 失败: {path} ({request.error})");
                return null;
            }

            return request.downloadHandler.data;
#else
            if (!File.Exists(path))
            {
                return null;
            }

            return File.ReadAllBytes(path);
#endif
        }

        // ── 路径约定 ──────────────────────────────────────────────

        /// <summary>StreamingAssets 下热更 DLL 路径（全部平铺在根目录）</summary>
        public static string GetStreamingDllPath(string dllName)
        {
            return Path.Combine(Application.streamingAssetsPath, Path.GetFileName(dllName));
        }

        /// <summary>StreamingAssets 下内置注册表（打包时生成的 games.json 兜底）</summary>
        public static string GetStreamingRegistryPath()
        {
            return Path.Combine(Application.streamingAssetsPath, "games.json");
        }
    }
}
