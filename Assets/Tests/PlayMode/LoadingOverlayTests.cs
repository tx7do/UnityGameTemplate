using System.Collections;
using HotUpdate.Game;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace PlayModeTests
{
    /// <summary>加载遮罩（LoadingOverlay）的显示/隐藏/进度语义（纯代码构建，不依赖场景）。</summary>
    public class LoadingOverlayTests
    {
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            LoadingOverlay.Hide();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            LoadingOverlay.Hide();
            yield return null;
        }

        [Test]
        public void Show_CreatesOverlayAndActivates()
        {
            LoadingOverlay.Show("加载中… 测试");

            var go = GameObject.Find("[LoadingOverlay]");
            Assert.NotNull(go, "首次 Show 应创建遮罩对象");
            Assert.IsTrue(go.activeSelf);

            var canvas = go.GetComponent<Canvas>();
            Assert.NotNull(canvas);
            Assert.AreEqual(RenderMode.ScreenSpaceOverlay, canvas.renderMode);
            Assert.AreEqual(2000, canvas.sortingOrder, "遮罩应在最上层");

            var label = go.GetComponentInChildren<TextMeshProUGUI>();
            Assert.NotNull(label);
            Assert.AreEqual("加载中… 测试", label.text);
        }

        [Test]
        public void Show_IsIdempotent_SingleInstance()
        {
            LoadingOverlay.Show();
            LoadingOverlay.Show("第二次");

            var all = Object.FindObjectsByType<LoadingOverlay>(FindObjectsSortMode.None);
            Assert.AreEqual(1, all.Length, "多次 Show 只应有一个遮罩");
        }

        [Test]
        public void Hide_DeactivatesOverlay()
        {
            LoadingOverlay.Show();

            LoadingOverlay.Hide();

            var go = GameObject.Find("[LoadingOverlay]");
            Assert.IsTrue(go == null || !go.activeSelf, "Hide 后遮罩应失活");
        }

        [Test]
        public void Hide_WithoutShow_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => LoadingOverlay.Hide());
        }

        [Test]
        public void SetProgress_ClampsToUnitRange()
        {
            LoadingOverlay.Show();

            LoadingOverlay.SetProgress(0.5f);
            var fill = FindFill();
            Assert.NotNull(fill);
            Assert.AreEqual(0.5f, fill.fillAmount, 1e-4f);

            LoadingOverlay.SetProgress(-1f);
            Assert.AreEqual(0f, fill.fillAmount, 1e-4f);

            LoadingOverlay.SetProgress(2f);
            Assert.AreEqual(1f, fill.fillAmount, 1e-4f);
        }

        [Test]
        public void SetProgress_WithoutOverlay_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => LoadingOverlay.SetProgress(0.5f));
        }

        [Test]
        public void Show_ResetsProgressToZero()
        {
            LoadingOverlay.Show();
            LoadingOverlay.SetProgress(0.8f);

            LoadingOverlay.Show("重新开始");

            Assert.AreEqual(0f, FindFill().fillAmount, 1e-4f);
        }

        [UnityTest]
        public IEnumerator Destroy_ClearsStaticInstance()
        {
            LoadingOverlay.Show();
            var go = GameObject.Find("[LoadingOverlay]");
            Assert.NotNull(go);

            Object.Destroy(go);
            yield return null;

            // 静态引用应已清空：再 Show 会重新建一个（而不是访问已销毁对象）
            LoadingOverlay.Show("重建");

            var all = Object.FindObjectsByType<LoadingOverlay>(FindObjectsSortMode.None);
            Assert.AreEqual(1, all.Length, "销毁后再次 Show 应重新创建一个遮罩");
            Assert.IsTrue(GameObject.Find("[LoadingOverlay]").activeSelf);
        }

        private static Image FindFill()
        {
            var go = GameObject.Find("[LoadingOverlay]");
            if (go == null)
            {
                return null;
            }

            foreach (var image in go.GetComponentsInChildren<Image>(true))
            {
                if (image.type == Image.Type.Filled)
                {
                    return image;
                }
            }

            return null;
        }
    }
}
