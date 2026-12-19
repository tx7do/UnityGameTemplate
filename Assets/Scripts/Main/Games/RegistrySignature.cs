using System;
using System.Security.Cryptography;
using System.Text;

namespace Main.Games
{
    /// <summary>
    /// 清单签名：对 games.json 里影响客户端行为的全部字段做 RSA-SHA256 签名。
    ///
    /// 为什么需要：games.json 里的 MD5 只防传输损坏，不防篡改——能改清单的人把 MD5 一起改掉
    /// 就行。签名把清单和「只有你有的私钥」绑在一起：客户端内置公钥，验签通过才认这份清单。
    ///
    /// 构建期：<see cref="BuildPayload"/> → <see cref="Sign"/>，签名写进 <see cref="GameRegistry.signature"/>。
    /// 运行期：<see cref="Verify"/>；策略由 HotUpdateConfig.RegistrySignaturePolicy 决定。
    /// 私钥放 HybridCLRData/Signing/（不入库），公钥写在 HotUpdateConfig 资产里随主包发布。
    /// </summary>
    public static class RegistrySignature
    {
        /// <summary>验签结果。</summary>
        public enum Result
        {
            /// <summary>客户端没有配置公钥。</summary>
            NoPublicKey,

            /// <summary>清单没有带签名。</summary>
            NoSignature,

            /// <summary>签名有效。</summary>
            Valid,

            /// <summary>签名无效（内容被改过，或不是这把私钥签的）。</summary>
            Invalid,
        }

        private const int PayloadVersion = 1;

        /// <summary>
        /// 把清单拼成规范文本。字段顺序固定、控制字符转义，所以同一份清单永远得到同一个文本；
        /// 改动其中任何一个字段，文本就变，签名就对不上。
        /// </summary>
        public static string BuildPayload(GameRegistry registry)
        {
            var sb = new StringBuilder();
            Field(sb, "v", PayloadVersion.ToString());
            Field(sb, "version", registry.version);
            Field(sb, "minAppVersion", registry.minAppVersion);
            Field(sb, "appUpdateUrl", registry.appUpdateUrl);
            Field(sb, "maintenance", registry.maintenance ? "1" : "0");
            Field(sb, "maintenanceMessage", registry.maintenanceMessage);
            Field(sb, "cryptoKey", registry.cryptoKey);

            var games = registry.games;
            Field(sb, "games", (games?.Count ?? 0).ToString());
            if (games == null)
            {
                return sb.ToString();
            }

            foreach (var game in games)
            {
                Field(sb, "g.id", game.id);
                Field(sb, "g.name", game.name);
                Field(sb, "g.version", game.version);
                Field(sb, "g.entryAssembly", game.entryAssembly);
                Field(sb, "g.entryClass", game.entryClass);
                Field(sb, "g.entryMethod", game.entryMethod);
                Field(sb, "g.exitMethod", game.exitMethod);
                Field(sb, "g.scene", game.scene);
                Field(sb, "g.label", game.label);

                var dlls = game.dlls;
                Field(sb, "g.dlls", (dlls?.Count ?? 0).ToString());
                if (dlls == null)
                {
                    continue;
                }

                foreach (var dll in dlls)
                {
                    Field(sb, "d.name", dll.name);
                    Field(sb, "d.md5", dll.md5);
                    Field(sb, "d.size", dll.size.ToString());
                }
            }

            return sb.ToString();
        }

        /// <summary>用私钥给清单签名，返回 Base64 文本。</summary>
        public static string Sign(GameRegistry registry, RSAParameters privateKey)
        {
            using var rsa = RSA.Create();
            rsa.ImportParameters(privateKey);
            var payload = Encoding.UTF8.GetBytes(BuildPayload(registry));
            return Convert.ToBase64String(rsa.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        }

        /// <summary>
        /// 验签。验签前先把 signature 字段清空再拼文本（它不参与签名），验完恢复。
        /// </summary>
        public static Result Verify(GameRegistry registry, string publicKeyXml)
        {
            return Verify(registry, publicKeyXml, out _);
        }

        /// <summary>验签，并在 detail 里给出可读的原因。</summary>
        public static Result Verify(GameRegistry registry, string publicKeyXml, out string detail)
        {
            if (string.IsNullOrEmpty(publicKeyXml))
            {
                detail = "客户端未配置验签公钥";
                return Result.NoPublicKey;
            }

            if (registry == null || string.IsNullOrEmpty(registry.signature))
            {
                detail = "清单没有签名";
                return Result.NoSignature;
            }

            var signature = registry.signature;
            registry.signature = null;
            string payload;
            try
            {
                payload = BuildPayload(registry);
            }
            finally
            {
                registry.signature = signature;
            }

            try
            {
                using var rsa = RSA.Create();
                rsa.FromXmlString(publicKeyXml);
                var ok = rsa.VerifyData(
                    Encoding.UTF8.GetBytes(payload),
                    Convert.FromBase64String(signature),
                    HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1);
                detail = ok ? "签名有效" : "签名与清单内容不匹配";
                return ok ? Result.Valid : Result.Invalid;
            }
            catch (Exception e)
            {
                detail = "验签异常: " + e.Message;
                return Result.Invalid;
            }
        }

        private static void Field(StringBuilder sb, string key, string value)
        {
            sb.Append(key).Append('=');
            if (!string.IsNullOrEmpty(value))
            {
                // 转义反斜杠与换行，免得字段值里带换行造成拼接歧义
                foreach (var c in value)
                {
                    switch (c)
                    {
                        case '\\': sb.Append("\\\\"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\n': sb.Append("\\n"); break;
                        default: sb.Append(c); break;
                    }
                }
            }

            sb.Append('\n');
        }
    }
}
