using System.Collections.Generic;
using UnityEngine;

namespace HotUpdate.Home
{
    /// <summary>
    /// 音效/BGM 播放（挂在 DontDestroyOnLoad 的对象上，跨场景不断）。
    ///
    /// 音频资源放进本游戏的 Addressables（label 同其它资源），
    /// 在游戏入口里 Preload 或首次 Play 时按需加载。
    /// </summary>
    public class AudioManager : MonoBehaviour
    {
        private static AudioManager _instance;

        private readonly Dictionary<string, AudioClip> _cache = new();
        private AudioSource _bgm;
        private AudioSource _sfx;

        [Range(0f, 1f)] public float bgmVolume = 0.6f;
        [Range(0f, 1f)] public float sfxVolume = 1f;

        private const string SettingsKey = "audio_settings";
        private bool _settingsLoaded;

        [System.Serializable]
        private class AudioSettingsData
        {
            public float bgmVolume;
            public float sfxVolume;
        }

        /// <summary>订阅设置开关：音乐/音效被关掉时把对应音量置 0。</summary>
        // 订阅放 OnEnable/OnDisable：AudioManager 是常驻对象，OnEnable 在 AddComponent 后立刻执行，
        // 与 OnDisable 配对；组件被失活时自动退订，重新激活时再订阅。
        private void OnEnable()
        {
            GameSettings.Changed += OnSettingsChanged;
        }

        private void OnDisable()
        {
            GameSettings.Changed -= OnSettingsChanged;
        }

        private void OnSettingsChanged(SettingsChanged evt)
        {
            if (_bgm != null)
            {
                _bgm.volume = evt.music ? bgmVolume : 0f;
            }
        }

        /// <summary>当前实际生效的 BGM 音量（受 GameSettings.Music 开关影响）。</summary>
        public float EffectiveBgmVolume => GameSettings.Music ? bgmVolume : 0f;

        /// <summary>当前实际生效的音效音量（受 GameSettings.Sfx 开关影响）。</summary>
        public float EffectiveSfxVolume => GameSettings.Sfx ? sfxVolume : 0f;

        public static AudioManager Instance
        {
            get
            {
                if (_instance == null)
                {
                    var go = new GameObject("[AudioManager]");
                    DontDestroyOnLoad(go);
                    _instance = go.AddComponent<AudioManager>();
                }

                return _instance;
            }
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            LoadSettings();
            _bgm = gameObject.AddComponent<AudioSource>();
            _bgm.loop = true;
            _bgm.playOnAwake = false;
            _bgm.volume = EffectiveBgmVolume;

            _sfx = gameObject.AddComponent<AudioSource>();
            _sfx.playOnAwake = false;
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }
        }

        /// <summary>修改音量并持久化到 SaveSystem。</summary>
        public void SetVolumes(float bgm, float sfx)
        {
            bgmVolume = Mathf.Clamp01(bgm);
            sfxVolume = Mathf.Clamp01(sfx);
            _bgm.volume = bgmVolume;
            SaveSettings();
        }

        private void LoadSettings()
        {
            if (_settingsLoaded)
            {
                return;
            }

            _settingsLoaded = true;
            var data = SaveSystem.Load<AudioSettingsData>(SettingsKey);
            if (data == null)
            {
                return;
            }

            bgmVolume = Mathf.Clamp01(data.bgmVolume);
            sfxVolume = Mathf.Clamp01(data.sfxVolume);
        }

        private void SaveSettings()
        {
            SaveSystem.Save(SettingsKey, new AudioSettingsData { bgmVolume = bgmVolume, sfxVolume = sfxVolume });
        }

        /// <summary>预加载音频，避免首次播放卡顿。</summary>
        public void Preload(string address)
        {
            _ = GetClip(address);
        }

        public void PlayBgm(string address, float fadeSeconds = 0.3f)
        {
            var clip = GetClip(address);
            if (clip == null || (_bgm.clip == clip && _bgm.isPlaying))
            {
                return;
            }

            _bgm.clip = clip;
            _bgm.volume = EffectiveBgmVolume;
            _bgm.Play();
        }

        public void StopBgm()
        {
            _bgm.Stop();
        }

        public void PlaySfx(string address)
        {
            if (!GameSettings.Sfx)
            {
                return;
            }

            var clip = GetClip(address);
            if (clip != null)
            {
                _sfx.PlayOneShot(clip, sfxVolume);
            }
        }

        private AudioClip GetClip(string address)
        {
            if (_cache.TryGetValue(address, out var cached))
            {
                return cached;
            }

            var handle = UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<AudioClip>(address);
            var clip = handle.WaitForCompletion();
            if (clip == null)
            {
                Debug.LogWarning($"[AudioManager] 音频加载失败: {address}");
                return null;
            }

            _cache[address] = clip;
            return clip;
        }
    }
}
