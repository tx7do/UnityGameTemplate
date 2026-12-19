using System;
using System.IO;
using System.Security.Cryptography;
using Common.Utilities;
using Main.Config;
using Main.Games;
using UnityEditor;
using UnityEngine;

namespace EditorTools
{
    /// <summary>
    /// 清单签名的编辑器侧：生成密钥对、打包时给两份 games.json 签名。
    ///
    /// - 私钥：HybridCLRData/Signing/registry-signing-key.xml（HybridCLRData 整个目录已 gitignore，私钥不入库）
    /// - 公钥：写在 HotUpdateConfig 资产里，随主包发布
    /// - 只要私钥存在，每次打包就自动给清单签名；要不要强制验签由
    ///   HotUpdateConfig 的「清单签名 → 策略」决定（Off / Warn / Enforce）
    ///
    /// 注意：重新生成密钥对等于换了一把锁——已安装的客户端里是旧公钥，
    /// 在 Enforce 策略下会拒收新清单。换钥前先想清楚老版本怎么办。
    /// </summary>
    public static class HotUpdateSigning
    {
        /// <summary>私钥文件（不入库）。</summary>
        public static string PrivateKeyPath =>
            Path.Combine(Directory.GetCurrentDirectory(), "HybridCLRData", "Signing", "registry-signing-key.xml");

        /// <summary>是否已经生成过密钥对。</summary>
        public static bool HasPrivateKey => File.Exists(PrivateKeyPath);

        [MenuItem("Game/清单签名/生成密钥对", priority = 51)]
        public static void GenerateSigningKey()
        {
            if (HasPrivateKey
                && !EditorUtility.DisplayDialog("密钥已存在",
                    "重新生成密钥对后，已安装的客户端（内嵌旧公钥）在 Enforce 策略下会拒绝新清单。\n\n确定要重新生成吗？",
                    "重新生成", "取消"))
            {
                return;
            }

            using (var rsa = RSA.Create(2048))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PrivateKeyPath));
                AtomicFile.WriteAllText(PrivateKeyPath, rsa.ToXmlString(true));

                var config = LoadOrCreateConfigAsset();
                config.SetRegistryPublicKey(rsa.ToXmlString(false));
                EditorUtility.SetDirty(config);
                AssetDatabase.SaveAssets();
            }

            Debug.Log($"[HotUpdateSigning] 已生成 2048 位 RSA 密钥对\n私钥（不入库）: {PrivateKeyPath}\n公钥: 已写入 {AssetDatabase.GetAssetPath(LoadOrCreateConfigAsset())}\n" +
                      "接下来把 HotUpdateConfig 的「清单签名 → 策略」设为 Warn 或 Enforce，并重打主包让公钥生效。");
        }

        [MenuItem("Game/清单签名/删除密钥对", priority = 52)]
        public static void DeleteSigningKey()
        {
            if (!HasPrivateKey)
            {
                EditorUtility.DisplayDialog("清单签名", "没有私钥，无需删除。", "OK");
                return;
            }

            if (!EditorUtility.DisplayDialog("删除密钥对",
                    "删除后不再对新清单签名；Enforce 策略的客户端会拒收没有签名的新清单。\n\n确定删除私钥？\n" + PrivateKeyPath,
                    "删除", "取消"))
            {
                return;
            }

            File.Delete(PrivateKeyPath);
            Debug.Log("[HotUpdateSigning] 已删除私钥");
        }

        /// <summary>
        /// 给 StreamingAssets 与 ServerOutput 里的 games.json 签名。没生成过密钥就跳过；
        /// 策略是 Enforce 却没有私钥时直接报错——那样打出来的清单会被自己的客户端拒收。
        /// </summary>
        internal static void SignPublishedRegistries()
        {
            var policy = HotUpdateConfig.Load().SignaturePolicy;
            var key = LoadPrivateKey();
            if (key == null)
            {
                if (policy == RegistrySignaturePolicy.Enforce)
                {
                    throw new InvalidDataException(
                        "验签策略是 Enforce，但没有找到签名私钥。请先执行菜单 Game/清单签名/生成密钥对，" +
                        "否则打出来的清单会被客户端拒收。");
                }

                return;
            }

            SignRegistryIn(HotUpdateBuildEditor.StreamingDir);
            SignRegistryIn(HotUpdateBuildEditor.ServerOutputDir);
        }

        /// <summary>签名某个目录里的 games.json（没有文件则跳过）。返回是否签了。</summary>
        internal static bool SignRegistryIn(string dir, RSAParameters privateKey)
        {
            var jsonPath = Path.Combine(dir, "games.json");
            if (!File.Exists(jsonPath))
            {
                return false;
            }

            var registry = JsonUtility.FromJson<GameRegistry>(File.ReadAllText(jsonPath));
            if (registry?.games == null)
            {
                return false;
            }

            registry.signature = RegistrySignature.Sign(registry, privateKey);
            AtomicFile.WriteAllText(jsonPath, JsonUtility.ToJson(registry, true));
            return true;
        }

        private static void SignRegistryIn(string dir)
        {
            var key = LoadPrivateKey();
            if (key == null)
            {
                return;
            }

            var count = SignRegistryIn(dir, key.Value) ? 1 : 0;
            Debug.Log($"[HotUpdateSigning] 已签名清单: {dir}{(count == 0 ? "（没有 games.json，跳过）" : string.Empty)}");
        }

        /// <summary>读私钥；没有或读不出来返回 null。</summary>
        internal static RSAParameters? LoadPrivateKey()
        {
            if (!File.Exists(PrivateKeyPath))
            {
                return null;
            }

            try
            {
                using var rsa = RSA.Create();
                rsa.FromXmlString(File.ReadAllText(PrivateKeyPath));
                return rsa.ExportParameters(true);
            }
            catch (Exception e)
            {
                Debug.LogError($"[HotUpdateSigning] 私钥读取失败（{e.Message}），请重新生成密钥对");
                return null;
            }
        }

        private static HotUpdateConfig LoadOrCreateConfigAsset()
        {
            var path = $"Assets/Resources/{HotUpdateConfig.ResourcePath}.asset";
            var config = AssetDatabase.LoadAssetAtPath<HotUpdateConfig>(path);
            if (config != null)
            {
                return config;
            }

            if (!Directory.Exists("Assets/Resources"))
            {
                Directory.CreateDirectory("Assets/Resources");
            }

            config = ScriptableObject.CreateInstance<HotUpdateConfig>();
            AssetDatabase.CreateAsset(config, path);
            return config;
        }
    }
}
