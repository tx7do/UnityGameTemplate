using System;
using System.Collections.Generic;
using UnityEngine;

namespace HotUpdate.Home
{
    /// <summary>
    /// 游戏作用域：热更代码创建的「常驻东西」都登记在这里，游戏退出时一次清干净。
    ///
    /// 解决的问题：热更侧的界面、音频、遮罩这些对象都是 DontDestroyOnLoad 的，
    /// 以前 <see cref="GameMain.Exit"/> 不会销毁它们——上一款游戏的 HUD、BGM、关卡场景
    /// 会被带回大厅、带进下一款游戏；单游戏形态下重新进入还会复用旧界面（订阅已被
    /// EventBus.Clear 清掉，界面在却收不到事件）。
    ///
    /// 用法：
    /// <code>
    /// var go = new GameObject("[MyService]");
    /// DontDestroyOnLoad(go);
    /// GameScope.Track(go);                       // 退出时自动销毁
    /// GameScope.OnDispose(() =&gt; connection.Dispose());   // 退出时先跑托管清理
    /// </code>
    ///
    /// 清理顺序：先跑 <see cref="OnDispose"/> 登记的回调（停协程、断连接、释放句柄），
    /// 再销毁登记的对象（Destroy 在帧末生效）。<see cref="GameMain.Exit"/> 调用。
    /// </summary>
    public static class GameScope
    {
        private static readonly List<GameObject> Objects = new();
        private static readonly List<Action> Disposers = new();

        /// <summary>当前登记的常驻对象数（诊断/测试用）。</summary>
        public static int TrackedObjectCount => Objects.Count;

        /// <summary>登记一个常驻对象，退出时销毁（幂等）。</summary>
        public static void Track(GameObject target)
        {
            if (target == null || Objects.Contains(target))
            {
                return;
            }

            Objects.Add(target);
        }

        /// <summary>取消登记（对象自己提前销毁时调用）。</summary>
        public static void Untrack(GameObject target)
        {
            Objects.Remove(target);
        }

        /// <summary>
        /// 登记退出时的清理回调。适合非对象资源：断连接、停定时器、释放句柄。
        /// 只在本次游戏会话内有效，执行后自动清空。
        /// </summary>
        public static void OnDispose(Action disposer)
        {
            if (disposer != null && !Disposers.Contains(disposer))
            {
                Disposers.Add(disposer);
            }
        }

        /// <summary>取消一条清理回调。</summary>
        public static void RemoveDisposer(Action disposer)
        {
            Disposers.Remove(disposer);
        }

        /// <summary>执行全部清理：先回调，后销毁对象。重复调用是安全的。</summary>
        public static void DisposeAll()
        {
            // 后登记的先清理（近似「后创建的先释放」）
            var disposers = Disposers.ToArray();
            Disposers.Clear();
            for (var i = disposers.Length - 1; i >= 0; i--)
            {
                try
                {
                    disposers[i]();
                }
                catch (Exception e)
                {
                    // 一个清理失败不能拖累后面的
                    Debug.LogError($"[GameScope] 清理回调异常: {e}");
                }
            }

            var objects = Objects.ToArray();
            Objects.Clear();
            foreach (var go in objects)
            {
                if (go != null)
                {
                    UnityEngine.Object.Destroy(go);
                }
            }
        }
    }
}
