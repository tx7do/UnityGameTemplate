using System.Collections;
using HotUpdate.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>补间（Tween）的运行时行为：协程驱动、完成回调、Stop 取消、零时长直达。</summary>
    public class TweenRuntimeTests
    {
        [UnityTest]
        public IEnumerator To_CompletesAndCallsBack()
        {
            var last = -1f;
            var completed = 0;

            Tween.To(0f, 10f, 0.05f, v => last = v, Tween.Ease.Linear, () => completed++);
            yield return new WaitForSecondsRealtime(0.2f);

            Assert.AreEqual(10f, last, 1e-3f);
            Assert.AreEqual(1, completed);
        }

        [UnityTest]
        public IEnumerator To_ZeroDuration_JumpsToTargetImmediately()
        {
            var last = -1f;
            var completed = 0;

            Tween.To(0f, 5f, 0f, v => last = v, Tween.Ease.OutQuad, () => completed++);
            yield return null;

            Assert.AreEqual(5f, last, 1e-4f);
            Assert.AreEqual(1, completed);
        }

        [UnityTest]
        public IEnumerator To_Stop_PreventsCompletion()
        {
            var completed = 0;

            var handle = Tween.To(0f, 1f, 1f, _ => { }, Tween.Ease.Linear, () => completed++);
            handle.Stop();
            yield return new WaitForSecondsRealtime(0.2f);

            Assert.AreEqual(0, completed, "Stop 后不应再触发完成回调");
        }

        [UnityTest]
        public IEnumerator Delay_FiresAfterDuration()
        {
            var fired = 0;

            Tween.Delay(0.05f, () => fired++);
            yield return new WaitForSecondsRealtime(0.25f);

            Assert.AreEqual(1, fired);
        }

        [UnityTest]
        public IEnumerator Delay_ZeroSeconds_FiresNextFrame()
        {
            var fired = 0;

            Tween.Delay(0f, () => fired++);
            yield return null;

            Assert.AreEqual(1, fired);
        }

        [UnityTest]
        public IEnumerator ScaleTo_ReachesTarget()
        {
            var go = new GameObject("TweenTarget");
            try
            {
                Tween.ScaleTo(go.transform, Vector3.one * 2f, 0.05f, Tween.Ease.Linear);
                yield return new WaitForSecondsRealtime(0.2f);

                Assert.AreEqual(2f, go.transform.localScale.x, 1e-3f);
            }
            finally
            {
                Object.Destroy(go);
            }
        }

        [UnityTest]
        public IEnumerator MoveTo_ReachesTarget()
        {
            var go = new GameObject("TweenMoveTarget");
            try
            {
                Tween.MoveTo(go.transform, new Vector3(3f, 4f, 0f), 0.05f, Tween.Ease.Linear);
                yield return new WaitForSecondsRealtime(0.2f);

                Assert.AreEqual(3f, go.transform.position.x, 1e-3f);
                Assert.AreEqual(4f, go.transform.position.y, 1e-3f);
            }
            finally
            {
                Object.Destroy(go);
            }
        }

        [UnityTest]
        public IEnumerator FadeTo_ReachesTargetAlpha()
        {
            var go = new GameObject("TweenFadeTarget");
            try
            {
                var group = go.AddComponent<CanvasGroup>();
                group.alpha = 1f;

                Tween.FadeTo(group, 0f, 0.05f, Tween.Ease.Linear);
                yield return new WaitForSecondsRealtime(0.2f);

                Assert.AreEqual(0f, group.alpha, 1e-3f);
            }
            finally
            {
                Object.Destroy(go);
            }
        }

        [UnityTest]
        public IEnumerator To_UnscaledTrue_IgnoresTimeScale()
        {
            var last = -1f;
            Time.timeScale = 0f;
            try
            {
                Tween.To(0f, 1f, 0.05f, v => last = v, Tween.Ease.Linear, null, useUnscaled: true);
                yield return new WaitForSecondsRealtime(0.25f);

                Assert.AreEqual(1f, last, 1e-3f, "unscaled 补间在 timeScale=0 时也应走完");
            }
            finally
            {
                Time.timeScale = 1f;
            }
        }

        [UnityTest]
        public IEnumerator StopAll_CancelsRunningTweens()
        {
            var go = new GameObject("tween_stop_all_ut");
            var completed = 0;

            Tween.ScaleTo(go.transform, Vector3.one * 2f, 0.5f, Tween.Ease.Linear, () => completed++);
            TweenRunner.StopAll();

            yield return new WaitForSecondsRealtime(0.6f);

            Assert.AreEqual(0, completed, "StopAll 之后补间不应再跑到完成回调");
            Object.Destroy(go);
        }
    }
}
