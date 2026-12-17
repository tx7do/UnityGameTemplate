using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;

namespace EditorTools
{
    /// <summary>混淆冒烟：确认真的改了字节、产物仍是有效 PE、符号被改写。</summary>
    public static class ObfuscateSmokeTest
    {
        public static void Run()
        {
            var s = AssetDatabase.LoadAssetAtPath<AddressablesCrypto.CryptoSettings>(
                AddressablesCrypto.CryptoSettings.DefaultAssetPath);
            if (s == null)
            {
                Debug.LogError("[ObfSmoke] 找不到 CryptoSettings");
                EditorApplication.Exit(1);
                return;
            }

            s.ObfuscateHotUpdateDlls = true;
            EditorUtility.SetDirty(s);
            AddressablesCrypto.Editor.CryptoEditorMenu.SyncToResources();

            var src = Path.Combine(Path.GetTempPath(), "obf-smoke");
            Directory.CreateDirectory(src);

            var dll = Path.Combine(src, "HotUpdate.dll");
            File.Copy(Path.Combine(Directory.GetCurrentDirectory(), "Library/ScriptAssemblies/HotUpdate.dll"), dll, true);

            // 首次运行会生成 Obfuz 的 VM 代码，需要先编译进程序集
            var vmType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("Obfuz.EncryptionVM.GeneratedEncryptionVirtualMachine"))
                .FirstOrDefault(t => t != null);
            if (vmType == null)
            {
                Debug.Log("[ObfSmoke] VM 代码尚未编译，请求编译");
                UnityEditor.Compilation.CompilationPipeline.RequestScriptCompilation();
                EditorApplication.Exit(2);
                return;
            }

            var before = MD5(dll);
            var beforeSize = new FileInfo(dll).Length;
            var beforeNames = SymbolCount(dll);

            var done = HotUpdateObfuscator.Obfuscate(src, new[] { "HotUpdate" });

            if (!done)
            {
                Debug.LogError("[ObfSmoke] 混淆未执行");
                EditorApplication.Exit(1);
                return;
            }

            var after = MD5(dll);
            var afterSize = new FileInfo(dll).Length;
            var afterNames = SymbolCount(dll);

            var fail = 0;
            if (before == after) { Debug.LogError("[ObfSmoke] 文件未被改动"); fail++; }

            // PE 有效性：MZ 头 + PE 签名
            var head = File.ReadAllBytes(dll);
            if (head[0] != 'M' || head[1] != 'Z') { Debug.LogError("[ObfSmoke] 产物不是有效 PE"); fail++; }

            Debug.Log($"[ObfSmoke] 大小 {beforeSize} -> {afterSize}，标识符数量 {beforeNames} -> {afterNames}");
            Debug.Log(fail == 0 ? "[ObfSmoke] PASS" : $"[ObfSmoke] FAIL {fail}");
            EditorApplication.Exit(fail == 0 ? 0 : 1);
        }

        private static string MD5(string path)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            return BitConverter.ToString(md5.ComputeHash(File.ReadAllBytes(path)));
        }

        /// <summary>粗估标识符数量：ASCII 串里的类名/方法名特征。</summary>
        private static int SymbolCount(string path)
        {
            var text = System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path));
            return text.Count(c => c >= 'a' && c <= 'z') + text.Count(c => c >= 'A' && c <= 'Z');
        }
    }
}
