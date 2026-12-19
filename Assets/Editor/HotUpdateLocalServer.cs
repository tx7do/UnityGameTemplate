using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEngine;

namespace EditorTools
{
    /// <summary>
    /// Unity 内置的本地热更服务器：直接 serve HybridCLRData/ServerOutput，
    /// 替代 <c>python tools/serve_hotupdate.py</c>——不用装 Python、不用开终端。
    ///
    /// - 纯 C#（TcpListener），不依赖 HttpListener（Windows 上非管理员可能没有 URL 保留权限）
    /// - 行为与 Python 版对齐：GET/HEAD、CORS 头、/crypto.key 没放文件时返回内置测试密钥
    /// - 默认只绑 127.0.0.1；要真机调试再打开「允许局域网访问」
    /// - 可选「进入 Play 时自动启动」；脚本重编译（域重载）后会自动把服务器拉回来
    ///
    /// 窗口：菜单 Game/本地热更服务器。批处理模式（CI）下不自动启动，由 ci.sh 自己起服务器。
    /// </summary>
    public static class HotUpdateLocalServer
    {
        public const int DefaultPort = 8080;
        public const string AutoStartPrefKey = "HotUpdate.LocalServer.AutoStart";
        public const string PortPrefKey = "HotUpdate.LocalServer.Port";
        public const string LanPrefKey = "HotUpdate.LocalServer.AllowLan";
        private const string AutoStartedSessionKey = "HotUpdate.LocalServer.AutoStarted";

        private const string CryptoKeyFile = "crypto.key";
        private static readonly byte[] DefaultCryptoKey = Encoding.UTF8.GetBytes("dev-server-key");
        private const int MaxLogEntries = 200;

        private static TcpListener _listener;
        private static Thread _acceptThread;
        private static volatile bool _running;
        private static int _port;
        private static bool _allowLan;
        private static string _lastError;
        private static readonly List<string> LogEntries = new();
        private static readonly object LogLock = new();

        /// <summary>启动/停止后触发（窗口用它刷新显示）。</summary>
        public static event Action StateChanged;

        public static bool IsRunning => _running;

        /// <summary>实际监听的端口（没在跑时为 0）。</summary>
        public static int Port => _running ? _port : 0;

        /// <summary>最近一次启动失败的原因（成功后清空）。</summary>
        public static string LastError => _lastError;

        /// <summary>serve 的目录：项目根/HybridCLRData/ServerOutput/（测试可用 ServeDirOverride 覆盖）。</summary>
        internal static string ServeDirOverride;

        /// <summary>
        /// 测试注入口：每个 16KB 分块之间的发送延迟（毫秒），0 = 不节流。
        /// 用于验证客户端的「空闲超时」语义——慢而不断的下载不该被判超时。
        /// </summary>
        internal static int ThrottleDelayMs;

        public static string ServeDir =>
            ServeDirOverride ?? Path.Combine(Directory.GetCurrentDirectory(), "HybridCLRData", "ServerOutput");

        /// <summary>进入 Play 时是否自动启动（EditorPrefs）。</summary>
        public static bool AutoStartEnabled
        {
            get => EditorPrefs.GetBool(AutoStartPrefKey, true);
            set => EditorPrefs.SetBool(AutoStartPrefKey, value);
        }

        /// <summary>记住的端口。</summary>
        public static int SavedPort
        {
            get => EditorPrefs.GetInt(PortPrefKey, DefaultPort);
            set => EditorPrefs.SetInt(PortPrefKey, value);
        }

        /// <summary>记住的「允许局域网访问」。</summary>
        public static bool AllowLan
        {
            get => EditorPrefs.GetBool(LanPrefKey, false);
            set => EditorPrefs.SetBool(LanPrefKey, value);
        }

        /// <summary>是否是「进入 Play 时自动拉起来的」（退出 Play 时据此决定要不要停）。</summary>
        public static bool AutoStartedThisSession
        {
            get => SessionState.GetBool(AutoStartedSessionKey, false);
            set => SessionState.SetBool(AutoStartedSessionKey, value);
        }

        public static string LocalUrl => $"http://127.0.0.1:{_port}";

        public static string LanUrl => $"http://{GetLocalIpAddress()}:{_port}";

        /// <summary>最近的请求日志（最新在最后）。</summary>
        public static List<string> GetLog()
        {
            lock (LogLock)
            {
                return new List<string>(LogEntries);
            }
        }

