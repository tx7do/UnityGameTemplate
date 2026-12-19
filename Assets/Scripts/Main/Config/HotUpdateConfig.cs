using System;
using System.Collections.Generic;
using UnityEngine;

namespace Main.Config
{
    /// <summary>远程清单（games.json）的签名校验策略。</summary>
    public enum RegistrySignaturePolicy
    {
        /// <summary>不验签（模板默认；开箱即用）。</summary>
        Off = 0,

        /// <summary>验签失败只警告，照常使用清单。</summary>
        Warn = 1,

        /// <summary>验签不通过的远程清单直接丢弃，回落到随包内置的那份。</summary>
        Enforce = 2,
    }

    /// <summary>一套服务器环境（开发 / 测试 / 正式…）。</summary>
    [Serializable]
    public class ServerEnvironment
    {
        public string name = "";
        public string url = "";

        public ServerEnvironment()
        {
        }

        public ServerEnvironment(string name, string url)
        {
            this.name = name;
            this.url = url;
        }
    }

    /// <summary>
    /// 热更部署配置（唯一来源）。
    ///
    /// 资产位于 Assets/Resources/HotUpdateConfig.asset，运行时与编辑器打包工具共同读取，
    /// 切换 CDN / 调整版本策略只改这一处，无需改代码重新编译主包：
    ///
    /// - 运行时：GameBootstrap 启动时 Load，下发给 GameUpdateManager
    /// - 编辑器：HotUpdateBuildEditor 用 minAppVersion 等生成 games.json；
    ///           AddressablesSetupEditor 用 serverBaseUrl 生成 Remote.LoadPath
    ///
    /// 每个游戏的入口/依赖/场景不在这里——它们在 Assets/HotUpdate/games.json（容器模型）。
    /// </summary>
    public class HotUpdateConfig : ScriptableObject
    {
        /// <summary>资产在 Resources 下的路径（不含扩展名）。</summary>
        public const string ResourcePath = "HotUpdateConfig";

        /// <summary>默认服务器地址（资产缺失时的兜底，与本地热更服务器配套）。</summary>
        public const string DefaultServerBaseUrl = "http://127.0.0.1:8080";

        [Header("服务器")]
        [Tooltip("热更服务器根地址（代码热更与 Addressables 资源共用）。本地测试 http://127.0.0.1:8080，上线改为正式 CDN。没有配置下面的「环境列表」时用这一个。")]
        [SerializeField] private string serverBaseUrl = DefaultServerBaseUrl;

        [Tooltip("环境列表（开发 / 测试 / 正式…）。非空时以「当前环境」为准，上面的地址被忽略。菜单 Game/切换环境… 可快速切换。")]
        [SerializeField] private List<ServerEnvironment> environments = new();

        [Tooltip("当前使用的环境名（对应环境列表里某一项的 name）。")]
        [SerializeField] private string activeEnvironment = "";

        [Tooltip("空闲超时（秒）：连接或传输过程中超过这么久没有收到新数据就判定本次失败（不是整次下载的总时限）。")]
        [SerializeField] private int requestTimeoutSeconds = 30;

        [Tooltip("单个文件下载失败后的重试次数（0 表示不重试），每次重试间隔逐次加倍。")]
        [SerializeField] private int downloadRetries = 2;

        [Header("版本门禁")]
        [Tooltip("本主包要求的最低 App 版本（如 1.2.0）。打包时写入 games.json 的 minAppVersion；低于它的旧主包会收到强制更新提示。留空表示不启用。")]
        [SerializeField] private string minAppVersion = "";

        [Tooltip("App 版本过低时，「去更新」按钮打开的地址（应用商店页面）。打包时写入服务器 games.json；留空则不显示按钮。")]
        [SerializeField] private string appUpdateUrl = "";

        [Header("停服维护")]
        [Tooltip("打开后服务器清单带上停服标记：客户端启动时显示维护提示并停在启动界面。只写进服务器那份 games.json，离线内置清单不受影响。")]
        [SerializeField] private bool maintenance;

        [Tooltip("停服时显示给玩家的说明。")]
        [SerializeField] private string maintenanceMessage = "服务器维护中，请稍后再试。";

        [Header("清单签名")]
        [Tooltip("远程清单（games.json）的签名校验策略。开启前先用菜单 Game/清单签名/生成密钥对。")]
        [SerializeField] private RegistrySignaturePolicy registrySignaturePolicy = RegistrySignaturePolicy.Off;

        [Tooltip("验签用的 RSA 公钥（XML）。由菜单 Game/清单签名/生成密钥对 自动填写；私钥不入库。")]
        [SerializeField] private string registryPublicKey = "";

        /// <summary>服务器根地址（去除尾部 /，并兜底默认值）。配置了环境列表时取当前环境。</summary>
        public string ServerBaseUrl
        {
            get
            {
                var env = ActiveEnvironment;
                var url = env != null ? env.url : serverBaseUrl;
                return string.IsNullOrWhiteSpace(url) ? DefaultServerBaseUrl : url.TrimEnd('/');
            }
        }

