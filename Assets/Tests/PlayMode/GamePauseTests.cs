using HotUpdate.Game;
using NUnit.Framework;
using UnityEngine;

namespace PlayModeTests
{
    /// <summary>暂停/继续（GamePause）对 Time.timeScale 与 AudioListener 的影响。</summary>
    public class GamePauseTests
    {
        [SetUp]
        public void SetUp()
        {
            // 每个用例从「未暂停」开始
            GamePause.Resume();
        }

        [TearDown]
        public void TearDown()
        {
            GamePause.Resume();
            Time.timeScale = 1f;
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
    }
}
