using System.Collections;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using EditorTools;
using Main.Config;
using Main.Games;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace EditorTests
{
    /// <summary>
    /// 下载路径的真 HTTP 集成测试：GameUpdateManager 对着内置测试服务器（临时目录 + 临时端口）
    /// 真实下载。此前所有 UpdateManager 测试都绕开了网络——下载、校验、事务切换、状态落盘
    /// 这条主链路第一次被锁住。
    ///
    /// 重点保证：**MD5 不符时现有文件分毫不动**（事务化更新的核心承诺）。
    ///
    /// 重要：下载任务的 async 续体依赖**主线程泵**（GameBootstrap 用协程轮询就是这个原因），
    /// 所以本用例必须是 [UnityTest] + 帧轮询——用 GetResult()/Wait() 阻塞主线程会死锁
    /// （五审首跑就卡死抓到过）。
    /// </summary>
    public class GameUpdateManagerNetworkTests
    {
        private const string GameId = "dl_ut_game";

        private string _serveDir;
        private HotUpdateConfig _defaultConfig;

        // 两个"DLL"的假内容与对应 MD5
        private static readonly byte[] SharedBytes = Encoding.UTF8.GetBytes("shared-dll-content");
        private static readonly byte[] GameBytes = Encoding.UTF8.GetBytes("game-dll-content-0123456789");

        [OneTimeSetUp]
        public void FixtureSetUp()
        {
            // 备份当前配置（恢复用），起服务器，把 UpdateManager 指向它
            _defaultConfig = ScriptableObject.CreateInstance<HotUpdateConfig>();

            _serveDir = Path.Combine(Path.GetTempPath(), "dl_ut_serve_" + Path.GetRandomFileName());
            Directory.CreateDirectory(_serveDir);
            File.WriteAllBytes(Path.Combine(_serveDir, "Hot.Game.Shared.dll"), SharedBytes);
            File.WriteAllBytes(Path.Combine(_serveDir, "Hot.Game.Dl.dll"), GameBytes);
            File.WriteAllText(Path.Combine(_serveDir, "games.json"),
                "{\"version\":\"ut\",\"games\":[{\"id\":\"net_game\",\"name\":\"网络测试\"}]}");

            HotUpdateLocalServer.ServeDirOverride = _serveDir;
            Assert.IsTrue(HotUpdateLocalServer.Start(0), HotUpdateLocalServer.LastError);

            var config = ScriptableObject.CreateInstance<HotUpdateConfig>();
            config.AddOrUpdateEnvironment("ut", $"http://127.0.0.1:{HotUpdateLocalServer.Port}");
            Assert.IsTrue(config.SelectEnvironment("ut"));
            GameUpdateManager.Configure(config);
        }

        [OneTimeTearDown]
        public void FixtureTearDown()
        {
            HotUpdateLocalServer.Stop();
            HotUpdateLocalServer.ServeDirOverride = null;
            GameUpdateManager.Configure(_defaultConfig); // 恢复默认配置，避免污染其它测试
            if (_defaultConfig != null)
            {
                Object.DestroyImmediate(_defaultConfig);
            }

            Directory.Delete(_serveDir, true);
        }

        [SetUp]
        public void SetUp()
        {
            GameUpdateManager.ClearVerifyCache();
            CleanGameDir();
        }

        [TearDown]
        public void TearDown()
        {
            GameUpdateManager.ClearVerifyCache();
            CleanGameDir();
        }

        private static void CleanGameDir()
        {
            var dir = GameUpdateManager.LocalGameDir(GameId);
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }

        private static string Md5Of(byte[] data)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            var sb = new StringBuilder();
            foreach (var b in md5.ComputeHash(data))
            {
                sb.Append(b.ToString("x2"));
            }

            return sb.ToString();
        }

        private static GameInfo MakeGame(string sharedMd5, string gameMd5)
        {
            var game = new GameInfo { id = GameId, name = "网络测试", version = "ut1" };
            game.dlls.Add(new DllEntry { name = "Hot.Game.Shared.dll", md5 = sharedMd5, size = SharedBytes.LongLength });
            game.dlls.Add(new DllEntry { name = "Hot.Game.Dl.dll", md5 = gameMd5, size = GameBytes.LongLength });
            return game;
        }

        /// <summary>帧轮询等待任务（续体靠每一帧泵主线程），超时按失败处理。</summary>
        private static IEnumerator WaitFor(Task task, float timeoutSeconds = 30f)
        {
            var deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (!task.IsCompleted)
            {
                if (Time.realtimeSinceStartup > deadline)
                {
                    Assert.Fail($"任务未在 {timeoutSeconds:0}s 内完成（主线程泵死锁？）");
                }

                yield return null;
            }
        }

        // ── 下载成功路径 ─────────────────────────────────────────

        [UnityTest]
        public IEnumerator DownloadGame_ServesBothDlls_WritesStateAndSwapsIn()
        {
            var game = MakeGame(Md5Of(SharedBytes), Md5Of(GameBytes));

            var task = GameUpdateManager.DownloadGame(game);
            yield return WaitFor(task);

            Assert.IsTrue(task.Result, "两个 DLL 都能下载并校验通过");

            Assert.AreEqual("shared-dll-content",
                File.ReadAllText(GameUpdateManager.LocalGameDllPath(GameId, "Hot.Game.Shared.dll")));
            Assert.AreEqual("game-dll-content-0123456789",
                File.ReadAllText(GameUpdateManager.LocalGameDllPath(GameId, "Hot.Game.Dl.dll")));
            Assert.IsFalse(Directory.Exists(GameUpdateManager.StagingDir(GameId)), "staging 应已换正消失");

            var state = GameUpdateManager.GetLocalState(GameId);
            Assert.NotNull(state, "状态应落盘");
            Assert.AreEqual("ut1", state.version);
            Assert.AreEqual(2, state.dlls.Count);

            Assert.IsTrue(GameUpdateManager.VerifyLocal(game), "下载完的文件应能通过加载前复验");
        }

        [UnityTest]
        public IEnumerator DownloadGame_ReportsByteProgress()
        {
            var game = MakeGame(Md5Of(SharedBytes), Md5Of(GameBytes));
            long lastDownloaded = -1;
            long lastTotal = -1;

            var task = GameUpdateManager.DownloadGame(game,
                onBytes: (downloaded, total) => { lastDownloaded = downloaded; lastTotal = total; });
            yield return WaitFor(task);

            Assert.IsTrue(task.Result);

            var expectedTotal = SharedBytes.LongLength + GameBytes.LongLength;
            Assert.AreEqual(expectedTotal, lastTotal, "总大小应来自清单 size 之和");
            Assert.AreEqual(expectedTotal, lastDownloaded, "结束时已下载应等于总大小");
        }

        // ── 事务保证：失败不动现有文件 ───────────────────────────

        [UnityTest]
        public IEnumerator DownloadGame_Md5Mismatch_KeepsCurrentFilesUntouched()
        {
            // 先放一份"现有版本"
            var current = GameUpdateManager.DllsDir(GameId);
            Directory.CreateDirectory(current);
            File.WriteAllText(Path.Combine(current, "Hot.Game.Shared.dll"), "existing-shared");
            File.WriteAllText(Path.Combine(current, "Hot.Game.Dl.dll"), "existing-game");

            // 清单声明的 MD5 与服务器内容不符
            var game = MakeGame(Md5Of(Encoding.UTF8.GetBytes("not-what-server-has")), Md5Of(GameBytes));

            // 校验失败打错误日志是本用例的预期路径（重试几次会打多条），压掉避免误判
            LogAssert.ignoreFailingMessages = true;

            var task = GameUpdateManager.DownloadGame(game);
            yield return WaitFor(task, 45f); // 失败会自动重试几次（间隔逐次加倍）
            LogAssert.ignoreFailingMessages = false;

            Assert.IsFalse(task.Result, "校验不过应失败");

            Assert.AreEqual("existing-shared",
                File.ReadAllText(Path.Combine(current, "Hot.Game.Shared.dll")), "现有文件必须分毫未动");
            Assert.AreEqual("existing-game",
                File.ReadAllText(Path.Combine(current, "Hot.Game.Dl.dll")), "现有文件必须分毫未动");
            Assert.IsFalse(Directory.Exists(GameUpdateManager.StagingDir(GameId)), "失败后 staging 应清理");
            Assert.IsNull(GameUpdateManager.GetLocalState(GameId), "失败不应写状态");
        }

        [UnityTest]
        public IEnumerator DownloadGame_MissingOnServer_Fails()
        {
            // 引用一个服务器上没有的 DLL（404 → 重试耗尽 → 失败）
            var game = new GameInfo { id = GameId, name = "网络测试", version = "ut1" };
            game.dlls.Add(new DllEntry { name = "Ghost.dll", md5 = Md5Of(GameBytes), size = GameBytes.LongLength });

            // 重试耗尽后的失败打错误日志是预期路径，压掉避免误判
            LogAssert.ignoreFailingMessages = true;

            var task = GameUpdateManager.DownloadGame(game);
            yield return WaitFor(task, 45f);
            LogAssert.ignoreFailingMessages = false;

            Assert.IsFalse(task.Result);
            Assert.IsFalse(Directory.Exists(GameUpdateManager.StagingDir(GameId)));
        }

        // ── 清单获取 ─────────────────────────────────────────────

        [UnityTest]
        public IEnumerator FetchRemoteRegistry_ParsesServedManifest()
        {
            var task = GameUpdateManager.FetchRemoteRegistry();
            yield return WaitFor(task);

            var registry = task.Result;
            Assert.NotNull(registry);
            Assert.AreEqual("ut", registry.version);
            Assert.AreEqual(1, registry.games.Count);
            Assert.AreEqual("net_game", registry.games[0].id);
        }
    }
}
