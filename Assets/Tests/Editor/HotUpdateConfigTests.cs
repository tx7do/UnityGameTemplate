using Main.Config;
using NUnit.Framework;
using UnityEngine;

namespace EditorTests
{
    /// <summary>热更部署配置（HotUpdateConfig）的取值归一化与兜底。</summary>
    public class HotUpdateConfigTests
    {
        private HotUpdateConfig _config;

        [SetUp]
        public void SetUp()
        {
            _config = ScriptableObject.CreateInstance<HotUpdateConfig>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_config);
        }

        [Test]
        public void Defaults_AreSane()
        {
            Assert.AreEqual(HotUpdateConfig.DefaultServerBaseUrl, _config.ServerBaseUrl);
            Assert.AreEqual(30, _config.RequestTimeoutSeconds);
            Assert.AreEqual(string.Empty, _config.MinAppVersion);
        }

        [Test]
        public void Load_ReturnsAssetWithDefaults()
        {
            var loaded = HotUpdateConfig.Load();
            Assert.NotNull(loaded);
            Assert.AreEqual(HotUpdateConfig.DefaultServerBaseUrl, loaded.ServerBaseUrl);
        }

        [Test]
        public void ServerBaseUrl_TrimsTrailingSlash()
        {
            SetPrivate(_config, "serverBaseUrl", "https://cdn.example.com/hot///");

            Assert.AreEqual("https://cdn.example.com/hot", _config.ServerBaseUrl);
        }

        [Test]
        public void ServerBaseUrl_Blank_FallsBackToDefault()
        {
            SetPrivate(_config, "serverBaseUrl", "   ");

            Assert.AreEqual(HotUpdateConfig.DefaultServerBaseUrl, _config.ServerBaseUrl);
        }

        [Test]
        public void RequestTimeout_ClampedToRange()
        {
            SetPrivate(_config, "requestTimeoutSeconds", 0);
            Assert.AreEqual(1, _config.RequestTimeoutSeconds);

            SetPrivate(_config, "requestTimeoutSeconds", 9999);
            Assert.AreEqual(300, _config.RequestTimeoutSeconds);
        }

        [Test]
        public void MinAppVersion_Null_BecomesEmpty()
        {
            SetPrivate<string>(_config, "minAppVersion", null);

            Assert.AreEqual(string.Empty, _config.MinAppVersion);
        }

        private static void SetPrivate<T>(HotUpdateConfig config, string field, T value)
        {
            var f = typeof(HotUpdateConfig).GetField(field,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(f, $"找不到字段 {field}");
            f.SetValue(config, value);
        }
    }
}
