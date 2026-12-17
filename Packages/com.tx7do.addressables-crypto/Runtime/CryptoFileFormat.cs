using System;
using System.IO;

namespace AddressablesCrypto
{
    /// <summary>
    /// 加密文件格式（构建期与运行期共用）。
    ///
    /// 布局：
    ///   [0..3]   魔数 "ACR1"
    ///   [4]      算法标识（ICryptoProvider.AlgorithmId，运行期自检）
    ///   [5..8]   fileSalt（int32 LE，每文件随机，参与密钥流派生）
    ///   [9..12]  原始长度（int32 LE，用于剥离头部后还原文件）
    ///   [13..]   随机垃圾填充，补到 HeaderSize 为止
    ///   [HeaderSize..] 密文
    ///
    /// 头部固定 <see cref="HeaderSize"/> 字节且 16 字节对齐，
    /// 运行时可用 AssetBundle.LoadFromFile(path, crc, HeaderSize) 直接跳过整个头部，
    /// 无需把 Bundle 读进内存再解密。
    ///
    /// 头部保持明文（只解 [HeaderSize..]），因此解密后的字节流与原始文件完全一致。
    /// </summary>
    public static class CryptoFileFormat
    {
        /// <summary>头部长度。必须 16 字节对齐 —— Unity 的 offset 加载有对齐要求。</summary>
        public const int HeaderSize = 32;

        private const int SaltOffset = 5;

        private const int LengthOffset = 9;

        private static readonly byte[] Magic = { (byte)'A', (byte)'C', (byte)'R', (byte)'1' };

        /// <summary>加密并产出带头的完整文件字节。</summary>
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
            provider.Transform(buffer, HeaderSize, plain.Length, HeaderSize, MixKey(key, fileSalt));
            return buffer;
        }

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

            provider.Transform(buffer, HeaderSize, plainLength, HeaderSize, MixKey(key, fileSalt));
            return true;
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

            if (buffer == null || length < HeaderSize)
            {
                return false;
            }

            for (var i = 0; i < Magic.Length; i++)
            {
                if (buffer[i] != Magic[i])
                {
                    return false;
                }
            }

            provider = expected ?? CryptoSettings.Instance?.GetProvider() ?? new AesCtrCryptoProvider();
            var known = provider.AlgorithmId == buffer[4];
            if (!known)
            {
                throw new InvalidDataException(
                    $"加密算法标识不匹配（文件 {buffer[4]}，当前实现 {provider.AlgorithmId}）——构建期与运行期用了不同的 ICryptoProvider");
            }

            fileSalt = ReadInt(buffer, SaltOffset);
            plainLength = ReadInt(buffer, LengthOffset);

            if (plainLength <= 0 || HeaderSize + plainLength > length)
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

        /// <summary>把 fileSalt 混入密钥，保证同一密钥在不同文件上的密钥流不同。</summary>
        internal static byte[] MixKey(byte[] key, int fileSalt)
        {
            var mixed = new byte[key.Length + 4];
            key.CopyTo(mixed, 0);
            WriteInt(mixed, key.Length, fileSalt);
            return mixed;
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
