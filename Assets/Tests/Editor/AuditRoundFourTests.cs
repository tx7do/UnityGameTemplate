using System.IO;
using EditorTools;
using NUnit.Framework;

namespace EditorTests
{
    /// <summary>四审新增的编辑器工具契约：catalog 版本一致性、出包冒烟的产物查找。</summary>
    public class AuditRoundFourTests
    {
        private string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "audit4_ut_" + Path.GetRandomFileName());
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, true);
            }
        }

        // ── 诊断台：catalog 版本一致性 ───────────────────────────

        [Test]
        public void Catalog_MatchingVersion_ReturnsNull()
        {
            File.WriteAllBytes(Path.Combine(_dir, "catalog_1.1.0.bin"), new byte[1]);
            File.WriteAllBytes(Path.Combine(_dir, "catalog_1.1.0.hash"), new byte[1]);

            Assert.IsNull(HotUpdateDoctorWindow.CatalogVersionWarning(_dir, "1.1.0"));
        }

        [Test]
        public void Catalog_StaleVersion_ReturnsWarning()
        {
            File.WriteAllBytes(Path.Combine(_dir, "catalog_1.0.2.bin"), new byte[1]);

            var warning = HotUpdateDoctorWindow.CatalogVersionWarning(_dir, "1.1.0");

            Assert.IsNotNull(warning, "升了 bundleVersion 没重打 Addressables 应报警");
            StringAssert.Contains("1.0.2", warning);
            StringAssert.Contains("1.1.0", warning);
        }

        [Test]
        public void Catalog_NoCatalogs_ReturnsNull()
        {
            // 目录存在但还没有构建产物：交给其它检查报告「未打包」
            Assert.IsNull(HotUpdateDoctorWindow.CatalogVersionWarning(_dir, "1.1.0"));
            Assert.IsNull(HotUpdateDoctorWindow.CatalogVersionWarning(
                Path.Combine(_dir, "no_such_dir"), "1.1.0"));
        }

        // ── 出包冒烟：产物查找 ───────────────────────────────────

        [Test]
        public void FindNewestPlayer_ReturnsLatestExe()
        {
            var oldExe = Path.Combine(_dir, "Old.exe");
            var newExe = Path.Combine(_dir, "New.exe");
            File.WriteAllText(oldExe, "a");
            System.Threading.Thread.Sleep(20); // 保证修改时间有差
            File.WriteAllText(newExe, "b");

            Assert.AreEqual(newExe, PlayerSmokeRunner.FindNewestPlayer(_dir));
        }

        [Test]
        public void FindNewestPlayer_MissingDir_ReturnsNull()
        {
            Assert.IsNull(PlayerSmokeRunner.FindNewestPlayer(Path.Combine(_dir, "nope")));
        }

        [Test]
        public void FindNewestPlayer_IgnoresNonExe()
        {
            File.WriteAllText(Path.Combine(_dir, "notes.txt"), "x");

            Assert.IsNull(PlayerSmokeRunner.FindNewestPlayer(_dir), "只认可执行文件");
        }

        // ── 诊断台：入口类可解析性 ───────────────────────────────

        [Test]
        public void EntryTypeResolvable_RealType_True()
        {
            Assert.IsTrue(HotUpdateDoctorWindow.EntryTypeResolvable("EditorTests.FakeEntry"),
                "已编译程序集里的类型应能解析");
        }

        [Test]
        public void EntryTypeResolvable_FakeType_False()
        {
            Assert.IsFalse(HotUpdateDoctorWindow.EntryTypeResolvable("No.Such.Type.Anywhere"),
                "不存在的类型应返回 false（诊断台据此报「入口断链」）");
        }
    }
}
