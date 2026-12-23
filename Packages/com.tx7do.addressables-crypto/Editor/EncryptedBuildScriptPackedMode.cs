using System.IO;
using UnityEditor;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Build.DataBuilders;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;

namespace AddressablesCrypto.Editor
{
    /// <summary>
    /// 构建后加密 Bundle 的 DataBuilder。
    ///
    /// 用法：AddressableAssetSettings → Build and Play Mode Scripts 里把本类型加进去并设为 Active，
    /// 或直接用菜单 AddressablesCrypto/构建（加密）。
    ///
    /// 为什么继承 BuildScriptPackedMode 而不是监听构建完成事件：
    /// Addressables 的构建结束时机没有稳定的公开回调，继承后能在 BuildDataImplementation
    /// 返回前完成加密，产物落盘即为密文。
    ///
    /// CRC 处理：加密改变了文件内容，catalog 里的 CRC 会失配。
    /// 因此开启加密时自动关闭 Group 的 UseAssetBundleCrc。
    /// </summary>
    [CreateAssetMenu(fileName = "EncryptedBuildScriptPackedMode.asset",
        menuName = "Addressables/Data Builders/Encrypted Build Script")]
    public class EncryptedBuildScriptPackedMode : BuildScriptPackedMode
    {
        public override string Name => "Encrypted Build Script";

        protected override TResult BuildDataImplementation<TResult>(AddressablesDataBuilderInput builderInput)
        {
            // 必须在构建前关闭 Bundle CRC，否则新分组首次打包仍会把明文 CRC 编进 Catalog
            if (ShouldEncryptBundles())
            {
                DisableBundleCrc(builderInput.AddressableSettings);
            }

            var result = base.BuildDataImplementation<TResult>(builderInput);
            if (result != null && string.IsNullOrEmpty(result.Error))
            {
                EncryptBundlesAfterBuild(builderInput.AddressableSettings);
            }

            return result;
        }

        private static bool ShouldEncryptBundles()
        {
            return CryptoSettings.IsActive
                   && (CryptoSettings.Instance == null || CryptoSettings.Instance.EncryptBundles);
        }

        private static void EncryptBundlesAfterBuild(AddressableAssetSettings settings)
        {
            // 总开关下的子开关：关了就不加密 Bundle（但 DLL 照旧）
            if (CryptoSettings.Instance != null && !CryptoSettings.Instance.EncryptBundles)
            {
                Debug.Log("[Crypto] 跳过 Bundle 加密：EncryptBundles 已关闭");
                return;
            }

            if (!CryptoFileEncryptor.TryGetBuildContext(out var key, out var provider, out var reason))
            {
                Debug.Log($"[Crypto] 跳过 Bundle 加密：{reason}");
                return;
            }

            var count = 0;
            var seen = new System.Collections.Generic.HashSet<string>();
            foreach (var group in settings.groups)
            {
                if (group == null)
                {
                    continue;
                }

                var schema = group.GetSchema<UnityEditor.AddressableAssets.Settings.GroupSchemas.BundledAssetGroupSchema>();
                if (schema == null || !schema.IncludeInBuild)
                {
                    continue;
                }

                var buildPath = schema.BuildPath.GetValue(settings);
                if (string.IsNullOrEmpty(buildPath))
                {
                    continue;
                }

                // 多个 Group 可能指向同一个 BuildPath，重复扫一次只是白费；
                // 另外加密是幂等的（已加密的会跳过），所以重复也无害，
                // 这里只做去重。
                if (!seen.Add(buildPath))
                {
                    continue;
                }

                count += CryptoFileEncryptor.EncryptDirectory(buildPath, "*.bundle", key, provider);
                count += CryptoFileEncryptor.EncryptDirectory(buildPath, "*.unity3d", key, provider);
            }

            // catalog 不加密：它由 ContentCatalogProvider 加载（不走 AssetBundleProvider），
            // 且加载逻辑涉及 hash 比对与本地缓存命中，加密后要连带改写其 hash 校验，风险高于收益。

            Debug.Log($"[Crypto] Bundle 加密完成，共 {count} 个文件");
        }

        /// <summary>加密后内容与 catalog 的 CRC 不符，必须关闭校验。</summary>
        private static void DisableBundleCrc(AddressableAssetSettings settings)
        {
            var changed = false;
            foreach (var group in settings.groups)
            {
                var schema = group?.GetSchema<UnityEditor.AddressableAssets.Settings.GroupSchemas.BundledAssetGroupSchema>();
                if (schema == null || !schema.UseAssetBundleCrc)
                {
                    continue;
                }

                schema.UseAssetBundleCrc = false;
                schema.UseAssetBundleCrcForCachedBundles = false;
                EditorUtility.SetDirty(schema);
                changed = true;
            }

            // 只有真改了才 SaveAssets：每次构建都存一次会白白触发一次资产写入
            if (changed)
            {
                AssetDatabase.SaveAssets();
            }
        }
    }
}
