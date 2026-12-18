using System;
using System.IO;

namespace AddressablesCrypto
{
    /// <summary>
    /// 加密文件格式（构建期与运行期共用）。
    ///
    /// 两种布局，靠魔数区分，运行期自动识别：
    ///
    /// <b>自描述（"ACR1"，默认）</b>——头部 32 字节，信息全在里面：
    ///   [0..3]   魔数 "ACR1"
    ///   [4]      算法标识（ICryptoProvider.AlgorithmId，运行期自检）
    ///   [5..8]   fileSalt（int32 LE，每文件随机，参与密钥流派生）
    ///   [9..12]  原始长度（int32 LE，用于剥离头部后还原文件）
    ///   [13..]   随机垃圾填充，补到 HeaderSize 为止
    ///   [HeaderSize..] 密文
    ///
    /// <b>紧凑（"ACR2"）</b>——头部 9 字节，只留魔数+算法标识+salt：
    ///   [0..3]   魔数 "ACR2"
    ///   [4]      算法标识
    ///   [5..8]   fileSalt（int32 LE，每文件随机）
    ///   [9..]    密文（整段，含文件头）
    ///
    /// 紧凑格式省掉了长度：长度用「总长 - 头长」，不需要写进文件。
    /// 代价是运行期不能再用长度做完整性校验，且换算法要重打全部文件。
    /// 好处是文件里**没有长度等可利用的元数据**——攻击者拿到密文，
    /// 连「原文多长、用什么算法」都要自己试。
    ///
    /// **salt 不能省**：流密码的密钥流只取决于密钥与偏移，同一密钥下
    /// 所有文件若同 salt，就都从同一个偏移开始 → 密钥流完全一样。
    /// 两份密文异或即可消掉密钥流，还原明文差异（流密码复用）。
    ///
    /// 头部保持明文（只解正文），因此解密后的字节流与原始文件完全一致。
    /// </summary>
    public static class CryptoFileFormat
    {
        /// <summary>自描述头部长度。必须 16 字节对齐。</summary>
        public const int HeaderSize = 32;

        /// <summary>紧凑格式的头部长度（魔数 4 + 算法 1 + salt 4）。</summary>
        public const int CompactHeaderSize = 9;

        private const int SaltOffset = 5;

        private const int LengthOffset = 9;

        private static readonly byte[] Magic = { (byte)'A', (byte)'C', (byte)'R', (byte)'1' };

        private static readonly byte[] CompactMagic = { (byte)'A', (byte)'C', (byte)'R', (byte)'2' };

        /// <summary>文件是否是加密格式（任一布局）。</summary>
        public static bool IsEncrypted(byte[] bytes)
        {
            if (bytes == null)
            {
                return false;
            }

            // 两种布局各自要求的最小长度不同：紧凑 9 字节、自描述 32 字节。
            // 只判 9 字节会把「只有魔数 + 半截头」的截断文件误判为加密。
            if (bytes.Length >= HeaderSize && HasMagic(bytes, Magic))
            {
                return true;
            }

            return bytes.Length >= CompactHeaderSize && HasMagic(bytes, CompactMagic);
        }

        // ── 加密 ──────────────────────────────────────────────────

        /// <summary>加密并产出带头的完整文件字节（自描述格式）。</summary>
        public static byte[] Encrypt(byte[] plain, byte[] key, ICryptoProvider provider, int fileSalt)
        {
            var total = HeaderSize + plain.Length;
            var buffer = new byte[total];

            Magic.CopyTo(buffer, 0);
            buffer[4] = provider.AlgorithmId;
            WriteInt(buffer, SaltOffset, fileSalt);
            WriteInt(buffer, LengthOffset, plain.Length);

            // 头部剩余部分填随机垃圾，避免固定长度的特征串
            var rng = new Random(fileSalt);
            for (var i = LengthOffset + 4; i < HeaderSize; i++)
            {
                buffer[i] = (byte)rng.Next(256);
            }

            Buffer.BlockCopy(plain, 0, buffer, HeaderSize, plain.Length);

            // 混合密钥含明文密钥，用完即擦
            var mixed = MixKey(key, fileSalt);
            try
            {
                provider.Transform(buffer, HeaderSize, plain.Length, HeaderSize, mixed);
            }
            finally
            {
                CryptoRuntime.Clear(mixed);
            }

            return buffer;
        }

        /// <summary>
        /// 加密为紧凑格式：没有长度，只剩魔数、算法标识与 salt。
        /// </summary>
        public static byte[] EncryptCompact(byte[] plain, byte[] key, ICryptoProvider provider)
        {
            // 每文件随机 salt：不能固定为 0，否则同密钥下所有文件
            // 密钥流完全一样（流密码复用，两份密文异或即得明文差异）
            var fileSalt = NewSalt();

            var total = CompactHeaderSize + plain.Length;
            var buffer = new byte[total];

            CompactMagic.CopyTo(buffer, 0);
            buffer[4] = provider.AlgorithmId;
            WriteInt(buffer, SaltOffset, fileSalt);
            Buffer.BlockCopy(plain, 0, buffer, CompactHeaderSize, plain.Length);

            var mixed = MixKey(key, fileSalt);
            try
            {
                provider.Transform(buffer, CompactHeaderSize, plain.Length, CompactHeaderSize, mixed);
            }
            finally
            {
                CryptoRuntime.Clear(mixed);
            }

            return buffer;
        }

