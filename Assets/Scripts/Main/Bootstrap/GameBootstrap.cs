using System.Collections;
using Common.GameModule;
using Common.Localization;
using Common.Utilities;
using Main.Config;
using Main.Games;
using Main.HybridCLR;
using Main.UI;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace Main.Bootstrap
{
    /// <summary>
    /// 游戏容器入口：单游戏与多游戏矩阵共用的一条流程。
    ///
    /// 流程：
    /// 1. 初始化 HybridCLR（加载 AOT 补充元数据）
    /// 2. 获取注册表：远程 games.json → 失败回退 StreamingAssets 内置
    /// 3. 全局最低 App 版本门禁（registry.minAppVersion）
    /// 4. 初始化 Addressables
    /// 5. 分形态：
    ///    - games 只有 1 条 → 自动进入（等价于旧"单游戏整体热更"体验）
    ///    - games 有 N 条   → 显示游戏大厅，点击后按需下载并进入
    ///
    /// 进入单个游戏（EnterGameRoutine）：
    /// 按游戏对比版本 → 下载其 DLL（MD5 校验）→ Assembly.Load（跨游戏去重）
    /// → 执行该游戏入口 → 按其 label 预下载资源 → 加载其入口场景。
    ///
    /// 失败策略：
    /// - 注册表/某游戏的下载失败：显示重试，重试只重跑当前环节
    /// - App 版本低于门禁：阻断并提示更新 App（无重试）
    /// - 服务器完全不可达：回退内置清单与内置 DLL（离线可玩内置版本）
    ///
    /// 部署参数（服务器地址、超时）来自 Resources/HotUpdateConfig.asset；
    /// 游戏清单的"定义"在 Assets/HotUpdate/games.json，由打包工具发布。
    /// 将此组件挂载到 Splash 场景（Splash.unity）中的 GameObject 上。
    /// </summary>
    public class GameBootstrap : MonoBehaviour
    {
        [Header("代码热更新")]
        [Tooltip("是否联网检查更新。关闭 = 离线模式，直接使用 StreamingAssets 内置清单与 DLL。")]
        [SerializeField] private bool enableHotUpdate = true;

        private HotUpdateConfig _config;
        private PatchUI _ui;
        private GameHallUI _hall;
        private GameRegistry _builtinRegistry;
        private GameInfo _currentGame;
        private Coroutine _flowCoroutine;
        private AsyncOperationHandle<SceneInstance> _sceneHandle;
        private bool _returning;
        private System.Action _returnToHallHandler;
        private ScreenFader _fader;
        private SettingsPanel _settings;

        private static void Log(string msg)
        {
            Debug.Log($"[GameBootstrap] {msg}");
        }

        private void Start()
        {
            Application.targetFrameRate = 60;

            // 容器必须跨场景存活：子游戏场景以 Single 模式加载会销毁 Splash 场景，
            // 只有 DontDestroyOnLoad 才能让游戏内调用 GameRuntime.RequestReturnToHall 得到响应
            DontDestroyOnLoad(gameObject);
            _returnToHallHandler = ReturnToHall;
            GameRuntime.ReturnToHallHandler = _returnToHallHandler;

            _config = HotUpdateConfig.Load();
            GameUpdateManager.Configure(_config);

            // 过渡遮罩挂在容器下（已 DontDestroyOnLoad），与场景切换解耦，用于挡住空白帧
            _fader = ScreenFader.Ensure(transform);

            // 多语言：先恢复上次选择的语言并登记框架自带文案表，再建界面（界面文字都走 Localization.Get）
            Localization.Init();
            DefaultLocalization.Register();

            _ui = PatchUI.Create(transform);
            _ui.SetVersions(Application.version, null);

            // 启动期设置面板（音乐/音效/震动）：挂到常驻容器下，右上角「设置」按钮打开。
            // 此时热更代码还没加载，开关值先由面板自己保存；等热更 DLL 加载完（进入游戏）后，
            // 用 HotUpdate.Home.GameSettings.Apply 把值同步过去（见 EnterGameRoutine）。
            _settings = SettingsPanel.Ensure(transform, OnSettingsChanged);
            _ui.ShowSettingsButton(() => _settings.Show());

            // 启动画面首帧之后淡出，露出进度面板
            StartCoroutine(RevealAfterFirstFrame());

            Log($"启动容器流程（服务器: {_config.ServerBaseUrl}）");
            _flowCoroutine = StartCoroutine(RunFlow());
        }

        private void OnDestroy()
        {
            // 只清理自己注册的处理器，避免残留已销毁对象的引用
            if (GameRuntime.ReturnToHallHandler == _returnToHallHandler)
            {
                GameRuntime.ReturnToHallHandler = null;
            }
        }

        /// <summary>启动期设置面板改值：热更侧还没加载时先记着，加载后再同步（见 EnterGameRoutine）。</summary>
        private void OnSettingsChanged(bool music, bool sfx, bool vibration)
        {
            Debug.Log($"[GameBootstrap] 设置变更: music={music}, sfx={sfx}, vibration={vibration}");
        }

        /// <summary>把启动期面板的开关值同步给热更侧的 GameSettings（热更 DLL 加载完成后调用）。</summary>
        private void SyncSettingsToHotUpdate()
        {
            if (_settings == null)
            {
                return;
            }

            var type = System.Type.GetType("HotUpdate.Home.GameSettings, HotUpdate");
            var apply = type?.GetMethod("Apply",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (apply == null)
            {
                return;
            }

            apply.Invoke(null, new object[] { _settings.Music, _settings.Sfx, _settings.Vibration });
        }

        /// <summary>等首帧渲染完成后再淡出启动遮罩，避免启动瞬间露出天空盒。</summary>
        private IEnumerator RevealAfterFirstFrame()
        {
            yield return null;
            _fader.Reveal();
        }

        // ── 启动流程 ──────────────────────────────────────────────

        private IEnumerator RunFlow()
        {
            _ui.SetStepKey("ui.patch.step.init");
            _ui.SetIndeterminate();

            // ① HybridCLR：加载 AOT 补充元数据
            Log("① 初始化 HybridCLR");
            HybridClrManager.Initialize();
            Log("HybridCLR 初始化完成");

            // ② 获取注册表（远程优先，内置兜底）
            _ui.SetStepKey("ui.patch.step.fetchRegistry");
            Log("② 获取游戏注册表");
            _builtinRegistry = GameUpdateManager.GetBuiltinRegistry();

            GameRegistry registry = null;
            if (enableHotUpdate)
            {
                var fetchTask = GameUpdateManager.FetchRemoteRegistry();
                yield return WaitForTask(fetchTask);
                if (!fetchTask.IsFaulted)
                {
                    registry = fetchTask.Result;
                }
                else
                {
                    Log($"获取远程注册表异常: {fetchTask.Exception?.GetBaseException().Message}");
                }
            }

            registry ??= _builtinRegistry;
            if (registry?.games == null || registry.games.Count == 0)
            {
                _ui.ShowRetry(Localization.Get("ui.patch.step.registryFailed"), RetryFlow);
                yield break;
            }

            Log($"注册表就绪: {registry.games.Count} 个游戏 (version={registry.version ?? "内置"})");
            _ui.SetVersions(Application.version, registry.version);

            // 注册表里的加密密钥（若配置启用了 UseRegistryKey）。
            // 必须早于任何加密资源的加载，所以放在这里而不是进入游戏时。
            //
            // 注：cryptoKey 已经是最终密钥（开启按版本轮换时，构建期已把它
            // 算成 Hash(Key + version) 写进去了），这里直接用，不再派生。
            if (!string.IsNullOrEmpty(registry.cryptoKey))
            {
                AddressablesCrypto.CryptoSettings.ApplyRegistryKey(registry.cryptoKey);
                Log("已应用注册表下发的加密密钥");
            }

            // 服务端下发密钥（若配置启用了 UseServerKey）。
            // 最强的一档：密钥不落盘，只有问过服务器才拿到。
            // 必须在加载任何加密资源之前 —— 和注册表密钥同理。
            if (AddressablesCrypto.CryptoSettings.Instance != null
                && AddressablesCrypto.CryptoSettings.Instance.UseServerKey)
            {
                var keyOk = false;
                yield return CryptoKeyFetcher.FetchRoutine(
                    _config.ServerBaseUrl, onDone: ok => keyOk = ok);

                if (keyOk)
                {
                    Log("已应用服务器下发的加密密钥");
                }
                else
                {
                    // 拉不到就回落：密钥来源链会自己降到 Registry / Embedded，
                    // 这里只提示一句，不阻断流程
                    Log("服务端密钥拉取失败，回落至下一档密钥来源");
                }
            }

            // ③ 全局最低 App 版本门禁
            if (VersionUtils.IsBelow(Application.version, registry.minAppVersion))
            {
                var message = DefaultLocalization.Format("ui.patch.step.appTooOld.message",
                    Application.version, registry.minAppVersion);
                Log(message);
                _ui.SetStepKey("ui.patch.step.appTooOld");
                _ui.ShowBlocking(message);
                yield break;
            }

            // ④ 初始化 Addressables（进入任何游戏前都需要）
            _ui.SetStepKey("ui.patch.step.initAddressables");
            Log("④ 初始化 Addressables");
            // autoReleaseHandle 必须为 false：若 catalog 已缓存，初始化会在协程恢复前完成，
            // 自动释放后的句柄再读 Status 会抛 invalid operation handle
            var initHandle = Addressables.InitializeAsync(autoReleaseHandle: false);
            yield return initHandle;

            if (initHandle.Status != AsyncOperationStatus.Succeeded)
            {
                Log("Addressables 初始化失败，无法加载游戏场景");
                _ui.ShowRetry(DefaultLocalization.Format("ui.patch.step.addressablesFailed",
                    initHandle.OperationException?.Message), RetryFlow);
                Addressables.Release(initHandle);
                yield break;
            }

            Log("Addressables 初始化成功");
            Addressables.Release(initHandle);

            // ⑤ 分形态
            if (registry.games.Count == 1)
            {
                Log("⑤ 单游戏形态，自动进入");
                yield return EnterGameRoutine(registry.games[0]);
            }
            else
            {
                Log($"⑤ 矩阵形态（{registry.games.Count} 个游戏），显示大厅");
                ShowHall(registry);
            }
        }

        /// <summary>重试：重跑当前环节（整个启动流程，或当前进入的游戏）。</summary>
        private void RetryFlow()
        {
            Log("用户触发重试");
            if (_flowCoroutine != null)
            {
                StopCoroutine(_flowCoroutine);
            }

            _flowCoroutine = _currentGame != null
                ? StartCoroutine(EnterGameRoutine(_currentGame))
                : StartCoroutine(RunFlow());
        }

        // ── 进入单个游戏 ──────────────────────────────────────────

        /// <summary>
        /// 按需更新并进入一个游戏。单游戏形态由启动流程调用；矩阵形态由大厅按钮触发。
        /// </summary>
        public void EnterGame(GameInfo game)
        {
            _currentGame = game;
            if (_flowCoroutine != null)
            {
                StopCoroutine(_flowCoroutine);
            }

            _flowCoroutine = StartCoroutine(EnterGameRoutine(game));
        }

        private IEnumerator EnterGameRoutine(GameInfo remoteGame)
        {
            _currentGame = remoteGame;
            var gameName = string.IsNullOrEmpty(remoteGame.name) ? remoteGame.id : remoteGame.name;
            _ui.Show(); // 从大厅进入时确保 PatchUI 可见
            _ui.SetStepKey("ui.patch.step.enterGame", gameName);
            _ui.SetIndeterminate();

            // 1) 按游戏检查并下载代码
            var local = GameUpdateManager.ResolveLocal(remoteGame, _builtinRegistry);
            var effective = local ?? remoteGame;
            if (enableHotUpdate && GameUpdateManager.HasUpdate(remoteGame, local))
            {
                _ui.SetStepKey("ui.patch.step.downloadGame", gameName, remoteGame.version);
                Log($"[{remoteGame.id}] 发现新版本 {remoteGame.version}，开始下载");
                var downloadTask = GameUpdateManager.DownloadGame(remoteGame, OnDownloadProgress);
                yield return WaitForTask(downloadTask);

                if (downloadTask.IsFaulted)
                {
                    FailRetryable($"{gameName} 下载失败: {downloadTask.Exception?.GetBaseException().Message}");
                    yield break;
                }

                if (!downloadTask.Result)
                {
                    FailRetryable($"{gameName} 下载失败（校验或写入错误）");
                    yield break;
                }

                effective = remoteGame;
                Log($"[{remoteGame.id}] 下载成功");
            }

            _ui.SetVersions(Application.version, effective.version);

            // 2) 加载热更程序集并执行该游戏入口
            _ui.SetStepKey("ui.patch.step.loadHotCode", gameName);
            _ui.SetIndeterminate();
            if (!HotUpdateLoader.EnsureLoaded(effective, Log) || !HotUpdateLoader.InvokeEntry(effective, Log))
            {
                // 入口失败意味着该游戏逻辑不可用，与整体降级不同，这里选择可重试阻断
                FailRetryable($"{gameName} 热更代码加载失败，详见日志");
                yield break;
            }

            // 热更代码已加载：把启动期设置面板的开关值同步给 HotUpdate.Home.GameSettings
            SyncSettingsToHotUpdate();

            // 3) 按该游戏的 label 预下载资源；失败不阻塞（场景加载会按需拉取）
            //    先解析 label 对应的全部资源位置再下载：label 常同时命中场景与预制体等不同类型，
            //    直接 DownloadDependenciesAsync(label) 会因类型歧义抛 InvalidKeyException
            _ui.SetStepKey("ui.patch.step.downloadAssets", gameName);
            _ui.SetIndeterminate();
            Log($"[{remoteGame.id}] 预下载资源 (label={effective.label})");
            var locHandle = Addressables.LoadResourceLocationsAsync(effective.label, typeof(object));
            while (!locHandle.IsDone)
            {
                yield return null;
            }

            if (locHandle.Status == AsyncOperationStatus.Succeeded
                && locHandle.Result != null
                && locHandle.Result.Count > 0)
            {
                Log($"[{remoteGame.id}] label 命中 {locHandle.Result.Count} 个资源位置，开始下载");
                // autoReleaseHandle 必须 false：自动释放后读 Status 会抛 invalid operation handle
                var downloadHandle = Addressables.DownloadDependenciesAsync(locHandle.Result, false);
                while (!downloadHandle.IsDone)
                {
                    OnDownloadProgress(downloadHandle.PercentComplete);
                    yield return null;
                }

                if (downloadHandle.Status == AsyncOperationStatus.Succeeded)
                {
                    Log($"[{remoteGame.id}] 资源就绪");
                }
                else
                {
                    Log($"[{remoteGame.id}] 资源预下载失败（加载时按需拉取）: {downloadHandle.OperationException?.Message}");
                }

                Addressables.Release(downloadHandle);
            }
            else
            {
                Log($"[{remoteGame.id}] label '{effective.label}' 未匹配到资源，跳过预下载");
            }

            Addressables.Release(locHandle);

            // 4) 加载该游戏的入口场景
            //    先盖住：Single 模式在新场景激活的同一帧就会销毁 Splash 场景，
            //    期间游戏场景若尚未渲染出内容就会露出空白帧
            _ui.SetStepKey("ui.patch.step.loadScene", gameName);
            if (!ScreenFader.IsCovered)
            {
                _fader.SetImmediate(0f);
            }

            _fader.Cover();
            var loadHandle = Addressables.LoadSceneAsync(effective.scene);
            while (!loadHandle.IsDone)
            {
                _ui.SetProgress(loadHandle.PercentComplete);
                OnDownloadProgress(loadHandle.PercentComplete);
                yield return null;
            }

            if (loadHandle.Status != AsyncOperationStatus.Succeeded)
            {
                _fader.Reveal();
                FailRetryable(
                    $"{gameName} 场景加载失败：\n{loadHandle.OperationException?.Message}\n\n" +
                    $"请确认已执行 Addressables 打包（场景地址 '{effective.scene}'）且服务器已启动。");
                yield break;
            }

            // 保存场景句柄，返回大厅时用于正确卸载（Single 模式下 Splash 场景已卸载，
            // 但容器对象因 DontDestroyOnLoad 存活）
            _sceneHandle = loadHandle;

            // 等一帧让新场景的相机完成清屏与首帧渲染，再撤掉遮罩，避免露出中间空白
            yield return null;
            _ui.Hide();
            _fader.Reveal();
            Log($"[{remoteGame.id}] 进入完成: {effective.scene}");
        }

        /// <summary>
        /// 返回大厅（供热更代码经 <see cref="GameRuntime.RequestReturnToHall"/> 触发）。
        /// 执行该游戏的退出方法 → 卸载其场景 → 重跑容器流程
        /// （矩阵形态回到大厅，单游戏形态重新进入该游戏）。
        /// </summary>
        public void ReturnToHall()
        {
            if (_returning || _currentGame == null)
            {
                return;
            }

            _returning = true;
            if (_flowCoroutine != null)
            {
                StopCoroutine(_flowCoroutine);
            }

            _flowCoroutine = StartCoroutine(ReturnToHallRoutine());
        }

        private IEnumerator ReturnToHallRoutine()
        {
            var game = _currentGame;
            Log($"[{game.id}] 收到返回大厅请求");
            HotUpdateLoader.InvokeExit(game, Log);

            if (_sceneHandle.IsValid())
            {
                // Unity 不允许卸载"最后一个已加载场景"：先建空场景承托再卸载子游戏场景
                // （容器对象是 DontDestroyOnLoad，不依赖任何场景）
                var placeholder = SceneManager.CreateScene("__HallPlaceholder");
                SceneManager.SetActiveScene(placeholder);

                // autoReleaseHandle 必须 false：默认 true 会在完成时自动释放，
                // 之后再读到已释放的句柄会抛 invalid operation handle
                var unloadHandle = Addressables.UnloadSceneAsync(_sceneHandle, autoReleaseHandle: false);
                while (!unloadHandle.IsDone)
                {
                    yield return null;
                }

                if (unloadHandle.Status == AsyncOperationStatus.Succeeded)
                {
                    Log($"[{game.id}] 场景已卸载");
                }
                else
                {
                    Log($"[{game.id}] 场景卸载失败: {unloadHandle.OperationException?.Message}");
                }

                Addressables.Release(unloadHandle);
                // _sceneHandle 不能再手动 Release：UnloadSceneOp 完成回调里已把传入的
                // 场景句柄一并 Release（SceneProvider.UnloadSceneCompleted），
                // autoReleaseHandle 只作用于 unload 句柄本身。再释放会抛 invalid handle。
                _sceneHandle = default;
            }

            _currentGame = null;
            _returning = false;
            _fader.Cover();
            _ui.Show();
            Log("返回大厅，重新执行容器流程");
            _flowCoroutine = StartCoroutine(RunFlow());
            yield return null;
            _fader.Reveal();
        }

        private void FailRetryable(string message)
        {
            Log(message);
            _ui.SetStepKey("ui.patch.step.error");
            _ui.ShowRetry(message, RetryFlow);
        }

        // ── 大厅 ──────────────────────────────────────────────────

        private void ShowHall(GameRegistry registry)
        {
            _ui.Hide();

            // 从游戏返回大厅会重复进入这里：先销毁旧大厅，重建以刷新各游戏状态
            if (_hall != null)
            {
                Destroy(_hall.gameObject);
            }

            _hall = GameHallUI.Create(transform, registry, _builtinRegistry, game =>
            {
                _hall?.Hide(); // 收起大厅，避免补丁面板下方按钮仍可点击
                EnterGame(game);
            });
        }

        // ── 辅助 ──────────────────────────────────────────────────

        /// <summary>将 Task 转为 IEnumerator，在协程中逐帧等待完成。</summary>
        private static IEnumerator WaitForTask(System.Threading.Tasks.Task task)
        {
            while (!task.IsCompleted)
            {
                yield return null;
            }
        }

        private void OnDownloadProgress(float progress)
        {
            _ui.SetProgress(progress);
            var percent = Mathf.RoundToInt(progress * 100f);
            if (percent % 10 == 0)
            {
                Log($"下载进度: {percent}%");
            }
        }
    }
}
