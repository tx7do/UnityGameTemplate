using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace Main.UI
{
    /// <summary>
    /// 全屏过渡遮罩：场景切换前后挡住空白帧。
    ///
    /// 为什么需要它：Addressables.LoadSceneAsync 是 Single 模式，新场景激活的同一帧
    /// Splash 场景就被销毁。若游戏场景本身是空的、或首个相机要几帧后才渲染出内容，
    /// 中间会出现纯黑/纯白的空白帧（Splash 后空白就是这么来的）。
    ///
    /// 本组件由容器持有并 DontDestroyOnLoad，与场景生命周期解耦：
    /// 加载前 FadeIn 盖住，新场景就绪后再等一帧让相机完成清屏，然后 FadeOut。
    /// 遮罩比 PatchUI 层级更高，且不随 PatchUI 的显隐变化。
    /// </summary>
    public class ScreenFader : MonoBehaviour
    {
        private static ScreenFader _instance;

        private CanvasGroup _group;

        private Coroutine _fade;

        /// <summary>是否正在遮挡（遮住状态下 UI 面板可以安全隐藏）。</summary>
        public static bool IsCovered => _instance != null && _instance._group != null && _instance._group.alpha > 0.99f;

        /// <summary>确保实例存在并挂在 root 下（root 应已 DontDestroyOnLoad）。</summary>
        public static ScreenFader Ensure(Transform root)
        {
            if (_instance != null)
            {
                return _instance;
            }

            var go = new GameObject("ScreenFader");
            go.transform.SetParent(root, false);

            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue; // 压在 PatchUI 之上

            go.AddComponent<CanvasScaler>();
            go.AddComponent<GraphicRaycaster>();

            _instance = go.AddComponent<ScreenFader>();
            _instance._group = go.AddComponent<CanvasGroup>();
            _instance._group.blocksRaycasts = false;
            _instance._group.interactable = false;
            _instance._group.alpha = 1f; // 起始全黑，避免启动瞬间露出默认天空盒

            var image = new GameObject("Black").AddComponent<Image>();
            image.transform.SetParent(go.transform, false);
            image.color = Color.black;
            var rt = image.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            return _instance;
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }
        }

        /// <summary>淡入到全黑（遮挡）。</summary>
        public void Cover(float duration = 0.15f)
        {
            FadeTo(1f, duration, block: true);
        }

        /// <summary>从全黑淡出（露出场景）。</summary>
        public void Reveal(float duration = 0.2f)
        {
            FadeTo(0f, duration, block: false);
        }

        /// <summary>立即设定透明度，不播动画。</summary>
        public void SetImmediate(float alpha)
        {
            if (_fade != null)
            {
                StopCoroutine(_fade);
                _fade = null;
            }

            _group.alpha = alpha;
            _group.blocksRaycasts = alpha > 0.99f;
        }

        private void FadeTo(float target, float duration, bool block)
        {
            if (_fade != null)
            {
                StopCoroutine(_fade);
            }

            _group.blocksRaycasts = block;
            _fade = StartCoroutine(FadeRoutine(target, duration));
        }

        private IEnumerator FadeRoutine(float target, float duration)
        {
            var from = _group.alpha;
            if (duration <= 0f)
            {
                _group.alpha = target;
                _fade = null;
                yield break;
            }

            var elapsed = 0f;
            while (elapsed < duration)
            {
                // 用 unscaled：下载/加载期间可能压着 timeScale
                elapsed += Time.unscaledDeltaTime;
                _group.alpha = Mathf.Lerp(from, target, elapsed / duration);
                yield return null;
            }

            _group.alpha = target;
            _fade = null;
        }
    }
}
