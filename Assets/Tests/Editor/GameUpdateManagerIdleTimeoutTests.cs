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
    /// 「空闲超时」契约（DownloadFileAsync 最核心也最难测的网络行为）：
    /// 超时计时器在每收到一块数据时重置——所以**慢而不断**的下载必须成功
    /// （哪怕总时长远超超时值），**真卡死**（超过空闲时限没有任何数据）才判失败。
    ///
    /// 手段：内置测试服务器的节流模式（每 16KB 分块 + 块间延迟），
    /// 客户端空闲超时设为 1 秒、重试 0 次。
    /// </summary>
    public class GameUpdateManagerIdleTimeoutTests
    {
        private const string GameId = "idle_ut_game";

        private string _serveDir;
        private HotUpdateConfig _fixtureConfig;
        private byte[] _bigFile;

        [OneTimeSetUp]
        public void FixtureSetUp()
        {
            _defaultRestore();

            _serveDir = Path.Combine(Path.GetTempPath(), "idle_ut_serve_" + Path.GetRandomFileName());
            Directory.CreateDirectory(_serveDir);
            _bigFile = new byte[200 * 1024]; // 200KB = 13 个 16KB 分块
            new System.Random(7).NextBytes(_bigFile);
            File.WriteAllBytes(Path.Combine(_serveDir, "Big.dll"), _bigFile);
            File.WriteAllText(Path.Combine(_serveDir, "games.json"), "{\"version\":\"ut\",\"games\":[]}");

            HotUpdateLocalServer.ServeDirOverride = _serveDir;
            HotUpdateLocalServer.ThrottleDelayMs = 0;
            Assert.IsTrue(HotUpdateLocalServer.Start(0), HotUpdateLocalServer.LastError);

            var config = ScriptableObject.CreateInstance<HotUpdateConfig>();
            config.AddOrUpdateEnvironment("ut", $"http://127.0.0.1:{HotUpdateLocalServer.Port}");
            Assert.IsTrue(config.SelectEnvironment("ut"));
            _fixtureConfig = config;
            GameUpdateManager.Configure(config);
        }

        [OneTimeTearDown]
        public void FixtureTearDown()
        {
            HotUpdateLocalServer.ThrottleDelayMs = 0;
            HotUpdateLocalServer.Stop();
            HotUpdateLocalServer.ServeDirOverride = null;
            GameUpdateManager.Configure(_defaultRestore());
            Directory.Delete(_serveDir, true);
        }

        // 默认配置实例（恢复 GameUpdateManager 静态状态用）
        private HotUpdateConfig _defaults;

        private HotUpdateConfig _defaultRestore()
        {
            if (_defaults == null)
            {
                _defaults = ScriptableObject.CreateInstance<HotUpdateConfig>();
            }

            return _defaults;
        }

        [SetUp]
        public void SetUp()
        {
            GameUpdateManager.ClearVerifyCache();
            var dir = GameUpdateManager.LocalGameDir(GameId);
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }

        [TearDown]
        public void TearDown()
        {
            HotUpdateLocalServer.ThrottleDelayMs = 0;
            GameUpdateManager.Configure(_fixtureConfig); // 恢复夹具级调参
            GameUpdateManager.ClearVerifyCache();
            var dir = GameUpdateManager.LocalGameDir(GameId);
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>把 UpdateManager 调到「空闲超时 1 秒、重试 0 次」。</summary>
        private static void UseAggressiveIdleTimeout()
        {
            var config = ScriptableObject.CreateInstance<HotUpdateConfig>();
            config.AddOrUpdateEnvironment("ut", $"http://127.0.0.1:{HotUpdateLocalServer.Port}");
            Assert.IsTrue(config.SelectEnvironment("ut"));
            config.SetNetworkTuning(timeoutSeconds: 1, retries: 0);
            GameUpdateManager.Configure(config);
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

        private GameInfo MakeBigGame()
        {
            var game = new GameInfo { id = GameId, name = "空闲超时测试", version = "ut1" };
            game.dlls.Add(new DllEntry
            {
                name = "Big.dll",
                md5 = Md5Of(_bigFile),
                size = _bigFile.LongLength,
            });
            return game;
        }

        [UnityTest]
        public IEnumerator SlowButSteady_DownloadSucceeds_DespiteExceedingTotalTimeout()
        {
            // 200KB ÷ 16KB × 120ms ≈ 1.56s 总时长 > 1s「超时」值——
            // 如果超时是按总时长算的，这个下载必挂；按空闲算则必须成功
            UseAggressiveIdleTimeout();
            HotUpdateLocalServer.ThrottleDelayMs = 120;

            var game = MakeBigGame();
            var task = GameUpdateManager.DownloadGame(game);
            yield return WaitFor(task, 30f);

            Assert.IsTrue(task.Result, "慢而不断的下载不应被判超时（空闲超时 ≠ 总时长超时）");
            Assert.AreEqual(_bigFile.LongLength, new FileInfo(GameUpdateManager.LocalGameDllPath(GameId, "Big.dll")).Length);
        }

        [UnityTest]
        public IEnumerator StalledStream_FailsByIdleTimeout()
        {
            // 每块之间停 1.5s > 1s 空闲时限：第一块之后就应该被判死
            UseAggressiveIdleTimeout();
            HotUpdateLocalServer.ThrottleDelayMs = 1500;

            var game = MakeBigGame();
            LogAssert.ignoreFailingMessages = true;

            var task = GameUpdateManager.DownloadGame(game);
            yield return WaitFor(task, 30f);
            LogAssert.ignoreFailingMessages = false;

            Assert.IsFalse(task.Result, "真卡死的流应按空闲超时失败");
            // 重试 0 次：不应有文件落到当前版本目录
            Assert.IsFalse(File.Exists(GameUpdateManager.LocalGameDllPath(GameId, "Big.dll")));
        }

        private static IEnumerator WaitFor(Task task, float timeoutSeconds)
        {
            var deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (!task.IsCompleted)
            {
                if (Time.realtimeSinceStartup > deadline)
                {
                    Assert.Fail($"任务未在 {timeoutSeconds:0}s 内完成");
                }

                yield return null;
            }
        }
    }

}
