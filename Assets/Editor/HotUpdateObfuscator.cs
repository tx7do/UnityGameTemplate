using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Obfuz;
using Obfuz.Settings;
using UnityEditor;
using UnityEngine;

namespace EditorTools
{
    /// <summary>
    /// 热更 DLL 的 Obfuz 混淆（可选，默认关闭）。
    ///
    /// 位置：编译产物目录里原地混淆，必须在拷贝到 StreamingAssets / 服务器输出之前，
    /// 且必须在 MD5 计算之前（混淆改变内容）。
    ///
    /// 与加密的关系：混淆在前、加密在后，二者互补。
    /// 混淆让反编译出来的符号与逻辑不可读，加密让文件本身打不开。
    /// 只做加密不做混淆，攻击者拿到明文 DLL 后符号是完整的，改起来毫无门槛。
    ///
    /// 关闭时是纯透传，与未装 Obfuz 的行为一致。
    /// </summary>
    public static class HotUpdateObfuscator
    {
        private const string VmTypeName = "Obfuz.EncryptionVM.GeneratedEncryptionVirtualMachine";

        /// <summary>
        /// 准备 Obfuz 配置（首次使用、以及 AOT 裁剪阶段都要先调）。
        /// </summary>
        /// <returns>是否已开启混淆</returns>
        public static bool Prepare()
        {
            if (!AddressablesCrypto.CryptoSettings.IsActive)
            {
                return false;
            }

            if (!AddressablesCrypto.CryptoSettings.Instance.ObfuscateHotUpdateDlls)
            {
                return false;
            }

            var settings = ObfuzSettings.Instance;
            EnsureDefaults(settings);

            // Obfuz.Runtime 是 AOT 侧提供的运行时支撑，不混淆最省事：
            // 混淆它会让所有引用方（Assembly-CSharp 等）都要登记，
            // 热更只混淆业务程序集就够。
            settings.assemblySettings.obfuscateObfuzRuntime = false;

            // 构建期的 IPostBuildPlayerScriptDLLs 钩子也读这份配置，
            // 只补内存不落盘的话钩子会空引用
            ObfuzSettings.Save();
            return true;
        }

