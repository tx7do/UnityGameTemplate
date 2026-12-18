using System.Collections;
using HotUpdate.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>
    /// 关卡切换（GameFlow）的运行时行为：切关 → 遮罩消失 → 关卡场景就绪 → 重开。
    ///
    /// 依赖 Addressables 目录里有 games/main/Levels/Level1|Level2（已随工程提交）；
    /// 切关走 Addressables，Editor 与真机同路径。
    /// </summary>
    public class GameFlowTests
    {
        private const string Level1 = "games/main/Levels/Level1";
        private const string Level2 = "games/main/Levels/Level2";

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            // 清掉可能残留的遮罩与状态，避免影响其它用例
            LoadingOverlay.Hide();
            yield return null;
        }

        [UnityTest]
        public IEnumerator LoadLevel_LoadsSceneAndHidesOverlay()
        {
            GameFlow.LoadLevel(Level1);

            yield return WaitForLevel(Level1);

            Assert.AreEqual(Level1, GameFlow.CurrentScene);
            Assert.NotNull(FindLevelMarker(), "Level1 场景应加载出来");
            Assert.AreEqual("第一关", FindLevelMarker().levelName);
            Assert.IsTrue(IsOverlayHidden(), "加载完成后遮罩应隐藏");
        }

        [UnityTest]
        public IEnumerator LoadLevel_SwitchLevel_UnloadsPrevious()
        {
            GameFlow.LoadLevel(Level1);
            yield return WaitForLevel(Level1);

            GameFlow.LoadLevel(Level2);
            yield return WaitForLevel(Level2);

            Assert.AreEqual(Level2, GameFlow.CurrentScene);
            Assert.AreEqual("第二关", FindLevelMarker().levelName);

            // 旧关卡应已卸载，只剩当前关卡 + 入口场景
            var loadedLevels = 0;
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var name = SceneManager.GetSceneAt(i).name;
                if (name.StartsWith("Level"))
                {
                    loadedLevels++;
                }
            }

            Assert.AreEqual(1, loadedLevels, "同一时间只应有一个关卡场景");
        }

        [UnityTest]
        public IEnumerator LoadLevel_SameLevelTwice_IsIdempotent()
        {
            GameFlow.LoadLevel(Level1);
            yield return WaitForLevel(Level1);

            GameFlow.LoadLevel(Level1);
            yield return new WaitForSecondsRealtime(1.5f);

            Assert.AreEqual(Level1, GameFlow.CurrentScene);
            Assert.NotNull(FindLevelMarker());
            Assert.IsTrue(IsOverlayHidden());
        }

        [UnityTest]
        public IEnumerator LoadLevel_BadAddress_LogsErrorAndHidesOverlay()
        {
            // Addressables 找不到 key 会自己打 Error（InvalidKeyException / ChainOperation failed），
            // 它们由 Addressables 内部异步打出、顺序不保证；GameFlow 自己那条同步打出且必到，
            // 所以只精确断言 GameFlow 的日志，其余用 ignoreFailingMessages 放行。
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[GameFlow\] 场景加载失败"));
            LogAssert.ignoreFailingMessages = true;

            GameFlow.LoadLevel("games/main/Levels/NotExist");
            yield return new WaitForSecondsRealtime(1.5f);

            LogAssert.ignoreFailingMessages = false;
            Assert.IsTrue(IsOverlayHidden(), "加载失败也要收起遮罩，不能卡住");
        }

        [UnityTest]
        public IEnumerator Restart_ReloadsCurrentLevel()
        {
            GameFlow.LoadLevel(Level1);
            yield return WaitForLevel(Level1);

            GameFlow.Restart();
            yield return new WaitForSecondsRealtime(1.5f);

            Assert.AreEqual(Level1, GameFlow.CurrentScene);
            Assert.NotNull(FindLevelMarker());
        }

        // ── 辅助 ──────────────────────────────────────────────────

        private static IEnumerator WaitForLevel(string address)
        {
            var deadline = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (GameFlow.CurrentScene == address && IsOverlayHidden())
                {
                    yield break;
                }

                yield return null;
            }

            Assert.Fail($"关卡 {address} 未在 20s 内加载完成");
        }

        private static bool IsOverlayHidden()
        {
            var go = GameObject.Find("[LoadingOverlay]");
            return go == null || !go.activeSelf;
        }

        private static LevelMarker FindLevelMarker()
        {
            return Object.FindFirstObjectByType<LevelMarker>();
        }
    }
}
