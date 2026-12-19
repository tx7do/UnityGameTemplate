using System.Collections;
using Common.Localization;
using Common.UI;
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

        [UnityTest]
        public IEnumerator Ensure_LoadsValuesFromSaveSlotZero()
        {
            // 热更侧 GameSettings 走 SaveSystem 落 persistentDataPath/save/player_settings.json（槽 0）；
            // 启动期面板必须读同一个文件，否则「启动期改的设置」和「游戏里读到的设置」对不上。
            var saveDir = System.IO.Path.Combine(Application.persistentDataPath, "save");
            var path = System.IO.Path.Combine(saveDir, "player_settings.json");
            System.IO.Directory.CreateDirectory(saveDir);
            System.IO.File.WriteAllText(path, "{\"music\":false,\"sfx\":true,\"vibration\":false}");

            // 先销毁旧面板（根对象 + 面板自身都要销毁，否则子对象还活着 _instance 不会清空）
            // 并等一帧（Destroy 帧末生效），让 Ensure 走新建分支重新读盘
            _panel.SetOnChanged(null);
            Object.Destroy(_root);
            Object.Destroy(_panel.gameObject);
            yield return null;

            _root = new GameObject("[SettingsPanelTestRoot2]");
            _panel = SettingsPanel.Ensure(_root.transform);

            Assert.IsFalse(_panel.Music, "存档里音乐是关的，面板应读出来");
            Assert.IsTrue(_panel.Sfx);
            Assert.IsFalse(_panel.Vibration, "存档里震动是关的，面板应读出来");

            System.IO.File.Delete(path);
            // 还原默认状态，避免影响下一个用例
            _panel.SetValues(true, true, true);
        }

        [Test]
        public void CloseButton_HidesPanel()
        {
            _panel.Show();
            ClickButton(_panel, "CloseButton");

            Assert.IsFalse(_panel.gameObject.activeSelf);
        }

        // ── 新增行：帧率上限 / 缓存清理 ──────────────────────────

        [UnityTest]
        public IEnumerator FrameRateButton_CyclesThroughSupportedRates()
        {
            Common.Settings.PlayerSettings.ResetForTests();
            Common.Settings.PlayerSettings.Load();
            Common.Settings.PlayerSettings.TargetFrameRate = 60;
            _panel.Show();
            yield return null;

            ClickButton(_panel, "FrameRateButton");
            Assert.AreEqual(120, Common.Settings.PlayerSettings.TargetFrameRate, "60 → 120");

            ClickButton(_panel, "FrameRateButton");
            Assert.AreEqual(30, Common.Settings.PlayerSettings.TargetFrameRate, "120 → 30");

            ClickButton(_panel, "FrameRateButton");
            Assert.AreEqual(60, Common.Settings.PlayerSettings.TargetFrameRate, "30 → 60（循环）");

            Common.Settings.PlayerSettings.TargetFrameRate = Common.Settings.PlayerSettings.DefaultFrameRate;
        }

        [Test]
        public void FrameRateLabel_ReflectsCurrentRate()
        {
            Common.Settings.PlayerSettings.ResetForTests();
            Common.Settings.PlayerSettings.Load();
            Common.Settings.PlayerSettings.TargetFrameRate = 120;
            _panel.Show();

            Assert.AreEqual("120", FindLabelOfButton(_panel, "FrameRateButton"));
            Assert.AreEqual("帧率上限", FindLabel(_panel, "FrameRateButton", "FrameRateRow"));

            Common.Settings.PlayerSettings.TargetFrameRate = Common.Settings.PlayerSettings.DefaultFrameRate;
        }

        [UnityTest]
        public IEnumerator CacheRow_HiddenByDefault_ShowsWithOption_ArmDoesNotClear()
        {
            var cacheRow = _panel.transform.Find("SettingsCanvas/Panel/CacheRow");
            Assert.NotNull(cacheRow, "应构建缓存行");

            // 面板是常驻单例，容器可能已经开过缓存行：先显式关掉，验证开关行为本身
            _panel.SetCacheOptions(showCache: false);
            _panel.Show();
            yield return null;
            Assert.IsFalse(cacheRow.gameObject.activeSelf, "SetCacheOptions(false) 后应隐藏");

            _panel.SetCacheOptions(showCache: true);
            Assert.IsTrue(cacheRow.gameObject.activeSelf);

            // 第一次点只是「上膛」：按钮文案变成确认，缓存不能被清掉
            var dataDir = System.IO.Path.Combine(Application.persistentDataPath, "Data");
            var existed = System.IO.Directory.Exists(dataDir);
            ClickButton(_panel, "CacheButton");
            Assert.AreEqual("确认清理？", FindLabelOfButton(_panel, "CacheButton"));
            Assert.AreEqual(existed, System.IO.Directory.Exists(dataDir), "上膛不应清缓存");

            _panel.SetCacheOptions(showCache: false);
            Assert.IsFalse(cacheRow.gameObject.activeSelf);
            yield return null;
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
