using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using EditorTools;
using Main.Games;
using NUnit.Framework;
using UnityEngine;

namespace EditorTests
{
    /// <summary>
    /// 打包流水线的新步骤：加密后按最终文件回填清单哈希（RefreshDllHashesIn）、
    /// 清单签名写入（HotUpdateSigning.SignRegistryIn）。
    /// 全部在临时目录里进行，不碰真实的 StreamingAssets / ServerOutput。
    /// </summary>
    public class HotUpdateBuildPipelineTests
    {
        private string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "pipeline_ut_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, true);
            }
        }

        private static string Md5Of(byte[] data)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            var sb = new StringBuilder();
            foreach (var b in md5.ComputeHash(data))
            {
                sb.Append(b.ToString("x2"));
            }

            return sb.ToString();
        }

        private GameRegistry WriteRegistry(string dllName, string staleMd5, long staleSize)
        {
            var registry = new GameRegistry
            {
                version = "ut",
                games =
                {
                    new GameInfo
                    {
                        id = "demo",
                        dlls = { new DllEntry { name = dllName, md5 = staleMd5, size = staleSize } },
                    },
                },
            };
            File.WriteAllText(Path.Combine(_dir, "games.json"), JsonUtility.ToJson(registry));
            return registry;
        }

        private static GameRegistry ReadRegistry(string dir)
        {
            return JsonUtility.FromJson<GameRegistry>(File.ReadAllText(Path.Combine(dir, "games.json")));
        }

        // ── 哈希回填 ──────────────────────────────────────────────

        [Test]
        public void RefreshHashes_UpdatesManifestToFinalBytes()
        {
            // 模拟「清单按加密前字节生成，磁盘上已是密文」的状态
            WriteRegistry("Hot.dll", Md5Of(Encoding.UTF8.GetBytes("明文")), 123);
            var finalBytes = Encoding.UTF8.GetBytes("ACR1密文");
            File.WriteAllBytes(Path.Combine(_dir, "Hot.dll"), finalBytes);

            var changed = HotUpdateBuildEditor.RefreshDllHashesIn(_dir);

            Assert.AreEqual(1, changed, "应回填 1 条");
            var entry = ReadRegistry(_dir).games[0].dlls[0];
            Assert.AreEqual(Md5Of(finalBytes), entry.md5, "清单 MD5 应等于磁盘最终字节");
            Assert.AreEqual(finalBytes.LongLength, entry.size);
        }

        [Test]
        public void RefreshHashes_AlreadyConsistent_ReportsZeroChanges()
        {
            var bytes = Encoding.UTF8.GetBytes("same");
            WriteRegistry("Hot.dll", Md5Of(bytes), bytes.LongLength);
            File.WriteAllBytes(Path.Combine(_dir, "Hot.dll"), bytes);

            Assert.AreEqual(0, HotUpdateBuildEditor.RefreshDllHashesIn(_dir));
        }

        [Test]
        public void RefreshHashes_MissingDllFile_KeepsEntryUntouched()
        {
            WriteRegistry("Missing.dll", "abc", 1);

            Assert.AreEqual(0, HotUpdateBuildEditor.RefreshDllHashesIn(_dir), "文件缺失不应改动清单");
            Assert.AreEqual("abc", ReadRegistry(_dir).games[0].dlls[0].md5);
        }

        [Test]
        public void RefreshHashes_NoGamesJson_ReturnsZero()
        {
            Assert.AreEqual(0, HotUpdateBuildEditor.RefreshDllHashesIn(_dir));
        }

        // ── 清单签名写入 ─────────────────────────────────────────

        [Test]
        public void SignRegistryIn_SignsSoClientVerifies()
        {
            var registry = WriteRegistry("Hot.dll", "abc", 1);
            Assert.IsNull(registry.signature);

            string publicXml;
            RSAParameters privateKey;
            using (var rsa = RSA.Create(2048))
            {
                privateKey = rsa.ExportParameters(true);
                publicXml = rsa.ToXmlString(false);
            }

            Assert.IsTrue(HotUpdateSigning.SignRegistryIn(_dir, privateKey), "应成功签名");

            var signed = ReadRegistry(_dir);
            Assert.IsNotEmpty(signed.signature, "签名应写进清单");
            Assert.AreEqual(RegistrySignature.Result.Valid,
                RegistrySignature.Verify(signed, publicXml, out var detail), detail);
        }

        [Test]
        public void SignRegistryIn_SignatureCoversContent()
        {
            RSAParameters privateKey;
            string publicXml;
            using (var rsa = RSA.Create(2048))
            {
                privateKey = rsa.ExportParameters(true);
                publicXml = rsa.ToXmlString(false);
            }

            WriteRegistry("Hot.dll", "abc", 1);
            HotUpdateSigning.SignRegistryIn(_dir, privateKey);

            // 签完改内容：验签必须失败
            var tampered = ReadRegistry(_dir);
            tampered.games[0].dlls[0].md5 = "deadbeef";

            Assert.AreEqual(RegistrySignature.Result.Invalid,
                RegistrySignature.Verify(tampered, publicXml, out _), "改过的清单不能通过验签");
        }

        [Test]
        public void SignRegistryIn_NoGamesJson_ReturnsFalse()
        {
            using var rsa = RSA.Create(2048);

            Assert.IsFalse(HotUpdateSigning.SignRegistryIn(_dir, rsa.ExportParameters(true)));
        }
    }
}
