using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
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
    /// 注意：实际的 Assembly.Load 与入口调用由 <see cref="Main.HotUpdateLoader"/> 负责。
    /// </summary>
    public static class GameUpdateManager
    {
        private static string _serverBaseUrl = HotUpdateConfig.DefaultServerBaseUrl;
        private static HttpClient _httpClient = CreateHttpClient(30);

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
        /// 注入部署配置（服务器地址 + 超时）。必须在第一次网络请求前调用。
        /// </summary>
        public static void Configure(HotUpdateConfig config)
        {
            if (config == null)
            {
                return;
            }

            _serverBaseUrl = config.ServerBaseUrl;
            _httpClient = CreateHttpClient(config.RequestTimeoutSeconds);
            AddressablesCrypto.CryptoLog.Info($"[GameUpdateManager] 服务器: {_serverBaseUrl}, 超时: {config.RequestTimeoutSeconds}s");
        }

        private static HttpClient CreateHttpClient(int timeoutSeconds)
        {
            // UseProxy=false：热更下载不走系统代理，避免本地测试时被 Clash 等代理劫持 localhost
            return new HttpClient(new HttpClientHandler { UseProxy = false })
            {
                Timeout = TimeSpan.FromSeconds(timeoutSeconds)
            };
        }

        // ── 注册表 ────────────────────────────────────────────────

        /// <summary>
        /// 获取远程注册表（服务器根目录 games.json）。
        /// 失败返回 null，由调用方回退到 StreamingAssets 内置清单。
        /// </summary>
        public static async Task<GameRegistry> FetchRemoteRegistry()
        {
            try
            {
                var json = await _httpClient.GetStringAsync(RegistryUrl);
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
        /// 下载时已经校验过一次，但那只管「刚下下来的」。本地文件是明文密文混存
        /// 在 Data/games/{id}/dlls/ 下的，随手替换一个就能换掉游戏逻辑，
        /// 所以加载前再复验一次：对不上就当作未就绪，让上层重新下载。
        ///
        /// 本地没有时回落校验 StreamingAssets 内置 DLL（离线/首次安装会走它）——
        /// 内置 DLL 也能被随手替换，不验的话这条路径等于没有校验。
        ///
        /// 注意这挡不住有心人（他能连注册表一起改），挡的是「随手替换」和「下载损坏」。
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

                var fileName = Path.GetFileName(entry.name);
                var localPath = LocalGameDllPath(game.id, fileName);
                var path = File.Exists(localPath) ? localPath : BuiltinDllPath(fileName);

                if (path == null || !File.Exists(path))
                {
                    // 两边都没有：可能尚未下载，交给上层决定
                    continue;
                }

                var cacheKey = VerifyCacheKey(path, entry.md5);
                if (TryGetCachedVerify(cacheKey, out var cached))
                {
                    if (cached)
                    {
                        continue;
                    }

                    log($"[GameUpdateManager] 本地 DLL 校验失败（缓存）: {fileName}");
                    return false;
                }

                string actual;
                try
                {
                    actual = CryptoUtils.MD5Bytes(File.ReadAllBytes(path));
                }
                catch (Exception e)
                {
                    log($"[GameUpdateManager] 读取本地 DLL 失败: {fileName} ({e.Message})");
                    return false;
                }

                var pass = string.Equals(actual, entry.md5, StringComparison.OrdinalIgnoreCase);
                RememberVerify(cacheKey, pass);

                if (!pass)
                {
                    log($"[GameUpdateManager] 本地 DLL 校验失败: {fileName}, 实际={actual}, 预期={entry.md5}");
                    return false;
                }
            }

            return true;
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

        /// <summary>清空校验缓存（测试用；正常流程不需要）。</summary>
        public static void ClearVerifyCache()
        {
            lock (VerifyCacheLock)
            {
                VerifyCache.Clear();
            }
        }

        /// <summary>
        /// 下载某游戏的全部 DLL（逐一 MD5 校验），全部成功后保存本地状态。
        /// </summary>
        public static async Task<bool> DownloadGame(GameInfo game, Action<float> onProgress = null)
        {
            if (game?.dlls == null || game.dlls.Count == 0)
            {
                Debug.LogError($"[GameUpdateManager] 游戏 {game?.id} 没有声明任何 DLL");
                return false;
            }

            try
            {
                var count = game.dlls.Count;
                for (var i = 0; i < count; i++)
                {
                    var entry = game.dlls[i];
                    // 统一平铺在服务器根目录与本地游戏目录下
                    var fileName = Path.GetFileName(entry.name);
                    var url = $"{_serverBaseUrl}/{fileName}";
                    AddressablesCrypto.CryptoLog.Info($"[GameUpdateManager] ({i + 1}/{count}) 下载 {url}");
                    var bytes = await DownloadFile(url, p => onProgress?.Invoke((i + p) / count));

                    if (!string.IsNullOrEmpty(entry.md5))
                    {
                        var md5 = CryptoUtils.MD5Bytes(bytes);
                        if (!string.Equals(md5, entry.md5, StringComparison.OrdinalIgnoreCase))
                        {
                            Debug.LogError($"[GameUpdateManager] MD5 校验失败: {fileName}, 计算={md5}, 预期={entry.md5}");
                            return false;
                        }

                        AddressablesCrypto.CryptoLog.Info($"[GameUpdateManager] MD5 校验通过: {fileName}");
                    }

                    var localPath = LocalGameDllPath(game.id, fileName);
                    Directory.CreateDirectory(Path.GetDirectoryName(localPath));
                    await File.WriteAllBytesAsync(localPath, bytes);
                }

                // 全部 DLL 就位后才写状态，保证"状态存在 = 完整可加载"
                var statePath = LocalStatePath(game.id);
                Directory.CreateDirectory(Path.GetDirectoryName(statePath));
                await File.WriteAllTextAsync(statePath, JsonUtility.ToJson(game, true));

                AddressablesCrypto.CryptoLog.Info($"[GameUpdateManager] {game.id} 下载完成，版本 {game.version}（{count} 个 DLL）");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[GameUpdateManager] {game.id} 下载失败: {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// 下载文件，返回完整字节数组。
        /// 使用 MemoryStream 以支持 ContentLength 未知的情况。
        /// </summary>
        private static async Task<byte[]> DownloadFile(string url, Action<float> onProgress)
        {
            using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength ?? -1L;
            using var stream = await response.Content.ReadAsStreamAsync();
            using var memory = new MemoryStream();

            var buffer = new byte[81920];
            int read;
            long downloaded = 0;

            while ((read = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                memory.Write(buffer, 0, read);
                downloaded += read;
                if (total > 0)
                {
                    onProgress?.Invoke((float)downloaded / total);
                }
            }

            onProgress?.Invoke(1f);
            return memory.ToArray();
        }

        // ── 路径约定 ──────────────────────────────────────────────

        /// <summary>游戏本地目录（persistentDataPath/Data/games/{id}/）</summary>
        public static string LocalGameDir(string gameId)
        {
            return Path.Combine(Application.persistentDataPath, "Data", "games", gameId);
        }

        /// <summary>游戏 DLL 本地路径（Data/games/{id}/dlls/&lt;fileName&gt;）</summary>
        public static string LocalGameDllPath(string gameId, string dllName)
        {
            return Path.Combine(LocalGameDir(gameId), "dlls", Path.GetFileName(dllName));
        }

        /// <summary>游戏本地状态文件（Data/games/{id}/state.json）</summary>
        public static string LocalStatePath(string gameId)
        {
            return Path.Combine(LocalGameDir(gameId), "state.json");
        }
    }
}
