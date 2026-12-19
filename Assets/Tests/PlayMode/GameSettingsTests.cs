using System.Collections;
using HotUpdate.Home;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>
    /// 玩家设置（GameSettings）：默认值、修改落盘、事件广播、重置、与 AudioManager 的开关联动。
    /// </summary>
    public class GameSettingsTests
    {
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            SaveSystem.Delete("player_settings");
            SaveSystem.Delete("audio_settings");
            GameSettings.ResetForTests();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GameSettings.ResetForTests();
            SaveSystem.Delete("player_settings");
            yield return null;
        }

        [Test]
        public void Defaults_AllOn()
        {
            Assert.IsTrue(GameSettings.Vibration);
            Assert.IsTrue(GameSettings.Music);
            Assert.IsTrue(GameSettings.Sfx);
        }

        [Test]
        public void Setter_PersistsToSaveSystem()
        {
            GameSettings.Music = false;
            GameSettings.Sfx = false;
            GameSettings.Vibration = false;

            // 清内存态后重新读盘，验证真的落盘了
            GameSettings.ResetForTests();
            Assert.IsFalse(GameSettings.Music, "音乐开关应持久化为关闭");
            Assert.IsFalse(GameSettings.Sfx, "音效开关应持久化为关闭");
            Assert.IsFalse(GameSettings.Vibration, "震动开关应持久化为关闭");
        }

        [Test]
        public void Setter_SameValue_DoesNotBroadcast()
        {
            var events = 0;
            System.Action<SettingsChanged> handler = _ => events++;
            GameSettings.Changed += handler;

            GameSettings.Music = true; // 本来就是 true
            Assert.AreEqual(0, events, "值没变不应广播事件");

            GameSettings.Music = false;
            Assert.AreEqual(1, events, "值变了应广播一次");
            GameSettings.Changed -= handler;
        }

        [Test]
        public void Setter_BroadcastsSnapshot()
        {
            SettingsChanged received = default;
            var fired = 0;
            System.Action<SettingsChanged> handler = e => { received = e; fired++; };
            GameSettings.Changed += handler;

            GameSettings.Sfx = false;

            Assert.AreEqual(1, fired);
            Assert.IsFalse(received.sfx);
            Assert.IsTrue(received.music, "未改的开关应保持原值");
            GameSettings.Changed -= handler;
        }

        [Test]
        public void ResetToDefaults_RestoresAndPersists()
        {
            GameSettings.Music = false;
            GameSettings.Vibration = false;

            GameSettings.ResetToDefaults();

            Assert.IsTrue(GameSettings.Music);
            Assert.IsTrue(GameSettings.Vibration);
            GameSettings.ResetForTests();
            Assert.IsTrue(GameSettings.Music, "重置结果应落盘");
        }

        [Test]
        public void AudioManager_EffectiveVolume_RespectsSwitches()
        {
            var mgr = AudioManager.Instance;
            mgr.SetVolumes(0.6f, 0.8f);

            Assert.AreEqual(0.6f, mgr.EffectiveBgmVolume, 1e-4f);
            Assert.AreEqual(0.8f, mgr.EffectiveSfxVolume, 1e-4f);

            GameSettings.Music = false;
            Assert.AreEqual(0f, mgr.EffectiveBgmVolume, 1e-4f, "关掉音乐后 BGM 生效音量为 0");

            GameSettings.Sfx = false;
            Assert.AreEqual(0f, mgr.EffectiveSfxVolume, 1e-4f, "关掉音效后 SFX 生效音量为 0");

            GameSettings.ResetToDefaults();
            Assert.AreEqual(0.6f, mgr.EffectiveBgmVolume, 1e-4f, "重新打开后恢复原音量");
        }

        [Test]
        public void Apply_UpdatesValues_PersistsAndBroadcasts()
        {
            var events = 0;
            System.Action<SettingsChanged> handler = _ => events++;
            GameSettings.Changed += handler;

            // 启动期主包设置面板改的值通过 Apply 同步进热更侧
            GameSettings.Apply(music: false, sfx: true, vibration: false);

            Assert.IsFalse(GameSettings.Music);
            Assert.IsTrue(GameSettings.Sfx);
            Assert.IsFalse(GameSettings.Vibration);
            Assert.AreEqual(1, events, "Apply 改动了值应广播一次");

            // 落盘验证：清内存态后重新读盘
            GameSettings.ResetForTests();
            Assert.IsFalse(GameSettings.Music, "Apply 的结果应持久化");
            Assert.IsTrue(GameSettings.Sfx);
            Assert.IsFalse(GameSettings.Vibration);

            GameSettings.Changed -= handler;
        }

        [Test]
        public void Apply_SameValues_DoesNotBroadcast()
        {
            GameSettings.ResetToDefaults();
            var events = 0;
            System.Action<SettingsChanged> handler = _ => events++;
            GameSettings.Changed += handler;

            GameSettings.Apply(music: true, sfx: true, vibration: true);

            Assert.AreEqual(0, events, "值没变不应广播事件");
            GameSettings.Changed -= handler;
        }

        [Test]
        public void AudioManager_PlaySfx_WhenSfxOff_DoesNotThrow()
        {
            GameSettings.Sfx = false;
            Assert.DoesNotThrow(() => AudioManager.Instance.PlaySfx("games/main/Levels/Level1"));
        }

        // ── 门面转发：数据源是 Common.PlayerSettings ─────────────

        [Test]
        public void Facade_ForwardsPlayerSettingsChanges()
        {
            PlayerSettings_ResetForTests();
            var received = default(SettingsChanged);
            var fired = 0;
            System.Action<SettingsChanged> handler = e => { received = e; fired++; };
            GameSettings.Changed += handler;
            try
            {
                // 绕过门面、直接改数据源：门面的事件也要触发
                Common.Settings.PlayerSettings.Music = false;

                Assert.AreEqual(1, fired, "数据源变更应转发给门面订阅者");
                Assert.IsFalse(received.music);
                Assert.IsTrue(received.sfx, "未改的开关保持原值");
            }
            finally
            {
                GameSettings.Changed -= handler;
            }
        }

        [Test]
        public void Facade_ReadsSameDataSource()
        {
            PlayerSettings_ResetForTests();

            // 门面与数据源是同一份数据：改一边，两边读到的都变
            GameSettings.Sfx = false;
            Assert.IsFalse(Common.Settings.PlayerSettings.Sfx);

            Common.Settings.PlayerSettings.Music = false;
            Assert.IsFalse(GameSettings.Music);
        }

        private static void PlayerSettings_ResetForTests()
        {
            SaveSystem.Delete("player_settings");
            Common.Settings.PlayerSettings.ResetForTests();
            GameSettings.ResetForTests();
        }
    }
}
