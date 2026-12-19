using UnityEngine;

namespace Common.UI
{
    /// <summary>
    /// 让一个 RectTransform 跟随 <see cref="Screen.safeArea"/>：刘海、挖孔、圆角、
    /// 系统手势条都不会压住贴边的 UI（标题、版本号、右上角按钮、底部提示）。
    ///
    /// 原理：记下节点原本的锚点，再把它等比映射进安全区——
    /// 原本贴顶（anchorMax.y = 1）的元素贴到安全区顶部，居中的基本不动。
    /// 所以要求节点的父级铺满屏幕（Canvas 根或全屏面板）。
    /// 通常不直接挂，用 <see cref="UiBuilder.FitSafeArea"/>。
    /// </summary>
    public class SafeAreaFitter : MonoBehaviour
    {
        private Vector2 _anchorMin = Vector2.zero;
        private Vector2 _anchorMax = Vector2.one;
        private bool _captured;
        private bool _applying;

        /// <summary>记下当前锚点作为「原始布局」。</summary>
        public void Capture()
        {
            var rt = transform as RectTransform;
            if (rt == null)
            {
                return;
            }

            _anchorMin = rt.anchorMin;
            _anchorMax = rt.anchorMax;
            _captured = true;
        }

        /// <summary>按当前屏幕安全区重新映射锚点。</summary>
        public void Apply()
        {
            var rt = transform as RectTransform;
            if (rt == null || _applying)
            {
                return;
            }

            if (!_captured)
            {
                Capture();
            }

            var width = Screen.width;
            var height = Screen.height;
            if (width <= 0 || height <= 0)
            {
                return;
            }

            var area = Screen.safeArea;
            var xMin = area.xMin / width;
            var xMax = area.xMax / width;
            var yMin = area.yMin / height;
            var yMax = area.yMax / height;

            _applying = true;
            try
            {
                rt.anchorMin = new Vector2(
                    Mathf.LerpUnclamped(xMin, xMax, _anchorMin.x),
                    Mathf.LerpUnclamped(yMin, yMax, _anchorMin.y));
                rt.anchorMax = new Vector2(
                    Mathf.LerpUnclamped(xMin, xMax, _anchorMax.x),
                    Mathf.LerpUnclamped(yMin, yMax, _anchorMax.y));
            }
            finally
            {
                _applying = false;
            }
        }

        private void OnEnable()
        {
            Apply();
        }

        // 分辨率 / 方向变化时 RectTransform 的尺寸会变，顺带刷新安全区
        private void OnRectTransformDimensionsChange()
        {
            if (!_applying)
            {
                Apply();
            }
        }
    }
}
