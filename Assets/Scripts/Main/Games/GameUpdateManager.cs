using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Common.Utilities;
using Main.Config;
using UnityEngine;

namespace Main.Games
{
    /// <summary>
    /// 游戏更新管理器：获取注册表 → 按游戏对比版本 → 按游戏下载（MD5 校验）→ 保存本地状态。
    ///
    /// 版本粒度是"每个子游戏"：改了斗地主的代码只重下斗地主的 DLL，
    /// 其它游戏（以及公共程序集未变时）不受影响——这是矩阵形态与
    /// 旧"整体单版本"模型的本质区别。
    ///
    /// 更新是事务化的：
    /// - 全部 DLL 先下载到 <c>dlls.staging/</c> 并逐个校验，中途任何一步失败都不动现有文件；
    /// - 全部就位后把旧的 <c>dlls/</c> 挪到 <c>dlls.prev/</c>（保留上一版），staging 换成 dlls，
    ///   最后才写 state.json——「状态存在 = 完整可加载」；
    /// - 当前版本的文件损坏时，<see cref="ResolveVerifiedDllPath"/> 会回落到 prev 里那份完好的旧文件。
    ///
    /// 网络上：超时按「空闲」算（连续收不到数据才算失败），单文件失败自动重试、间隔逐次加倍。
    ///
    /// 注意：实际的 Assembly.Load 与入口调用由 <see cref="Main.HotUpdateLoader"/> 负责。
    /// </summary>
    public static class GameUpdateManager
    {
        /// <summary>当前版本 DLL 所在目录名（Data/games/{id}/dlls/）。</summary>
        public const string DllsDirName = "dlls";

        /// <summary>下载中的临时目录名。</summary>
        public const string StagingDirName = "dlls.staging";

        /// <summary>上一版 DLL 的保留目录名（当前版本损坏时回落用）。</summary>
        public const string PrevDirName = "dlls.prev";

        private static string _serverBaseUrl = HotUpdateConfig.DefaultServerBaseUrl;
        private static int _idleTimeoutSeconds = 30;
        private static int _maxRetries = 2;
        private static HttpClient _httpClient = CreateHttpClient();

        /// <summary>
        /// 已校验过的本地 DLL 清单（key = 文件路径 + 大小 + 修改时间）。
        ///
        /// 为什么要缓存：VerifyLocal 每次都要把整个 DLL 读进内存算 MD5。
        /// 它被调用的地方不止加载前（大厅里每次刷新按钮状态也要知道本地是否完好），
        /// 大 DLL 下就是几十毫秒的磁盘+CPU 抖动。
        /// 用「路径+大小+修改时间」做键：文件一被换（替换/下载）键就变，缓存自然失效，
        /// 不会因为缓存而放过被替换的文件。
        /// </summary>
        private static readonly Dictionary<string, bool> VerifyCache = new();

        private static readonly object VerifyCacheLock = new();

        /// <summary>远程注册表 URL</summary>
        private static string RegistryUrl => $"{_serverBaseUrl}/games.json";

        /// <summary>
        /// 注入部署配置（服务器地址 + 超时 + 重试）。必须在第一次网络请求前调用。
        /// </summary>
        public static void Configure(HotUpdateConfig config)
        {
            if (config == null)
            {
                return;
            }

            _serverBaseUrl = config.ServerBaseUrl;
            _idleTimeoutSeconds = config.RequestTimeoutSeconds;
            _maxRetries = config.DownloadRetries;
            _httpClient?.Dispose();
            _httpClient = CreateHttpClient();
            AddressablesCrypto.CryptoLog.Info($"[GameUpdateManager] 服务器: {_serverBaseUrl}, 空闲超时: {_idleTimeoutSeconds}s, 重试: {_maxRetries} 次");
        }

