using System.Linq;
using UnityEngine;

namespace AddressablesCrypto.Editor
{
    /// <summary>
    /// 密钥来源与格式变体的验证。
    ///
    /// 重点验证「可组合」：来源链按优先级回落，以及紧凑格式能正确解回原文。
    /// </summary>
    public static class KeySourceTest
    {
        public static void Run()
        {
            var failures = 0;

            // ── 1. 来源链优先级：Server 胜出 ──────────────────────
            {
                var chain = new KeyChain()
                    .Add(new ServerKeySource())
                    .Add(new RegistryKeySource())
                    .Add(new EmbeddedKeySource());

                ServerKeySource.SetKey("server-secret");

                var registry = chain.SourceAt(1) as RegistryKeySource;
                registry?.Configure("registry-secret", "v1", false);

                var key = chain.GetKeyBytes();
                if (key == null || chain.Active is not ServerKeySource)
                {
                    Debug.LogError("[KeySrc] Server 就绪时应优先命中 Server");
                    failures++;
                }

                ServerKeySource.Clear();

                // Server 清掉后应回落到 Registry
                key = chain.GetKeyBytes();
                if (key == null || chain.Active is not RegistryKeySource)
                {
                    Debug.LogError("[KeySrc] Server 清空后应回落到 Registry");
                    failures++;
                }

                Debug.Log("[KeySrc] 来源链优先级 OK");
            }

            // ── 2. 轮换：版本不同则密钥不同 ────────────────────────
            {
                var a = new RegistryKeySource();
                var b = new RegistryKeySource();
                a.Configure("master", "v1", true);
                b.Configure("master", "v2", true);

                if (a.GetKeyBytes().SequenceEqual(b.GetKeyBytes()))
                {
                    Debug.LogError("[KeySrc] 不同版本应派生出不同密钥");
                    failures++;
                }

                var a2 = new RegistryKeySource();
                a2.Configure("master", "v1", true);
                if (!a.GetKeyBytes().SequenceEqual(a2.GetKeyBytes()))
                {
                    Debug.LogError("[KeySrc] 同版本应派生出相同密钥（否则构建期与运行期对不上）");
                    failures++;
                }

                // 关闭轮换时与版本无关
                var c = new RegistryKeySource();
                var d = new RegistryKeySource();
                c.Configure("master", "v1", false);
                d.Configure("master", "v2", false);
                if (!c.GetKeyBytes().SequenceEqual(d.GetKeyBytes()))
                {
                    Debug.LogError("[KeySrc] 关闭轮换时密钥不应随版本变化");
                    failures++;
                }

                // 构建期写进 games.json 的 cryptoKey（已派生）→ 运行期 Configure 直接用它，
                // 不能再派生一次（否则变成 Hash(Hash(Key|version)|version)，解不开）
                var written = KeyDerivation.HashHex("master" + "|" + "v1");
                var runtime = new RegistryKeySource();
                runtime.Configure(written);

                var expect = System.Text.Encoding.UTF8.GetBytes(written);
                if (!runtime.GetKeyBytes().SequenceEqual(expect))
                {
                    Debug.LogError("[KeySrc] 运行期对注册表密钥二次派生（构建期与运行期对不上）");
                    failures++;
                }

                Debug.Log("[KeySrc] 密钥轮换 OK");
            }

            // ── 3. 紧凑格式：往返 + 无元数据 ───────────────────────
            {
                var plain = new byte[4096];
                for (var i = 0; i < plain.Length; i++)
                {
                    plain[i] = (byte)(i * 13 + 5);
                }

                var key = System.Text.Encoding.UTF8.GetBytes("compact-key");
                var provider = new AesCtrCryptoProvider();

                var packed = CryptoFileFormat.EncryptCompact(plain, key, provider);

                if (packed.Length != CryptoFileFormat.CompactHeaderSize + plain.Length)
                {
                    Debug.LogError($"[KeySrc] 紧凑格式长度异常 {packed.Length}");
                    failures++;
                }

                // 紧凑头 9 字节（魔数 4 + 算法 1 + salt 4），不应包含长度字段
                if (CryptoFileFormat.HeaderSizeOf(packed) != CryptoFileFormat.CompactHeaderSize)
                {
                    Debug.LogError("[KeySrc] 紧凑格式头部长度识别错误");
                    failures++;
                }

                var body = CryptoRuntime.DecryptToBody(packed, key, provider);
                if (!body.SequenceEqual(plain))
                {
                    Debug.LogError("[KeySrc] 紧凑格式解密未能还原原文");
                    failures++;
                }

                // 同一明文同密钥两次加密必须得到不同密文（salt 每文件随机）——
                // 否则同密钥下所有文件密钥流完全一样（流密码复用，异或两份密文即得明文差异）
                var packed2 = CryptoFileFormat.EncryptCompact(plain, key, provider);
                if (packed2.SequenceEqual(packed))
                {
                    Debug.LogError("[KeySrc] 紧凑格式两次加密结果相同（salt 没随机）");
                    failures++;
                }

                Debug.Log($"[KeySrc] 紧凑格式 OK（{packed.Length} 字节，头仅 {CryptoFileFormat.CompactHeaderSize} 字节，salt 随机）");
            }

            // ── 4. 两种格式共存：自描述格式仍可正常解析 ───────────
            {
                var plain = new byte[1024];
                for (var i = 0; i < plain.Length; i++)
                {
                    plain[i] = (byte)(i * 7);
                }

                var key = System.Text.Encoding.UTF8.GetBytes("mixed-key");
                var provider = new AesCtrCryptoProvider();
                var packed = CryptoFileFormat.Encrypt(plain, key, provider, 0x55AA);

                if (CryptoFileFormat.HeaderSizeOf(packed) != CryptoFileFormat.HeaderSize)
                {
                    Debug.LogError("[KeySrc] 自描述格式被误判为紧凑格式");
                    failures++;
                }

                var body = CryptoRuntime.DecryptToBody(packed, key, provider);
                if (!body.SequenceEqual(plain))
                {
                    Debug.LogError("[KeySrc] 自描述格式解密失败（与紧凑格式共存时）");
                    failures++;
                }

                Debug.Log("[KeySrc] 双格式共存 OK");
            }

            Debug.Log(failures == 0 ? "[KeySrc] PASS" : $"[KeySrc] FAIL {failures}");
        }
    }
}
