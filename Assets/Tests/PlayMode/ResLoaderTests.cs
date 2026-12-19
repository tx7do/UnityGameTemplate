using System.Collections;
using HotUpdate.Home;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>资源加载器（ResLoader）：句柄登记、统一释放、实例释放。加载走真实 Addressables。</summary>
    public class ResLoaderTests
    {
        private const string MissingAddress = "no/such/address/ut";
        private const string ProbeAddress = "games/main/Scenes/Probe";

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

        [Test]
        public void Load_MissingAddress_ReturnsNull_ButTracksHandle()
        {
            var loader = ResLoader.CreateUntracked();
            LogAssert.ignoreFailingMessages = true;

            var result = loader.Load<AudioClip>(MissingAddress);

            LogAssert.ignoreFailingMessages = false;
            Assert.IsNull(result, "加载失败的地址应返回 null 而不是抛异常");
            Assert.AreEqual(1, loader.TrackedCount, "失败的句柄也要登记，统一释放");
            loader.Dispose();
        }

        [UnityTest]
        public IEnumerator ReleaseAll_ReleasesEveryHandle()
        {
            var loader = ResLoader.CreateUntracked();
            LogAssert.ignoreFailingMessages = true;
            var a = loader.LoadAsync<AudioClip>(MissingAddress);
            var b = loader.LoadAsync<AudioClip>(MissingAddress);
            while (!a.IsDone || !b.IsDone)
            {
                yield return null;
            }

            LogAssert.ignoreFailingMessages = false;

            loader.ReleaseAll();
            Assert.AreEqual(0, loader.TrackedCount);

            // 幂等
            loader.ReleaseAll();
            Assert.AreEqual(0, loader.TrackedCount);
        }

        [UnityTest]
        public IEnumerator Instantiate_ReleaseInstance_DestroysAndUntracks()
        {
            var loader = ResLoader.CreateUntracked();
            var handle = loader.InstantiateAsync(ProbeAddress);
            yield return handle;

            Assert.IsNotNull(handle.Result, "Probe 预制体应能实例化（Addressables 已标记）");
            var instance = handle.Result;
            Assert.AreEqual(1, loader.TrackedCount);

            loader.ReleaseInstance(instance);
            yield return null;

            Assert.IsTrue(instance == null, "实例应被销毁");
            Assert.AreEqual(0, loader.TrackedCount, "对应句柄应一并释放");
        }

        [Test]
        public void Release_UnknownHandle_ReturnsFalse()
        {
            var loader = ResLoader.CreateUntracked();
            Assert.IsFalse(loader.Release(default(UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle)));
        }

        [UnityTest]
        public IEnumerator Shared_ReleasesOnScopeDispose()
        {
            var loader = ResLoader.Shared;
            LogAssert.ignoreFailingMessages = true;
            _ = loader.Load<AudioClip>(MissingAddress);
            LogAssert.ignoreFailingMessages = false;
            Assert.Greater(loader.TrackedCount, 0);

            GameScope.DisposeAll();

            Assert.AreEqual(0, loader.TrackedCount, "Shared 加载器应随作用域释放");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Create_TracksIntoScope()
        {
            var loader = ResLoader.Create();
            LogAssert.ignoreFailingMessages = true;
            _ = loader.Load<AudioClip>(MissingAddress);
            LogAssert.ignoreFailingMessages = false;

            GameScope.DisposeAll();

            Assert.AreEqual(0, loader.TrackedCount, "Create 的加载器应随作用域自动释放");
            yield return null;
        }
    }
}
