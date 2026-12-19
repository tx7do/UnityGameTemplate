using System.IO;
using System.Text;
using Main.Games;
using NUnit.Framework;
using UnityEngine;

namespace EditorTests
{
    /// <summary>
    /// 热更更新的事务化目录切换（GameUpdateManager.SwapInStaged）与本地 DLL 回退
    /// （ResolveVerifiedDllPath：当前版本坏了回落上一版 dlls.prev）。
    /// 全程只动 persistentDataPath 下的测试目录，不联网。
    /// </summary>
    public class GameUpdateManagerSwapTests
    {
        private const string GameId = "swap_ut_game";

        [SetUp]
        public void SetUp()
        {
            GameUpdateManager.ClearVerifyCache();
            CleanDir();
        }

        [TearDown]
        public void TearDown()
        {
            GameUpdateManager.ClearVerifyCache();
            CleanDir();
        }

        private static void CleanDir()
        {
            var dir = GameUpdateManager.LocalGameDir(GameId);
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }

        private static string WriteDll(string dir, string fileName, string content)
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, fileName);
            // 不带 BOM：带 BOM 的字节会让 MD5 与内容对不上
            File.WriteAllText(path, content);
            return path;
        }

        private static string ReadDll(string dir, string fileName)
        {
            return File.ReadAllText(Path.Combine(dir, fileName));
        }

        // ── SwapInStaged：目录级事务 ─────────────────────────────

        [Test]
        public void SwapIntoEmpty_CreatesCurrent_NoPrev()
        {
            var stagingDir = GameUpdateManager.StagingDir(GameId);
            WriteDll(stagingDir, "A.dll", "new");

            Assert.IsTrue(GameUpdateManager.SwapInStaged(stagingDir, GameUpdateManager.DllsDir(GameId), GameUpdateManager.PrevDir(GameId)));

            Assert.AreEqual("new", ReadDll(GameUpdateManager.DllsDir(GameId), "A.dll"), "staging 应换正成 current");
            Assert.IsFalse(Directory.Exists(GameUpdateManager.StagingDir(GameId)), "staging 应消失");
            Assert.IsFalse(Directory.Exists(GameUpdateManager.PrevDir(GameId)), "没有旧版本时不应产生 prev");
        }

        [Test]
        public void SwapWithExisting_MovesOldToPrev()
        {
            WriteDll(GameUpdateManager.DllsDir(GameId), "A.dll", "old");
            var stagingDir = GameUpdateManager.StagingDir(GameId);
            WriteDll(stagingDir, "A.dll", "new");

            Assert.IsTrue(GameUpdateManager.SwapInStaged(stagingDir, GameUpdateManager.DllsDir(GameId), GameUpdateManager.PrevDir(GameId)));

            Assert.AreEqual("new", ReadDll(GameUpdateManager.DllsDir(GameId), "A.dll"));
            Assert.AreEqual("old", ReadDll(GameUpdateManager.PrevDir(GameId), "A.dll"), "旧版本应整体保留在 prev");
        }

        [Test]
        public void Reswap_ReplacesPrevWithLatestOld()
        {
            var current = GameUpdateManager.DllsDir(GameId);
            var prev = GameUpdateManager.PrevDir(GameId);
            var stagingDir = GameUpdateManager.StagingDir(GameId);

            WriteDll(current, "A.dll", "v1");
            WriteDll(stagingDir, "A.dll", "v2");
            GameUpdateManager.SwapInStaged(stagingDir, current, prev);

            WriteDll(stagingDir, "A.dll", "v3");
            GameUpdateManager.SwapInStaged(stagingDir, current, prev);

            Assert.AreEqual("v3", ReadDll(current, "A.dll"), "current 应是最新");
            Assert.AreEqual("v2", ReadDll(prev, "A.dll"), "prev 应是上一版 v2，不是更老的 v1");
        }

        // ── ResolveVerifiedDllPath：损坏回退 ─────────────────────

        private static GameInfo MakeGame(string fileName, string md5)
        {
            var game = new GameInfo { id = GameId, version = "1" };
            game.dlls.Add(new DllEntry { name = fileName, md5 = md5 });
            return game;
        }

        private static string Md5Of(string content)
        {
            return Common.Utilities.CryptoUtils.MD5Bytes(Encoding.UTF8.GetBytes(content));
        }

        [Test]
        public void Resolve_CurrentGood_ReturnsCurrent()
        {
            var path = WriteDll(GameUpdateManager.DllsDir(GameId), "A.dll", "good");
            var game = MakeGame("A.dll", Md5Of("good"));

            Assert.AreEqual(path, GameUpdateManager.ResolveVerifiedDllPath(game, game.dlls[0]));
        }

        [Test]
        public void Resolve_CurrentCorrupt_FallsBackToPrev()
        {
            WriteDll(GameUpdateManager.DllsDir(GameId), "A.dll", "corrupted");
            var prevPath = WriteDll(GameUpdateManager.PrevDir(GameId), "A.dll", "good");
            var game = MakeGame("A.dll", Md5Of("good"));

            Assert.AreEqual(prevPath, GameUpdateManager.ResolveVerifiedDllPath(game, game.dlls[0]),
                "当前版本损坏时应改用上一版完好的文件");
        }

        [Test]
        public void Resolve_BothCorrupt_ReturnsNull()
        {
            WriteDll(GameUpdateManager.DllsDir(GameId), "A.dll", "bad");
            WriteDll(GameUpdateManager.PrevDir(GameId), "A.dll", "also-bad");
            var game = MakeGame("A.dll", Md5Of("good"));

            Assert.IsNull(GameUpdateManager.ResolveVerifiedDllPath(game, game.dlls[0]));
        }

        [Test]
        public void Resolve_WithoutMd5_ReturnsFirstExisting()
        {
            var path = WriteDll(GameUpdateManager.DllsDir(GameId), "A.dll", "whatever");
            var game = MakeGame("A.dll", "");

            Assert.AreEqual(path, GameUpdateManager.ResolveVerifiedDllPath(game, game.dlls[0]),
                "清单没给 MD5 时取第一份存在的文件");
        }

        [Test]
        public void VerifyLocal_PassesViaPrevFallback()
        {
            WriteDll(GameUpdateManager.DllsDir(GameId), "A.dll", "corrupted");
            WriteDll(GameUpdateManager.PrevDir(GameId), "A.dll", "good");
            var game = MakeGame("A.dll", Md5Of("good"));

            Assert.IsTrue(GameUpdateManager.VerifyLocal(game),
                "当前版本坏但上一版完好：校验应通过（加载器会读 prev 那份）");
        }

        [Test]
        public void VerifyLocal_FailsWhenNoGoodCopy()
        {
            WriteDll(GameUpdateManager.DllsDir(GameId), "A.dll", "bad");
            var game = MakeGame("A.dll", Md5Of("good"));

            Assert.IsFalse(GameUpdateManager.VerifyLocal(game));
        }
    }
}
