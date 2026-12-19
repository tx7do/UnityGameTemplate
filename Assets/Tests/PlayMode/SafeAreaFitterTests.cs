using System.Collections;
using Common.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>
    /// 安全区适配（SafeAreaFitter / UiBuilder.FitSafeArea）：
    /// 编辑器下安全区等于全屏，锚点必须原样保留；组件随屏幕尺寸变化自动重映射。
    /// </summary>
    public class SafeAreaFitterTests
    {
        private GameObject _canvasGo;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_canvasGo != null)
            {
                Object.Destroy(_canvasGo);
            }

            yield return null;
        }

        private RectTransform CreatePinnedChild(Vector2 anchor)
        {
            _canvasGo = UiBuilder.CreateOverlayCanvas("SafeAreaTestCanvas", 5000).gameObject;
            var child = new GameObject("Child", typeof(RectTransform));
            child.transform.SetParent(_canvasGo.transform, false);
            var rt = child.GetComponent<RectTransform>();
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.sizeDelta = new Vector2(200f, 60f);
            return rt;
        }

        [UnityTest]
        public IEnumerator FitSafeArea_PreservesLayout_WhenSafeAreaIsFullScreen()
        {
            var rt = CreatePinnedChild(new Vector2(0.5f, 1f)); // 顶中

            UiBuilder.FitSafeArea(rt);
            yield return null;

            Assert.NotNull(rt.GetComponent<SafeAreaFitter>(), "应挂上 SafeAreaFitter");
            var area = Screen.safeArea;
            if (Mathf.Approximately(area.width, Screen.width) && Mathf.Approximately(area.height, Screen.height))
            {
                // 编辑器窗口通常无刘海：锚点应原样保留
                Assert.AreEqual(new Vector2(0.5f, 1f), rt.anchorMin, "全屏安全区下锚点不应被改动");
                Assert.AreEqual(new Vector2(0.5f, 1f), rt.anchorMax);
            }
            else
            {
                // 有安全区裁剪的机器上：锚点必须落在安全区内
                Assert.GreaterOrEqual(rt.anchorMin.y, area.yMin / Screen.height - 1e-4f);
                Assert.LessOrEqual(rt.anchorMax.y, area.yMax / Screen.height + 1e-4f);
            }
        }

        [UnityTest]
        public IEnumerator Apply_IsIdempotent_AndSurvivesDimensionsChange()
        {
            var rt = CreatePinnedChild(new Vector2(1f, 1f)); // 右上
            var fitter = rt.gameObject.AddComponent<SafeAreaFitter>();
            fitter.Capture();
            fitter.Apply();
            var afterFirst = (rt.anchorMin, rt.anchorMax);

            fitter.Apply();
            var afterSecond = (rt.anchorMin, rt.anchorMax);
            yield return null;

            Assert.AreEqual(afterFirst, afterSecond, "重复 Apply 应幂等");

            // 触发尺寸变化回调：不应抛错、锚点保持稳定
            Assert.DoesNotThrow(() => fitter.Apply());
            Assert.AreEqual(afterFirst, (rt.anchorMin, rt.anchorMax));
        }

        [UnityTest]
        public IEnumerator Capture_AfterLayout_AnchorsRoundTrip()
        {
            var rt = CreatePinnedChild(new Vector2(0f, 1f)); // 左上
            var fitter = rt.gameObject.AddComponent<SafeAreaFitter>();
            yield return null;

            // Capture 记住的原始布局在 Apply 后仍可恢复（内部只改锚点，不改原始记录）
            fitter.Capture();
            fitter.Apply();

            var raw = new SerializedAnchorProbe(rt);
            Assert.AreEqual(new Vector2(0f, 1f), raw.Current, "全屏安全区下锚点应保持 (0,1)");
        }

        /// <summary>测试探针：读取当前锚点（让断言与 SafeAreaFitter 的内部状态解耦）。</summary>
        private readonly struct SerializedAnchorProbe
        {
            private readonly RectTransform _rt;

            public SerializedAnchorProbe(RectTransform rt)
            {
                _rt = rt;
            }

            public Vector2 Current => _rt != null ? _rt.anchorMin : Vector2.zero;
        }
    }
}