        /// <summary>
        /// 启动服务器。port 传 0 表示随便挑一个空闲端口（测试用）。
        /// 返回 false 表示没起来（目录不存在、端口被占用），原因见 <see cref="LastError"/>。
        /// </summary>
        public static bool Start(int port = DefaultPort, bool allowLan = false)
        {
            if (_running)
            {
                return true;
            }

            if (!Directory.Exists(ServeDir))
            {
                _lastError = $"服务器输出目录不存在: {ServeDir}（先执行 HotUpdate/1 打包）";
                Debug.LogError("[HotUpdateServer] " + _lastError);
                StateChanged?.Invoke();
                return false;
            }

            var listener = new TcpListener(allowLan ? IPAddress.Any : IPAddress.Loopback, port);
            try
            {
                listener.Start(16);
            }
            catch (SocketException e)
            {
                _lastError = IsServingAlready(port > 0 ? port : SavedPort)
                    ? $"端口 {port} 上已经有服务器在提供热更内容（可能是 tools/serve_hotupdate.py），内置服务器不启动"
                    : $"端口 {port} 无法监听: {e.Message}";
                Debug.LogWarning("[HotUpdateServer] " + _lastError);
                StateChanged?.Invoke();
                return false;
            }

            _listener = listener;
            _port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _allowLan = allowLan;
            _lastError = null;
            _running = true;

            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "HotUpdateLocalServer" };
            _acceptThread.Start();

            Debug.Log($"[HotUpdateServer] 已启动: {LocalUrl}{(allowLan ? $"（局域网 {LanUrl}）" : "（仅本机）")}");
            StateChanged?.Invoke();
            return true;
        }

        /// <summary>停止服务器（并清掉「自动拉起」标记）。</summary>
        public static void Stop()
        {
            StopCore();
            AutoStartedThisSession = false;
        }

        /// <summary>
        /// 脚本重编译前的关闭：线程不能跨域重载。不动「自动拉起」标记，
        /// 重载完还能据此把服务器拉回来。
        /// </summary>
        internal static void ShutdownForReload()
        {
            StopCore();
        }

        private static void StopCore()
        {
            if (!_running)
            {
                return;
            }

            _running = false;
            try
            {
                _listener?.Stop();
            }
            catch (Exception)
            {
                // 关闭失败也不影响：线程会随之退出
            }

            _listener = null;
            _port = 0;
            Debug.Log("[HotUpdateServer] 已停止");
            StateChanged?.Invoke();
        }

        /// <summary>按记住的设置启动（自动启动与窗口按钮共用）。</summary>
        public static bool StartWithSavedSettings()
        {
            return Start(SavedPort, AllowLan);
        }

        /// <summary>按 Editor 的播放状态自动启停（批处理模式下什么都不做）。</summary>
        public static void HandlePlayModeState(PlayModeStateChange state)
        {
            if (Application.isBatchMode)
            {
                return;
            }

            switch (state)
            {
                case PlayModeStateChange.ExitingEditMode:
                    if (AutoStartEnabled && !IsRunning)
                    {
                        // 目录还没有（没打过包）就别刷错误，等用户打包
                        if (Directory.Exists(ServeDir) && StartWithSavedSettings())
                        {
                            AutoStartedThisSession = true;
                        }
                    }

                    break;

                case PlayModeStateChange.EnteredEditMode:
                    // 从 Play 回到编辑模式：自动拉起来的就停掉
                    if (AutoStartedThisSession)
                    {
                        Stop();
                    }

                    break;
            }
        }

