# 玩法开发约定

框架已经处理了容器、热更、下载和场景加载，写玩法时只需要守住下面几条。

## 代码放在哪

| 内容 | 放哪 | 为什么 |
|------|------|--------|
| 你的玩法 | `Assets/Scripts/HotUpdate/Games/<GameName>/` | 独立程序集，可热更 |
| 全局逻辑（入口、存档、音频、UI 基类） | `Assets/Scripts/HotUpdate/Home/` | 所有游戏共用 |
| 多个游戏共用的东西 | `Assets/Scripts/HotUpdate/Games/Shared/` | 只下载一次 |
| 容器/热更机制 | `Assets/Scripts/Main/` | 基本不用动 |

`Assets/Scripts/HotUpdate/` 下的 asmdef 会被打包工具自动登记为热更程序集，新建程序集不用手改 Settings。

## 资源放在哪

```
Assets/AddressableAssets/Games/<gameId>/
├── Scenes/     ← 入口场景 Main.unity、关卡场景
├── Prefabs/
└── Audio/
```

打包时按目录自动标记 Addressable：地址 `games/<gameId>/<相对路径>`，label `games/<gameId>`。
场景在代码里按地址加载，别用 `SceneManager.LoadScene("名字")`——那样打包后找不到。

游戏外的资源（Bootstrap 场景、主包 UI）放 `Assets/AddressableAssets/` 其它目录，不进 label。

## UI 与文本

模板默认使用 **TextMeshPro**（`TextMeshProUGUI` / `TextMeshPro`），不要再用旧版 `UnityEngine.UI.Text`。

- 默认字体是 `Assets/TextMesh Pro/Resources/Fonts & Materials/NotoSansSC SDF.asset`（动态字体，**支持中文**，
  首次用到某个字时自动生成字形）。改默认字体：`TMP Settings.asset` 的 `Default Font Asset`。
- 字体文件 `Assets/TextMesh Pro/Fonts/NotoSansSC-Subset.ttf` 是**子集**（GB2312 常用字 7276 个 +
  常用标点/英文，3.6MB；全量 `NotoSansSC-VF.ttf` 17MB 留在同目录备查）。子集覆盖日常中文文案；
  要用生僻字就重新生成字体资产（`Tools/TMP/生成中文字体资产`，会优先用子集，找不到回退全量）。
- 想换成其它字体：放进 `Fonts/` → 右键 `Create/TextMeshPro/Font Asset`，再拖到 TMP Settings。
- 代码里建 UI 统一用 `Common.UI.UiBuilder`（`CreateText`/`CreateButton`/`CreateOverlayCanvas`/
  `SetBox`/`Stretch`，主包与热更侧共用；模板自带界面全部走它）。编辑器里退出 Play 时，
  Play 期间弄脏的 TMP 字体资产会被自动还原（`TmpFontAssetGuard`），防止运行时字形进版本库。
- 运行时通用的全屏加载遮罩用 `HotUpdate.Home.LoadingOverlay`（代码构建、跨场景常驻），
  不用自己再造一个；`GameFlow.LoadLevel` 已自动调用它。
- 动态字体会在运行时按需生成字形，首帧会有少量开销；固定文案多的界面可在编辑器里把字体
  切成 Static 并预生成字符集，或保留 Dynamic 并在加载时预热。

## 安全区与移动端小件

- **安全区**：贴边的 UI（标题、右上角按钮、底部提示）在刘海/挖孔屏上会被压住。
  节点摆好后调一次 `UiBuilder.FitSafeArea(rectTransform)`，它会挂 `SafeAreaFitter`
  并随屏幕变化自动重映射锚点。全屏底图不要加。
- **返回键**：PC 的 Esc、Android 返回键、手柄 B 统一用 `Common.Utilities.BackKey.PressedThisFrame()`。
  游戏内系统菜单已经接了；自己再处理返回键时用它，别硬编码 `KeyCode.Escape`。
- **震动**：`Common.Utilities.Haptics.Vibrate()`——尊重玩家的「震动」开关；
  直接调 `Handheld.Vibrate()` 会绕过设置。
