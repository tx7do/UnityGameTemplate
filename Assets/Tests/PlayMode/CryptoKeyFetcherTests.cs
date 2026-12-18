using System.Collections;
using AddressablesCrypto;
using Main.Games;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>
    /// 服务端密钥拉取（CryptoKeyFetcher.FetchRoutine）：走本地热更服务器（127.0.0.1:8080，
    /// 由 tools/ci.sh 或手工 `python tools/serve_hotupdate.py` 提供）验证 HTTP 闭环。
    ///
    /// 约定端点是服务器根目录的 crypto.key，仓库里默认没有这个文件，
    /// 所以「成功拿到密钥」这条分支依赖服务器上存在 crypto.key——不存在时用
    /// 404 分支覆盖「失败不抛异常、onDone 收到 false」。
    /// </summary>
    public class CryptoKeyFetcherTests
    {
        private const string BaseUrl = "http://127.0.0.1:8080";

        [SetUp]
        public void SetUp()
        {
            CryptoKeyFetcher.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            CryptoKeyFetcher.Clear();
        }

        [UnityTest]
        public IEnumerator FetchRoutine_EmptyBaseUrl_FailsWithoutRequest()
        {
            bool? result = null;
            yield return CryptoKeyFetcher.FetchRoutine("", onDone: ok => result = ok);

            Assert.AreEqual(false, result, "空地址应直接回调 false");
        }

        [UnityTest]
        public IEnumerator FetchRoutine_MissingKeyFile_FailsGracefully()
        {
            bool? result = null;
            LogAssert.ignoreFailingMessages = true;
            yield return CryptoKeyFetcher.FetchRoutine(BaseUrl, "definitely-not-exist.key", ok => result = ok);
            LogAssert.ignoreFailingMessages = false;

            Assert.AreEqual(false, result, "404 时应回调 false 而不是抛异常");
        }

        [UnityTest]
        public IEnumerator FetchRoutine_DefaultKeyFile_SucceedsOnLocalServer()
        {
            // tools/serve_hotupdate.py 在服务器根目录没有 crypto.key 时会返回内置测试密钥
            // （dev-server-key），让「服务端下发密钥」这一档开箱即可跑通
            CryptoKeyFetcher.Clear();
            bool? result = null;
            yield return CryptoKeyFetcher.FetchRoutine(BaseUrl, CryptoKeyFetcher.DefaultKeyFile, ok => result = ok);

            Assert.AreEqual(true, result, "本地服务器应能返回默认 crypto.key");
            Assert.IsTrue(new ServerKeySource().IsReady, "拿到密钥后 ServerKeySource 应就绪");
            CollectionAssert.AreEqual(System.Text.Encoding.UTF8.GetBytes("dev-server-key"),
                new ServerKeySource().GetKeyBytes(), "无上下文时密钥就是服务器下发的原文");
        }

        [UnityTest]
        public IEnumerator FetchRoutine_NoCallback_DoesNotThrow()
        {
            LogAssert.ignoreFailingMessages = true;
            yield return CryptoKeyFetcher.FetchRoutine(BaseUrl, "definitely-not-exist.key");
            LogAssert.ignoreFailingMessages = false;

            Assert.Pass("onDone 为 null 时不应抛异常");
        }

        [UnityTest]
        public IEnumerator FetchRoutine_ServerUnreachable_FailsGracefully()
        {
            bool? result = null;
            LogAssert.ignoreFailingMessages = true;
            // 用一个本机大概率没人监听的端口，验证连接失败分支
            yield return CryptoKeyFetcher.FetchRoutine("http://127.0.0.1:1", "crypto.key", ok => result = ok);
            LogAssert.ignoreFailingMessages = false;

            Assert.AreEqual(false, result, "连不上服务器时应回调 false");
        }
    }
}
