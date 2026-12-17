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
        private static readonly byte[] Magic = { (byte)'A', (byte)'C', (byte)'R', (byte)'1' };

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
            if (IsEncrypted(bytes) || bytes.Length <= CryptoFileFormat.HeaderSize)
            {
                return false;
            }

            var salt = new System.Random(path.GetHashCode() ^ Environment.TickCount).Next();
            CryptoFileFormat.EncryptInPlace(bytes, bytes.Length, key, provider, salt);
            File.WriteAllBytes(path, bytes);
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
            if (!CryptoFileFormat.TryDecryptInPlace(bytes, bytes.Length, key, out _))
            {
                return false;
            }

            File.WriteAllBytes(path, bytes);
            return true;
        }

        private static bool IsEncrypted(byte[] bytes)
        {
            if (bytes == null || bytes.Length < Magic.Length)
            {
                return false;
            }

            for (var i = 0; i < Magic.Length; i++)
            {
                if (bytes[i] != Magic[i])
                {
                    return false;
                }
            }

            return true;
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

        /// <summary>构建期统一的配置校验；未通过返回 false 并给出原因。</summary>
        public static bool TryGetBuildContext(out byte[] key, out ICryptoProvider provider, out string reason)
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

            key = settings.GetKeyBytes();
            if (key == null || key.Length == 0)
            {
                reason = "CryptoSettings.Key 为空";
                return false;
            }

            provider = settings.GetProvider();
            return true;
        }
    }
}
