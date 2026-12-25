using System;
using Common.Localization;
using Common.Settings;
using Common.Storage;
using Common.Utilities;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Common.UI
{
    // 本命名空间在外层 Common 里有个同名兄弟命名空间 Common.Localization，
    // 直接写 Localization 会先命中命名空间，所以起个别名指向那个类
    using Localization = Common.Localization.Localization;

    /// <summary>
    /// 「设置」面板：音乐 / 音效 / 震动开关、帧率上限、语言、缓存占用与清理。
    ///
    /// 放在 Common 是因为启动期（主包容器）和游戏内（热更侧的系统菜单）都要打开它，
    /// 而且热更 DLL 加载之前它就得能用。数据只有一处：<see cref="PlayerSettings"/>
    /// （persistentDataPath/save/player_settings.json，全局、不随存档槽切换）——
    /// 面板改值即落盘并广播，热更侧的 AudioManager 等直接订阅 PlayerSettings.Changed，
    /// 不存在「主包一份、热更侧一份、再互相同步」的问题。
    ///
    /// 由容器在启动早期用 <see cref="Ensure"/> 挂在常驻对象下；
    /// 热更侧用 <see cref="Show"/> 打开同一个实例。
    /// </summary>
    public class SettingsPanel : MonoBehaviour
    {
        private static SettingsPanel _instance;

        private const float RowStep = 60f;
        private const float FirstRowY = 100f;
        private const float CacheArmSeconds = 3f;

        private static readonly Color PanelColor = new Color(0f, 0f, 0f, 0.82f);
        private static readonly Color TextColor = Color.white;
        private static readonly Color SubTextColor = new Color(0.75f, 0.75f, 0.75f);
        private static readonly Color ButtonColor = new Color(0.20f, 0.48f, 0.90f);
        private static readonly Color WarnColor = new Color(0.85f, 0.40f, 0.20f);
        private static readonly Color CloseColor = new Color(0.35f, 0.35f, 0.40f);

        private TextMeshProUGUI _title;
        private TextMeshProUGUI _hint;
        private TextMeshProUGUI _musicState;
        private TextMeshProUGUI _sfxState;
        private TextMeshProUGUI _vibrationState;
        private TextMeshProUGUI _musicLabel;
        private TextMeshProUGUI _sfxLabel;
        private TextMeshProUGUI _vibrationLabel;
        private TextMeshProUGUI _closeLabel;
        private TextMeshProUGUI _languageState;
        private TextMeshProUGUI _languageLabel;
        private TextMeshProUGUI _frameRateState;
        private TextMeshProUGUI _frameRateLabel;
        private TextMeshProUGUI _cacheState;
        private TextMeshProUGUI _cacheLabel;
        private GameObject _cacheRow;

        private Action<bool, bool, bool> _onChanged;
        private Action _onCacheCleared;
        private bool _cacheArmed;
        private float _cacheArmTime;

        /// <summary>当前面板实例（没有面板时为 null）。</summary>
        public static SettingsPanel Instance => _instance;

        /// <summary>当前的音乐开关（读的是 PlayerSettings）。</summary>
        public bool Music => PlayerSettings.Music;

        /// <summary>当前的音效开关。</summary>
        public bool Sfx => PlayerSettings.Sfx;

        /// <summary>当前的震动开关。</summary>
        public bool Vibration => PlayerSettings.Vibration;

        /// <summary>面板当前是否显示着。</summary>
        public bool IsVisible => gameObject.activeSelf;

        /// <summary>确保面板存在（幂等），挂在 root 下（root 应为常驻对象；传 null 则留在场景根）。</summary>
        public static SettingsPanel Ensure(Transform root, Action<bool, bool, bool> onChanged = null)
        {
            if (_instance != null)
            {
                if (onChanged != null)
                {
                    _instance._onChanged = onChanged;
                }

                return _instance;
            }

            // 设置是全局数据：每次新建面板都从磁盘重新读一遍，保证显示的是最新值
            PlayerSettings.Reload();

            var go = new GameObject("SettingsPanel");
            if (root != null)
            {
                go.transform.SetParent(root, false);
            }

            _instance = go.AddComponent<SettingsPanel>();
            _instance._onChanged = onChanged;
            _instance.Build();
            go.SetActive(false);
            return _instance;
        }

        private void Awake()
        {
            // 订阅放 Awake/OnDestroy：AddComponent 会先跑 Awake，面板初始隐藏时 OnEnable 还没执行
            Localization.LanguageChanged += OnLanguageChanged;
            PlayerSettings.Changed += OnPlayerSettingsChanged;
        }

        private void OnDestroy()
        {
            Localization.LanguageChanged -= OnLanguageChanged;
            PlayerSettings.Changed -= OnPlayerSettingsChanged;
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private void Update()
        {
            // 「清理缓存」两步确认：过了几秒没点第二下就恢复成普通的「清理」
            if (_cacheArmed && Time.unscaledTime - _cacheArmTime > CacheArmSeconds)
            {
                DisarmCache();
            }
        }

        private void OnLanguageChanged(string _)
        {
            RefreshLabels();
            RefreshCache();
        }

        private void OnPlayerSettingsChanged()
        {
            RefreshLabels();
        }

        /// <summary>显示面板。</summary>
        public void Show()
        {
            gameObject.SetActive(true);
            DisarmCache();
            RefreshLabels();
            RefreshCache();
        }

        /// <summary>隐藏面板。</summary>
        public void Hide()
        {
            gameObject.SetActive(false);
        }

        /// <summary>替换改值回调（null 表示不再回调）。</summary>
        public void SetOnChanged(Action<bool, bool, bool> onChanged)
        {
            _onChanged = onChanged;
        }

        /// <summary>
        /// 是否显示「缓存占用 / 清理」行，以及清理完成后的回调（宿主用它决定怎么续流程）。
        /// </summary>
        public void SetCacheOptions(bool showCache, Action onCacheCleared = null)
        {
            _onCacheCleared = onCacheCleared;
            if (_cacheRow != null)
            {
                _cacheRow.SetActive(showCache);
            }
        }

        /// <summary>从外部同步开关值（例如读到了别处的设置），不触发回调。</summary>
        public void SetValues(bool music, bool sfx, bool vibration)
        {
            PlayerSettings.Apply(music, sfx, vibration);
            RefreshLabels();
        }

        private void Build()
        {
            var canvas = UiBuilder.CreateOverlayCanvas("SettingsCanvas", 1100, transform);

            var panel = UiBuilder.CreateImage(canvas.transform, "Panel", PanelColor);
            panel.raycastTarget = true; // 模态：挡住下面界面的点击
            UiBuilder.Stretch(panel.rectTransform);

            _title = UiBuilder.CreateText(panel.transform, "Title", 30, TextColor, TextAnchor.UpperCenter);
            UiBuilder.SetBox(_title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -70f), new Vector2(600f, 60f));

            var y = FirstRowY;
            _musicState = AddCycleRow(panel.transform, "Music", "ui.settings.music", y, out _musicLabel, () =>
            {
                PlayerSettings.Music = !PlayerSettings.Music;
                Notify();
            });
            y -= RowStep;
            _sfxState = AddCycleRow(panel.transform, "Sfx", "ui.settings.sfx", y, out _sfxLabel, () =>
            {
                PlayerSettings.Sfx = !PlayerSettings.Sfx;
                Notify();
            });
            y -= RowStep;
            _vibrationState = AddCycleRow(panel.transform, "Vibration", "ui.settings.vibration", y, out _vibrationLabel, () =>
            {
                PlayerSettings.Vibration = !PlayerSettings.Vibration;
                Notify();
            });
            y -= RowStep;

            _frameRateState = AddCycleRow(panel.transform, "FrameRate", "ui.settings.frameRate", y, out _frameRateLabel, () =>
            {
                var rates = PlayerSettings.SupportedFrameRates;
                var next = rates[0];
                for (var i = 0; i < rates.Length; i++)
                {
                    if (rates[i] == PlayerSettings.TargetFrameRate)
                    {
                        next = rates[(i + 1) % rates.Length];
                        break;
                    }
                }

                PlayerSettings.TargetFrameRate = next;
                FrameRate.Apply();
                Notify();
            });
            y -= RowStep;

            _languageState = AddCycleRow(panel.transform, "Language", "ui.settings.language", y, out _languageLabel, CycleLanguage);
            y -= RowStep;

            _cacheRow = new GameObject("CacheRow");
            _cacheRow.transform.SetParent(panel.transform, false);
            UiBuilder.SetBox(_cacheRow.AddComponent<RectTransform>(),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, y), new Vector2(640f, 60f));
            _cacheLabel = UiBuilder.CreateText(_cacheRow.transform, "Label", 22, TextColor, TextAnchor.MiddleLeft);
            UiBuilder.SetBox(_cacheLabel.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(360f, 60f));
            var cacheButton = UiBuilder.CreateButton(_cacheRow.transform, "CacheButton", string.Empty, WarnColor, OnCacheClicked);
            UiBuilder.SetBox(cacheButton.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(160f, 52f));
            _cacheState = UiBuilder.FindLabel(cacheButton);
            _cacheRow.SetActive(false);

            _hint = UiBuilder.CreateText(panel.transform, "Hint", 15, SubTextColor, TextAnchor.MiddleCenter);
            UiBuilder.SetBox(_hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 84f), new Vector2(600f, 24f));

            var close = UiBuilder.CreateButton(panel.transform, "CloseButton", string.Empty, CloseColor, Hide);
            _closeLabel = UiBuilder.FindLabel(close);
            UiBuilder.SetBox(close.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 34f), new Vector2(220f, 52f));

            // 贴边的元素跟随安全区（刘海/圆角）
            UiBuilder.FitSafeArea(_title.rectTransform);
            UiBuilder.FitSafeArea(_hint.rectTransform);
            UiBuilder.FitSafeArea(close.GetComponent<RectTransform>());

            RefreshLabels();
        }

        /// <summary>一行「左标签 + 右按钮」，返回按钮上的文字节点。</summary>
        private static TextMeshProUGUI AddCycleRow(Transform parent, string name, string labelKey, float y,
            out TextMeshProUGUI labelText, Action onClick)
        {
            var row = new GameObject(name + "Row");
            row.transform.SetParent(parent, false);
            UiBuilder.SetBox(row.AddComponent<RectTransform>(),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, y), new Vector2(640f, 60f));

            labelText = UiBuilder.CreateText(row.transform, "Label", 24, TextColor, TextAnchor.MiddleLeft);
            labelText.text = Localization.Get(labelKey);
            UiBuilder.SetBox(labelText.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(360f, 60f));

            var button = UiBuilder.CreateButton(row.transform, name + "Button", string.Empty, ButtonColor, onClick);
            UiBuilder.SetBox(button.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(160f, 52f));

            return UiBuilder.FindLabel(button);
        }

        private void CycleLanguage()
        {
            var languages = Localization.Languages;
            if (languages.Count < 2)
            {
                return;
            }

            var index = 0;
            for (var i = 0; i < languages.Count; i++)
            {
                if (string.Equals(languages[i], Localization.Language, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            }

            Localization.Language = languages[(index + 1) % languages.Count];
        }

        private void OnCacheClicked()
        {
            if (!_cacheArmed)
            {
                // 第一次点只是「上膛」，按钮变成确认色，几秒内再点才真删
                _cacheArmed = true;
                _cacheArmTime = Time.unscaledTime;
                if (_cacheState != null)
                {
                    _cacheState.text = Localization.Get("ui.settings.cacheConfirm");
                }

                return;
            }

            DisarmCache();
            var cleared = CacheManager.TryClearAll();
            if (cleared)
            {
                _onCacheCleared?.Invoke();
            }
            else if (_cacheState != null)
            {
                var failedText = Localization.Get("ui.settings.cacheFailed");
                _cacheState.text = failedText == "ui.settings.cacheFailed" ? "清理失败，文件被占用" : failedText;
            }
            RefreshCache();
        }

        private void DisarmCache()
        {
            _cacheArmed = false;
            if (_cacheState != null)
            {
                _cacheState.text = Localization.Get("ui.settings.cacheClear");
            }
        }

        private void Notify()
        {
            RefreshLabels();
            _onChanged?.Invoke(Music, Sfx, Vibration);
        }

        private void RefreshLabels()
        {
            if (_title != null)
            {
                _title.text = Localization.Get("ui.settings");
            }

            if (_hint != null)
            {
                _hint.text = Localization.Get("ui.settings.hint");
            }

            if (_musicLabel != null)
            {
                _musicLabel.text = Localization.Get("ui.settings.music");
            }

            if (_sfxLabel != null)
            {
                _sfxLabel.text = Localization.Get("ui.settings.sfx");
            }

            if (_vibrationLabel != null)
            {
                _vibrationLabel.text = Localization.Get("ui.settings.vibration");
            }

            if (_closeLabel != null)
            {
                _closeLabel.text = Localization.Get("ui.settings.close");
            }

            if (_languageLabel != null)
            {
                _languageLabel.text = Localization.Get("ui.settings.language");
            }

            if (_languageState != null)
            {
                _languageState.text = LanguageName(NextLanguage());
            }

            if (_frameRateLabel != null)
            {
                _frameRateLabel.text = Localization.Get("ui.settings.frameRate");
            }

            if (_frameRateState != null)
            {
                _frameRateState.text = PlayerSettings.TargetFrameRate.ToString();
            }

            SetState(_musicState, Music);
            SetState(_sfxState, Sfx);
            SetState(_vibrationState, Vibration);
            if (!_cacheArmed)
            {
                DisarmCache();
            }
        }

        /// <summary>刷新缓存占用文案（要扫目录，所以只在显示时和清理后调）。</summary>
        private void RefreshCache()
        {
            if (_cacheLabel == null)
            {
                return;
            }

            var pattern = Localization.Get("ui.settings.cache");
            _cacheLabel.text = string.Format(pattern, FormatUtil.Bytes(CacheManager.TotalBytes));
        }

        private static void SetState(TextMeshProUGUI text, bool on)
        {
            if (text != null)
            {
                text.text = Localization.Get(on ? "ui.settings.on" : "ui.settings.off");
            }
        }

        private static string NextLanguage()
        {
            var languages = Localization.Languages;
            if (languages.Count < 2)
            {
                return Localization.Language;
            }

            var index = 0;
            for (var i = 0; i < languages.Count; i++)
            {
                if (string.Equals(languages[i], Localization.Language, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            }

            return languages[(index + 1) % languages.Count];
        }

        /// <summary>语言代码 → 界面上显示的名字；没收录的语言直接显示代码。</summary>
        private static string LanguageName(string code)
        {
            switch (code)
            {
                case "zh-CN": return "中文";
                case "zh-TW":
                case "zh-HK": return "繁體中文";
                case "en": return "English";
                case "ja": return "日本語";
                case "ko": return "한국어";
                default: return code;
            }
        }
    }
}
