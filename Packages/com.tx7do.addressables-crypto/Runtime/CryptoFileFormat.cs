using System.IO;
using System.Text;

namespace AddressablesCrypto
{
    /// <summary>
    /// 加密文件格式（构建期与运行期共用，两边必须一致）。
    ///
    /// 布局：
    ///   [0..3]  魔数 "ACR1"
    ///   [4]     算法标识（ICryptoProvider.AlgorithmId，运行期自检）
    ///   [5..8]  fileSalt（int32 LE，每文件随机，参与密钥流派生）
    ///   [9..]   密文
    ///
    /// 头部固定 9 字节，长度不变 —— 文件大小不因加密改变，
    /// 因此 Addressables 的 catalog 大小校验不受影响。
    ///
    /// 解密时头部保持原样输出（只解 [9..]），
    /// 这样运行期拿到的字节流与原始文件完全一致。
    /// </summary>
    public static class CryptoFileFormat
    {
        public const int HeaderSize = 9;

        private static readonly byte[] Magic = { (byte)'A', (byte)'C', (byte)'R', (byte)'1' };

        /// <summary>就地加密 buffer（头部写入明文，[HeaderSize..] 加密）。</summary>
        public static void EncryptInPlace(byte[] buffer, int length, byte[] key, ICryptoProvider provider, int fileSalt)
        {
            Magic.CopyTo(buffer, 0);
            buffer[4] = provider.AlgorithmId;
            buffer[5] = (byte)fileSalt;
            buffer[6] = (byte)(fileSalt >> 8);
            buffer[7] = (byte)(fileSalt >> 16);
            buffer[8] = (byte)(fileSalt >> 24);

            provider.Transform(buffer, HeaderSize, length - HeaderSize, HeaderSize, MixKey(key, fileSalt));
        }

        /// <summary>
        /// 判断并解密一段字节。不是加密格式则原样返回。
        /// </summary>
        /// <returns>true 表示做过解密</returns>
        public static bool TryDecryptInPlace(byte[] buffer, int length, byte[] key, out ICryptoProvider provider)
        {
            provider = null;

            if (buffer == null || length <= HeaderSize)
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

            provider = ResolveProvider(buffer[4], out var known);
            if (!known)
            {
                throw new InvalidDataException(
                    $"加密算法标识不匹配（文件 {buffer[4]}，当前实现 {provider.AlgorithmId}）——构建期与运行期用了不同的 ICryptoProvider");
            }

            var fileSalt = buffer[5] | (buffer[6] << 8) | (buffer[7] << 16) | (buffer[8] << 24);
            provider.Transform(buffer, HeaderSize, length - HeaderSize, HeaderSize, MixKey(key, fileSalt));
            return true;
        }

        /// <summary>把 fileSalt 混入密钥，保证同一密钥在不同文件上的密钥流不同。</summary>
        private static byte[] MixKey(byte[] key, int fileSalt)
        {
            var mixed = new byte[key.Length + 4];
            key.CopyTo(mixed, 0);
            mixed[key.Length] = (byte)fileSalt;
            mixed[key.Length + 1] = (byte)(fileSalt >> 8);
            mixed[key.Length + 2] = (byte)(fileSalt >> 16);
            mixed[key.Length + 3] = (byte)(fileSalt >> 24);
            return mixed;
        }

        /// <summary>按算法标识取实现；未知标识回退到配置的实现并标记 known=false。</summary>
        private static ICryptoProvider ResolveProvider(byte algorithmId, out bool known)
        {
            var configured = CryptoSettings.Instance?.GetProvider() ?? new XorCryptoProvider();
            known = configured.AlgorithmId == algorithmId;
            return configured;
        }
    }
}