- **帧率**：`Common.PlayerSettings.TargetFrameRate`（30/60/120，设置面板可切）。
  入口里调 `FrameRate.Apply()` 应用（模板的 `GameMain.Run` 已调）。

## 全局事件约定

跨模块的广播事件统一放 `Assets/Scripts/HotUpdate/Home/GameEvents.cs`，模块内部私有的可以直接定义在使用处。

- 事件类型用 `readonly struct`（或不可变 class），字段只读，发布方一次构造完整
- 命名用「过去式/事实」：`LevelLoaded`、`GamePaused`、`ScoreChanged`——是「已经发生」而不是「请求做什么」
- 同一事件不要在多个地方重复定义；引用 `GameEvents` 里的类型即可
- 订阅方负责在 `Exit()` / `OnDestroy` 里 `Unsubscribe`；全局事件由 `GameMain.Exit()` 自动 `EventBus.Clear()`
- 需要返回值/请求-响应的用直接调用，不要用事件

## 事件总线

模块之间用事件解耦，不要互相直接引用：

```csharp
struct PlayerDied { public int score; }

EventBus.Subscribe<PlayerDied>(OnPlayerDied);   // 订阅
EventBus.Publish(new PlayerDied { score = 100 }); // 发布
EventBus.Unsubscribe<PlayerDied>(OnPlayerDied);
```

- 事件用 `readonly struct` 或不可变 class
- 发布是同步的，回调里别做耗时操作
- 回调里增删订阅是安全的（快照遍历）
- `GameMain.Exit()` 会自动 `EventBus.Clear()`，游戏退出时不用手动清

## 对象池

子弹、特效、飘字等频繁创建销毁的对象用 `GameObjectPool`：

```csharp
var pool = new GameObjectPool(prefab, parent: transform, prewarm: 10);
var go = pool.Get(position, rotation);   // 取（没有空闲则实例化）
pool.Release(go);                        // 还（失活回收）
pool.Clear();                            // 销毁池内所有对象
```

一个池对应一种预制体，不要跨池复用同一对象。

## 补间（Tween）

不引入第三方库的极简补间，适合 UI 淡入淡出、按钮缩放、飘字等：

```csharp
Tween.To(1f, 0f, 0.3f, v => canvasGroup.alpha = v);            // 数值
Tween.FadeTo(canvasGroup, 0f, 0.25f);                          // CanvasGroup 透明度
Tween.MoveTo(transform, targetPos, 0.25f, Tween.Ease.OutQuad); // 世界坐标
Tween.ScaleTo(transform, Vector3.one * 1.1f, 0.15f, Tween.Ease.OutBack);
var handle = Tween.Delay(0.5f, () => Debug.Log("0.5s"));
handle.Stop();                                                 // 取消
```

- 默认用 `unscaledDeltaTime`（`GamePause` 暂停时 UI 动画仍可播）；传 `useUnscaled: false` 跟随暂停
- 缓动：`Linear / InQuad / OutQuad / InOutQuad / InCubic / OutCubic / InOutCubic / OutBack`

## 加载遮罩

`GameFlow.LoadLevel` 会自动 `LoadingOverlay.Show/Hide`，不需要手动管。
自己的异步加载想加遮罩：

```csharp
LoadingOverlay.Show("读取资源…");
LoadingOverlay.SetProgress(0.5f);
LoadingOverlay.Hide();
```

## 音量设置

`AudioManager.Instance.SetVolumes(bgm, sfx)` 会持久化到 `SaveSystem`（key `audio_settings`），
下次启动自动恢复；首次没有存档时用默认值（bgm 0.6 / sfx 1.0）。

## 玩家设置（PlayerSettings / GameSettings）

全局玩家设置只有一份数据：`Assets/Scripts/Common/Settings/PlayerSettings.cs`
（音乐 / 音效 / 震动开关 + 帧率上限），落在 `persistentDataPath/save/player_settings.json`，
**不随存档槽切换**。热更侧的 `GameSettings` 只是它的门面（保留旧 API，转发过去）：