        /// <summary>每文件随机 salt（加密随机源，不依赖种子，避免可预测）。</summary>
        public static int NewSalt()
        {
            var bytes = new byte[4];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }

            return ReadInt(bytes, 0);
        }

        // ── 解密 ──────────────────────────────────────────────────

        /// <summary>
        /// 就地解密（头部保持原样）。不是加密格式则原样返回。
        /// </summary>
        /// <returns>true 表示做过解密</returns>
        public static bool TryDecryptInPlace(byte[] buffer, int length, byte[] key, out ICryptoProvider provider)
        {
            return TryDecryptInPlace(buffer, length, key, null, out provider);
        }

        /// <summary>显式指定算法实现（构建期工具与测试用）。</summary>
        public static bool TryDecryptInPlace(byte[] buffer, int length, byte[] key, ICryptoProvider expected,
            out ICryptoProvider provider)
        {
            provider = null;

            if (!TryReadHeader(buffer, length, expected, out var used, out var fileSalt, out var plainLength))
            {
                return false;
            }

            provider = used;

            var headerSize = HeaderSizeOf(buffer);

            // 混合密钥含明文密钥，用完即擦
            var mixed = MixKey(key, fileSalt);
            try
            {
                provider.Transform(buffer, headerSize, plainLength, headerSize, mixed);
            }
            finally
            {
                CryptoRuntime.Clear(mixed);
            }

            return true;
        }

        /// <summary>
        /// 读出这份数据的头部长度（32 或 9）。
        /// 非加密数据返回自描述头长（调用方都应先过 TryReadHeader）。
        /// </summary>
        public static int HeaderSizeOf(byte[] buffer)
        {
            return HasMagic(buffer, CompactMagic) ? CompactHeaderSize : HeaderSize;
        }

        /// <summary>
        /// 读头部。校验魔数并解析 salt / 原始长度；算法标识不符直接抛错。
        /// </summary>
        public static bool TryReadHeader(byte[] buffer, int length, out ICryptoProvider provider,
            out int fileSalt, out int plainLength)
        {
            return TryReadHeader(buffer, length, null, out provider, out fileSalt, out plainLength);
        }

        /// <summary>显式指定算法实现，不依赖全局配置（构建期工具与测试用）。</summary>
        public static bool TryReadHeader(byte[] buffer, int length, ICryptoProvider expected,
            out ICryptoProvider provider, out int fileSalt, out int plainLength)
        {
            provider = null;
            fileSalt = 0;
            plainLength = 0;

            if (buffer == null || length < CompactHeaderSize)
            {
                return false;
            }

            var compact = HasMagic(buffer, CompactMagic);
            if (!compact && !HasMagic(buffer, Magic))
            {
                return false;
            }

            var headerSize = compact ? CompactHeaderSize : HeaderSize;
            if (length < headerSize)
            {
                return false;
            }

            provider = expected ?? CryptoSettings.Instance?.GetProvider() ?? new AesCtrCryptoProvider();
            if (provider.AlgorithmId != buffer[4])
            {
                throw new InvalidDataException(
                    $"加密算法标识不匹配（文件 {buffer[4]}，当前实现 {provider.AlgorithmId}）——构建期与运行期用了不同的 ICryptoProvider");
            }

            if (compact)
            {
                // 紧凑格式不写长度：长度就是剩余字节；salt 与自描述格式同一位置
                fileSalt = ReadInt(buffer, SaltOffset);
                plainLength = length - CompactHeaderSize;
                return plainLength > 0;
            }

            fileSalt = ReadInt(buffer, SaltOffset);
            plainLength = ReadInt(buffer, LengthOffset);

            // 长度 0 是合法的：空正文的自描述文件（32 字节头 + 0 字节正文）。
            // 只有负数或超出缓冲才非法。
            if (plainLength < 0 || HeaderSize + plainLength > length)
            {
                throw new InvalidDataException($"加密文件头长度非法: {plainLength}（实际 {length}）");
            }

            return true;
        }

        /// <summary>从流里读出固定长度的头部（供 offset 加载路径判断用）。</summary>
        public static byte[] ReadHeader(Stream stream)
        {
            var header = new byte[HeaderSize];
            var read = 0;
            while (read < HeaderSize)
            {
                var n = stream.Read(header, read, HeaderSize - read);
                if (n <= 0)
                {
                    break;
                }

                read += n;
            }

            return read == HeaderSize ? header : null;
        }

        /// <summary>
        /// 把 fileSalt 混入密钥，保证同一密钥在不同文件上的密钥流不同。
        /// </summary>
        internal static byte[] MixKey(byte[] key, int fileSalt)
        {
            var mixed = new byte[key.Length + 4];
            key.CopyTo(mixed, 0);
            WriteInt(mixed, key.Length, fileSalt);
            return mixed;
        }

        private static bool HasMagic(byte[] buffer, byte[] magic)
        {
            if (buffer == null || buffer.Length < magic.Length)
            {
                return false;
            }

            for (var i = 0; i < magic.Length; i++)
            {
                if (buffer[i] != magic[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static void WriteInt(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }

        private static int ReadInt(byte[] buffer, int offset)
        {
            return buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16) | (buffer[offset + 3] << 24);
        }
    }
}
