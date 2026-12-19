using Common.Localization;
using Common.UI;
using Common.Utilities;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HotUpdate.Home
{
    /// <summary>
    /// 游戏内系统菜单（可删）：按 Esc / Android 返回键呼出，提供「继续 / 设置 / 返回大厅」。
    ///
    /// - 呼出即暂停（<see cref="GamePause"/>），点「继续」或再按一次返回键恢复。
    /// - 切后台自动暂停后它会自动弹出来——玩家回到前台时有个「继续」可点，
    ///   不会被永久卡在暂停态。
    /// - 「返回大厅」带二次确认，防止误触丢进度。
    /// - 「设置」打开的是 <see cref="SettingsPanel"/>（与启动期主包面板同一个实例、同一份数据）。
    ///
    /// 由 <see cref="GameMain.Run"/> 通过 <see cref="Ensure"/> 挂上，
    /// 游戏退出时随 <see cref="GameScope"/> 销毁。不需要就删掉本文件和 GameMain 里那一行。
    /// </summary>
    public class SystemMenu : MonoBehaviour
    {
        private static SystemMenu _instance;

        private static readonly Color DimColor = new Color(0f, 0f, 0f, 0.62f);
        private static readonly Color TextColor = Color.white;
        private static readonly Color SubTextColor = new Color(0.75f, 0.78f, 0.85f, 1f);
        private static readonly Color PrimaryColor = new Color(0.22f, 0.48f, 0.90f, 1f);
        private static readonly Color NeutralColor = new Color(0.35f, 0.35f, 0.40f, 1f);
        private static readonly Color DangerColor = new Color(0.85f, 0.30f, 0.22f, 1f);

        private GameObject _overlay;
        private GameObject _mainView;
        private GameObject _confirmView;
        private TextMeshProUGUI _title;
        private TextMeshProUGUI _infoText;
        private TextMeshProUGUI _resumeLabel;
        private TextMeshProUGUI _settingsLabel;
        private TextMeshProUGUI _returnLabel;
        private TextMeshProUGUI _confirmTitle;
        private TextMeshProUGUI _confirmHint;
        private TextMeshProUGUI _okLabel;
        private TextMeshProUGUI _cancelLabel;

        /// <summary>菜单是否正在显示（含二次确认界面）。</summary>
        public static bool IsShown => _instance != null && _instance._overlay.activeSelf;

        /// <summary>当前实例（没有则为 null）。</summary>
        public static SystemMenu Instance => _instance;

        /// <summary>确保菜单存在（幂等，挂到 DontDestroyOnLoad 的常驻对象上）。</summary>
        public static SystemMenu Ensure()
        {
            if (_instance != null)
            {
                return _instance;
            }

            var go = new GameObject("[SystemMenu]");
            DontDestroyOnLoad(go);
            GameScope.Track(go);
            return _instance = go.AddComponent<SystemMenu>();
        }

        /// <summary>呼出菜单并暂停游戏。</summary>
        public static void Show()
        {
            Ensure();
            _instance.ShowMainView();
            if (!GamePause.IsPaused)
            {
                GamePause.Pause();
            }
        }

        /// <summary>收起菜单并恢复游戏。</summary>
        public static void Hide()
        {
            if (_instance == null)
            {
                return;
            }

            _instance.SetVisible(false);
            GamePause.Resume();
        }

        /// <summary>呼出 ↔ 收起。</summary>
        public static void Toggle()
        {
            if (IsShown)
            {
                Hide();
            }
            else
            {
                Show();
            }
        }

        private void Awake()
        {
            Build();
            GamePause.Paused += OnGamePaused;
            GamePause.Resumed += OnGameResumed;
            Localization.LanguageChanged += OnLanguageChanged;
            SetVisible(false);
        }

        private void OnDestroy()
        {
            GamePause.Paused -= OnGamePaused;
            GamePause.Resumed -= OnGameResumed;
            Localization.LanguageChanged -= OnLanguageChanged;
            if (_instance == this)
            {
                _instance = null;
                GameScope.Untrack(gameObject);
            }
        }

        private void Update()
        {
            if (!BackKey.PressedThisFrame())
            {
                return;
            }

            // 返回键的优先级：设置面板 → 二次确认 → 菜单本身 → 呼出
            var settings = SettingsPanel.Instance;
            if (settings != null && settings.IsVisible)
            {
                settings.Hide();
                return;
            }

            if (_confirmView.activeSelf)
            {
                ShowMainView();
                return;
            }

            if (_overlay.activeSelf)
            {
                Hide();
            }
            else
            {
                Show();
            }
        }

        // 自动暂停（切后台 / 失焦）时弹出来，给玩家一个「继续」
        private void OnGamePaused()
        {
            ShowMainView();
        }

        // 别处恢复了游戏：菜单也该收起
        private void OnGameResumed()
        {
            SetVisible(false);
        }

        private void OnLanguageChanged(string _)
        {
            RefreshLabels();
        }

        private void ShowMainView()
        {
            _mainView.SetActive(true);
            _confirmView.SetActive(false);
            SetVisible(true);
            RefreshLabels(); // 每次呼出都刷新当前游戏信息（可能换过游戏）
        }

        private void SetVisible(bool visible)
        {
            if (_overlay != null)
            {
                _overlay.SetActive(visible);
            }
        }

        private void RefreshLabels()
        {
            if (_title != null)
            {
                _title.text = Localization.Get("ui.menu.title");
            }

            // 当前游戏信息走容器写入的信息桥（Common.GameModule.GameRuntime），
            // 不在游戏里时隐藏这一行
            if (_infoText != null)
            {
                var id = Common.GameModule.GameRuntime.CurrentGameId;
                var version = Common.GameModule.GameRuntime.CurrentGameVersion;
                if (string.IsNullOrEmpty(id))
                {
                    _infoText.gameObject.SetActive(false);
                }
                else
                {
                    _infoText.gameObject.SetActive(true);
                    _infoText.text = string.IsNullOrEmpty(version) ? id : $"{id}  v{version}";
                }
            }

            if (_resumeLabel != null)
            {
                _resumeLabel.text = Localization.Get("ui.menu.resume");
            }

            if (_settingsLabel != null)
            {
                _settingsLabel.text = Localization.Get("ui.menu.settings");
            }

            if (_returnLabel != null)
            {
                _returnLabel.text = Localization.Get("ui.menu.returnHall");
            }

            if (_confirmTitle != null)
            {
                _confirmTitle.text = Localization.Get("ui.menu.confirmReturnTitle");
            }

            if (_confirmHint != null)
            {
                _confirmHint.text = Localization.Get("ui.menu.confirmReturnHint");
            }

            if (_okLabel != null)
            {
                _okLabel.text = Localization.Get("ui.menu.confirm");
            }

            if (_cancelLabel != null)
            {
                _cancelLabel.text = Localization.Get("ui.menu.cancel");
            }
        }

        // ── UI 构建（纯代码，公共部分走 Common.UI.UiBuilder） ────

        private void Build()
        {
            var canvas = UiBuilder.CreateOverlayCanvas("MenuCanvas", 1000, transform);

            _overlay = UiBuilder.CreateImage(canvas.transform, "Overlay", DimColor).gameObject;
            _overlay.GetComponent<Image>().raycastTarget = true; // 模态：挡住下面的点击
            UiBuilder.Stretch(_overlay.GetComponent<RectTransform>());

            _mainView = new GameObject("MainView");
            _mainView.transform.SetParent(_overlay.transform, false);
            UiBuilder.Stretch(_mainView.AddComponent<RectTransform>());

            _title = UiBuilder.CreateText(_mainView.transform, "Title", 30, TextColor, TextAnchor.MiddleCenter);
            UiBuilder.SetBox(_title.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 150f), new Vector2(600f, 60f));

            _infoText = UiBuilder.CreateText(_mainView.transform, "GameInfo", 16, SubTextColor, TextAnchor.MiddleCenter);
            UiBuilder.SetBox(_infoText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 112f), new Vector2(600f, 28f));

            var resume = UiBuilder.CreateButton(_mainView.transform, "ResumeButton", string.Empty, PrimaryColor, Hide);
            _resumeLabel = UiBuilder.FindLabel(resume);
            UiBuilder.SetBox(resume.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 60f), new Vector2(260f, 56f));

            var settings = UiBuilder.CreateButton(_mainView.transform, "SettingsButton", string.Empty, NeutralColor, OpenSettings);
            _settingsLabel = UiBuilder.FindLabel(settings);
            UiBuilder.SetBox(settings.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -12f), new Vector2(260f, 56f));

            var back = UiBuilder.CreateButton(_mainView.transform, "ReturnButton", string.Empty, NeutralColor, ShowConfirm);
            _returnLabel = UiBuilder.FindLabel(back);
            UiBuilder.SetBox(back.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -84f), new Vector2(260f, 56f));

            _confirmView = new GameObject("ConfirmView");
            _confirmView.transform.SetParent(_overlay.transform, false);
            UiBuilder.Stretch(_confirmView.AddComponent<RectTransform>());

            _confirmTitle = UiBuilder.CreateText(_confirmView.transform, "ConfirmTitle", 28, TextColor, TextAnchor.MiddleCenter);
            UiBuilder.SetBox(_confirmTitle.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 80f), new Vector2(600f, 50f));

            _confirmHint = UiBuilder.CreateText(_confirmView.transform, "ConfirmHint", 16, SubTextColor, TextAnchor.MiddleCenter);
            UiBuilder.SetBox(_confirmHint.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 34f), new Vector2(600f, 30f));

            var ok = UiBuilder.CreateButton(_confirmView.transform, "ConfirmOkButton", string.Empty, DangerColor, GameMain.ReturnToHall);
            _okLabel = UiBuilder.FindLabel(ok);
            UiBuilder.SetBox(ok.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(-146f, -40f), new Vector2(260f, 56f));

            var cancel = UiBuilder.CreateButton(_confirmView.transform, "ConfirmCancelButton", string.Empty, NeutralColor, ShowMainView);
            _cancelLabel = UiBuilder.FindLabel(cancel);
            UiBuilder.SetBox(cancel.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(146f, -40f), new Vector2(260f, 56f));

            RefreshLabels();
        }

        private void OpenSettings()
        {
            // 没有面板（容器没建）就挂在菜单自己这个常驻对象下
            SettingsPanel.Ensure(transform).Show();
        }

        private void ShowConfirm()
        {
            _mainView.SetActive(false);
            _confirmView.SetActive(true);
        }
    }
}