```csharp
PlayerSettings.Music = false;     // 改值即落盘，并广播 PlayerSettings.Changed
PlayerSettings.TargetFrameRate = 30;
PlayerSettings.Changed += () => { /* 刷新界面 */ };

// 热更侧旧写法仍然可用（与 PlayerSettings 完全同源）：
GameSettings.Music = false;
GameSettings.Changed += e => { /* e.music / e.sfx / e.vibration */ };
```

`AudioManager` 已联动：`Music` 关掉时 BGM 静音，`Sfx` 关掉时 `PlaySfx` 直接跳过。
主包的启动期设置面板和游戏内的系统菜单读写的就是这一份数据，不存在「两边同步」的问题。

## 多语言（Localization）

`Assets/Scripts/Common/Localization/Localization.cs` 是一个零依赖的轻量多语言骨架：

```csharp
Localization.Init();                       // 启动时调一次，从 PlayerPrefs 恢复上次选择的语言
Localization.Language = "en";              // 切语言：自动落盘 + 广播 LanguageChanged
Localization.Get("ui.settings.music");     // 取文案（当前语言 → 中文兜底 → key 本身）
Localization.LanguageChanged += lang => { /* 刷新界面文案 */ };
```

- **文案表**：`Localization.SetTable(lang, dict)` 整体登记，`Set(lang, key, value)` 单条登记，
  `SetFallback(key, value)` 登记中文兜底。同语言重复登记是合并（新值覆盖旧值）。
- **兜底顺序**：当前语言 → 兜底（中文）→ key 本身（不抛异常，漏翻一眼可见）。
- **框架自带界面已接入**：`Main/UI/DefaultLocalization.cs` 里有中文/英文两套界面文案
  （热更界面、大厅、设置面板、示例玩法），启动时 `GameBootstrap` 调 `Localization.Init()` +
  `DefaultLocalization.Register()`；设置面板里有一个「语言」行，点一下在 `zh-CN`/`en` 之间切，
  所有界面文案随 `LanguageChanged` 立即刷新。
- **接自己的文案**：业务项目删掉 `DefaultLocalization`，改成从配置表/热更资源加载后调
  `SetTable` 即可；`Localization` 本身只依赖 `UnityEngine`（PlayerPrefs），放在 `Common` 程序集里，
  主包和热更层都能用。
- **字体**：中文默认字体是 NotoSansSC 子集，英文也用它渲染，不用额外配字体。
- 不需要多语言时：删掉 `Localization.cs`、`DefaultLocalization.cs`，把各处 `Localization.Get(...)`
  换回字面量即可，框架其它部分不受影响。

## 最小可玩示例（SampleGame，可删）

`Assets/Scripts/HotUpdate/Home/SampleGame.cs` 演示框架能力怎么拼起来，不是玩法：

- 点「加一分」→ `SampleGame.AddScore()` 改数据、`SaveSystem` 落盘、`EventBus.Publish(ScoreChanged)` 通知 UI
- 点「下一关」→ `GameFlow.LoadLevel("games/main/Levels/Level1|Level2")`，自动带加载遮罩
- 点「重置」→ 清空存档并切回第一关
- 分数只由 `LevelView` 订阅 `SampleEvents.ScoreChanged` 刷新，逻辑与 UI 不直接引用

涉及文件：`SampleGame.cs`、`LevelView.cs`（纯代码 UI）、`LevelMarker.cs`（关卡场景标记组件）、
`Assets/AddressableAssets/Games/main/Levels/Level1.unity|Level2.unity`。
入口在 `GameMain.Run()` 里用一行 `SampleGame.Enter()` 触发。

换成自己的玩法时：删掉这些文件与场景，再去掉 `GameMain.Run()` 里那一行即可，框架不依赖它们。

## 入口与退出

`GameMain.Run()` 在 DLL 加载完成、资源预下载完成后调用一次，紧接着加载入口场景。
`GameMain.Exit()` 在返回大厅/切游戏时调用。

在 `Run()` 里做的事：

- 应用帧率设置（`FrameRate.Apply()`，读 `Common.PlayerSettings`）
- 读存档槽（`SaveSystem.Init()`）、读全局设置（`GameSettings.Load()`）
- 挂切后台自动暂停监听器、游戏内系统菜单
- 订阅 `SceneManager.sceneLoaded`

