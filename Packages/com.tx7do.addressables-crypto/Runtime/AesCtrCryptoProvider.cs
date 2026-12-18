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

            // 派生的 AES 密钥用完就擦：它是真正用来加解密的材料，
            // 比原始口令更值得藏 —— 拿到它可以直接还原密钥流
            var aesKey = DeriveKey(key);

            try
            {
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

                // 密钥流同样是明文材料，用完擦掉
                Array.Clear(keyStream, 0, keyStream.Length);
                Array.Clear(counterBlock, 0, counterBlock.Length);
            }
            finally
            {
                Array.Clear(aesKey, 0, aesKey.Length);
            }
        }

        // PBKDF2 两万轮不便宜，按 key 字节缓存派生结果。
        //
        // 缓存存的是「派生出来的 AES 密钥」—— 这比原始口令更值得藏，
        // 拿到它可以直接还原密钥流。所以：
        // - 每次取用都返回**副本**，调用方用完即擦，不会把缓存擦坏
        // - 缓存本身保留（不然每次解密都要重算两万轮）
        //
        // 按 key 存多份而不是只存最后一份：多密钥场景（轮换、切账号）
        // 下只缓存一份会来回失效，每次都要重算。
        //
        // 但缓存不能无限长：多游戏 + 版本轮换下只增不减，且缓存里那份
        // AES 密钥是明文材料，永远不擦。所以加 LRU 上限，淘汰时擦掉。
        //
        // 键用密钥的 SHA-256 而不是 base64：base64 字符串不可清零，
        // 等于把密钥的编码长期留在堆上；SHA-256 是定长摘要，不泄露密钥本身。
        private const int MaxCacheEntries = 8;

        private static readonly System.Collections.Generic.Dictionary<string, byte[]> DerivedCache =
            new System.Collections.Generic.Dictionary<string, byte[]>();

        private static readonly System.Collections.Generic.List<string> CacheOrder =
            new System.Collections.Generic.List<string>();

        /// <summary>派生 32 字节 AES 密钥。同样的 key 字节必然得到同样的结果。</summary>
        /// <returns>副本，调用方用完应 Array.Clear</returns>
        private static byte[] DeriveKey(byte[] key)
        {
            var digest = Sha256(key);
            string cacheKey;
            try
            {
                cacheKey = Convert.ToBase64String(digest);
            }
            finally
            {
                Array.Clear(digest, 0, digest.Length);
            }

            if (DerivedCache.TryGetValue(cacheKey, out var cached))
            {
                Touch(cacheKey);
                return (byte[])cached.Clone();
            }

            var salt = new byte[DeriveTag.Length + key.Length];
            DeriveTag.CopyTo(salt, 0);
            key.CopyTo(salt, DeriveTag.Length);

            try
            {
                using var kdf = new Rfc2898DeriveBytes(key, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256);
                var derived = kdf.GetBytes(KeySize);

                DerivedCache[cacheKey] = (byte[])derived.Clone();
                CacheOrder.Add(cacheKey);
                TrimCache();

                return derived;
            }
            finally
            {
                // salt = 固定标签 + 明文密钥，用完擦掉（先前漏了：盐里就带着密钥）
                Array.Clear(salt, 0, salt.Length);
            }
        }

        /// <summary>标记最近使用（LRU 的“新”端）。</summary>
        private static void Touch(string cacheKey)
        {
            CacheOrder.Remove(cacheKey);
            CacheOrder.Add(cacheKey);
        }

        /// <summary>超过上限时淘汰最久未用的，淘汰前先擦掉那份 AES 密钥。</summary>
        private static void TrimCache()
        {
            while (CacheOrder.Count > MaxCacheEntries)
            {
                var oldest = CacheOrder[0];
                CacheOrder.RemoveAt(0);

                if (DerivedCache.TryGetValue(oldest, out var stale))
                {
                    Array.Clear(stale, 0, stale.Length);
                    DerivedCache.Remove(oldest);
                }
            }
        }

        /// <summary>密钥的 SHA-256 摘要，用作缓存键。</summary>
        private static byte[] Sha256(byte[] input)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            var digest = sha.ComputeHash(input);

            // 摘要本身留在堆上作为缓存键的 Base64 文本，不用擦。
            // 但返回的数组是临时的，调用方用完应 Clear —— 在 DeriveKey 里用 finally 处理。
            return digest;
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
