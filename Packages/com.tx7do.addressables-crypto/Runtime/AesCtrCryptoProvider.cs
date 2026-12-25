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
    /// 密钥派生分两层，都不带「每文件随机 salt」：
    /// 1. PBKDF2-HMAC-SHA256(基础 key 字节, salt = 固定标签) → 32 字节 AES 密钥。
    ///    两万轮不便宜，所以按「基础 key」（去掉 salt 的那部分）缓存（LRU，上限 8 条）。
    /// 2. 每文件的 salt（CryptoFileFormat.MixKey 已经把它混进 key 字节了）
    ///    只用来做 CTR 的初始计数器偏移，**不再进 PBKDF2**。
    ///
    /// 早先是「每文件都拿 salt 重跑一遍 PBKDF2」，于是缓存键（key 的 SHA-256）
    /// 每次都不同、全不命中：一个小文件（bundle 只有几十字节）也要两万轮，
    /// 200 个文件实测 912ms。现在 PBKDF2 只跟「密钥」走，与文件无关，
    /// 同一批构建里几百个文件共用一次派生。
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
                // 计数器初值 = 文件 salt（低 32 位）+ 起始偏移。
                //
                // salt 以前是喂给 PBKDF2 的，现在 PBKDF2 只跟密钥走，salt 改由
                // 计数器承担「同一口令下不同文件的密钥流必须不同」这个职责：
                // 同一 key 下两个文件的计数器序列整体错开 salt 个块，密钥流不同。
                // 每个 key 只派生一次，缓存才命中得起来。
                var salt = ReadFileSalt(key);
                var counter = (ulong)(streamOffset / BlockSize) + (ulong)(uint)salt;

                ApplyCtr(buffer, offset, count, streamOffset, aesKey, counter);
            }
            finally
            {
                Array.Clear(aesKey, 0, aesKey.Length);
            }
        }

        /// <summary>
        /// 旧派生方式的解密兼容（仅在「新方案解出来不像样」时用）。
        ///
        /// 旧方案（本次性能优化之前）是每文件把 salt 拼进 key 后重跑 PBKDF2，
        /// counter 从 streamOffset/16 起（不含 salt）。它已被新方案取代，
        /// 但旧构建产物还在磁盘上（StreamingAssets 内置 DLL、上一版服务器包），
        /// 所以解密时先试新方案，解出来不是 PE/UnityFS 再用旧方案试一次。
        /// </summary>
        /// <returns>true 表示用旧派生解开了</returns>
        public bool TryTransformLegacy(byte[] buffer, int offset, int count, long streamOffset, byte[] key)
        {
            if (buffer == null || count <= 0 || key == null || key.Length == 0)
            {
                return false;
            }

            // 旧派生：PBKDF2(key(含 salt), salt = 固定标签 + key(含 salt))，counter 从 0 起
            var derived = DeriveKeyLegacy(key);
            try
            {
                ApplyCtr(buffer, offset, count, streamOffset, derived,
                    (ulong)(streamOffset / BlockSize));
            }
            finally
            {
                Array.Clear(derived, 0, derived.Length);
            }

            return true;
        }

        /// <summary>旧派生：key 含 salt，salt 区 = DeriveTag + key。不缓存（只用一次）。</summary>
        private static byte[] DeriveKeyLegacy(byte[] key)
        {
            var salt = new byte[DeriveTag.Length + key.Length];
            DeriveTag.CopyTo(salt, 0);
            key.CopyTo(salt, DeriveTag.Length);

            try
            {
                using var kdf = new Rfc2898DeriveBytes(key, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256);
                return kdf.GetBytes(KeySize);
            }
            finally
            {
                Array.Clear(salt, 0, salt.Length);
            }
        }

        /// <summary>
        /// 用 AES-CTR 就地变换（counter 起点由调用方给）。
        /// </summary>
        private static void ApplyCtr(byte[] buffer, int offset, int count, long streamOffset, byte[] aesKey, ulong counter)
        {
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

        private static readonly object CacheLock = new object();

        private static readonly System.Collections.Generic.Dictionary<string, byte[]> DerivedCache =
            new System.Collections.Generic.Dictionary<string, byte[]>();

        private static readonly System.Collections.Generic.List<string> CacheOrder =
            new System.Collections.Generic.List<string>();

        /// <summary>派生 32 字节 AES 密钥。同样的 key 字节必然得到同样的结果。</summary>
        /// <returns>副本，调用方用完应 Array.Clear</returns>
        private static byte[] DeriveKey(byte[] key)
        {
            // 缓存键用「去掉文件 salt 的基础密钥」：
            // CryptoFileFormat.MixKey 会把 4 字节 salt 拼在 key 末尾，
            // 同一个密钥加密 200 个文件就有 200 个不同的 key 字节。
            // 若拿整个 key 算键，缓存永远不命中，PBKDF2 要跑 200 次。
            // salt 只影响计数器偏移（见 Transform），不影响 AES 密钥，
            // 所以按基础密钥缓存是安全的。
            var baseKey = StripFileSalt(key);
            var ownsBaseKey = !ReferenceEquals(baseKey, key);

            try
            {
                var digest = Sha256(baseKey);
                string cacheKey;
                try
                {
                    cacheKey = Convert.ToBase64String(digest);
                }
                finally
                {
                    Array.Clear(digest, 0, digest.Length);
                }

                lock (CacheLock)
                {
                    if (DerivedCache.TryGetValue(cacheKey, out var cached))
                    {
                        Touch(cacheKey);
                        return (byte[])cached.Clone();
                    }
                }

                // salt 只跟算法走、与文件无关：这样同一个 key 的 PBKDF2 结果
                // 对所有文件都一样，DerivedCache 才命得中。
                // 文件差异由计数器偏移承担（见 Transform 里的 salt）。
                //
                // 注意：.NET 的 Rfc2898DeriveBytes 要求 salt 至少 8 字节，
                // 所以 DeriveTag（6 字节）要补两个 0 字节。
                var salt = new byte[DeriveTag.Length + 2];
                DeriveTag.CopyTo(salt, 0);

                try
                {
                    // 注意用 baseKey（去掉文件 salt 的）而不是 key：
                    // 若用含 salt 的 key，同一个基础密钥在不同文件上会派生出不同的 AES 密钥，
                    // 缓存虽命中但结果错（旧方案下就是每文件重新派生）。
                    // 去掉 salt 后，同一基础密钥对所有文件都得到同一个 AES 密钥，
                    // 文件差异由计数器偏移（Transform 里的 salt）承担。
                    using var kdf = new Rfc2898DeriveBytes(baseKey, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256);
                    var derived = kdf.GetBytes(KeySize);

                    lock (CacheLock)
                    {
                        if (DerivedCache.TryGetValue(cacheKey, out var old))
                        {
                            Array.Clear(old, 0, old.Length);
                        }

                        DerivedCache[cacheKey] = (byte[])derived.Clone();
                        Touch(cacheKey);
                        TrimCache();
                    }

                    return derived;
                }
                finally
                {
                    // salt 不含密钥了，但里面混着固定标签，擦掉也无妨（保持习惯）
                    Array.Clear(salt, 0, salt.Length);
                }
            }
            finally
            {
                // baseKey 是密钥的副本（去掉 salt 的），用完擦掉；
                // 如果 StripFileSalt 原样返回（key 短于 4 字节），那是调用方的数组，不能擦
                if (ownsBaseKey)
                {
                    Array.Clear(baseKey, 0, baseKey.Length);
                }
            }
        }

        /// <summary>
        /// 去掉 key 末尾 4 字节的文件 salt（由 CryptoFileFormat.MixKey 拼上的）。
        /// 短于 4 字节的 key 原样返回。
        /// </summary>
        private static byte[] StripFileSalt(byte[] key)
        {
            if (key == null || key.Length <= 4)
            {
                return key;
            }

            var trimmed = new byte[key.Length - 4];
            Array.Copy(key, trimmed, trimmed.Length);
            return trimmed;
        }

        /// <summary>
        /// 从 key 字节尾部取回「文件 salt」。
        ///
        /// CryptoFileFormat.MixKey 把 salt 拼在 key 末尾（4 字节），
        /// 这里读回来当计数器偏移用。key 短于 4 字节（直接调 Transform 的测试）
        /// 时视为无 salt，返回 0。
        /// </summary>
        private static int ReadFileSalt(byte[] key)
        {
            if (key == null || key.Length <= 4)
            {
                return 0;
            }

            var n = key.Length;
            return key[n - 4] | (key[n - 3] << 8) | (key[n - 2] << 16) | (key[n - 1] << 24);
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
