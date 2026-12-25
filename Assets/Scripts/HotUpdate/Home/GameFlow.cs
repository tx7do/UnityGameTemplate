using System.Collections;
using Common.Localization;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace HotUpdate.Home
{
    /// <summary>
    /// 游戏内流程：关卡切换、重开、退出。
    ///
    /// 入口场景由容器加载（Single 模式），所以"换关卡"实际是 Additive 加载关卡场景再卸载当前场景。
    /// 所有场景都要是 Addressable 且带本游戏的 label，否则打包后远程拉不到。
    ///
    /// 注意：关卡场景只能通过 Addressables 加载（<see cref="Addressables.LoadSceneAsync(string, LoadSceneMode)"/>）。
    /// Editor 里 SceneManager.LoadSceneAsync 只认 Build Settings 的场景列表，不会去查 Addressables 目录；
    /// 而 Addressables 加载在 Editor 和真机走同一条路径，行为一致。
    ///
    /// 退出游戏时调 <see cref="UnloadCurrent"/>：容器只卸载入口场景，这里以 Additive 加载的
    /// 关卡场景得由本类自己收（<see cref="GameMain.Exit"/> 已代劳）。
    /// </summary>
    public static class GameFlow
    {
        private static string _currentScene;
        private static bool _switching;
        private static AsyncOperationHandle<SceneInstance> _levelHandle;

        /// <summary>每次 <see cref="UnloadCurrent"/> 加一；还在路上的切关协程据此作废。</summary>
        private static int _epoch;

        /// <summary>当前正在玩的场景地址（由 LoadLevel 维护）。</summary>
        public static string CurrentScene => _currentScene;

        /// <summary>是否有一次切关正在进行。</summary>
        public static bool IsSwitching => _switching;

        /// <summary>
        /// 切到某个关卡场景（地址形如 "games/&lt;gameId&gt;/levels/&lt;name&gt;"）。
        /// 首个关卡也可以由入口场景在 Start 里调用。
        /// </summary>
        /// <param name="sceneAddress">Addressable 地址</param>
        /// <param name="displayName">加载遮罩上给玩家看的关卡名；不传则只显示「加载中…」</param>
        public static void LoadLevel(string sceneAddress, string displayName = null)
        {
            if (_switching)
            {
                Debug.LogWarning($"[GameFlow] 场景切换中，忽略: {sceneAddress}");
                return;
            }

            GameRuntimeHost.Start(SwitchRoutine(sceneAddress, displayName));
        }

        /// <summary>重开当前关卡。</summary>
        public static void Restart()
        {
            if (string.IsNullOrEmpty(_currentScene))
            {
                Debug.LogWarning("[GameFlow] 没有当前关卡可重开");
                return;
            }

            LoadLevel(_currentScene);
        }

        /// <summary>
        /// 卸载当前关卡并复位状态（返回大厅 / 退出游戏时调用）。
        ///
        /// 返回卸载句柄：没有已加载的关卡时返回无效句柄。句柄默认自动释放，调用方只应挂
        /// Completed 回调，不要再 Release 或读它的 Result。
        /// </summary>
        public static AsyncOperationHandle UnloadCurrent()
        {
            _epoch++;
            _switching = false;
            _currentScene = null;

            var handle = _levelHandle;
            _levelHandle = default;
            if (!handle.IsValid())
            {
                return default;
            }

            var scene = handle.Result.Scene;
            if (scene.isLoaded && SceneManager.GetActiveScene() == scene)
            {
                // 要卸的是活动场景：先把活动场景让给别的已加载场景
                for (var i = 0; i < SceneManager.sceneCount; i++)
                {
                    var other = SceneManager.GetSceneAt(i);
                    if (other != scene && other.isLoaded)
                    {
                        SceneManager.SetActiveScene(other);
                        break;
                    }
                }
            }

            return Addressables.UnloadSceneAsync(handle);
        }

        private static IEnumerator SwitchRoutine(string sceneAddress, string displayName)
        {
            var epoch = _epoch;
            _switching = true;

            // 文案走 Common.Localization（与主包共用同一套语言）。
            // 默认文案由主包的 DefaultLocalization 登记；若项目没登记（Get 返回 key 本身），兜底成中文。
            LoadingOverlay.Show(BuildLoadingText(sceneAddress, displayName));

            var handle = Addressables.LoadSceneAsync(sceneAddress, LoadSceneMode.Additive);
            while (!handle.IsDone)
            {
                LoadingOverlay.SetProgress(handle.PercentComplete);
                yield return null;
            }

            if (handle.Status != AsyncOperationStatus.Succeeded)
            {
                var errMsg = handle.OperationException?.Message;
                if (handle.IsValid())
                {
                    Addressables.Release(handle);
                }
                Debug.LogError($"[GameFlow] 场景加载失败（未标记 Addressable？）: {sceneAddress} ({errMsg})");
                LoadingOverlay.Hide();
                _switching = false;
                yield break;
            }

            if (epoch != _epoch)
            {
                // 加载途中游戏退出了：这份场景没人要，直接卸掉，别留在大厅里
                Addressables.UnloadSceneAsync(handle);
                LoadingOverlay.Hide();
                _switching = false;
                yield break;
            }

            _currentScene = sceneAddress;
            var loaded = handle.Result.Scene;
            if (loaded.IsValid())
            {
                SceneManager.SetActiveScene(loaded);
            }

            // 卸载上一个关卡，保留入口场景与容器
            if (_levelHandle.IsValid() && _levelHandle.Result.Scene != loaded)
            {
                var prevHandle = _levelHandle;
                _levelHandle = handle;
                var unload = Addressables.UnloadSceneAsync(prevHandle);
                while (!unload.IsDone)
                {
                    yield return null;
                }
            }
            else
            {
                _levelHandle = handle;
            }

            LoadingOverlay.SetProgress(1f);
            LoadingOverlay.Hide();
            _switching = false;
            Debug.Log($"[GameFlow] 关卡就绪: {sceneAddress}");
        }

        private static string BuildLoadingText(string sceneAddress, string displayName)
        {
            if (string.IsNullOrEmpty(displayName))
            {
                var plain = Localization.Get("ui.flow.loadingPlain");
                return plain == "ui.flow.loadingPlain" ? "加载中…" : plain;
            }

            var pattern = Localization.Get("ui.flow.loading");
            if (pattern == "ui.flow.loading")
            {
                pattern = "加载中… {0}";
            }

            return string.Format(pattern, displayName);
        }
    }

    /// <summary>
    /// 给静态类跑协程的宿主：首次使用时创建一个隐藏的 DontDestroyOnLoad 对象。
    /// 它是中立的基础设施，不随游戏退出销毁——这样切关途中退出时，切关协程还能活着
    /// 把自己加载的场景收干净（见 GameFlow.SwitchRoutine）。
    /// </summary>
    internal sealed class GameRuntimeHost : MonoBehaviour
    {
        private static GameRuntimeHost _instance;

        public static void Start(IEnumerator routine)
        {
            if (_instance == null)
            {
                var go = new GameObject("[GameRuntimeHost]") { hideFlags = HideFlags.HideInHierarchy };
                Object.DontDestroyOnLoad(go);
                _instance = go.AddComponent<GameRuntimeHost>();
            }

            _instance.StartCoroutine(routine);
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }
        }
    }
}
