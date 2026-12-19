using System;
using System.IO;
using Common.Settings;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace EditorTests
{
    /// <summary>
    /// 全局玩家设置（Common.PlayerSettings）：默认值、落盘、Apply、帧率归一化、变更事件。
    /// 直接读写真实的 save/player_settings.json，用例前后清理。
    /// </summary>
    public class PlayerSettingsTests
    {
        [SetUp]
        public void SetUp()
        {
            PlayerSettings.ResetForTests();
            if (File.Exists(PlayerSettings.FilePath))
            {
                File.Delete(PlayerSettings.FilePath);
            }
        }

        [TearDown]
        public void TearDown()
        {
            PlayerSettings.ResetForTests();
            if (File.Exists(PlayerSettings.FilePath))
            {
                File.Delete(PlayerSettings.FilePath);
            }
        }

        [Test]
        public void Defaults_AllOnAnd60Fps()
        {
            Assert.IsTrue(PlayerSettings.Music);
            Assert.IsTrue(PlayerSettings.Sfx);
            Assert.IsTrue(PlayerSettings.Vibration);
            Assert.AreEqual(PlayerSettings.DefaultFrameRate, PlayerSettings.TargetFrameRate);
        }

        [Test]
        public void Setter_PersistsToDisk()
        {
            PlayerSettings.Music = false;
            PlayerSettings.TargetFrameRate = 30;

            PlayerSettings.ResetForTests(); // 清内存态，强迫重读盘

            Assert.IsFalse(PlayerSettings.Music, "音乐开关应持久化");
            Assert.AreEqual(30, PlayerSettings.TargetFrameRate, "帧率上限应持久化");
        }

        [Test]
        public void Setter_SameValue_DoesNotBroadcast()
        {
            var events = 0;
            PlayerSettings.Changed += () => events++;

            PlayerSettings.Music = true; // 本来就是 true

            Assert.AreEqual(0, events, "值没变不应广播");
        }

        [Test]
        public void Setter_Change_Broadcasts()
        {
            var events = 0;
            PlayerSettings.Changed += () => events++;

            PlayerSettings.Sfx = false;
            PlayerSettings.Vibration = false;

            Assert.AreEqual(2, events, "每次真实变更广播一次");
        }

        [Test]
        public void Apply_OnlyPersistsChangedValues()
        {
            PlayerSettings.Apply(music: false, sfx: true, vibration: true);
            var events = 0;
            PlayerSettings.Changed += () => events++;

            PlayerSettings.Apply(music: false, sfx: true, vibration: true); // 与当前一致

            Assert.AreEqual(0, events, "全部相同不应广播");

            PlayerSettings.Apply(music: true, sfx: false, vibration: true, frameRate: 120);

            Assert.AreEqual(1, events);
            Assert.IsTrue(PlayerSettings.Music);
            Assert.IsFalse(PlayerSettings.Sfx);
            Assert.AreEqual(120, PlayerSettings.TargetFrameRate);
        }

        [Test]
        public void NormalizeFrameRate_UnknownFallsBackToDefault()
        {
            Assert.AreEqual(60, PlayerSettings.NormalizeFrameRate(0));
            Assert.AreEqual(60, PlayerSettings.NormalizeFrameRate(75));
            Assert.AreEqual(30, PlayerSettings.NormalizeFrameRate(30));
            Assert.AreEqual(120, PlayerSettings.NormalizeFrameRate(120));
        }

        [Test]
        public void CorruptedFile_FallsBackToDefaults()
        {
            // 设置文件损坏（写一半被杀进程、磁盘坏块）不应让启动失败——回退默认值
            Directory.CreateDirectory(Path.GetDirectoryName(PlayerSettings.FilePath));
            File.WriteAllText(PlayerSettings.FilePath, "{ not json");

            LogAssert.Expect(LogType.Warning,
                new System.Text.RegularExpressions.Regex(@"读取设置失败"));

            PlayerSettings.ResetForTests();
            Assert.IsTrue(PlayerSettings.Music, "损坏的设置文件应回退默认值而不是抛异常");
            Assert.AreEqual(PlayerSettings.DefaultFrameRate, PlayerSettings.TargetFrameRate);
        }

        [Test]
        public void Reload_PicksUpExternalChanges()
        {
            PlayerSettings.Load();
            PlayerSettings.Music = false;

            // 模拟另一个进程（或热更前的主包）改了文件
            PlayerSettings.ResetForTests();
            PlayerSettings.Load();
            PlayerSettings.Vibration = false;
            PlayerSettings.TargetFrameRate = 30;

            PlayerSettings.Reload();

            // Reload 后读回的是磁盘上的完整状态
            Assert.IsFalse(PlayerSettings.Music);
            Assert.IsFalse(PlayerSettings.Vibration);
            Assert.AreEqual(30, PlayerSettings.TargetFrameRate);
        }

        [Test]
        public void File_LivesInSaveRoot_DoesNotFollowSlots()
        {
            StringAssert.Contains("save", PlayerSettings.FilePath);
            Assert.AreEqual(
                Path.Combine(Application.persistentDataPath, "save", "player_settings.json"),
                PlayerSettings.FilePath);
        }
    }
}