在 `Exit()` 里对称地释放，顺序固定：

1. 退订场景事件、恢复暂停、清空事件总线
2. 把关卡场景交给 `GameFlow.UnloadCurrent()` 异步卸载
3. 卸载完成后统一清场：`GameScope.DisposeAll()`（先跑清理回调，再销毁常驻对象，
   停掉补间，释放 `ResLoader` 的全部句柄）

两者都要幂等——`Exit()` 可能在没初始化过的情况下被调到；清场若被卡住，
下次 `Run()` 会先补完再进入。

## 关卡切换

用 `GameFlow.LoadLevel("games/<gameId>/Levels/Level1")`，它会 Additive 加载新场景、
卸载旧场景、切换 ActiveScene，并挡住重入。重开用 `GameFlow.Restart()`。

入口场景本身由容器加载，不要自己再加载一次。

## 返回大厅 / 退出到主界面

```csharp
HotUpdate.Home.GameMain.ReturnToHall();
```

单游戏形态下等价于重进本游戏，矩阵形态下回到游戏列表。

## 暂停

`GamePause.Pause()` / `Resume()` / `Toggle()`，切后台自动暂停、回前台不自动恢复。
依赖 `Time.deltaTime` 的逻辑会自动停；用 `unscaledDeltaTime` 的（动画 UI 等）要自己判断 `GamePause.IsPaused`。

`Pause()`/`Resume()` 会广播 `GamePause.Paused` / `Resumed` 事件。

切后台自动暂停由 `GamePauseWatcher` 接线：`GameMain.Run()` 里 `Ensure()` 挂一个常驻监听器，
收到「切后台 / 失焦」时调 `GamePause.Pause()`。回到前台**不**自动恢复——而是由游戏内系统菜单
（`SystemMenu`，订阅了 `Paused` 事件）弹出来，等玩家自己点「继续」，避免玩家回来就被打死。
不需要自动暂停时删掉 `GamePauseWatcher.cs` 和 `GameMain` 里那一行即可。

## 游戏内系统菜单（SystemMenu，可删）

`Assets/Scripts/HotUpdate/Home/SystemMenu.cs`：按 Esc / Android 返回键呼出，
提供「继续 / 设置 / 返回大厅」，呼出即暂停、收起即恢复：

- 「返回大厅」带二次确认，防误触；确认后走 `GameMain.ReturnToHall()`。
- 「设置」打开的是 Common 的 `SettingsPanel`（与启动期主包面板同一个实例、同一份数据）。
- 自动暂停（切后台/失焦）时它自动弹出，玩家永远有「继续」可点。
- 标题下方显示「当前游戏 + 版本」——容器经 `Common.GameModule.GameRuntime`
  的信息桥（`CurrentGameId` / `CurrentGameVersion`）写入，返回大厅自动清空；
  矩阵形态下玩家随时知道自己在玩哪个版本。
- 返回键的处理优先级：设置面板 → 二次确认 → 菜单本身 → 呼出。
- 不需要就删掉本文件和 `GameMain.Run()` 里那一行。

## 资源加载（ResLoader）

热更代码里加载 Addressables 资源统一走 `HotUpdate.Home.ResLoader`——它记下每个句柄，
游戏退出时统一释放（以前直接调 Addressables，句柄从不释放，内存会带进下一款游戏）：

```csharp
var loader = ResLoader.Create();                    // 退出时自动 ReleaseAll
var clip = loader.Load<AudioClip>(address);         // 同步（首播卡顿就先 Preload）
var handle = loader.LoadAsync<GameObject>(address); // 异步
var go = loader.Instantiate("games/main/Prefabs/Enemy");
loader.ReleaseInstance(go);                         // 或等退出时统一释放
```

小宗零散加载可以直接用 `ResLoader.Shared`；`AudioManager`、`SceneProbe` 已经在用。
没有随游戏释放需求的（大厅常驻资源）用 `ResLoader.CreateUntracked()` 并自己 `Dispose()`。

## 退出清场（GameScope）

