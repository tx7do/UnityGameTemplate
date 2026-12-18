namespace AddressablesCrypto
{
    /// <summary>
    /// 密钥来源。与 <see cref="ICryptoProvider"/> 对称：一个管"怎么加密"，一个管"密钥从哪来"。
    ///
    /// 客户端加密的命门从来不是算法，而是密钥放在哪。
    /// 把密钥硬编码进包 = 攻击者解包即可取走，前功尽弃。
    /// 所以密钥来源做成可插拔，按项目形态选：
    ///
    /// - <see cref="EmbeddedKeySource"/>  密钥在 CryptoSettings 里，随包发布（最简单，强度最低）
    /// - <see cref="RegistryKeySource"/>  密钥随 games.json 下发（无账号体系时的折中）
    /// - <see cref="ServerKeySource"/>    密钥由业务登录接口下发，客户端不落盘（最强）
    ///
    /// 三者可叠加：`Remote` 拿不到时回退到 `Embedded`，`Server` 拿不到时回退到 `Remote`。
    /// </summary>
    public interface IKeySource
    {
        /// <summary>来源标识，写进日志便于排查。</summary>
        string Name { get; }

        /// <summary>是否已拿到可用密钥。</summary>
        bool IsReady { get; }

        /// <summary>取密钥字节；未就绪返回 null。实现方应缓存结果，避免重复派生。</summary>
        byte[] GetKeyBytes();
    }
}
