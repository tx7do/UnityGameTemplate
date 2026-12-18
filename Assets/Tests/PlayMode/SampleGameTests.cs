using System.Collections;
using System.Linq;
using HotUpdate.Game;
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

        [SetUp]
        public void SetUp()
        {
            EventBus.Clear();
            SaveSystem.Delete(SaveKey);
            SampleGame.ResetForTests();
        }

        [TearDown]
        public void TearDown()
        {
            EventBus.Clear();
            SaveSystem.Delete(SaveKey);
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
    }
}
