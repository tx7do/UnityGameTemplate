using System.IO;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;
using UnityEngine.ResourceManagement.Util;

namespace AddressablesCrypto.Editor
{
    /// <summary>
    /// 插件的一键配置菜单与设置面板。
    /// </summary>
    public static class CryptoEditorMenu
    {
        private const string MenuRoot = "AddressablesCrypto/";

        private const string RuntimeAssembly = "AddressablesCrypto.Runtime";

        // ── 配置 ──────────────────────────────────────────────────

        [MenuItem(MenuRoot + "1. 创建/选中 CryptoSettings", priority = 1)]
        public static void CreateOrSelectSettings()
        {
            var existing = AssetDatabase.LoadAssetAtPath<CryptoSettings>(CryptoSettings.DefaultAssetPath);
            if (existing != null)
            {
                Selection.activeObject = existing;
                return;
            }

            var dir = Path.GetDirectoryName(CryptoSettings.DefaultAssetPath);
            if (!string.IsNullOrEmpty(dir) && !AssetDatabase.IsValidFolder(dir))
            {
                Directory.CreateDirectory(dir);
                AssetDatabase.Refresh();
            }

            var asset = ScriptableObject.CreateInstance<CryptoSettings>();
            AssetDatabase.CreateAsset(asset, CryptoSettings.DefaultAssetPath);

            // 打进包内供运行期 Resources.Load
            var resourcesDir = "Assets/Resources";
            if (!AssetDatabase.IsValidFolder(resourcesDir))
            {
                AssetDatabase.CreateFolder("Assets", "Resources");
            }

            AssetDatabase.DeleteAsset(CryptoSettings.RuntimeCopyPath);
            AssetDatabase.CopyAsset(CryptoSettings.DefaultAssetPath, CryptoSettings.RuntimeCopyPath);

            AssetDatabase.SaveAssets();
            Selection.activeObject = asset;
            Debug.Log($"[Crypto] 已创建配置：{CryptoSettings.DefaultAssetPath}（同步到 {CryptoSettings.RuntimeCopyPath}）");
        }

        /// <summary>
        /// 把主资产同步到 Resources 副本。
        /// 运行期靠 Resources.Load 取配置，不同步的话改了设置也不生效。
        /// </summary>
        [MenuItem(MenuRoot + "同步配置到 Resources", priority = 2)]
        public static void SyncToResources()
        {
            if (!AssetDatabase.LoadAssetAtPath<CryptoSettings>(CryptoSettings.DefaultAssetPath))
            {
                Debug.LogWarning("[Crypto] 尚无 CryptoSettings，先执行菜单 1");
                return;
            }

            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            {
                AssetDatabase.CreateFolder("Assets", "Resources");
            }

            AssetDatabase.DeleteAsset(CryptoSettings.RuntimeCopyPath);
            AssetDatabase.CopyAsset(CryptoSettings.DefaultAssetPath, CryptoSettings.RuntimeCopyPath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Crypto] 已同步配置到 {CryptoSettings.RuntimeCopyPath}");
        }

        // ── 挂载 / 卸载 ───────────────────────────────────────────

        [MenuItem(MenuRoot + "2. 挂载加密 Provider", priority = 10)]
        public static void AttachProvider()
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
            {
                Debug.LogError("[Crypto] Addressables 未初始化");
                return;
            }

            // 2.x 里 AssetBundle Provider 是全局设置，不在每个 Group 上
            settings.AssetBundleProviderType = new SerializedType
            {
                Value = typeof(EncryptedAssetBundleProvider),
            };

            DisableBundleCrc(settings);
            EnsureEncryptedBuilder(settings);

            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            Debug.Log("[Crypto] 已挂载加密 Provider，并关闭 CRC 校验");
        }

        [MenuItem(MenuRoot + "3. 卸载（还原为原生 Provider）", priority = 11)]
        public static void DetachProvider()
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
            {
                return;
            }

