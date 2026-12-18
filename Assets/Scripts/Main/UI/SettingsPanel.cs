using System;
using Common.Localization;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Main.UI
{
    /// <summary>
    /// 启动期「设置」面板：音乐 / 音效 / 震动 三个开关。
    ///
    /// 为什么放在主包（Main）而不是热更侧：
    /// 启动流程（Splash → 注册表 → 下载 → 加载热更 DLL）阶段热更代码还没加载，
    /// 玩家也可能想先关掉声音；主包不依赖热更程序集，所以面板放这里，
    /// 由 GameBootstrap 在启动早期用 <see cref="Ensure"/> 挂在常驻容器下。
    ///
    /// 开关值通过回调交给上层（GameBootstrap 的 OnSettingsChanged；热更侧加载后
    /// 由 GameBootstrap.SyncSettingsToHotUpdate 调 HotUpdate.Home.GameSettings.Apply 同步）；热更侧未加载时回调为空，
    /// 面板仍可开关（值先留在面板里，加载后再同步一次）。
    /// 读取路径与热更侧 GameSettings 一致：persistentDataPath/save/player_settings.json。
    /// </summary>
    public class SettingsPanel : MonoBehaviour
    {
        private static SettingsPanel _instance;

        private static readonly Color PanelColor = new Color(0f, 0f, 0f, 0.82f);
        private static readonly Color TextColor = Color.white;
        private static readonly Color SubTextColor = new Color(0.75f, 0.75f, 0.75f);
        private static readonly Color ButtonColor = new Color(0.20f, 0.48f, 0.90f);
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

        private bool _music = true;
        private bool _sfx = true;
        private bool _vibration = true;
        private Action<bool, bool, bool> _onChanged;

        /// <summary>当前面板里的开关值（热更侧加载后可读回去同步）。</summary>
        public bool Music => _music;

        public bool Sfx => _sfx;

        public bool Vibration => _vibration;

        /// <summary>确保面板存在（幂等），挂在 root（应为 DontDestroyOnLoad 的容器）下。</summary>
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

            var go = new GameObject("SettingsPanel");
            go.transform.SetParent(root, false);
            _instance = go.AddComponent<SettingsPanel>();
            _instance._onChanged = onChanged;
            _instance.Build();
            _instance.SetValuesFromSave();
            go.SetActive(false);
            return _instance;
        }

        /// <summary>
        /// 启动时从存档恢复上次的开关（key 与热更侧 GameSettings 一致，主包不依赖热更程序集）。
        /// 路径必须与 SaveSystem 的默认槽一致：persistentDataPath/save/player_settings.json
        /// （槽 0 = save/，其它槽 save/slot_N/；设置属于全局，只读槽 0）。
        /// </summary>
        private void SetValuesFromSave()
        {
            var path = System.IO.Path.Combine(Application.persistentDataPath, "save", "player_settings.json");
            if (!System.IO.File.Exists(path))
            {
                return;
            }

            try
            {
                var json = System.IO.File.ReadAllText(path);
                var data = JsonUtility.FromJson<SettingsData>(json);
                if (data != null)
                {
                    SetValues(data.music, data.sfx, data.vibration);
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[SettingsPanel] 读取设置存档失败: {e.Message}");
            }
        }

        [System.Serializable]
        private class SettingsData
        {
            public bool music = true;
            public bool sfx = true;
            public bool vibration = true;
        }

        private void Awake()
        {
            // 订阅放 Awake/OnDestroy：AddComponent 会先跑 Awake，面板初始隐藏时 OnEnable 还没执行
            Localization.LanguageChanged += OnLanguageChanged;
        }

        private void OnDestroy()
        {
            Localization.LanguageChanged -= OnLanguageChanged;
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private void OnLanguageChanged(string _)
        {
            RefreshLabels();
        }

        /// <summary>显示面板。</summary>
        public void Show()
        {
            gameObject.SetActive(true);
            RefreshLabels();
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

        /// <summary>从外部同步开关值（例如读到了存档里的设置），不触发回调。</summary>
        public void SetValues(bool music, bool sfx, bool vibration)
        {
            _music = music;
            _sfx = sfx;
            _vibration = vibration;
            RefreshLabels();
        }

        private void Build()
        {
            var canvas = UiBuilder.CreateOverlayCanvas("SettingsCanvas", 1100);
            canvas.transform.SetParent(transform, false);

            var panel = UiBuilder.CreateImage(canvas.transform, "Panel", PanelColor);
            UiBuilder.Stretch(panel.rectTransform);

            _title = UiBuilder.CreateText(panel.transform, "Title", 30, TextColor, TextAnchor.UpperCenter);
            UiBuilder.SetBox(_title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -70f), new Vector2(600f, 60f));

            _musicState = AddToggleRow(panel.transform, "Music", "ui.settings.music", 60f, out _musicLabel, () =>
            {
                _music = !_music;
                Notify();
            });
            _sfxState = AddToggleRow(panel.transform, "Sfx", "ui.settings.sfx", -20f, out _sfxLabel, () =>
            {
                _sfx = !_sfx;
                Notify();
            });
            _vibrationState = AddToggleRow(panel.transform, "Vibration", "ui.settings.vibration", -100f, out _vibrationLabel, () =>
            {
                _vibration = !_vibration;
                Notify();
            });

            // 语言切换行：一个按钮在 zh-CN / en 之间切
            AddLanguageRow(panel.transform, -180f);

            _hint = UiBuilder.CreateText(panel.transform, "Hint", 15, SubTextColor, TextAnchor.MiddleCenter);
            UiBuilder.SetBox(_hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 110f), new Vector2(600f, 24f));

            var close = UiBuilder.CreateButton(panel.transform, "CloseButton", string.Empty, CloseColor, Hide);
            _closeLabel = FindLabel(close);
            UiBuilder.SetBox(close.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 40f), new Vector2(220f, 52f));

            RefreshLabels();
        }

        private TextMeshProUGUI AddToggleRow(Transform parent, string name, string labelKey, float y,
            out TextMeshProUGUI labelText, Action onClick)
        {
            var row = new GameObject(name + "Row");
            row.transform.SetParent(parent, false);
            var rowRt = row.AddComponent<RectTransform>();
            UiBuilder.SetBox(rowRt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, y), new Vector2(640f, 60f));

            labelText = UiBuilder.CreateText(row.transform, "Label", 24, TextColor, TextAnchor.MiddleLeft);
            labelText.text = Localization.Get(labelKey);
            UiBuilder.SetBox(labelText.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(300f, 60f));

            var button = UiBuilder.CreateButton(row.transform, name + "Button", string.Empty, ButtonColor, onClick);
            UiBuilder.SetBox(button.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0f, 0f), new Vector2(160f, 52f));

            return FindLabel(button);
        }

        private void AddLanguageRow(Transform parent, float y)
        {
            var row = new GameObject("LanguageRow");
            row.transform.SetParent(parent, false);
            var rowRt = row.AddComponent<RectTransform>();
            UiBuilder.SetBox(rowRt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, y), new Vector2(640f, 60f));

            _languageLabel = UiBuilder.CreateText(row.transform, "Label", 24, TextColor, TextAnchor.MiddleLeft);
            UiBuilder.SetBox(_languageLabel.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(300f, 60f));

            var button = UiBuilder.CreateButton(row.transform, "LanguageButton", string.Empty, ButtonColor, () =>
            {
                Localization.Language = Localization.Language == "zh-CN" ? "en" : "zh-CN";
            });
            _languageState = FindLabel(button);
            UiBuilder.SetBox(button.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0f, 0f), new Vector2(160f, 52f));
        }

        /// <summary>取按钮里的 Label 文本（UiBuilder.CreateButton 把 Label 建在按钮子物体上）。</summary>
        private static TextMeshProUGUI FindLabel(Button button)
        {
            foreach (var t in button.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (t.name == "Label")
                {
                    return t;
                }
            }

            return null;
        }

        private void Notify()
        {
            RefreshLabels();
            _onChanged?.Invoke(_music, _sfx, _vibration);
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
                _languageLabel.text = Localization.Language;
            }

            if (_languageState != null)
            {
                _languageState.text = Localization.Language == "zh-CN" ? "EN" : "中文";
            }

            SetState(_musicState, _music);
            SetState(_sfxState, _sfx);
            SetState(_vibrationState, _vibration);
        }

        private static void SetState(TextMeshProUGUI text, bool on)
        {
            if (text != null)
            {
                text.text = Localization.Get(on ? "ui.settings.on" : "ui.settings.off");
            }
        }
    }
}
