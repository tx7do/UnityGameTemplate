using System;
using Common.Localization;
using Common.UI;
using Common.Utilities;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Main.UI
{
    /// <summary>
    /// 热更/下载流程 UI：步骤状态 + 进度条 + 已下载大小/速度 + 重试按钮 + 「去更新」按钮 + 版本信息。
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
        private static readonly Color UpdateColor = new(0.22f, 0.62f, 0.40f);

        private TextMeshProUGUI _statusText;
        private TextMeshProUGUI _percentText;
        private TextMeshProUGUI _transferText;
        private TextMeshProUGUI _versionText;
        private Image _progressFill;
        private GameObject _retryButton;
        private GameObject _settingsButton;
        private GameObject _updateButton;
        private string _appVersion = string.Empty;
        private string _hotVersion;
        private string _environment;
        private string _stepKey;      // 当前步骤的文案 key（SetStepKey 设置的，切语言时重新取）
        private object[] _stepArgs;
        private TextMeshProUGUI _titleText;
        private TextMeshProUGUI _retryLabel;
        private TextMeshProUGUI _settingsLabel;
        private TextMeshProUGUI _updateLabel;

        private Action _onRetry;
        private Action _onSettings;
        private Action _onUpdate;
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
            HideRetry();
            _stepKey = null;
            _stepArgs = null;
            _statusText.text = step;
            ClearTransfer();
        }

        /// <summary>
        /// 按文案 key 显示当前步骤（走 <see cref="Localization"/>），切语言时自动重取。
        /// 参数用于 {0}/{1} 占位符（如游戏名、版本号）。
        /// </summary>
        public void SetStepKey(string key, params object[] args)
        {
            HideRetry();
            _stepKey = key;
            _stepArgs = args;
            _statusText.text = FormatStep(key, args);
            ClearTransfer();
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

        /// <summary>
        /// 显示「去更新」按钮（App 版本过低且清单给了商店地址时）。传 null 即隐藏。
        /// </summary>
        public void ShowUpdateButton(Action onUpdate)
        {
            _onUpdate = onUpdate;
            if (_updateButton != null)
            {
                _updateButton.SetActive(onUpdate != null);
            }
        }

        /// <summary>隐藏「去更新」按钮。</summary>
        public void HideUpdateButton()
        {
            ShowUpdateButton(null);
        }

        /// <summary>显示确定进度（0~1）。</summary>
        public void SetProgress(float progress)
        {
            HideRetry();
            _indeterminate = false;
            _targetProgress = Mathf.Clamp01(progress);
        }

        /// <summary>进入不确定进度模式（该步骤本身没有进度数据时）。</summary>
        public void SetIndeterminate()
        {
            HideRetry();
            _indeterminate = true;
        }

        private void HideRetry()
        {
            _onRetry = null;
            if (_retryButton != null)
            {
                _retryButton.SetActive(false);
            }
        }

        /// <summary>
        /// 显示已下载大小与速度：「12.3 MB / 45.6 MB  1.2 MB/s」。
        /// total ≤ 0 表示总大小未知，只显示已下载；bytesPerSecond &lt; 0 表示速度未知。
        /// </summary>
        public void SetTransfer(long downloadedBytes, long totalBytes, float bytesPerSecond)
        {
            if (_transferText == null)
            {
                return;
            }

            var text = totalBytes > 0
                ? $"{FormatUtil.Bytes(downloadedBytes)} / {FormatUtil.Bytes(totalBytes)}"
                : FormatUtil.Bytes(downloadedBytes);
            var speed = FormatUtil.Speed(bytesPerSecond);
            if (!string.IsNullOrEmpty(speed))
            {
                text += "   " + speed;
            }

            _transferText.text = text;
        }

        /// <summary>清掉已下载大小/速度的显示（换步骤时调用）。</summary>
        public void ClearTransfer()
        {
            if (_transferText != null)
            {
                _transferText.text = string.Empty;
            }
        }

        /// <summary>更新底部版本信息；热更版本为空时显示「内置」。</summary>
        public void SetVersions(string appVersion, string hotVersion)
        {
            _appVersion = appVersion;
            _hotVersion = hotVersion;
            UpdateVersionText();
        }

        /// <summary>
        /// 显示当前服务器环境名（配置了环境列表且非默认时）。
        /// 多套环境（dev/test/prod）下防止「我连的是哪个环境」的困惑；传 null/空隐藏。
        /// </summary>
        public void SetEnvironment(string environment)
        {
            _environment = environment;
            UpdateVersionText();
        }

        private void UpdateVersionText()
        {
            var hot = string.IsNullOrEmpty(_hotVersion)
                ? Localization.Get("ui.patch.version.builtin")
                : _hotVersion;
            var pattern = string.IsNullOrEmpty(_environment)
                ? "ui.patch.version"
                : "ui.patch.version.env";
            _versionText.text = DefaultLocalization.Format(pattern, _appVersion, hot, _environment);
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

            if (_updateLabel != null)
            {
                _updateLabel.text = Localization.Get("ui.patch.update");
            }

            if (_percentText != null && _indeterminate)
            {
                _percentText.text = Localization.Get("ui.patch.waiting");
            }

            if (_versionText != null)
            {
                UpdateVersionText();
            }
        }

        /// <summary>可重试失败：显示信息与重试按钮（message 为 null 时保留当前文本）。</summary>
        public void ShowRetry(string message, Action onRetry)
        {
            if (!string.IsNullOrEmpty(message))
            {
                _stepKey = null;
                _stepArgs = null;
                _statusText.text = message;
            }

            HideUpdateButton();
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
            HideUpdateButton();
            gameObject.SetActive(true);
        }

        // ── UI 构建 ───────────────────────────────────────────────

        private void Build()
        {
            var canvas = UiBuilder.CreateOverlayCanvas("PatchCanvas", 1000, transform);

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
            UiBuilder.SetBox(_percentText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -38f), new Vector2(300f, 26f));

            // 已下载大小 / 速度
            _transferText = UiBuilder.CreateText(root.transform, "Transfer", 15, SubTextColor, TextAnchor.MiddleCenter);
            UiBuilder.SetBox(_transferText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -64f), new Vector2(600f, 24f));

            var retry = UiBuilder.CreateButton(root.transform, "RetryButton", string.Empty, ButtonColor, () =>
            {
                var cb = _onRetry;
                HideRetry();
                cb?.Invoke();
            });
            _retryLabel = UiBuilder.FindLabel(retry);
            UiBuilder.SetBox(retry.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -120f), new Vector2(220f, 52f));
            _retryButton = retry.gameObject;
            _retryButton.SetActive(false);

            // 「去更新」：App 版本过低且清单给了商店地址时显示，位置与重试按钮相同（两者不同时出现）
            var update = UiBuilder.CreateButton(root.transform, "UpdateButton", string.Empty, UpdateColor, () => _onUpdate?.Invoke());
            _updateLabel = UiBuilder.FindLabel(update);
            UiBuilder.SetBox(update.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -120f), new Vector2(220f, 52f));
            _updateButton = update.gameObject;
            _updateButton.SetActive(false);

            _versionText = UiBuilder.CreateText(root.transform, "Version", 15, SubTextColor, TextAnchor.MiddleCenter);
            UiBuilder.SetBox(_versionText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 24f), new Vector2(900f, 24f));

            // 右上角「设置」入口：只负责触发回调，面板由 SettingsPanel 显示
            var settings = UiBuilder.CreateButton(root.transform, "SettingsButton", string.Empty, SubTextColor, () => _onSettings?.Invoke());
            _settingsLabel = UiBuilder.FindLabel(settings);
            UiBuilder.SetBox(settings.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -24f), new Vector2(120f, 44f));
            _settingsButton = settings.gameObject;
            _settingsButton.SetActive(_onSettings != null);

            // 贴边的元素跟随安全区（刘海/挖孔）
            UiBuilder.FitSafeArea(_titleText.rectTransform);
            UiBuilder.FitSafeArea(_versionText.rectTransform);
            UiBuilder.FitSafeArea(settings.GetComponent<RectTransform>());

            OnLanguageChanged(null);
        }
    }
}