        /// <summary>
        /// 混淆目录下所有热更 DLL。
        ///
        /// 返回值语义：
        /// - false：未开启混淆 / 无法执行（配置关、目标 DLL 不存在、VM 未编译）
        /// - true ：产物已是混淆过的（判重跳过，或本次确实混淆了）
        /// </summary>
        /// <param name="dllDir">编译产物目录</param>
        /// <param name="assemblyNames">需要混淆的程序集名（不含 .dll）</param>
        /// <returns>产物是否处于混淆态</returns>
        public static bool Obfuscate(string dllDir, IEnumerable<string> assemblyNames)
        {
            if (!Prepare())
            {
                Debug.Log("[Obfuscate] 跳过混淆：未开启");
                return false;
            }

            var settings = ObfuzSettings.Instance;

            // Obfuz 的加密虚拟机与密钥文件是必需的前置产物，缺失时按默认路径生成
            if (!File.Exists(settings.encryptionVMSettings.codeOutputPath))
            {
                Debug.Log("[Obfuscate] 生成加密虚拟机代码");
                Obfuz.Unity.ObfuzMenu.GenerateEncryptionVM();
            }

            if (!File.Exists(settings.secretSettings.staticSecretKeyOutputPath))
            {
                Debug.Log("[Obfuscate] 生成 Obfuz 密钥文件");
                Obfuz.Unity.ObfuzMenu.SaveSecretFile();
            }

            // 生成物必须已编译进程序集，否则混淆器找不到该类型
            if (!HasGeneratedVm())
            {
                Debug.LogWarning("[Obfuscate] 加密虚拟机代码尚未编译，本次跳过；" +
                                 "再执行一次打包即可");
                return false;
            }

            var names = assemblyNames.Where(n => !string.IsNullOrEmpty(n)).Distinct().ToArray();
            var existing = names.Where(n => File.Exists(Path.Combine(dllDir, n + ".dll"))).ToArray();
            if (existing.Length == 0)
            {
                Debug.LogWarning($"[Obfuscate] 跳过混淆：{dllDir} 下找不到目标 DLL");
                return false;
            }

            // 逐 DLL 追踪混淆状态与干净的同平台 Player DLL 备份：
            // - 若某个 DLL 当前哈希与上次混淆后哈希一致，说明增量 CompileDll 未重写它（它仍是上次混淆产物）；
            //   当所有 DLL 都未变且 mapping 存在时直接跳过；
            //   若有其他 DLL 变了需要重跑混淆，则先从 Library/Obfuz/clean-<tag>/ 还原干净的同平台 Player DLL，
            //   绝不拿带 UNITY_EDITOR 宏的 Library/ScriptAssemblies 覆盖，也绝不对已混淆 DLL 二次混淆。
            var tag = DirTag(dllDir);
            var stateDir = Path.Combine("Library", "Obfuz");
            var cleanDir = Path.Combine(stateDir, "clean-" + tag);
            Directory.CreateDirectory(stateDir);
            Directory.CreateDirectory(cleanDir);

            var allAlreadyObfuscated = true;
            foreach (var name in existing)
            {
                var dllPath = Path.Combine(dllDir, name + ".dll");
                var stampPath = Path.Combine(stateDir, $"obf-{tag}-{name}.md5");
                var cleanPath = Path.Combine(cleanDir, name + ".dll");
                var currentHash = HashFile(dllPath);
                var matchesLastObf = File.Exists(stampPath) && File.ReadAllText(stampPath) == currentHash;

                if (!matchesLastObf)
                {
                    allAlreadyObfuscated = false;
                    // 这是刚由 CompileDll 产出的干净同平台 Player DLL，留一份备份
                    File.Copy(dllPath, cleanPath, true);
                }
            }

            var mappingPath = Path.Combine(Directory.GetCurrentDirectory(), "Assets", "Obfuz", "SymbolObfus", "symbol-mapping.xml");
            if (allAlreadyObfuscated && File.Exists(mappingPath))
            {
                Debug.Log("[Obfuscate] 所有热更 DLL 均为最新混淆产物，跳过");
                return true;
            }

            // 需要重新混淆：把尚未重编的已混淆 DLL 还原为干净的同平台 Player 备份，防止二次混淆
            foreach (var name in existing)
            {
                var dllPath = Path.Combine(dllDir, name + ".dll");
                var stampPath = Path.Combine(stateDir, $"obf-{tag}-{name}.md5");
                var cleanPath = Path.Combine(cleanDir, name + ".dll");
                var currentHash = HashFile(dllPath);
                if (File.Exists(stampPath) && File.ReadAllText(stampPath) == currentHash)
                {
                    if (!File.Exists(cleanPath))
                    {
                        Debug.LogError($"[Obfuscate] {name}.dll 已是混淆产物但缺少干净备份 {cleanPath}，拒绝二次混淆");
                        return false;
                    }
                    File.Copy(cleanPath, dllPath, true);
                }
            }

            // 删掉旧 mapping 再混淆。
            //
            // Obfuz 的 RenameRecordMap 在混淆前会 LoadXmlMappingFile 把旧映射读进来，
            // 于是它是「增量」的：旧名 → 新名 → 再变。多跑几轮，mapping 里就会
            // 出现 fullName="$b.$G" 这种「已是混淆名」的条目，而 DLL 里的类型
            // 名与 mapping 里 GameMain 那条也对不上（入口名反射会失败）。
            // 每次从零开始，mapping 与产物才永远一致。
            //
            // 必须在 FromObfuzSettings 之前：它可能已经把 mapping 读进内存了。
            DeleteOldMapping(settings);

            var builder = ObfuscatorBuilder.FromObfuzSettings(
                settings, EditorUserBuildSettings.activeBuildTarget, true, true);

            // dllDir 优先；其余路径供解析 Obfuz.Runtime 与基础库
            builder.InsertTopPriorityAssemblySearchPaths(new List<string>
            {
                dllDir,
                Path.Combine(Directory.GetCurrentDirectory(), "Library", "ScriptAssemblies"),
                Path.Combine(EditorApplication.applicationContentsPath, "Managed"),
                Path.Combine(EditorApplication.applicationContentsPath, "Tools", "BuildPipeline"),
            });

            var facade = builder.CoreSettingsFacade;
            var original = facade.assembliesToObfuscate.ToArray();
            var outputDir = facade.obfuscatedAssemblyOutputPath;

            try
            {
                facade.assembliesToObfuscate.Clear();
                facade.assembliesToObfuscate.AddRange(existing);

                builder.Build().Run();

                var count = 0;
                foreach (var name in existing)
                {
                    var src = Path.Combine(outputDir, name + ".dll");
                    if (!File.Exists(src))
                    {
                        Debug.LogWarning($"[Obfuscate] 未产出 {name}.dll，跳过");
                        continue;
                    }

                    var dst = Path.Combine(dllDir, name + ".dll");
                    File.Copy(src, dst, true);
                    File.WriteAllText(Path.Combine(stateDir, $"obf-{tag}-{name}.md5"), HashFile(dst));
                    count++;
                }

                Debug.Log($"[Obfuscate] 已混淆 {count} 个热更 DLL");
                return count > 0;
            }
            finally
            {
                facade.assembliesToObfuscate.Clear();
                facade.assembliesToObfuscate.AddRange(original);
            }
        }

