using Common.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace HotUpdate.Game
{
    /// <summary>
    /// 示例玩法的 UI（可删）：纯代码构建，跨关卡常驻。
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

        private static Sprite _whiteSprite;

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
                _instance = go.AddComponent<LevelView>();
            }

            _instance.RefreshLevel(levelIndex);
            _instance.RefreshScore(SampleGame.State.score);
        }

        // 订阅放在 Awake/OnDestroy：GameObject 上 AddComponent 会先跑 Awake，
        // 此时 OnEnable 还没跑；若把订阅放 OnEnable，Ensure() 里紧接着的 RefreshScore
        // 之外的事件会收不到。用 Awake/OnDestroy 保证「组件活着 = 订阅着」。
        private void Awake()
        {
            // 跨用例的静态事件必须配对解除：LevelView 是 DontDestroyOnLoad 的常驻单例，
            // 上一次 PlayMode 用例的实例可能还没被销毁（Awake 已跑过），
            // 所以订阅放在 OnEnable/OnDisable，保证「活着 = 订阅着」，不会重复订阅。
            Build();
        }

        private void OnEnable()
        {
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

        // ── UI 构建（纯代码，不依赖场景与预制体） ──────────────────

        private void Build()
        {
            var canvasGO = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGO.transform.SetParent(transform, false);
            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;

            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;

            EnsureEventSystem();

            var root = CreatePanel(canvasGO.transform, "Root", new Color(0f, 0f, 0f, 0f), false);
            Stretch(root.rectTransform);

            // 顶部：关卡名条
            var header = CreatePanel(root.transform, "Header", PanelColor, false);
            SetBox(header.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -24f), new Vector2(560f, 56f));
            _levelPanel = header;

            _levelText = CreateText(header.transform, "LevelName", 26, TextColor, TextAnchor.MiddleCenter);
            Stretch(_levelText.rectTransform);
            _levelText.text = string.Format(Localization.Get("ui.sample.level"), 1);

            // 分数
            _scoreText = CreateText(root.transform, "Score", 44, ScoreColor, TextAnchor.MiddleCenter);
            SetBox(_scoreText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 60f), new Vector2(560f, 80f));

            // 底部按钮
            var buttons = CreatePanel(root.transform, "Buttons", new Color(0f, 0f, 0f, 0f), false);
            SetBox(buttons.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 64f), new Vector2(900f, 72f));

            _addButton = CreateButton(buttons.transform, "AddButton", string.Empty, ButtonColor, OnAddClicked);
            _addLabel = FindLabel(_addButton);
            SetBox(_addButton.GetComponent<RectTransform>(), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(240f, 64f));

            var next = CreateButton(buttons.transform, "NextLevelButton", string.Empty, ButtonAltColor, SampleGame.NextLevel);
            _nextLabel = FindLabel(next);
            SetBox(next.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(240f, 64f));

            var reset = CreateButton(buttons.transform, "ResetButton", string.Empty, ButtonResetColor, SampleGame.ResetProgress);
            _resetLabel = FindLabel(reset);
            SetBox(reset.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(240f, 64f));

            // 存档槽（多档存档）：左上角显示当前槽，点一下切下一个槽
            var slotButton = CreateButton(root.transform, "SlotButton", string.Empty, ButtonResetColor, OnSlotClicked);
            _slotLabel = FindLabel(slotButton);
            SetBox(slotButton.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -24f), new Vector2(180f, 56f));
            RefreshSlot();

            // 底部提示
            _hintText = CreateText(root.transform, "Hint", 16, SubTextColor, TextAnchor.MiddleCenter);
            SetBox(_hintText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 22f), new Vector2(900f, 24f));
            _hintText.text = Localization.Get("ui.sample.hint");
        }

        private void OnAddClicked()
        {
            SampleGame.AddScore();

            // Tween 反馈：按钮弹一下再回弹
            var rt = _addButton.transform;
            Tween.ScaleTo(rt, Vector3.one * 0.9f, 0.08f, Tween.Ease.OutQuad, () =>
                Tween.ScaleTo(rt, Vector3.one, 0.16f, Tween.Ease.OutBack));
        }

        private static void EnsureEventSystem()
        {
            if (FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() != null)
            {
                return;
            }

            var go = new GameObject("EventSystem", typeof(UnityEngine.EventSystems.EventSystem));
            DontDestroyOnLoad(go);
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            var moduleType = System.Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
            if (moduleType != null)
            {
                go.AddComponent(moduleType);
                return;
            }
#endif
            go.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
        }

        private static Sprite WhiteSprite()
        {
            if (_whiteSprite != null)
            {
                return _whiteSprite;
            }

            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            _whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), 1f);
            return _whiteSprite;
        }

        private static Image CreatePanel(Transform parent, string name, Color color, bool raycast)
        {
            var go = new GameObject(name, typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = WhiteSprite();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        private static TextMeshProUGUI CreateText(Transform parent, string name, int fontSize, Color color, TextAnchor alignment)
        {
            var go = new GameObject(name, typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var text = go.GetComponent<TextMeshProUGUI>();
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = ToAlignment(alignment);
            text.enableWordWrapping = false;
            text.raycastTarget = false;
            return text;
        }

        private static Button CreateButton(Transform parent, string name, string label, Color color, System.Action onClick)
        {
            var image = CreatePanel(parent, name, color, true);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => onClick?.Invoke());

            var text = CreateText(image.transform, "Label", 24, Color.white, TextAnchor.MiddleCenter);
            text.text = label;
            Stretch(text.rectTransform);
            return button;
        }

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

        private static TextAlignmentOptions ToAlignment(TextAnchor anchor)
        {
            switch (anchor)
            {
                case TextAnchor.UpperLeft: return TextAlignmentOptions.TopLeft;
                case TextAnchor.UpperCenter: return TextAlignmentOptions.Top;
                case TextAnchor.UpperRight: return TextAlignmentOptions.TopRight;
                case TextAnchor.MiddleLeft: return TextAlignmentOptions.Left;
                case TextAnchor.MiddleRight: return TextAlignmentOptions.Right;
                case TextAnchor.LowerLeft: return TextAlignmentOptions.BottomLeft;
                case TextAnchor.LowerCenter: return TextAlignmentOptions.Bottom;
                case TextAnchor.LowerRight: return TextAlignmentOptions.BottomRight;
                default: return TextAlignmentOptions.Center;
            }
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void SetBox(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 anchoredPosition, Vector2 size)
        {
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPosition;
            rt.sizeDelta = size;
        }
    }
}