热更代码创建的常驻对象（`DontDestroyOnLoad` 的 UI、服务、单例）都要登记进 `GameScope`，
游戏退出（`GameMain.Exit`）时统一销毁——不登记的话，上一款游戏的 HUD、BGM、事件订阅
会被带进大厅和下一款游戏；单游戏形态下重新进入还会复用旧界面（订阅已被清掉，界面在却收不到事件）：

```csharp
var go = new GameObject("[MyService]");
DontDestroyOnLoad(go);
GameScope.Track(go);                        // 退出时自动销毁

GameScope.OnDispose(() => connection.Dispose());   // 非对象资源：退出时先跑这个
```

框架自带单例（AudioManager、LoadingOverlay、SystemMenu、GamePauseWatcher、ResLoader.Shared）
都已登记，玩法代码只要管好自己的。清理顺序：先跑 `OnDispose` 回调（后登记的先跑），
再销毁登记的对象，最后才卸载关卡场景（顺序在 `GameMain.Exit` 里排好了）。

`Exit()` 也会卸载 `GameFlow` 加载的关卡场景——容器只卸入口场景，Additive 的关卡归 `GameFlow.UnloadCurrent()` 管。

## 存档

```csharp
[Serializable] public class SaveData { public int level; public int coins; }

SaveSystem.Save("slot0", new SaveData { level = 3 });   // 返回 bool，false = 写失败
var data = SaveSystem.Load<SaveData>("slot0");
```

写在 `persistentDataPath/save/`，**原子替换**（先写 .tmp 再一步换掉旧文件，中途杀进程
不会损坏）+ **自动备份**（每次覆盖把旧文件留成 .bak，主文件损坏时自动从备份恢复）。
别把存档写进 `StreamingAssets`（只读）。

### 带版本号的存档（结构变了要迁移时）

```csharp
SaveSystem.SaveVersioned("progress", data, version: 3);
var data = SaveSystem.LoadVersioned<Progress>("progress", 3, Migrate);
// Migrate(fromVersion, json) 逐级把旧 JSON 升上来，返回 null = 迁移失败
string Migrate(int fromVersion, string json) { ... }
```

没加版本号之前写的老存档（整个文件就是数据）也能直接读。

### 可选加密

启动时调一次 `SaveSystem.SetEncryptionKey("口令")`，之后写入的存档都是 AES-256 密文；
没加密过的老文件照样读得出来，下次写入自动转密文。密钥在客户端里，
只防「随手改存档」，不防有心人。传 `null` 关闭加密。

### 多档存档（槽位）

`SaveSystem` 内置 0..99 共 100 个槽位，**槽 0 就是默认槽**（等价于老的单档行为，老存档原地兼容）：

```
persistentDataPath/save/
├── {key}.json          ← 槽 0（默认槽）
└── slot_1/{key}.json   ← 槽 1
    slot_2/{key}.json   ← 槽 2 …
```

```csharp
SaveSystem.Init();                  // 启动时调一次：从 PlayerPrefs 恢复上次的当前槽
SaveSystem.ActiveSlot = 2;          // 切换当前槽（落盘到 PlayerPrefs，下次启动还是它）
SaveSystem.SwitchSlot(2);           // 同上，另外广播 SaveEvents.SlotChanged(2)

SaveSystem.Save("sample_game", d);  // 读写都作用于「当前槽」
SaveSystem.Load<SaveData>("sample_game");
SaveSystem.Save(1, "sample_game", d);   // 也可以显式指定槽
SaveSystem.Load<SaveData>(1, "sample_game");

SaveSystem.ListSlots();             // 有存档的槽（含恒存在的槽 0），升序
SaveSystem.SlotHasAny(1);           // 某槽里有没有存档
SaveSystem.DeleteSlot(1);           // 清空某个槽
SaveSystem.SlotDir(1);              // 槽目录（槽 0 是 save/ 根，其它是 save/slot_N/）
```

- **换槽 = 换一整套数据**：每个 key 在每个槽里是独立文件，互不影响；`GameSettings`、
  `AudioManager` 的存档也按槽分开（它们走的是 `SaveSystem` 的当前槽）。
