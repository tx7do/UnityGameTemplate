using HotUpdate.Home;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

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

        [Test]
        public void Get_AppliesPositionAndRotation()
        {
            var pool = new GameObjectPool(_prefab);
            var pos = new Vector3(1f, 2f, 3f);
            var rot = Quaternion.Euler(0f, 90f, 0f);

            var go = pool.Get(pos, rot);

            Assert.AreEqual(pos, go.transform.position);
            // Quaternion 逐分量比较（Quaternion == 有 1e-5 容差，浮点误差下可能不等）
            Assert.AreEqual(rot.x, go.transform.rotation.x, 1e-4f);
            Assert.AreEqual(rot.y, go.transform.rotation.y, 1e-4f);
            Assert.AreEqual(rot.z, go.transform.rotation.z, 1e-4f);
            Assert.AreEqual(rot.w, go.transform.rotation.w, 1e-4f);
        }

        [Test]
        public void Prewarm_ThenGet_DoesNotInstantiateNew()
        {
            var pool = new GameObjectPool(_prefab, null, 2);

            var a = pool.Get();
            var b = pool.Get();

            Assert.AreEqual(0, pool.IdleCount);
            Assert.AreEqual(2, pool.InUseCount);
            Assert.AreNotSame(a, b);
        }

        [Test]
        public void Get_AfterClear_StillWorks()
        {
            var pool = new GameObjectPool(_prefab);
            var go = pool.Get();
            pool.Release(go);

            pool.Clear();
            Assert.AreEqual(0, pool.IdleCount);
            Assert.AreEqual(0, pool.InUseCount);

            var again = pool.Get();
            Assert.NotNull(again);
            Assert.IsTrue(again.activeSelf);
            pool.Clear();
        }

        [UnityTest]
        public IEnumerator Clear_DestroysInUseObjects()
        {
            var pool = new GameObjectPool(_prefab);
            var go = pool.Get();

            pool.Clear();
            yield return null; // Destroy 是延迟到帧末生效

            Assert.AreEqual(0, pool.InUseCount);
            Assert.IsTrue(go == null, "Clear 应销毁在用对象（Unity 假 null 判定）");
        }

        [Test]
        public void Get_SetsActiveTrue()
        {
            var pool = new GameObjectPool(_prefab);

            var go = pool.Get();

            Assert.IsTrue(go.activeSelf);
            pool.Clear();
        }

        [Test]
        public void Release_ReparentsToPoolParent()
        {
            var parent = new GameObject("PoolParent");
            try
            {
                var pool = new GameObjectPool(_prefab, parent.transform);
                var go = pool.Get();
                pool.Release(go);

                Assert.AreEqual(parent.transform, go.transform.parent);
            }
            finally
            {
                Object.Destroy(parent);
            }
        }
    }
}
