using HotUpdate.Game;
using NUnit.Framework;

namespace EditorTests
{
    /// <summary>补间缓动曲线的边界与单调性。</summary>
    public class TweenTests
    {
        [Test]
        public void Evaluate_EndpointsAreExact()
        {
            foreach (Tween.Ease ease in System.Enum.GetValues(typeof(Tween.Ease)))
            {
                Assert.AreEqual(0f, Tween.Evaluate(0f, ease), 1e-4f, $"{ease} 起点不为 0");
                Assert.AreEqual(1f, Tween.Evaluate(1f, ease), 1e-4f, $"{ease} 终点不为 1");
            }
        }

        [Test]
        public void Evaluate_ClampsOutOfRange()
        {
            Assert.AreEqual(0f, Tween.Evaluate(-1f, Tween.Ease.OutQuad), 1e-4f);
            Assert.AreEqual(1f, Tween.Evaluate(2f, Tween.Ease.OutQuad), 1e-4f);
        }

        [Test]
        public void Evaluate_Linear_IsIdentity()
        {
            Assert.AreEqual(0.25f, Tween.Evaluate(0.25f, Tween.Ease.Linear), 1e-4f);
            Assert.AreEqual(0.75f, Tween.Evaluate(0.75f, Tween.Ease.Linear), 1e-4f);
        }

        [Test]
        public void Evaluate_MonotonicForNonBackEases()
        {
            var eases = new[]
            {
                Tween.Ease.Linear, Tween.Ease.InQuad, Tween.Ease.OutQuad, Tween.Ease.InOutQuad,
                Tween.Ease.InCubic, Tween.Ease.OutCubic, Tween.Ease.InOutCubic,
            };

            foreach (var ease in eases)
            {
                var prev = 0f;
                for (var i = 1; i <= 100; i++)
                {
                    var v = Tween.Evaluate(i / 100f, ease);
                    Assert.GreaterOrEqual(v, prev, $"{ease} 在 {i}% 处非单调");
                    prev = v;
                }
            }
        }

        [Test]
        public void Evaluate_OutBack_OvershootsBeforeSettling()
        {
            // OutBack 中段会冲过 1 再回落，这是它和单调缓动的区别
            var peak = 0f;
            for (var i = 0; i <= 100; i++)
            {
                peak = System.Math.Max(peak, Tween.Evaluate(i / 100f, Tween.Ease.OutBack));
            }

            Assert.Greater(peak, 1f);
        }
    }
}