        private static string HashFile(string path)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            var bytes = File.ReadAllBytes(path);
            return BitConverter.ToString(md5.ComputeHash(bytes)).Replace("-", "");
        }

        private static bool HasGeneratedVm()
        {
            return AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetType(VmTypeName) != null);
        }

        /// <summary>目录短标识，用于给判重标记文件命名（不同目录互不干扰）。</summary>
        private static string DirTag(string dir)
        {
            var full = Path.GetFullPath(dir);
            using var md5 = System.Security.Cryptography.MD5.Create();
            var hash = md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(full));
            return BitConverter.ToString(hash, 0, 6).Replace("-", "");
        }

        /// <summary>
        /// 删掉上一次混淆的 mapping 文件。
        ///
        /// Obfuz 的 RenameRecordMap 会先加载旧 mapping，在旧名基础上再改名，
        /// 多轮下来 mapping 与 DLL 就对不上（入口名反射失败）。
        /// 删了才能保证每次 mapping 与产物一致。
        /// </summary>
        private static void DeleteOldMapping(ObfuzSettings settings)
        {
            try
            {
                var sym = settings.symbolObfusSettings;
                if (sym == null)
                {
                    return;
                }

                foreach (var file in new[] { sym.symbolMappingFile, sym.debugSymbolMappingFile })
                {
                    if (!string.IsNullOrEmpty(file) && File.Exists(file))
                    {
                        File.Delete(file);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Obfuscate] 删除旧 mapping 失败: {e.Message}");
            }
        }

        /// <summary>
        /// 首次使用时 Obfuz 的配置字段全是 null，直接调 FromObfuzSettings 会空引用。
        /// 这里给缺失的字段补默认值。
        /// </summary>
        private static void EnsureDefaults(object settings)
        {
            var fields = settings.GetType().GetFields(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);

            foreach (var field in fields)
            {
                // 数组字段默认给空数组，Obfuz 内部会直接 ToList()
                if (field.FieldType.IsArray && field.GetValue(settings) == null)
                {
                    field.SetValue(settings, Array.CreateInstance(field.FieldType.GetElementType(), 0));
                    continue;
                }

                if (field.FieldType.IsValueType || field.GetValue(settings) != null)
                {
                    continue;
                }

                if (typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType))
                {
                    field.SetValue(settings, ScriptableObject.CreateInstance(field.FieldType));
                }
                else if (field.FieldType.IsClass && field.FieldType.GetConstructor(Type.EmptyTypes) != null)
                {
                    var nested = Activator.CreateInstance(field.FieldType);
                    field.SetValue(settings, nested);
                    EnsureDefaults(nested);
                }
            }
        }
    }
}