            settings.AssetBundleProviderType = new SerializedType
            {
                Value = typeof(UnityEngine.ResourceManagement.ResourceProviders.AssetBundleProvider),
            };

            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            Debug.Log("[Crypto] 已还原为原生 Provider");
        }

        /// <summary>
        /// 把加密构建脚本加进 DataBuilders 并设为 Active。
        /// 不加这一步，构建走的还是默认 Packed Mode，产物不会加密。
        /// </summary>
        internal static void EnsureEncryptedBuilder(AddressableAssetSettings settings)
        {
            foreach (var builder in settings.DataBuilders)
            {
                if (builder is EncryptedBuildScriptPackedMode)
                {
                    settings.ActivePlayerDataBuilderIndex = settings.DataBuilders.IndexOf(builder);
                    return;
                }
            }

            var asset = ScriptableObject.CreateInstance<EncryptedBuildScriptPackedMode>();
            const string path = "Assets/AddressableAssetsData/DataBuilders/EncryptedBuildScriptPackedMode.asset";

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !AssetDatabase.IsValidFolder(dir))
            {
                Directory.CreateDirectory(dir);
                AssetDatabase.Refresh();
            }

            AssetDatabase.CreateAsset(asset, path);
            settings.AddDataBuilder(asset);
            settings.ActivePlayerDataBuilderIndex = settings.DataBuilders.Count - 1;
            AssetDatabase.SaveAssets();
            Debug.Log($"[Crypto] 已添加并激活加密构建脚本: {path}");
        }

        [MenuItem(MenuRoot + "4. 启用加密构建脚本", priority = 12)]
        public static void EnableEncryptedBuilder()
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
            {
                Debug.LogError("[Crypto] Addressables 未初始化");
                return;
            }

            EnsureEncryptedBuilder(settings);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
        }

        /// <summary>加密后内容与 catalog 的 CRC 不符，必须关闭校验。</summary>
        private static void DisableBundleCrc(AddressableAssetSettings settings)
        {
            foreach (var group in settings.groups)
            {
                var schema = group?.GetSchema<BundledAssetGroupSchema>();
                if (schema == null)
                {
                    continue;
                }

                schema.UseAssetBundleCrc = false;
                schema.UseAssetBundleCrcForCachedBundles = false;
                EditorUtility.SetDirty(schema);
            }
        }

        // ── 手动加解密 ────────────────────────────────────────────

        [MenuItem(MenuRoot + "工具/加密 StreamingAssets 热更 DLL", priority = 30)]
        public static void EncryptStreamingDlls()
        {
            if (!CryptoFileEncryptor.TryGetBuildContext(out var key, out var provider, out var reason))
            {
                Debug.LogWarning($"[Crypto] 跳过：{reason}");
                return;
            }

            var dir = Path.Combine(Directory.GetCurrentDirectory(), "Assets", "StreamingAssets");
            if (!Directory.Exists(dir))
            {
                Debug.LogWarning("[Crypto] 跳过：StreamingAssets 目录不存在");
                return;
            }

            // 仅加密顶层热更 DLL，绝不递归加密 AOT/ 目录下的 HybridCLR 元数据 DLL
            var count = 0;
            foreach (var file in Directory.GetFiles(dir, "*.dll", SearchOption.TopDirectoryOnly))
            {
                if (CryptoFileEncryptor.EncryptFile(file, key, provider))
                {
                    count++;
                }
            }

            Debug.Log($"[Crypto] 已加密 {count} 个顶层热更 DLL（已跳过 AOT/ 目录）");
        }

        [MenuItem(MenuRoot + "工具/解密（还原明文，调试用）", priority = 31)]
        public static void DecryptAll()
        {
            if (!CryptoFileEncryptor.TryGetBuildContext(out var key, out _, out var reason))
            {
                Debug.LogWarning($"[Crypto] 跳过：{reason}");
                return;
            }

            var root = Path.Combine(Directory.GetCurrentDirectory(), "ServerData");
            var count = DecryptDirectory(root, key);
            count += DecryptDirectory(Path.Combine(Directory.GetCurrentDirectory(), "Assets", "StreamingAssets"), key);
            Debug.Log($"[Crypto] 已解密 {count} 个文件");
        }

        /// <summary>
        /// 只解密加密过的文件（否则会把 catalog / json / 明文资源也重写一遍）。
        /// 遍历整个目录是为了把 ServerData 下的 bundle、unity3d、dll 都扫到，
        /// 所以这里不按扩展名白名单，而是先判魔数再决定要不要动。
        /// </summary>
        private static int DecryptDirectory(string dir, byte[] key)
        {
            if (!Directory.Exists(dir))
            {
                return 0;
            }

            var count = 0;
            foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (CryptoFileEncryptor.DecryptFile(file, key))
                {
                    count++;
                }
            }

            return count;
        }

        // ── 资产面板 ──────────────────────────────────────────────

        [MenuItem(MenuRoot + "打开设置面板", priority = 0)]
        public static void OpenWindow()
        {
            EditorWindow.GetWindow<CryptoSettingsWindow>("Addressables Crypto");
        }
    }
}
