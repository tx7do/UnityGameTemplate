using System.Collections;
using HotUpdate.Home;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>
    /// 游戏作用域（GameScope）：登记、清理顺序、幂等。这是「退出清场」的基础设施，
    /// 单游戏重进后界面能收到事件、矩阵切换不串场都靠它。
    /// </summary>
    public class GameScopeTests
    {
        [SetUp]
        public void SetUp()
        {
            GameScope.DisposeAll();
        }

        [TearDown]
        public void TearDown()
        {
            GameScope.DisposeAll();
        }

        [UnityTest]
        public IEnumerator Track_DestroyedOnDisposeAll()
        {
            var go = new GameObject("[ScopeTest]");
            Object.DontDestroyOnLoad(go);
            GameScope.Track(go);
            Assert.AreEqual(1, GameScope.TrackedObjectCount);

            GameScope.DisposeAll();
            yield return null; // Destroy 帧末生效

            Assert.IsTrue(go == null, "登记的对象应被销毁");
            Assert.AreEqual(0, GameScope.TrackedObjectCount);
        }

        [Test]
        public void Track_IsIdempotent()
        {
            var go = new GameObject("[ScopeTest]");

            GameScope.Track(go);
            GameScope.Track(go);

            Assert.AreEqual(1, GameScope.TrackedObjectCount);
        }

        [Test]
        public void Untrack_RemovesWithoutDestroying()
        {
            var go = new GameObject("[ScopeTest]");
            GameScope.Track(go);

            GameScope.Untrack(go);
            GameScope.DisposeAll();

            Assert.IsNotNull(go, "取消登记后不应被销毁");
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Disposers_RunInReverseOrder_ThenCleared()
        {
            var order = new System.Collections.Generic.List<string>();

            GameScope.OnDispose(() => order.Add("first"));
            GameScope.OnDispose(() => order.Add("second"));
            GameScope.OnDispose(() => order.Add("third"));

            GameScope.DisposeAll();

            Assert.AreEqual(new[] { "third", "second", "first" }, order.ToArray(),
                "后登记的先清理（近似后创建先释放）");

            // 幂等：再跑一遍不应重复执行
            GameScope.DisposeAll();
            Assert.AreEqual(3, order.Count);
        }

        [Test]
        public void Disposer_Throwing_DoesNotBlockOthers()
        {
            var ran = false;
            GameScope.OnDispose(() => throw new System.InvalidOperationException("boom"));
            GameScope.OnDispose(() => ran = true);

            // 抛异常的回调会被 GameScope 捕获并打错误日志（设计行为），声明预期避免用例误判
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[GameScope\] 清理回调异常"));

            Assert.DoesNotThrow(() => GameScope.DisposeAll());
            Assert.IsTrue(ran, "一个清理回调抛异常不能拖累其它的");
        }

        [Test]
        public void RemoveDisposer_Cancels()
        {
            var ran = false;
            System.Action disposer = () => ran = true;
            GameScope.OnDispose(disposer);
            GameScope.RemoveDisposer(disposer);

            GameScope.DisposeAll();

            Assert.IsFalse(ran);
        }
    }
}
