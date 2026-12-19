using System.Collections;
using HotUpdate.Home;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>
    /// GameFlow.UnloadCurrent：退出游戏时把 Additive 加载的关卡场景收干净。
    /// 对应容器侧「返回大厅只卸载入口场景」留下的缺口——关卡场景必须由本类自己卸。
    /// </summary>
    public class GameFlowUnloadTests
    {
        private const string Level1 = "games/main/Levels/Level1";
        private const string Level2 = "games/main/Levels/Level2";

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            LoadingOverlay.Hide();
            yield return null;
        }

        [UnityTest]
        public IEnumerator UnloadCurrent_RemovesLevelScene_AndResetsState()
        {
            GameFlow.LoadLevel(Level1);
            yield return WaitForLevel(Level1);
            Assert.AreEqual(1, CountLevelScenes());

            var unload = GameFlow.UnloadCurrent();
            var deadline = Time.realtimeSinceStartup + 10f;
            while (unload.IsValid() && !unload.IsDone && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.AreEqual(0, CountLevelScenes(), "关卡场景应被卸载");
            Assert.IsNull(GameFlow.CurrentScene, "状态应复位");
            Assert.IsFalse(GameFlow.IsSwitching);
        }

        [UnityTest]
        public IEnumerator UnloadCurrent_WithoutLevel_ReturnsInvalidHandle()
        {
            GameFlow.UnloadCurrent(); // 清掉可能残留的状态

            var unload = GameFlow.UnloadCurrent();

            Assert.IsFalse(unload.IsValid(), "没有已加载的关卡时返回无效句柄");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Restart_WithoutLevel_LogsWarning_DoesNotCrash()
        {
            // 没有任何关卡时重开：打警告并直接返回，不能把流程带崩
            GameFlow.UnloadCurrent();
            yield return null;

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"没有当前关卡可重开"));
            Assert.DoesNotThrow(() => GameFlow.Restart());
            Assert.IsNull(GameFlow.CurrentScene);
        }

        [UnityTest]
        public IEnumerator LoadLevel_AfterUnload_WorksNormally()
        {
            GameFlow.LoadLevel(Level1);
            yield return WaitForLevel(Level1);
            GameFlow.UnloadCurrent();
            yield return new WaitForSecondsRealtime(1f);

            GameFlow.LoadLevel(Level2);
            yield return WaitForLevel(Level2);

            Assert.AreEqual(Level2, GameFlow.CurrentScene);
            Assert.AreEqual(1, CountLevelScenes());
        }

        // ── 辅助 ──────────────────────────────────────────────────

        private static int CountLevelScenes()
        {
            var count = 0;
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.name.StartsWith("Level") && scene.isLoaded)
                {
                    count++;
                }
            }

            return count;
        }

        private static IEnumerator WaitForLevel(string address)
        {
            var deadline = Time.realtimeSinceStartup + 20f;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (GameFlow.CurrentScene == address && !GameFlow.IsSwitching)
                {
                    // 遮罩可能还没收（Hide 在卸载旧关卡后），不阻塞断言
                    yield break;
                }

                yield return null;
            }

            Assert.Fail($"关卡 {address} 未在 20s 内加载完成");
        }
    }
}
