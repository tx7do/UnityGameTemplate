using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HotUpdate.Home
{
    /// <summary>
    /// 关卡切换时的全屏遮罩（不依赖场景/预制体，运行时用代码构建）。
    ///
    /// GameFlow 在加载关卡前自动 <see cref="Show"/>，加载完成后自动 <see cref="Hide"/>。
    /// 也可以手动调用 <see cref="Show"/>/<see cref="Hide"/> 包裹自己的异步加载。
    /// 对象跨场景常驻（DontDestroyOnLoad），层级在 Canvas 最上层。
    /// </summary>
    public class LoadingOverlay : MonoBehaviour
    {
        private static LoadingOverlay _instance;

        private CanvasGroup _group;
        private TextMeshProUGUI _label;
        private Image _progressFill;

        /// <summary>显示遮罩（幂等）。</summary>
        public static void Show(string text = "加载中…")
        {
            Ensure();
            _instance._label.text = text;
            _instance._progressFill.fillAmount = 0f;
            _instance._group.alpha = 1f;
            _instance._group.blocksRaycasts = true;
            _instance.gameObject.SetActive(true);
        }

        /// <summary>隐藏遮罩（幂等）。</summary>
        public static void Hide()
        {
            if (_instance == null)
            {
                return;
            }

            _instance._group.alpha = 0f;
            _instance._group.blocksRaycasts = false;
            _instance.gameObject.SetActive(false);
        }

        /// <summary>设置进度（0~1），不传进度时显示不确定态。</summary>
        public static void SetProgress(float progress)
        {
            if (_instance == null)
            {
                return;
            }

            _instance._progressFill.fillAmount = Mathf.Clamp01(progress);
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private static void Ensure()
        {
            if (_instance != null)
            {
                return;
            }

            var go = new GameObject("[LoadingOverlay]", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
            DontDestroyOnLoad(go);

            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 2000;

            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;

            var overlay = go.AddComponent<LoadingOverlay>();
            overlay.Build(go);
            _instance = overlay;
        }

        private void Build(GameObject root)
        {
            _group = root.GetComponent<CanvasGroup>();

            // 纯黑底
            var bg = new GameObject("Bg", typeof(Image));
            bg.transform.SetParent(root.transform, false);
            var bgImage = bg.GetComponent<Image>();
            bgImage.color = new Color(0f, 0f, 0f, 0.92f);
            bgImage.raycastTarget = true;
            Stretch(bg.GetComponent<RectTransform>());

            _label = new GameObject("Label", typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            _label.transform.SetParent(root.transform, false);
            _label.text = "加载中…";
            _label.fontSize = 28;
            _label.color = Color.white;
            _label.alignment = TextAlignmentOptions.Center;
            _label.raycastTarget = false;
            var lrt = _label.rectTransform;
            lrt.anchorMin = lrt.anchorMax = new Vector2(0.5f, 0.5f);
            lrt.pivot = new Vector2(0.5f, 0.5f);
            lrt.anchoredPosition = new Vector2(0f, 24f);
            lrt.sizeDelta = new Vector2(900f, 80f);

            // 进度条
            var barBack = new GameObject("BarBack", typeof(Image));
            barBack.transform.SetParent(root.transform, false);
            var backImage = barBack.GetComponent<Image>();
            backImage.color = new Color(1f, 1f, 1f, 0.18f);
            backImage.raycastTarget = false;
            var brt = barBack.GetComponent<RectTransform>();
            brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 0.5f);
            brt.pivot = new Vector2(0.5f, 0.5f);
            brt.anchoredPosition = new Vector2(0f, -24f);
            brt.sizeDelta = new Vector2(640f, 14f);

            var fill = new GameObject("BarFill", typeof(Image));
            fill.transform.SetParent(barBack.transform, false);
            _progressFill = fill.GetComponent<Image>();
            _progressFill.color = new Color(0.30f, 0.78f, 0.42f);
            _progressFill.type = Image.Type.Filled;
            _progressFill.fillMethod = Image.FillMethod.Horizontal;
            _progressFill.fillAmount = 0f;
            _progressFill.raycastTarget = false;
            Stretch(fill.GetComponent<RectTransform>());

            _group.alpha = 0f;
            _group.blocksRaycasts = false;
            root.SetActive(false);
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}