        /// <summary>已配置的环境列表（只读）。</summary>
        public IReadOnlyList<ServerEnvironment> Environments => environments;

        /// <summary>当前环境名（没有配置环境时为空串）。</summary>
        public string ActiveEnvironmentName => activeEnvironment ?? string.Empty;

        /// <summary>当前环境（没找到同名环境时为 null，此时用 serverBaseUrl）。</summary>
        public ServerEnvironment ActiveEnvironment => FindEnvironment(activeEnvironment);

        /// <summary>空闲超时（秒），限制在 1~300。</summary>
        public int RequestTimeoutSeconds => Mathf.Clamp(requestTimeoutSeconds, 1, 300);

        /// <summary>单文件下载的重试次数，限制在 0~5。</summary>
        public int DownloadRetries => Mathf.Clamp(downloadRetries, 0, 5);

        /// <summary>最低 App 版本要求（空表示不启用门禁）。</summary>
        public string MinAppVersion => minAppVersion ?? string.Empty;

        /// <summary>「去更新」按钮打开的地址（空表示不显示）。</summary>
        public string AppUpdateUrl => (appUpdateUrl ?? string.Empty).Trim();

        /// <summary>是否处于停服维护（只写进服务器清单）。</summary>
        public bool Maintenance => maintenance;

        /// <summary>停服时显示的说明。</summary>
        public string MaintenanceMessage =>
            string.IsNullOrWhiteSpace(maintenanceMessage) ? "服务器维护中，请稍后再试。" : maintenanceMessage;

        /// <summary>远程清单的签名校验策略。</summary>
        public RegistrySignaturePolicy SignaturePolicy => registrySignaturePolicy;

        /// <summary>验签公钥（XML）。</summary>
        public string RegistryPublicKey => (registryPublicKey ?? string.Empty).Trim();

        /// <summary>
        /// 切换到指定环境。空名字是合法输入 = 回到默认（serverBaseUrl）；
        /// 其它不存在的名字返回 false 且不做任何改动。
        /// </summary>
        public bool SelectEnvironment(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                activeEnvironment = string.Empty;
                return true;
            }

            if (FindEnvironment(name) == null)
            {
                return false;
            }

            activeEnvironment = name;
            return true;
        }

        // ── 编辑器写入（菜单 / Inspector 用；运行时只读） ────────

        /// <summary>内部测试钩子：设置空闲超时与重试次数（不落 Inspector）。</summary>
        internal void SetNetworkTuning(int timeoutSeconds, int retries)
        {
            requestTimeoutSeconds = Mathf.Clamp(timeoutSeconds, 1, 300);
            downloadRetries = Mathf.Clamp(retries, 0, 5);
        }

        /// <summary>写入验签公钥（XML）。</summary>
        public void SetRegistryPublicKey(string publicKeyXml)
        {
            registryPublicKey = publicKeyXml ?? string.Empty;
        }

        /// <summary>设置验签策略。</summary>
        public void SetSignaturePolicy(RegistrySignaturePolicy policy)
        {
            registrySignaturePolicy = policy;
        }

        /// <summary>设置停服维护开关（下次打包时写进服务器清单）。message 传 null 表示不改文案。</summary>
        public void SetMaintenance(bool enabled, string message = null)
        {
            maintenance = enabled;
            if (message != null)
            {
                maintenanceMessage = message;
            }
        }

        /// <summary>追加一套环境（同名则只更新地址）。返回 false 表示名字为空。</summary>
        public bool AddOrUpdateEnvironment(string name, string url)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            name = name.Trim();
            var existing = FindEnvironment(name);
            if (existing != null)
            {
                existing.url = url;
            }
            else
            {
                environments.Add(new ServerEnvironment(name, url));
            }

            return true;
        }

        /// <summary>删除一套环境（当前环境被删时回到使用 serverBaseUrl）。</summary>
        public bool RemoveEnvironment(string name)
        {
            var env = FindEnvironment(name);
            if (env == null)
            {
                return false;
            }

            environments.Remove(env);
            if (string.Equals(activeEnvironment, name, StringComparison.Ordinal))
            {
                activeEnvironment = string.Empty;
            }

            return true;
        }

        /// <summary>
        /// 读取配置资产；缺失时回退到代码内默认值，保证模板零配置可跑通。
        /// </summary>
        public static HotUpdateConfig Load()
        {
            var config = Resources.Load<HotUpdateConfig>(ResourcePath);
            if (config != null)
            {
                return config;
            }

            Debug.LogWarning($"[HotUpdateConfig] 未找到 Resources/{ResourcePath}.asset，使用默认配置（服务器 {DefaultServerBaseUrl}）");
            return CreateInstance<HotUpdateConfig>();
        }

        private ServerEnvironment FindEnvironment(string name)
        {
            if (environments == null || string.IsNullOrEmpty(name))
            {
                return null;
            }

            foreach (var env in environments)
            {
                if (env != null && string.Equals(env.name, name, StringComparison.Ordinal))
                {
                    return env;
                }
            }

            return null;
        }
    }
}
