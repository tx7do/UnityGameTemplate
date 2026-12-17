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
    /// 挂载方式：Addressables Group 的 BundledAssetGroupSchema → AssetBundle Provider 选本类型。
    ///
    /// 与基类的差异只有一处：拿到密文字节后先就地解密，再交给 LoadFromStreamAsync。
    /// 之所以整块读内存而不是包装一个重写 Read 的 Stream：
    /// AssetBundle.LoadFromStreamAsync 底层走 native 读，托管 Stream 的 Read 重写不被调用，
    /// Android 上会直接拿到密文。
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

            var internalId = provideHandle.Location.InternalId;

            try
            {
                if (IsRemote(internalId))
                {
                    ProvideRemote(provideHandle, internalId);
                }
                else
                {
                    var bytes = CryptoRuntime.ReadAllBytes(internalId);
                    ProvideFromBytes(provideHandle, bytes);
                }
            }
            catch (Exception e)
            {
                Fail(provideHandle, e);
            }
        }

        // ── 本地 ──────────────────────────────────────────────────

        private static void ProvideFromBytes(ProvideHandle handle, byte[] bytes)
        {
            var request = AssetBundle.LoadFromStreamAsync(new MemoryStream(bytes));
            request.completed += _ =>
            {
                if (request.assetBundle != null)
                {
                    handle.Complete(request.assetBundle, true, null);
                }
                else
                {
                    Fail(handle, new Exception("LoadFromStream 失败"));
                }
            };
        }

        // ── 远程 ──────────────────────────────────────────────────

        /// <summary>
        /// 远程 Bundle：下载 → 解密 → 写入缓存文件 → 按缓存路径走基类流程。
        /// 复用基类的引用计数与缓存卸载逻辑，避免自己管理生命周期出错。
        /// </summary>
        private static void ProvideRemote(ProvideHandle handle, string url)
        {
            var cachePath = Path.Combine(Application.persistentDataPath, "crypto-cache", HashOf(url) + ".bundle");
            var dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            if (File.Exists(cachePath))
            {
                ProvideFromBytes(handle, File.ReadAllBytes(cachePath));
                return;
            }

            var request = UnityWebRequest.Get(url);
            var op = request.SendWebRequest();
            op.completed += _ =>
            {
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Fail(handle, new Exception($"下载失败 {url}: {request.error}"));
                    request.Dispose();
                    return;
                }

                try
                {
                    var bytes = request.downloadHandler.data;
                    CryptoRuntime.TryDecrypt(bytes);
                    File.WriteAllBytes(cachePath, bytes);
                    ProvideFromBytes(handle, bytes);
                }
                catch (Exception e)
                {
                    Fail(handle, e);
                }
                finally
                {
                    request.Dispose();
                }
            };
        }

        // ── 工具 ──────────────────────────────────────────────────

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
