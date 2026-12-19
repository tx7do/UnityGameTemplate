using System;
using System.Collections.Generic;
using Common.Localization;
using Common.UI;
using Main.Games;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Main.UI
{
    /// <summary>
    /// 游戏大厅 UI：运行时代码构建的游戏列表（矩阵形态用）。
    ///
    /// games.json 只有 1 个游戏时 GameBootstrap 自动进入、不会创建本界面；
    /// N &gt; 1 时显示列表，点击按钮 → 回调 GameBootstrap 完成按需下载与进入。
    /// 生命周期：挂在 Splash 场景下，进入子游戏（Single 模式加载场景）时随之销毁；
    /// 退出子游戏回到大厅 = 重新加载 Splash 场景（会再次走到大厅分支）。
    /// </summary>
    public class GameHallUI : MonoBehaviour
    {
        private static readonly Color PanelColor = new(0f, 0f, 0f, 0.92f);
        private static readonly Color TextColor = Color.white;
        private static readonly Color SubTextColor = new(0.75f, 0.75f, 0.75f);
        private static readonly Color ButtonColor = new(0.18f, 0.42f, 0.78f);

        private TextMeshProUGUI _titleText;
        private TextMeshProUGUI _registryVersionText;
        private TextMeshProUGUI _settingsLabel;
        private GameRegistry _registry;
        private GameRegistry _builtinRegistry;

        // 每个游戏按钮的文字节点与状态（切语言时按新语言重新拼「游戏名 + 状态」）
        private readonly List<TextMeshProUGUI> _gameLabels = new List<TextMeshProUGUI>();
        private readonly List<GameInfo> _gameInfos = new List<GameInfo>();

        private void Awake()
        {
            Localization.LanguageChanged += OnLanguageChanged;
        }

        private void OnDestroy()
        {
            Localization.LanguageChanged -= OnLanguageChanged;
        }

        /// <summary>进入某游戏时收起大厅（PatchUI 会覆盖在最上层显示进度）。</summary>
        public void Hide()
        {
            gameObject.SetActive(false);
        }

        /// <summary>
        /// 创建大厅。每个游戏一行按钮：游戏名 + 当前状态（待下载/可更新/已就绪）。
        /// </summary>
        /// <param name="parent">挂在哪（传 GameBootstrap 的 transform，随场景销毁）</param>
        /// <param name="registry">服务端/内置注册表</param>
        /// <param name="builtinRegistry">内置注册表（用于计算状态文案，可为 null）</param>
        /// <param name="onEnter">点击某游戏时的回调</param>
        /// <param name="onSettings">右上角「设置」回调（大厅是 PatchUI 隐藏后唯一的界面，没有它就够不着设置）</param>
        public static GameHallUI Create(Transform parent, GameRegistry registry,
            GameRegistry builtinRegistry, Action<GameInfo> onEnter, Action onSettings = null)
        {
            var go = new GameObject("GameHallUI");
            if (parent != null)
            {
                go.transform.SetParent(parent, false);
            }

            var hall = go.AddComponent<GameHallUI>();
            hall.Build(registry, builtinRegistry, onEnter, onSettings);
            return hall;
        }

        private void Build(GameRegistry registry, GameRegistry builtinRegistry, Action<GameInfo> onEnter, Action onSettings)
        {
            _registry = registry;
            _builtinRegistry = builtinRegistry;

            var canvas = UiBuilder.CreateOverlayCanvas("HallCanvas", 900);
            canvas.transform.SetParent(transform, false);

            var root = UiBuilder.CreateImage(canvas.transform, "Panel", PanelColor);
            UiBuilder.Stretch(root.rectTransform);

            _titleText = UiBuilder.CreateText(root.transform, "Title", 34, TextColor, TextAnchor.MiddleCenter);
            UiBuilder.SetBox(_titleText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -90f), new Vector2(900f, 70f));

            _registryVersionText = UiBuilder.CreateText(root.transform, "Version", 15, SubTextColor, TextAnchor.MiddleCenter);
            UiBuilder.SetBox(_registryVersionText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 24f), new Vector2(900f, 24f));

            // 贴顶/贴底的两行跟随安全区（刘海/手势条）
            UiBuilder.FitSafeArea(_titleText.rectTransform);
            UiBuilder.FitSafeArea(_registryVersionText.rectTransform);

            // 中部滚动列表：多少个游戏都放得下（以前的静态排布超过 ~5 个就溢出屏幕）
            BuildGameList(root.transform, registry, onEnter);

            // 右上角「设置」：大厅显示期间 PatchUI 是隐藏的，这是唯一的设置入口
            if (onSettings != null)
            {
                var settingsButton = UiBuilder.CreateButton(root.transform, "SettingsButton",
                    string.Empty, new Color(0.35f, 0.35f, 0.40f), () => onSettings?.Invoke());
                UiBuilder.SetBox(settingsButton.GetComponent<RectTransform>(),
                    new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -24f), new Vector2(120f, 44f));
                UiBuilder.FitSafeArea(settingsButton.GetComponent<RectTransform>());
                _settingsLabel = UiBuilder.FindLabel(settingsButton);
            }

            RefreshLabels();
        }

        /// <summary>中部滚动区域：每行一个游戏按钮，行高固定、超出可滚。</summary>
        private void BuildGameList(Transform root, GameRegistry registry, Action<GameInfo> onEnter)
        {
            const float rowHeight = 64f;
            const float rowGap = 14f;
            const float rowWidth = 680f;

            var scrollGo = new GameObject("Scroll", typeof(RectTransform), typeof(ScrollRect));
            scrollGo.transform.SetParent(root, false);
            var scroll = scrollGo.GetComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.scrollSensitivity = 40;
            UiBuilder.SetBox(scrollGo.GetComponent<RectTransform>(),
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -60f), new Vector2(rowWidth + 40f, 560f));

            // Viewport 负责裁剪（RectMask2D 不需要贴图）
            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollGo.transform, false);
            var viewport = viewportGo.GetComponent<RectTransform>();
            UiBuilder.Stretch(viewport);
            scroll.viewport = viewport;

            // Content 顶对齐、高度随行数自动增长（LayoutGroup + Fitter）
            var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(viewportGo.transform, false);
            var content = contentGo.GetComponent<RectTransform>();
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(0f, 0f);

            var layout = contentGo.GetComponent<VerticalLayoutGroup>();
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlWidth = false;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            layout.spacing = rowGap;
            layout.padding = new RectOffset(0, 0, 10, 10);
            contentGo.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            foreach (var game in registry.games)
            {
                var current = game;
                var button = UiBuilder.CreateButton(contentGo.transform, $"Game_{current.id}", string.Empty, ButtonColor, () => onEnter?.Invoke(current));
                UiBuilder.SetBox(button.GetComponent<RectTransform>(),
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    Vector2.zero, new Vector2(rowWidth, rowHeight));
                // 行高交给 LayoutElement 声明，Content 的首选高度据此增长
                var element = button.gameObject.AddComponent<LayoutElement>();
                element.minHeight = rowHeight;
                element.preferredHeight = rowHeight;

                _gameInfos.Add(current);
                _gameLabels.Add(UiBuilder.FindLabel(button));
            }
        }

        private void OnLanguageChanged(string _)
        {
            RefreshLabels();
        }

        /// <summary>按当前语言刷新标题、版本行与各游戏按钮文案。</summary>
        private void RefreshLabels()
        {
            if (_titleText != null)
            {
                _titleText.text = DefaultLocalization.Get("ui.hall.title");
            }

            if (_registryVersionText != null && _registry != null)
            {
                _registryVersionText.text = DefaultLocalization.Format("ui.hall.version", _registry.version, _registry.games.Count);
            }

            // 设置按钮文案也随语言刷新（大厅显示期间它是唯一的设置入口）
            if (_settingsLabel != null)
            {
                _settingsLabel.text = DefaultLocalization.Get("ui.patch.settings");
            }

            for (var i = 0; i < _gameLabels.Count && i < _gameInfos.Count; i++)
            {
                var label = _gameLabels[i];
                if (label == null)
                {
                    continue;
                }

                var state = GameUpdateManager.StateLabel(_gameInfos[i], _builtinRegistry);
                label.text = $"{_gameInfos[i].name}    {state}";
            }
        }
    }
}
