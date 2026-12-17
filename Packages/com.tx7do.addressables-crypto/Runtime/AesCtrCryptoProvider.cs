using System;
using System.Security.Cryptography;

namespace AddressablesCrypto
{
    /// <summary>
    /// AES-256-CTR 实现（默认算法）。
    ///
    /// 为什么用 CTR 而不是 CBC：CTR 把分组密码变成流密码，
    /// 第 N 字节只依赖计数器块 N/16，天然满足「按块无关」，
    /// 因此可以任意分段解密、可以就地变换。
    ///
    /// 相比异或的优势：异或是纯密钥流复用，攻击者拿一段已知明文
    /// （Bundle 头固定是 "UnityFS"）就能还原对应密钥流，进而解出任意
    /// 同偏移的密文。CTR 的密钥流由 AES 加密计数器产生，已知明文
    /// 只能得到密文块对应的密钥流片段，无法反推密钥。
    ///
    /// 密钥派生：PBKDF2-HMAC-SHA256(口令, salt = 文件 salt + 固定标签)。
    /// 文件 salt 已经由 CryptoFileFormat 混进 key 字节，这里再派生一次，
    /// 保证同一口令在不同文件上得到完全不同的 AES 密钥。
    /// </summary>
    public sealed class AesCtrCryptoProvider : ICryptoProvider
    {
        /// <summary>算法标识 2（1 是异或，保留兼容旧产物）。</summary>
        public byte AlgorithmId => 2;

        private const int BlockSize = 16;

        private const int KeySize = 32;

        private const int Pbkdf2Iterations = 20000;

        private static readonly byte[] DeriveTag = { (byte)'A', (byte)'C', (byte)'R', (byte)'C', (byte)'T', (byte)'R' };

        public void Transform(byte[] buffer, int offset, int count, long streamOffset, byte[] key)
        {
            if (buffer == null || count <= 0 || key == null || key.Length == 0)
            {
                return;
            }

            var aesKey = DeriveKey(key);

            // 计数器初值由起始偏移决定，保证同一位置永远是同一个密钥流
            var counter = (ulong)(streamOffset / BlockSize);
            var skip = (int)(streamOffset % BlockSize);

            var counterBlock = new byte[BlockSize];
            var keyStream = new byte[BlockSize];

            using var aes = Aes.Create();
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.None;
            aes.Key = aesKey;
            using var encryptor = aes.CreateEncryptor();

            var written = 0;
            while (written < count)
            {
                WriteCounter(counterBlock, counter);
                encryptor.TransformBlock(counterBlock, 0, BlockSize, keyStream, 0);

                // 第一块要跳过 offset 落在块内的部分
                var start = written == 0 ? skip : 0;
                var run = Math.Min(BlockSize - start, count - written);

                for (var i = 0; i < run; i++)
                {
                    buffer[offset + written + i] ^= keyStream[start + i];
                }

                written += run;
                counter++;
            }
        }

        // PBKDF2 两万轮不便宜，按 key 字节缓存派生结果（同一次运行里 key 是固定的）
        private static byte[] _cachedKey;

        private static byte[] _cachedDerived;

        /// <summary>派生 32 字节 AES 密钥。同样的 key 字节必然得到同样的结果。</summary>
        private static byte[] DeriveKey(byte[] key)
        {
            if (_cachedDerived != null && SameBytes(_cachedKey, key))
            {
                return _cachedDerived;
            }

            var salt = new byte[DeriveTag.Length + key.Length];
            DeriveTag.CopyTo(salt, 0);
            key.CopyTo(salt, DeriveTag.Length);

            using var kdf = new Rfc2898DeriveBytes(key, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256);
            _cachedDerived = kdf.GetBytes(KeySize);
            _cachedKey = (byte[])key.Clone();
            return _cachedDerived;
        }

        private static bool SameBytes(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
            {
                return false;
            }

            for (var i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>计数器块：前 8 字节为块序号（大端），后 8 字节为固定 nonce 前缀。</summary>
        private static void WriteCounter(byte[] block, ulong counter)
        {
            for (var i = 7; i >= 0; i--)
            {
                block[i] = (byte)(counter >> ((7 - i) * 8));
            }

            // 后 8 字节留 0，靠密钥区分文件，不额外占位
            for (var i = 8; i < BlockSize; i++)
            {
                block[i] = 0;
            }
        }
    }
}
