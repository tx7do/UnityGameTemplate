using System.Collections;
using System.Reflection;
using HotUpdate.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>暂停/继续（GamePause）对 Time.timeScale 与 AudioListener 的影响，以及切后台自动暂停的接线。</summary>
    public class GamePauseTests
    {
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // 每个用例从「未暂停」开始；清掉上一个用例可能残留的监听器
            GamePauseWatcher.Destroy();
            yield return null;
            GamePause.Resume();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GamePause.Resume();
            Time.timeScale = 1f;
            GamePauseWatcher.Destroy();
            yield return null;
        }

        [Test]
        public void Pause_SetsPausedAndFreezesTime()
        {
            GamePause.Pause();

            Assert.IsTrue(GamePause.IsPaused);
            Assert.AreEqual(0f, Time.timeScale);
            Assert.IsTrue(AudioListener.pause);
        }

        [Test]
        public void Resume_RestoresTime()
        {
            GamePause.Pause();

            GamePause.Resume();

            Assert.IsFalse(GamePause.IsPaused);
            Assert.AreEqual(1f, Time.timeScale);
            Assert.IsFalse(AudioListener.pause);
        }

        [Test]
        public void Pause_Twice_IsIdempotent()
        {
            GamePause.Pause();
            GamePause.Pause();

            Assert.IsTrue(GamePause.IsPaused);
            Assert.AreEqual(0f, Time.timeScale);
        }

        [Test]
        public void Resume_WithoutPause_IsIdempotent()
        {
            GamePause.Resume();
            GamePause.Resume();

            Assert.IsFalse(GamePause.IsPaused);
            Assert.AreEqual(1f, Time.timeScale);
        }

        [Test]
        public void Toggle_FlipsState()
        {
            Assert.IsFalse(GamePause.IsPaused);

            GamePause.Toggle();
            Assert.IsTrue(GamePause.IsPaused);

            GamePause.Toggle();
            Assert.IsFalse(GamePause.IsPaused);
        }

        [UnityTest]
        public IEnumerator Watcher_Ensure_IsIdempotent()
        {
            GamePauseWatcher.Ensure();
            GamePauseWatcher.Ensure();
            yield return null;

            var watchers = Object.FindObjectsByType<GamePauseWatcher>(FindObjectsSortMode.None);
            Assert.AreEqual(1, watchers.Length, "Ensure 应只创建一个监听器");
        }

        [Test]
        public void Watcher_OnApplicationPauseTrue_Pauses()
        {
            GamePauseWatcher.Ensure();

            InvokeWatcher("OnApplicationPause", true);

            Assert.IsTrue(GamePause.IsPaused, "切到后台应自动暂停");
            Assert.AreEqual(0f, Time.timeScale);
        }

        [Test]
        public void Watcher_OnApplicationPauseFalse_DoesNotAutoResume()
        {
            GamePauseWatcher.Ensure();
            InvokeWatcher("OnApplicationPause", true);

            InvokeWatcher("OnApplicationPause", false);

            Assert.IsTrue(GamePause.IsPaused, "回前台不自动恢复（避免玩家回来就被打死）");
        }

        [Test]
        public void Watcher_OnApplicationFocusLost_Pauses()
        {
            GamePauseWatcher.Ensure();

            InvokeWatcher("OnApplicationFocus", false);

            Assert.IsTrue(GamePause.IsPaused, "失焦应自动暂停");
        }

        [UnityTest]
        public IEnumerator Watcher_Destroy_RemovesWatcher()
        {
            GamePauseWatcher.Ensure();

            GamePauseWatcher.Destroy();
            // Destroy 在帧末才真正销毁对象，等一帧再验证
            yield return null;

            Assert.AreEqual(0, Object.FindObjectsByType<GamePauseWatcher>(FindObjectsSortMode.None).Length);
        }

        /// <summary>
        /// 反射调用 MonoBehaviour 的私有生命周期方法：Editor/测试环境不会自动收到
        /// 平台回调（OnApplicationPause / OnApplicationFocus）。
        /// </summary>
        private static void InvokeWatcher(string method, bool value)
        {
            var watcher = Object.FindFirstObjectByType<GamePauseWatcher>();
            Assert.NotNull(watcher, "GamePauseWatcher 未创建");
            var m = typeof(GamePauseWatcher).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(m, $"GamePauseWatcher 缺少 {method}");
            m.Invoke(watcher, new object[] { value });
        }
    }
}
