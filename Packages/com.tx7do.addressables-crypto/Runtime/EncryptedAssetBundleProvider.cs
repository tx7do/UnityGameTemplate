using System;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace AddressablesCrypto
{
    /// <summary>
    /// 解密版 AssetBundleProvider。
    ///
    /// 挂载方式：Addressables Settings → AssetBundle Provider 选本类型。
    ///
    /// 必须自己解密再交给 Unity：AssetBundle.LoadFromFile 的 offset 只跳过字节，
    /// 不会解密，正文在磁盘上是密文就解析不了。所以这里读入 → 剥头 → 解密 →
    /// 用 LoadFromStreamAsync 加载，全程不落明文。
    ///
    /// 未开启加密时直接 base.Provide，行为与原生 Provider 完全一致。
    /// </summary>
    public class EncryptedAssetBundleProvider : AssetBundleProvider
    {
        public override void Provide(ProvideHandle provideHandle)
        {
            if (!CryptoSettings.IsActive)
            {
                base.Provide(provideHandle);
                return;
            }

            try
            {
                if (!DebuggerDetector.Check())
                {
                    Fail(provideHandle, new Exception("检测到调试器，拒绝加载"));
                    return;
                }

                var internalId = provideHandle.ResourceManager.TransformInternalId(provideHandle.Location);
                var downloadOnly = provideHandle.Location.GetType().Name.Contains("DownloadOnly");
                ProvideDecrypted(provideHandle, internalId, downloadOnly);
            }
            catch (Exception e)
            {
                Fail(provideHandle, e);
            }
        }

        private static void ProvideDecrypted(ProvideHandle handle, string internalId, bool downloadOnly)
        {
            if (IsRemote(internalId))
            {
                var cachePath = GetCachePath(internalId);
                if (File.Exists(cachePath))
                {
                    if (downloadOnly)
                    {
                        handle.Complete<IAssetBundleResource>(null, true, null);
                        return;
                    }

                    var cached = File.ReadAllBytes(cachePath);
                    LoadFromBytes(handle, cached, cachePath);
                    return;
                }

                // Provide 运行在 Unity 主线程，使用 UnityWebRequest 异步下载避免阻塞主线程（防 ANR / 看门狗强杀）
                var req = UnityWebRequest.Get(internalId);
                req.timeout = 30;
                var op = req.SendWebRequest();
                op.completed += _ =>
                {
                    try
                    {
                        if (req.result != UnityWebRequest.Result.Success)
                        {
                            Fail(handle, new Exception($"下载失败 {internalId}: {req.error} (HTTP {req.responseCode})"));
                            return;
                        }

                        var bytes = req.downloadHandler.data;
                        if (bytes == null || bytes.Length == 0)
                        {
                            Fail(handle, new Exception($"下载内容为空: {internalId}"));
                            return;
                        }

                        WriteCacheAtomic(cachePath, bytes);
                        if (downloadOnly)
                        {
                            handle.Complete<IAssetBundleResource>(null, true, null);
                            return;
                        }

                        LoadFromBytes(handle, bytes, cachePath);
                    }
                    catch (Exception e)
                    {
                        Fail(handle, e);
                    }
                    finally
                    {
                        req.Dispose();
                    }
                };
                return;
            }

            if (File.Exists(internalId))
            {
                if (downloadOnly)
                {
                    handle.Complete<IAssetBundleResource>(null, true, null);
                    return;
                }

                LoadFromBytes(handle, File.ReadAllBytes(internalId), null);
                return;
            }

            // Android APK 内 StreamingAssets 路径为 jar:file://（File.Exists 为 false），需经 UnityWebRequest 读入后再解密
            if (internalId.Contains("://"))
            {
                var req = UnityWebRequest.Get(internalId);
                var op = req.SendWebRequest();
                op.completed += _ =>
                {
                    try
                    {
                        if (req.result != UnityWebRequest.Result.Success)
                        {
                            Fail(handle, new Exception($"本地包读取失败 {internalId}: {req.error}"));
                            return;
                        }

                        if (downloadOnly)
                        {
                            handle.Complete<IAssetBundleResource>(null, true, null);
                            return;
                        }

                        LoadFromBytes(handle, req.downloadHandler.data, null);
                    }
                    catch (Exception e)
                    {
                        Fail(handle, e);
                    }
                    finally
                    {
                        req.Dispose();
                    }
                };
                return;
            }

            // 其余非常规路径回落到原生异步加载
            var fallback = AssetBundle.LoadFromFileAsync(internalId);
            fallback.completed += _ => Complete(handle, fallback.assetBundle);
        }

        private static void LoadFromBytes(ProvideHandle handle, byte[] file, string cachePathToEvictOnFailure)
        {
            if (file == null || file.Length == 0)
            {
                TryDeleteCorruptedCache(cachePathToEvictOnFailure);
                Fail(handle, new Exception("Bundle 字节为空"));
                return;
            }

            // 未加密的旧产物原样加载
            if (!CryptoFileFormat.TryReadHeader(file, file.Length, out _, out _, out _))
            {
                var rawStream = new MemoryStream(file);
                var raw = AssetBundle.LoadFromStreamAsync(rawStream);
                raw.completed += _ => Complete(handle, raw.assetBundle, rawStream, file, cachePathToEvictOnFailure);
                return;
            }

            // 头部校验通过的可能是 ACR2 紧凑格式（没有长度字段）。
            // 直接用 TryReadHeader 的 plainLength 会导致紧凑格式下按 0 字节加载，
            // 所以这里重新取头长算正文长度。
            var headerSize = CryptoFileFormat.HeaderSizeOf(file);
            var plainLength = file.Length - headerSize;
            if (plainLength <= 0)
            {
                TryDeleteCorruptedCache(cachePathToEvictOnFailure);
                Fail(handle, new Exception("加密包正文长度为 0（可能已损坏）"));
                return;
            }

            // DecryptToBody 是就地解密（会改写传入的数组），旧派生回落要用原文，先留一份
            var original = (byte[])file.Clone();

            var body = CryptoRuntime.DecryptToBody(file);

            // 新方案解出来不是 UnityFS → 旧派生（性能优化前）再试一次
            if (!IsUnityFs(body, plainLength))
            {
                var legacy = TryDecryptLegacy(original, headerSize, plainLength);
                if (legacy != null)
                {
                    Array.Clear(body, 0, body.Length);
                    body = legacy;
                }
            }

            Array.Clear(file, 0, file.Length);
            Array.Clear(original, 0, original.Length);

            var stream = new MemoryStream(body, 0, plainLength);
            var loading = AssetBundle.LoadFromStreamAsync(stream);
            loading.completed += _ =>
            {
                // LZ4 压缩的 AssetBundle 会在后续 LoadAsset 时按需从 Stream 读取，
                // 因此不能在这里 Clear(body)，而是交由 DecryptedBundleResource 在 Release/Unload 时释放并清零。
                Complete(handle, loading.assetBundle, stream, body, cachePathToEvictOnFailure);
            };
        }

        public override void Release(IResourceLocation location, object asset)
        {
            if (asset is DecryptedBundleResource resource)
            {
                resource.Unload();
                return;
            }

            base.Release(location, asset);
        }

        // ── 旧派生兼容 ───────────────────────────────────────────

        /// <summary>明文是不是 UnityFS 资源包（含旧版 UnityRaw/UnityWeb）。</summary>
        private static bool IsUnityFs(byte[] body, int length)
        {
            if (body == null || length < 4 || body.Length < length)
            {
                return false;
            }

            // "UnityFS" 是 7 字节，但先看前 4 个（U n i t）就够区分
            return body[0] == (byte)'U' && body[1] == (byte)'n' && body[2] == (byte)'i';
        }

        /// <summary>
        /// 旧派生（性能优化前：salt 进 PBKDF2、counter 从 0 起）解一次。
        /// 解出来不是 UnityFS 则返回 null。
        /// </summary>
        private static byte[] TryDecryptLegacy(byte[] file, int headerSize, int plainLength)
        {
            var settings = CryptoSettings.Instance;
            if (settings == null)
            {
                return null;
            }

            var key = settings.GetKeyBytes();
            if (key == null || key.Length == 0)
            {
                return null;
            }

            try
            {
                var copy = (byte[])file.Clone();
                if (!CryptoRuntime.TryDecryptToBodyLegacy(copy, key, settings.GetProvider()))
                {
                    return null;
                }

                var body = new byte[plainLength];
                Buffer.BlockCopy(copy, headerSize, body, 0, plainLength);
                return IsUnityFs(body, plainLength) ? body : null;
            }
            finally
            {
                CryptoRuntime.Clear(key);
            }
        }

        // ── 远程缓存（原子写 + 损坏清理） ─────────────────────────

        private static string GetCachePath(string url)
        {
            return Path.Combine(Application.persistentDataPath, "crypto-cache", HashOf(url) + ".bundle");
        }

        private static void WriteCacheAtomic(string cachePath, byte[] bytes)
        {
            var dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tempPath = cachePath + ".tmp";
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }

            if (File.Exists(cachePath))
            {
                try
                {
                    File.Replace(tempPath, cachePath, null);
                    return;
                }
                catch
                {
                    File.Delete(cachePath);
                }
            }

            File.Move(tempPath, cachePath);
        }

        private static void TryDeleteCorruptedCache(string cachePath)
        {
            if (string.IsNullOrEmpty(cachePath))
            {
                return;
            }

            try
            {
                if (File.Exists(cachePath))
                {
                    File.Delete(cachePath);
                }
            }
            catch
            {
                // 清理失败不影响错误上报
            }
        }

        // ── 工具 ──────────────────────────────────────────────────

        private sealed class DecryptedBundleResource : IAssetBundleResource
        {
            private AssetBundle _bundle;
            private MemoryStream _stream;
            private byte[] _body;

            public DecryptedBundleResource(AssetBundle bundle, MemoryStream stream, byte[] body)
            {
                _bundle = bundle;
                _stream = stream;
                _body = body;
            }

            public AssetBundle GetAssetBundle() => _bundle;

            public void Unload()
            {
                if (_bundle != null)
                {
                    _bundle.Unload(false);
                    _bundle = null;
                }

                if (_stream != null)
                {
                    _stream.Dispose();
                    _stream = null;
                }

                if (_body != null)
                {
                    Array.Clear(_body, 0, _body.Length);
                    _body = null;
                }
            }
        }

        private static void Complete(ProvideHandle handle, AssetBundle bundle,
            MemoryStream stream = null, byte[] body = null, string cachePathToEvictOnFailure = null)
        {
            if (bundle != null)
            {
                handle.Complete<IAssetBundleResource>(new DecryptedBundleResource(bundle, stream, body), true, null);
            }
            else
            {
                stream?.Dispose();
                if (body != null)
                {
                    Array.Clear(body, 0, body.Length);
                }

                TryDeleteCorruptedCache(cachePathToEvictOnFailure);
                Fail(handle, new Exception("AssetBundle 加载失败"));
            }
        }

        private static bool IsRemote(string internalId)
        {
            return internalId.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                   internalId.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        }

        private static string HashOf(string text)
        {
            // FNV-1a，仅用于生成稳定的缓存文件名
            var hash = 2166136261u;
            foreach (var c in Encoding.UTF8.GetBytes(text))
            {
                hash = (hash ^ c) * 16777619u;
            }

            return hash.ToString("x8");
        }

        private static void Fail(ProvideHandle handle, Exception e)
        {
            handle.Complete<IAssetBundleResource>(null, false,
                new Exception($"[Crypto] {handle.Location.InternalId} — {e.Message}", e));
        }
    }
}
