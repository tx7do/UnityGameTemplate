using System;
using System.IO;
using Main.Games;
using NUnit.Framework;
using UnityEngine;

namespace EditorTests
{
    /// <summary>
    /// 游戏更新管理的纯逻辑：版本对比、本地状态解析、大厅状态文案、本地 DLL 校验。
    ///
    /// 不联网、不下载：只覆盖不依赖服务器的判定分支。
    /// </summary>
    public class GameUpdateManagerTests
    {
        private const string GameId = "test_game_ut";

        [SetUp]
        public void SetUp()
        {
            GameUpdateManager.ClearVerifyCache();
            CleanLocalState();
            // 状态文案走 DefaultLocalization（默认中文）；确保每个用例都在干净的中文表下跑
            Common.Localization.Localization.ResetForTests();
            Common.Localization.Localization.Init();
            Main.UI.DefaultLocalization.Register();
        }

        [TearDown]
        public void TearDown()
        {
            GameUpdateManager.ClearVerifyCache();
            CleanLocalState();
            Common.Localization.Localization.ResetForTests();
        }

        private static void CleanLocalState()
        {
            var dir = Path.Combine(Application.persistentDataPath, "Data", "games", GameId);
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }

        private static GameInfo MakeRemote(string version) => new GameInfo
        {
            id = GameId,
            name = "测试游戏",
            version = version,
            dlls = new(),
            scene = "games/test/main",
            label = "games/test",
        };

        // ── HasUpdate ─────────────────────────────────────────────

        [Test]
        public void HasUpdate_RemoteNull_False()
        {
            Assert.IsFalse(GameUpdateManager.HasUpdate(null, MakeRemote("1")));
        }

        [Test]
        public void HasUpdate_RemoteVersionEmpty_False()
        {
            Assert.IsFalse(GameUpdateManager.HasUpdate(MakeRemote(""), MakeRemote("1")));
        }

        [Test]
        public void HasUpdate_LocalNull_True()
        {
            Assert.IsTrue(GameUpdateManager.HasUpdate(MakeRemote("1"), null));
        }

        [Test]
        public void HasUpdate_LocalVersionEmpty_True()
        {
            Assert.IsTrue(GameUpdateManager.HasUpdate(MakeRemote("1"), MakeRemote("")));
        }

        [Test]
        public void HasUpdate_SameVersion_False()
        {
            Assert.IsFalse(GameUpdateManager.HasUpdate(MakeRemote("20261030"), MakeRemote("20261030")));
        }

        [Test]
        public void HasUpdate_DifferentVersion_True()
        {
            Assert.IsTrue(GameUpdateManager.HasUpdate(MakeRemote("20261031"), MakeRemote("20261030")));
        }

        // ── ResolveLocal / StateLabel ─────────────────────────────

        [Test]
        public void ResolveLocal_NoLocalState_FallsBackToBuiltin()
        {
            var remote = MakeRemote("2");
            var builtin = new GameRegistry { games = { MakeRemote("1") } };

            var local = GameUpdateManager.ResolveLocal(remote, builtin);

            Assert.NotNull(local);
            Assert.AreEqual("1", local.version);
        }

        [Test]
        public void ResolveLocal_NoLocalNoBuiltin_ReturnsNull()
        {
            Assert.IsNull(GameUpdateManager.ResolveLocal(MakeRemote("2"), new GameRegistry()));
            Assert.IsNull(GameUpdateManager.ResolveLocal(MakeRemote("2"), null));
        }

        [Test]
        public void ResolveLocal_PrefersLocalStateFile()
        {
            var remote = MakeRemote("3");
            var builtin = new GameRegistry { games = { MakeRemote("1") } };

            var statePath = GameUpdateManager.LocalStatePath(GameId);
            Directory.CreateDirectory(Path.GetDirectoryName(statePath));
            File.WriteAllText(statePath, JsonUtility.ToJson(MakeRemote("2")));

            var local = GameUpdateManager.ResolveLocal(remote, builtin);

            Assert.NotNull(local);
            Assert.AreEqual("2", local.version, "已下载的本地状态应优先于内置版本");
        }

        [Test]
        public void StateLabel_NoLocal_IsPendingDownload()
        {
            Assert.AreEqual("待下载", GameUpdateManager.StateLabel(MakeRemote("1"), new GameRegistry()));
        }