        private static HttpClient CreateHttpClient()
        {
            // UseProxy=false：热更下载不走系统代理，避免本地测试时被 Clash 等代理劫持 localhost。
            // 不设整体 Timeout：大文件在慢网上传得久但一直在进展，不该被总时限掐断；
            // 超时改由每次请求自己的「空闲计时器」管（见 DownloadFileAsync）。
            return new HttpClient(new HttpClientHandler { UseProxy = false })
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
        }

        /// <summary>本次请求的空闲计时器：这么久没动静就取消。</summary>
        private static CancellationTokenSource NewIdleTimer()
        {
            return new CancellationTokenSource(TimeSpan.FromSeconds(_idleTimeoutSeconds));
        }

        // ── 注册表 ────────────────────────────────────────────────

        /// <summary>
        /// 获取远程注册表（服务器根目录 games.json）。
        /// 失败返回 null，由调用方回退到 StreamingAssets 内置清单。
        /// </summary>
        /// <remarks>必须在主线程调用；续体依赖主线程泵，不要用 GetResult()/Wait() 阻塞主线程等待。</remarks>
        public static async Task<GameRegistry> FetchRemoteRegistry()
        {
            try
            {
                using var cts = NewIdleTimer();
                using var response = await _httpClient.GetAsync(RegistryUrl, cts.Token);
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync();
                var registry = JsonUtility.FromJson<GameRegistry>(json);
                if (registry?.games == null || registry.games.Count == 0)
                {
                    Debug.LogError("[GameUpdateManager] 远程 games.json 格式无效（无 games 条目）");
                    return null;
                }

                AddressablesCrypto.CryptoLog.Info($"[GameUpdateManager] 远程注册表: {registry.games.Count} 个游戏 (version={registry.version})");
                return registry;
            }
            catch (Exception e)
            {
                Debug.LogError($"[GameUpdateManager] 获取远程注册表失败: {e.Message}");
                return null;
            }
        }

        /// <summary>
        /// 读取 StreamingAssets 内置注册表（打包时生成的兜底清单）。
        /// 缺失或解析失败返回 null。
        /// </summary>
        public static GameRegistry GetBuiltinRegistry()
        {
            var bytes = HotUpdateLoader.ReadStreamingBytes(HotUpdateLoader.GetStreamingRegistryPath(), null);
            if (bytes == null)
            {
                return null;
            }

            try
            {
                return JsonUtility.FromJson<GameRegistry>(System.Text.Encoding.UTF8.GetString(bytes));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[GameUpdateManager] 解析内置 games.json 失败: {e.Message}");
                return null;
            }
        }

        // ── 按游戏的版本与下载 ────────────────────────────────────

        /// <summary>某游戏已保存的本地状态；无则 null。</summary>
        public static GameInfo GetLocalState(string gameId)
        {
            var path = LocalStatePath(gameId);
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                return JsonUtility.FromJson<GameInfo>(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[GameUpdateManager] 读取本地状态失败: {gameId} ({e.Message})");
                return null;
            }
        }

        /// <summary>
        /// 解析某游戏的"本地有效版本"：优先已下载状态，其次 StreamingAssets 内置版本；都没有则 null。
        /// </summary>
        public static GameInfo ResolveLocal(GameInfo remote, GameRegistry builtinRegistry)
        {
            var local = GetLocalState(remote.id);
            if (local != null)
            {
                return local;
            }

            return builtinRegistry?.Find(remote.id);
        }

        /// <summary>远程游戏与本地有效版本不一致即认为有更新；本地无任何版本视为需下载。</summary>
        public static bool HasUpdate(GameInfo remote, GameInfo local)
        {
            if (remote == null || string.IsNullOrEmpty(remote.version))
            {
                return false;
            }

            if (local == null || string.IsNullOrEmpty(local.version))
            {
                return true;
            }

            var hasUpdate = !string.Equals(local.version, remote.version, StringComparison.Ordinal);
            AddressablesCrypto.CryptoLog.Info($"[GameUpdateManager] {remote.id} 版本对比: 本地={local.version}, 远程={remote.version}, 有更新={hasUpdate}");
            return hasUpdate;
        }

