using System.IO;
using AddressablesCrypto;
using AddressablesCrypto.Editor;
using UnityEditor;
using UnityEngine;

namespace EditorTools
{
    /// <summary>
    /// 端到端验证「注册表密钥 + 按版本轮换」：
    /// 打包后从 games.json 读密钥，用它解密产物应能还原。
    /// </summary>
    public static class RegistryKeyE2ETest
    {
        public static void Run()
        {
            // 改主资产（CryptoSettings.Instance 是 Resources 里的副本）
            var settings = AssetDatabase.LoadAssetAtPath<CryptoSettings>(CryptoSettings.DefaultAssetPath);
            var oldUse = settings.UseRegistryKey;
            var oldRotate = settings.RotateKeyByVersion;

            try
            {
                settings.UseRegistryKey = true;
                settings.RotateKeyByVersion = true;
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssets();
                CryptoEditorMenu.SyncToResources();

                HotUpdateBuildEditor.BuildHotUpdatePackage();

                var registryPath = Path.Combine(
                    Directory.GetCurrentDirectory(), "HybridCLRData", "ServerOutput", "games.json");
                if (!File.Exists(registryPath))
                {
                    Debug.LogError("[RegKeyE2E] games.json 不存在");
                    EditorApplication.Exit(1);
                    return;
                }

                var json = File.ReadAllText(registryPath);
                var registry = JsonUtility.FromJson<Main.Games.GameRegistry>(json);
                Debug.Log($"[RegKeyE2E] cryptoKey={registry.cryptoKey} version={registry.version}");

                if (string.IsNullOrEmpty(registry.cryptoKey))
                {
                    Debug.LogError("[RegKeyE2E] 注册表未写入密钥");
                    EditorApplication.Exit(1);
                    return;
                }

                // 用注册表里的密钥解一个 DLL
                var dll = Path.Combine(Path.GetDirectoryName(registryPath), "HotUpdate.dll");
                var bytes = File.ReadAllBytes(dll);
                var key = System.Text.Encoding.UTF8.GetBytes(registry.cryptoKey);
                var body = CryptoRuntime.DecryptToBody(bytes, key, new AesCtrCryptoProvider());

                var ok = body != null && body.Length > 2 && body[0] == 'M' && body[1] == 'Z';
                Debug.Log($"[RegKeyE2E] 解密后 PE 头={(body != null && body.Length > 2 ? body[0].ToString("X") : "-")} " +
                          $"长度={body?.Length} => {(ok ? "OK" : "BAD")}");

                // 先把配置改回去再退出：EditorApplication.Exit 之后 finally 可能来不及执行。
                //
                // 注意：BuildHotUpdatePackage 内部调了 AssetDatabase.Refresh()，会重建域、
                // 把之前加载的 CryptoSettings 资产实例销毁。继续用旧的 settings 引用调
                // SetDirty 会抛 MissingReferenceException。所以这里重新 Load 一次。
                RestoreSettings(oldUse, oldRotate);

                Debug.Log(ok ? "[RegKeyE2E] PASS" : "[RegKeyE2E] FAIL");
                EditorApplication.Exit(ok ? 0 : 1);
            }
            catch (System.Exception e)
            {
                RestoreSettings(oldUse, oldRotate);
                Debug.LogError($"[RegKeyE2E] 异常: {e}");
                EditorApplication.Exit(1);
            }
        }

        /// <summary>把配置改回原值并同步到 Resources。重新加载资产（域重建后旧引用已失效）。</summary>
        private static void RestoreSettings(bool useRegistryKey, bool rotateKeyByVersion)
        {
            var settings = AssetDatabase.LoadAssetAtPath<CryptoSettings>(CryptoSettings.DefaultAssetPath);
            if (settings == null)
            {
                return;
            }

            settings.UseRegistryKey = useRegistryKey;
            settings.RotateKeyByVersion = rotateKeyByVersion;
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            CryptoEditorMenu.SyncToResources();
        }
    }
}
