using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

namespace Common.UI
{
    /// <summary>
    /// 运行时代码构建 uGUI 的公共辅助（主包的 PatchUI / GameHallUI / SettingsPanel 与
    /// 热更侧的界面共用）。放在 Common 是因为主包与热更程序集都引用它，
    /// 不依赖任何场景、预制体或字体资产。
    /// </summary>
    public static class UiBuilder
    {
        private static Sprite _whiteSprite;

        /// <summary>1x1 白图，所有纯色 Image 共用。</summary>
        public static Sprite WhiteSprite =>
            _whiteSprite != null ? _whiteSprite : (_whiteSprite = CreateWhiteSprite());

        /// <summary>
        /// 创建 Overlay Canvas（含 Scaler/Raycaster），并确保 EventSystem 存在。
        /// 传了 parent 就挂到它下面（不传则留在场景根）。
        /// </summary>
        public static Canvas CreateOverlayCanvas(string name, int sortingOrder, Transform parent = null)
        {
            var canvasGO = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            if (parent != null)
            {
                canvasGO.transform.SetParent(parent, false);
            }

            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;

            var scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;

            EnsureEventSystem();
            return canvas;
        }

        /// <summary>确保场景中有 EventSystem，否则 Button 无法响应点击。</summary>
        public static void EnsureEventSystem()
        {
            if (UnityEngine.Object.FindFirstObjectByType<EventSystem>() != null)
            {
                return;
            }

            var go = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            // 项目只启用了新输入系统时 StandaloneInputModule 不可用；
            // 用反射添加 InputSystemUIInputModule，避免本程序集硬依赖 Unity.InputSystem 包
            var moduleType = Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
            if (moduleType != null)
            {
                go.AddComponent(moduleType);
                return;
            }
            go.AddComponent<StandaloneInputModule>();
#else
            go.AddComponent<StandaloneInputModule>();
#endif
        }

        public static TextMeshProUGUI CreateText(Transform parent, string name, int fontSize, Color color, TextAnchor alignment)
        {
            var go = new GameObject(name, typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);

            var text = go.GetComponent<TextMeshProUGUI>();
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = ToTmpAlignment(alignment);
            text.enableWordWrapping = true;
            text.overflowMode = TextOverflowModes.Overflow;
            text.raycastTarget = false;
            return text;
        }

        private static TextAlignmentOptions ToTmpAlignment(TextAnchor anchor)
        {
            switch (anchor)
            {
                case TextAnchor.UpperLeft: return TextAlignmentOptions.TopLeft;
                case TextAnchor.UpperCenter: return TextAlignmentOptions.Top;
                case TextAnchor.UpperRight: return TextAlignmentOptions.TopRight;
                case TextAnchor.MiddleLeft: return TextAlignmentOptions.Left;
                case TextAnchor.MiddleCenter: return TextAlignmentOptions.Center;
                case TextAnchor.MiddleRight: return TextAlignmentOptions.Right;
                case TextAnchor.LowerLeft: return TextAlignmentOptions.BottomLeft;
                case TextAnchor.LowerCenter: return TextAlignmentOptions.Bottom;
                case TextAnchor.LowerRight: return TextAlignmentOptions.BottomRight;
                default: return TextAlignmentOptions.Center;
            }
        }

        public static Image CreateImage(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(Image));
            go.transform.SetParent(parent, false);

            var image = go.GetComponent<Image>();
            image.sprite = WhiteSprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>创建带文字的按钮（返回按钮组件；文字在其子节点上）。</summary>
        public static Button CreateButton(Transform parent, string name, string label, Color color, Action onClick)
        {
            var image = CreateImage(parent, name, color);
            image.raycastTarget = true;

            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => onClick?.Invoke());

            var text = CreateText(image.transform, "Label", 22, Color.white, TextAnchor.MiddleCenter);
            text.text = label;
            Stretch(text.rectTransform);
            return button;
        }

        /// <summary>取按钮里的 Label 文本（CreateButton 把 Label 建在按钮子物体上）。</summary>
        public static TextMeshProUGUI FindLabel(Button button)
        {
            return button == null ? null : FindLabel(button.transform);
        }

        /// <summary>取某个节点下名为 "Label" 的文本。</summary>
        public static TextMeshProUGUI FindLabel(Transform node)
        {
            if (node == null)
            {
                return null;
            }

            foreach (var t in node.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (t.name == "Label")
                {
                    return t;
                }
            }

            return null;
        }

        private static Sprite CreateWhiteSprite()
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), 1f);
        }

        // ── RectTransform 布局辅助 ────────────────────────────────

        public static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        public static void SetBox(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 anchoredPosition, Vector2 size)
        {
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPosition;
            rt.sizeDelta = size;
        }

        /// <summary>
        /// 让节点跟随屏幕安全区（刘海/挖孔/圆角/系统手势条）。
        /// 必须在节点的锚点设置好之后调用：它记住当时的锚点，按安全区等比映射。
        /// 适用于「父节点铺满屏幕」的元素，全屏底图不要加。
        /// </summary>
        public static void FitSafeArea(RectTransform rt)
        {
            if (rt == null)
            {
                return;
            }

            var fitter = rt.GetComponent<SafeAreaFitter>();
            if (fitter == null)
            {
                fitter = rt.gameObject.AddComponent<SafeAreaFitter>();
            }

            fitter.Capture();
            fitter.Apply();
        }
    }
}