        /// <summary>本机局域网 IP（真机测试用）；拿不到返回 127.0.0.1。</summary>
        public static string GetLocalIpAddress()
        {
            try
            {
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    // 只是让路由表选一张网卡，不会真的发包
                    socket.Connect("8.8.8.8", 80);
                    return ((IPEndPoint)socket.LocalEndPoint).Address.ToString();
                }
            }
            catch (Exception)
            {
                return "127.0.0.1";
            }
        }

        // ── 内部实现 ──────────────────────────────────────────────

        private static void AcceptLoop()
        {
            while (_running)
            {
                TcpClient client;
                try
                {
                    client = _listener.AcceptTcpClient();
                }
                catch (Exception)
                {
                    // Stop() 会把阻塞中的 Accept 打断，这是正常退出路径
                    break;
                }

                ThreadPool.QueueUserWorkItem(_ => HandleClient(client));
            }
        }

        private static void HandleClient(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 15000;
                    client.SendTimeout = 15000;
                    var stream = client.GetStream();
                    // leaveOpen：读请求头用缓冲读取器，写响应还得用原始流
                    var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, true);
                    var requestLine = reader.ReadLine();
                    if (string.IsNullOrEmpty(requestLine))
                    {
                        return;
                    }

                    // 读完请求头（忽略内容）；遇到空行即头结束
                    string line;
                    var guard = 0;
                    while (guard++ < 100 && !string.IsNullOrEmpty(line = reader.ReadLine()))
                    {
                    }

                    var parts = requestLine.Split(' ');
                    var method = parts.Length > 0 ? parts[0].ToUpperInvariant() : "GET";
                    var rawPath = parts.Length > 1 ? parts[1] : "/";
                    Respond(stream, method, rawPath);
                }
                catch (Exception e)
                {
                    RecordLog("处理请求异常: " + e.Message);
                }
            }
        }

        private static void Respond(NetworkStream stream, string method, string rawPath)
        {
            var path = Uri.UnescapeDataString(rawPath.Split('?')[0]);
            byte[] body;
            string contentType;
            int status;

            if (path == "/" + CryptoKeyFile && !File.Exists(Path.Combine(ServeDir, CryptoKeyFile)))
            {
                // 与 Python 版一致：没放密钥文件时返回内置测试密钥，让 UseServerKey 那一档开箱能跑
                body = DefaultCryptoKey;
                contentType = "text/plain; charset=utf-8";
                status = 200;
            }
            else
            {
                var relative = path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
                var fullPath = Path.GetFullPath(Path.Combine(ServeDir, relative));
                var root = Path.GetFullPath(ServeDir)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;

                // 必须落在 serve 目录里（挡 ../ 穿越），且是文件（不列目录）
                if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
                {
                    status = 404;
                    body = Encoding.UTF8.GetBytes("404 Not Found: " + path);
                    contentType = "text/plain; charset=utf-8";
                }
                else
                {
                    status = 200;
                    body = File.ReadAllBytes(fullPath);
                    contentType = ContentTypeFor(fullPath);
                }
            }

            var head = new StringBuilder();
            head.Append("HTTP/1.1 ").Append(status).Append(status == 200 ? " OK" : " Not Found").Append("\r\n");
            head.Append("Content-Type: ").Append(contentType).Append("\r\n");
            head.Append("Content-Length: ").Append(body.Length).Append("\r\n");
            head.Append("Access-Control-Allow-Origin: *\r\n");
            head.Append("Access-Control-Allow-Methods: GET, HEAD, OPTIONS\r\n");
            head.Append("Cache-Control: no-cache\r\n");
            head.Append("Connection: close\r\n\r\n");

            var headBytes = Encoding.ASCII.GetBytes(head.ToString());
            stream.Write(headBytes, 0, headBytes.Length);
            if (method != "HEAD" && method != "OPTIONS")
            {
                if (ThrottleDelayMs > 0 && status == 200 && method != "HEAD" && method != "OPTIONS")
            {
                // 节流模式（测试用）：分块发送，块间延迟——模拟慢速但持续进展的网络
                const int chunkSize = 16 * 1024;
                for (var offset = 0; offset < body.Length; offset += chunkSize)
                {
                    var n = Math.Min(chunkSize, body.Length - offset);
                    stream.Write(body, offset, n);
                    stream.Flush();
                    if (offset + n < body.Length)
                    {
                        Thread.Sleep(ThrottleDelayMs);
                    }
                }

                RecordLog($"{status}  {method} {path}  ({body.Length} B, throttled {ThrottleDelayMs}ms/chunk)");
                return;
            }

            stream.Write(body, 0, body.Length);
            }

            stream.Flush();
            RecordLog($"{status}  {method} {path}  ({body.Length} B)");
        }

        private static string ContentTypeFor(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".json": return "application/json";
                case ".hash":
                case ".txt": return "text/plain; charset=utf-8";
                case ".bytes": return "application/octet-stream";
                default: return "application/octet-stream";
            }
        }

        private static bool IsServingAlready(int port)
        {
            try
            {
                var request = (HttpWebRequest)WebRequest.Create($"http://127.0.0.1:{port}/games.json");
                request.Timeout = 800;
                request.ReadWriteTimeout = 800;
                request.Method = "HEAD";
                using (var response = request.GetResponse())
                {
                    return (int)((HttpWebResponse)response).StatusCode == 200;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void RecordLog(string entry)
        {
            lock (LogLock)
            {
                LogEntries.Add($"{DateTime.Now:HH:mm:ss}  {entry}");
                if (LogEntries.Count > MaxLogEntries)
                {
                    LogEntries.RemoveRange(0, LogEntries.Count - MaxLogEntries);
                }
            }
        }
    }

    /// <summary>
    /// 编辑器生命周期接线：脚本重编译和退出编辑器时关掉服务器（线程不能跨域重载），
    /// 按「自动启动」设置在进入 Play 时拉起来。
    /// </summary>
    [InitializeOnLoad]
    internal static class HotUpdateLocalServerHooks
    {
        static HotUpdateLocalServerHooks()
        {
            AssemblyReloadEvents.beforeAssemblyReload += HotUpdateLocalServer.ShutdownForReload;
            EditorApplication.quitting += () => HotUpdateLocalServer.Stop();
            EditorApplication.playModeStateChanged += HotUpdateLocalServer.HandlePlayModeState;

            // 域重载发生在 Play 途中（改了脚本）时，线程已经没了：如果刚才在自动模式就把它拉回来
            if (EditorApplication.isPlayingOrWillChangePlaymode
                && HotUpdateLocalServer.AutoStartedThisSession
                && !HotUpdateLocalServer.IsRunning)
            {
                HotUpdateLocalServer.StartWithSavedSettings();
            }
        }
    }
}
