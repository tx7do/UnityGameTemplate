using System.IO;
using System.Text;
using UnityEngine;

namespace EditorTools
{
    /// <summary>
    /// 入口名保护的验证：清单里存的是混淆名，按混淆名能反射到入口。
    ///
    /// 同时也验证「服务端密钥」这条链在 Unity 端能走通（注入 → 取用）。
    /// </summary>
    public static class EntryNameTest
    {
        public static void Run()
        {
            var failures = 0;

            // ── 1. 映射表能查出入口的混淆名 ───────────────────────
            {
                var mapping = ObfuzMappingReader.DefaultMappingPath;
                if (!File.Exists(mapping))
                {
                    Debug.Log("[EntryName] 1. 映射表不存在（未开混淆），跳过");
                }
                else
                {
                    var (typeName, methodName) =
                        ObfuzMappingReader.ResolveEntry("HotUpdate.Home.GameMain", "Run");

                    Debug.Log($"[EntryName] 1. 入口解析: GameMain → {typeName}, Run → {methodName}");

                    if (typeName == "HotUpdate.Home.GameMain")
                    {
                        Debug.LogError("[EntryName] 入口类名没被改名（混淆没生效？）");
                        failures++;
                    }

                    if (methodName == "Run")
                    {
                        Debug.LogError("[EntryName] 入口方法名没被改名（混淆没生效？）");
                        failures++;
                    }
                }
            }

            // ── 2. 清单里确实是混淆名 ─────────────────────────────
            {
                var registryPath = Path.Combine("HybridCLRData", "ServerOutput", "games.json");
                if (!File.Exists(registryPath))
                {
                    Debug.Log("[EntryName] 2. 无打包产物，跳过");
                }
                else
                {
                    var registry = JsonUtility.FromJson<Main.Games.GameRegistry>(
                        File.ReadAllText(registryPath));
                    var entry = registry.games[0];

                    Debug.Log($"[EntryName] 2. 清单入口: {entry.entryClass}::{entry.entryMethod}");

                    if (entry.entryClass == "HotUpdate.Home.GameMain")
                    {
                        Debug.LogError("[EntryName] 清单里还是真名，保护没生效");
                        failures++;
                    }
                }
            }

            // ── 3. 按混淆名能反射到入口 ───────────────────────────
            {
                var dir = Path.GetFullPath("HybridCLRData/ServerOutput");
                var registryPath = Path.Combine(dir, "games.json");
                var dllPath = Path.Combine(dir, "HotUpdate.dll");

                if (File.Exists(registryPath) && File.Exists(dllPath))
                {
                    var registry = JsonUtility.FromJson<Main.Games.GameRegistry>(
                        File.ReadAllText(registryPath));
                    var entry = registry.games[0];

                    // 用「产物实际用的密钥」解：Editor 下 CryptoSettings.Key 与
                    // games.json 里的 cryptoKey 可能不一致（切配置 / 只重打一半时），
                    // 走默认链会拿错密钥 → 解出来不是 PE，Assembly.Load 抛
                    // BadImageFormatException。
                    byte[] plain = null;
                    if (AddressablesCrypto.Editor.CryptoFileEncryptor.TryGetArtifactKey(
                        out var artifactKey, out var artifactProvider, out _))
                    {
                        plain = AddressablesCrypto.CryptoRuntime.DecryptToBody(
                            File.ReadAllBytes(dllPath), artifactKey, artifactProvider);
                        AddressablesCrypto.CryptoRuntime.Clear(artifactKey);
                    }

                    if (plain == null)
                    {
                        plain = AddressablesCrypto.CryptoRuntime.DecryptToBody(
                            File.ReadAllBytes(dllPath));
                    }

                    var asm = System.Reflection.Assembly.Load(plain);

                    var type = asm.GetType(entry.entryClass);
                    var method = type?.GetMethod(entry.entryMethod);

                    Debug.Log($"[EntryName] 3. 反射 {entry.entryClass}::{entry.entryMethod} " +
                              $"类型={type != null} 方法={method != null}");

                    if (method == null)
                    {
                        Debug.LogError("[EntryName] 按混淆名反射不到入口");
                        failures++;
                    }
                }
            }

            // ── 4. 服务端密钥：注入 → 取用 ────────────────────────
            {
                AddressablesCrypto.ServerKeySource.Clear();
                AddressablesCrypto.ServerKeySource.SetKey("server-secret-1");

                var key = new AddressablesCrypto.ServerKeySource().GetKeyBytes();
                if (key == null || key.Length == 0)
                {
                    Debug.LogError("[EntryName] 服务端密钥注入后取不到");
                    failures++;
                }
                else
                {
                    Debug.Log($"[EntryName] 4. 服务端密钥注入 OK（{key.Length} 字节）");
                }

                // 换一把密钥应得到不同结果
                var first = key;
                AddressablesCrypto.ServerKeySource.SetKey("server-secret-2");
                var second = new AddressablesCrypto.ServerKeySource().GetKeyBytes();

                if (first != null && second != null && first.Length == second.Length
                    && first[0] == second[0] && first[1] == second[1])
                {
                    Debug.LogWarning("[EntryName] 换密钥后前两字节相同（可能巧合，不判失败）");
                }

                AddressablesCrypto.ServerKeySource.Clear();
            }

            Debug.Log(failures == 0 ? "[EntryName] PASS" : $"[EntryName] FAIL {failures}");
            UnityEditor.EditorApplication.Exit(failures == 0 ? 0 : 1);
        }
    }
}
