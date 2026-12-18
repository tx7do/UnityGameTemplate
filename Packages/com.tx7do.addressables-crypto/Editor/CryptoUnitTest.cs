using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace AddressablesCrypto.Editor
{
    /// <summary>
    /// 加密插件的单元测试（零 Unity 场景依赖，纯内存/临时目录）。
    ///
    /// 覆盖现有四个套件（Smoke / Strength / Hardening / KeySource）没测到的边角：
    ///   - 算法契约（按块无关、跨分块一致、同输入同输出、空输入、长度变化）
    ///   - 文件格式的边界与损坏输入（短缓冲、坏魔数、越界长度、截断）
    ///   - 构建期工具的幂等、跳过与目录递归
    ///   - 密钥来源的隔离、轮换、注入与清除
    ///   - 内存清理工具（擦 PE 头）的边界
    ///   - 派生密钥缓存（LRU 上限与淘汰后的正确性）
    ///
    /// 批处理：Unity.exe -executeMethod AddressablesCrypto.Editor.CryptoUnitTest.Run
    ///
    /// 用 Debug.LogError + 计数而不是 Assert，与其它套件保持同一风格（batchmode 下能直接看退出码）。
    /// </summary>
    public static class CryptoUnitTest
    {
        private static int _failures;

        private static int _passed;

        public static void Run()
        {
            _failures = 0;
            _passed = 0;

            RunCase("算法：按块无关 / 跨分块一致", ProviderBlockIndependence);
            RunCase("算法：空输入与零长度", ProviderEmptyInputs);
            RunCase("算法：同输入同输出（确定性）", ProviderDeterminism);
            RunCase("算法：不同密钥/不同偏移得到不同输出", ProviderDifferentInputs);
            RunCase("算法：异或位置序列按 8 字节分块", XorPositionBlocks);
            RunCase("算法：AES-CTR 与异或互不兼容", ProviderAlgorithmMismatch);
            RunCase("格式：自描述往返", FormatSelfDescribingRoundTrip);
            RunCase("格式：紧凑往返", FormatCompactRoundTrip);
            RunCase("格式：空文件往返", FormatEmptyPlaintext);
            RunCase("格式：随机填充不固定", FormatHeaderPaddingVaries);
            RunCase("格式：损坏输入不崩", FormatMalformedInputs);
            RunCase("格式：截断与越界长度抛错", FormatTruncatedThrows);
            RunCase("格式：未加密数据原样返回", FormatPlaintextPassThrough);
            RunCase("格式：紧凑与自描述共存", FormatCoexistence);
            RunCase("文件工具：幂等与目录递归", FileEncryptorIdempotentAndRecursive);
            RunCase("文件工具：空文件跳过", FileEncryptorSkipsEmpty);
            RunCase("文件工具：紧凑格式落盘后能解回", FileEncryptorCompactMode);
            RunCase("密钥：来源隔离与副本", KeySourceIsolation);
            RunCase("密钥：Server 注入 / 清除", ServerKeyLifecycle);
            RunCase("密钥：派生确定性", KeyDerivationDeterminism);
            RunCase("密钥：链的空与回落", KeyChainFallback);
            RunCase("内存：Clear 与擦 PE 头边界", MemoryHelpers);
            RunCase("AES-CTR：缓存上限与淘汰后正确性", AesCtrCacheBound);
            RunCase("AES-CTR：同密钥多文件缓存命中（性能）", AesCtrSameKeyCacheHit);
            RunCase("AES-CTR：旧派生产物仍能解开（兼容）", AesCtrLegacyCompat);

            Debug.Log(_failures == 0
                ? $"[Unit] PASS（{_passed} 项）"
                : $"[Unit] FAIL（{_passed} 通过 / {_failures} 失败）");
            UnityEditor.EditorApplication.Exit(_failures == 0 ? 0 : 1);
        }

        // ── 断言小工具 ────────────────────────────────────────────

        private static void RunCase(string name, Action body)
        {
            try
            {
                body();
                _passed++;
                Debug.Log($"[Unit] ✓ {name}");
            }
            catch (Exception e)
            {
                _failures++;
                Debug.LogError($"[Unit] ✗ {name}: {e.Message}");
            }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception(message);
            }
        }

        private static void CheckEqual(byte[] a, byte[] b, string message)
        {
            if (a == null || b == null || a.Length != b.Length || !a.SequenceEqual(b))
            {
                throw new Exception($"{message}（长度 {a?.Length} vs {b?.Length}）");
            }
        }

        private static byte[] Pattern(int length, int seed = 1)
        {
            var bytes = new byte[length];
            for (var i = 0; i < length; i++)
            {
                bytes[i] = (byte)(i * 37 + seed * 11 + 5);
            }

            return bytes;
        }

        private static byte[] Utf8(string text)
        {
            return Encoding.UTF8.GetBytes(text);
        }

        // ── 算法 ──────────────────────────────────────────────────

        /// <summary>
        /// 契约：任意切分（含跨块边界）变换结果必须与整段一致。
        /// 这是 offset 加载与增量解密的前提。
        /// </summary>
        private static void ProviderBlockIndependence()
        {
            var providers = new ICryptoProvider[] { new XorCryptoProvider(), new AesCtrCryptoProvider() };
            var key = Utf8("block-independence-key");
            var plain = Pattern(1024, 3);

            foreach (var provider in providers)
            {
                var whole = (byte[])plain.Clone();
                provider.Transform(whole, 0, whole.Length, 0, key);

                // 以 16 字节为界、故意从块中间切开
                var split = (byte[])plain.Clone();
                var offset = 0;
                var chunks = new[] { 1, 7, 16, 3, 31, 64, 5, 128, 16, 17 };
                var index = 0;
                while (offset < split.Length)
                {
                    var take = Math.Min(chunks[index % chunks.Length], split.Length - offset);
                    provider.Transform(split, offset, take, offset, key);
                    offset += take;
                    index++;
                }

                CheckEqual(whole, split, $"{provider.GetType().Name} 分段结果与整段不一致");

                // 偏移不同必须产生不同的密钥流（否则跨文件会互相泄露）
                var shifted = (byte[])plain.Clone();
                provider.Transform(shifted, 0, 64, 16, key);
                var unshifted = (byte[])plain.Clone();
                provider.Transform(unshifted, 0, 64, 0, key);
                Check(!shifted.Take(64).SequenceEqual(unshifted.Take(64)), "不同 streamOffset 得到相同密钥流");
            }
        }

        private static void ProviderEmptyInputs()
        {
            foreach (var provider in new ICryptoProvider[] { new XorCryptoProvider(), new AesCtrCryptoProvider() })
            {
                var key = Utf8("k");
                var buffer = new byte[8];

                // count <= 0 不应改动缓冲，也不应抛
                provider.Transform(buffer, 0, 0, 0, key);
                provider.Transform(buffer, 0, -1, 0, key);
                Check(buffer.All(b => b == 0), "count<=0 改动了缓冲");

                // key 为空不应抛
                provider.Transform(buffer, 0, buffer.Length, 0, Array.Empty<byte>());
                provider.Transform(buffer, 0, buffer.Length, 0, null);
                Check(buffer.All(b => b == 0), "空密钥改动了缓冲");

                // null 缓冲不应抛
                provider.Transform(null, 0, 8, 0, key);
            }
        }

        private static void ProviderDeterminism()
        {
            var key = Utf8("deterministic-key");
            var plain = Pattern(256, 7);

            foreach (var provider in new ICryptoProvider[] { new XorCryptoProvider(), new AesCtrCryptoProvider() })
            {
                var a = (byte[])plain.Clone();
                var b = (byte[])plain.Clone();
                provider.Transform(a, 0, a.Length, 0, key);
                provider.Transform(b, 0, b.Length, 0, key);
                CheckEqual(a, b, $"{provider.GetType().Name} 同输入两次结果不同（构建期与运行期会对不上）");
            }
        }

        private static void ProviderDifferentInputs()
        {
            var plain = Pattern(128, 5);

            foreach (var provider in new ICryptoProvider[] { new XorCryptoProvider(), new AesCtrCryptoProvider() })
            {
                var k1 = (byte[])Utf8("key-1").Clone();
                var k2 = (byte[])Utf8("key-2").Clone();
                var a = (byte[])plain.Clone();
                var b = (byte[])plain.Clone();
                provider.Transform(a, 0, a.Length, 0, k1);
                provider.Transform(b, 0, b.Length, 0, k2);
                Check(!a.SequenceEqual(b), $"{provider.GetType().Name} 不同密钥得到相同密文");
            }
        }

        /// <summary>
        /// 异或的位置序列按 8 字节分块：同块内 8 个字节共用同一个位置字节。
        /// 这是 O(1) 化的代价，测试把它钉死，避免以后有人改回累计推进而没意识到。
        /// </summary>
        private static void XorPositionBlocks()
        {
            var first = XorCryptoProvider.PositionByte(0);
            for (var i = 0; i < 8; i++)
            {
                Check(XorCryptoProvider.PositionByte(i) == first, $"块 0 内偏移 {i} 的位置字节不一致");
            }

            Check(XorCryptoProvider.PositionByte(8) != first, "块 1 与块 0 的位置字节应不同");

            // 每 8 字节块独立，跨块必须换值（序列不应退化成长周期）
            var values = new HashSet<byte>();
            for (var block = 0; block < 16; block++)
            {
                values.Add(XorCryptoProvider.PositionByte(block * 8L));
            }

            Check(values.Count > 8, $"位置序列过于单调（16 块只有 {values.Count} 个不同值）");
        }

        /// <summary>
        /// 文件头里的算法标识要能挡住「装错实现」：AES-CTR 的密文拿异或去解必须抛错。
        /// </summary>
        private static void ProviderAlgorithmMismatch()
        {
            var key = Utf8("mismatch-key");
            var plain = Pattern(64, 9);
            var packed = CryptoFileFormat.Encrypt(plain, key, new AesCtrCryptoProvider(), 0x12345678);

            var threw = false;
            try
            {
                CryptoFileFormat.TryReadHeader(packed, packed.Length, new XorCryptoProvider(),
                    out _, out _, out _);
            }
            catch (InvalidDataException)
            {
                threw = true;
            }

            Check(threw, "算法标识不匹配时应抛 InvalidDataException");

            // 用正确实现读不应抛
            Check(CryptoFileFormat.TryReadHeader(packed, packed.Length, new AesCtrCryptoProvider(),
                out _, out _, out _), "正确实现的头部解析失败");
        }

        // ── 文件格式 ──────────────────────────────────────────────

        private static void FormatSelfDescribingRoundTrip()
        {
            var key = Utf8("format-key");
            var plain = Pattern(4096, 2);
            var provider = new AesCtrCryptoProvider();

            var packed = CryptoFileFormat.Encrypt(plain, key, provider, 0x0BADF00D);
            var encrypted = (byte[])packed.Clone();

            Check(packed.Length == CryptoFileFormat.HeaderSize + plain.Length,
                $"长度应为 {CryptoFileFormat.HeaderSize + plain.Length}，实际 {packed.Length}");
            Check(CryptoFileFormat.IsEncrypted(packed), "IsEncrypted 未识别自描述格式");
            Check(CryptoFileFormat.HeaderSizeOf(packed) == CryptoFileFormat.HeaderSize, "头长识别错误");

            // 头部必须 16 字节对齐（Unity 的 offset 加载要求）
            Check(CryptoFileFormat.HeaderSize % 16 == 0, "HeaderSize 未 16 字节对齐");

            // 明文头里的长度字段应等于原始长度
            Check(CryptoFileFormat.TryReadHeader(packed, packed.Length, provider,
                out _, out var salt, out var plainLength), "头部解析失败");
            Check(plainLength == plain.Length, $"长度字段应为 {plain.Length}，实际 {plainLength}");
            Check(salt == 0x0BADF00D, "salt 未原样写入");

            var body = CryptoRuntime.DecryptToBody(packed, key, provider);
            CheckEqual(plain, body, "解密结果与原文不一致");

            // 就地解密：正文应还原，头部保持原样。
            //
            // 注：TryDecryptInPlace 是就地变换（同一数组上再 XOR 一次即还原），
            // 而 DecryptToBody 是「再拿一份被解密的数组」——上面那句已经把 packed
            // 原地解开了。所以这里必须先克隆一份**未解密的**密文，不能克隆已解密的 packed。
            var inPlace = (byte[])encrypted.Clone();
            Check(CryptoFileFormat.TryDecryptInPlace(inPlace, inPlace.Length, key, provider, out _), "就地解密返回 false");
            Check(inPlace.Take(CryptoFileFormat.HeaderSize).SequenceEqual(encrypted.Take(CryptoFileFormat.HeaderSize)),
                "就地解密改动了头部");
            CheckEqual(plain, inPlace.Skip(CryptoFileFormat.HeaderSize).ToArray(), "就地解密正文不一致");
        }

        private static void FormatCompactRoundTrip()
        {
            var key = Utf8("compact-key");
            var plain = Pattern(1024, 4);
            var provider = new AesCtrCryptoProvider();

            var packed = CryptoFileFormat.EncryptCompact(plain, key, provider);

            Check(packed.Length == CryptoFileFormat.CompactHeaderSize + plain.Length,
                $"紧凑格式长度应为 {CryptoFileFormat.CompactHeaderSize + plain.Length}，实际 {packed.Length}");
            Check(CryptoFileFormat.IsEncrypted(packed), "IsEncrypted 未识别紧凑格式");
            Check(CryptoFileFormat.HeaderSizeOf(packed) == CryptoFileFormat.CompactHeaderSize,
                "紧凑格式头长识别错误");

            Check(CryptoFileFormat.TryReadHeader(packed, packed.Length, provider,
                out _, out _, out var plainLength), "紧凑格式头部解析失败");
            Check(plainLength == plain.Length, "紧凑格式长度应取「总长 - 头长」");

            var body = CryptoRuntime.DecryptToBody(packed, key, provider);
            CheckEqual(plain, body, "紧凑格式解密结果与原文不一致");
        }

        private static void FormatEmptyPlaintext()
        {
            var key = Utf8("empty-key");
            var provider = new AesCtrCryptoProvider();

            // 自描述格式能表示空正文：长度 0 是合法值
            var packed = CryptoFileFormat.Encrypt(Array.Empty<byte>(), key, provider, 0x1);
            Check(packed.Length == CryptoFileFormat.HeaderSize, "空正文的自描述格式长度应等于头长");
            Check(CryptoFileFormat.TryReadHeader(packed, packed.Length, provider, out _, out _, out var plainLength),
                "空正文的自描述格式头部解析失败");
            Check(plainLength == 0, "空正文的长度字段应为 0");

            var body = CryptoRuntime.DecryptToBody(packed, key, provider);
            Check(body != null && body.Length == 0, "空正文解出非空结果");

            // 紧凑格式的空正文：不写长度，无从区分空文件（plainLength = 0 → 返回 false）
            var compact = CryptoFileFormat.EncryptCompact(Array.Empty<byte>(), key, provider);
            Check(compact.Length == CryptoFileFormat.CompactHeaderSize, "空正文的紧凑格式长度应等于头长");
            Check(!CryptoFileFormat.TryReadHeader(compact, compact.Length, provider, out _, out _, out _),
                "紧凑格式空正文应返回 false（不写长度，无法表示空文件）");
        }

        /// <summary>
        /// 头部剩余部分必须随机填充，不能是固定的全 0 —— 否则所有文件头完全一致，
        /// 扫描器按 32 字节特征串就能找出「这是加密文件」。
        /// </summary>
        private static void FormatHeaderPaddingVaries()
        {
            var key = Utf8("padding-key");
            var provider = new AesCtrCryptoProvider();
            var plain = Pattern(64, 6);

            var a = CryptoFileFormat.Encrypt(plain, key, provider, 0x11111111);
            var b = CryptoFileFormat.Encrypt(plain, key, provider, 0x22222222);

            var paddingA = a.Skip(13).Take(CryptoFileFormat.HeaderSize - 13).ToArray();
            var paddingB = b.Skip(13).Take(CryptoFileFormat.HeaderSize - 13).ToArray();

            Check(paddingA.Any(x => x != 0), "头部填充是全 0");
            Check(!paddingA.SequenceEqual(paddingB), "不同 salt 的头部填充完全相同（填充应随 salt 变化）");
        }

        /// <summary>
        /// 损坏输入：不能抛未预期异常，也不能被误判为加密文件。
        /// </summary>
        private static void FormatMalformedInputs()
        {
            Check(!CryptoFileFormat.IsEncrypted(null), "null 被判为加密");
            Check(!CryptoFileFormat.IsEncrypted(Array.Empty<byte>()), "空数组被判为加密");
            Check(!CryptoFileFormat.IsEncrypted(Utf8("ACR")), "短于魔数被判为加密");
            Check(!CryptoFileFormat.IsEncrypted(Utf8("ACR1")), "只有魔数没有头被判为加密");
            Check(!CryptoFileFormat.IsEncrypted(Utf8("ACR3xxxx")), "未知魔数被判为加密");

            // 魔数正确但只有 10 字节（小于自描述头 32）→ 不是合法加密文件
            var stub = new byte[10];
            Encoding.ASCII.GetBytes("ACR1").CopyTo(stub, 0);
            Check(!CryptoFileFormat.IsEncrypted(stub), "截断的自描述头被判为加密");

            Check(!CryptoFileFormat.TryReadHeader(null, 0, out _, out _, out _), "null 头部解析应返回 false");
            Check(!CryptoFileFormat.TryReadHeader(Utf8("hello world"), 11, out _, out _, out _),
                "非加密数据头部解析应返回 false");
        }

        /// <summary>
        /// 截断 / 越界长度必须抛 InvalidDataException，而不是悄悄解出垃圾。
        /// </summary>
        private static void FormatTruncatedThrows()
        {
            var key = Utf8("truncated-key");
            var provider = new AesCtrCryptoProvider();
            var packed = CryptoFileFormat.Encrypt(Pattern(256, 8), key, provider, 0x33333333);

            // 把长度字段改大（超过实际长度）
            var overrun = (byte[])packed.Clone();
            overrun[9] = 0xFF;
            overrun[10] = 0xFF;
            var threw = false;
            try
            {
                CryptoFileFormat.TryReadHeader(overrun, overrun.Length, provider, out _, out _, out _);
            }
            catch (InvalidDataException)
            {
                threw = true;
            }

            Check(threw, "长度字段越界应抛 InvalidDataException");

            // 长度字段改 0：空正文是合法值，不应抛（32 字节头 + 0 字节正文）
            var zero = (byte[])packed.Clone();
            zero[9] = 0;
            zero[10] = 0;
            zero[11] = 0;
            zero[12] = 0;
            Check(CryptoFileFormat.TryReadHeader(zero, zero.Length, provider, out _, out _, out var zeroLength),
                "长度 0 应被接受（空正文）");
            Check(zeroLength == 0, "长度字段为 0 时解析出的长度应为 0");

            // 长度字段为负：非法
            var negative = (byte[])packed.Clone();
            negative[9] = 0xFF;
            negative[10] = 0xFF;
            negative[11] = 0xFF;
            negative[12] = 0xFF;
            threw = false;
            try
            {
                CryptoFileFormat.TryReadHeader(negative, negative.Length, provider, out _, out _, out _);
            }
            catch (InvalidDataException)
            {
                threw = true;
            }

            Check(threw, "长度字段为负应抛 InvalidDataException");
        }

        private static void FormatPlaintextPassThrough()
        {
            var key = Utf8("pass-through-key");
            var plain = Pattern(128, 10);
            var original = (byte[])plain.Clone();

            // 非加密格式：DecryptToBody 原样返回，不改内容
            var body = CryptoRuntime.DecryptToBody(plain, key, new AesCtrCryptoProvider());
            CheckEqual(original, body, "非加密数据被改动");

            // TryDecryptInPlace 返回 false 且不改内容
            Check(!CryptoFileFormat.TryDecryptInPlace(plain, plain.Length, key, out _), "明文被误判为密文");
            CheckEqual(original, plain, "明文被就地改动");

            // null 安全
            Check(CryptoRuntime.DecryptToBody(null, key, new AesCtrCryptoProvider()) == null, "null 应返回 null");
        }

        private static void FormatCoexistence()
        {
            var key = Utf8("coexist-key");
            var provider = new AesCtrCryptoProvider();
            var plain = Pattern(512, 11);

            var self = CryptoFileFormat.Encrypt(plain, key, provider, 0x44);
            var compact = CryptoFileFormat.EncryptCompact(plain, key, provider);

            Check(CryptoFileFormat.HeaderSizeOf(self) == CryptoFileFormat.HeaderSize, "自描述格式头长判断错");
            Check(CryptoFileFormat.HeaderSizeOf(compact) == CryptoFileFormat.CompactHeaderSize, "紧凑格式头长判断错");

            CheckEqual(plain, CryptoRuntime.DecryptToBody(self, key, provider), "自描述格式解密失败");
            CheckEqual(plain, CryptoRuntime.DecryptToBody(compact, key, provider), "紧凑格式解密失败");

            // 两种格式的密文不能相同（布局不同）
            Check(!self.SequenceEqual(compact), "两种格式产出了相同字节");
        }

        // ── 构建期文件工具 ────────────────────────────────────────

        private static string MakeTempDir(string prefix)
        {
            var dir = Path.Combine(Path.GetTempPath(), prefix + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void SafeDelete(string dir)
        {
            try
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
            catch
            {
                // 清理失败不影响断言
            }
        }

        private static void FileEncryptorIdempotentAndRecursive()
        {
            var dir = MakeTempDir("crypto-unit");
            try
            {
                var key = Utf8("file-key");
                var provider = new AesCtrCryptoProvider();
                var plain = Pattern(300, 12);

                var nested = Path.Combine(dir, "sub", "deep");
                Directory.CreateDirectory(nested);
                var a = Path.Combine(dir, "a.bundle");
                var b = Path.Combine(nested, "b.unity3d");
                var other = Path.Combine(dir, "note.txt");
                File.WriteAllBytes(a, plain);
                File.WriteAllBytes(b, plain);
                File.WriteAllBytes(other, plain);

                // 只加密指定扩展名，且递归子目录
                var count = CryptoFileEncryptor.EncryptDirectory(dir, "*.bundle", key, provider);
                Check(count == 1, $"应只加密 1 个 .bundle，实际 {count}");
                Check(CryptoFileFormat.IsEncrypted(File.ReadAllBytes(a)), "a.bundle 未加密");
                Check(!CryptoFileFormat.IsEncrypted(File.ReadAllBytes(b)), "b.unity3d 被误加密");
                Check(!CryptoFileFormat.IsEncrypted(File.ReadAllBytes(other)), "note.txt 被误加密");

                count = CryptoFileEncryptor.EncryptDirectory(dir, "*.unity3d", key, provider);
                Check(count == 1, $"应只加密 1 个 .unity3d，实际 {count}");

                // 再跑一次：已是密文，应跳过
                Check(CryptoFileEncryptor.EncryptDirectory(dir, "*.bundle", key, provider) == 0,
                    "重复加密未跳过（幂等失效）");

                // 解密还原
                Check(CryptoFileEncryptor.DecryptFile(a, key), "DecryptFile 返回 false");
                CheckEqual(plain, File.ReadAllBytes(a), "解密后与原文不一致");
            }
            finally
            {
                SafeDelete(dir);
            }
        }

        private static void FileEncryptorSkipsEmpty()
        {
            var dir = MakeTempDir("crypto-unit-empty");
            try
            {
                var key = Utf8("empty-file-key");
                var provider = new AesCtrCryptoProvider();
                var empty = Path.Combine(dir, "empty.bundle");
                File.WriteAllBytes(empty, Array.Empty<byte>());

                Check(!CryptoFileEncryptor.EncryptFile(empty, key, provider), "空文件不应被加密");
                Check(File.ReadAllBytes(empty).Length == 0, "空文件被写入了内容");

                // 不存在的文件：返回 false 而不是抛
                Check(!CryptoFileEncryptor.EncryptFile(Path.Combine(dir, "nope.bundle"), key, provider),
                    "不存在的文件应返回 false");
                Check(!CryptoFileEncryptor.DecryptFile(Path.Combine(dir, "nope.bundle"), key),
                    "不存在的文件解密应返回 false");
            }
            finally
            {
                SafeDelete(dir);
            }
        }

        private static void FileEncryptorCompactMode()
        {
            var dir = MakeTempDir("crypto-unit-compact");
            var settings = CryptoSettings.Instance;
            if (settings == null)
            {
                Debug.Log("[Unit] 无 CryptoSettings，跳过紧凑落盘测试");
                SafeDelete(dir);
                return;
            }

            var oldStrip = settings.StripHeader;
            try
            {
                settings.StripHeader = true;

                var key = Utf8("compact-file-key");
                var provider = new AesCtrCryptoProvider();
                var plain = Pattern(700, 13);
                var file = Path.Combine(dir, "c.bundle");
                File.WriteAllBytes(file, plain);

                Check(CryptoFileEncryptor.EncryptFile(file, key, provider), "加密失败");

                var packed = File.ReadAllBytes(file);
                Check(CryptoFileFormat.HeaderSizeOf(packed) == CryptoFileFormat.CompactHeaderSize,
                    $"StripHeader 开启时应产出紧凑格式，实际头长 {CryptoFileFormat.HeaderSizeOf(packed)}");

                Check(CryptoFileEncryptor.DecryptFile(file, key), "解密失败");
                CheckEqual(plain, File.ReadAllBytes(file), "紧凑格式落盘后解密未还原");
            }
            finally
            {
                settings.StripHeader = oldStrip;
                SafeDelete(dir);
            }
        }

        // ── 密钥来源 ──────────────────────────────────────────────

        private static void KeySourceIsolation()
        {
            var source = new EmbeddedKeySource();
            source.SetKey(Utf8("embedded-secret"));

            var first = source.GetKeyBytes();
            var second = source.GetKeyBytes();
            Check(!ReferenceEquals(first, second), "GetKeyBytes 应返回副本");

            Array.Clear(first, 0, first.Length);
            var third = source.GetKeyBytes();
            CheckEqual(second, third, "擦掉副本后来源被破坏");

            // SetKey 也应克隆：改原数组不应影响来源
            var raw = Utf8("another-secret");
            var s2 = new EmbeddedKeySource();
            s2.SetKey(raw);
            raw[0] ^= 0xFF;
            Check(s2.GetKeyBytes()[0] != raw[0], "SetKey 未克隆输入");

            // 空密钥视为未就绪
            var empty = new EmbeddedKeySource();
            empty.SetKey(Array.Empty<byte>());
            Check(!empty.IsReady, "空密钥不应就绪");
            Check(empty.GetKeyBytes() == null, "未就绪时 GetKeyBytes 应返回 null");
        }

        private static void ServerKeyLifecycle()
        {
            ServerKeySource.Clear();
            Check(!new ServerKeySource().IsReady, "Clear 后不应就绪");

            ServerKeySource.SetKey("server-secret");
            var k1 = new ServerKeySource().GetKeyBytes();
            Check(k1 != null && k1.Length > 0, "SetKey 后应就绪");

            // 带上下文（账号/会话）应派生出不同密钥
            ServerKeySource.SetKey("server-secret", "account-1");
            var k2 = new ServerKeySource().GetKeyBytes();
            ServerKeySource.SetKey("server-secret", "account-2");
            var k3 = new ServerKeySource().GetKeyBytes();
            Check(!k2.SequenceEqual(k3), "不同上下文应派生出不同密钥");

            // SetKeyBytes 克隆输入
            var raw = Utf8("raw-bytes-key");
            ServerKeySource.SetKeyBytes(raw);
            raw[0] ^= 0xFF;
            Check(new ServerKeySource().GetKeyBytes()[0] != raw[0], "SetKeyBytes 未克隆输入");

            ServerKeySource.Clear();
            Check(!new ServerKeySource().IsReady, "Clear 后应重新变为未就绪");
        }

        private static void KeyDerivationDeterminism()
        {
            // 同输入必然同输出（构建期与运行期一致）
            Check(KeyDerivation.HashHex("abc") == KeyDerivation.HashHex("abc"), "HashHex 不确定");
            Check(KeyDerivation.HashHex("abc") != KeyDerivation.HashHex("abd"), "不同输入得到相同哈希");
            Check(KeyDerivation.HashHex(null) == null, "null 应返回 null");

            // 无上下文：直接 UTF8 字节
            var raw = KeyDerivation.FromString("secret");
            CheckEqual(Utf8("secret"), raw, "无上下文时应直接用 UTF8 字节");

            // 有上下文：走哈希
            var hashed = KeyDerivation.FromString("secret", "v1");
            Check(hashed.Length == 32, "带上下文应派生 32 字节");
            Check(hashed.SequenceEqual(KeyDerivation.FromString("secret", "v1")), "带上下文派生不确定");
            Check(!hashed.SequenceEqual(KeyDerivation.FromString("secret", "v2")), "不同上下文应不同");

            // 空输入
            Check(KeyDerivation.FromString(null) == null, "null 口令应返回 null");
            Check(KeyDerivation.FromString("") == null, "空口令应返回 null");
        }

        private static void KeyChainFallback()
        {
            // 空链：未就绪
            var empty = new KeyChain();
            Check(!empty.IsReady, "空链不应就绪");
            Check(empty.GetKeyBytes() == null, "空链应返回 null");
            Check(empty.SourceAt(0) == null, "越界取来源应返回 null");

            var server = new ServerKeySource();
            var registry = new RegistryKeySource();
            var embedded = new EmbeddedKeySource();
            embedded.SetKey(Utf8("embedded"));

            var chain = new KeyChain().Add(server).Add(registry).Add(embedded);
            Check(chain.Count == 3, "链长度应为 3");

            ServerKeySource.Clear();
            registry.Configure(null);

            // 只有 Embedded 就绪
            var key = chain.GetKeyBytes();
            Check(key != null && chain.Active is EmbeddedKeySource, "应回落到 Embedded");

            // 注册表就绪后胜出
            registry.Configure("registry-key", "v1", false);
            key = chain.GetKeyBytes();
            Check(chain.Active is RegistryKeySource, "Registry 就绪后应胜出");

            // Server 就绪后胜出
            ServerKeySource.SetKey("server-key");
            key = chain.GetKeyBytes();
            Check(chain.Active is ServerKeySource, "Server 就绪后应胜出");

            // 清空 Server 后回落
            ServerKeySource.Clear();
            key = chain.GetKeyBytes();
            Check(chain.Active is RegistryKeySource, "Server 清空后应回落 Registry");

            // Clear 后整条链为空
            chain.Clear();
            Check(chain.Count == 0 && !chain.IsReady, "Clear 后链应为空");
        }

        // ── 内存工具 ──────────────────────────────────────────────

        private static void MemoryHelpers()
        {
            // Clear：null / 空数组安全
            CryptoRuntime.Clear(null);
            CryptoRuntime.Clear(Array.Empty<byte>());

            var buffer = Pattern(32, 14);
            CryptoRuntime.Clear(buffer);
            Check(buffer.All(b => b == 0), "Clear 未清零");

            // 擦 PE 头：非 PE 不擦、不动其它字节
            var notPe = Pattern(64, 15);
            var snapshot = (byte[])notPe.Clone();
            Check(!PeHeaderWiper.WipePinned(notPe), "非 PE 数据不应被擦");
            CheckEqual(snapshot, notPe, "非 PE 数据被改动");

            // 真 PE（MZ 开头）：擦后头 64 字节为 0，尾部保留
            var pe = Pattern(128, 16);
            pe[0] = (byte)'M';
            pe[1] = (byte)'Z';
            var tail = pe.Skip(PeHeaderWiper.DefaultWipeSize).ToArray();

            Check(PeHeaderWiper.WipePinned(pe), "PE 头应被擦");
            Check(pe.Take(PeHeaderWiper.DefaultWipeSize).All(b => b == 0), "PE 头前 64 字节未清零");
            Check(pe.Skip(PeHeaderWiper.DefaultWipeSize).SequenceEqual(tail), "擦头改动了尾部数据");

            // 擦除长度可配置，且不超过数组长度
            var small = new byte[4];
            small[0] = (byte)'M';
            small[1] = (byte)'Z';
            Check(PeHeaderWiper.WipePinned(small, 64), "短数组擦头应成功");
            Check(small.All(b => b == 0), "短数组应全部清零");

            // 太短 / null：返回 false 且不抛
            Check(!PeHeaderWiper.WipePinned(null), "null 应返回 false");
            Check(!PeHeaderWiper.WipePinned(new byte[] { (byte)'M' }), "单字节应返回 false");
        }

        /// <summary>
        /// 同密钥、不同 fileSalt 的 200 个小文件：PBKDF2 只能派生一次。
        ///
        /// 以前 salt 进 PBKDF2，每个文件的缓存键都不同 → 200 次两万轮 = 912ms。
        /// 现在 salt 只做计数器偏移，缓存键就是 key 的 SHA-256 → 一次派生。
        /// 这里同时验证「不同 salt 的密文不同」（salt 没被丢掉）。
        /// </summary>
        private static void AesCtrSameKeyCacheHit()
        {
            var provider = new AesCtrCryptoProvider();
            var key = Utf8("perf-key");
            var plain = Pattern(10, 3);
            const int fileCount = 200;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var cipher = new byte[fileCount][];
            for (var i = 0; i < fileCount; i++)
            {
                cipher[i] = CryptoFileFormat.EncryptCompact(plain, key, provider);
            }
            sw.Stop();

            Debug.Log($"[Unit]   {fileCount} 个小文件（10 字节）加密耗时 {sw.ElapsedMilliseconds}ms");

            // 全部能解回原文
            for (var i = 0; i < fileCount; i++)
            {
                var copy = (byte[])cipher[i].Clone();
                CryptoFileFormat.TryDecryptInPlace(copy, copy.Length, key, provider, out _);
                var body = copy.Skip(CryptoFileFormat.CompactHeaderSize).ToArray();
                CheckEqual(plain, body, $"第 {i} 个文件解不回原文");
            }

            // salt 不同 → 密文不同（否则就是 salt 没起作用、流密码复用）
            var dup = false;
            for (var i = 1; i < fileCount && !dup; i++)
            {
                dup = cipher[i].SequenceEqual(cipher[0]);
            }
            Check(!dup, "不同 salt 的密文完全相同（salt 没起作用）");

            // 一次派生 ~7ms；200 次就是 1.4s。留足余量：超过 500ms 视为缓存没命中。
            Check(sw.ElapsedMilliseconds < 500,
                $"{fileCount} 个小文件耗时 {sw.ElapsedMilliseconds}ms，派生缓存没命中");
        }

        /// <summary>
        /// AES-CTR 的派生密钥缓存有上限（8 条），淘汰最久未用并清零。
        /// 这里验证：超过上限后仍能正确加解密（淘汰不会把正在用的密钥弄坏），
        /// 且淘汰后的结果与不缓存时一致。
        /// </summary>
        private static void AesCtrCacheBound()
        {
            var provider = new AesCtrCryptoProvider();
            var plain = Pattern(64, 17);

            var results = new List<byte[]>();
            for (var i = 0; i < 12; i++)
            {
                var key = Utf8("cache-key-" + i);
                var buffer = (byte[])plain.Clone();
                provider.Transform(buffer, 0, buffer.Length, 0, key);
                results.Add(buffer);
            }

            // 前 4 个已被淘汰，重新用同样输入应得到同样结果（派生是确定的）
            for (var i = 0; i < 4; i++)
            {
                var key = Utf8("cache-key-" + i);
                var buffer = (byte[])plain.Clone();
                provider.Transform(buffer, 0, buffer.Length, 0, key);
                CheckEqual(results[i], buffer, $"第 {i} 个密钥被淘汰后结果变了（缓存淘汰破坏了正确性）");
            }

            // 回环一次：12 个密钥都用过之后，任何一次解密都应还原
            var key7 = Utf8("cache-key-7");
            var decrypted = (byte[])results[7].Clone();
            provider.Transform(decrypted, 0, decrypted.Length, 0, key7);
            CheckEqual(plain, decrypted, "缓存回环后解密失败");
        }

        /// <summary>
        /// 旧派生（性能优化前：salt 进 PBKDF2、counter 从 0 起）的产物仍能解开。
        ///
        /// 磁盘上可能还有旧构建产物（StreamingAssets 内置 DLL、上一版服务器包），
        /// 解密端先试新方案，解出来不是 PE/UnityFS 再用 TryTransformLegacy 试一次。
        /// 这里手工用旧派生加密一份数据，验证回退路径能把原文还原。
        /// </summary>
        private static void AesCtrLegacyCompat()
        {
            var provider = new AesCtrCryptoProvider();
            var key = Utf8("legacy-compat-key");
            var plain = Pattern(200, 41);
            var fileSalt = 0x1234567;

            // 手工用旧派生加密：PBKDF2(mixed, "ACRCTR" + mixed)，counter 从 2（头长 32/16）起
            // mixed = key 末尾拼 4 字节 fileSalt（与 CryptoFileFormat.MixKey 一致）
            var mixed = new byte[key.Length + 4];
            key.CopyTo(mixed, 0);
            mixed[key.Length] = (byte)fileSalt;
            mixed[key.Length + 1] = (byte)(fileSalt >> 8);
            mixed[key.Length + 2] = (byte)(fileSalt >> 16);
            mixed[key.Length + 3] = (byte)(fileSalt >> 24);
            byte[] legacyCipher;
            try
            {
                var salt = new byte[6 + mixed.Length];
                Encoding.ASCII.GetBytes("ACRCTR").CopyTo(salt, 0);
                mixed.CopyTo(salt, 6);

                using var kdf = new System.Security.Cryptography.Rfc2898DeriveBytes(
                    mixed, salt, 20000, System.Security.Cryptography.HashAlgorithmName.SHA256);
                var aesKey = kdf.GetBytes(32);

                // 自描述头 + 密文
                legacyCipher = new byte[32 + plain.Length];
                Encoding.ASCII.GetBytes("ACR1").CopyTo(legacyCipher, 0);
                legacyCipher[4] = provider.AlgorithmId;
                BitConverter.GetBytes(fileSalt).CopyTo(legacyCipher, 5);
                BitConverter.GetBytes(plain.Length).CopyTo(legacyCipher, 9);
                Buffer.BlockCopy(plain, 0, legacyCipher, 32, plain.Length);

                using var aes = System.Security.Cryptography.Aes.Create();
                aes.Mode = System.Security.Cryptography.CipherMode.ECB;
                aes.Padding = System.Security.Cryptography.PaddingMode.None;
                aes.Key = aesKey;
                using var enc = aes.CreateEncryptor();

                var cb = new byte[16];
                var ks = new byte[16];
                var counter = 2UL;
                for (var pos = 0; pos < plain.Length; pos += 16)
                {
                    for (var i = 0; i < 8; i++) cb[i] = (byte)(counter >> ((7 - i) * 8));
                    for (var i = 8; i < 16; i++) cb[i] = 0;
                    enc.TransformBlock(cb, 0, 16, ks, 0);
                    var run = Math.Min(16, plain.Length - pos);
                    for (var i = 0; i < run; i++) legacyCipher[32 + pos + i] ^= ks[i];
                    counter++;
                }
            }
            finally
            {
                CryptoRuntime.Clear(mixed);
            }

            // DecryptToBody 是就地解密（会改写传入的数组），留一份原文给回退用
            var original = (byte[])legacyCipher.Clone();

            // 新方案解出来不是原文（证明真的走了回退）
            var fresh = CryptoRuntime.DecryptToBody(legacyCipher, key, provider);
            Check(!fresh.SequenceEqual(plain), "新方案居然解开了旧派生产物（测试构造有误？）");

            // 旧派生回退能还原
            var copy = (byte[])original.Clone();
            Check(CryptoRuntime.TryDecryptToBodyLegacy(copy, key, provider), "旧派生回退返回 false");
            var legacyBody = copy.Skip(CryptoFileFormat.HeaderSize).ToArray();
            CheckEqual(plain, legacyBody, "旧派生回退解不回原文");

            // 用新派生的产物不会误触发回退：新方案直接解对
            var encrypted = CryptoFileFormat.Encrypt(plain, key, provider, 0x7654321);
            var body = CryptoRuntime.DecryptToBody(encrypted, key, provider);
            CheckEqual(plain, body, "新派生产物解不回原文");
        }
    }
}
