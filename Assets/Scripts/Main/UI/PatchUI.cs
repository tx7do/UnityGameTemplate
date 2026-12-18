using System;
using Common.Localization;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Main.UI
{
    /// <summary>
    /// 热更/下载流程 UI：步骤状态 + 进度条 + 重试按钮 + 版本信息。
    ///
    /// 通过 <see cref="UiBuilder"/> 由代码构建（Overlay Canvas + uGUI），不依赖场景与预制体；
    /// 由 GameBootstrap 创建为自己的子物体，随 Splash 场景卸载自动销毁。
    /// 失败策略由 GameBootstrap 决定：可重试失败用 ShowRetry，强制更新用 ShowBlocking。
    /// </summary>
    public class PatchUI : MonoBehaviour
    {
        private static readonly Color PanelColor = new(0f, 0f, 0f, 0.88f);
        private static readonly Color BarBackColor = new(1f, 1f, 1f, 0.18f);
        private static readonly Color BarFillColor = new(0.30f, 0.78f, 0.42f);
        private static readonly Color TextColor = Color.white;
        private static readonly Color SubTextColor = new(0.75f, 0.75f, 0.75f);
        private static readonly Color ButtonColor = new(0.20f, 0.48f, 0.90f);

        private TextMeshProUGUI _statusText;
        private TextMeshProUGUI _percentText;
        private TextMeshProUGUI _versionText;
        private Image _progressFill;
        private GameObject _retryButton;
        private GameObject _settingsButton;
        private string _appVersion = string.Empty;
        private string _hotVersion;
        private string _stepKey;      // 当前步骤的文案 key（SetStepKey 设置的，切语言时重新取）
        private object[] _stepArgs;
        private TextMeshProUGUI _titleText;
        private TextMeshProUGUI _retryLabel;
        private TextMeshProUGUI _settingsLabel;

        private Action _onRetry;
        private Action _onSettings;
        private float _targetProgress;
        private bool _indeterminate;
        private float _time;

        /// <summary>在 parent 下创建 PatchUI 并构建全部 UI 层级。</summary>
        public static PatchUI Create(Transform parent)
        {
            var go = new GameObject("PatchUI");
            if (parent != null)
            {
                go.transform.SetParent(parent, false);
            }

            return go.AddComponent<PatchUI>();
        }

        private void Awake()
        {
            Build();
            SetProgress(0f);
            SetVersions(Application.version, null);
        }

        private void Update()
        {
            _time += Time.unscaledDeltaTime;

            if (_indeterminate)
            {
                // 不确定进度：让填充条来回呼吸
                var pulse = 0.5f + 0.5f * Mathf.Sin(_time * 3f);
                _progressFill.fillAmount = Mathf.Lerp(0.08f, 0.55f, pulse);
                _percentText.text = Localization.Get("ui.patch.waiting");
                return;
            }

            _progressFill.fillAmount = Mathf.MoveTowards(
                _progressFill.fillAmount, _targetProgress, Time.unscaledDeltaTime * 1.5f);
            _percentText.text = $"{Mathf.RoundToInt(_progressFill.fillAmount * 100f)}%";
        }

        // ── 对外接口（由 GameBootstrap 驱动）──────────────────────

        /// <summary>显示当前步骤文本（字面量，不走本地化）。</summary>
        public void SetStep(string step)
        {
            _stepKey = null;
            _stepArgs = null;
            _statusText.text = step;
        }

        /// <summary>
        /// 按文案 key 显示当前步骤（走 <see cref="Localization"/>），切语言时自动重取。
        /// 参数用于 {0}/{1} 占位符（如游戏名、版本号）。
        /// </summary>
        public void SetStepKey(string key, params object[] args)
        {
            _stepKey = key;
            _stepArgs = args;
            _statusText.text = FormatStep(key, args);
        }

        private static string FormatStep(string key, object[] args)
        {
            if (args == null || args.Length == 0)
            {
                return Localization.Get(key);
            }

            try
            {
                return string.Format(Localization.Get(key), args);
            }
            catch (FormatException)
            {
                return Localization.Get(key);
            }
        }

        /// <summary>是否显示右上角的「设置」按钮（由容器在启动早期调用）。</summary>
        public void ShowSettingsButton(Action onSettings)
        {
            _onSettings = onSettings;
            if (_settingsButton != null)
            {
                _settingsButton.gameObject.SetActive(onSettings != null);
            }
        }

        /// <summary>显示确定进度（0~1）。</summary>
        public void SetProgress(float progress)
        {
            _indeterminate = false;
            _targetProgress = Mathf.Clamp01(progress);
        }

        /// <summary>进入不确定进度模式（该步骤本身没有进度数据时）。</summary>
        public void SetIndeterminate()
        {
            _indeterminate = true;
        }

        /// <summary>更新底部版本信息；热更版本为空时显示「内置」。</summary>
        public void SetVersions(string appVersion, string hotVersion)
        {
            _appVersion = appVersion;
            _hotVersion = hotVersion;
            var hot = string.IsNullOrEmpty(hotVersion)
                ? Localization.Get("ui.patch.version.builtin")
                : hotVersion;
            _versionText.text = DefaultLocalization.Format("ui.patch.version", appVersion, hot);
        }

        private void OnEnable()
        {
            Localization.LanguageChanged += OnLanguageChanged;
        }

        private void OnDisable()
        {
            Localization.LanguageChanged -= OnLanguageChanged;
        }

        private void OnLanguageChanged(string _)
        {
            // 当前步骤是用 key 设置的（SetStepKey）：按新语言重新取一次
            if (_stepKey != null && _statusText != null)
            {
                _statusText.text = FormatStep(_stepKey, _stepArgs);
            }

            if (_titleText != null)
            {
                _titleText.text = Application.productName;
            }

            if (_retryLabel != null)
            {
                _retryLabel.text = Localization.Get("ui.patch.retry");
            }

            if (_settingsLabel != null)
            {
                _settingsLabel.text = Localization.Get("ui.patch.settings");
            }

            if (_percentText != null && _indeterminate)
            {
                _percentText.text = Localization.Get("ui.patch.waiting");
            }

            if (_versionText != null)
            {
                SetVersions(_appVersion, _hotVersion);
            }
        }

        /// <summary>可重试失败：显示信息与重试按钮（message 为 null 时保留当前文本）。</summary>
        public void ShowRetry(string message, Action onRetry)
        {
            if (!string.IsNullOrEmpty(message))
            {
                _statusText.text = message;
            }

            _onRetry = onRetry;
            _retryButton.SetActive(onRetry != null);
            gameObject.SetActive(true);
        }

        /// <summary>不可重试的阻断提示（如强制更新 App）。</summary>
        public void ShowBlocking(string message)
        {
            ShowRetry(message, null);
        }

        /// <summary>隐藏界面（显示大厅时折叠，流程成功结束时调用）。</summary>
        public void Hide()
        {
            gameObject.SetActive(false);
        }

        /// <summary>重新显示（从大厅进入某游戏时）。</summary>
        public void Show()
        {
            gameObject.SetActive(true);
        }

        // ── UI 构建 ───────────────────────────────────────────────

        private void Build()
        {
            var canvas = UiBuilder.CreateOverlayCanvas("PatchCanvas", 1000);
            canvas.transform.SetParent(transform, false);

            var root = UiBuilder.CreateImage(canvas.transform, "Panel", PanelColor);
            UiBuilder.Stretch(root.rectTransform);

            _titleText = UiBuilder.CreateText(root.transform, "Title", 30, TextColor, TextAnchor.UpperCenter);
            _titleText.text = Application.productName;
            UiBuilder.SetBox(_titleText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -60f), new Vector2(900f, 60f));

            _statusText = UiBuilder.CreateText(root.transform, "Status", 24, TextColor, TextAnchor.UpperCenter);
            UiBuilder.SetBox(_statusText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 70f), new Vector2(900f, 130f));

            var barBack = UiBuilder.CreateImage(root.transform, "ProgressBack", BarBackColor);
            UiBuilder.SetBox(barBack.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(640f, 16f));

            _progressFill = UiBuilder.CreateImage(barBack.transform, "ProgressFill", BarFillColor);
            UiBuilder.Stretch(_progressFill.rectTransform);
            _progressFill.type = Image.Type.Filled;
            _progressFill.fillMethod = Image.FillMethod.Horizontal;
            _progressFill.fillAmount = 0f;

            _percentText = UiBuilder.CreateText(root.transform, "Percent", 18, SubTextColor, TextAnchor.MiddleCenter);
            UiBuilder.SetBox(_percentText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -42f), new Vector2(300f, 26f));

            var retry = UiBuilder.CreateButton(root.transform, "RetryButton", string.Empty, ButtonColor, () => _onRetry?.Invoke());
            _retryLabel = FindLabel(retry);
            UiBuilder.SetBox(retry.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -120f), new Vector2(220f, 52f));
            _retryButton = retry.gameObject;

            _versionText = UiBuilder.CreateText(root.transform, "Version", 15, SubTextColor, TextAnchor.MiddleCenter);
            UiBuilder.SetBox(_versionText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 24f), new Vector2(900f, 24f));

            // 右上角「设置」入口：只负责触发回调，面板由 GameBootstrap 挂的 SettingsPanel 显示
            var settings = UiBuilder.CreateButton(root.transform, "SettingsButton", string.Empty, SubTextColor, () => _onSettings?.Invoke());
            _settingsLabel = FindLabel(settings);
            UiBuilder.SetBox(settings.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -24f), new Vector2(120f, 44f));
            _settingsButton = settings.gameObject;
            _settingsButton.SetActive(_onSettings != null);

            OnLanguageChanged(null);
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
    }
}
