using System.Collections;
using Common.Localization;
using Main.Games;
using Main.UI;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace PlayModeTests
{
    /// <summary>游戏大厅（GameHallUI）：按注册表逐行生成按钮、状态文案正确、点击回调带对游戏。</summary>
    public class GameHallUITests
    {
        private GameObject _host;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // 界面文案走 Localization（默认中文），确保每个用例都在干净的中文表下跑
            Localization.ResetForTests();
            Localization.Init();
            DefaultLocalization.Register();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_host != null)
            {
                Object.Destroy(_host);
            }

            Localization.ResetForTests();
            yield return null;
        }

        private GameHallUI CreateHall(GameRegistry registry, GameRegistry builtin, System.Action<GameInfo> onEnter,
            System.Action onSettings = null)
        {
            _host = new GameObject("[GameHallTestHost]");
            return GameHallUI.Create(_host.transform, registry, builtin, onEnter, onSettings);
        }

        private static GameInfo MakeGame(string id, string name, string version) => new GameInfo
        {
            id = id,
            name = name,
            version = version,
        };

        [Test]
        public void Create_BuildsRowPerGame()
        {
            var registry = new GameRegistry
            {
                version = "20261030",
                games =
                {
                    MakeGame("a", "游戏 A", "1"),
                    MakeGame("b", "游戏 B", "1"),
                    MakeGame("c", "游戏 C", "1"),
                },
            };

            var hall = CreateHall(registry, null, null);

            var buttons = hall.GetComponentsInChildren<Button>(true);
            Assert.AreEqual(3, buttons.Length, "每个游戏应生成一个按钮");
            Assert.NotNull(hall.transform.Find("HallCanvas/Panel/Scroll/Viewport/Content/Game_a"));
            Assert.NotNull(hall.transform.Find("HallCanvas/Panel/Scroll/Viewport/Content/Game_b"));
            Assert.NotNull(hall.transform.Find("HallCanvas/Panel/Scroll/Viewport/Content/Game_c"));
        }

        [Test]
        public void Create_ShowsRegistryVersionAndCount()
        {
            var registry = new GameRegistry
            {
                version = "20261030",
                games = { MakeGame("a", "游戏 A", "1"), MakeGame("b", "游戏 B", "1") },
            };

            var hall = CreateHall(registry, null, null);

            var versionText = hall.GetComponentInChildren<TextMeshProUGUI>(true);
            var texts = hall.GetComponentsInChildren<TextMeshProUGUI>(true);
            var found = false;
            foreach (var t in texts)
            {
                if (t.text.Contains("20261030") && t.text.Contains("2 个游戏"))
                {
                    found = true;
                    break;
                }
            }

            Assert.IsTrue(found, $"底部应显示清单版本与游戏数；实际文本: {string.Join(" | ", System.Array.ConvertAll(texts, t => t.text))}");
        }

        [Test]
        public void ButtonLabel_ShowsStateByLocalVersion()
        {
            var registry = new GameRegistry
            {
                version = "1",
                games =
                {
                    MakeGame("a", "待下载游戏", "1"),
                    MakeGame("b", "可更新游戏", "2"),
                    MakeGame("c", "已就绪游戏", "3"),
                },
            };

            var builtin = new GameRegistry
            {
                games = { MakeGame("b", "可更新游戏", "1"), MakeGame("c", "已就绪游戏", "3") },
            };

            var hall = CreateHall(registry, builtin, null);

            Assert.AreEqual("待下载游戏    待下载", FindLabel(hall, "Game_a"));
            Assert.AreEqual("可更新游戏    可更新", FindLabel(hall, "Game_b"));
            Assert.AreEqual("已就绪游戏    已就绪", FindLabel(hall, "Game_c"));
        }

        [Test]
        public void ClickButton_InvokesOnEnterWithGame()
        {
            var registry = new GameRegistry
            {
                version = "1",
                games = { MakeGame("a", "游戏 A", "1"), MakeGame("b", "游戏 B", "1") },
            };

            GameInfo entered = null;
            var hall = CreateHall(registry, null, g => entered = g);

            hall.transform.Find("HallCanvas/Panel/Scroll/Viewport/Content/Game_b").GetComponent<Button>().onClick.Invoke();

            Assert.NotNull(entered);
            Assert.AreEqual("b", entered.id, "应回调被点击的那个游戏");
        }

        [Test]
        public void Hide_DeactivatesHall()
        {
            var registry = new GameRegistry { version = "1", games = { MakeGame("a", "A", "1") } };
            var hall = CreateHall(registry, null, null);

            hall.Hide();

            Assert.IsFalse(hall.gameObject.activeSelf);
        }

        [Test]
        public void LanguageChanged_RefreshesTitleAndButtons()
        {
            var registry = new GameRegistry
            {
                version = "20261030",
                games = { MakeGame("a", "游戏 A", "1"), MakeGame("b", "游戏 B", "1") },
            };

            var hall = CreateHall(registry, null, null, () => { });

            // 默认中文：标题为「游戏大厅」
            Assert.AreEqual("游戏大厅", FindText(hall, "HallCanvas/Panel/Title"));

            // 切到英文：标题与按钮文案应即时刷新
            Localization.Language = "en";

            Assert.AreEqual("Game Hall", FindText(hall, "HallCanvas/Panel/Title"));
            Assert.AreEqual("游戏 A    Pending", FindLabel(hall, "Game_a"));
            Assert.AreEqual("游戏 B    Pending", FindLabel(hall, "Game_b"));

            // 设置按钮文案（大厅期间唯一的设置入口）也应随语言刷新
            Assert.AreEqual("Settings", FindLabel(hall, "SettingsButton"));

            // 切回中文
            Localization.Language = "zh-CN";
            Assert.AreEqual("游戏大厅", FindText(hall, "HallCanvas/Panel/Title"));
            Assert.AreEqual("游戏 A    待下载", FindLabel(hall, "Game_a"));
            Assert.AreEqual("设 置", FindLabel(hall, "SettingsButton"));
        }

        [Test]
        public void Create_EmptyRegistry_StillBuilds()
        {
            var hall = CreateHall(new GameRegistry { version = "1" }, null, null);

            Assert.AreEqual(0, hall.GetComponentsInChildren<Button>(true).Length);
            Assert.NotNull(hall.GetComponentInChildren<Canvas>());
        }

        [Test]
        public void Create_WithSettingsCallback_ShowsSettingsButton_AndInvokes()
        {
            var registry = new GameRegistry { version = "1", games = { MakeGame("a", "A", "1") } };

            var clicked = 0;
            var hall = CreateHall(registry, null, null, () => clicked++);

            var settings = hall.transform.Find("HallCanvas/Panel/SettingsButton");
            Assert.NotNull(settings, "给了回调就应有设置按钮");
            settings.GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual(1, clicked);
        }

        [Test]
        public void Create_ManyGames_AllRowsExistInsideScrollContent()
        {
            // 12 个游戏：全部行都要在滚动 Content 里（以前的静态排布会溢出屏幕）
            var registry = new GameRegistry { version = "1" };
            for (var i = 0; i < 12; i++)
            {
                registry.games.Add(MakeGame($"g{i:00}", $"游戏 {i}", "1"));
            }

            var hall = CreateHall(registry, null, null);

            var content = hall.transform.Find("HallCanvas/Panel/Scroll/Viewport/Content");
            Assert.NotNull(content, "滚动 Content 应存在");
            Assert.AreEqual(12, content.childCount, "12 个游戏应有 12 行");

            var rows = hall.GetComponentsInChildren<Button>(true);
            Assert.AreEqual(12, rows.Length);
            for (var i = 0; i < 12; i++)
            {
                Assert.NotNull(content.Find($"Game_g{i:00}"), $"第 {i} 行应存在");
            }
        }

        private static string FindLabel(GameHallUI hall, string buttonName)
        {
            // 游戏行在滚动 Content 里；SettingsButton 等固定按钮在 Panel 直下——两处都找
            var button = hall.transform.Find($"HallCanvas/Panel/Scroll/Viewport/Content/{buttonName}")
                        ?? hall.transform.Find($"HallCanvas/Panel/{buttonName}");
            Assert.NotNull(button, $"找不到按钮 {buttonName}");
            foreach (var t in button.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (t.name == "Label")
                {
                    return t.text;
                }
            }

            return null;
        }

        private static string FindText(GameHallUI hall, string path)
        {
            var node = hall.transform.Find(path);
            Assert.NotNull(node, $"找不到节点 {path}");
            return node.GetComponent<TextMeshProUGUI>().text;
        }
    }
}
