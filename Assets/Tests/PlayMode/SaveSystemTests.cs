using System;
using HotUpdate.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>极简 JSON 存档（SaveSystem）的读写/覆盖/删除语义。</summary>
    public class SaveSystemTests
    {
        private const string Key = "save_system_ut";

        [Serializable]
        private class Payload
        {
            public int level;
            public string title;
            public float ratio;
        }

        [SetUp]
        public void SetUp()
        {
            SaveSystem.Delete(Key);
        }

        [TearDown]
        public void TearDown()
        {
            SaveSystem.Delete(Key);
        }

        [Test]
        public void Has_FalseBeforeSave()
        {
            Assert.IsFalse(SaveSystem.Has(Key));
        }

        [Test]
        public void SaveThenLoad_RoundTripsFields()
        {
            SaveSystem.Save(Key, new Payload { level = 3, title = "第三关", ratio = 0.5f });

            Assert.IsTrue(SaveSystem.Has(Key));

            var loaded = SaveSystem.Load<Payload>(Key);
            Assert.NotNull(loaded);
            Assert.AreEqual(3, loaded.level);
            Assert.AreEqual("第三关", loaded.title);
            Assert.AreEqual(0.5f, loaded.ratio, 1e-5f);
        }

        [Test]
        public void Save_OverwritesExisting()
        {
            SaveSystem.Save(Key, new Payload { level = 1 });
            SaveSystem.Save(Key, new Payload { level = 2 });

            Assert.AreEqual(2, SaveSystem.Load<Payload>(Key).level);
        }

        [Test]
        public void Load_MissingKey_ReturnsNull()
        {
            Assert.IsNull(SaveSystem.Load<Payload>(Key));
        }

        [Test]
        public void Delete_RemovesSave()
        {
            SaveSystem.Save(Key, new Payload { level = 1 });

            SaveSystem.Delete(Key);

            Assert.IsFalse(SaveSystem.Has(Key));
            Assert.IsNull(SaveSystem.Load<Payload>(Key));
        }

        [Test]
        public void Delete_MissingKey_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => SaveSystem.Delete("never_saved_key"));
        }

        [Test]
        public void Load_CorruptFile_ReturnsNull()
        {
            // 直接写一个坏 JSON 到存档路径
            var dir = System.IO.Path.Combine(Application.persistentDataPath, "save");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, Key + ".json"), "{ not json");

            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[SaveSystem\] 读取存档失败"));
            Assert.IsNull(SaveSystem.Load<Payload>(Key));
        }

        [Test]
        public void Save_LeavesNoTempFile()
        {
            SaveSystem.Save(Key, new Payload { level = 1 });

            var dir = System.IO.Path.Combine(Application.persistentDataPath, "save");
            Assert.IsFalse(System.IO.File.Exists(System.IO.Path.Combine(dir, Key + ".json.tmp")),
                "先写临时文件再替换，完成后不应残留 .tmp");
        }
    }
}
