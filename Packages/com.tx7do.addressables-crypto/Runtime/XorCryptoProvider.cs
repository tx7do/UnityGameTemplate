using System;

namespace AddressablesCrypto
{
    /// <summary>
    /// 默认示例算法：按偏移异或。
    ///
    /// 开源模板只放这一个，够挡路人、实现简单、零依赖。
    /// 商业项目想更强，实现 ICryptoProvider 换掉即可（AES-CTR 或 C++ Native）。
    ///
    /// 强度说明：异或本身可被已知明文攻击（Unity Bundle 头有固定字节）。
    /// 缓解手段是让密钥流随偏移变化，且每个文件用独立的 fileSalt 参与派生，
    /// 使得同一密钥在不同文件、不同偏移上的密钥流完全不同。
    /// </summary>
    public sealed class XorCryptoProvider : ICryptoProvider
    {
        public byte AlgorithmId => 1;

        public void Transform(byte[] buffer, int offset, int count, long streamOffset, byte[] key)
        {
            if (count <= 0 || key == null || key.Length == 0)
            {
                return;
            }

            var keyLen = key.Length;

            for (var i = 0; i < count; i++)
            {
                var keyByte = key[(int)((streamOffset + i) % keyLen)];
                buffer[offset + i] ^= (byte)(keyByte ^ PositionByte(streamOffset + i));
            }
        }

        /// <summary>
        /// 位置序列：只依赖偏移，与密钥无关。
        ///
        /// **注意这是可公开的** —— 攻击者不需要知道密钥就能算出它。
        /// 所以异或的强度全压在「key 循环」那部分上：拿到一小段已知明文，
        /// 剥掉位置序列就能反推出 key 循环，进而解出全文。
        /// 这正是异或不如 AES-CTR 的地方（AES 的密钥流由 AES 产生，推不出下一块）。
        /// </summary>
        public static byte PositionByte(long streamOffset)
        {
            // 种子只用 streamOffset，不能掺 key.Length ——
            // 加密用的密钥（已混 salt）比解密用的长，掺长度会两边种子不一致。
            var k = unchecked((ulong)streamOffset * 0x9E3779B97F4A7C15UL + 0x9E3779B9UL);

            // 从偏移 0 累计推进：每 8 字节推进一次（与原先的逐字节循环等价）
            var steps = streamOffset / 8;
            for (long s = 0; s <= steps; s++)
            {
                k ^= k >> 12;
                k ^= k << 25;
                k ^= k >> 27;
                k *= 0x2545F4914F6CDD1DUL;
            }

            return (byte)(k >> 32);
        }
    }
}
