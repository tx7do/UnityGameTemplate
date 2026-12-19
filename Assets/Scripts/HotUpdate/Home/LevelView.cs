using Common.Localization;
using Common.UI;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace HotUpdate.Home
{
    /// <summary>
    /// 示例玩法的 UI（可删）：纯代码构建，跨关卡常驻，游戏退出时由 <see cref="GameScope"/> 销毁。
    ///
    /// 结构：Canvas(overlay) → 顶部标题 + 分数 + 关卡名；底部「加一分」「下一关」「重置」三个按钮。
    /// 分数只订阅 <see cref="SampleEvents.ScoreChanged"/>，不直接碰 <see cref="SampleGame"/> 的数据，
    /// 演示「逻辑改数据 → 发事件 → UI 刷新」的解耦写法。
    ///
    /// 换成自己的玩法后删掉本文件即可；<see cref="LevelMarker"/> 里的关卡名/主题色
    /// 会被这里读到，用来刷新标题与按钮颜色。
    /// </summary>
    public class LevelView : MonoBehaviour
    {
        private static LevelView _instance;

        private static readonly Color TextColor = Color.white;
        private static readonly Color SubTextColor = new Color(0.75f, 0.78f, 0.85f, 1f);
        private static readonly Color PanelColor = new Color(0f, 0f, 0f, 0.35f);
        private static readonly Color ScoreColor = new Color(1f, 0.85f, 0.35f, 1f);
        private static readonly Color ButtonColor = new Color(0.22f, 0.48f, 0.90f, 1f);
        private static readonly Color ButtonAltColor = new Color(0.85f, 0.55f, 0.20f, 1f);
        private static readonly Color ButtonResetColor = new Color(0.45f, 0.45f, 0.50f, 1f);

        private TextMeshProUGUI _scoreText;
        private TextMeshProUGUI _levelText;
        private TextMeshProUGUI _hintText;
        private TextMeshProUGUI _addLabel;
        private TextMeshProUGUI _nextLabel;
        private TextMeshProUGUI _resetLabel;
        private TextMeshProUGUI _slotLabel;
        private Image _levelPanel;
        private Button _addButton;
        private int _levelIndex;

        /// <summary>确保 UI 存在（幂等），并按当前关卡刷新显示。</summary>
        public static void Ensure(int levelIndex)
        {
            if (_instance == null)
            {
                var go = new GameObject("[SampleGameUI]");
                DontDestroyOnLoad(go);
                GameScope.Track(go);
                _instance = go.AddComponent<LevelView>();
            }

            _instance.RefreshLevel(levelIndex);
            _instance.RefreshScore(SampleGame.State.score);
        }

        private void Awake()
        {
            Build();
        }

        private void OnEnable()
        {
            // 「活着 = 订阅着」：组件被销毁后订阅随之解除，下次 Ensure 新建的实例会重新订阅
            EventBus.Subscribe<SampleEvents.ScoreChanged>(OnScoreChanged);
            EventBus.Subscribe<SaveEvents.SlotChanged>(OnSlotChanged);
            SceneManager.sceneLoaded += OnSceneLoaded;
            Localization.LanguageChanged += OnLanguageChanged;
        }

        private void OnDisable()
        {
            EventBus.Unsubscribe<SampleEvents.ScoreChanged>(OnScoreChanged);
            EventBus.Unsubscribe<SaveEvents.SlotChanged>(OnSlotChanged);
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Localization.LanguageChanged -= OnLanguageChanged;

            // 正在销毁：把仍在飞的补间停掉，否则下一帧它会去碰已经销毁的 RectTransform
            TweenRunner.StopAll();
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
                GameScope.Untrack(gameObject);
            }
        }

        private void OnLanguageChanged(string _)
        {
            RefreshScore(SampleGame.State.score);
            RefreshLevel(_levelIndex);
            if (_hintText != null)
            {
                _hintText.text = Localization.Get("ui.sample.hint");
            }

            if (_addLabel != null)
            {
                _addLabel.text = Localization.Get("ui.sample.add");
            }

            if (_nextLabel != null)
            {
                _nextLabel.text = Localization.Get("ui.sample.next");
            }

            if (_resetLabel != null)
            {
                _resetLabel.text = Localization.Get("ui.sample.reset");
            }

            RefreshSlot();
        }

        /// <summary>刷新存档槽按钮文案（多档存档：点一下切到下一个槽）。</summary>
        private void RefreshSlot()
        {
            if (_slotLabel != null)
            {
                _slotLabel.text = string.Format(Localization.Get("ui.sample.slot"), SampleGame.ActiveSlot);
            }
        }

        private void OnSlotClicked()
        {
            // 切到下一个槽（0..MaxSlot 循环）。换槽 = 换一整套存档数据，
            // 所以分数/关卡都要按新槽的档重新刷新，再走一次进入流程把场景切到新档的关卡。
            SampleGame.SwitchSlot(SampleGame.ActiveSlot + 1);
            RefreshSlot();
            SampleGame.Enter();
        }

        private void OnScoreChanged(SampleEvents.ScoreChanged evt)
        {
            RefreshScore(evt.score);
        }

        private void OnSlotChanged(SaveEvents.SlotChanged evt)
        {
            RefreshSlot();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            // 关卡场景加载完才有 LevelMarker 可读，重新按当前关卡刷新一次
            RefreshLevel(SampleGame.State.levelIndex);
        }

        private void RefreshScore(int score)
        {
            if (_scoreText != null)
            {
                _scoreText.text = string.Format(Localization.Get("ui.sample.score"), score);
            }
        }

        private void RefreshLevel(int levelIndex)
        {
            _levelIndex = levelIndex;

            if (_levelText == null)
            {
                return;
            }

            var marker = FindMarker();
            var levelName = marker != null
                ? marker.levelName
                : string.Format(Localization.Get("ui.sample.level"), levelIndex + 1);
            var accent = marker != null ? marker.accent : ButtonColor;

            _levelText.text = levelName;
            if (_levelPanel != null)
            {
                _levelPanel.color = new Color(accent.r, accent.g, accent.b, 0.22f);
            }

            if (_addButton != null)
            {
                var image = _addButton.targetGraphic as Image;
                if (image != null)
                {
                    image.color = accent;
                }
            }
        }

        private static LevelMarker FindMarker()
        {
            var markers = FindObjectsByType<LevelMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            return markers.Length > 0 ? markers[0] : null;
        }

        // ── UI 构建（纯代码，公共部分走 Common.UI.UiBuilder） ────

        private void Build()
        {
            var canvasGO = UiBuilder.CreateOverlayCanvas("Canvas", 100, transform).gameObject;

            var root = UiBuilder.CreateImage(canvasGO.transform, "Root", new Color(0f, 0f, 0f, 0f));
            UiBuilder.Stretch(root.rectTransform);

            // 顶部：关卡名条
            var header = UiBuilder.CreateImage(root.transform, "Header", PanelColor);
            UiBuilder.SetBox(header.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -24f), new Vector2(560f, 56f));
            _levelPanel = header;

            _levelText = UiBuilder.CreateText(header.transform, "LevelName", 26, TextColor, TextAnchor.MiddleCenter);
            _levelText.enableWordWrapping = false;
            UiBuilder.Stretch(_levelText.rectTransform);
            _levelText.text = string.Format(Localization.Get("ui.sample.level"), 1);

            // 分数
            _scoreText = UiBuilder.CreateText(root.transform, "Score", 44, ScoreColor, TextAnchor.MiddleCenter);
            _scoreText.enableWordWrapping = false;
            UiBuilder.SetBox(_scoreText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 60f), new Vector2(560f, 80f));

            // 底部按钮
            var buttons = UiBuilder.CreateImage(root.transform, "Buttons", new Color(0f, 0f, 0f, 0f));
            UiBuilder.SetBox(buttons.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 64f), new Vector2(900f, 72f));

            _addButton = UiBuilder.CreateButton(buttons.transform, "AddButton", string.Empty, ButtonColor, OnAddClicked);
            _addLabel = UiBuilder.FindLabel(_addButton);
            UiBuilder.SetBox(_addButton.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(0f, 0f), new Vector2(240f, 64f));

            var next = UiBuilder.CreateButton(buttons.transform, "NextLevelButton", string.Empty, ButtonAltColor, SampleGame.NextLevel);
            _nextLabel = UiBuilder.FindLabel(next);
            UiBuilder.SetBox(next.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(240f, 64f));

            var reset = UiBuilder.CreateButton(buttons.transform, "ResetButton", string.Empty, ButtonResetColor, SampleGame.ResetProgress);
            _resetLabel = UiBuilder.FindLabel(reset);
            UiBuilder.SetBox(reset.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                Vector2.zero, new Vector2(240f, 64f));

            // 存档槽（多档存档）：左上角显示当前槽，点一下切下一个槽
            var slotButton = UiBuilder.CreateButton(root.transform, "SlotButton", string.Empty, ButtonResetColor, OnSlotClicked);
            _slotLabel = UiBuilder.FindLabel(slotButton);
            UiBuilder.SetBox(slotButton.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(24f, -24f), new Vector2(180f, 56f));
            RefreshSlot();

            // 底部提示
            _hintText = UiBuilder.CreateText(root.transform, "Hint", 16, SubTextColor, TextAnchor.MiddleCenter);
            _hintText.enableWordWrapping = false;
            UiBuilder.SetBox(_hintText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 22f), new Vector2(900f, 24f));
            _hintText.text = Localization.Get("ui.sample.hint");

            // 贴边的元素跟随安全区
            UiBuilder.FitSafeArea(header.rectTransform);
            UiBuilder.FitSafeArea(slotButton.GetComponent<RectTransform>());
            UiBuilder.FitSafeArea(_hintText.rectTransform);
        }

        private void OnAddClicked()
        {
            SampleGame.AddScore();

            // Tween 反馈：按钮弹一下再回弹
            var rt = _addButton.transform;
            Tween.ScaleTo(rt, Vector3.one * 0.9f, 0.08f, Tween.Ease.OutQuad, () =>
                Tween.ScaleTo(rt, Vector3.one, 0.16f, Tween.Ease.OutBack));
        }
    }
}
