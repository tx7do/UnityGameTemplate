using System.Collections;
using Common.Localization;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace HotUpdate.Game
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
    /// </summary>
    public static class GameFlow
    {
        private static string _currentScene;
        private static bool _switching;
        private static AsyncOperationHandle<SceneInstance> _levelHandle;

        /// <summary>当前正在玩的场景地址（由 LoadLevel 维护）。</summary>
        public static string CurrentScene => _currentScene;

        /// <summary>
        /// 切到某个关卡场景（地址形如 "games/&lt;gameId&gt;/levels/&lt;name&gt;"）。
        /// 首个关卡也可以由入口场景在 Start 里调用。
        /// </summary>
        public static void LoadLevel(string sceneAddress)
        {
            if (_switching)
            {
                Debug.LogWarning($"[GameFlow] 场景切换中，忽略: {sceneAddress}");
                return;
            }

            GameRuntimeHost.Start(SwitchRoutine(sceneAddress));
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

        private static IEnumerator SwitchRoutine(string sceneAddress)
        {
            _switching = true;

            // 文案走 Common.Localization（与主包共用同一套语言）。
            // 默认文案由 Main 的 DefaultLocalization 登记（key = ui.flow.loading）；
            // 若项目没登记（Get 返回 key 本身），兜底成「加载中… {0}」。
            var pattern = Localization.Get("ui.flow.loading");
            if (pattern == "ui.flow.loading")
            {
                pattern = "加载中… {0}";
            }

            LoadingOverlay.Show(string.Format(pattern, sceneAddress));

            var handle = Addressables.LoadSceneAsync(sceneAddress, LoadSceneMode.Additive);
            while (!handle.IsDone)
            {
                LoadingOverlay.SetProgress(handle.PercentComplete);
                yield return null;
            }

            if (handle.Status != AsyncOperationStatus.Succeeded)
            {
                Debug.LogError($"[GameFlow] 场景加载失败（未标记 Addressable？）: {sceneAddress} " +
                               $"({handle.OperationException?.Message})");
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
    }

    /// <summary>
    /// 给静态类跑协程的宿主：首次使用时创建一个隐藏的 DontDestroyOnLoad 对象。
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
