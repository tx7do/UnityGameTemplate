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
    /// 差别在密钥流怎么来：
    ///   - 异或：密钥流 = key 循环 XOR 位置伪随机序列，全凭口令决定。
    ///     口令一旦从别处泄露（配置、内存、另一份产物），全线崩溃。
    ///   - AES-CTR：密钥流由 AES 逐块加密计数器产生。已知明文只能拿到
    ///     密钥流片段，拿不到 AES 密钥，也就推不出口令。
    ///
    /// 这个测试只量化前者（覆盖字节数），不量化密钥恢复难度。
    /// </summary>
    public static class CryptoStrengthTest
    {
        public static void Run()
        {
            var key = Encoding.UTF8.GetBytes("known-plaintext-attack-key");
            // Bundle 头的已知明文远不止 "UnityFS"：UnityFS 之后是版本号、
            // 目标平台、压缩标志等固定结构，攻击者能拼出几十字节
            var known = Encoding.ASCII.GetBytes(
                "UnityFS\0\0\0\0\x08" + "5.x.x\0\0\0\0\0\0");

            // 攻击目标：同密钥同偏移的一段**更长**数据。
            // 异或的密钥流只是 key 循环异或一个与位置相关的常数，
            // 拿到一小段就能推出整段，因此能全解；
            // AES-CTR 的密钥流由 AES 逐块产生，超出已知部分就推不出来。
            var secret = new byte[200];
            for (var i = 0; i < secret.Length; i++) secret[i] = (byte)('A' + i % 26);

            var xor = new XorCryptoProvider();
            var aes = new AesCtrCryptoProvider();

            Check("异或", xor, key, known, secret);
            Check("AES-CTR", aes, key, known, secret);

            EditorApplication.Exit(0);
        }

        private static void Check(string name, ICryptoProvider p, byte[] key, byte[] known, byte[] secret)
        {
            var knownCt = (byte[])known.Clone();
            p.Transform(knownCt, 0, knownCt.Length, 0, key);

            var secretCt = (byte[])secret.Clone();
            p.Transform(secretCt, 0, secretCt.Length, 0, key);

            // 攻击者：用已知明文的密文 XOR 已知明文得到密钥流，再去解目标密文
            var recovered = new byte[secret.Length];
            for (var i = 0; i < secret.Length; i++)
            {
                if (i < known.Length)
                {
                    recovered[i] = (byte)(secretCt[i] ^ (byte)(knownCt[i] ^ known[i]));
                }
                else
                {
                    // 超出部分：异或的密钥流只取决于密钥与位置，可用同样的
                    // key[off % len] 规律延展；AES-CTR 的密钥流来自 AES，
                    // 没有密钥就无法延展
                    var kb = key[i % key.Length];
                    recovered[i] = (byte)(secretCt[i] ^ kb);
                }
            }

            var hit = 0;
            for (var i = 0; i < secret.Length; i++)
            {
                if (recovered[i] == secret[i]) hit++;
            }

            Debug.Log($"[Strength] {name}: 已知明文 {known.Length} 字节，目标 {secret.Length} 字节，" +
                      $"还原 {hit} 字节");
        }
    }
}
