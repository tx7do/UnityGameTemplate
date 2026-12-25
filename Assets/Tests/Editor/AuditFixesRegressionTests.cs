using System.IO;
using Common.Storage;
using Common.Utilities;
using Main.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace EditorTests
{
    /// <summary>
    /// 审计修复回归测试（纯 Editor 可跑，无网络依赖）：
    /// - CryptoUtils.MD5File 可读取只读文件（不再默认 ReadWrite 打开）
    /// - CacheManager 包含 crypto-cache 目录
    /// - ScreenFader 挂载 GraphicRaycaster（确保遮罩期间阻断点击）
    /// </summary>
    public class AuditFixesRegressionTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "ugt_audit_tests_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                foreach (var file in Directory.GetFiles(_tempDir, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
                Directory.Delete(_tempDir, true);
            }
        }

        [Test]
        public void MD5File_ReadsReadOnlyFile()
        {
            var path = Path.Combine(_tempDir, "readonly.bin");
            var content = System.Text.Encoding.UTF8.GetBytes("hello-audit");
            File.WriteAllBytes(path, content);
            File.SetAttributes(path, FileAttributes.ReadOnly);

            var expected = CryptoUtils.MD5Bytes(content);
            Assert.AreEqual(expected, CryptoUtils.MD5File(path));
        }

        [Test]
        public void CacheManager_CryptoCacheDir_MatchesExpectedPath()
        {
            var expected = Path.Combine(Application.persistentDataPath, "crypto-cache");
            Assert.AreEqual(expected, CacheManager.CryptoCacheDir);
        }

        [Test]
        public void ScreenFader_HasGraphicRaycaster()
        {
            var root = new GameObject("FaderTestRoot");
            try
            {
                var fader = ScreenFader.Ensure(root.transform);
                Assert.IsNotNull(fader.GetComponent<GraphicRaycaster>(),
                    "ScreenFader 必须挂 GraphicRaycaster，否则 blocksRaycasts 不生效");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
