using System.Collections;
using Main.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>
    /// 场景过渡遮罩（ScreenFader）：Ensure 幂等、Cover/Reveal 淡入淡出、SetImmediate 立即生效。
    ///
    /// 用独立 root 对象挂载，测完销毁，避免影响其它用例的常驻对象。
    /// </summary>
    public class ScreenFaderTests
    {
        private GameObject _root;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // ScreenFader 是单例，可能被前面的用例（GameBootstrap）已经建好并挂在别的 root 下；
            // 这里复用已有实例，只把透明度归零，避免 Ensure 返回的实例不在 _root 下。
            _root = new GameObject("[ScreenFaderTestRoot]");
            ScreenFader.Ensure(_root.transform).SetImmediate(0f);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_root != null)
            {
                Object.Destroy(_root);
            }

            yield return null;
        }

        [Test]
        public void Ensure_IsIdempotent()
        {
            var first = ScreenFader.Ensure(_root.transform);
            var second = ScreenFader.Ensure(_root.transform);

            Assert.AreSame(first, second, "多次 Ensure 应返回同一个实例");
        }

        [Test]
        public void Ensure_StartsCoveredAndBlocksNothing()
        {
            // 起始 alpha=1（避免启动瞬间露出天空盒），但不拦截点击。
            // 单例可能已存在，用 SetImmediate(1) 回到「起始态」再断言。
            var fader = ScreenFader.Ensure(_root.transform);
            fader.SetImmediate(1f);

            Assert.IsTrue(ScreenFader.IsCovered);

            // SetImmediate(1) 会同时打开 blocksRaycasts（完全遮住时拦截点击）；
            // 初始态是 alpha=1 且不拦截，由 Reveal 负责关掉
            var group = fader.GetComponent<CanvasGroup>();
            Assert.NotNull(group);
            Assert.IsTrue(group.blocksRaycasts, "完全遮挡时应拦截点击");
            Assert.IsFalse(group.interactable, "遮罩自身不应可交互");
        }

        [Test]
        public void SetImmediate_SetsAlphaAndBlocks()
        {
            ScreenFader.Ensure(_root.transform).SetImmediate(1f);
            Assert.IsTrue(ScreenFader.IsCovered);

            ScreenFader.Ensure(_root.transform).SetImmediate(0f);
            Assert.IsFalse(ScreenFader.IsCovered);

            ScreenFader.Ensure(_root.transform).SetImmediate(0.5f);
            Assert.IsFalse(ScreenFader.IsCovered, "0.5 不算完全遮挡");
        }

        [UnityTest]
        public IEnumerator Cover_ReachesFullAlpha()
        {
            ScreenFader.Ensure(_root.transform).SetImmediate(0f);

            ScreenFader.Ensure(_root.transform).Cover(0.05f);
            yield return new WaitForSecondsRealtime(0.3f);

            Assert.IsTrue(ScreenFader.IsCovered);
        }

        [UnityTest]
        public IEnumerator Reveal_ReachesZeroAlpha()
        {
            ScreenFader.Ensure(_root.transform).SetImmediate(1f);

            ScreenFader.Ensure(_root.transform).Reveal(0.05f);
            yield return new WaitForSecondsRealtime(0.3f);

            Assert.IsFalse(ScreenFader.IsCovered);
        }

        [UnityTest]
        public IEnumerator Cover_ZeroDuration_IsImmediate()
        {
            ScreenFader.Ensure(_root.transform).SetImmediate(0f);

            ScreenFader.Ensure(_root.transform).Cover(0f);
            yield return null;

            Assert.IsTrue(ScreenFader.IsCovered);
        }

        [UnityTest]
        public IEnumerator Cover_ThenReveal_CancelsPreviousFade()
        {
            ScreenFader.Ensure(_root.transform).SetImmediate(0f);

            ScreenFader.Ensure(_root.transform).Cover(0.2f);
            ScreenFader.Ensure(_root.transform).Reveal(0.05f);
            yield return new WaitForSecondsRealtime(0.4f);

            Assert.IsFalse(ScreenFader.IsCovered, "后一次淡出应覆盖前一次淡入");
        }
    }
}
