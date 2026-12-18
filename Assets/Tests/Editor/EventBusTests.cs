using System.Collections.Generic;
using HotUpdate.Game;
using NUnit.Framework;

namespace EditorTests
{
    /// <summary>事件总线的订阅/发布/取消语义。</summary>
    public class EventBusTests
    {
        private struct Ping
        {
            public int value;
        }

        private struct Pong
        {
            public string text;
        }

        [SetUp]
        public void SetUp()
        {
            EventBus.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            EventBus.Clear();
        }

        [Test]
        public void Publish_DeliversToSubscribers()
        {
            var received = new List<int>();
            EventBus.Subscribe<Ping>(p => received.Add(p.value));

            EventBus.Publish(new Ping { value = 1 });
            EventBus.Publish(new Ping { value = 2 });

            CollectionAssert.AreEqual(new[] { 1, 2 }, received);
        }

        [Test]
        public void Publish_OnlyDeliversMatchingType()
        {
            var pings = 0;
            var pongs = 0;
            EventBus.Subscribe<Ping>(_ => pings++);
            EventBus.Subscribe<Pong>(_ => pongs++);

            EventBus.Publish(new Ping());

            Assert.AreEqual(1, pings);
            Assert.AreEqual(0, pongs);
        }

        [Test]
        public void Unsubscribe_StopsDelivery()
        {
            var count = 0;
            System.Action<Ping> handler = _ => count++;

            EventBus.Subscribe(handler);
            EventBus.Publish(new Ping());
            EventBus.Unsubscribe(handler);
            EventBus.Publish(new Ping());

            Assert.AreEqual(1, count);
        }

        [Test]
        public void Unsubscribe_DuringPublish_DoesNotAffectCurrentDispatch()
        {
            var count = 0;
            System.Action<Ping> handler = null;
            handler = _ =>
            {
                count++;
                EventBus.Unsubscribe(handler);
            };

            EventBus.Subscribe(handler);
            EventBus.Publish(new Ping());
            EventBus.Publish(new Ping());

            Assert.AreEqual(1, count);
        }

        [Test]
        public void Clear_RemovesAllSubscribers()
        {
            var count = 0;
            EventBus.Subscribe<Ping>(_ => count++);

            EventBus.Clear();
            EventBus.Publish(new Ping());

            Assert.AreEqual(0, count);
        }

        [Test]
        public void Subscribe_NullHandler_IsIgnored()
        {
            Assert.DoesNotThrow(() => EventBus.Subscribe<Ping>(null));
            Assert.DoesNotThrow(() => EventBus.Unsubscribe<Ping>(null));
            Assert.DoesNotThrow(() => EventBus.Publish(new Ping()));
        }

        [Test]
        public void Publish_WithoutSubscribers_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => EventBus.Publish(new Ping()));
            Assert.DoesNotThrow(() => EventBus.Publish(new Pong()));
        }

        [Test]
        public void Subscribe_SameHandlerTwice_DeliversTwice()
        {
            var count = 0;
            System.Action<Ping> handler = _ => count++;

            EventBus.Subscribe(handler);
            EventBus.Subscribe(handler);
            EventBus.Publish(new Ping());

            Assert.AreEqual(2, count, "委托可重复订阅，每次订阅都应收到通知");
        }

        [Test]
        public void Unsubscribe_RemovesOneOfDuplicateSubscriptions()
        {
            var count = 0;
            System.Action<Ping> handler = _ => count++;

            EventBus.Subscribe(handler);
            EventBus.Subscribe(handler);
            EventBus.Unsubscribe(handler);
            EventBus.Publish(new Ping());

            Assert.AreEqual(1, count);
        }

        [Test]
        public void Subscribe_DuringPublish_DoesNotAffectCurrentDispatch()
        {
            var count = 0;
            System.Action<Ping> late = _ => count++;
            EventBus.Subscribe<Ping>(_ => EventBus.Subscribe(late));

            EventBus.Publish(new Ping());

            Assert.AreEqual(0, count, "发布过程中新增的订阅本次不应收到事件");

            EventBus.Publish(new Ping());
            Assert.AreEqual(1, count, "下一次发布应收到");
        }

        [Test]
        public void Unsubscribe_UnknownHandler_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => EventBus.Unsubscribe<Ping>(_ => { }));
        }

        [Test]
        public void Publish_HandlerThrows_PropagatesToCaller()
        {
            System.Action<Ping> handler = _ => throw new System.InvalidOperationException("boom");
            EventBus.Subscribe(handler);

            var ex = Assert.Throws<System.InvalidOperationException>(() => EventBus.Publish(new Ping()));
            Assert.AreEqual("boom", ex.Message);
        }
    }
}
