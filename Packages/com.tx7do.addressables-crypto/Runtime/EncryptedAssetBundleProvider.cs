using System;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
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
            if (!CryptoFileFormat.TryReadHeader(file, file.Length, out _, out _, out var plainLength))
            {
                var raw = AssetBundle.LoadFromStreamAsync(new MemoryStream(file));
                raw.completed += _ => Complete(handle, raw.assetBundle);
                return;
            }

            var body = CryptoRuntime.DecryptToBody(file);
            Array.Clear(file, 0, file.Length);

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

            var request = UnityWebRequest.Get(url);
            request.SendWebRequest();

            while (!request.isDone)
            {
                // 同步等待：Provide 本身就在工作线程，不阻塞主线程
            }

            try
            {
                if (request.result != UnityWebRequest.Result.Success)
                {
                    throw new Exception($"下载失败 {url}: {request.error}");
                }

                var bytes = request.downloadHandler.data;
                File.WriteAllBytes(cachePath, bytes);
                return bytes;
            }
            finally
            {
                request.Dispose();
            }
        }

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
