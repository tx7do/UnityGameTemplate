using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace AddressablesCrypto.Editor
{
    /// <summary>
    /// 构建期加解密工具（Bundle 与 DLL 共用）。
    ///
    /// 幂等：文件头部带魔数，已加密的文件再次调用会跳过，
    /// 因此增量构建、重复执行都安全。
    /// </summary>
    public static class CryptoFileEncryptor
    {
        /// <summary>
        /// 就地加密一个文件。已加密则跳过。
        /// </summary>
        /// <returns>true 表示本次真的加密了</returns>
        public static bool EncryptFile(string path, byte[] key, ICryptoProvider provider)
        {
            if (!File.Exists(path))
            {
                return false;
            }

            var bytes = File.ReadAllBytes(path);
            if (IsEncrypted(bytes) || bytes.Length == 0)
            {
                return false;
            }

            // StripHeader 开启时用紧凑格式（不写长度，但保留 salt），否则用自描述格式
            if (CryptoSettings.Instance != null && CryptoSettings.Instance.StripHeader)
            {
                File.WriteAllBytes(path, CryptoFileFormat.EncryptCompact(bytes, key, provider));
            }
            else
            {
                // salt 用加密随机源：path.GetHashCode() ^ TickCount 可预测，
                // 同一秒内打包的同路径文件会拿到相同 salt
                var salt = CryptoFileFormat.NewSalt();
                File.WriteAllBytes(path, CryptoFileFormat.Encrypt(bytes, key, provider, salt));
            }

            return true;
        }

        /// <summary>就地解密一个文件（用于需要还原明文的场合）。</summary>
        public static bool DecryptFile(string path, byte[] key)
        {
            if (!File.Exists(path))
            {
                return false;
            }

            var bytes = File.ReadAllBytes(path);
            if (!CryptoFileFormat.TryReadHeader(bytes, bytes.Length, out _, out _, out _))
            {
                return false;
            }

            // 解密后只写回正文（去掉头部），得到原始文件
            File.WriteAllBytes(path, CryptoRuntime.DecryptToBody(bytes, key,
                CryptoSettings.Instance?.GetProvider() ?? new AesCtrCryptoProvider()));
            return true;
        }

        private static bool IsEncrypted(byte[] bytes)
        {
            return CryptoFileFormat.IsEncrypted(bytes);
        }

        // ── 批量 ──────────────────────────────────────────────────

        /// <summary>
        /// 加密目录下所有匹配文件（递归）。
        /// </summary>
        /// <returns>实际加密的文件数</returns>
        public static int EncryptDirectory(string dir, string searchPattern, byte[] key, ICryptoProvider provider)
        {
            if (!Directory.Exists(dir))
            {
                return 0;
            }

            var count = 0;
            foreach (var file in Directory.GetFiles(dir, searchPattern, SearchOption.AllDirectories))
            {
                if (EncryptFile(file, key, provider))
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// 本次打包写进 games.json 的密钥。设置后所有构建期加密都用它，
        /// 保证与运行期从注册表拿到的完全一致（密钥轮换时尤其关键）。
        /// </summary>
        public static string CurrentRegistryKey { get; set; }

        /// <summary>构建期统一的配置校验；未通过返回 false 并给出原因。</summary>
        public static bool TryGetBuildContext(out byte[] key, out ICryptoProvider provider, out string reason)
        {
            return TryGetBuildContext(CurrentRegistryKey, out key, out provider, out reason);
        }

        /// <summary>
        /// 构建期统一的配置校验。
        ///
        /// <paramref name="registryKey"/> 是写进 games.json 的密钥（可能按版本轮换派生过）。
        /// 传了就优先用它——必须与运行期从注册表拿到的完全一致，否则解不开。
        /// 不传（或为 null）则用 CryptoSettings.Key。
        /// </summary>
        public static bool TryGetBuildContext(string registryKey, out byte[] key,
            out ICryptoProvider provider, out string reason)
        {
            key = null;
            provider = null;
            reason = null;

            var settings = CryptoSettings.Instance;
            if (settings == null)
            {
                reason = $"未找到 CryptoSettings（{CryptoSettings.DefaultAssetPath}）";
                return false;
            }

            if (!settings.EnableEncryption)
            {
                reason = "加密总开关已关闭";
                return false;
            }

            if (!string.IsNullOrEmpty(registryKey))
            {
                key = System.Text.Encoding.UTF8.GetBytes(registryKey);
            }
            else
            {
                key = settings.GetKeyBytes();
            }

            if (key == null || key.Length == 0)
            {
                reason = "CryptoSettings.Key 为空";
                return false;
            }

            provider = settings.GetProvider();
            return true;
        }

        /// <summary>
        /// 取当前产物实际用的密钥（Editor 工具/测试用）。
        ///
        /// 与 <see cref="TryGetBuildContext"/> 的区别：这里按「产物实际是用什么密钥
        /// 加的」去找，**与 UseRegistryKey 开关无关**——
        /// 1. 产物目录旁的 games.json 里 cryptoKey 非空 → 那就是加密用的密钥；
        /// 2. 否则退回配置链（Server → Registry → Embedded）；
        /// 3. 再否则用 CurrentRegistryKey（本次打包写进去的，可能已被清）。
        ///
        /// 为什么不能直接走配置链：UseRegistryKey 关着时链里没有 RegistryKeySource，
        /// 只能拿到 CryptoSettings.Key（内嵌密钥）；而产物可能是上一轮开着
        /// UseRegistryKey 打的，用的是 games.json 里的 cryptoKey，拿内嵌密钥解
        /// 出来不是 PE。
        /// </summary>
        public static bool TryGetArtifactKey(out byte[] key, out ICryptoProvider provider, out string reason)
        {
            key = null;
            provider = null;
            reason = null;

            var settings = CryptoSettings.Instance;
            if (settings == null)
            {
                reason = "未找到 CryptoSettings";
                return false;
            }

            key = TryReadGamesJsonCryptoKey();

            if (key == null || key.Length == 0)
            {
                key = settings.GetKeyBytes();
            }

            if (key == null || key.Length == 0)
            {
                key = string.IsNullOrEmpty(CurrentRegistryKey)
                    ? null
                    : System.Text.Encoding.UTF8.GetBytes(CurrentRegistryKey);
            }

            if (key == null || key.Length == 0)
            {
                reason = "没有可用的密钥（games.json / 配置链 / CurrentRegistryKey 都为空）";
                return false;
            }

            provider = settings.GetProvider();
            return true;
        }

        /// <summary>
        /// 从产物旁的 games.json 里读 cryptoKey（Editor 下两个可能的位置都看）。
        /// 读不到返回 null。
        /// </summary>
        private static byte[] TryReadGamesJsonCryptoKey()
        {
            var candidates = new[]
            {
                Path.Combine(Directory.GetCurrentDirectory(), "HybridCLRData", "ServerOutput", "games.json"),
                Path.Combine(Application.streamingAssetsPath, "games.json"),
            };

            foreach (var path in candidates)
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                var match = System.Text.RegularExpressions.Regex.Match(
                    File.ReadAllText(path), "\"cryptoKey\"\\s*:\\s*\"([^\"]*)\"");
                if (match.Success && !string.IsNullOrEmpty(match.Groups[1].Value))
                {
                    return System.Text.Encoding.UTF8.GetBytes(match.Groups[1].Value);
                }
            }

            return null;
        }
    }
}
