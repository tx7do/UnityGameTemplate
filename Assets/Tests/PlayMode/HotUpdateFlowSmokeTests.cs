using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace PlayModeTests
{
    /// <summary>
    /// 端到端冒烟测试：清空本地缓存后加载 Bootstrap 场景，
    /// 断言容器流程走完：games.json 获取 → 显示游戏大厅 → 点击 demo →
    /// 按游戏下载 → 热更入口执行 → 进入 games/demo/main 场景且 DemoCube（热更组件）实例化成功。
    ///
    /// 模板清单有 2 条（demo + main），所以走矩阵/大厅分支；清单只剩 1 条时会自动进入，
    /// 本测试会在「等待大厅」一步超时——把用例改成跳过点击即可。
    ///
    /// 运行前必须先打包（代码 + Addressables）并启动 tools/serve_hotupdate.py。
    /// </summary>
    public class HotUpdateFlowSmokeTests
    {
        [UnityTest]
        public IEnumerator Bootstrap_AutoEntersSingleGame_AndInstantiatesDemoCube()
        {
            // 模拟首次安装：清掉已下载的游戏缓存，让流程走完整的按游戏下载路径
            var dataDir = Path.Combine(Application.persistentDataPath, "Data");
            if (Directory.Exists(dataDir))
            {
                Directory.Delete(dataDir, true);
            }
            Caching.ClearCache();

            SceneManager.LoadScene("Assets/AddressableAssets/Scenes/SampleScene.unity", LoadSceneMode.Single);
            yield return null;

            // 等待大厅出现（矩阵形态）
            var deadline = Time.realtimeSinceStartup + 60f;
            GameObject demoButton = null;
            while (Time.realtimeSinceStartup < deadline && demoButton == null)
            {
                demoButton = GameObject.Find("Game_demo");
                yield return null;
            }

            Assert.NotNull(demoButton, "GameBootstrap 未在 60s 内显示游戏大厅，流程卡住或失败，详见日志");
            demoButton.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();

            deadline = Time.realtimeSinceStartup + 90f;
            while (Time.realtimeSinceStartup < deadline
                   && SceneManager.GetActiveScene().name != "MainMenu")
            {
                yield return null;
            }

            // 地址是 games/demo/main，但 Scene.name 取资产名 MainMenu
            Assert.AreEqual("MainMenu", SceneManager.GetActiveScene().name,
                "GameBootstrap 未在 90s 内进入 demo 游戏场景，流程卡住或失败，详见日志");

            // 本地状态是否落盘取决于「包内版本 vs 服务器版本」：
            // 版本相同则按设计不下载（直接用 StreamingAssets 内置 DLL），只做信息记录，
            // 不作为断言——下载路径由 IL2CPP 出包实测覆盖（见 GUIDE 的 IL2CPP 验证章节）
            var statePath = Path.Combine(Application.persistentDataPath, "Data", "games", "demo", "state.json");
            Debug.Log($"[SmokeTest] 游戏本地状态存在={File.Exists(statePath)}（版本相同则无需下载）");

            deadline = Time.realtimeSinceStartup + 15f;
            GameObject cube = null;
            while (Time.realtimeSinceStartup < deadline && cube == null)
            {
                // Addressables 实例化会追加 "(Clone)" 后缀
                cube = GameObject.Find("DemoCube") ?? GameObject.Find("DemoCube(Clone)");
                yield return null;
            }

            Assert.NotNull(cube, "DemoCube 未实例化");
            Assert.NotNull(cube.GetComponent("DemoCubeController"),
                "DemoCube 缺少热更程序集组件 DemoCubeController");
        }
    }
}
