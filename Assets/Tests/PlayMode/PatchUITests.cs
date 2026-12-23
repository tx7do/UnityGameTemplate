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
    /// <summary>热更流程界面（PatchUI）的显示/隐藏、步骤文本、进度与重试按钮行为。</summary>
    public class PatchUITests
    {
        private GameObject _host;
        private PatchUI _ui;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            Localization.ResetForTests();
            Localization.Init();
            DefaultLocalization.Register();

            _host = new GameObject("[PatchUITestHost]");
            _ui = PatchUI.Create(_host.transform);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_host != null)
            {
                Object.Destroy(_host);
            }

            Localization.ResetForTests();
            yield return null;
        }

        [Test]
        public void Create_BuildsHierarchy()
        {
            Assert.NotNull(_ui.GetComponentInChildren<Canvas>());
            Assert.NotNull(_ui.GetComponentInChildren<CanvasScaler>());
            Assert.NotNull(_ui.GetComponentInChildren<GraphicRaycaster>());
        }

        [Test]
        public void SetStep_UpdatesStatusText()
        {
            _ui.SetStep("正在获取游戏清单…");

            var status = FindText("Status");
            Assert.NotNull(status);
            Assert.AreEqual("正在获取游戏清单…", status.text);
        }

        [Test]
        public void SetProgress_UpdatesTargetAndPercent()
        {
            _ui.SetProgress(0.5f);

            // Update 里用 MoveTowards 追目标，跑几帧后百分比应接近 50%
            for (var i = 0; i < 60; i++)
            {
                _ui.SendMessage("Update", SendMessageOptions.DontRequireReceiver);
            }

            var percent = FindText("Percent");
            Assert.NotNull(percent);
            Assert.AreEqual("50%", percent.text);
        }

        [Test]
        public void SetProgress_ClampsOutOfRange()
        {
            _ui.SetProgress(2f);
            for (var i = 0; i < 120; i++)
            {
                _ui.SendMessage("Update", SendMessageOptions.DontRequireReceiver);
            }

            Assert.AreEqual("100%", FindText("Percent").text);
        }

        [Test]
        public void SetIndeterminate_ShowsWaitText()
        {
            _ui.SetIndeterminate();
            _ui.SendMessage("Update", SendMessageOptions.DontRequireReceiver);

            Assert.AreEqual("请稍候…", FindText("Percent").text);
        }

        [Test]
        public void SetVersions_ShowsAppAndHotVersion()
        {
            _ui.SetVersions("1.2.0", "20261030");

            Assert.AreEqual("App 1.2.0  |  热更 20261030", FindText("Version").text);
        }

        [Test]
        public void SetEnvironment_AppendsToVersionLine_AndSwitchesWithLanguage()
        {
            _ui.SetVersions("1.2.0", "20261030");
            _ui.SetEnvironment("prod");

            Assert.AreEqual("App 1.2.0  |  热更 20261030  |  prod", FindText("Version").text,
                "配置了环境名时版本行应带上环境");

            Localization.Language = "en";
            Assert.AreEqual("App 1.2.0  |  Hot 20261030  |  prod", FindText("Version").text,
                "切语言后环境名保留");

            _ui.SetEnvironment(null);
            Localization.Language = "zh-CN";
            Assert.AreEqual("App 1.2.0  |  热更 20261030", FindText("Version").text,
                "清掉环境名后回到普通版本行");
        }

        [Test]
        public void SetVersions_NullHot_ShowsBuiltin()
        {
            _ui.SetVersions("1.2.0", null);

            Assert.AreEqual("App 1.2.0  |  热更 内置", FindText("Version").text);
        }

        [Test]
        public void SettingsButton_HiddenByDefault()
        {
            var button = FindButton("SettingsButton");

            Assert.NotNull(button, "应创建右上角设置按钮");
            Assert.IsFalse(button.gameObject.activeSelf, "没挂回调时设置按钮应隐藏");
        }

        [Test]
        public void ShowSettingsButton_ShowsAndInvokesCallback()
        {
            var clicked = 0;
            _ui.ShowSettingsButton(() => clicked++);
            var button = FindButton("SettingsButton");

            Assert.IsTrue(button.gameObject.activeSelf, "挂上回调后设置按钮应显示");
            button.onClick.Invoke();
            Assert.AreEqual(1, clicked, "点击设置按钮应回调一次");

            _ui.ShowSettingsButton(null);
            Assert.IsFalse(button.gameObject.activeSelf, "回调置空后设置按钮应隐藏");
        }

        [Test]
        public void LanguageChanged_RefreshesButtonLabelsAndVersion()
        {
            _ui.SetVersions("1.2.0", null);

            Localization.Language = "en";

            var retry = FindButton("RetryButton");
            var settings = FindButton("SettingsButton");
            Assert.AreEqual("Retry", retry.GetComponentInChildren<TextMeshProUGUI>().text);
            Assert.AreEqual("Settings", settings.GetComponentInChildren<TextMeshProUGUI>().text);
            Assert.AreEqual("App 1.2.0  |  Hot Builtin", FindText("Version").text,
                "版本行也应随语言刷新（含热更内置文案）");
        }

        [Test]
        public void SetStepKey_UsesLocalizedTextWithArgs()
        {
            _ui.SetStepKey("ui.patch.step.enterGame", "示例游戏");

            Assert.AreEqual("进入 示例游戏…", FindText("Status").text);

            Localization.Language = "en";
            Assert.AreEqual("Entering 示例游戏…", FindText("Status").text, "切语言后步骤文案应重新取");

            Localization.Language = "zh-CN";
            Assert.AreEqual("进入 示例游戏…", FindText("Status").text);
        }

        [Test]
        public void SetStepKey_UnknownKey_FallsBackToKey()
        {
            _ui.SetStepKey("ui.not.registered");

            Assert.AreEqual("ui.not.registered", FindText("Status").text);
        }

        [Test]
        public void SetStepKey_FormatArgsMismatch_FallsBackToPatternNotThrow()
        {
            // 文案带 {1} 但只给了一个参数：string.Format 抛 FormatException，
            // 应回退成原始文案而不是崩——换语言改文案时参数个数变了不至于白屏
            _ui.SetStepKey("ui.patch.step.appTooOld.message", "1.0.0");

            Assert.AreEqual("当前 App 版本 {0} 低于要求的最低版本 {1}，请更新 App 后重试。",
                FindText("Status").text, "参数不匹配应回退原文案");
        }

        [Test]
        public void SetStep_Literal_IsNotRefreshedOnLanguageChange()
        {
            _ui.SetStep("自定义步骤");

            Localization.Language = "en";

            Assert.AreEqual("自定义步骤", FindText("Status").text, "字面量步骤不随语言变化");
        }

        [Test]
        public void ShowRetry_ShowsMessageAndButton_InvokesCallback()
        {
            var clicked = 0;
            _ui.ShowRetry("出错了", () => clicked++);

            Assert.AreEqual("出错了", FindText("Status").text);
            var button = FindButton("RetryButton");
            Assert.NotNull(button);
            Assert.IsTrue(button.gameObject.activeSelf);

            button.onClick.Invoke();
            Assert.AreEqual(1, clicked, "点重试应回调 onRetry");
        }

        [Test]
        public void ShowRetry_NullMessage_KeepsCurrentStatus()
        {
            _ui.SetStep("正在下载…");

            _ui.ShowRetry(null, () => { });

            Assert.AreEqual("正在下载…", FindText("Status").text, "message 为 null 时保留当前文本");
        }

        [Test]
        public void ShowRetry_NullCallback_HidesButton()
        {
            _ui.ShowRetry("强制更新", null);

            var button = FindButton("RetryButton");
            Assert.IsFalse(button.gameObject.activeSelf, "不可重试时按钮应隐藏");
        }

        [Test]
        public void ShowBlocking_IsRetryWithoutButton()
        {
            _ui.ShowBlocking("请更新 App");

            Assert.AreEqual("请更新 App", FindText("Status").text);
            Assert.IsFalse(FindButton("RetryButton").gameObject.activeSelf);
        }

        [Test]
        public void Hide_ThenShow_TogglesGameObject()
        {
            _ui.Hide();
            Assert.IsFalse(_ui.gameObject.activeSelf);

            _ui.Show();
            Assert.IsTrue(_ui.gameObject.activeSelf);
        }

        // ── 下载统计与「去更新」 ──────────────────────────────────

        [Test]
        public void SetTransfer_FormatsBytesAndSpeed()
        {
            _ui.SetTransfer(1024 * 1024, 3 * 1024 * 1024, 512 * 1024);

            var text = FindText("Transfer").text;
            StringAssert.Contains("1.0 MB", text, "应显示已下载大小");
            StringAssert.Contains("/ 3.0 MB", text, "应显示总大小");
            StringAssert.Contains("KB/s", text, "应显示速度");
        }

        [Test]
        public void SetTransfer_UnknownTotal_ShowsOnlyDownloaded_NoSpeed()
        {
            _ui.SetTransfer(2048, 0, -1f);

            var text = FindText("Transfer").text;
            Assert.AreEqual("2 KB", text, "总大小未知只显示已下载；速度未知不显示");
        }

        [Test]
        public void SetStep_ClearsTransferText()
        {
            _ui.SetTransfer(2048, 4096, 100f);
            _ui.SetStep("换步骤");

            Assert.IsEmpty(FindText("Transfer").text, "换步骤后不应残留上一次的大小/速度");
        }

        [Test]
        public void ShowUpdateButton_TogglesVisibility_AndInvokesCallback()
        {
            var button = FindButton("UpdateButton");
            Assert.IsFalse(button.gameObject.activeSelf, "默认隐藏");

            var clicked = 0;
            _ui.ShowUpdateButton(() => clicked++);
            Assert.IsTrue(button.gameObject.activeSelf);

            button.onClick.Invoke();
            Assert.AreEqual(1, clicked);

            _ui.HideUpdateButton();
            Assert.IsFalse(button.gameObject.activeSelf);
        }

        [Test]
        public void ShowRetry_HidesUpdateButton()
        {
            _ui.ShowUpdateButton(() => { });
            Assert.IsTrue(FindButton("UpdateButton").gameObject.activeSelf);

            _ui.ShowRetry("失败", () => { });

            Assert.IsFalse(FindButton("UpdateButton").gameObject.activeSelf,
                "进入重试状态时「去更新」应收起（两者占据同一位置）");
        }

        [Test]
        public void RetryButton_StartsHidden_AndHidesOnClickOrProgress()
        {
            var button = FindButton("RetryButton");
            Assert.IsFalse(button.gameObject.activeSelf, "启动首帧不应露出重试按钮");

            var clicks = 0;
            _ui.ShowRetry("失败", () => clicks++);
            Assert.IsTrue(button.gameObject.activeSelf);

            button.onClick.Invoke();
            Assert.AreEqual(1, clicks);
            Assert.IsFalse(button.gameObject.activeSelf, "点击重试后应立即隐藏按钮防连点");

            _ui.ShowRetry("再次失败", () => clicks++);
            _ui.SetStep("正在加载…");
            Assert.IsFalse(button.gameObject.activeSelf, "回到正常步骤时应隐藏重试按钮");

            _ui.ShowRetry("再次失败", () => clicks++);
            _ui.SetStepKey("ui.patch.step.enterGame", "示例游戏");
            Assert.IsFalse(button.gameObject.activeSelf, "SetStepKey 时也应隐藏重试按钮");

            _ui.ShowRetry("再次失败", () => clicks++);
            _ui.SetProgress(0.5f);
            Assert.IsFalse(button.gameObject.activeSelf, "SetProgress 时应隐藏重试按钮");

            _ui.ShowRetry("再次失败", () => clicks++);
            _ui.SetIndeterminate();
            Assert.IsFalse(button.gameObject.activeSelf, "SetIndeterminate 时应隐藏重试按钮");
        }

        // ── 辅助 ──────────────────────────────────────────────────

        private TextMeshProUGUI FindText(string name)
        {
            foreach (var t in _ui.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (t.name == name)
                {
                    return t;
                }
            }

            return null;
        }

        private Button FindButton(string name)
        {
            foreach (var b in _ui.GetComponentsInChildren<Button>(true))
            {
                if (b.name == name)
                {
                    return b;
                }
            }

            return null;
        }
    }
}
