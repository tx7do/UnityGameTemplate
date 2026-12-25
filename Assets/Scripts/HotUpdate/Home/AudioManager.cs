using System.Collections.Generic;
using UnityEngine;

namespace HotUpdate.Home
{
    /// <summary>
    /// 音效/BGM 播放（挂在 DontDestroyOnLoad 的对象上，跨场景不断；游戏退出时自动销毁）。
    ///
    /// 音频资源放进本游戏的 Addressables（label 同其它资源），
    /// 首次 Play 时按需加载；想避免首播卡顿就先 <see cref="Preload"/>。
    /// 加载的句柄由 <see cref="ResLoader"/> 记着，游戏退出（<see cref="GameMain.Exit"/>）时统一释放。
    /// </summary>
    public class AudioManager : MonoBehaviour
    {
        private static AudioManager _instance;

        private readonly Dictionary<string, AudioClip> _cache = new();
        private readonly ResLoader _loader = ResLoader.Create();
        private AudioSource _bgm;
        private AudioSource _sfx;
        private CoroutineHandle _fade;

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
                    GameScope.Track(go);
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
                GameScope.Untrack(gameObject);
            }

            _fade.Stop();
            _loader.Dispose();
            _cache.Clear();
        }

        /// <summary>修改音量并持久化到 SaveSystem。</summary>
        public void SetVolumes(float bgm, float sfx)
        {
            bgmVolume = Mathf.Clamp01(bgm);
            sfxVolume = Mathf.Clamp01(sfx);
            _bgm.volume = EffectiveBgmVolume;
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

        /// <summary>
        /// 播放 BGM。已经在放同一首则不打断；换曲时按 fadeSeconds 做淡出 → 淡入。
        /// </summary>
        public void PlayBgm(string address, float fadeSeconds = 0.3f)
        {
            var clip = GetClip(address);
            if (clip == null || (_bgm.clip == clip && _bgm.isPlaying))
            {
                return;
            }

            _fade.Stop();
            if (fadeSeconds > 0f && _bgm.isPlaying)
            {
                // 交叉淡化：先把当前曲目压到 0，再换曲淡入。用 unscaled 时间的 Tween，
                // 暂停（timeScale = 0）时也能把淡出播完
                var target = clip;
                var fade = fadeSeconds;
                _fade = Tween.To(_bgm.volume, 0f, fade, v =>
                {
                    if (_bgm != null)
                    {
                        _bgm.volume = v;
                    }
                }, Tween.Ease.OutQuad, () => StartBgm(target, fade));
                return;
            }

            StartBgm(clip, 0f);
        }

        /// <summary>停止 BGM；fadeSeconds &gt; 0 时先淡出。</summary>
        public void StopBgm(float fadeSeconds = 0f)
        {
            _fade.Stop();
            if (fadeSeconds > 0f && _bgm.isPlaying)
            {
                _fade = Tween.To(_bgm.volume, 0f, fadeSeconds, v =>
                {
                    if (_bgm != null)
                    {
                        _bgm.volume = v;
                    }
                }, Tween.Ease.OutQuad, () => { if (_bgm != null) _bgm.Stop(); });
                return;
            }

            _bgm.Stop();
        }

        private void StartBgm(AudioClip clip, float fadeIn)
        {
            _bgm.clip = clip;
            if (fadeIn > 0f)
            {
                var target = EffectiveBgmVolume;
                _bgm.volume = 0f;
                _bgm.Play();
                _fade = Tween.To(0f, target, fadeIn, v =>
                {
                    if (_bgm != null)
                    {
                        _bgm.volume = v;
                    }
                });
            }
            else
            {
                _bgm.volume = EffectiveBgmVolume;
                _bgm.Play();
            }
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

            // 同步加载（首次会阻塞一下，要避免卡顿就先 Preload）；
            // 地址不存在时 Addressables 会自己打异常日志，这里只要拿到 null
            var clip = _loader.Load<AudioClip>(address);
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