        /// <summary>大厅按钮用的状态文案。</summary>
        public static string StateLabel(GameInfo remote, GameRegistry builtinRegistry)
        {
            var local = ResolveLocal(remote, builtinRegistry);
            if (local == null)
            {
                return Main.UI.DefaultLocalization.Get("ui.hall.state.pending");
            }

            return HasUpdate(remote, local)
                ? Main.UI.DefaultLocalization.Get("ui.hall.state.updatable")
                : Main.UI.DefaultLocalization.Get("ui.hall.state.ready");
        }

        /// <summary>
        /// 校验某游戏本地 DLL 是否与注册表声明的 MD5 一致。
        ///
        /// 下载时已经校验过一次，但那只管「刚下下来的」。本地文件在 Data/games/{id}/ 下，
        /// 随手替换一个就能换掉游戏逻辑，所以加载前再复验一次：对不上就当作未就绪，让上层重新下载。
        ///
        /// 查找顺序：当前版本目录 dlls/ → 上一版目录 dlls.prev/ → StreamingAssets 内置 DLL。
        /// 前两处都没有文件视为「尚未下载」，放行（交给内置那份）。
        ///
        /// 注意这挡不住有心人（他能连注册表一起改），挡的是「随手替换」和「下载损坏」。
        /// 要真正防篡改请开清单签名（RegistrySignature）。
        /// </summary>
        /// <returns>true 表示全部校验通过（或注册表未声明 MD5，无从校验）</returns>
        public static bool VerifyLocal(GameInfo game, Action<string> onLog = null)
        {
            var log = onLog ?? AddressablesCrypto.CryptoLog.Info;
            if (game?.dlls == null || game.dlls.Count == 0)
            {
                return true;
            }

            foreach (var entry in game.dlls)
            {
                if (string.IsNullOrEmpty(entry.md5))
                {
                    continue;
                }

                if (ResolveVerifiedDllPath(game, entry) != null)
                {
                    continue;
                }

                var fileName = Path.GetFileName(entry.name);
                if (!HasLocalDllCandidate(game, entry))
                {
                    // 本地一份都没有：可能尚未下载，看内置那份
                    var builtin = BuiltinDllPath(fileName);
                    if (builtin != null && !VerifyFile(builtin, entry.md5))
                    {
                        log($"[GameUpdateManager] 内置 DLL 校验失败: {fileName}");
                        return false;
                    }

                    continue;
                }

                log($"[GameUpdateManager] 本地 DLL 校验失败: {fileName}, 预期={entry.md5}");
                return false;
            }

            return true;
        }

        /// <summary>
        /// 找一份「内容与清单 MD5 一致」的本地 DLL：先看当前版本目录，再看上一版目录。
        /// 清单没给 MD5 时取第一份存在的。都没有返回 null。
        /// </summary>
        public static string ResolveVerifiedDllPath(GameInfo game, DllEntry entry)
        {
            if (game == null || entry == null || string.IsNullOrEmpty(entry.name))
            {
                return null;
            }

            string firstExisting = null;
            foreach (var dir in new[] { DllsDir(game.id), PrevDir(game.id) })
            {
                var path = Path.Combine(dir, Path.GetFileName(entry.name));
                if (!File.Exists(path))
                {
                    continue;
                }

                if (firstExisting == null)
                {
                    firstExisting = path;
                }

                if (string.IsNullOrEmpty(entry.md5) || VerifyFile(path, entry.md5))
                {
                    return path;
                }
            }

            return null;
        }