- **切槽后要自己刷新界面**：`SaveSystem.SwitchSlot` 会广播 `SaveEvents.SlotChanged`，
  订阅它刷新即可（示例玩法 `LevelView` 的左上角「存档 N」按钮就是这么做的：
  点一下切到下一个槽，再走一次 `SampleGame.Enter()` 按新档刷新）。
- **示例玩法里的切槽**：`SampleGame.SwitchSlot(n)`（内部调 `SaveSystem.SwitchSlot` + 丢弃
  内存态 + 广播新档分数），`SampleGame.ActiveSlot` 读当前槽。
- 多档存档不需要额外配置：槽 0 就是老目录，不迁移、不改文件名。

## 必须知道的坑

**热更脚本不能挂在主包资源上。** 主包预制体引用热更组件，序列化时会丢脚本变 Missing。
主包资源需要热更行为时：主包放一个空壳组件，运行时把调用转发给热更程序集；
或者干脆把预制体放进 Addressables（加载晚于 DLL，脚本能正常还原）。

**公共层改了要重启客户端。** 程序集在会话内只加载一次，避免类型身份不一致。
公共层不要放频繁改动的东西。

**`dlls` 顺序是依赖序。** 新游戏的 dlls 里 `Hot.Game.Shared.dll` 排第一，自己的程序集在后。
漏了会运行时报找不到类型。

**别在热更代码里引用主包程序集。** 热更侧只能看到 `Common` 和 Unity 包；需要主包能力走
`Common` 里的接口（参考 `GameRuntime` 的写法）。

**改了资源要重跑 Addressables 打包。** 只跑代码打包的话，远程还是旧资源。

**游戏 id 用小写 + 下划线。** 它同时是目录名、label 和程序集名的一部分，大写容易出跨平台问题。

## 调试

- 编辑器里 DLL 由 Unity 自动加载，不走下载；只有 IL2CPP player 才真正验证热更路径
- `HotUpdate/8. Clear Local HotUpdate Cache` 模拟首次安装
- `Game/打开存档目录`、`Game/打开 Player 日志目录`
- `Splash.unity` 上的 `ConsoleToScreen` 会把日志打到屏幕上，真机调试用
- 调试 HUD（FPS / 内存 / 清单与游戏版本）：菜单 `Game/调试/显示调试 HUD`，或 Player 加 `--debug-hud`
- **出包冒烟一条龙**：菜单 `Game/出包并冒烟`——出包 → 自动起本地服务器 → 带 `--smoke-test` 跑 Player →
  按退出码弹结果（0 进入游戏 / 1 流程失败 / 2 超时）。Editor 测不到的真机路径（读 DLL → 解密 →
  Assembly.Load、AOT 元数据）靠它自动化；已有产物只跑冒烟用 `Game/出包冒烟（已有产物）`
- 场景切换的空白帧由 `Main/UI/ScreenFader` 挡住：它挂在容器下并 `DontDestroyOnLoad`，
  加载前盖黑、新场景渲染出首帧后再淡出。**不要删它**，否则 Splash 结束进游戏会露空白
- 你自己的场景如果在 `Awake/Start` 里要等异步数据，记得那几帧已经被遮罩盖住了，
  数据好了再撤遮罩（参考 `GameBootstrap.EnterGameRoutine` 的写法）

## 单元测试

`Assets/Tests` 下的用例：

