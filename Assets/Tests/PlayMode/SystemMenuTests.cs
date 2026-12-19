using System.Collections;
using HotUpdate.Home;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>
    /// 游戏内系统菜单（SystemMenu）：呼出/收起与暂停联动、二次确认、自动暂停时自动弹出。
    /// </summary>
    public class SystemMenuTests
    {
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            GamePause.Resume();
            GameScope.DisposeAll();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GamePause.Resume();
            GameScope.DisposeAll();
            yield return null;
        }

        [UnityTest]
        public IEnumerator Ensure_IsIdempotent()
        {
            var a = SystemMenu.Ensure();
            var b = SystemMenu.Ensure();
            yield return null;

            Assert.AreSame(a, b);
            Assert.IsFalse(SystemMenu.IsShown, "创建后不应自动显示");
        }

        [UnityTest]
        public IEnumerator Show_Pauses_AndHide_Resumes()
        {
            SystemMenu.Show();
            yield return null;

            Assert.IsTrue(SystemMenu.IsShown);
            Assert.IsTrue(GamePause.IsPaused, "呼出菜单应暂停游戏");

            SystemMenu.Hide();
            yield return null;

            Assert.IsFalse(SystemMenu.IsShown);
            Assert.IsFalse(GamePause.IsPaused, "收起菜单应恢复游戏");
        }

        [Test]
        public void Toggle_FlipsVisibility()
        {
            SystemMenu.Toggle();
            Assert.IsTrue(SystemMenu.IsShown);

            SystemMenu.Toggle();
            Assert.IsFalse(SystemMenu.IsShown);
        }

        [UnityTest]
        public IEnumerator ReturnConfirm_ShowsConfirmView_ThenMainBack()
        {
            var menu = SystemMenu.Ensure();
            SystemMenu.Show();
            yield return null;

            menu.SendMessage("ShowConfirm", SendMessageOptions.DontRequireReceiver);
            yield return null;

            // 确认视图打开时菜单仍算显示，游戏保持暂停
            Assert.IsTrue(SystemMenu.IsShown);
            Assert.IsTrue(GamePause.IsPaused);

            menu.SendMessage("ShowMainView", SendMessageOptions.DontRequireReceiver);
            yield return null;
            Assert.IsTrue(SystemMenu.IsShown, "从确认退回主视图应仍在菜单里");
        }

        [UnityTest]
        public IEnumerator AutoPause_ShowsMenu_AndResumeHidesIt()
        {
            var menu = SystemMenu.Ensure();
            yield return null;

            // 模拟切后台自动暂停：应自动弹出菜单给玩家一个「继续」
            GamePause.Pause();
            yield return null;
            Assert.IsTrue(SystemMenu.IsShown, "自动暂停时菜单应弹出来");

            GamePause.Resume();
            yield return null;
            Assert.IsFalse(SystemMenu.IsShown, "恢复游戏后菜单应收起");
        }

        [Test]
        public void Hide_WithoutShow_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => SystemMenu.Hide());
        }
    }
}
