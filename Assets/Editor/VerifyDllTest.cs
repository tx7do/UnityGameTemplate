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
            var f = Path.GetFullPath("HybridCLRData/ServerOutput/HotUpdate.dll");
            var plain = AddressablesCrypto.CryptoRuntime.DecryptToBody(File.ReadAllBytes(f));

            var fail = 0;
            if (plain == null || plain.Length < 2 || plain[0] != 'M' || plain[1] != 'Z')
            {
                Debug.LogError($"[VerifyDll] 解密后不是 PE，长度 {plain?.Length}");
                fail++;
            }

            var asm = System.Reflection.Assembly.Load(plain);
            Debug.Log($"[VerifyDll] 程序集 {asm.GetName().Name} 类型数 {asm.GetTypes().Length}");

            // 入口方法必须还在（混淆会改名，但入口靠反射按全名找）
            var t = asm.GetType("HotUpdate.Game.GameMain");
            var m = t?.GetMethod("Run");
            Debug.Log($"[VerifyDll] 入口类型={t != null} 方法={m != null}");
            if (m == null) fail++;

            Debug.Log(fail == 0 ? "[VerifyDll] PASS" : $"[VerifyDll] FAIL {fail}");
            EditorApplication.Exit(fail == 0 ? 0 : 1);
        }
    }
}
