using Common.UI;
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
    /// 对象跨场景常驻（DontDestroyOnLoad），层级在 Canvas 最上层；游戏退出时由
    /// <see cref="GameScope"/> 自动销毁，下次 Show 再建。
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
                GameScope.Untrack(gameObject);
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
            GameScope.Track(go);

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
            var bg = UiBuilder.CreateImage(root.transform, "Bg", new Color(0f, 0f, 0f, 0.92f));
            bg.raycastTarget = true;
            UiBuilder.Stretch(bg.rectTransform);

            _label = UiBuilder.CreateText(root.transform, "Label", 28, Color.white, TextAnchor.MiddleCenter);
            _label.text = "加载中…";
            UiBuilder.SetBox(_label.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 24f), new Vector2(900f, 80f));

            // 进度条
            var barBack = UiBuilder.CreateImage(root.transform, "BarBack", new Color(1f, 1f, 1f, 0.18f));
            UiBuilder.SetBox(barBack.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, -24f), new Vector2(640f, 14f));

            _progressFill = UiBuilder.CreateImage(barBack.transform, "BarFill", new Color(0.30f, 0.78f, 0.42f));
            _progressFill.type = Image.Type.Filled;
            _progressFill.fillMethod = Image.FillMethod.Horizontal;
            _progressFill.fillAmount = 0f;
            UiBuilder.Stretch(_progressFill.rectTransform);

            _group.alpha = 0f;
            _group.blocksRaycasts = false;
            root.SetActive(false);
        }
    }
}
