using AddressablesCrypto;
using Main.Games;
using NUnit.Framework;
using UnityEngine;

namespace EditorTests
{
    /// <summary>
    /// 服务端密钥闭环（CryptoKeyFetcher）：登录注入、空密钥忽略、清除、约定文件名。
    /// 走网络拉取的 FetchRoutine 由 PlayMode 夹具覆盖；这里只测纯逻辑分支。
    /// </summary>
    public class CryptoKeyFetcherTests
    {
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

        [Test]
        public void DefaultKeyFile_IsCryptoKey()
        {
            Assert.AreEqual("crypto.key", CryptoKeyFetcher.DefaultKeyFile);
        }

        [Test]
        public void SetKeyFromLogin_InjectsIntoServerKeySource()
        {
            CryptoKeyFetcher.SetKeyFromLogin("login-secret");

            Assert.IsTrue(new ServerKeySource().IsReady, "注入后 ServerKeySource 应就绪");
            var bytes = new ServerKeySource().GetKeyBytes();
            Assert.IsNotNull(bytes);
            CollectionAssert.AreEqual(System.Text.Encoding.UTF8.GetBytes("login-secret"), bytes,
                "无上下文时密钥就是明文口令的 UTF-8 字节（与打包侧一致）");
        }

        [Test]
        public void SetKeyFromLogin_SameInputSameKey()
        {
            CryptoKeyFetcher.SetKeyFromLogin("same-secret");
            var first = new ServerKeySource().GetKeyBytes();

            CryptoKeyFetcher.SetKeyFromLogin("same-secret");
            var second = new ServerKeySource().GetKeyBytes();

            CollectionAssert.AreEqual(first, second, "相同输入应派生相同密钥");
        }

        [Test]
        public void SetKeyFromLogin_ContextChangesKey()
        {
            CryptoKeyFetcher.SetKeyFromLogin("secret", "account-a");
            var a = new ServerKeySource().GetKeyBytes();

            CryptoKeyFetcher.SetKeyFromLogin("secret", "account-b");
            var b = new ServerKeySource().GetKeyBytes();

            CollectionAssert.AreNotEqual(a, b, "不同账号上下文应派生不同密钥");
        }

        [Test]
        public void SetKeyFromLogin_NullOrEmpty_IgnoresAndKeepsExistingKey()
        {
            CryptoKeyFetcher.SetKeyFromLogin("kept");
            var before = new ServerKeySource().GetKeyBytes();

            CryptoKeyFetcher.SetKeyFromLogin(null);
            CryptoKeyFetcher.SetKeyFromLogin("");
            var after = new ServerKeySource().GetKeyBytes();

            CollectionAssert.AreEqual(before, after, "空密钥应被忽略，不覆盖已有密钥");
        }

        [Test]
        public void Clear_ClearsServerKeySource()
        {
            CryptoKeyFetcher.SetKeyFromLogin("to-be-cleared");
            Assert.IsTrue(new ServerKeySource().IsReady);

            CryptoKeyFetcher.Clear();

            Assert.IsFalse(new ServerKeySource().IsReady, "Clear 后 ServerKeySource 应失效");
        }
    }
}