| 程序集 | 覆盖 |
|--------|------|
| `EditorTests` | 清单契约（`GameRegistryTests` + 新字段往返）、版本门禁（`VersionUtilsTests`）、MD5/加密（`CryptoUtilsTests`）、事件总线（`EventBusTests`）、缓动曲线（`TweenTests`）、热更配置（`HotUpdateConfigTests` + 环境列表）、更新管理（`GameUpdateManagerTests` + 事务切换/上一版回退 `GameUpdateManagerSwapTests`）、混淆映射（`ObfuzMappingReaderTests`）、加载器（`HotUpdateLoaderTests`）、平台判定（`PlatformUtilsTests`）、服务端密钥注入（`CryptoKeyFetcherTests`）、返回大厅契约（`GameBootstrapTests`）、屏幕日志（`ConsoleToScreenTests`）、多语言（`LocalizationTests`）、清单签名（`RegistrySignatureTests`）、原子写文件（`AtomicFileTests`）、字节格式化（`FormatUtilTests`）、全局玩家设置（`PlayerSettingsTests`）、打包流水线（`HotUpdateBuildPipelineTests`：哈希回填/清单签名）、内置热更服务器（`HotUpdateLocalServerTests`：文件服务/密钥兜底/404/穿越防护）、小工具契约（`MiscUtilityTests`：震动/帧率/缓存统计/冒烟空转/返回键）、**下载路径真 HTTP 集成**（`GameUpdateManagerNetworkTests`：对着内置测试服务器真实下载，锁「MD5 不符时现有文件分毫不动」）、**空闲超时契约**（`GameUpdateManagerIdleTimeoutTests`：节流服务器证明「慢而不断必须成功、真卡死按空闲判失败」）、环境列表（`HotUpdateEnvironmentTests`）、入口可解析性/catalog 版本/产物查找（`AuditRoundFourTests`） |
| `PlayModeTests` | 端到端冒烟（`HotUpdateFlowSmokeTests`）、对象池（`ObjectPoolTests`）、最小示例（`SampleGameTests`）、存档与多档槽位（`SaveSystemTests`）与存档加固（`SaveSystemHardeningTests`：备份恢复/版本迁移/加密）、暂停与切后台（`GamePauseTests`）、游戏内系统菜单（`SystemMenuTests`）、退出清场（`GameScopeTests`）、资源加载器（`ResLoaderTests`）、关卡卸载（`GameFlowUnloadTests`）、安全区（`SafeAreaFitterTests`）、补间运行时（`TweenRuntimeTests`）、加载遮罩（`LoadingOverlayTests`）、切关流程（`GameFlowTests`）、过渡遮罩（`ScreenFaderTests`）、热更界面（`PatchUITests` + 下载统计/去更新按钮）、游戏大厅与多语言刷新（`GameHallUITests`）、音频管理（`AudioManagerTests`）与 BGM 淡入淡出（`AudioManagerFadeTests`）、服务端密钥拉取（`CryptoKeyFetcherTests`）、玩家设置（`GameSettingsTests` + 门面转发）、启动期设置面板（`SettingsPanelTests` + 帧率/缓存行） |

改了 `games.json` 结构、版本比较、事件总线或缓动逻辑后，跑一遍 `Window → General → Test Runner`。

命令行跑法（不用开编辑器）：

```bash
# 全量 EditMode（当前 206 项）
unity test . --mode EditMode -o Logs/test.xml
# 只跑某个夹具
unity test . --mode EditMode --filter "EventBusTests" -o Logs/test.xml
# PlayMode（需要先打包并起本地热更服务器，冒烟用例才跑得过；当前 206 项）
unity test . --mode PlayMode -o Logs/test.xml
```

### 一键 CI（打包 + 测试 + 起服务器）

`tools/ci.sh` 把「EditMode 单测 → 热更打包 → 起本地服务器 → PlayMode 冒烟」串成一条命令：

```bash
bash tools/ci.sh            # 全流程（默认）
bash tools/ci.sh editmode   # 只跑 EditMode 单测
bash tools/ci.sh playmode   # 只跑 PlayMode 冒烟（假定已打包；脚本自己起/停服务器）
bash tools/ci.sh smoke      # 出包冒烟（需已出包且本地热更服务器在跑）
```

- 脚本默认用 `unity` 包装脚本（`unity test` / `unity run` 会等进程结束并透传退出码），
  找不到再退回 `UNITY` 环境变量或本机 Unity 路径。
- 结果文件在 `Logs/ci_EditMode.xml`、`Logs/ci_PlayMode.xml`；任一步失败脚本以非 0 退出。
- 打包走 `EditorTools.HotUpdateBuildEditor.BuildHotUpdatePackage`（与菜单「一键打包」同路径）。
- 端口用 `HOTUPDATE_PORT` 覆盖（默认 8080）；退出时 trap 自动杀掉服务器。
