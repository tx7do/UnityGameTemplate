using System.IO;
using Main;
using Main.Games;
using NUnit.Framework;
using UnityEngine;

namespace EditorTests
{
    /// <summary>
    /// 热更加载器（HotUpdateLoader）的 Editor 侧行为：入口调用、路径约定、内置清单读取。
    ///
    /// 注意：Editor 下 EnsureLoaded 直接放行（热更程序集由 Unity 加载），
    /// DLL 读取/解密/PE 擦头那条路径由打包后真机与 ObfuscateSmokeTest 覆盖。
    /// </summary>
    public class HotUpdateLoaderTests
    {
        [Test]
        public void EnsureLoaded_Editor_AlwaysTrue()
        {
            var game = new GameInfo { id = "ut_game" };

            Assert.IsTrue(HotUpdateLoader.EnsureLoaded(game));
        }

        [Test]
        public void InvokeEntry_NullOrMissingEntryClass_False()
        {
            Assert.IsFalse(HotUpdateLoader.InvokeEntry(null));
            Assert.IsFalse(HotUpdateLoader.InvokeEntry(new GameInfo { id = "x" }));
            Assert.IsFalse(HotUpdateLoader.InvokeEntry(new GameInfo { id = "x", entryClass = "" }));
        }

        [Test]
        public void InvokeEntry_UnknownClass_False()
        {
            var game = new GameInfo
            {
                id = "x",
                entryClass = "No.Such.Type",
                entryMethod = "Run",
            };

            string log = null;
            var ok = HotUpdateLoader.InvokeEntry(game, msg => log = msg);

            Assert.IsFalse(ok);
            Assert.NotNull(log);
            StringAssert.Contains("No.Such.Type", log);
        }

        [Test]
        public void InvokeEntry_RealEntry_ResolvesAndInvokesStaticEntry()
        {
            // 用测试程序集里的假入口验证「按类型名 + 方法名反射调用静态方法」这条链路
            // （不直接调 GameMain.Run：它会建 DontDestroyOnLoad 的 UI，EditMode 下会抛）
            var game = new GameInfo
            {
                id = "ut_fake",
                entryAssembly = typeof(FakeEntry).Assembly.GetName().Name,
                entryClass = typeof(FakeEntry).FullName,
                entryMethod = nameof(FakeEntry.Run),
            };

            FakeEntry.RunCount = 0;
            var ok = HotUpdateLoader.InvokeEntry(game, _ => { });

            Assert.IsTrue(ok, "应能按类型名/方法名反射调用到静态入口");
            Assert.AreEqual(1, FakeEntry.RunCount, "入口方法应被调用一次");
        }

        [Test]
        public void InvokeEntry_MissingMethod_False()
        {
            var game = new GameInfo
            {
                id = "main",
                entryAssembly = "HotUpdate",
                entryClass = "HotUpdate.Game.GameMain",
                entryMethod = "NoSuchMethod",
            };

            var ok = HotUpdateLoader.InvokeEntry(game, _ => { });

            Assert.IsFalse(ok);
        }

        [Test]
        public void InvokeExit_RealEntry_DoesNotThrow()
        {
            var game = new GameInfo
            {
                id = "main",
                entryAssembly = "HotUpdate",
                entryClass = "HotUpdate.Game.GameMain",
                exitMethod = "Exit",
            };

            Assert.DoesNotThrow(() => HotUpdateLoader.InvokeExit(game));
        }

        [Test]
        public void InvokeExit_NullGame_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => HotUpdateLoader.InvokeExit(null));
        }

        [Test]
        public void StreamingPaths_AreUnderStreamingAssets()
        {
            var dll = HotUpdateLoader.GetStreamingDllPath("HotUpdate.dll");
            var registry = HotUpdateLoader.GetStreamingRegistryPath();

            Assert.AreEqual(Path.Combine(Application.streamingAssetsPath, "HotUpdate.dll"), dll);
            Assert.AreEqual(Path.Combine(Application.streamingAssetsPath, "games.json"), registry);
            Assert.AreEqual(Path.Combine(Application.streamingAssetsPath, "HotUpdate.dll"),
                HotUpdateLoader.GetStreamingDllPath("sub/dir/HotUpdate.dll"), "只取文件名");
        }

        [Test]
        public void ReadStreamingBytes_Missing_ReturnsNull()
        {
            var path = Path.Combine(Path.GetTempPath(), $"no_such_{Path.GetRandomFileName()}.bin");

            Assert.IsNull(HotUpdateLoader.ReadStreamingBytes(path, null));
        }

        [Test]
        public void ReadStreamingBytes_Existing_ReturnsContent()
        {
            var path = Path.Combine(Path.GetTempPath(), $"streaming_ut_{Path.GetRandomFileName()}.bin");
            try
            {
                var data = new byte[] { 1, 2, 3, 4 };
                File.WriteAllBytes(path, data);

                var read = HotUpdateLoader.ReadStreamingBytes(path, null);

                CollectionAssert.AreEqual(data, read);
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }

    /// <summary>测试用假入口：静态无参方法。</summary>
    public static class FakeEntry
    {
        public static int RunCount;

        public static void Run()
        {
            RunCount++;
        }
    }
}
