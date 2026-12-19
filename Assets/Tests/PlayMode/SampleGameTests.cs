using System.Collections;
using System.Linq;
using Common.Localization;
using HotUpdate.Home;
using Main.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>
    /// 最小可玩示例（SampleGame）的 PlayMode 验证：加分 → 发事件 → 存档落盘 → 读回。
    ///
    /// 不依赖 Addressables 场景，只测数据链路与事件，切关卡由 HotUpdateFlowSmokeTests 覆盖。
    /// </summary>
    public class SampleGameTests
    {
        private const string SaveKey = "sample_game";

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // 先清语言再等一帧：等上一用例的常驻 UI 收到 LanguageChanged 把文案刷回中文，
            // 再进用例（否则上一用例切到 en 后残留在界面上的英文会被本用例看到）
            Localization.ResetForTests();
            Localization.Init();
            DefaultLocalization.Register();
            EventBus.Clear();
            SaveSystem.ResetForTests();
            SaveSystem.Delete(SaveKey);
            SaveSystem.DeleteSlot(1);
            SampleGame.ResetForTests();

            // 上一用例的常驻 UI（[SampleGameUI]）可能还活着：清空 EventBus 后它已经掉订阅，
            // 但 Awake 不会重跑，所以这里把它销毁，让下一用例的 SampleGame.Enter() 重新建一个
            // 带完整订阅的 UI。不这么做的话，用例顺序一变就会出现「UI 在但收不到事件」。
            var stale = GameObject.Find("[SampleGameUI]");
            if (stale != null)
            {
                Object.Destroy(stale);
            }

            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Localization.ResetForTests();
            yield return null;
            EventBus.Clear();
            SaveSystem.ResetForTests();
            SaveSystem.Delete(SaveKey);
            SaveSystem.DeleteSlot(1);
        }

        [Test]
        public void AddScore_IncrementsAndPersists()
        {
            SampleGame.AddScore();
            SampleGame.AddScore();

            Assert.AreEqual(2, SampleGame.State.score);
            Assert.IsTrue(SaveSystem.Has(SaveKey), "加分后应落盘");

            var loaded = SaveSystem.Load<SampleState>(SaveKey);
            Assert.NotNull(loaded);
            Assert.AreEqual(2, loaded.score);
        }

        [Test]
        public void AddScore_PublishesScoreChangedEvent()
        {
            var received = -1;
            EventBus.Subscribe<SampleEvents.ScoreChanged>(e => received = e.score);

            SampleGame.AddScore();

            Assert.AreEqual(1, received);
        }

        [Test]
        public void AddScore_Unsubscribed_DoesNotNotify()
        {
            var count = 0;
            void Handler(SampleEvents.ScoreChanged e) => count++;
            EventBus.Subscribe<SampleEvents.ScoreChanged>(Handler);
            EventBus.Unsubscribe<SampleEvents.ScoreChanged>(Handler);

            SampleGame.AddScore();

            Assert.AreEqual(0, count);
        }

        [Test]
        public void State_WithoutSave_ReturnsDefaults()
        {
            var state = SampleGame.State;

            Assert.AreEqual(0, state.score);
            Assert.AreEqual(0, state.levelIndex);
        }

        [Test]
        public void NextLevel_CyclesBetweenTwoLevels()
        {
            SampleGame.State.levelIndex = 0;

            // NextLevel 会切关卡（Addressables 异步加载）；只断言数据部分
            SampleGame.NextLevel();
            Assert.AreEqual(1, SampleGame.State.levelIndex);

            SampleGame.NextLevel();
            Assert.AreEqual(0, SampleGame.State.levelIndex);
        }

        [Test]
        public void ResetProgress_ClearsScoreAndLevel()
        {
            SampleGame.State.score = 9;
            SampleGame.State.levelIndex = 1;

            // ResetProgress 会切回第一关（Addressables 加载）；这里只关心数据复位，
            // 用协程跑完再断言，避免场景加载异步干扰。
            SampleGame.ResetProgress();

            Assert.AreEqual(0, SampleGame.State.score);
            Assert.AreEqual(0, SampleGame.State.levelIndex);

            var loaded = SaveSystem.Load<SampleState>(SaveKey);
            Assert.NotNull(loaded);
            Assert.AreEqual(0, loaded.score);
        }

        [UnityTest]
        public IEnumerator Enter_LoadsFirstLevelAndCreatesUi()
        {
            // 进入示例玩法会异步加载 Level1 场景并创建 LevelView（Canvas + 按钮）
            SampleGame.Enter();

            // 等场景加载完成（LevelView 的 OnSceneLoaded 会再刷新一次）
            yield return new WaitForSecondsRealtime(1.5f);

            var view = GameObject.Find("[SampleGameUI]");
            Assert.NotNull(view, "示例 UI 应已创建");
            Assert.NotNull(view.GetComponent<LevelView>());
            Assert.NotNull(view.GetComponentInChildren<Canvas>(), "示例 UI 应有 Canvas");

            // 关卡场景里的 LevelMarker 应被加载出来（证明 Addressables 关卡加载成功）
            var marker = Object.FindFirstObjectByType<LevelMarker>();
            Assert.NotNull(marker, "Level1 场景应包含 LevelMarker");
            Assert.AreEqual("第一关", marker.levelName);

            // 分数文案随事件刷新：Enter 幂等，会按当前存档刷新分数文本
            var scoreText = view.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true)
                .FirstOrDefault(t => t.name == "Score");
            Assert.NotNull(scoreText, "示例 UI 应有分数文本");

            SampleGame.AddScore();
            SampleGame.Enter();
            Assert.IsTrue(scoreText.text.Contains(SampleGame.State.score.ToString()),
                $"加分后分数文本应刷新，实际: {scoreText.text}");
        }

        [UnityTest]
        public IEnumerator LanguageChanged_RefreshesSampleUiTexts()
        {
            SampleGame.Enter();
            yield return new WaitForSecondsRealtime(1.5f);

            var view = GameObject.Find("[SampleGameUI]");
            Assert.NotNull(view);

            var hint = view.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true)
                .FirstOrDefault(t => t.name == "Hint");
            Assert.NotNull(hint, "示例 UI 应有底部提示");
            // 注意：SetUp 里 ResetForTests 会把语言重置为 zh-CN 但不广播事件，
            // 所以这里不假设当前界面是中文，只验证「切到 en 后文案跟着变、切回 zh-CN 后变回来」。
            Localization.Language = "en";

            Assert.AreEqual("Esc for menu · progress auto-saved", hint.text, "底部提示应随语言刷新");
            var add = view.GetComponentsInChildren<UnityEngine.UI.Button>(true)
                .FirstOrDefault(b => b.name == "AddButton");
            Assert.NotNull(add);
            Assert.AreEqual("Add 1", add.GetComponentInChildren<TMPro.TextMeshProUGUI>().text,
                "按钮文案应随语言刷新");

            Localization.Language = "zh-CN";

            Assert.AreEqual("Esc 打开菜单 · 进度自动存档", hint.text, "切回中文应恢复原文案");
            Assert.AreEqual("加一分", add.GetComponentInChildren<TMPro.TextMeshProUGUI>().text,
                "按钮文案也应切回中文");
        }

        [UnityTest]
        public IEnumerator AddButton_IncrementsScore()
        {
            SampleGame.Enter();
            yield return new WaitForSecondsRealtime(1.5f);

            var view = GameObject.Find("[SampleGameUI]");
            Assert.NotNull(view);

            var button = view.GetComponentsInChildren<UnityEngine.UI.Button>(true)
                .FirstOrDefault(b => b.name == "AddButton");
            Assert.NotNull(button, "示例 UI 应有加一分按钮");

            var before = SampleGame.State.score;
            button.onClick.Invoke();

            Assert.AreEqual(before + 1, SampleGame.State.score, "点按钮应加一分");
        }

        [UnityTest]
        public IEnumerator NextLevelButton_SwitchesToSecondLevel()
        {
            SampleGame.Enter();
            yield return new WaitForSecondsRealtime(1.5f);

            var view = GameObject.Find("[SampleGameUI]");
            var button = view.GetComponentsInChildren<UnityEngine.UI.Button>(true)
                .FirstOrDefault(b => b.name == "NextLevelButton");
            Assert.NotNull(button, "示例 UI 应有下一关按钮");

            button.onClick.Invoke();
            yield return new WaitForSecondsRealtime(1.5f);

            Assert.AreEqual(1, SampleGame.State.levelIndex);
            Assert.AreEqual("第二关", Object.FindFirstObjectByType<LevelMarker>().levelName);
        }

        [Test]
        public void SwitchSlot_LoadsThatSlotsSave()
        {
            // 槽 0 存 2 分，槽 1 存 0 分
            SampleGame.AddScore();
            SampleGame.AddScore();
            Assert.AreEqual(2, SampleGame.State.score);

            SaveSystem.Save(1, SaveKey, new SampleState { score = 7, levelIndex = 1 });

            SampleGame.SwitchSlot(1);

            Assert.AreEqual(1, SampleGame.ActiveSlot);
            Assert.AreEqual(7, SampleGame.State.score, "换槽后应读到槽 1 的存档");
            Assert.AreEqual(1, SampleGame.State.levelIndex);

            SampleGame.SwitchSlot(0);
            Assert.AreEqual(2, SampleGame.State.score, "切回槽 0 应读回原档");
        }

        [Test]
        public void SwitchSlot_EmptySlot_StartsFromDefaults()
        {
            SampleGame.AddScore();
            SampleGame.AddScore();

            SampleGame.SwitchSlot(1);

            Assert.AreEqual(0, SampleGame.State.score, "空槽应是一份全新存档");
            Assert.AreEqual(0, SampleGame.State.levelIndex);
        }

        [Test]
        public void SwitchSlot_WrapsAroundAtMaxSlot()
        {
            // 槽位是 0..MaxSlot 循环：99 的下一槽应回到 0（以前被钳制在 99 卡住）
            SampleGame.SwitchSlot(SaveSystem.MaxSlot);
            Assert.AreEqual(SaveSystem.MaxSlot, SampleGame.ActiveSlot);

            SampleGame.SwitchSlot(SampleGame.ActiveSlot + 1);
            Assert.AreEqual(0, SampleGame.ActiveSlot, "最大槽的下一槽应循环回默认槽");
        }

        [UnityTest]
        public IEnumerator SlotButton_ShowsCurrentSlot()
        {
            SampleGame.Enter();
            yield return new WaitForSecondsRealtime(1.5f);

            var view = GameObject.Find("[SampleGameUI]");
            Assert.NotNull(view);
            Assert.AreEqual(1, EventBus.Count<SampleEvents.ScoreChanged>(), "示例 UI 应已订阅分数事件");

            var slot = view.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true)
                .FirstOrDefault(t => t.name == "Label" && t.transform.parent != null &&
                                     t.transform.parent.name == "SlotButton");
            Assert.NotNull(slot, "示例 UI 应有存档槽按钮");
            Assert.AreEqual("存档 0", slot.text);


            SampleGame.SwitchSlot(2);
            yield return null;

            Assert.AreEqual("存档 2", slot.text, "切槽后按钮文案应跟着刷新");
        }
    }
}
