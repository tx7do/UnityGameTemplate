using Main.Config;
using Main.Games;
using NUnit.Framework;
using UnityEngine;

namespace EditorTests
{
    /// <summary>部署配置的环境列表（HotUpdateConfig）与 GameRegistry 的新字段序列化。</summary>
    public class HotUpdateEnvironmentTests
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
        public void NoEnvironments_UsesServerBaseUrl()
        {
            Assert.IsNull(_config.ActiveEnvironment);
            Assert.AreEqual(HotUpdateConfig.DefaultServerBaseUrl, _config.ServerBaseUrl);
        }

        [Test]
        public void AddEnvironment_ThenSelect_UrlComesFromEnvironment()
        {
            Assert.IsTrue(_config.AddOrUpdateEnvironment("prod", "https://cdn.example.com"));
            Assert.IsTrue(_config.SelectEnvironment("prod"));

            Assert.AreEqual("https://cdn.example.com", _config.ServerBaseUrl);
            Assert.AreEqual("prod", _config.ActiveEnvironmentName);
        }

        [Test]
        public void SelectEnvironment_Empty_ClearsBackToDefault()
        {
            // 「切换环境」菜单的「留空 = 回到默认 serverBaseUrl」是合法路径——
            // 以前空名字被当成未知环境静默失败，用户以为切回去了实际没切
            _config.AddOrUpdateEnvironment("prod", "https://cdn.example.com");
            _config.SelectEnvironment("prod");

            Assert.IsTrue(_config.SelectEnvironment(""));
            Assert.AreEqual(string.Empty, _config.ActiveEnvironmentName);
            Assert.AreEqual(HotUpdateConfig.DefaultServerBaseUrl, _config.ServerBaseUrl);
        }

        [Test]
        public void SelectUnknownEnvironment_ReturnsFalse()
        {
            Assert.IsFalse(_config.SelectEnvironment("nope"));
            Assert.AreEqual(HotUpdateConfig.DefaultServerBaseUrl, _config.ServerBaseUrl, "选失败不能改变当前地址");
        }

        [Test]
        public void AddOrUpdateEnvironment_SameNameUpdatesUrl()
        {
            _config.AddOrUpdateEnvironment("dev", "http://127.0.0.1:8080");
            _config.AddOrUpdateEnvironment("dev", "http://127.0.0.1:9090");

            Assert.AreEqual(1, _config.Environments.Count, "同名环境应只保留一条");
            _config.SelectEnvironment("dev");
            Assert.AreEqual("http://127.0.0.1:9090", _config.ServerBaseUrl);
        }

        [Test]
        public void AddOrUpdateEnvironment_BlankName_Rejected()
        {
            Assert.IsFalse(_config.AddOrUpdateEnvironment("", "https://x"));
            Assert.IsFalse(_config.AddOrUpdateEnvironment("   ", "https://x"));
        }

        [Test]
        public void RemoveActiveEnvironment_FallsBackToServerBaseUrl()
        {
            _config.AddOrUpdateEnvironment("test", "https://test.example.com");
            _config.SelectEnvironment("test");

            Assert.IsTrue(_config.RemoveEnvironment("test"));
            Assert.AreEqual(string.Empty, _config.ActiveEnvironmentName);
            Assert.AreEqual(HotUpdateConfig.DefaultServerBaseUrl, _config.ServerBaseUrl);
        }

        [Test]
        public void ServerBaseUrl_TrailingSlashTrimmed()
        {
            _config.AddOrUpdateEnvironment("cdn", "https://cdn.example.com/hot/");
            _config.SelectEnvironment("cdn");

            Assert.AreEqual("https://cdn.example.com/hot", _config.ServerBaseUrl);
        }

        [Test]
        public void Setters_UpdateProperties()
        {
            _config.SetSignaturePolicy(RegistrySignaturePolicy.Enforce);
            _config.SetRegistryPublicKey("<RSAKeyValue><X/></RSAKeyValue>");
            _config.SetMaintenance(true, "检修中");

            Assert.AreEqual(RegistrySignaturePolicy.Enforce, _config.SignaturePolicy);
            Assert.AreEqual("<RSAKeyValue><X/></RSAKeyValue>", _config.RegistryPublicKey);
            Assert.IsTrue(_config.Maintenance);
            Assert.AreEqual("检修中", _config.MaintenanceMessage);

            // message 传 null = 只改开关、保留既有文案
            _config.SetMaintenance(false);
            Assert.IsFalse(_config.Maintenance);
            Assert.AreEqual("检修中", _config.MaintenanceMessage, "null 不应清掉文案");
        }
    }

    /// <summary>GameRegistry 新增字段（signature / appUpdateUrl / maintenance）随 JSON 往返不丢。</summary>
    public class GameRegistryExtraFieldsTests
    {
        [Test]
        public void NewFields_RoundTrip()
        {
            var registry = new GameRegistry
            {
                version = "1",
                signature = "sig==",
                appUpdateUrl = "https://store.example.com",
                maintenance = true,
                maintenanceMessage = "维护中",
            };

            var restored = JsonUtility.FromJson<GameRegistry>(JsonUtility.ToJson(registry));

            Assert.AreEqual("sig==", restored.signature);
            Assert.AreEqual("https://store.example.com", restored.appUpdateUrl);
            Assert.IsTrue(restored.maintenance);
            Assert.AreEqual("维护中", restored.maintenanceMessage);
        }

        [Test]
        public void LegacyJson_WithoutNewFields_ParsesCleanly()
        {
            // 旧版清单没有这些字段——不能因为新字段挂掉
            const string legacy = "{\"version\":\"1\",\"games\":[{\"id\":\"a\"}]}";

            var restored = JsonUtility.FromJson<GameRegistry>(legacy);

            Assert.IsNull(restored.signature);
            Assert.IsNull(restored.appUpdateUrl);
            Assert.IsFalse(restored.maintenance);
            Assert.AreEqual(1, restored.games.Count);
        }
    }
}
