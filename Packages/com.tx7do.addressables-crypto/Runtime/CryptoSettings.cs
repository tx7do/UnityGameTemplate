using UnityEngine;

namespace AddressablesCrypto
{
    /// <summary>
    /// 加密配置（ScriptableObject）。
    ///
    /// 位置约定：Assets/AddressableAssetsData/CryptoSettings.asset
    /// 该资产含真实密钥，**不进版本库**；仓库里只留 CryptoSettings.Sample.asset。
    ///
    /// 关闭时全链路纯透传，与未装插件的行为完全一致。
    /// </summary>
    public sealed class CryptoSettings : ScriptableObject
    {
        public const string DefaultAssetPath = "Assets/AddressableAssetsData/CryptoSettings.asset";

        /// <summary>运行期通过 Resources.Load 读取，必须与主资产保持一致。</summary>
        public const string RuntimeCopyPath = "Assets/Resources/CryptoSettings.asset";

        [Tooltip("总开关。关闭时 Bundle 与 DLL 都不加密，Provider 直接透传给基类。")]
        public bool EnableEncryption;

        [Tooltip("加密 Addressables 产出的 Bundle 文件（资源加密）。")]
        public bool EncryptBundles = true;

        [Tooltip("加密热更 DLL 与内置兜底 DLL（源码加密）。")]
        public bool EncryptHotUpdateDlls = true;

        [Tooltip("打包热更 DLL 时先跑 Obfuz 混淆（需另装 com.code-philosophy.obfuz）。混淆在前、加密在后。")]
        public bool ObfuscateHotUpdateDlls;

        [Tooltip("密钥（十六进制或任意字符串均可）。留空则跳过加密。")]
        public string Key = "";

        [Tooltip("算法。留空 = 内置 AES-CTR。异或仅用于兼容旧产物。")]
        public string Algorithm = "";

        // ── 运行期缓存 ────────────────────────────────────────────

        private static CryptoSettings _cached;

        private static byte[] _keyBytes;

        private static ICryptoProvider _provider;

        /// <summary>当前生效的配置；Resources 里也没有则返回 null。</summary>
        public static CryptoSettings Instance
        {
            get
            {
                if (_cached == null)
                {
                    _cached = Resources.Load<CryptoSettings>(nameof(CryptoSettings));
                }

                return _cached;
            }
        }

        /// <summary>运行期是否需要解密（关闭、无密钥、无实现时为 false）。</summary>
        public static bool IsActive =>
            Instance != null && Instance.EnableEncryption && Instance.GetKeyBytes() != null;

        public byte[] GetKeyBytes()
        {
            if (_keyBytes != null)
            {
                return _keyBytes;
            }

            if (string.IsNullOrEmpty(Key))
            {
                return null;
            }

            _keyBytes = System.Text.Encoding.UTF8.GetBytes(Key);
            return _keyBytes;
        }

        public ICryptoProvider GetProvider()
        {
            if (_provider != null)
            {
                return _provider;
            }

            if (!string.IsNullOrEmpty(Algorithm))
            {
                var type = System.Type.GetType(Algorithm);
                if (type != null && typeof(ICryptoProvider).IsAssignableFrom(type))
                {
                    _provider = (ICryptoProvider)System.Activator.CreateInstance(type);
                }
            }

            _provider ??= new AesCtrCryptoProvider();
            return _provider;
        }

        private void OnEnable()
        {
            _cached = this;
            _keyBytes = null;
            _provider = null;
        }
    }
}
