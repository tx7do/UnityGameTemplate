using System.Collections;
using System.Reflection;
using Common.Settings;
using HotUpdate.Home;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>
    /// AudioManager 的 BGM 淡入淡出（PlayBgm 的 fadeSeconds 参数四审才真正实现）。
    ///
    /// 直接反射调用私有的 StartBgm/StopBgm + 运行时构造的 AudioClip：
    /// 不经过 Addressables——工程里没有真实音频资产，用场景地址当音频会被
    /// Addressables 的类型校验拒绝（key 存在但类型是 SceneInstance）。
    /// 加载与缓存路径由 AudioManagerTests 的既有用例覆盖（DoesNotThrow）。
    /// </summary>
    public class AudioManagerFadeTests
    {
        private static readonly MethodInfo StartBgmMethod = typeof(AudioManager).GetMethod(
            "StartBgm", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly MethodInfo StopBgmMethod = typeof(AudioManager).GetMethod(
            "StopBgm", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo BgmField = typeof(AudioManager).GetField(
            "_bgm", BindingFlags.Instance | BindingFlags.NonPublic);

        private AudioClip _clip;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            Assert.NotNull(StartBgmMethod, "AudioManager 缺少 StartBgm");
            Assert.NotNull(StopBgmMethod, "AudioManager 缺少 StopBgm");
            Assert.NotNull(BgmField, "AudioManager 缺少 _bgm");

            SaveSystem.Delete("audio_settings");
            var mgr = AudioManager.Instance;
            mgr.SetVolumes(1f, 1f);
            _clip = AudioClip.Create("ut_fade_beep", 44100, 1, 44100, false);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            var mgr = AudioManager.Instance;
            if (mgr != null)
            {
                mgr.StopBgm();
                mgr.SetVolumes(0.6f, 1f);
            }

            GameSettings.ResetToDefaults();
            if (_clip != null)
            {
                Object.Destroy(_clip);
                _clip = null;
            }

            yield return null;
        }

        private AudioSource Bgm(AudioManager mgr)
        {
            return BgmField.GetValue(mgr) as AudioSource;
        }

        private void StartBgm(AudioManager mgr, float fadeIn)
        {
            StartBgmMethod.Invoke(mgr, new object[] { _clip, fadeIn });
        }

        private void StopBgm(AudioManager mgr, float fadeOut)
        {
            StopBgmMethod.Invoke(mgr, new object[] { fadeOut });
        }

        [UnityTest]
        public IEnumerator StartBgm_WithFade_FadesInToEffectiveVolume()
        {
            var mgr = AudioManager.Instance;
            var bgm = Bgm(mgr);
            var target = mgr.EffectiveBgmVolume;

            StartBgm(mgr, fadeIn: 0.3f);

            // 起步阶段音量应明显低于目标（正在淡入）
            yield return new WaitForSecondsRealtime(0.05f);
            var earlyVolume = bgm.volume;

            // 等淡入完成
            yield return new WaitForSecondsRealtime(1f);

            Assert.IsTrue(bgm.isPlaying, "淡入结束后应在播放");
            Assert.AreEqual(target, bgm.volume, 0.02f, "淡入结束应到达生效音量");
            Assert.Less(earlyVolume, target * 0.5f, "起步音量应明显低于目标（正在渐入）");
        }

        [UnityTest]
        public IEnumerator StartBgm_WithoutFade_PlaysAtFullVolumeImmediately()
        {
            var mgr = AudioManager.Instance;
            var bgm = Bgm(mgr);

            StartBgm(mgr, fadeIn: 0f);
            yield return new WaitForSecondsRealtime(0.05f);

            Assert.IsTrue(bgm.isPlaying);
            Assert.AreEqual(mgr.EffectiveBgmVolume, bgm.volume, 0.02f, "无淡入应立即全音量");
        }

        [UnityTest]
        public IEnumerator StopBgm_WithFade_StopsAfterFadeOut()
        {
            var mgr = AudioManager.Instance;
            var bgm = Bgm(mgr);

            StartBgm(mgr, fadeIn: 0f);
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.IsTrue(bgm.isPlaying);

            StopBgm(mgr, fadeOut: 0.2f);
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.IsTrue(bgm.isPlaying, "淡出过程中应还在播");

            yield return new WaitForSecondsRealtime(0.5f);
            Assert.IsFalse(bgm.isPlaying, "淡出结束应停止");
            Assert.AreEqual(0f, bgm.volume, 0.02f, "淡出后音量归零");
        }

        [UnityTest]
        public IEnumerator StopBgm_WithoutFade_StopsImmediately()
        {
            var mgr = AudioManager.Instance;
            var bgm = Bgm(mgr);

            StartBgm(mgr, fadeIn: 0f);
            yield return new WaitForSecondsRealtime(0.3f);

            StopBgm(mgr, fadeOut: 0f);
            yield return null;

            Assert.IsFalse(bgm.isPlaying, "无淡出应立即停止");
        }
    }
}
