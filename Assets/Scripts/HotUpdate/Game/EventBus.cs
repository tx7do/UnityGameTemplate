using System;
using System.Collections.Generic;

namespace HotUpdate.Game
{
    /// <summary>
    /// 轻量类型安全事件总线：按事件类型订阅/发布，避免模块之间直接引用。
    ///
    /// 用法：
    /// <code>
    /// EventBus.Subscribe&lt;PlayerDied&gt;(OnPlayerDied);   // 订阅
    /// EventBus.Publish(new PlayerDied { score = 100 });  // 发布
    /// EventBus.Unsubscribe&lt;PlayerDied&gt;(OnPlayerDied); // 取消订阅
    /// </code>
    ///
    /// 约定：事件用 readonly struct / 不可变 class；发布是同步的，
    /// 处理函数里不要做耗时操作；在回调里增删订阅是安全的（快照遍历）。
    /// 游戏退出（GameMain.Exit）时调用 <see cref="Clear"/> 清理本游戏的订阅。
    /// </summary>
    public static class EventBus
    {
        private static readonly Dictionary<Type, List<Delegate>> Handlers = new();

        /// <summary>订阅某类事件。</summary>
        public static void Subscribe<T>(Action<T> handler)
        {
            if (handler == null)
            {
                return;
            }

            var type = typeof(T);
            if (!Handlers.TryGetValue(type, out var list))
            {
                list = new List<Delegate>();
                Handlers[type] = list;
            }

            list.Add(handler);
        }

        /// <summary>取消订阅某类事件。</summary>
        public static void Unsubscribe<T>(Action<T> handler)
        {
            if (handler == null)
            {
                return;
            }

            if (Handlers.TryGetValue(typeof(T), out var list))
            {
                list.Remove(handler);
            }
        }

        /// <summary>发布事件，同步通知所有订阅者。</summary>
        public static void Publish<T>(T evt)
        {
            if (!Handlers.TryGetValue(typeof(T), out var list) || list.Count == 0)
            {
                return;
            }

            // 快照遍历：回调里 Subscribe/Unsubscribe 不影响本次发布
            var snapshot = list.ToArray();
            foreach (var handler in snapshot)
            {
                ((Action<T>)handler).Invoke(evt);
            }
        }

        /// <summary>某类事件当前有几个订阅者（诊断/测试用）。</summary>
        public static int Count<T>()
        {
            return Handlers.TryGetValue(typeof(T), out var list) ? list.Count : 0;
        }

        /// <summary>清空所有订阅（游戏退出时调用，避免跨游戏残留）。</summary>
        public static void Clear()
        {
            Handlers.Clear();
        }
    }
}
