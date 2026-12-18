using System;
using System.IO;
using System.Text;
using UnityEngine;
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

                ProvideDecrypted(provideHandle, provideHandle.Location.InternalId);
            }
            catch (Exception e)
            {
                Fail(provideHandle, e);
            }
        }

        private static void ProvideDecrypted(ProvideHandle handle, string internalId)
        {
            byte[] file;

            if (IsRemote(internalId))
            {
                file = LoadRemote(internalId);
            }
            else if (File.Exists(internalId))
            {
                file = File.ReadAllBytes(internalId);
            }
            else
            {
                // 不是本地文件（可能是别的前缀），交回基类
                var fallback = AssetBundle.LoadFromFileAsync(internalId);
                fallback.completed += _ => Complete(handle, fallback.assetBundle);
                return;
            }

            // 未加密的旧产物原样加载
            if (!CryptoFileFormat.TryReadHeader(file, file.Length, out _, out _, out _))
            {
                var raw = AssetBundle.LoadFromStreamAsync(new MemoryStream(file));
                raw.completed += _ => Complete(handle, raw.assetBundle);
                return;
            }

            // 头部校验通过的可能是 ACR2 紧凑格式（没有长度字段）。
            // 直接用 TryReadHeader 的 plainLength 会导致紧凑格式下按 0 字节加载，
            // 所以这里重新取头长算正文长度。
            var headerSize = CryptoFileFormat.HeaderSizeOf(file);
            var plainLength = file.Length - headerSize;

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

            var loading = AssetBundle.LoadFromStreamAsync(new MemoryStream(body, 0, plainLength));
            loading.completed += _ =>
            {
                Complete(handle, loading.assetBundle);

                // 加载完成后清掉明文副本
                if (loading.assetBundle != null)
                {
                    Array.Clear(body, 0, body.Length);
                }
            };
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

        // ── 远程 ──────────────────────────────────────────────────

        private static byte[] LoadRemote(string url)
        {
            var cachePath = Path.Combine(Application.persistentDataPath, "crypto-cache", HashOf(url) + ".bundle");

            if (File.Exists(cachePath))
            {
                return File.ReadAllBytes(cachePath);
            }

            var dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            // 用 HttpClient 而不是 UnityWebRequest：
            //
            // Provide 在工作线程上执行，而 UnityWebRequest 的 isDone 要主线程推进。
            // 在工作线程里死等一个需要主线程推进的请求 → 可能死锁。
            //
            // HttpClient 自带线程，完成不依赖主线程，在工作线程里同步等是安全的。
            var request = HttpClient.GetAsync(url).GetAwaiter().GetResult();

            try
            {
                if (!request.IsSuccessStatusCode)
                {
                    throw new Exception($"下载失败 {url}: HTTP {(int)request.StatusCode}");
                }

                var bytes = request.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                File.WriteAllBytes(cachePath, bytes);
                return bytes;
            }
            finally
            {
                request.Dispose();
            }
        }

        // HttpClient 是线程安全的，多个 Bundle 并行加载时共用一份即可。
        // UseProxy=false：不走系统代理，避免本地测试被 Clash 等代理劫持 localhost。
        private static readonly System.Net.Http.HttpClient HttpClient =
            new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { UseProxy = false })
            {
                Timeout = TimeSpan.FromSeconds(30)
            };

        // ── 工具 ──────────────────────────────────────────────────

        private static void Complete(ProvideHandle handle, AssetBundle bundle)
        {
            if (bundle != null)
            {
                handle.Complete(bundle, true, null);
            }
            else
            {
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
            handle.Complete<AssetBundle>(null, false,
                new Exception($"[Crypto] {handle.Location.InternalId} — {e.Message}", e));
        }
    }
}
