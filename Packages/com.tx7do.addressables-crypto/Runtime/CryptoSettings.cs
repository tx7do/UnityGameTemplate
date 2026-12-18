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

        // ── 密钥来源（可组合）────────────────────────────────────

        [Tooltip("启用随注册表（games.json）下发的密钥。比硬编码强，改服务器即可换钥。")]
        public bool UseRegistryKey;

        [Tooltip("启用登录接口下发的密钥（业务侧调 ServerKeySource.SetKey 注入）。最强的一档。")]
        public bool UseServerKey;

        [Tooltip("按版本轮换密钥：实际密钥 = Hash(密钥 + 注册表 version)。一次泄露不毁全部。")]
        public bool RotateKeyByVersion;

        [Tooltip("去掉自描述头：文件里只剩 9 字节（魔数+算法+salt），不写长度。" +
                 "攻击者拿不到长度元数据，但运行期无法做长度校验，换算法要全量重打。")]
        public bool StripHeader;

        [Tooltip("开启反调试检测（检测到调试器时打日志，可选直接中断加载）。" +
                 "注意：IL2CPP 下 Debugger.IsAttached 恒为 false，只能挡住挂托管调试器的人。")]
        public bool DetectDebugger;

        [Tooltip("检测到调试器时中断加载（默认只打日志）。")]
        public bool AbortOnDebugger;

        [Tooltip("发布版静默日志：关掉加载/解密相关的 Debug.Log，" +
                 "避免日志里泄露路径、类名、密钥来源等内部结构。")]
        public bool QuietLogs;

        // ── 运行期缓存 ────────────────────────────────────────────

        private static CryptoSettings _cached;

        private static ICryptoProvider _provider;

        private static KeyChain _keyChain;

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

        /// <summary>
        /// 运行期是否需要解密（关闭、无密钥、无实现时为 false）。
        ///
        /// 注意：每次调用都会走一遍密钥来源链（可能从 Server 取密钥、读注册表），
        /// 不是零开销的。只在「真要做加解密」的入口调它，不要把它当普通 bool 字段。
        /// </summary>
        public static bool IsActive =>
            Instance != null && Instance.EnableEncryption && Instance.GetKeyBytes() != null;

        /// <summary>密钥来源链。外部可在启动早期注入 Server 密钥。</summary>
        public static KeyChain KeyChain
        {
            get
            {
                if (_keyChain == null)
                {
                    _keyChain = BuildKeyChain(Instance);
                }

                return _keyChain;
            }
        }

        /// <summary>
        /// 按配置搭出密钥来源链。
        ///
        /// 顺序固定为 Server → Registry → Embedded：越强的来源越靠前，
        /// 弱的自动兜底。三个都关掉时链为空，等价于「无密钥」。
        /// </summary>
        private static KeyChain BuildKeyChain(CryptoSettings settings)
        {
            var chain = new KeyChain();
            if (settings == null)
            {
                return chain;
            }

            if (settings.UseServerKey)
            {
                chain.Add(new ServerKeySource());
            }

            if (settings.UseRegistryKey)
            {
                var registry = new RegistryKeySource();
                AutoConfigureRegistryKey(registry);
                chain.Add(registry);
            }

            // 即使 UseRegistryKey 没开，也保留一个空的 RegistryKeySource？
            // 不需要：链的顺序是 Server → Registry → Embedded，开了才有，
            // 不开时 ApplyRegistryKey 自己会提前 return。

            // Embedded 始终垫底：Key 为空时它自然不就绪，不会干扰上层
            var embedded = new EmbeddedKeySource();
            embedded.SetKey(settings.GetEmbeddedKeyBytes());
            chain.Add(embedded);

            return chain;
        }

        /// <summary>
        /// Editor 下自动从内置 games.json 读 cryptoKey 并应用。
        ///
        /// 为什么需要：真机流程里是 GameBootstrap 拿到清单后调 ApplyRegistryKey，
        /// 但 Editor 下不走 GameBootstrap（菜单工具、测试直接调 CryptoRuntime），
        /// 没人给 RegistryKeySource 填密钥 → 链上它永远不就绪 → 回落到 Embedded。
        /// 而打包时用的是 registry key，两边就对不上（工具/测试解密解不开）。
        /// </summary>
        private static void AutoConfigureRegistryKey(RegistryKeySource registry)
        {
#if UNITY_EDITOR
            try
            {
                var path = System.IO.Path.Combine(
                    UnityEngine.Application.streamingAssetsPath, "games.json");
                if (!System.IO.File.Exists(path))
                {
                    return;
                }

                var json = System.IO.File.ReadAllText(path);
                var match = System.Text.RegularExpressions.Regex.Match(
                    json, "\"cryptoKey\"\\s*:\\s*\"([^\"]*)\"");
                if (match.Success)
                {
                    registry.Configure(match.Groups[1].Value);
                    return;
                }

                // StreamingAssets 里没有 cryptoKey 时，退而看服务器输出目录。
                //
                // 两个目录的密钥可能不同：UseRegistryKey 关着时打包会把
                // StreamingAssets 的 cryptoKey 写成空串，而服务器输出那份
                // （若之前开着过）仍带着旧 key。Editor 下的菜单工具/测试
                // 解的是服务器输出里的产物，所以这里要能拿到那份 key。
                var serverJson = System.IO.Path.Combine(
                    System.IO.Directory.GetCurrentDirectory(),
                    "HybridCLRData", "ServerOutput", "games.json");
                if (!System.IO.File.Exists(serverJson))
                {
                    return;
                }

                var serverText = System.IO.File.ReadAllText(serverJson);
                var serverMatch = System.Text.RegularExpressions.Regex.Match(
                    serverText, "\"cryptoKey\"\\s*:\\s*\"([^\"]*)\"");
                if (serverMatch.Success)
                {
                    registry.Configure(serverMatch.Groups[1].Value);
                }
            }
            catch
            {
                // Editor 下读不到就算了，自然回落到 Embedded
            }
#endif
        }

        /// <summary>
        /// 仅读 CryptoSettings.Key 本身（不含链上其它来源）。
        ///
        /// 每次返回**副本**：调用方用完可以放心 Array.Clear，
        /// 不会把内部缓存的密钥擦掉。用副本而不是共享引用，
        /// 是为了让「用完即擦」这件事在调用点能成立。
        /// </summary>
        public byte[] GetEmbeddedKeyBytes()
        {
            if (string.IsNullOrEmpty(Key))
            {
                return null;
            }

            return System.Text.Encoding.UTF8.GetBytes(Key);
        }

        /// <summary>
        /// 取当前生效的密钥：走来源链，Server 就绪则用 Server，否则回落。
        ///
        /// 返回的是**副本**。调用方在加解密完成后应立刻 Array.Clear 掉它，
        /// 别让明文密钥在托管堆上长期驻留 —— 内存 dump 一扫就能抓走。
        /// </summary>
        public byte[] GetKeyBytes()
        {
            // KeyChain 里的各来源已经返回副本，这里直接透传
            return KeyChain.GetKeyBytes();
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

        /// <summary>
        /// 注册表下发密钥后调用（由 GameBootstrap 在拿到 games.json 时触发）。
        ///
        /// registryKey 已经是最终密钥（开启轮换时构建期已把它算好写进 games.json），
        /// 这里直接用，不再派生。
        ///
        /// 两个防篡改细节：
        /// - 配置没开 UseRegistryKey 时直接忽略：别人改了 games.json 里的 cryptoKey
        ///   也不该能左右解密。
        /// - 开了 UseRegistryKey 但链里找不到 Registry 来源（配置资产在包里被换成了
        ///   旧版本/不带 UseRegistryKey 的），打一条警告：否则会静默回落到内嵌密钥
        ///   而解不开，现场只看得到「解密失败」这种没头没尾的错。
        /// </summary>
        public static void ApplyRegistryKey(string registryKey, string version = null)
        {
            var settings = Instance;
            if (settings == null || string.IsNullOrEmpty(registryKey))
            {
                return;
            }

            if (!settings.UseRegistryKey)
            {
                return;
            }

            var chain = KeyChain;
            for (var i = 0; i < chain.Count; i++)
            {
                if (chain.SourceAt(i) is RegistryKeySource registry)
                {
                    registry.Configure(registryKey);
                    return;
                }
            }

            CryptoLog.Warn("[Crypto] 已下发注册表密钥，但链里没有 RegistryKeySource，密钥不会生效");
        }

        private void OnEnable()
        {
            _cached = this;
            _provider = null;
            _keyChain = null;
        }
    }
}
