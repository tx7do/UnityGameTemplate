using System.Text;
using UnityEditor;
using UnityEngine;

namespace AddressablesCrypto.Editor
{
    /// <summary>
    /// 已知明文攻击对比：异或 vs AES-CTR。
    ///
    /// 前提：两种算法都是流密码形态，已知明文 XOR 密文都能得到该处的密钥流。
    /// 所以只要攻击者知道 Bundle 头的固定字节（"UnityFS" 等公开格式），
    /// 两者都会被解出**已知明文覆盖的那一段**，这一点上没有差别。
    ///
    /// 差别在**能不能把这段密钥流延展出去**：
    ///   - 异或：密钥流 = key 循环 XOR xorshift 位置序列。xorshift 的种子
    ///     只依赖 streamOffset（见 XorCryptoProvider），所以攻击者不需要知道
    ///     密钥，光凭位置就能把密钥流延展到整个文件 —— 拿一小段已知明文
    ///     就能解出全文。
    ///   - AES-CTR：密钥流由 AES 逐块加密计数器产生。已知明文只能拿到
    ///     密钥流片段，拿不到 AES 密钥就推不出下一块。
    ///
    /// 这个测试量化「已知明文覆盖之外的字节能否被还原」。
    /// </summary>
    public static class CryptoStrengthTest
    {
        public static void Run()
        {
            var key = Encoding.UTF8.GetBytes("known-plaintext-attack-key");

            // Bundle 头的已知明文：UnityFS 之后是版本号、目标平台、压缩标志等
            // 固定结构，攻击者能拼出几十字节。这里取 64 字节 ——
            // 必须长过 key 的循环周期（27 字节），否则反推不出 keyLen。
            var known = new byte[64];
            var magic = Encoding.ASCII.GetBytes("UnityFS\0\0\0\0\x08" + "5.x.x\0\0\0\0\0\0");
            System.Buffer.BlockCopy(magic, 0, known, 0, magic.Length);

            // 攻击目标：同密钥同偏移的一段**更长**数据。
            // 异或的密钥流只是 key 循环异或一个与位置相关的常数，
            // 拿到一小段就能推出整段，因此能全解；
            // AES-CTR 的密钥流由 AES 逐块产生，超出已知部分就推不出来。
            var secret = new byte[200];
            for (var i = 0; i < secret.Length; i++) secret[i] = (byte)('A' + i % 26);

            var xor = new XorCryptoProvider();
            var aes = new AesCtrCryptoProvider();

            var xorHit = Check("异或", xor, key, known, secret);
            var aesHit = Check("AES-CTR", aes, key, known, secret);

            // 断言：异或应能还原到「已知明文之外」的部分（密钥流可延展），
            // AES-CTR 应恰好还原已知明文覆盖的那一段（推不出下一块）
            var fail = 0;

            if (xorHit <= known.Length)
            {
                Debug.LogError($"[Strength] 异或应能延展密钥流，但只还原 {xorHit} 字节");
                fail++;
            }

            if (aesHit != known.Length)
            {
                Debug.LogError($"[Strength] AES-CTR 应恰好还原已知明文 {known.Length} 字节，实际 {aesHit}");
                fail++;
            }

            Debug.Log(fail == 0
                ? $"[Strength] PASS（异或还原 {xorHit} 字节 > AES-CTR 还原 {aesHit} 字节）"
                : $"[Strength] FAIL {fail}");
            EditorApplication.Exit(fail == 0 ? 0 : 1);
        }

        /// <summary>
        /// 猜 key 的循环长度：剥掉位置序列后，剩下的 key 循环应该是周期的。
        /// </summary>
        private static int FindKeyLength(byte[] keystream, int knownLength)
        {
            for (var len = 1; len <= knownLength; len++)
            {
                var ok = true;
                for (var i = len; i < knownLength; i++)
                {
                    // 剥掉位置序列后，同位置模 len 的字节应该相同
                    var a = (byte)(keystream[i] ^ XorCryptoProvider.PositionByte(i));
                    var b = (byte)(keystream[i % len] ^ XorCryptoProvider.PositionByte(i % len));
                    if (a != b)
                    {
                        ok = false;
                        break;
                    }
                }

                if (ok)
                {
                    return len;
                }
            }

            return knownLength;
        }

        /// <summary>返回还原出的字节数。</summary>
        private static int Check(string name, ICryptoProvider p, byte[] key, byte[] known, byte[] secret)
        {
            var knownCt = (byte[])known.Clone();
            p.Transform(knownCt, 0, knownCt.Length, 0, key);

            var secretCt = (byte[])secret.Clone();
            p.Transform(secretCt, 0, secretCt.Length, 0, key);

            // 攻击者：用已知明文的密文 XOR 已知明文得到密钥流
            var keystream = new byte[known.Length];
            for (var i = 0; i < known.Length; i++)
            {
                keystream[i] = (byte)(knownCt[i] ^ known[i]);
            }

            // 已知明文覆盖的部分：直接解密
            var recovered = new byte[secret.Length];
            for (var i = 0; i < known.Length && i < secret.Length; i++)
            {
                recovered[i] = (byte)(secretCt[i] ^ keystream[i]);
            }

            // 超出部分：尝试延展密钥流
            // 异或的密钥流 = key[i % len] ^ xorshift(offset)，其中 key 循环部分
            // 可从已知段反推（已知段里同一位置模 len 的字节必相同），
            // xorshift 部分只依赖偏移、与密钥无关 —— 所以能延展。
            // AES-CTR 的密钥流由 AES 产生，没有密钥推不出下一块，这里用 0 代表「猜不到」。
            if (p.AlgorithmId == 1)
            {
                // 异或的密钥流 = key[off % keyLen] ^ (byte)(xorshift(off) >> 32)
                //
                // xorshift 部分只依赖偏移，攻击者可以自己算出来（见 XorCryptoProvider）。
                // 所以把已知段里的位置序列剥掉，剩下的就是 key 循环 —— 反推出 key 即可。
                var keyLen = FindKeyLength(keystream, known.Length);
                var keyCycle = new byte[keyLen];
                for (var i = 0; i < known.Length; i++)
                {
                    keyCycle[i % keyLen] = (byte)(keystream[i] ^ XorCryptoProvider.PositionByte(i));
                }

                for (var i = known.Length; i < secret.Length; i++)
                {
                    var stream = (byte)(keyCycle[i % keyLen] ^ XorCryptoProvider.PositionByte(i));
                    recovered[i] = (byte)(secretCt[i] ^ stream);
                }
            }

            var hit = 0;
            for (var i = 0; i < secret.Length; i++)
            {
                if (recovered[i] == secret[i]) hit++;
            }

            Debug.Log($"[Strength] {name}: 已知明文 {known.Length} 字节，目标 {secret.Length} 字节，" +
                      $"还原 {hit} 字节");
            return hit;
        }
    }
}
