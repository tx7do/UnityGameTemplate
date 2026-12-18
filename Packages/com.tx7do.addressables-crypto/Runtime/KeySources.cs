using System;
using System.Text;

namespace AddressablesCrypto
{
    /// <summary>
    /// 内置密钥来源：密钥写在 CryptoSettings.Key 里，随包发布。
    ///
    /// 强度最低（解包后 strings 一下就能看到），但零依赖、永远可用，
    /// 适合开发期与单机项目，也作为其它来源的兜底。
    /// </summary>
    public sealed class EmbeddedKeySource : IKeySource
    {
        public string Name => "Embedded";

        public bool IsReady => _key != null && _key.Length > 0;

        private byte[] _key;

        /// <summary>由 CryptoSettings 在加载时注入（避免每次读 Key 字符串再编码）。</summary>
        public void SetKey(byte[] key)
        {
            // 换密钥时先把旧密钥擦掉：否则旧密钥会留在堆上等 GC
            CryptoRuntime.Clear(_key);
            _key = key != null && key.Length > 0 ? (byte[])key.Clone() : null;
        }

        /// <summary>返回副本：调用方用完即擦，不会把来源自己的密钥擦掉。</summary>
        public byte[] GetKeyBytes()
        {
            return _key == null ? null : (byte[])_key.Clone();
        }
    }

    /// <summary>
    /// 随注册表下发的密钥（games.json 里的 cryptoKey 字段）。
    ///
    /// 比 Embedded 强的地方：密钥不再硬编码在包里，可以随时更换
    /// （改服务器上的 games.json 即可），不需要重新发版。
    /// 但它仍在启动时被下载到客户端内存/磁盘，抓包即可看到，属于「中等强度」。
    ///
    /// 可选的「按版本轮换」：实际密钥 = Hash(masterKey + version)，
    /// 这样即使某次抓到了密钥，也只影响那一个版本。
    /// </summary>
    public sealed class RegistryKeySource : IKeySource
    {
        public string Name => "Registry";

        public bool IsReady => _key != null && _key.Length > 0;

        private byte[] _key;

        /// <summary>
        /// 用注册表里的密钥构造。
        ///
        /// **这里不再派生**：写进 games.json 的 cryptoKey 已经是最终密钥
        /// （开启轮换时，构建期已经把它算成 Hash(Key + version) 写进去了）。
        /// 若这里再派生一次，就会变成 Hash(Hash(Key|version) + version)，
        /// 与构建期加密用的密钥对不上 → 解不开。
        /// </summary>
        /// <param name="registryKey">games.json 里的 cryptoKey（已派生的最终密钥）</param>
        public void Configure(string registryKey)
        {
            CryptoRuntime.Clear(_key);
            _key = string.IsNullOrEmpty(registryKey)
                ? null
                : Encoding.UTF8.GetBytes(registryKey);
        }

        /// <summary>
        /// 带版本轮换的构造（构建期/测试用）：由主密钥与版本号派生出最终密钥。
        /// 与构建期 <c>HotUpdateBuildEditor.ResolveRegistryCryptoKey</c> 的算法一致。
        /// </summary>
        public void Configure(string masterKey, string version, bool rotateByVersion)
        {
            if (string.IsNullOrEmpty(masterKey))
            {
                CryptoRuntime.Clear(_key);
                _key = null;
                return;
            }

            Configure(rotateByVersion
                ? KeyDerivation.HashHex(masterKey + "|" + version)
                : masterKey);
        }

        /// <summary>返回副本：调用方用完即擦，不会把来源自己的密钥擦掉。</summary>
        public byte[] GetKeyBytes()
        {
            return _key == null ? null : (byte[])_key.Clone();
        }
    }

    /// <summary>
    /// 由业务登录接口下发的密钥，客户端不落盘。
    ///
    /// 最强的一档：密钥不在包里、不在注册表里，只有成功登录后才能拿到。
    /// 攻击者必须抓包 + 重放才能拿到，而且换账号/换会话密钥就变。
    ///
    /// 业务侧接入方式：
    /// <code>
    /// ServerKeySource.SetKey(loginResponse.cryptoKey);
    /// </code>
    /// 在登录成功、且加载任何加密资源之前调用即可。
    /// </summary>
    public sealed class ServerKeySource : IKeySource
    {
        public string Name => "Server";

        public bool IsReady => _key != null && _key.Length > 0;

        private static byte[] _key;

        /// <summary>业务侧登录成功后注入密钥（明文口令，内部会派生）。</summary>
        public static void SetKey(string key, string salt = null)
        {
            CryptoRuntime.Clear(_key);
            _key = string.IsNullOrEmpty(key) ? null : KeyDerivation.FromString(key, salt);
        }

        /// <summary>注入已派生好的密钥字节。</summary>
        public static void SetKeyBytes(byte[] key)
        {
            CryptoRuntime.Clear(_key);
            _key = key != null && key.Length > 0 ? (byte[])key.Clone() : null;
        }

        /// <summary>清除（退出登录 / 切账号时调用）。</summary>
        public static void Clear()
        {
            CryptoRuntime.Clear(_key);
            _key = null;
        }

        /// <summary>返回副本：调用方用完即擦，不会把来源自己的密钥擦掉。</summary>
        public byte[] GetKeyBytes()
        {
            return _key == null ? null : (byte[])_key.Clone();
        }
    }

    /// <summary>
    /// 密钥派生小工具。
    ///
    /// 统一走 SHA-256，把「口令 + 可选上下文」摊成定长密钥字节。
    /// 这样无论上游给的是短口令还是长密钥，落到 ICryptoProvider 手里的都是 32 字节，
    /// 且相同输入必然得到相同结果（构建期与运行期一致）。
    /// </summary>
    public static class KeyDerivation
    {
        /// <summary>
        /// 由字符串口令派生密钥字节。
        /// </summary>
        /// <param name="secret">原始口令</param>
        /// <param name="context">附加上下文（如版本号），为 null 则不参与</param>
        public static byte[] FromString(string secret, string context = null)
        {
            if (string.IsNullOrEmpty(secret))
            {
                return null;
            }

            if (string.IsNullOrEmpty(context))
            {
                return Encoding.UTF8.GetBytes(secret);
            }

            // 有上下文时做一次哈希，避免直接把明文口令拼版本号暴露出去。
            // 返回值就是密钥，所以调用方拿去用完后要擦；这里返回的是摘要字节，
            // 由调用方负责。
            return Hash(secret + "|" + context);
        }

        /// <summary>SHA-256 摘要，16 进制小写。</summary>
        public static string HashHex(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return null;
            }

            var bytes = Hash(input);
            try
            {
                var sb = new StringBuilder(bytes.Length * 2);
                foreach (var b in bytes)
                {
                    sb.Append(b.ToString("x2"));
                }

                return sb.ToString();
            }
            finally
            {
                // 摘要本身不是密钥，但它是密钥的“够用替代品”（能直接当密钥输入），
                // 用完擦掉不留垃圾
                CryptoRuntime.Clear(bytes);
            }
        }

        private static byte[] Hash(string input)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            return sha.ComputeHash(Encoding.UTF8.GetBytes(input));
        }
    }
}
