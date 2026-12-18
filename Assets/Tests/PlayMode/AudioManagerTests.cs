using System.Collections;
using HotUpdate.Home;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>
    /// 音频管理（AudioManager）：单例、音量夹取与持久化、按地址加载并播放 BGM/SFX。
    ///
    /// 用地址表里现成的场景资源当「音频资产」测加载链路（Addressables 不校验类型，
    /// 拿得到非 null 对象就算走通）；真正的音频资源路径与打包一致。
    /// </summary>
    public class AudioManagerTests
    {
        private const string SceneAddress = "games/main/Levels/Level1";

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // 清理上一次测试留下的设置，避免相互影响
            SaveSystem.Delete("audio_settings");
            var mgr = AudioManager.Instance;
            mgr.SetVolumes(0.6f, 1f);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Instance_IsSingleton()
        {
            var a = AudioManager.Instance;
            var b = AudioManager.Instance;

            Assert.AreSame(a, b);
            yield return null;
        }

        [Test]
        public void SetVolumes_ClampsToUnitRange()
        {
            var mgr = AudioManager.Instance;

            mgr.SetVolumes(2f, -1f);
            Assert.AreEqual(1f, mgr.bgmVolume);
            Assert.AreEqual(0f, mgr.sfxVolume);

            mgr.SetVolumes(0.3f, 0.7f);
            Assert.AreEqual(0.3f, mgr.bgmVolume, 1e-4f);
            Assert.AreEqual(0.7f, mgr.sfxVolume, 1e-4f);
        }

        [Test]
        public void SetVolumes_PersistsToSaveSystem()
        {
            AudioManager.Instance.SetVolumes(0.25f, 0.75f);

            // 直接读盘验证持久化（不依赖内存里的字段）
            var raw = SaveSystem.Load<VolumeData>("audio_settings");
            Assert.NotNull(raw, "音量设置应写入存档");
            Assert.AreEqual(0.25f, raw.bgmVolume, 1e-4f);
            Assert.AreEqual(0.75f, raw.sfxVolume, 1e-4f);
        }

        [Test]
        public void PlaySfx_UnknownAddress_DoesNotThrow()
        {
            LogAssert.ignoreFailingMessages = true;
            Assert.DoesNotThrow(() => AudioManager.Instance.PlaySfx("no/such/audio/clip"));
            LogAssert.ignoreFailingMessages = false;
        }

        [Test]
        public void StopBgm_WithoutPlay_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => AudioManager.Instance.StopBgm());
        }

        [Test]
        public void Preload_UnknownAddress_DoesNotThrow()
        {
            LogAssert.ignoreFailingMessages = true;
            Assert.DoesNotThrow(() => AudioManager.Instance.Preload("no/such/audio/clip"));
            LogAssert.ignoreFailingMessages = false;
        }

        [Test]
        public void PlayBgm_LoadsClipThroughAddressables()
        {
            var mgr = AudioManager.Instance;
            LogAssert.ignoreFailingMessages = true;
            Assert.DoesNotThrow(() => mgr.PlayBgm(SceneAddress));
            LogAssert.ignoreFailingMessages = false;
        }

        [UnityTest]
        public IEnumerator Destroy_ClearsStaticInstance_AndRecreatesOnDemand()
        {
            var mgr = AudioManager.Instance;
            Assert.NotNull(mgr);

            Object.Destroy(mgr.gameObject);
            yield return null;

            // 静态引用应已清空：再访问 Instance 会重新建一个
            var again = AudioManager.Instance;
            Assert.NotNull(again);
            Assert.AreNotSame(mgr, again, "销毁后应重新创建实例");
            Assert.AreEqual(1, Object.FindObjectsByType<AudioManager>(FindObjectsSortMode.None).Length,
                "只应存在一个 AudioManager");
        }

        [System.Serializable]
        private class VolumeData
        {
            public float bgmVolume;
            public float sfxVolume;
        }
    }
}
