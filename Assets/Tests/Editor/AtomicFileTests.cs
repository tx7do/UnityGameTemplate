using System;
using System.IO;
using Common.Utilities;
using NUnit.Framework;
using UnityEngine;

namespace EditorTests
{
    /// <summary>原子写文件（AtomicFile）：写入、替换、备份、内容完整性。</summary>
    public class AtomicFileTests
    {
        private string _dir;
        private string _path;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "atomic_ut_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _path = Path.Combine(_dir, "data.json");
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, true);
            }
        }

        [Test]
        public void WriteThenRead_RoundTrips()
        {
            AtomicFile.WriteAllText(_path, "第一版内容");

            Assert.AreEqual("第一版内容", File.ReadAllText(_path));
            Assert.IsFalse(File.Exists(AtomicFile.TempPathFor(_path)), "写完不应残留临时文件");
            Assert.IsFalse(File.Exists(AtomicFile.BackupPathFor(_path)), "首写不应有备份");
        }

        [Test]
        public void Overwrite_WithoutBackup_RemovesOldContent()
        {
            AtomicFile.WriteAllText(_path, "旧内容");
            AtomicFile.WriteAllText(_path, "新内容", keepBackup: false);

            Assert.AreEqual("新内容", File.ReadAllText(_path));
            Assert.IsFalse(File.Exists(AtomicFile.BackupPathFor(_path)));
        }

        [Test]
        public void Overwrite_WithBackup_LeavesOldVersion()
        {
            AtomicFile.WriteAllText(_path, "旧内容");
            AtomicFile.WriteAllText(_path, "新内容", keepBackup: true);

            Assert.AreEqual("新内容", File.ReadAllText(_path));
            Assert.AreEqual("旧内容", File.ReadAllText(AtomicFile.BackupPathFor(_path)), "被替换的旧文件应留在 .bak");
        }

        [Test]
        public void WriteBytes_CreatesMissingDirectories()
        {
            var deep = Path.Combine(_dir, "a", "b", "c.bin");

            AtomicFile.WriteAllBytes(deep, new byte[] { 1, 2, 3 });

            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(deep));
        }

        [Test]
        public void Replace_TargetMissing_MovesDirectly()
        {
            var source = Path.Combine(_dir, "src.txt");
            File.WriteAllText(source, "搬家内容");

            AtomicFile.Replace(source, _path, keepBackup: false);

            Assert.AreEqual("搬家内容", File.ReadAllText(_path));
            Assert.IsFalse(File.Exists(source), "源文件应被改名走");
        }
    }

    /// <summary>字节/速度显示格式（FormatUtil）。</summary>
    public class FormatUtilTests
    {
        [Test]
        public void Bytes_FormatsHumanReadable()
        {
            Assert.AreEqual("512 B", FormatUtil.Bytes(512));
            Assert.AreEqual("2 KB", FormatUtil.Bytes(2048));
            Assert.AreEqual("1.5 MB", FormatUtil.Bytes((long)(1.5 * 1024 * 1024)));
            Assert.AreEqual("1.00 GB", FormatUtil.Bytes(1024L * 1024 * 1024));
        }

        [Test]
        public void Speed_Unknown_ReturnsEmpty()
        {
            Assert.AreEqual(string.Empty, FormatUtil.Speed(-1f));
        }

        [Test]
        public void Speed_Known_AppendsSuffix()
        {
            StringAssert.EndsWith("/s", FormatUtil.Speed(1024f * 1024f));
        }
    }
}