        /// <summary>当前版本目录或上一版目录里有没有这个 DLL 文件。</summary>
        public static bool HasLocalDllCandidate(GameInfo game, DllEntry entry)
        {
            if (game == null || entry == null || string.IsNullOrEmpty(entry.name))
            {
                return false;
            }

            var fileName = Path.GetFileName(entry.name);
            return File.Exists(Path.Combine(DllsDir(game.id), fileName))
                   || File.Exists(Path.Combine(PrevDir(game.id), fileName));
        }

        /// <summary>
        /// StreamingAssets 下热更 DLL 的路径；文件不存在时返回 null。
        ///
        /// Android 下 StreamingAssets 在 apk 内（jar://），File.Exists 不可用，
        /// 此时返回 null 交给调用方——那一路的校验留给 ReadStreamingBytes 的解压结果，
        /// 这里不做 Android 特有分支，避免把校验写成平台相关。
        /// </summary>
        private static string BuiltinDllPath(string fileName)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return null;
#else
            var path = Path.Combine(Application.streamingAssetsPath, fileName);
            return File.Exists(path) ? path : null;
#endif
        }

        // ── 校验缓存 ──────────────────────────────────────────────

        /// <summary>算一次文件的 MD5 并与期望值比较（结果按「路径+大小+时间+期望值」缓存）。</summary>
        private static bool VerifyFile(string path, string expectedMd5)
        {
            var cacheKey = VerifyCacheKey(path, expectedMd5);
            if (TryGetCachedVerify(cacheKey, out var cached))
            {
                return cached;
            }

            bool pass;
            try
            {
                pass = string.Equals(CryptoUtils.MD5Bytes(File.ReadAllBytes(path)), expectedMd5,
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                pass = false;
            }

            RememberVerify(cacheKey, pass);
            return pass;
        }

        private static string VerifyCacheKey(string path, string expectedMd5)
        {
            var info = new FileInfo(path);
            return $"{path}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{expectedMd5}";
        }

        private static bool TryGetCachedVerify(string cacheKey, out bool pass)
        {
            lock (VerifyCacheLock)
            {
                return VerifyCache.TryGetValue(cacheKey, out pass);
            }
        }

        private static void RememberVerify(string cacheKey, bool pass)
        {
            lock (VerifyCacheLock)
            {
                // 简单上限，避免大厅反复刷新后无限增长
                if (VerifyCache.Count > 256)
                {
                    VerifyCache.Clear();
                }

                VerifyCache[cacheKey] = pass;
            }
        }

        /// <summary>清空校验缓存（测试用，以及清缓存之后）。</summary>
        public static void ClearVerifyCache()
        {
            lock (VerifyCacheLock)
            {
                VerifyCache.Clear();
            }
        }

        /// <summary>
        /// 下载某游戏的全部 DLL（逐一 MD5 校验），全部成功后原子切换并保存本地状态。
        /// </summary>
        /// <param name="onProgress">整体进度 0~1（按已完成的文件数）</param>
        /// <param name="onBytes">已下载字节数 / 预期总字节数（总大小未知时第二项为 0），用于显示大小与速度</param>
        /// <remarks>
        /// 必须在主线程调用：返回的 Task 的续体（含 onProgress/onBytes 回调）依赖主线程泵，
        /// <b>不要</b>用 GetResult()/Wait() 在主线程阻塞等待（会死锁）——协程里用
        /// <c>yield return WaitForTask(task)</c> 轮询（GameBootstrap 的做法）。
        /// </remarks>
        public static async Task<bool> DownloadGame(GameInfo game, Action<float> onProgress = null,
            Action<long, long> onBytes = null)
        {
            if (game?.dlls == null || game.dlls.Count == 0)
            {
                Debug.LogError($"[GameUpdateManager] 游戏 {game?.id} 没有声明任何 DLL");
                return false;
            }

            var count = game.dlls.Count;
            var expectedTotal = 0L;
            foreach (var entry in game.dlls)
            {
                expectedTotal += Math.Max(0, entry.size);
            }

            var stagingDir = StagingDir(game.id);
            try
            {
                // 1) 全部下载到临时目录：任何一步失败都不碰现有文件
                DeleteDirectory(stagingDir);
                Directory.CreateDirectory(stagingDir);

                long downloadedTotal = 0;
                for (var i = 0; i < count; i++)
                {
                    var entry = game.dlls[i];
                    // 统一平铺在服务器根目录与本地游戏目录下
                    var fileName = Path.GetFileName(entry.name);
                    var url = $"{_serverBaseUrl}/{fileName}";
                    AddressablesCrypto.CryptoLog.Info($"[GameUpdateManager] ({i + 1}/{count}) 下载 {url}");
                    var baseBytes = downloadedTotal;
                    var bytes = await DownloadWithRetryAsync(url, fileName, n => onBytes?.Invoke(baseBytes + n, expectedTotal));
                    downloadedTotal += bytes.LongLength;
                    onProgress?.Invoke((i + 1f) / count);
                    onBytes?.Invoke(downloadedTotal, expectedTotal);

                    if (!string.IsNullOrEmpty(entry.md5))
                    {
                        var md5 = CryptoUtils.MD5Bytes(bytes);
                        if (!string.Equals(md5, entry.md5, StringComparison.OrdinalIgnoreCase))
                        {
                            Debug.LogError($"[GameUpdateManager] MD5 校验失败: {fileName}, 计算={md5}, 预期={entry.md5}");
                            DeleteDirectory(stagingDir);
                            return false;
                        }

                        AddressablesCrypto.CryptoLog.Info($"[GameUpdateManager] MD5 校验通过: {fileName}");
                    }

                    await File.WriteAllBytesAsync(Path.Combine(stagingDir, fileName), bytes);
                }

                // 2) 全部就位才切换：旧的挪到 prev（保留上一版），staging 换成 dlls
                if (!SwapInStaged(stagingDir, DllsDir(game.id), PrevDir(game.id)))
                {
                    Debug.LogError($"[GameUpdateManager] {game.id} 切换新版本失败，现有文件未改动");
                    DeleteDirectory(stagingDir);
                    return false;
                }

                // 3) 最后才写状态，保证"状态存在 = 完整可加载"
                AtomicFile.WriteAllText(LocalStatePath(game.id), JsonUtility.ToJson(game, true));

                AddressablesCrypto.CryptoLog.Info($"[GameUpdateManager] {game.id} 下载完成，版本 {game.version}（{count} 个 DLL）");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[GameUpdateManager] {game.id} 下载失败: {e.Message}");
                try
                {
                    DeleteDirectory(stagingDir);
                }
                catch (Exception)
                {
                    // 清不掉临时目录也不影响下次（开始时会重建）
                }

                return false;
            }
        }

        /// <summary>
        /// 把 staging 换成 current：current 存在时先整体挪到 previous（失败就退化成复制）。
        /// 任何情况下 previous 里都是一份完整的旧版本，current 里是一份完整的新版本。
        /// </summary>
        internal static bool SwapInStaged(string staging, string current, string previous)
        {
            var movedCurrent = false;
            try
            {
                DeleteDirectory(previous);
                if (Directory.Exists(current))
                {
                    try
                    {
                        Directory.Move(current, previous);
                    }
                    catch (IOException)
                    {
                        CopyDirectory(current, previous);
                        DeleteDirectory(current);
                    }
                    movedCurrent = true;
                }

                try
                {
                    Directory.Move(staging, current);
                }
                catch (IOException)
                {
                    // 目录改名失败（文件被占用等）：退化成逐个文件覆盖
                    Directory.CreateDirectory(current);
                    CopyDirectory(staging, current);
                    DeleteDirectory(staging);
                }

                return true;
            }
            catch (Exception e)
            {
                if (movedCurrent && Directory.Exists(previous))
                {
                    try
                    {
                        DeleteDirectory(current);
                        Directory.Move(previous, current);
                    }
                    catch (Exception rollbackEx)
                    {
                        Debug.LogError($"[GameUpdateManager] 回滚 current 失败: {rollbackEx.Message}");
                    }
                }
                Debug.LogError($"[GameUpdateManager] 版本目录切换异常: {e.Message}");
                return false;
            }
        }

        /// <summary>带重试的下载：失败后间隔逐次加倍（0.5s、1s、2s…，上限 8s）。</summary>
        private static async Task<byte[]> DownloadWithRetryAsync(string url, string fileName, Action<long> onBytes)
        {
            var attempts = _maxRetries + 1;
            Exception last = null;
            for (var attempt = 1; attempt <= attempts; attempt++)
            {
                try
                {
                    return await DownloadFileAsync(url, onBytes);
                }
                catch (Exception e)
                {
                    last = e;
                    if (attempt >= attempts)
                    {
                        break;
                    }

                    var delay = TimeSpan.FromSeconds(Math.Min(8d, 0.5d * (1 << (attempt - 1))));
                    Debug.LogWarning($"[GameUpdateManager] 下载 {fileName} 失败（第 {attempt}/{attempts} 次），" +
                                     $"{delay.TotalSeconds:0.#}s 后重试: {e.Message}");
                    await Task.Delay(delay);
                }
            }

            throw last ?? new IOException("下载失败");
        }

        /// <summary>
        /// 下载文件，返回完整字节数组。
        /// 超时按「空闲」算：每收到一块数据就给计时器续命，只要还在进展就不会被判超时。
        /// </summary>
        private static async Task<byte[]> DownloadFileAsync(string url, Action<long> onBytes)
        {
            using var cts = NewIdleTimer();
            using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            response.EnsureSuccessStatusCode();

            using var stream = await response.Content.ReadAsStreamAsync();
            using var memory = new MemoryStream();

            var buffer = new byte[81920];
            long downloaded = 0;
            int read;

            while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, cts.Token)) > 0)
            {
                memory.Write(buffer, 0, read);
                downloaded += read;
                onBytes?.Invoke(downloaded);
                cts.CancelAfter(TimeSpan.FromSeconds(_idleTimeoutSeconds));
            }

            onBytes?.Invoke(downloaded);
            return memory.ToArray();
        }

        // ── 路径约定 ──────────────────────────────────────────────

        /// <summary>游戏本地目录（persistentDataPath/Data/games/{id}/）</summary>
        public static string LocalGameDir(string gameId)
        {
            return Path.Combine(Application.persistentDataPath, "Data", "games", gameId);
        }

        /// <summary>当前版本 DLL 目录（Data/games/{id}/dlls/）</summary>
        public static string DllsDir(string gameId) => Path.Combine(LocalGameDir(gameId), DllsDirName);

        /// <summary>下载中的临时目录（Data/games/{id}/dlls.staging/）</summary>
        public static string StagingDir(string gameId) => Path.Combine(LocalGameDir(gameId), StagingDirName);

        /// <summary>上一版 DLL 目录（Data/games/{id}/dlls.prev/）</summary>
        public static string PrevDir(string gameId) => Path.Combine(LocalGameDir(gameId), PrevDirName);

        /// <summary>游戏 DLL 本地路径（Data/games/{id}/dlls/&lt;fileName&gt;）</summary>
        public static string LocalGameDllPath(string gameId, string dllName)
        {
            return Path.Combine(DllsDir(gameId), Path.GetFileName(dllName));
        }

        /// <summary>游戏本地状态文件（Data/games/{id}/state.json）</summary>
        public static string LocalStatePath(string gameId)
        {
            return Path.Combine(LocalGameDir(gameId), "state.json");
        }

        // ── 目录辅助 ──────────────────────────────────────────────

        private static void DeleteDirectory(string dir)
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }

        private static void CopyDirectory(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (var file in Directory.GetFiles(source))
            {
                File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), true);
            }
        }
    }
}
