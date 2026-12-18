using System.Collections;
using Common.Localization;
using Main.UI;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace PlayModeTests
{
    /// <summary>
    /// 启动期设置面板（SettingsPanel）：三个开关的切换、回调携带最新值、外部同步不触发回调、
    /// 显隐与单例。
    /// </summary>
    public class SettingsPanelTests
    {
        private GameObject _root;
        private SettingsPanel _panel;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            Localization.ResetForTests();
            Localization.Init();
            DefaultLocalization.Register();

            _root = new GameObject("[SettingsPanelTestRoot]");
            _panel = SettingsPanel.Ensure(_root.transform);
            _panel.SetValues(true, true, true);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            // 清掉回调，避免面板常驻时上一个用例的 lambda 还挂着
            if (_panel != null)
            {
                _panel.SetOnChanged(null);
            }

            Localization.ResetForTests();
            yield return null;
        }

        [Test]
        public void Ensure_IsIdempotent()
        {
            var second = SettingsPanel.Ensure(_root.transform);

            Assert.AreSame(_panel, second, "多次 Ensure 应返回同一个实例");
        }

        [Test]
        public void Defaults_AllOn()
        {
            Assert.IsTrue(_panel.Music);
            Assert.IsTrue(_panel.Sfx);
            Assert.IsTrue(_panel.Vibration);
        }

        [Test]
        public void Show_Hide_TogglesVisibility()
        {
            _panel.Show();
            Assert.IsTrue(_panel.gameObject.activeSelf);

            _panel.Hide();
            Assert.IsFalse(_panel.gameObject.activeSelf);
        }

        [Test]
        public void ClickMusicButton_TogglesAndNotifies()
        {
            var calls = 0;
            var last = (music: true, sfx: true, vibration: true);
            var panel = SettingsPanel.Ensure(_root.transform, (m, s, v) =>
            {
                calls++;
                last = (m, s, v);
            });
            panel.SetValues(true, true, true);

            ClickButton(panel, "MusicButton");

            Assert.IsFalse(panel.Music, "点一次应把音乐关掉");
            Assert.AreEqual(1, calls, "改值应回调一次");
            Assert.IsFalse(last.music, "回调应带最新值");
            Assert.IsTrue(last.sfx, "未改的开关保持原值");
        }

        [Test]
        public void ClickSfxAndVibration_AreIndependent()
        {
            var panel = SettingsPanel.Ensure(_root.transform, (_, _, _) => { });
            panel.SetValues(true, true, true);

            ClickButton(panel, "SfxButton");
            ClickButton(panel, "VibrationButton");

            Assert.IsTrue(panel.Music, "只改了音效/震动，音乐应保持开");
            Assert.IsFalse(panel.Sfx);
            Assert.IsFalse(panel.Vibration);
        }

        [Test]
        public void ButtonLabel_ReflectsState()
        {
            _panel.SetValues(false, true, false);

            Assert.AreEqual("关", FindLabelOfButton(_panel, "MusicButton"));
            Assert.AreEqual("开", FindLabelOfButton(_panel, "SfxButton"));
            Assert.AreEqual("关", FindLabelOfButton(_panel, "VibrationButton"));
        }

        [Test]
        public void SetValues_DoesNotNotify()
        {
            var calls = 0;
            var panel = SettingsPanel.Ensure(_root.transform, (_, _, _) => calls++);

            panel.SetValues(false, false, false);

            Assert.AreEqual(0, calls, "外部同步不应触发回调");
            Assert.IsFalse(panel.Music);
        }

        [Test]
        public void LanguageButton_SwitchesLanguageAndRefreshesLabels()
        {
            Assert.AreEqual("zh-CN", Localization.Language);
            Assert.AreEqual("设置", FindText(_panel, "Title"));

            ClickButton(_panel, "LanguageButton");

            Assert.AreEqual("en", Localization.Language, "点一次应切到英文");
            Assert.AreEqual("Settings", FindText(_panel, "Title"), "标题应随语言刷新");
            Assert.AreEqual("Music", FindLabel(_panel, "MusicButton", "MusicRow"), "行标签应随语言刷新");
            Assert.AreEqual("Close", FindLabelOfButton(_panel, "CloseButton"));

            ClickButton(_panel, "LanguageButton");
            Assert.AreEqual("zh-CN", Localization.Language, "再点一次切回中文");
            Assert.AreEqual("设置", FindText(_panel, "Title"));
        }

        [Test]
        public void CloseButton_HidesPanel()
        {
            _panel.Show();
            ClickButton(_panel, "CloseButton");

            Assert.IsFalse(_panel.gameObject.activeSelf);
        }

        // ── 辅助 ──────────────────────────────────────────────────

        private static void ClickButton(SettingsPanel panel, string name)
        {
            var button = FindButton(panel, name);
            Assert.NotNull(button, $"找不到按钮 {name}");
            button.onClick.Invoke();
        }

        private static Button FindButton(SettingsPanel panel, string name)
        {
            foreach (var b in panel.GetComponentsInChildren<Button>(true))
            {
                if (b.name == name)
                {
                    return b;
                }
            }

            return null;
        }

        private static string FindLabel(SettingsPanel panel, string buttonName, string rowName)
        {
            foreach (var t in panel.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (t.name == "Label" && t.transform.parent != null && t.transform.parent.name == rowName)
                {
                    return t.text;
                }
            }

            return null;
        }

        private static string FindLabelOfButton(SettingsPanel panel, string buttonName)
        {
            var button = FindButton(panel, buttonName);
            Assert.NotNull(button);
            foreach (var t in button.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (t.name == "Label")
                {
                    return t.text;
                }
            }

            return null;
        }

        private static string FindText(SettingsPanel panel, string name)
        {
            foreach (var t in panel.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (t.name == name)
                {
                    return t.text;
                }
            }

            return null;
        }

    }
}
