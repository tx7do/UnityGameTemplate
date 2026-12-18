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
            // 每个用例都从默认槽开始，并清掉可能残留的槽位数据
            SaveSystem.ResetForTests();
            SaveSystem.Delete(Key);
            SaveSystem.DeleteSlot(1);
            SaveSystem.DeleteSlot(2);
            SaveSystem.DeleteSlot(SaveSystem.MaxSlot);
        }

        [TearDown]
        public void TearDown()
        {
            SaveSystem.ResetForTests();
            SaveSystem.Delete(Key);
            SaveSystem.DeleteSlot(1);
            SaveSystem.DeleteSlot(2);
            SaveSystem.DeleteSlot(SaveSystem.MaxSlot);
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

        // ── 多档存档（槽位） ──────────────────────────────────────

        [Test]
        public void DefaultSlot_IsZero()
        {
            Assert.AreEqual(0, SaveSystem.ActiveSlot);
            Assert.AreEqual(0, SaveSystem.DefaultSlot);
        }

        [Test]
        public void ActiveSlot_IsPersistedToPrefs()
        {
            SaveSystem.ActiveSlot = 2;

            Assert.AreEqual(2, SaveSystem.ActiveSlot);
            Assert.AreEqual(2, PlayerPrefs.GetInt(SaveSystem.ActiveSlotPrefsKey, 0),
                "当前槽位应落盘到 PlayerPrefs");
        }

        [Test]
        public void Init_RestoresPersistedSlot()
        {
            SaveSystem.ActiveSlot = 2;
            SaveSystem.ResetForTests();          // 只清内存态与 Prefs
            SaveSystem.ActiveSlot = 0;
            PlayerPrefs.SetInt(SaveSystem.ActiveSlotPrefsKey, 2);

            SaveSystem.Init();

            Assert.AreEqual(2, SaveSystem.ActiveSlot, "启动时应恢复上次的槽位");
        }

        [Test]
        public void ActiveSlot_ClampsOutOfRange()
        {
            SaveSystem.ActiveSlot = -5;
            Assert.AreEqual(0, SaveSystem.ActiveSlot);

            SaveSystem.ActiveSlot = 999;
            Assert.AreEqual(SaveSystem.MaxSlot, SaveSystem.ActiveSlot);
        }

        [Test]
        public void SlotDir_DefaultSlotUsesSaveRoot()
        {
            Assert.AreEqual(SaveSystem.SlotDir(0), System.IO.Path.Combine(Application.persistentDataPath, "save"));
            StringAssert.EndsWith("slot_2", SaveSystem.SlotDir(2));
        }

        [Test]
        public void Slots_AreIsolated()
        {
            SaveSystem.Save(0, Key, new Payload { level = 1 });
            SaveSystem.Save(1, Key, new Payload { level = 2 });

            Assert.AreEqual(1, SaveSystem.Load<Payload>(0, Key).level);
            Assert.AreEqual(2, SaveSystem.Load<Payload>(1, Key).level);
        }

        [Test]
        public void CurrentSlot_ReadsAndWritesOnlyThatSlot()
        {
            SaveSystem.Save(Key, new Payload { level = 10 });   // 槽 0

            SaveSystem.SwitchSlot(1);
            Assert.IsFalse(SaveSystem.Has(Key), "切到空槽后不应看到槽 0 的存档");
            Assert.IsNull(SaveSystem.Load<Payload>(Key));

            SaveSystem.Save(Key, new Payload { level = 20 });   // 槽 1

            Assert.AreEqual(20, SaveSystem.Load<Payload>(Key).level);
            Assert.AreEqual(10, SaveSystem.Load<Payload>(0, Key).level, "槽 0 的存档不受影响");
        }

        [Test]
        public void SwitchSlot_PublishesSlotChanged()
        {
            var received = -1;
            System.Action<SaveEvents.SlotChanged> handler = e => received = e.slot;
            EventBus.Subscribe(handler);
            try
            {
                SaveSystem.SwitchSlot(2);
            }
            finally
            {
                EventBus.Unsubscribe(handler);
            }

            Assert.AreEqual(2, received);
        }

        [Test]
        public void SwitchSlot_SameSlot_DoesNotPublish()
        {
            var count = 0;
            System.Action<SaveEvents.SlotChanged> handler = _ => count++;
            EventBus.Subscribe(handler);
            try
            {
                SaveSystem.SwitchSlot(0);   // 已经是 0
            }
            finally
            {
                EventBus.Unsubscribe(handler);
            }

            Assert.AreEqual(0, count, "槽位没变不应广播事件");
        }

        [Test]
        public void ListSlots_IncludesDefaultAndFilledSlots()
        {
            SaveSystem.Save(0, Key, new Payload { level = 1 });
            SaveSystem.Save(2, Key, new Payload { level = 3 });

            var slots = SaveSystem.ListSlots();

            CollectionAssert.Contains(slots, 0);
            CollectionAssert.Contains(slots, 2);
            CollectionAssert.DoesNotContain(slots, 1, "没存过东西的槽不应出现在列表里");
            CollectionAssert.IsOrdered(slots);
        }

        [Test]
        public void SlotHasAny_ReflectsSlotContent()
        {
            Assert.IsFalse(SaveSystem.SlotHasAny(2));

            SaveSystem.Save(2, Key, new Payload { level = 1 });

            Assert.IsTrue(SaveSystem.SlotHasAny(2));
            Assert.IsFalse(SaveSystem.SlotHasAny(1));
        }

        [Test]
        public void DeleteSlot_RemovesOnlyThatSlot()
        {
            SaveSystem.Save(0, Key, new Payload { level = 1 });
            SaveSystem.Save(1, Key, new Payload { level = 2 });

            SaveSystem.DeleteSlot(1);

            Assert.IsFalse(SaveSystem.SlotHasAny(1));
            Assert.AreEqual(1, SaveSystem.Load<Payload>(0, Key).level, "删槽 1 不应动槽 0");
        }
    }
}
