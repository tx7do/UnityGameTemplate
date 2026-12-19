using System.Security.Cryptography;
using Main.Games;
using NUnit.Framework;
using UnityEngine;

namespace EditorTests
{
    /// <summary>
    /// 清单签名（RegistrySignature）：签名/验签往返、篡改检测、字段缺省分支。
    /// 密钥用例内现生成，不依赖磁盘上的私钥文件。
    /// </summary>
    public class RegistrySignatureTests
    {
        private RSAParameters _privateKey;
        private string _publicKeyXml;

        [SetUp]
        public void SetUp()
        {
            using var rsa = RSA.Create(2048);
            _privateKey = rsa.ExportParameters(true);
            _publicKeyXml = rsa.ToXmlString(false);
        }

        private static GameRegistry MakeRegistry()
        {
            return new GameRegistry
            {
                version = "20261219000000",
                minAppVersion = "1.2.0",
                appUpdateUrl = "https://store.example.com/app",
                maintenance = false,
                maintenanceMessage = null,
                games =
                {
                    new GameInfo
                    {
                        id = "demo",
                        name = "示例",
                        version = "20261219000000",
                        entryClass = "Demo.Entry",
                        entryMethod = "Run",
                        scene = "games/demo/Scenes/Main",
                        label = "games/demo",
                        dlls = { new DllEntry { name = "Demo.dll", md5 = "abc", size = 3 } },
                    },
                },
            };
        }

        [Test]
        public void SignThenVerify_RoundTrips()
        {
            var registry = MakeRegistry();
            registry.signature = RegistrySignature.Sign(registry, _privateKey);

            Assert.AreEqual(RegistrySignature.Result.Valid,
                RegistrySignature.Verify(registry, _publicKeyXml, out var detail), detail);
        }

        [Test]
        public void SignVerifies_WithSpecialCharactersInFields()
        {
            // 字段值带换行/反斜杠：payload 的转义必须保证签名往返一致
            // （真实清单的游戏名完全可能包含这些字符）
            var registry = MakeRegistry();
            registry.games[0].name = "名字\n换行\\反斜杠=等号";
            registry.maintenanceMessage = "多行\n维护公告\\路径";

            registry.signature = RegistrySignature.Sign(registry, _privateKey);

            var reparsed = JsonUtility.FromJson<GameRegistry>(JsonUtility.ToJson(registry));
            Assert.AreEqual(RegistrySignature.Result.Valid,
                RegistrySignature.Verify(reparsed, _publicKeyXml, out var detail), detail);
        }

        [Test]
        public void TamperedField_FailsVerification()
        {
            var registry = MakeRegistry();
            registry.signature = RegistrySignature.Sign(registry, _privateKey);

            registry.minAppVersion = "9.9.9"; // 改一个字段

            Assert.AreEqual(RegistrySignature.Result.Invalid,
                RegistrySignature.Verify(registry, _publicKeyXml, out _));
        }

        [Test]
        public void TamperedDllMd5_FailsVerification()
        {
            var registry = MakeRegistry();
            registry.signature = RegistrySignature.Sign(registry, _privateKey);

            registry.games[0].dlls[0].md5 = "deadbeef";

            Assert.AreEqual(RegistrySignature.Result.Invalid,
                RegistrySignature.Verify(registry, _publicKeyXml, out _));
        }

        [Test]
        public void WrongKey_FailsVerification()
        {
            var registry = MakeRegistry();
            registry.signature = RegistrySignature.Sign(registry, _privateKey);

            string otherPublicXml;
            using (var rsa = RSA.Create(2048))
            {
                otherPublicXml = rsa.ToXmlString(false);
            }

            Assert.AreEqual(RegistrySignature.Result.Invalid,
                RegistrySignature.Verify(registry, otherPublicXml, out _));
        }

        [Test]
        public void NoSignature_ReturnsNoSignature()
        {
            Assert.AreEqual(RegistrySignature.Result.NoSignature,
                RegistrySignature.Verify(MakeRegistry(), _publicKeyXml, out _));
        }

        [Test]
        public void NoPublicKey_ReturnsNoPublicKey()
        {
            var registry = MakeRegistry();
            registry.signature = RegistrySignature.Sign(registry, _privateKey);

            Assert.AreEqual(RegistrySignature.Result.NoPublicKey,
                RegistrySignature.Verify(registry, string.Empty, out _));
        }

        [Test]
        public void Verify_RestoresSignatureField()
        {
            var registry = MakeRegistry();
            var signature = RegistrySignature.Sign(registry, _privateKey);
            registry.signature = signature;

            RegistrySignature.Verify(registry, _publicKeyXml, out _);

            Assert.AreEqual(signature, registry.signature, "验签后 signature 字段必须原样保留");
        }

        [Test]
        public void Payload_IsStableForSameContent()
        {
            var a = MakeRegistry();
            a.signature = "whatever";
            var b = MakeRegistry();
            b.signature = "other";

            // signature 不参与签名：同一份内容（含不同 signature）得到同一个 payload
            Assert.AreEqual(RegistrySignature.BuildPayload(a), RegistrySignature.BuildPayload(b));
        }

        [Test]
        public void Payload_IsStableAcrossJsonRoundTrip()
        {
            // 现实路径：构建期对内存对象签名 → 落盘 JSON → 运行期反序列化后验签。
            // 两边必须拼出同一个 payload，否则一切签名都白搭
            var original = MakeRegistry();
            var json = JsonUtility.ToJson(original);
            var reparsed = JsonUtility.FromJson<GameRegistry>(json);

            Assert.AreEqual(RegistrySignature.BuildPayload(original), RegistrySignature.BuildPayload(reparsed),
                "JSON 往返后 payload 必须逐字节一致");
        }

        [Test]
        public void SignVerifies_AfterJsonRoundTrip()
        {
            var original = MakeRegistry();
            original.signature = RegistrySignature.Sign(original, _privateKey);

            var reparsed = JsonUtility.FromJson<GameRegistry>(JsonUtility.ToJson(original));

            Assert.AreEqual(RegistrySignature.Result.Valid,
                RegistrySignature.Verify(reparsed, _publicKeyXml, out var detail), detail);
        }

        [Test]
        public void MaintenanceChange_ChangesPayload()
        {
            var a = MakeRegistry();
            var b = MakeRegistry();
            b.maintenance = true;
            b.maintenanceMessage = "维护中";

            StringAssert.AreNotEqualIgnoringCase(RegistrySignature.BuildPayload(a), RegistrySignature.BuildPayload(b));
        }
    }
}
