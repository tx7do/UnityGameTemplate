using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace HotUpdate.Home
{
    /// <summary>
    /// 资源加载器：包一层 Addressables，记下「这个加载器加载过的所有句柄」，
    /// 退出游戏时统一释放。
    ///
    /// 解决的问题：以前热更侧直接调 Addressables，句柄从不 Release——返回大厅后
    /// 音频、预制体、贴图一直留在内存里，矩阵形态下还会带进下一款游戏。
    ///
    /// 用法：
    /// <code>
    /// var loader = ResLoader.Create();                 // 退出游戏时自动 ReleaseAll
    /// var clip = loader.Load&lt;AudioClip&gt;(address);   // 同步
    /// var prefab = await loader.LoadAsync&lt;GameObject&gt;(address);
    /// var go = loader.Instantiate("games/main/Prefabs/Enemy");
    /// loader.ReleaseInstance(go);                      // 或等退出时统一释放
    /// </code>
    ///
    /// 小宗零散的加载可以直接用 <see cref="Shared"/>（同样在退出时统一释放）。
    /// 自己 new 的加载器不会被作用域跟踪，要手动 <see cref="Dispose"/>；
    /// 用 <see cref="Create"/> 创建的才会。
    /// </summary>
    public sealed class ResLoader
    {
        private static ResLoader _shared;

        private readonly List<AsyncOperationHandle> _handles = new();
        private readonly bool _tracked;

        private ResLoader(bool tracked)
        {
            _tracked = tracked;
        }

        /// <summary>
        /// 全游戏共用的小加载器；<see cref="GameScope"/> 退出时自动释放。
        ///
        /// 每次访问都重新向作用域登记清理回调（<see cref="GameScope.OnDispose"/> 幂等去重）：
        /// 一次 DisposeAll 会把登记消费掉，若只在创建时登记一次，
        /// 同一会话内第二次 DisposeAll 就不会再释放它。
        /// </summary>
        public static ResLoader Shared
        {
            get
            {
                if (_shared == null)
                {
                    _shared = new ResLoader(tracked: true);
                }

                GameScope.OnDispose(_shared.ReleaseAll);
                return _shared;
            }
        }

        /// <summary>创建一个随游戏退出自动释放的加载器。</summary>
        public static ResLoader Create()
        {
            var loader = new ResLoader(tracked: true);
            GameScope.OnDispose(loader.ReleaseAll);
            return loader;
        }

        /// <summary>创建一个不随游戏退出释放的加载器（调用方自己负责 <see cref="Dispose"/>）。</summary>
        public static ResLoader CreateUntracked()
        {
            return new ResLoader(tracked: false);
        }

        /// <summary>当前记着的句柄数（诊断/测试用）。</summary>
        public int TrackedCount => _handles.Count;

        /// <summary>同步加载（阻塞到完成）；失败返回 null。</summary>
        public T Load<T>(object key)
        {
            var handle = Addressables.LoadAssetAsync<T>(key);
            Track(handle);
            return handle.WaitForCompletion();
        }

        /// <summary>异步加载；返回的句柄已登记，不必手动释放。</summary>
        public AsyncOperationHandle<T> LoadAsync<T>(object key)
        {
            var handle = Addressables.LoadAssetAsync<T>(key);
            Track(handle);
            return handle;
        }

        /// <summary>同步实例化（阻塞到完成）；失败返回 null。实例随加载器释放而销毁。</summary>
        public GameObject Instantiate(object key, Transform parent = null, bool instantiateInWorldSpace = false)
        {
            var handle = Addressables.InstantiateAsync(key, parent, instantiateInWorldSpace);
            Track(handle);
            return handle.WaitForCompletion();
        }

        /// <summary>异步实例化；返回的句柄已登记，不必手动释放。</summary>
        public AsyncOperationHandle<GameObject> InstantiateAsync(object key, Transform parent = null,
            bool instantiateInWorldSpace = false)
        {
            var handle = Addressables.InstantiateAsync(key, parent, instantiateInWorldSpace);
            Track(handle);
            return handle;
        }

        /// <summary>释放一个由本加载器登记过的句柄（没登记过则返回 false，不做任何事）。</summary>
        public bool Release(AsyncOperationHandle handle)
        {
            if (!_handles.Remove(handle))
            {
                return false;
            }

            if (handle.IsValid())
            {
                Addressables.Release(handle);
            }

            return true;
        }

        /// <summary>销毁一个由本加载器实例化的对象，并释放对应句柄。</summary>
        public void ReleaseInstance(GameObject instance)
        {
            if (instance == null)
            {
                return;
            }

            for (var i = _handles.Count - 1; i >= 0; i--)
            {
                var handle = _handles[i];
                if (handle.IsValid() && handle.IsDone && handle.Status == AsyncOperationStatus.Succeeded
                    && handle.Result is GameObject go && go == instance)
                {
                    _handles.RemoveAt(i);
                    if (handle.IsValid())
                    {
                        Addressables.Release(handle);
                    }

                    return;
                }
            }

            // 不是本加载器实例化的（或句柄已被外部释放）：按 Addressables 的常规方式释放
            Addressables.ReleaseInstance(instance);
        }

        /// <summary>释放全部登记的句柄（后加载的先释放）。可重复调用。</summary>
        public void ReleaseAll()
        {
            for (var i = _handles.Count - 1; i >= 0; i--)
            {
                var handle = _handles[i];
                if (handle.IsValid())
                {
                    Addressables.Release(handle);
                }
            }

            _handles.Clear();
        }

        /// <summary>释放全部句柄，并取消与作用域的绑定。</summary>
        public void Dispose()
        {
            if (_tracked)
            {
                GameScope.RemoveDisposer(ReleaseAll);
            }

            ReleaseAll();
        }

        private void Track(AsyncOperationHandle handle)
        {
            _handles.Add(handle);
        }
    }
}
