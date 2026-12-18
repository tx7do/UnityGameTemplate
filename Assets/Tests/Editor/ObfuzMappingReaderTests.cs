using System.IO;
using EditorTools;
using NUnit.Framework;

namespace EditorTests
{
    /// <summary>
    /// Obfuz 符号映射表解析（ObfuzMappingReader）：构建期把入口类/方法名换成混淆名写进 games.json，
    /// 解析错了入口就找不到，必须覆盖。
    ///
    /// 用临时 XML 文件测，不依赖仓库里的 symbol-mapping.xml（它不入库）。
    /// </summary>
    public class ObfuzMappingReaderTests
    {
        private const string SampleMapping = @"<?xml version=""1.0"" encoding=""utf-8""?>
<mapping>
  <assembly name=""HotUpdate"">
    <type fullName=""HotUpdate.Home.GameMain"" newFullName=""$A.$F"" status=""Renamed"">
      <method signature=""void HotUpdate.Home.GameMain::@Run()"" newName=""$j"" />
      <method signature=""void HotUpdate.Home.GameMain::@Exit()"" newName=""$J"" />
      <method signature=""int HotUpdate.Home.GameMain::Helper(int)"" newName=""$h"" />
    </type>
    <type fullName=""HotUpdate.Home.Other"" newFullName=""$B"" status=""Renamed"" />
  </assembly>
</mapping>";

        private string _mappingPath;

        [SetUp]
        public void SetUp()
        {
            _mappingPath = Path.Combine(Path.GetTempPath(), $"obfuz_mapping_ut_{Path.GetRandomFileName()}.xml");
            File.WriteAllText(_mappingPath, SampleMapping);
        }

        [TearDown]
        public void TearDown()
        {
            if (File.Exists(_mappingPath))
            {
                File.Delete(_mappingPath);
            }
        }

        [Test]
        public void ResolveTypeName_Renamed_ReturnsObfuscated()
        {
            Assert.AreEqual("$A.$F", ObfuzMappingReader.ResolveTypeName("HotUpdate.Home.GameMain", _mappingPath));
            Assert.AreEqual("$B", ObfuzMappingReader.ResolveTypeName("HotUpdate.Home.Other", _mappingPath));
        }

        [Test]
        public void ResolveTypeName_NotInMapping_ReturnsOriginal()
        {
            Assert.AreEqual("HotUpdate.Home.NotRenamed",
                ObfuzMappingReader.ResolveTypeName("HotUpdate.Home.NotRenamed", _mappingPath));
        }

        [Test]
        public void ResolveTypeName_Empty_ReturnsEmpty()
        {
            Assert.AreEqual("", ObfuzMappingReader.ResolveTypeName("", _mappingPath));
        }

        [Test]
        public void ResolveMethodName_StripsAtPrefixAndMatchesByDeclaringType()
        {
            Assert.AreEqual("$j", ObfuzMappingReader.ResolveMethodName("HotUpdate.Home.GameMain", "Run", _mappingPath));
            Assert.AreEqual("$J", ObfuzMappingReader.ResolveMethodName("HotUpdate.Home.GameMain", "Exit", _mappingPath));
            Assert.AreEqual("$h", ObfuzMappingReader.ResolveMethodName("HotUpdate.Home.GameMain", "Helper", _mappingPath));
        }

        [Test]
        public void ResolveMethodName_UnknownMethod_ReturnsOriginal()
        {
            Assert.AreEqual("Unknown", ObfuzMappingReader.ResolveMethodName("HotUpdate.Home.GameMain", "Unknown", _mappingPath));
        }

        [Test]
        public void ResolveEntry_ReturnsBothNames()
        {
            var (type, method) = ObfuzMappingReader.ResolveEntry("HotUpdate.Home.GameMain", "Run", _mappingPath);

            Assert.AreEqual("$A.$F", type);
            Assert.AreEqual("$j", method);
        }

        [Test]
        public void ResolveEntry_EmptyClass_ReturnsInputAsIs()
        {
            var (type, method) = ObfuzMappingReader.ResolveEntry("", "Run", _mappingPath);

            Assert.AreEqual("", type);
            Assert.AreEqual("Run", method);
        }

        [Test]
        public void MissingMappingFile_ReturnsOriginalValues()
        {
            var missing = Path.Combine(Path.GetTempPath(), $"no_such_mapping_{Path.GetRandomFileName()}.xml");

            Assert.AreEqual("HotUpdate.Home.GameMain",
                ObfuzMappingReader.ResolveTypeName("HotUpdate.Home.GameMain", missing));
            Assert.AreEqual("Run",
                ObfuzMappingReader.ResolveMethodName("HotUpdate.Home.GameMain", "Run", missing));

            var (type, method) = ObfuzMappingReader.ResolveEntry("HotUpdate.Home.GameMain", "Run", missing);
            Assert.AreEqual("HotUpdate.Home.GameMain", type);
            Assert.AreEqual("Run", method);
        }

        [Test]
        public void ResolveEntry_RealMappingFile_IfPresent_ResolvesToObfuscatedNames()
        {
            // 映射表是构建产物、不入库；有就用它验证真实数据，没有就跳过
            if (!File.Exists(ObfuzMappingReader.DefaultMappingPath))
            {
                Assert.Ignore($"未找到 {ObfuzMappingReader.DefaultMappingPath}（构建产物，未打包时跳过）");
            }

            var (type, method) = ObfuzMappingReader.ResolveEntry("HotUpdate.Home.GameMain", "Run");

            Assert.AreNotEqual("HotUpdate.Home.GameMain", type, "开启混淆时入口类应被改名");
            Assert.AreNotEqual("Run", method, "开启混淆时入口方法应被改名");
            Assert.IsNotEmpty(type);
            Assert.IsNotEmpty(method);
        }
    }
}
