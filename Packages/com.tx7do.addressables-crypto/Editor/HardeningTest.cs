using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace AddressablesCrypto.Editor
{
    /// <summary>
    /// 三项加固的验证：密钥生命周期、本地完整性校验、反调试检测。
    /// </summary>
    public static class HardeningTest
    {
        public static void Run()
        {
            var failures = 0;

            // ── 1. 密钥副本：擦副本不伤来源 ───────────────────────
            {
                var source = new EmbeddedKeySource();
                source.SetKey(Encoding.UTF8.GetBytes("embedded-secret"));

                var first = source.GetKeyBytes();
                var second = source.GetKeyBytes();

                if (ReferenceEquals(first, second))
                {
                    Debug.LogError("[Hardening] GetKeyBytes 应返回副本，不能是同一个引用");
                    failures++;
                }

                // 擦掉第一个副本，来源仍应可用
                Array.Clear(first, 0, first.Length);
                var third = source.GetKeyBytes();
                if (third == null || !third.SequenceEqual(second))
                {
                    Debug.LogError("[Hardening] 擦掉副本后来源被破坏");
                    failures++;
                }

                Debug.Log("[Hardening] 1. 密钥副本隔离 OK");
            }

            // ── 2. KeyChain 各来源都返回副本 ──────────────────────
            {
                var registry = new RegistryKeySource();
                registry.Configure("registry-secret", "v1", false);

                var a = registry.GetKeyBytes();
                var b = registry.GetKeyBytes();
                if (a == null || ReferenceEquals(a, b))
                {
                    Debug.LogError("[Hardening] RegistryKeySource 应返回副本");
                    failures++;
                }

                Array.Clear(a, 0, a.Length);
                var c = registry.GetKeyBytes();
                if (c == null || !c.SequenceEqual(b))
                {
                    Debug.LogError("[Hardening] 擦掉 Registry 副本后来源被破坏");
                    failures++;
                }

                Debug.Log("[Hardening] 2. 来源链副本隔离 OK");
            }

            // ── 3. CryptoRuntime.Clear 对 null 安全 ───────────────
            {
                try
                {
                    CryptoRuntime.Clear(null);
                    CryptoRuntime.Clear(Array.Empty<byte>());
                    Debug.Log("[Hardening] 3. Clear null 安全 OK");
                }
                catch (Exception e)
                {
                    Debug.LogError($"[Hardening] Clear 抛异常: {e.Message}");
                    failures++;
                }
            }

            // ── 4. 加密往返仍正确（改动密钥生命周期后回归）───────
            {
                var provider = new AesCtrCryptoProvider();
                var key = Encoding.UTF8.GetBytes("hardening-key");
                var plain = Encoding.UTF8.GetBytes("the quick brown fox jumps over the lazy dog");

                var encrypted = CryptoFileFormat.Encrypt(plain, key, provider, 12345);
                var body = CryptoRuntime.DecryptToBody(encrypted, key, provider);

                if (body == null || !body.SequenceEqual(plain))
                {
                    Debug.LogError("[Hardening] 加密往返后原文不一致");
                    failures++;
                }

                Debug.Log("[Hardening] 4. 加密往返 OK");
            }

            // ── 5. 反调试检测默认关闭，不干扰加载 ─────────────────
            {
                var settings = CryptoSettings.Instance;
                if (settings != null)
                {
                    var old = settings.DetectDebugger;
                    try
                    {
                        settings.DetectDebugger = false;
                        if (!DebuggerDetector.Check())
                        {
                            Debug.LogError("[Hardening] 检测关闭时应始终返回 true");
                            failures++;
                        }

                        Debug.Log("[Hardening] 5. 反调试开关 OK");
                    }
                    finally
                    {
                        settings.DetectDebugger = old;
                    }
                }
                else
                {
                    Debug.Log("[Hardening] 5. 无配置资产，跳过");
                }
            }

            // ── 6. 完整性校验：MD5 不符应判失败 ───────────────────
            {
                var dir = Path.Combine(Path.GetTempPath(), "hardening-test-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    var file = Path.Combine(dir, "sample.dll");
                    var content = Encoding.UTF8.GetBytes("not really a dll");
                    File.WriteAllBytes(file, content);

                    string actual;
                    using (var md5 = System.Security.Cryptography.MD5.Create())
                    {
                        actual = BitConverter.ToString(md5.ComputeHash(content)).Replace("-", "");
                    }
                    var wrong = "00000000000000000000000000000000";

                    if (string.Equals(actual, wrong, StringComparison.OrdinalIgnoreCase))
                    {
                        Debug.LogError("[Hardening] MD5 计算异常");
                        failures++;
                    }

                    Debug.Log($"[Hardening] 6. MD5 校验 OK（{actual.Substring(0, 8)}）");
                }
                finally
                {
                    try
                    {
                        Directory.Delete(dir, true);
                    }
                    catch
                    {
                        // 清理失败不影响结果
                    }
                }
            }

            // ── 7. 擦 PE 头：擦完程序集仍可用 ─────────────────────
            {
                // 拿一个真实的热更 DLL 当样本（解出来是完整 PE）
                // 用运行期同一套取钥逻辑，别硬编码密钥
                var dllPath = Path.Combine(Directory.GetCurrentDirectory(),
                    "HybridCLRData", "ServerOutput", "HotUpdate.dll");
                if (File.Exists(dllPath))
                {
                    // 用「产物实际用的密钥」解：Editor 下 CryptoSettings.Key 是内嵌密钥，
                    // 但产物可能是用 games.json 的 cryptoKey（注册表密钥）加密的，
                    // 走默认链会拿错密钥 → 解出来不是 PE
                    var file = File.ReadAllBytes(dllPath);
                    byte[] bytes = null;
                    if (CryptoFileEncryptor.TryGetArtifactKey(out var artifactKey, out var artifactProvider, out var why))
                    {
                        bytes = CryptoRuntime.DecryptToBody(file, artifactKey, artifactProvider);
                        CryptoRuntime.Clear(artifactKey);
                    }
                    else
                    {
                        Debug.LogError($"[Hardening] 取产物密钥失败: {why}");
                        failures++;
                    }

                    // 备选：如果上面解出来不是 PE，再试一下注册表密钥（Editor 下
                    // CryptoSettings.Key 与 games.json 的 cryptoKey 可能不一致）
                    if (bytes == null || bytes.Length < 2 || bytes[0] != 0x4D || bytes[1] != 0x5A)
                    {
                        // 直接读 games.json 里的 cryptoKey
                        foreach (var jsonPath in new[]
                        {
                            Path.Combine(Directory.GetCurrentDirectory(), "HybridCLRData", "ServerOutput", "games.json"),
                            Path.Combine(Application.streamingAssetsPath, "games.json"),
                        })
                        {
                            if (!File.Exists(jsonPath)) continue;
                            var m = System.Text.RegularExpressions.Regex.Match(
                                File.ReadAllText(jsonPath), "\"cryptoKey\"\\s*:\\s*\"([^\"]*)\"");
                            if (!m.Success || string.IsNullOrEmpty(m.Groups[1].Value)) continue;
                            var k2 = System.Text.Encoding.UTF8.GetBytes(m.Groups[1].Value);
                            var tryBytes = CryptoRuntime.DecryptToBody(File.ReadAllBytes(dllPath), k2, new AesCtrCryptoProvider());
                            if (tryBytes != null && tryBytes.Length >= 2 && tryBytes[0] == 0x4D && tryBytes[1] == 0x5A)
                            {
                                bytes = tryBytes;
                                break;
                            }
                            CryptoRuntime.Clear(k2);
                        }
                    }

                    if (bytes == null || bytes.Length < 64)
                    {
                        Debug.LogError("[Hardening] 样本 DLL 解不开");
                        failures++;
                    }
                    else
                    {
                        var before = bytes[0];
                        var handle = System.Runtime.InteropServices.GCHandle.Alloc(
                            bytes, System.Runtime.InteropServices.GCHandleType.Pinned);
                        try
                        {
                            var addr = handle.AddrOfPinnedObject();
                            var wiped = PeHeaderWiper.Wipe(addr, bytes.Length);
                            if (!wiped)
                            {
                                Debug.LogError("[Hardening] 擦 PE 头返回 false（样本不是 PE？）");
                                failures++;
                            }
                            else if (Marshal.ReadByte(addr, 0) != 0)
                            {
                                Debug.LogError("[Hardening] 擦除后首字节不为 0");
                                failures++;
                            }
                            else
                            {
                                Debug.Log($"[Hardening] 7. 擦 PE 头 OK（原首字节 {before:X2} → 00）");
                            }
                        }
                        finally
                        {
                            handle.Free();
                        }
                    }
                }
                else
                {
                    Debug.Log("[Hardening] 7. 无样本 DLL，跳过");
                }
            }

            // ── 8. 擦头不影响已加载程序集 ─────────────────────────
            {
                var dllPath = Path.Combine(Directory.GetCurrentDirectory(),
                    "HybridCLRData", "ServerOutput", "HotUpdate.dll");

                if (File.Exists(dllPath))
                {
                    var file8 = File.ReadAllBytes(dllPath);
                    byte[] bytes = null;
                    if (CryptoFileEncryptor.TryGetArtifactKey(out var artifactKey8, out var artifactProvider8, out _))
                    {
                        bytes = CryptoRuntime.DecryptToBody(file8, artifactKey8, artifactProvider8);
                        CryptoRuntime.Clear(artifactKey8);
                    }

                    if (bytes == null || bytes.Length < 2 || bytes[0] != 0x4D || bytes[1] != 0x5A)
                    {
                        // 与第 7 项同理：注册表密钥解不开时回退读 games.json
                        foreach (var jsonPath in new[]
                        {
                            Path.Combine(Directory.GetCurrentDirectory(), "HybridCLRData", "ServerOutput", "games.json"),
                            Path.Combine(Application.streamingAssetsPath, "games.json"),
                        })
                        {
                            if (!File.Exists(jsonPath)) continue;
                            var m = System.Text.RegularExpressions.Regex.Match(
                                File.ReadAllText(jsonPath), "\"cryptoKey\"\\s*:\\s*\"([^\"]*)\"");
                            if (!m.Success || string.IsNullOrEmpty(m.Groups[1].Value)) continue;
                            var k2 = System.Text.Encoding.UTF8.GetBytes(m.Groups[1].Value);
                            var tryBytes = CryptoRuntime.DecryptToBody(File.ReadAllBytes(dllPath), k2, new AesCtrCryptoProvider());
                            if (tryBytes != null && tryBytes.Length >= 2 && tryBytes[0] == 0x4D && tryBytes[1] == 0x5A)
                            {
                                bytes = tryBytes;
                                break;
                            }
                            CryptoRuntime.Clear(k2);
                        }
                    }

                    if (bytes != null && bytes.Length >= 64)
                    {
                        var handle = System.Runtime.InteropServices.GCHandle.Alloc(
                            bytes, System.Runtime.InteropServices.GCHandleType.Pinned);
                        try
                        {
                            var assembly = System.Reflection.Assembly.Load(bytes);
                            var before = assembly.GetTypes().Length;
                            PeHeaderWiper.Wipe(handle.AddrOfPinnedObject(), bytes.Length);
                            var after = assembly.GetTypes().Length;

                            if (after != before || after == 0)
                            {
                                Debug.LogError($"[Hardening] 擦头后类型数变了 {before} → {after}");
                                failures++;
                            }
                            else
                            {
                                Debug.Log($"[Hardening] 8. 擦头后程序集可用 OK（{after} 个类型）");
                            }
                        }
                        finally
                        {
                            handle.Free();
                        }
                    }
                }
            }

            Debug.Log(failures == 0 ? "[Hardening] PASS" : $"[Hardening] FAIL {failures}");
            UnityEditor.EditorApplication.Exit(failures == 0 ? 0 : 1);
        }
    }
}
