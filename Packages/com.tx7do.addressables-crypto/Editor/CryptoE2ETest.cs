using System.IO;
using UnityEditor;
using UnityEngine;

namespace AddressablesCrypto.Editor
{
    /// <summary>端到端验证：开加密 → 构建 → 检查产物头 → 用 offset 实际加载。</summary>
    public static class CryptoE2ETest
    {
        public static void Run()
        {
            CryptoEditorMenu.CreateOrSelectSettings();
            var s = AssetDatabase.LoadAssetAtPath<CryptoSettings>(CryptoSettings.DefaultAssetPath);
            s.EnableEncryption = true;
            s.Key = "e2e-secret-key";
            EditorUtility.SetDirty(s);
            AssetDatabase.SaveAssets();
            CryptoEditorMenu.SyncToResources();

            CryptoEditorMenu.AttachProvider();

            var t = System.Type.GetType("EditorTools.AddressablesBuildEditor, Assembly-CSharp-Editor");
            t.GetMethod("BuildAddressablesCore", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                .Invoke(null, null);

            var dir = System.IO.Path.GetFullPath("ServerData/StandaloneWindows64");
            var files = System.IO.Directory.GetFiles(dir, "*.bundle");
            var ok = 0;

            foreach (var f in files)
            {
                var b = System.IO.File.ReadAllBytes(f);

                // 头部校验
                if (b.Length < CryptoFileFormat.HeaderSize || b[0] != 'A' || b[1] != 'C')
                {
                    Debug.LogError($"[E2E] 未加密: {f}");
                    continue;
                }

                // 按 Provider 的真实路径：剥头 → 解密 → LoadFromStream
                // （LoadFromFile 的 offset 只跳过字节不解密，正文是密文就解析不了）
                var body = CryptoRuntime.DecryptToBody(b);
                using var ms = new MemoryStream(body);
                var bundle = AssetBundle.LoadFromStream(ms);
                if (bundle == null)
                {
                    Debug.LogError($"[E2E] 加载失败: {Path.GetFileName(f)} len={b.Length}");
                    continue;
                }

                Debug.Log($"[E2E] 加载成功 {Path.GetFileName(f)} assets={bundle.GetAllAssetNames().Length}");
                bundle.Unload(true);
                ok++;
            }

            Debug.Log($"[E2E] bundles={files.Length} loaded={ok}");
            Debug.Log(ok > 0 && ok == files.Length ? "[E2E] PASS" : "[E2E] FAIL");
            EditorApplication.Exit(ok == files.Length ? 0 : 1);
        }
    }
}