        [Test]
        public void StateLabel_OutdatedLocal_IsUpdatable()
        {
            var builtin = new GameRegistry { games = { MakeRemote("1") } };

            Assert.AreEqual("可更新", GameUpdateManager.StateLabel(MakeRemote("2"), builtin));
        }

        [Test]
        public void StateLabel_UpToDate_IsReady()
        {
            var builtin = new GameRegistry { games = { MakeRemote("2") } };

            Assert.AreEqual("已就绪", GameUpdateManager.StateLabel(MakeRemote("2"), builtin));
        }

        [Test]
        public void StateLabel_FollowsCurrentLanguage()
        {
            var builtin = new GameRegistry { games = { MakeRemote("1") } };

            Common.Localization.Localization.Language = "en";

            Assert.AreEqual("Pending", GameUpdateManager.StateLabel(MakeRemote("1"), new GameRegistry()));
            Assert.AreEqual("Updatable", GameUpdateManager.StateLabel(MakeRemote("2"), builtin));
            Assert.AreEqual("Ready", GameUpdateManager.StateLabel(MakeRemote("1"), builtin));
        }

        // ── VerifyLocal ───────────────────────────────────────────

        [Test]
        public void VerifyLocal_NoDlls_True()
        {
            Assert.IsTrue(GameUpdateManager.VerifyLocal(MakeRemote("1")));
            Assert.IsTrue(GameUpdateManager.VerifyLocal(null));
        }

        [Test]
        public void VerifyLocal_DllWithoutMd5_Skipped()
        {
            var game = MakeRemote("1");
            game.dlls.Add(new DllEntry { name = "NotThere.dll", md5 = "" });

            Assert.IsTrue(GameUpdateManager.VerifyLocal(game));
        }

        [Test]
        public void VerifyLocal_MissingFile_Skipped()
        {
            var game = MakeRemote("1");
            game.dlls.Add(new DllEntry { name = "NotThere.dll", md5 = "deadbeef" });

            Assert.IsTrue(GameUpdateManager.VerifyLocal(game), "两边都没有的 DLL 应放行（尚未下载）");
        }

        [Test]
        public void VerifyLocal_MatchesMd5_True_ThenMismatch_False()
        {
            var dllName = "VerifyTest.dll";
            var path = GameUpdateManager.LocalGameDllPath(GameId, dllName);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var bytes = System.Text.Encoding.UTF8.GetBytes("fake dll content");
            File.WriteAllBytes(path, bytes);
            var md5 = Common.Utilities.CryptoUtils.MD5Bytes(bytes);

            var good = MakeRemote("1");
            good.dlls.Add(new DllEntry { name = dllName, md5 = md5 });
            Assert.IsTrue(GameUpdateManager.VerifyLocal(good));

            // 改文件内容 → 缓存键变了（长度/时间变了），应重新校验并失败
            File.WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes("tampered dll content!"));
            Assert.IsFalse(GameUpdateManager.VerifyLocal(good));
        }

        [Test]
        public void VerifyLocal_LogsOnMismatch()
        {
            var dllName = "VerifyLog.dll";
            var path = GameUpdateManager.LocalGameDllPath(GameId, dllName);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes("content"));

            var game = MakeRemote("1");
            game.dlls.Add(new DllEntry { name = dllName, md5 = "00000000000000000000000000000000" });

            string logged = null;
            var ok = GameUpdateManager.VerifyLocal(game, msg => logged = msg);

            Assert.IsFalse(ok);
            Assert.NotNull(logged);
            StringAssert.Contains(dllName, logged);
        }

        // ── 路径约定 ──────────────────────────────────────────────

        [Test]
        public void Paths_FollowDirectoryConvention()
        {
            var dir = GameUpdateManager.LocalGameDir(GameId);
            Assert.AreEqual(Path.Combine(Application.persistentDataPath, "Data", "games", GameId), dir);
            Assert.AreEqual(Path.Combine(dir, "dlls", "A.dll"), GameUpdateManager.LocalGameDllPath(GameId, "A.dll"));
            Assert.AreEqual(Path.Combine(dir, "state.json"), GameUpdateManager.LocalStatePath(GameId));
            Assert.AreEqual(Path.Combine(dir, "dlls", "A.dll"),
                GameUpdateManager.LocalGameDllPath(GameId, "sub/dir/A.dll"), "DLL 名只取文件名，防路径穿越");
        }
    }
}
