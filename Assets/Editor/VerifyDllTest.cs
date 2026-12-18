using System.IO;
using UnityEditor;
using UnityEngine;

namespace EditorTools
{
    /// <summary>校验混淆+加密后的 DLL 能解密回有效 PE 并能反射出入口。</summary>
    public static class VerifyDllTest
    {
        public static void Run()
        {
            var dir = Path.GetFullPath("HybridCLRData/ServerOutput");
            var f = Path.Combine(dir, "HotUpdate.dll");

            // 与运行期一致：有注册表密钥就用它（打包可能开了轮换），否则用内嵌密钥
            var plain = DecryptLikeRuntime(f, dir);

            var fail = 0;
            if (plain == null || plain.Length < 2 || plain[0] != 'M' || plain[1] != 'Z')
            {
                Debug.LogError($"[VerifyDll] 解密后不是 PE，长度 {plain?.Length}");
                fail++;
            }

            var asm = System.Reflection.Assembly.Load(plain);
            Debug.Log($"[VerifyDll] 程序集 {asm.GetName().Name} 类型数 {asm.GetTypes().Length}");

            // 入口名按 games.json 里写的来 —— 入口类名本身也参与混淆了，
            // 清单里存的是混淆名，容器（以及这里）按混淆名反射
            var registry = JsonUtility.FromJson<Main.Games.GameRegistry>(
                File.ReadAllText(Path.Combine(dir, "games.json")));
            var entryClass = registry.games[0].entryClass;
            var entryMethod = registry.games[0].entryMethod;

            var t = asm.GetType(entryClass);
            var m = t?.GetMethod(entryMethod);
            Debug.Log($"[VerifyDll] 入口 {entryClass}::{entryMethod} 类型={t != null} 方法={m != null}");
            if (m == null) fail++;

            Debug.Log(fail == 0 ? "[VerifyDll] PASS" : $"[VerifyDll] FAIL {fail}");
            EditorApplication.Exit(fail == 0 ? 0 : 1);
        }

        /// <summary>按运行期的取钥顺序解密：注册表 cryptoKey 优先，回落内嵌 Key。</summary>
        private static byte[] DecryptLikeRuntime(string dllPath, string serverDir)
        {
            var bytes = File.ReadAllBytes(dllPath);
            var registryPath = Path.Combine(serverDir, "games.json");

            if (File.Exists(registryPath))
            {
                var registry = JsonUtility.FromJson<Main.Games.GameRegistry>(File.ReadAllText(registryPath));
                if (!string.IsNullOrEmpty(registry?.cryptoKey))
                {
                    Debug.Log("[VerifyDll] 使用注册表密钥解密");
                    return AddressablesCrypto.CryptoRuntime.DecryptToBody(
                        bytes,
                        System.Text.Encoding.UTF8.GetBytes(registry.cryptoKey),
                        new AddressablesCrypto.AesCtrCryptoProvider());
                }
            }

            Debug.Log("[VerifyDll] 使用内嵌密钥解密");
            return AddressablesCrypto.CryptoRuntime.DecryptToBody(bytes);
        }
    }
}
