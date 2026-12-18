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
        /// </summary>
        /// <param name="dllDir">编译产物目录</param>
        /// <param name="assemblyNames">需要混淆的程序集名（不含 .dll）</param>
        /// <returns>是否执行了混淆</returns>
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

            // 防重复混淆。
            //
            // 混淆是原地覆盖源目录的，而 CompileDll 每次都会重写源 DLL
            // （时间戳变、内容却可能已经是上一轮混淆过的）。不做判重的话
            // 每打包一次就在混淆产物上再叠一层，类型名越滚越乱。
            //
            // 判据用「源 DLL 内容哈希」而不是时间戳：哈希相同就说明
            // 这次编译产出与上次被混淆时一模一样，再混淆就是重复劳动。
            // 标记里存的是「混淆后」的产物哈希。源目录里的 DLL 与它相同
            // 就说明当前就是混淆产物，不必再混淆。
            //
            // 标记放在 Library/Obfuz 下而不是 dllDir：CompileDll 会重建输出目录，
            // 放在那儿每次都会被清掉，判重形同虚设。
            var stamp = Path.Combine("Library", "Obfuz", "hotupdate-obfuscated.md5");
            Directory.CreateDirectory(Path.GetDirectoryName(stamp));
            var currentHash = HashFiles(dllDir, existing);
            if (File.Exists(stamp) && File.ReadAllText(stamp) == currentHash)
            {
                Debug.Log("[Obfuscate] 产物已是混淆过的版本，跳过");
                return false;
            }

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

                    File.Copy(src, Path.Combine(dllDir, name + ".dll"), true);
                    count++;
                }

                if (count > 0)
                {
                    // 记下混淆后的产物哈希，供下次判重
                    File.WriteAllText(stamp, HashFiles(dllDir, existing));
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

        /// <summary>把若干 DLL 的字节拼起来算一个哈希，用于判断产物是否与上次一致。</summary>
        private static string HashFiles(string dir, string[] names)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            foreach (var name in names.OrderBy(n => n))
            {
                var bytes = File.ReadAllBytes(Path.Combine(dir, name + ".dll"));
                md5.TransformBlock(bytes, 0, bytes.Length, null, 0);
            }

            md5.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return BitConverter.ToString(md5.Hash).Replace("-", "");
        }

        private static bool HasGeneratedVm()
        {
            return AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetType(VmTypeName) != null);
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
