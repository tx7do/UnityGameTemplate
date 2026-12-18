using HotUpdate.Game;
using NUnit.Framework;
using UnityEngine;

namespace PlayModeTests
{
    /// <summary>对象池的取/还语义（需要 PlayMode 创建 GameObject）。</summary>
    public class ObjectPoolTests
    {
        private GameObject _prefab;

        [SetUp]
        public void SetUp()
        {
            _prefab = new GameObject("PooledPrefab");
        }

        [TearDown]
        public void TearDown()
        {
            if (_prefab != null)
            {
                Object.Destroy(_prefab);
            }
        }

        [Test]
        public void Get_ReusesIdleObject()
        {
            var pool = new GameObjectPool(_prefab);
            var first = pool.Get();
            pool.Release(first);

            var second = pool.Get();

            Assert.AreSame(first, second);
            Assert.AreEqual(1, pool.InUseCount);
            Assert.AreEqual(0, pool.IdleCount);
        }

        [Test]
        public void Get_WithoutIdle_CreatesNew()
        {
            var pool = new GameObjectPool(_prefab);
            var a = pool.Get();
            var b = pool.Get();

            Assert.AreNotSame(a, b);
            Assert.AreEqual(2, pool.InUseCount);
        }

        [Test]
        public void Release_DeactivatesAndDecrements()
        {
            var pool = new GameObjectPool(_prefab);
            var go = pool.Get();

            pool.Release(go);

            Assert.IsFalse(go.activeSelf);
            Assert.AreEqual(0, pool.InUseCount);
            Assert.AreEqual(1, pool.IdleCount);
        }

        [Test]
        public void Release_Twice_IsIgnored()
        {
            var pool = new GameObjectPool(_prefab);
            var go = pool.Get();

            pool.Release(go);
            pool.Release(go);

            Assert.AreEqual(1, pool.IdleCount);
        }

        [Test]
        public void Release_ForeignObject_IsIgnored()
        {
            var pool = new GameObjectPool(_prefab);
            var foreign = new GameObject("Foreign");
            pool.Release(foreign);

            Assert.AreEqual(0, pool.IdleCount);
            Object.Destroy(foreign);
        }

        [Test]
        public void Prewarm_CreatesIdleObjects()
        {
            var pool = new GameObjectPool(_prefab, null, 3);

            Assert.AreEqual(3, pool.IdleCount);
            Assert.AreEqual(0, pool.InUseCount);
        }
    }
}
