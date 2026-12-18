using System;
using System.Threading.Tasks;
using AddressablesCrypto;
using UnityEngine;
using UnityEngine.Networking;

namespace Main.Games
{
    /// <summary>
    /// 服务端下发密钥的 Unity 端闭环。
    ///
    /// 背景：<see cref="ServerKeySource"/> 是密钥来源链里最强的一档 ——
    /// 密钥不在包里、不在注册表里，只有问过服务器才拿到。但它只负责
    /// 「存住密钥」，不负责「怎么去拿」。这个类补上「怎么去拿」。
    ///
    /// 两条路，按项目有没有登录体系选：
    ///
    /// 1. **业务注入**（推荐，有登录系统的项目）
    ///    登录成功后直接调：
    ///    <code>
    ///    CryptoKeyFetcher.SetKeyFromLogin(loginResponse.cryptoKey);
    ///    </code>
    ///    这样密钥是跟着账号走的，换账号密钥就变。
    ///
    /// 2. **内置拉取**（没有登录体系的项目）
    ///    从服务器约定端点取：`{serverBaseUrl}/crypto.key`
    ///    服务器上放一个纯文本文件，内容就是密钥字符串。
    ///    这样「改服务器就能换钥」，不用发版。
    ///
    /// 拿到的密钥会写进 <see cref="ServerKeySource"/>，由密钥来源链统一取用。
    /// </summary>
    public static class CryptoKeyFetcher
    {
        /// <summary>约定端点：服务器根目录下的 crypto.key 文件。</summary>
        public const string DefaultKeyFile = "crypto.key";

        /// <summary>
        /// 业务侧登录成功后调用：把登录接口下发的密钥注入进来。
        /// </summary>
        /// <param name="cryptoKey">登录响应里的密钥字段</param>
        /// <param name="context">附加上下文（如账号 id、会话 token），参与派生</param>
        public static void SetKeyFromLogin(string cryptoKey, string context = null)
        {
            if (string.IsNullOrEmpty(cryptoKey))
            {
                CryptoLog.Warn("[CryptoKey] 登录下发的密钥为空，忽略");
                return;
            }

            ServerKeySource.SetKey(cryptoKey, context);
            CryptoLog.Info("[CryptoKey] 已应用登录下发的密钥");
        }

        /// <summary>
        /// 从服务器约定端点拉取密钥。
        ///
        /// 用 UnityWebRequest 而不是 HttpClient：这个方法要能在协程里等，
        /// 且 Android 上必须走 Unity 的网络栈。
        /// </summary>
        /// <param name="serverBaseUrl">服务器根地址（如 http://localhost:8080）</param>
        /// <param name="keyFile">密钥文件名，默认 crypto.key</param>
        /// <param name="onDone">完成回调，true 表示拿到并已注入</param>
        public static System.Collections.IEnumerator FetchRoutine(
            string serverBaseUrl, string keyFile = DefaultKeyFile, Action<bool> onDone = null)
        {
            if (string.IsNullOrEmpty(serverBaseUrl))
            {
                CryptoLog.Warn("[CryptoKey] 服务器地址为空，跳过拉取");
                onDone?.Invoke(false);
                yield break;
            }

            var url = $"{serverBaseUrl.TrimEnd('/')}/{keyFile}";
            using var request = UnityWebRequest.Get(url);
            request.timeout = 10;
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                CryptoLog.Warn($"[CryptoKey] 拉取密钥失败: {url} ({request.error})");
                onDone?.Invoke(false);
                yield break;
            }

            var text = request.downloadHandler.text?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                CryptoLog.Warn($"[CryptoKey] 服务器返回的密钥为空: {url}");
                onDone?.Invoke(false);
                yield break;
            }

            // 约定文件就是密钥原文（单行）。行尾多余空白已 Trim。
            //
            // 走 SetKeyFromLogin 而不是直接 ServerKeySource.SetKey：
            // 这里只有密钥原文、没有账号/会话上下文，用「无上下文」的派生——
            // 与打包侧「直接用密钥字符串」一致（见 ServerKeySource.SetKey）。
            // 若将来约定端点要带上下文（例如按账号下发），改这一处即可。
            ServerKeySource.SetKey(text);
            CryptoLog.Info("[CryptoKey] 已应用服务器下发的密钥");
            onDone?.Invoke(true);
        }

        /// <summary>清除已注入的密钥（退出登录 / 切账号时调用）。</summary>
        public static void Clear()
        {
            ServerKeySource.Clear();
            CryptoLog.Info("[CryptoKey] 已清除服务器密钥");
        }
    }
}
