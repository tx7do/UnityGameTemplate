using Common.Utilities;
using NUnit.Framework;
using UnityEngine;

namespace EditorTests
{
    /// <summary>
    /// 平台判定（PlatformUtils）：Editor 下应判定为 Editor/Windows 桌面，移动/Web 为 false。
    /// 真机分支（Android/iOS/WebGL）由出包后运行覆盖，这里只锁「Editor 视角」的返回值。
    /// </summary>
    public class PlatformUtilsTests
    {
        [Test]
        public void GetPlatformName_InEditor_ReturnsEditor()
        {
            Assert.AreEqual("Editor", PlatformUtils.GetPlatformName());
        }

        [Test]
        public void IsEditor_IsTrue()
        {
            Assert.IsTrue(PlatformUtils.IsEditor());
        }

        [Test]
        public void IsWindows_IsTrueOnWindowsEditor()
        {
            // Windows 编辑器下 IsWindows 应为 true（含 WindowsEditor 分支）
            Assert.IsTrue(PlatformUtils.IsWindows());
        }

        [Test]
        public void IsMac_IsFalseOnWindowsEditor()
        {
            Assert.IsFalse(PlatformUtils.IsMac());
        }

        [Test]
        public void IsLinux_IsFalseOnWindowsEditor()
        {
            Assert.IsFalse(PlatformUtils.IsLinux());
        }

        [Test]
        public void IsMobile_MatchesApplicationFlag()
        {
            Assert.AreEqual(Application.isMobilePlatform, PlatformUtils.IsMobile());
        }

        [Test]
        public void IsWeb_IsFalseInEditor()
        {
            Assert.IsFalse(PlatformUtils.IsWeb());
        }

        [Test]
        public void IsAndroid_IsFalseInEditor()
        {
            Assert.IsFalse(PlatformUtils.IsAndroid());
        }

        [Test]
        public void IsIOS_IsFalseInEditor()
        {
            Assert.IsFalse(PlatformUtils.IsIOS());
        }
    }
}
