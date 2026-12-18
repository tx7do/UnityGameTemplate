using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;

namespace EditorTools
{
    /// <summary>
    /// 读 Obfuz 的符号映射表（symbol-mapping.xml），把「原名 → 混淆名」查出来。
    ///
    /// 用途：入口类/入口方法在混淆后改了名，容器要按**混淆名**反射调用，
    /// 而 games.json 是构建期生成的 —— 所以在构建期把混淆名查出来写进清单。
    ///
    /// 这样清单里不再出现 "HotUpdate.Game.GameMain" 这样的真名，
    /// 攻击者从 games.json 看不到入口叫什么。
    ///
    /// 注意：映射表是 Obfuz 的**输入**（保证改名稳定），不能删。
    /// 它不入库（见 .gitignore），但构建时一定在。
    /// </summary>
    public static class ObfuzMappingReader
    {
        /// <summary>Obfuz 映射表默认位置（与 Obfuz.asset 的 symbolMappingFile 一致）。</summary>
        public const string DefaultMappingPath = "Assets/Obfuz/SymbolObfus/symbol-mapping.xml";

        /// <summary>
        /// 查某个类型名的混淆后全名。
        /// </summary>
        /// <returns>混淆后的全名；未改名或找不到则返回原值</returns>
        public static string ResolveTypeName(string originalFullName,
            string mappingPath = DefaultMappingPath)
        {
            if (string.IsNullOrEmpty(originalFullName))
            {
                return originalFullName;
            }

            var map = LoadTypeMap(mappingPath);
            return map.TryGetValue(originalFullName, out var renamed) ? renamed : originalFullName;
        }

        /// <summary>
        /// 查某个方法的混淆后名字。
        /// </summary>
        /// <param name="declaringTypeOriginal">方法所属类型的原名</param>
        /// <param name="methodOriginal">方法原名</param>
        /// <returns>混淆后的方法名；未改名或找不到则返回原值</returns>
        public static string ResolveMethodName(string declaringTypeOriginal, string methodOriginal,
            string mappingPath = DefaultMappingPath)
        {
            if (string.IsNullOrEmpty(declaringTypeOriginal) || string.IsNullOrEmpty(methodOriginal))
            {
                return methodOriginal;
            }

            var map = LoadMethodMap(mappingPath);
            var key = declaringTypeOriginal + "::" + methodOriginal;
            return map.TryGetValue(key, out var renamed) ? renamed : methodOriginal;
        }

        /// <summary>
        /// 一次性解析入口（类 + 方法），返回混淆后的那一对。
        ///
        /// 找不到映射表时原样返回 —— 没开混淆的项目照样能跑。
        /// </summary>
        public static (string typeName, string methodName) ResolveEntry(
            string entryClass, string entryMethod,
            string mappingPath = DefaultMappingPath)
        {
            if (string.IsNullOrEmpty(entryClass))
            {
                return (entryClass, entryMethod);
            }

            var typeName = ResolveTypeName(entryClass, mappingPath);
            var methodName = ResolveMethodName(entryClass, entryMethod, mappingPath);

            // 方法名查不到时，用混淆后的类名再查一次
            // （映射表里方法按「原类名::方法名」索引，类名改了不影响索引）
            return (typeName, methodName);
        }

        // ── 映射表解析 ────────────────────────────────────────────

        private static Dictionary<string, string> LoadTypeMap(string path)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            Walk(path, (type, xml) =>
            {
                var original = type.GetAttribute("fullName");
                var renamed = type.GetAttribute("newFullName");
                if (!string.IsNullOrEmpty(original) && !string.IsNullOrEmpty(renamed))
                {
                    map[original] = renamed;
                }
            });

            return map;
        }

        private static Dictionary<string, string> LoadMethodMap(string path)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            Walk(path, (type, xml) =>
            {
                var typeName = type.GetAttribute("fullName");
                if (string.IsNullOrEmpty(typeName))
                {
                    return;
                }

                foreach (XmlNode child in type.ChildNodes)
                {
                    if (child is not XmlElement method || method.Name != "method")
                    {
                        continue;
                    }

                    // signature 形如 "void HotUpdate.Game.GameMain::Run()"
                    // 从里面抠出「类名::方法名」
                    var sig = method.GetAttribute("signature");
                    var newName = method.GetAttribute("newName");
                    if (string.IsNullOrEmpty(sig) || string.IsNullOrEmpty(newName))
                    {
                        continue;
                    }

                    var key = ExtractKey(sig, typeName);
                    if (key != null)
                    {
                        map[key] = newName;
                    }
                }
            });

            return map;
        }

        /// <summary>
        /// 从 method 的 signature 里抠出「类名::方法名」。
        /// signature 形如 "void HotUpdate.Game.GameMain::Run()"。
        /// </summary>
        private static string ExtractKey(string signature, string declaringType)
        {
            var open = signature.IndexOf('(');
            var head = open > 0 ? signature.Substring(0, open) : signature;

            var sep = head.LastIndexOf("::", StringComparison.Ordinal);
            if (sep < 0)
            {
                return null;
            }

            // 冒号前可能是「返回类型 + 空格 + 类名」，取最后一个空格之后的部分
            var beforeSep = head.Substring(0, sep);
            var space = beforeSep.LastIndexOf(' ');
            var typePart = space >= 0 ? beforeSep.Substring(space + 1) : beforeSep;

            var methodPart = head.Substring(sep + 2);

            // 映射表里方法名带 '@' 前缀（形如 "::@Run()"），要剥掉
            if (methodPart.StartsWith("@", StringComparison.Ordinal))
            {
                methodPart = methodPart.Substring(1);
            }

            if (string.IsNullOrEmpty(typePart) || string.IsNullOrEmpty(methodPart))
            {
                return null;
            }

            // 用传入的声明类型兜底（嵌套类型名带 /，可能对不上）
            var resolvedType = string.IsNullOrEmpty(declaringType) ? typePart : declaringType;
            return resolvedType + "::" + methodPart;
        }

        private static void Walk(string path, Action<XmlElement, XmlElement> onType)
        {
            if (!File.Exists(path))
            {
                return;
            }

            var doc = new XmlDocument();
            doc.Load(path);

            var root = doc.DocumentElement;
            if (root == null)
            {
                return;
            }

            foreach (XmlNode assembly in root.ChildNodes)
            {
                if (assembly is not XmlElement asm || asm.Name != "assembly")
                {
                    continue;
                }

                foreach (XmlNode type in asm.ChildNodes)
                {
                    if (type is XmlElement typeEl && typeEl.Name == "type")
                    {
                        onType(typeEl, typeEl);
                    }
                }
            }
        }
    }
}
