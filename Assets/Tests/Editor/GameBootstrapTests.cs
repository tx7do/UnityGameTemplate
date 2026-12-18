using Common.GameModule;
using NUnit.Framework;
using UnityEngine;

namespace EditorTests
{
    /// <summary>
    /// 容器入口（GameBootstrap）的静态行为：常驻注册「返回大厅」处理器、销毁时只清理自己注册的处理器。
    ///
    /// 完整启动流程（注册表 → 下载 → 加载热更 → 进场景）由 PlayMode 冒烟覆盖，
    /// 这里只锁与容器生命周期相关的契约，避免 DontDestroyOnLoad 在 EditMode 下抛错。
    /// </summary>
    public class GameBootstrapTests
    {
        [SetUp]
        public void SetUp()
        {
            GameRuntime.ReturnToHallHandler = null;
        }

        [TearDown]
        public void TearDown()
        {
            GameRuntime.ReturnToHallHandler = null;
        }

        [Test]
        public void RequestReturnToHall_NoHandler_ReturnsFalse()
        {
            Assert.IsFalse(GameRuntime.RequestReturnToHall(), "未注册处理器时应返回 false");
        }

        [Test]
        public void RequestReturnToHall_WithHandler_InvokesAndReturnsTrue()
        {
            var called = 0;
            GameRuntime.ReturnToHallHandler = () => called++;

            Assert.IsTrue(GameRuntime.RequestReturnToHall());
            Assert.AreEqual(1, called, "注册的处理器应被调用一次");
        }

        [Test]
        public void RequestReturnToHall_HandlerCanBeReplaced()
        {
            var first = 0;
            var second = 0;
            GameRuntime.ReturnToHallHandler = () => first++;
            GameRuntime.ReturnToHallHandler = () => second++;

            GameRuntime.RequestReturnToHall();

            Assert.AreEqual(0, first, "被替换的旧处理器不应再被调用");
            Assert.AreEqual(1, second);
        }
    }
}
