using System;
using System.IO;
using UnityEngine;

namespace Common.Storage
{
    /// <summary>
    /// 热更相关的本地缓存：已下载的热更 DLL/状态（persistentDataPath/Data/）与
    /// Addressables 的 Bundle 缓存。供设置面板显示占用、提供「清理缓存」。
    /// </summary>
    public static class CacheManager
    {
        /// <summary>已下载的热更数据目录（各游戏的 DLL 与 state.json）。</summary>
        public static string GameDataDir => Path.Combine(Application.persistentDataPath, "Data");

        /// <summary>Addressables 的 Bundle 缓存目录。</summary>
        public static string BundleCacheDir => Caching.currentCacheForWriting.path;

        /// <summary>加密 Bundle 的磁盘缓存目录（与 AddressablesCrypto 默认目录一致）。</summary>
        public static string CryptoCacheDir => Path.Combine(Application.persistentDataPath, "crypto-cache");

        public static long GameDataBytes => DirectorySize(GameDataDir);

        public static long BundleCacheBytes => DirectorySize(BundleCacheDir);

        public static long CryptoCacheBytes => DirectorySize(CryptoCacheDir);

        /// <summary>三项之和（字节）。</summary>
        public static long TotalBytes => GameDataBytes + BundleCacheBytes + CryptoCacheBytes;

        /// <summary>
        /// 清空全部热更缓存（下次启动会重新下载）。
        /// 返回 false 表示没清干净：热更数据目录有文件被占用，或 Bundle 缓存正在被使用
        /// （比如游戏场景还加载着）——关闭占用后重试。
        /// </summary>
        public static bool TryClearAll()
        {
            try
            {
                if (Directory.Exists(GameDataDir))
                {
                    Directory.Delete(GameDataDir, true);
                }
                if (Directory.Exists(CryptoCacheDir))
                {
                    Directory.Delete(CryptoCacheDir, true);
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[CacheManager] 清理热更数据失败: {e.Message}");
                return false;
            }

            // ClearCache 返回 false = 有 Bundle 正在使用（正在加载/场景引用中），此时不能算成功
            var bundlesCleared = Caching.ClearCache();
            if (!bundlesCleared)
            {
                Debug.LogWarning("[CacheManager] Bundle 缓存清理失败（可能有资源包正在使用），稍后重试");
            }

            return bundlesCleared;
        }

        /// <summary>目录下所有文件的大小之和（目录不存在返回 0）。</summary>
        public static long DirectorySize(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return 0L;
            }

            long total = 0;
            try
            {
                foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    total += new FileInfo(file).Length;
                }
            }
            catch (Exception)
            {
                // 统计用途，读不到就当 0
            }

            return total;
        }
    }
}
