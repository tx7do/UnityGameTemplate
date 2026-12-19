using System.IO;
using Common.Settings;
using Common.Storage;
using Common.Utilities;
using EditorTools;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace EditorTests
{
    /// <summary>小工具的契约锁定：震动开关、帧率应用、缓存统计。</summary>
    public class MiscUtilityTests
    {
        [TearDown]
        public void TearDown()
        {
            PlayerSettings.ResetForTests();
            if (File.Exists(PlayerSettings.FilePath))
            {
                File.Delete(PlayerSettings.FilePath);
            }

            Application.targetFrameRate = 60;
        }

        [Test]
        public void Haptics_Vibrate_DoesNotThrow_WithEitherSwitch()
        {
            PlayerSettings.Load();
            PlayerSettings.Vibration = false;
            Assert.DoesNotThrow(() => Haptics.Vibrate(), "开关关闭时空操作");

            // 开关打开时在编辑器里走反射调用；平台不支持时 Unity 可能打日志，压掉避免误判
            PlayerSettings.Vibration = true;
            LogAssert.ignoreFailingMessages = true;
            Assert.DoesNotThrow(() => Haptics.Vibrate(), "反射调用不存在就是空操作，不应抛异常");
            LogAssert.ignoreFailingMessages = false;
        }

        [Test]
        public void FrameRate_Apply_UsesPlayerSettingsValue()
        {
            PlayerSettings.ResetForTests();
            PlayerSettings.Load();
            PlayerSettings.TargetFrameRate = 30;

            FrameRate.Apply();

            Assert.AreEqual(30, Application.targetFrameRate, "应把设置里的帧率上限应用到引擎");
        }

        [Test]
        public void CacheManager_DirectorySize_SumsFileBytes()
        {
            var dir = Path.Combine(Path.GetTempPath(), "cache_ut_" + Path.GetRandomFileName());
            try
            {
                Assert.AreEqual(0L, CacheManager.DirectorySize(dir), "目录不存在返回 0");

                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, "a.bin"), new byte[100]);
                File.WriteAllBytes(Path.Combine(dir, "b.bin"), new byte[250]);
                Directory.CreateDirectory(Path.Combine(dir, "sub"));
                File.WriteAllBytes(Path.Combine(dir, "sub", "c.bin"), new byte[50]);

                Assert.AreEqual(400L, CacheManager.DirectorySize(dir), "应递归求和");
            }
            finally
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
        }

        [Test]
        public void CacheManager_SizesAreNonNegative()
        {
            Assert.GreaterOrEqual(CacheManager.GameDataBytes, 0L);
            Assert.GreaterOrEqual(CacheManager.BundleCacheBytes, 0L);
            Assert.GreaterOrEqual(CacheManager.TotalBytes, 0L);
        }

        // ── SmokeTest / BackKey 的无环境契约 ─────────────────────

        [Test]
        public void SmokeTest_WithoutArg_IsNoOp()
        {
            // 测试进程没有 --smoke-test 参数：不应启用，Fail/Pass 也应是安全的空操作
            Assert.IsFalse(Main.SmokeTest.IsEnabled, "冒烟模式不应被误启用");
            Assert.DoesNotThrow(() => Main.SmokeTest.Fail("不应产生任何副作用"));
            Assert.DoesNotThrow(() => Main.SmokeTest.Pass());
        }

        [Test]
        public void BackKey_PressedThisFrame_IsSafeAndFalse()
        {
            // 编辑器批处理下没有按键输入：应安全返回 false（新旧输入系统两条路径都不抛）
            Assert.DoesNotThrow(() => BackKey.PressedThisFrame());
            Assert.IsFalse(BackKey.PressedThisFrame());
        }

        // ── GameDevEditor.Pascal（新建游戏的程序集命名规则） ─────

        [Test]
        public void Pascal_ConvertsIdToAssemblySegment()
        {
            Assert.AreEqual("Ddz", GameDevEditor.Pascal("ddz"));
            Assert.AreEqual("MyGame", GameDevEditor.Pascal("my_game"));
            Assert.AreEqual("MyGame2", GameDevEditor.Pascal("my_game_2"));
            Assert.AreEqual("AB", GameDevEditor.Pascal("a-b"));
        }
    }
}
