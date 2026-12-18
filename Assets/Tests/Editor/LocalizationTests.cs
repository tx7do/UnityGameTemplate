using System.Collections.Generic;
using Common.Localization;
using NUnit.Framework;
using UnityEngine;

namespace EditorTests
{
    /// <summary>
    /// 轻量多语言（Localization）：取文案的优先级、语言切换与落盘、事件、文案表登记。
    /// </summary>
    public class LocalizationTests
    {
        [SetUp]
        public void SetUp()
        {
            Localization.ResetForTests();
            Localization.Init();
        }

        [TearDown]
        public void TearDown()
        {
            Localization.ResetForTests();
        }

        [Test]
        public void DefaultLanguage_IsChinese()
        {
            Assert.AreEqual("zh-CN", Localization.Language);
        }

        [Test]
        public void Get_MissingKey_ReturnsKeyItself()
        {
            Assert.AreEqual("no.such.key", Localization.Get("no.such.key"));
        }

        [Test]
        public void Get_EmptyKey_ReturnsEmpty()
        {
            Assert.AreEqual(string.Empty, Localization.Get(null));
            Assert.AreEqual(string.Empty, Localization.Get(""));
        }

        [Test]
        public void Get_UsesCurrentLanguageTable()
        {
            Localization.Set("zh-CN", "k", "中文");
            Localization.Set("en", "k", "English");

            Assert.AreEqual("中文", Localization.Get("k"));
            Localization.Language = "en";
            Assert.AreEqual("English", Localization.Get("k"));
        }

        [Test]
        public void Get_FallsBackToFallback_WhenCurrentLanguageMissing()
        {
            Localization.SetFallback("k", "兜底");
            Localization.Set("en", "other", "English only");

            Localization.Language = "en";

            Assert.AreEqual("兜底", Localization.Get("k"), "英文表里没有时用中文兜底");
        }

        [Test]
        public void Get_FallsBackToKey_WhenNeitherTableHasIt()
        {
            Localization.Language = "en";

            Assert.AreEqual("missing", Localization.Get("missing"));
        }

        [Test]
        public void SetTable_RegistersAllEntries_AndMerges()
        {
            Localization.SetTable("en", new Dictionary<string, string> { ["a"] = "A", ["b"] = "B" });
            Localization.SetTable("en", new Dictionary<string, string> { ["b"] = "B2", ["c"] = "C" });

            Localization.Language = "en";

            Assert.AreEqual("A", Localization.Get("a"));
            Assert.AreEqual("B2", Localization.Get("b"), "同语言重复登记应覆盖旧值");
            Assert.AreEqual("C", Localization.Get("c"));
        }

        [Test]
        public void SetTable_EmptyLanguageOrNull_IsIgnored()
        {
            Localization.SetTable(null, new Dictionary<string, string> { ["a"] = "A" });
            Localization.SetTable("", new Dictionary<string, string> { ["a"] = "A" });
            Localization.SetTable("en", null);

            Assert.AreEqual("a", Localization.Get("a"));
        }

        [Test]
        public void Language_SetSameValue_DoesNotRaiseEvent()
        {
            var calls = 0;
            Localization.LanguageChanged += _ => calls++;

            Localization.Language = "zh-CN";

            Assert.AreEqual(0, calls, "值没变不应广播");
        }

        [Test]
        public void Language_SetNewValue_RaisesEventWithNewLanguage()
        {
            string seen = null;
            var calls = 0;
            Localization.LanguageChanged += lang =>
            {
                calls++;
                seen = lang;
            };

            Localization.Language = "en";

            Assert.AreEqual(1, calls);
            Assert.AreEqual("en", seen);
        }

        [Test]
        public void Language_Set_PersistsToPlayerPrefs()
        {
            Localization.Language = "en";

            Assert.AreEqual("en", PlayerPrefs.GetString(Localization.PrefsKey));

            // 模拟重启：清掉内存语言后再 Init，应从 PlayerPrefs 恢复
            Localization.ResetForTests();
            PlayerPrefs.SetString(Localization.PrefsKey, "en");
            Localization.Init();

            Assert.AreEqual("en", Localization.Language);
        }

        [Test]
        public void Language_Blank_FallsBackToDefault()
        {
            Localization.Language = "   ";

            Assert.AreEqual("zh-CN", Localization.Language);
        }

        [Test]
        public void Languages_ListsRegisteredLanguages()
        {
            Localization.SetTable("en", new Dictionary<string, string> { ["a"] = "A" });
            Localization.SetTable("ja", new Dictionary<string, string> { ["a"] = "あ" });

            CollectionAssert.Contains(Localization.Languages, "en");
            CollectionAssert.Contains(Localization.Languages, "ja");
        }

        [Test]
        public void ResetForTests_ClearsTablesAndLanguage()
        {
            Localization.Set("en", "k", "English");
            Localization.Language = "en";

            Localization.ResetForTests();

            Assert.AreEqual("zh-CN", Localization.Language);
            Assert.AreEqual("k", Localization.Get("k"));
        }
    }
}
