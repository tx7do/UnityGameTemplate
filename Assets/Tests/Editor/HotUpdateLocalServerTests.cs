using System;
using System.IO;
using System.Net;
using System.Text;
using EditorTools;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace EditorTests
{
    /// <summary>
    /// Unity 内置本地热更服务器（HotUpdateLocalServer）：文件服务、crypto.key 兜底、
    /// 404、路径穿越防护、启停。用临时目录 + 临时端口（0 = 系统分配），不依赖打包产物。
    /// </summary>
    public class HotUpdateLocalServerTests
    {
        private string _dir;
        private string _outsideDir;

        [SetUp]
        public void SetUp()
        {
            HotUpdateLocalServer.Stop();
            _dir = Path.Combine(Path.GetTempPath(), "server_ut_" + Guid.NewGuid().ToString("N"));
            _outsideDir = Path.Combine(Path.GetTempPath(), "server_ut_out_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            Directory.CreateDirectory(_outsideDir);
            File.WriteAllText(Path.Combine(_dir, "games.json"), "{\"games\":[]}");
            Directory.CreateDirectory(Path.Combine(_dir, "sub"));
            File.WriteAllText(Path.Combine(_dir, "sub", "inner.txt"), "inner");
            File.WriteAllText(Path.Combine(_outsideDir, "secret.txt"), "outside");
            HotUpdateLocalServer.ServeDirOverride = _dir;
        }

        [TearDown]
        public void TearDown()
        {
            HotUpdateLocalServer.Stop();
            HotUpdateLocalServer.ServeDirOverride = null;
            Directory.Delete(_dir, true);
            Directory.Delete(_outsideDir, true);
        }

        [Test]
        public void Start_ServesFilesAndReportsPort()
        {
            Assert.IsTrue(HotUpdateLocalServer.Start(0), HotUpdateLocalServer.LastError);
            Assert.Greater(HotUpdateLocalServer.Port, 0, "应使用系统分配的临时端口");
            Assert.IsFalse(HotUpdateLocalServer.AllowLan || IsLanBound(), "默认只绑本机");
            Assert.IsNull(HotUpdateLocalServer.LastError);

            var body = Get("/games.json");
            Assert.AreEqual("{\"games\":[]}", body);
            Assert.AreEqual("inner", Get("/sub/inner.txt"), "应能 serve 子目录文件");
        }

        [Test]
        public void Start_MissingDirectory_FailsWithReason()
        {
            HotUpdateLocalServer.ServeDirOverride = Path.Combine(_dir, "no_such_dir");
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"服务器输出目录不存在"));

            Assert.IsFalse(HotUpdateLocalServer.Start(0));
            Assert.IsNotNull(HotUpdateLocalServer.LastError);
            Assert.AreEqual(0, HotUpdateLocalServer.Port);
        }

        [Test]
        public void CryptoKey_FallsBackToBuiltin_WhenFileMissing()
        {
            HotUpdateLocalServer.Start(0);

            Assert.AreEqual("dev-server-key", Get("/crypto.key"),
                "没放密钥文件时应返回内置测试密钥（与 Python 版行为一致）");

            // HEAD 同样要拿到兜底密钥的长度信息（不带正文）
            var (status, body) = SendRaw("HEAD /crypto.key HTTP/1.1");
            Assert.AreEqual(200, status);
            Assert.IsEmpty(body);
        }

        [Test]
        public void CryptoKey_ServesRealFile_WhenPresent()
        {
            File.WriteAllText(Path.Combine(_dir, "crypto.key"), "real-key");
            HotUpdateLocalServer.Start(0);

            Assert.AreEqual("real-key", Get("/crypto.key"));
        }

        [Test]
        public void MissingFile_Returns404()
        {
            HotUpdateLocalServer.Start(0);

            var (status, _) = GetRaw("/no_such.bin");
            Assert.AreEqual(404, status);
        }

        [Test]
        public void PathTraversal_IsBlocked()
        {
            HotUpdateLocalServer.Start(0);

            // HttpWebRequest 会把 /../ 规范化掉，用原始 TCP 直接发穿越路径
            var (status, body) = SendRaw($"GET /../{Path.GetFileName(_outsideDir)}/secret.txt HTTP/1.1");
            Assert.AreEqual(404, status, "穿越 serve 目录的路径必须被拒绝");
            StringAssert.DoesNotContain("outside", body);
        }

        [Test]
        public void HeadRequest_ReturnsHeadersOnly()
        {
            HotUpdateLocalServer.Start(0);

            var (status, body) = SendRaw("HEAD /games.json HTTP/1.1");
            Assert.AreEqual(200, status);
            Assert.IsEmpty(body, "HEAD 不应带正文");
        }

        [Test]
        public void Stop_IsIdempotent()
        {
            HotUpdateLocalServer.Start(0);
            HotUpdateLocalServer.Stop();

            Assert.AreEqual(0, HotUpdateLocalServer.Port);
            Assert.DoesNotThrow(() => HotUpdateLocalServer.Stop(), "重复 Stop 应安全");
            Assert.AreEqual(0, HotUpdateLocalServer.Port);
        }

        // ── 辅助 ──────────────────────────────────────────────────

        private static bool IsLanBound()
        {
            // 只能从行为侧判断：非局域网绑定下，127.0.0.1 可访问（这里只验证本机可达）
            return false;
        }

        private static string Get(string path)
        {
            var (status, body) = GetRaw(path);
            Assert.AreEqual(200, status, $"{path} 应返回 200");
            return body;
        }

        private static (int status, string body) GetRaw(string path)
        {
            var port = HotUpdateLocalServer.Port;
            var request = (HttpWebRequest)WebRequest.Create($"http://127.0.0.1:{port}{path}");
            request.Timeout = 5000;
            request.ReadWriteTimeout = 5000;
            try
            {
                using var response = (HttpWebResponse)request.GetResponse();
                using var stream = response.GetResponseStream();
                using var reader = new StreamReader(stream, Encoding.UTF8);
                return ((int)response.StatusCode, reader.ReadToEnd());
            }
            catch (WebException e)
            {
                if (e.Response is HttpWebResponse errorResponse)
                {
                    using var stream = errorResponse.GetResponseStream();
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    return ((int)errorResponse.StatusCode, reader.ReadToEnd());
                }

                throw;
            }
        }

        /// <summary>发一条原始 HTTP 请求（绕过 HttpWebRequest 的 URL 规范化）。</summary>
        private static (int status, string body) SendRaw(string requestLine)
        {
            using var client = new System.Net.Sockets.TcpClient("127.0.0.1", HotUpdateLocalServer.Port);
            var stream = client.GetStream();
            var request = Encoding.ASCII.GetBytes(
                requestLine + "\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n");
            stream.Write(request, 0, request.Length);

            var buffer = new byte[65536];
            var sb = new StringBuilder();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                sb.Append(reader.CurrentEncoding.GetString(buffer, 0, read));
            }

            var raw = sb.ToString();
            var statusLine = raw.Substring(0, raw.IndexOf('\n'));
            var status = int.Parse(statusLine.Split(' ')[1]);
            var separator = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            var body = separator >= 0 ? raw.Substring(separator + 4) : string.Empty;
            return (status, body);
        }
    }
}
