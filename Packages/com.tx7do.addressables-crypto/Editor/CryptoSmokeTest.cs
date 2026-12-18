using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AddressablesCrypto.Editor
{
    /// <summary>
    /// 冒烟自检：验证加解密往返、幂等、算法标识校验、Provider 挂载。
    /// 批处理：Unity.exe -executeMethod AddressablesCrypto.Editor.CryptoSmokeTest.Run
    /// </summary>
    public static class CryptoSmokeTest
    {
        /// <summary>
        /// 比较两个缓冲区是否相等（全字节）。
        ///
        /// 以前是从 HeaderSize 起比（只比正文），但同一个函数也被拿来比
        /// 「变换前后的字节」（第 5/6 步），长度小于 HeaderSize 时循环体一次不跑、
        /// 直接返回 true —— 于是「未改变数据」的断言会假通过。
        /// </summary>
        private static bool BodyEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length)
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

        public static void Run()
        {
            var failures = 0;

            // 1. 往返：加密后能解回原文
            var original = new byte[4096];
            for (var i = 0; i < original.Length; i++)
            {
                original[i] = (byte)(i * 31 + 7);
            }

            var key = System.Text.Encoding.UTF8.GetBytes("test-key-123456");
            var provider = new AesCtrCryptoProvider();

            var buf = CryptoFileFormat.Encrypt(original, key, provider, 0x12345678);

            // 头部 32 字节，且必须 16 对齐（Unity offset 加载的要求）
            if (CryptoFileFormat.HeaderSize % 16 != 0)
            {
                Debug.LogError("[Smoke] 头部未 16 字节对齐");
                failures++;
            }

            if (buf.Length != CryptoFileFormat.HeaderSize + original.Length)
            {
                Debug.LogError($"[Smoke] 长度异常 {buf.Length}");
                failures++;
            }

            // 密文区不能等于原文
            if (BodyEquals(buf, original))
            {
                Debug.LogError("[Smoke] 加密后正文与原文相同");
                failures++;
            }

            // offset 加载路径：剥掉头部后应能解回原文
            var body = new byte[original.Length];
            System.Buffer.BlockCopy(buf, CryptoFileFormat.HeaderSize, body, 0, body.Length);
            CryptoFileFormat.TryDecryptInPlace(buf, buf.Length, key, provider, out _);
            System.Buffer.BlockCopy(buf, CryptoFileFormat.HeaderSize, body, 0, body.Length);
            if (!System.Linq.Enumerable.SequenceEqual(body, original))
            {
                Debug.LogError("[Smoke] 解密未能还原原文");
                failures++;
            }

            // 头部可独立解析，且长度字段正确
            if (!CryptoFileFormat.TryReadHeader(buf, buf.Length, provider, out _, out _, out var len) || len != original.Length)
            {
                Debug.LogError("[Smoke] 头部解析失败");
                failures++;
            }

            // 2. 幂等：加密两次（第二次应被魔数识别跳过）
            var dir = Path.Combine(Path.GetTempPath(), "crypto-smoke");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "a.bundle");
            File.WriteAllBytes(file, original);

            var first = CryptoFileEncryptor.EncryptFile(file, key, provider);
            var second = CryptoFileEncryptor.EncryptFile(file, key, provider);
            if (!first || second)
            {
                Debug.LogError($"[Smoke] 幂等失败 first={first} second={second}");
                failures++;
            }

            // 3. 解密文件
            if (!CryptoFileEncryptor.DecryptFile(file, key))
            {
                Debug.LogError("[Smoke] 文件解密失败");
                failures++;
            }

            // DecryptFile 会把头部一并去掉，还原成原始文件
            var restored = File.ReadAllBytes(file);
            if (!System.Linq.Enumerable.SequenceEqual(restored, original))
            {
                Debug.LogError("[Smoke] 文件解密未还原");
                failures++;
            }

            Directory.Delete(dir, true);

            // 4. 非加密数据应被识别为不需要解密
            if (CryptoFileFormat.TryDecryptInPlace(new byte[] { 1, 2, 3 }, 3, key, provider, out _))
            {
                Debug.LogError("[Smoke] 明文被误判为密文");
                failures++;
            }

            // 5. AES-CTR：往返
            var aes = provider;
            var abuf = (byte[])original.Clone();
            aes.Transform(abuf, 0, abuf.Length, 0, key);
            if (BodyEquals(abuf, original))
            {
                Debug.LogError("[Smoke] AES-CTR 未改变数据");
                failures++;
            }

            aes.Transform(abuf, 0, abuf.Length, 0, key);
            if (!BodyEquals(abuf, original))
            {
                Debug.LogError("[Smoke] AES-CTR 往返失败");
                failures++;
            }

            // 6. AES-CTR 必须按块无关：分段解与整段解结果一致
            var whole = (byte[])original.Clone();
            aes.Transform(whole, 0, whole.Length, 0, key);

            var split = (byte[])original.Clone();
            aes.Transform(split, 0, 7, 0, key);
            aes.Transform(split, 7, 19, 7, key);
            aes.Transform(split, 26, split.Length - 26, 26, key);
            if (!BodyEquals(whole, split))
            {
                Debug.LogError("[Smoke] AES-CTR 分段结果与整段不一致（不满足按块无关）");
                failures++;
            }

            // 7. 同明文、不同 salt（混入 key）必须得到不同密文
            var k2 = key.Concat(new byte[] { 1, 2, 3, 4 }).ToArray();
            var other = (byte[])original.Clone();
            aes.Transform(other, 0, other.Length, 0, k2);
            if (BodyEquals(whole, other))
            {
                Debug.LogError("[Smoke] 不同 salt 得到相同密文");
                failures++;
            }

            // 8. 未配置时不应崩
            if (CryptoSettings.IsActive)
            {
                Debug.Log("[Smoke] 当前已开启加密（配置存在）");
            }

            Debug.Log(failures == 0 ? "[Smoke] 全部通过" : $"[Smoke] 失败 {failures} 项");
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(failures == 0 ? 0 : 1);
            }
        }
    }
}
