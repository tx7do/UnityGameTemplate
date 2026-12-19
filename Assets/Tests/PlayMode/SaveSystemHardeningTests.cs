using System;
using System.IO;
using Common.Utilities;
using HotUpdate.Home;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>
    /// 存档加固（SaveSystem）：备份恢复、版本迁移、可选加密、原子替换后无临时文件残留。
    /// </summary>
    public class SaveSystemHardeningTests
    {
        [Serializable]
        private class Payload
        {
            public int level;
            public string title;
        }

        private const string Key = "save_hardening_ut";

        [SetUp]
        public void SetUp()
        {
            SaveSystem.ResetForTests();
            SaveSystem.SetEncryptionKey(null);
            SaveSystem.Delete(Key);
        }

        [TearDown]
        public void TearDown()
        {
            SaveSystem.SetEncryptionKey(null);
            SaveSystem.ResetForTests();
            SaveSystem.Delete(Key);
        }

        private static string SavePath()
        {
            return Path.Combine(Application.persistentDataPath, "save", Key + ".json");
        }

        // ── 备份恢复 ──────────────────────────────────────────────

        [Test]
        public void Save_LeavesBackupOfPreviousVersion()
        {
            SaveSystem.Save(Key, new Payload { level = 1 });
            SaveSystem.Save(Key, new Payload { level = 2 });

            var backup = AtomicFile.BackupPathFor(SavePath());
            Assert.IsTrue(File.Exists(backup), "覆盖写入应留 .bak");
            StringAssert.Contains("\"level\": 1", File.ReadAllText(backup), "备份应是上一版内容");
            Assert.AreEqual(2, SaveSystem.Load<Payload>(Key).level);
        }

        [Test]
        public void CorruptMainFile_RestoresFromBackup()
        {
            // 存两次：第一次没有旧文件可备份（设计如此），第二次覆盖时才有 .bak
            SaveSystem.Save(Key, new Payload { level = 7, title = "好数据" });
            SaveSystem.Save(Key, new Payload { level = 7, title = "好数据" });

            // 把主文件写坏（模拟写到一半被杀进程后的残迹）
            File.WriteAllText(SavePath(), "{ not json");

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"\[SaveSystem\] 存档损坏，已从备份恢复"));

            var restored = SaveSystem.Load<Payload>(Key);
            Assert.IsNotNull(restored, "主文件坏了应从备份恢复");
            Assert.AreEqual(7, restored.level);
            Assert.AreEqual("好数据", restored.title);
            Assert.AreEqual(7, SaveSystem.Load<Payload>(Key).level, "恢复后主文件已被备份盖回，可直接读");
        }

        [Test]
        public void CorruptMainFile_NoBackup_ReturnsNull()
        {
            File.WriteAllText(SavePath(), "{ not json");

            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[SaveSystem\] 读取存档失败"));
            Assert.IsNull(SaveSystem.Load<Payload>(Key));
        }

        [Test]
        public void Save_ReturnsTrue_OnSuccess()
        {
            Assert.IsTrue(SaveSystem.Save(Key, new Payload { level = 1 }));
        }

        [Test]
        public void Save_WritesThenCleansTempFile()
        {
            SaveSystem.Save(Key, new Payload { level = 1 });

            Assert.IsFalse(File.Exists(AtomicFile.TempPathFor(SavePath())), "原子写完成后不应残留 .tmp");
        }

        // ── 版本迁移 ──────────────────────────────────────────────

        [Test]
        public void VersionedSaveLoad_RoundTripsWithoutMigration()
        {
            SaveSystem.SaveVersioned(Key, new Payload { level = 5 }, version: 3);

            var data = SaveSystem.LoadVersioned<Payload>(Key, 3);
            Assert.IsNotNull(data);
            Assert.AreEqual(5, data.level);
        }

        [Test]
        public void OldVersion_MigratedThroughChain()
        {
            // 模拟一个 v1 的老存档（数据是 {"level":2,"title":"旧"}）
            SaveSystem.SaveVersioned(Key, new Payload { level = 2, title = "旧" }, version: 1);

            // v1 → v2: title 加前缀；v2 → v3: level 翻倍
            var data = SaveSystem.LoadVersioned<Payload>(Key, 3, (fromVersion, json) =>
            {
                var payload = JsonUtility.FromJson<Payload>(json);
                switch (fromVersion)
                {
                    case 1:
                        payload.title = "v2_" + payload.title;
                        return JsonUtility.ToJson(payload);
                    case 2:
                        payload.level *= 2;
                        return JsonUtility.ToJson(payload);
                    default:
                        return null;
                }
            });

            Assert.IsNotNull(data);
            Assert.AreEqual("v2_旧", data.title);
            Assert.AreEqual(4, data.level, "应逐级迁移 v1→v2→v3");
        }

        [Test]
        public void LegacyUnversionedFile_LoadsDirectly()
        {
            // 版本化之前写的存档：整个文件就是数据
            Directory.CreateDirectory(Path.GetDirectoryName(SavePath()));
            File.WriteAllText(SavePath(), JsonUtility.ToJson(new Payload { level = 9, title = "老格式" }));

            var data = SaveSystem.LoadVersioned<Payload>(Key, 3, (_, _) => null);

            Assert.IsNotNull(data, "没有版本号的老存档应直接按数据读");
            Assert.AreEqual(9, data.level);
        }

        [Test]
        public void NewerVersionThanProgram_WarningAndNull()
        {
            SaveSystem.SaveVersioned(Key, new Payload { level = 1 }, version: 99);

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"比当前程序支持的"));
            Assert.IsNull(SaveSystem.LoadVersioned<Payload>(Key, 3, (_, _) => null));
        }

        [Test]
        public void MissingMigrator_ForOldVersion_Fails()
        {
            SaveSystem.SaveVersioned(Key, new Payload { level = 1 }, version: 1);

            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"没有提供迁移函数"));
            Assert.IsNull(SaveSystem.LoadVersioned<Payload>(Key, 2));
        }

        // ── 可选加密 ──────────────────────────────────────────────

        [Test]
        public void EncryptedSave_RoundTrips()
        {
            SaveSystem.SetEncryptionKey("我的口令");
            Assert.IsTrue(SaveSystem.EncryptionEnabled);

            Assert.IsTrue(SaveSystem.Save(Key, new Payload { level = 42, title = "密文数据" }));

            var raw = File.ReadAllText(SavePath());
            StringAssert.DoesNotContain("密文数据", raw, "落盘的应是密文，不应出现明文");
            StringAssert.DoesNotContain("42", raw);

            var loaded = SaveSystem.Load<Payload>(Key);
            Assert.IsNotNull(loaded);
            Assert.AreEqual(42, loaded.level);
            Assert.AreEqual("密文数据", loaded.title);
        }

        [Test]
        public void PlainSave_Readable_WhenEncryptionEnabledLater()
        {
            // 先明文写，再开密钥：老文件照样能读
            SaveSystem.Save(Key, new Payload { level = 11 });
            SaveSystem.SetEncryptionKey("口令");

            var loaded = SaveSystem.Load<Payload>(Key);
            Assert.IsNotNull(loaded);
            Assert.AreEqual(11, loaded.level);
        }

        [Test]
        public void EncryptedFile_WithoutKey_Fails()
        {
            SaveSystem.SetEncryptionKey("口令");
            SaveSystem.Save(Key, new Payload { level = 1 });
            SaveSystem.SetEncryptionKey(null); // 关掉密钥再读

            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"没有设置密钥"));
            Assert.IsNull(SaveSystem.Load<Payload>(Key));
        }

        [Test]
        public void EncryptedSave_BackupIsAlsoCiphertext()
        {
            SaveSystem.SetEncryptionKey("口令");
            SaveSystem.Save(Key, new Payload { level = 1 });
            SaveSystem.Save(Key, new Payload { level = 2 });

            var backup = File.ReadAllText(AtomicFile.BackupPathFor(SavePath()));
            StringAssert.DoesNotContain("\"level\"", backup, "备份也应是密文");
        }

        [Test]
        public void EncryptedSave_WrongPassphrase_FailsToRead()
        {
            // 换口令 = 换密钥：旧密文解不开（padding 校验失败），返回 null 而不是抛异常
            SaveSystem.SetEncryptionKey("口令A");
            SaveSystem.Save(Key, new Payload { level = 1 });
            SaveSystem.SetEncryptionKey("口令B");

            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"读取存档失败"));
            Assert.IsNull(SaveSystem.Load<Payload>(Key), "错误口令下应返回 null");
        }

        [Test]
        public void EncryptedBackup_RestoresCorruptedMainFile()
        {
            // 密文存档的备份恢复：存两次（第二次覆盖时留 .bak，备份也是密文），
            // 主文件写坏（非密文非 JSON）→ 自动解密备份恢复
            SaveSystem.SetEncryptionKey("口令");
            SaveSystem.Save(Key, new Payload { level = 8, title = "密文备份" });
            SaveSystem.Save(Key, new Payload { level = 8, title = "密文备份" });
            File.WriteAllText(SavePath(), "{ not json");

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"存档损坏，已从备份恢复"));
            var restored = SaveSystem.Load<Payload>(Key);

            Assert.IsNotNull(restored, "主文件坏了应从（密文）备份恢复");
            Assert.AreEqual(8, restored.level);
            Assert.AreEqual("密文备份", restored.title);
        }

        [Test]
        public void VersionedAndEncrypted_Combined_RoundTripsWithMigration()
        {
            // 版本迁移与加密叠加（真实的升级场景）：密文 v1 → 明文迁移 → 密文 v2 落盘
            SaveSystem.SetEncryptionKey("口令");
            SaveSystem.SaveVersioned(Key, new Payload { level = 3, title = "旧" }, version: 1);

            var data = SaveSystem.LoadVersioned<Payload>(Key, 2, (fromVersion, json) =>
            {
                var payload = JsonUtility.FromJson<Payload>(json);
                payload.level *= 10;
                return JsonUtility.ToJson(payload);
            });

            Assert.IsNotNull(data, "密文 + 迁移叠加应正常工作");
            Assert.AreEqual(30, data.level);
        }

        [Test]
        public void DeleteSlot_AlsoRemovesBackups()
        {
            SaveSystem.Save(Key, new Payload { level = 1 });
            SaveSystem.Save(Key, new Payload { level = 2 });
            Assert.IsTrue(File.Exists(AtomicFile.BackupPathFor(SavePath())));

            SaveSystem.DeleteSlot(0);

            Assert.IsFalse(File.Exists(SavePath()));
            Assert.IsFalse(File.Exists(AtomicFile.BackupPathFor(SavePath())), "清槽应连同备份一起删");
        }
    }
}
