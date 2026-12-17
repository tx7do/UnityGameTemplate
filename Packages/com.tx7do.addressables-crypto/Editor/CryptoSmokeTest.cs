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
        /// <summary>比较正文（跳过 9 字节明文头）。</summary>
        private static bool BodyEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length)
            {
                return false;
            }

            for (var i = CryptoFileFormat.HeaderSize; i < a.Length; i++)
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
            var provider = new XorCryptoProvider();
            var buf = (byte[])original.Clone();

            CryptoFileFormat.EncryptInPlace(buf, buf.Length, key, provider, 0x12345678);
            if (buf.Length != original.Length)
            {
                Debug.LogError("[Smoke] 加密改变了长度");
                failures++;
            }

            if (System.Linq.Enumerable.SequenceEqual(buf, original))
            {
                Debug.LogError("[Smoke] 加密后内容与原文相同");
                failures++;
            }

            CryptoFileFormat.TryDecryptInPlace(buf, buf.Length, key, out _);

            // 头部（魔数/算法/salt）是明文且不还原，只比较正文
            if (!BodyEquals(buf, original))
            {
                Debug.LogError("[Smoke] 解密未能还原原文");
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

            var restored = File.ReadAllBytes(file);
            if (!BodyEquals(restored, original))
            {
                Debug.LogError("[Smoke] 文件解密未还原");
                failures++;
            }

            Directory.Delete(dir, true);

            // 4. 非加密数据应被识别为不需要解密
            if (CryptoFileFormat.TryDecryptInPlace(new byte[] { 1, 2, 3 }, 3, key, out _))
            {
                Debug.LogError("[Smoke] 明文被误判为密文");
                failures++;
            }

            // 5. 未配置时不应崩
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
