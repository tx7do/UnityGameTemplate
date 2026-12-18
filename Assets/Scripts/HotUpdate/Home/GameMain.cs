using UnityEngine;
using UnityEngine.SceneManagement;

namespace HotUpdate.Home
{
    /// <summary>
    /// 你的游戏入口（games.json 里 entryClass = "HotUpdate.Home.GameMain"、entryMethod = "Run"）。
    ///
    /// 容器在热更 DLL 加载完成、资源预下载完成后调用 Run()，紧接着加载入口场景。
    /// 此时热更程序集已全部就绪，可以直接写正式游戏逻辑。
    ///
    /// 约定：
    /// - Run() / Exit() 必须是 public static，签名无参。
    /// - Run() 里不要写"加载入口场景"的代码，容器会负责；这里只做初始化。
    /// - 需要常驻的逻辑（服务连接、存档加载、全局对象）可以在这里创建 DontDestroyOnLoad 对象。
    /// - 返回大厅用 GameRuntime.RequestReturnToHall()，见 Exit() 注释。
    /// </summary>
    // 入口名也参与混淆：容器按 games.json 里的「混淆名」反射调用。
    // 混淆名由构建工具从 Obfuz 映射表读出、写进 games.json ——
    // 清单里不再出现真名，攻击者从清单看不到入口叫什么。
    //
    // 注意：Run / Exit 必须保持 public static 且签名无参，
    // 混淆改的只是名字，签名不动。
    public static class GameMain
    {
        private static bool _initialized;

        /// <summary>游戏入口：DLL 加载完成、进入场景之前调用一次。</summary>
        public static void Run()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            Application.targetFrameRate = 60;

            // 多档存档：从 PlayerPrefs 恢复上次选中的存档槽（槽 0 是默认槽，等价于老的单档行为）
            SaveSystem.Init();

            // 切后台自动暂停（回前台不自动恢复）：不需要就删掉这一行和 GamePauseWatcher.cs
            GamePauseWatcher.Ensure();

            // 在这里初始化你的游戏：读存档、连服务器、预热对象池、注册系统……
            Debug.Log("[GameMain] 游戏初始化");

            // 玩家设置（音乐/音效/震动开关）：首次读取存档，没有则用默认值。
            // 启动期主包设置面板改过的值由容器在调用 Run 前用 GameSettings.Apply 同步过来，
            // 这里 Load 只负责把默认值/存档补齐。
            GameSettings.Load();

            // 示例：进入场景后订阅场景就绪，拿到场景里的对象做后续布置
            SceneManager.sceneLoaded += OnSceneLoaded;

            // 最小可玩示例（点一下加分 / 存档 / 切关卡）：不需要就删掉这一行和 SampleGame.cs
            SampleGame.Enter();
        }

        /// <summary>
        /// 退出入口（games.json 的 exitMethod，缺省按 "Exit" 约定查找）。
        /// 返回大厅 / 切到别的游戏时由容器调用，用于释放本游戏占用的运行期资源。
        /// </summary>
        public static void Exit()
        {
            if (!_initialized)
            {
                return;
            }

            _initialized = false;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            GamePauseWatcher.Destroy();
            GamePause.Resume();
            EventBus.Clear();

            // 在这里释放：取消订阅、停协程、断连接、回存进度……
            Debug.Log("[GameMain] 游戏退出，释放资源");
        }

        /// <summary>返回大厅（矩阵形态回到游戏列表，单游戏形态重新进入本游戏）。</summary>
        public static void ReturnToHall()
        {
            Common.GameModule.GameRuntime.RequestReturnToHall();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Debug.Log($"[GameMain] 场景已加载: {scene.name}");
        }
    }
}
