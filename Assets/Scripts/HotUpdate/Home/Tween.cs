using System;
using UnityEngine;

namespace HotUpdate.Home
{
    /// <summary>
    /// 极简补间（Tween）工具：数值/位置/缩放/透明度等常用动画，无需引入 DOTween。
    ///
    /// 用法：
    /// <code>
    /// Tween.To(1f, 0f, 0.3f, v => canvasGroup.alpha = v);
    /// Tween.Delay(0.5f, () => Debug.Log("0.5 秒后"));
    /// Tween.MoveTo(transform, targetPos, 0.25f, Ease.OutQuad);
    /// </code>
    ///
    /// 约定：默认使用不受 Time.timeScale 影响的 unscaled 时间（暂停时 UI 动画仍可播），
    /// 传 useUnscaled: false 则跟随暂停。补间由 TweenRunner 协程驱动，场景/对象销毁后自动停止。
    /// </summary>
    public static class Tween
    {
        public enum Ease
        {
            Linear,
            InQuad,
            OutQuad,
            InOutQuad,
            InCubic,
            OutCubic,
            InOutCubic,
            OutBack,
        }

        /// <summary>数值从 from 补间到 to。</summary>
        public static CoroutineHandle To(float from, float to, float duration, Action<float> onUpdate,
            Ease ease = Ease.OutQuad, Action onComplete = null, bool useUnscaled = true)
        {
            return TweenRunner.Start(ValueRoutine(from, to, duration, onUpdate, ease, onComplete, useUnscaled));
        }

        /// <summary>延时回调。</summary>
        public static CoroutineHandle Delay(float seconds, Action onComplete, bool useUnscaled = true)
        {
            return TweenRunner.Start(DelayRoutine(seconds, onComplete, useUnscaled));
        }

        /// <summary>世界坐标移动。</summary>
        public static CoroutineHandle MoveTo(Transform target, Vector3 to, float duration,
            Ease ease = Ease.OutQuad, Action onComplete = null, bool useUnscaled = true)
        {
            if (target == null)
            {
                return default;
            }
            var from = target.position;
            return To(0f, 1f, duration, t =>
                {
                    if (target != null)
                    {
                        target.position = Vector3.LerpUnclamped(from, to, t);
                    }
                },
                ease, onComplete, useUnscaled);
        }

        /// <summary>缩放补间（相对当前值的绝对目标）。</summary>
        public static CoroutineHandle ScaleTo(Transform target, Vector3 to, float duration,
            Ease ease = Ease.OutQuad, Action onComplete = null, bool useUnscaled = true)
        {
            if (target == null)
            {
                return default;
            }
            var from = target.localScale;
            return To(0f, 1f, duration, t =>
                {
                    if (target != null)
                    {
                        target.localScale = Vector3.LerpUnclamped(from, to, t);
                    }
                },
                ease, onComplete, useUnscaled);
        }

        /// <summary>CanvasGroup 透明度补间。</summary>
        public static CoroutineHandle FadeTo(CanvasGroup group, float to, float duration,
            Ease ease = Ease.OutQuad, Action onComplete = null, bool useUnscaled = true)
        {
            if (group == null)
            {
                return default;
            }
            var from = group.alpha;
            return To(from, to, duration, v =>
                {
                    if (group != null)
                    {
                        group.alpha = v;
                    }
                }, ease, onComplete, useUnscaled);
        }

        /// <summary>缓动曲线求值（0~1 输入，0~1 输出；OutBack 中段会超过 1）。</summary>
        public static float Evaluate(float t, Ease ease)
        {
            t = Mathf.Clamp01(t);
            switch (ease)
            {
                case Ease.InQuad: return t * t;
                case Ease.OutQuad: return 1f - (1f - t) * (1f - t);
                case Ease.InOutQuad: return t < 0.5f ? 2f * t * t : 1f - Mathf.Pow(-2f * t + 2f, 2f) / 2f;
                case Ease.InCubic: return t * t * t;
                case Ease.OutCubic: return 1f - Mathf.Pow(1f - t, 3f);
                case Ease.InOutCubic: return t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) / 2f;
                case Ease.OutBack:
                {
                    const float c1 = 1.70158f;
                    const float c3 = c1 + 1f;
                    return 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
                }
                default: return t;
            }
        }

        private static System.Collections.IEnumerator ValueRoutine(float from, float to, float duration,
            Action<float> onUpdate, Ease ease, Action onComplete, bool useUnscaled)
        {
            if (duration <= 0f)
            {
                onUpdate?.Invoke(to);
                onComplete?.Invoke();
                yield break;
            }

            var elapsed = 0f;
            while (elapsed < duration)
            {
                var t = Mathf.Clamp01(elapsed / duration);
                onUpdate?.Invoke(Mathf.LerpUnclamped(from, to, Evaluate(t, ease)));
                elapsed += useUnscaled ? Time.unscaledDeltaTime : Time.deltaTime;
                yield return null;
            }

            onUpdate?.Invoke(to);
            onComplete?.Invoke();
        }

        private static System.Collections.IEnumerator DelayRoutine(float seconds, Action onComplete, bool useUnscaled)
        {
            var elapsed = 0f;
            while (elapsed < seconds)
            {
                elapsed += useUnscaled ? Time.unscaledDeltaTime : Time.deltaTime;
                yield return null;
            }

            onComplete?.Invoke();
        }
    }

    /// <summary>补间句柄：可 Stop() 取消正在播放的补间。</summary>
    public readonly struct CoroutineHandle
    {
        private readonly TweenRunner _runner;
        private readonly Coroutine _coroutine;

        internal CoroutineHandle(TweenRunner runner, Coroutine coroutine)
        {
            _runner = runner;
            _coroutine = coroutine;
        }

        public void Stop()
        {
            if (_runner != null && _coroutine != null)
            {
                _runner.StopCoroutine(_coroutine);
            }
        }
    }

    /// <summary>
    /// 补间协程宿主：隐藏的 DontDestroyOnLoad 对象，首次使用时创建。
    /// 公开类是为了让测试程序集能调 <see cref="StopAll"/>。
    /// </summary>
    public sealed class TweenRunner : MonoBehaviour
    {
        private static TweenRunner _instance;

        public static CoroutineHandle Start(System.Collections.IEnumerator routine)
        {
            if (_instance == null)
            {
                var go = new GameObject("[TweenRunner]") { hideFlags = HideFlags.HideInHierarchy };
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<TweenRunner>();
            }

            return new CoroutineHandle(_instance, _instance.StartCoroutine(routine));
        }

        /// <summary>停掉所有正在播放的补间（UI 销毁前调用，避免回调去碰已销毁的对象）。</summary>
        public static void StopAll()
        {
            if (_instance != null)
            {
                _instance.StopAllCoroutines();
            }
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }
        }
    }
}
