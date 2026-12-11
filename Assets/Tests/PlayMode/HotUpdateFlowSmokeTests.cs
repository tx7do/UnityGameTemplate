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
    /// 断言容器流程走完（单游戏形态自动进入）：games.json 获取 → 按游戏下载 →
    /// 热更入口执行 → 进入 games/main/Scenes/Main 场景且热更组件 Probe 实例化成功。
    ///
    /// 清单只有 1 条，走自动进入分支；改成 N 条后会显示大厅，届时本用例需补一步点击。
    ///
    /// 运行前必须先打包（代码 + Addressables）并启动 tools/serve_hotupdate.py。
    /// </summary>
    public class HotUpdateFlowSmokeTests
    {
        private const string MainSceneName = "Main";
        private const string GameId = "main";

        [UnityTest]
        public IEnumerator Bootstrap_AutoEntersSingleGame_AndInstantiatesProbe()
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

            var deadline = Time.realtimeSinceStartup + 90f;
            while (Time.realtimeSinceStartup < deadline
                   && SceneManager.GetActiveScene().name != MainSceneName)
            {
                yield return null;
            }

            // 地址是 games/main/Scenes/Main，但 Scene.name 取资产名 Main
            Assert.AreEqual(MainSceneName, SceneManager.GetActiveScene().name,
                "GameBootstrap 未在 90s 内进入游戏场景，流程卡住或失败，详见日志");

            // 本地状态是否落盘取决于「包内版本 vs 服务器版本」：
            // 版本相同则按设计不下载（直接用 StreamingAssets 内置 DLL），只做信息记录，
            // 不作为断言——下载路径由 IL2CPP 出包实测覆盖（见 GUIDE 的 IL2CPP 验证章节）
            var statePath = Path.Combine(Application.persistentDataPath, "Data", "games", GameId, "state.json");
            Debug.Log($"[SmokeTest] 游戏本地状态存在={File.Exists(statePath)}（版本相同则无需下载）");

            deadline = Time.realtimeSinceStartup + 15f;
            GameObject probe = null;
            while (Time.realtimeSinceStartup < deadline && probe == null)
            {
                // Addressables 实例化会追加 "(Clone)" 后缀
                probe = GameObject.Find("Probe") ?? GameObject.Find("Probe(Clone)");
                yield return null;
            }

            Assert.NotNull(probe, "热更预制体 Probe 未实例化");
            Assert.NotNull(probe.GetComponent("SmokeProbe"),
                "Probe 缺少热更程序集组件 SmokeProbe");
        }
    }
}
