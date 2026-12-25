using System.Collections.Generic;
using UnityEngine;

namespace HotUpdate.Home
{
    /// <summary>
    /// 通用 GameObject 对象池：避免频繁 Instantiate/Destroy（子弹、特效、飘字等）。
    ///
    /// 用法：
    /// <code>
    /// var pool = new GameObjectPool(prefab, parent: transform, prewarm: 10);
    /// var go = pool.Get(position, rotation);   // 取
    /// pool.Release(go);                        // 还（不销毁，失活回收）
    /// </code>
    ///
    /// 约定：池只管自己的回收，不自动检测“销毁”。如果外部直接 Destroy 了池里的对象，
    /// Release 时会忽略它（不会重复回收）。每个池一个实例，不要跨池复用同一个对象。
    /// </summary>
    public class GameObjectPool
    {
        private readonly GameObject _prefab;
        private readonly Transform _parent;
        private readonly Stack<GameObject> _idle = new();
        private readonly HashSet<GameObject> _inUse = new();

        public GameObjectPool(GameObject prefab, Transform parent = null, int prewarm = 0)
        {
            _prefab = prefab;
            _parent = parent;

            for (var i = 0; i < prewarm; i++)
            {
                var go = Instantiate();
                go.SetActive(false);
                _idle.Push(go);
            }
        }

        /// <summary>池中空闲对象数（调试/测试用）。</summary>
        public int IdleCount => _idle.Count;

        /// <summary>正在使用中的对象数（调试/测试用）。</summary>
        public int InUseCount => _inUse.Count;

        /// <summary>取出一个对象（没有空闲则实例化新的），激活并返回。</summary>
        public GameObject Get(Vector3 position = default, Quaternion rotation = default)
        {
            GameObject go = null;
            while (_idle.Count > 0 && go == null)
            {
                go = _idle.Pop();
            }
            if (go == null)
            {
                go = Instantiate();
            }
            _inUse.Add(go);

            go.transform.SetPositionAndRotation(position, rotation);
            go.SetActive(true);
            return go;
        }

        /// <summary>归还对象：失活并放入空闲栈。重复归还或传入非池对象会被忽略。</summary>
        public void Release(GameObject go)
        {
            if (go == null || !_inUse.Remove(go))
            {
                return;
            }

            go.SetActive(false);
            if (_parent != null)
            {
                go.transform.SetParent(_parent, false);
            }

            _idle.Push(go);
        }

        /// <summary>销毁池内所有对象（池本身可继续使用）。</summary>
        public void Clear()
        {
            while (_idle.Count > 0)
            {
                var go = _idle.Pop();
                if (go != null)
                {
                    Object.Destroy(go);
                }
            }

            foreach (var go in _inUse)
            {
                if (go != null)
                {
                    Object.Destroy(go);
                }
            }

            _inUse.Clear();
        }

        private GameObject Instantiate()
        {
            var go = Object.Instantiate(_prefab, _parent);
            go.name = _prefab.name;
            return go;
        }
    }
}
