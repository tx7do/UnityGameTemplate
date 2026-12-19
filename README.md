# 游戏工程模板

基于 Unity 6 + HybridCLR + Addressables 的**可直接开工**的游戏框架。

拿到手就是一个能进游戏、能存档、能放音效、能热更的项目；`Assets/Scripts/HotUpdate/` 里全是你的代码，
改完重新打包就能推给玩家，不用重发主包。

> 骨架来自 [UnityHybridClrTemplate](https://github.com/tx7do/UnityHybridClrTemplate) 的容器模型：
> 同一套代码既支持「单游戏」也支持「多游戏矩阵」，靠 `games.json` 的条目数切换，代码零改动。

## 30 秒开始

```
python tools/new_game.py mygame "我的游戏"   # 或 Unity 菜单 Game/新建游戏…（纯 C#，不依赖 Python）
```

然后：打开生成的 `Assets/AddressableAssets/Games/mygame/Scenes/Main.unity` 搭场景 →
`HotUpdate/1. Build HotUpdate Package` → `HotUpdate/Addressables/2. Build Addressables` →
菜单 `Game/本地热更服务器`（进 Play 会自动启动；也可以 `python tools/serve_hotupdate.py`）→ Play。

第一次在本机打开项目要先做一次性环境准备，见 [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md)。
出问题先开 `Game/热更诊断台` 跑一遍体检，大多数链路问题（清单不同步、入口断链、缓存损坏）它会直接给出原因和建议。

## 框架给了什么

| 能力 | 位置 |
|------|------|
| 游戏入口/退出/场景就绪回调 | `Assets/Scripts/HotUpdate/Home/GameMain.cs`（退出自动清场：常驻对象/句柄/关卡场景一次释放） |
| 关卡切换、重开、退出卸载 | `Assets/Scripts/HotUpdate/Home/GameFlow.cs` |
| 存档（原子写、备份恢复、版本迁移、可选加密） | `Assets/Scripts/HotUpdate/Home/SaveSystem.cs` |
| BGM/音效（缓存、跨场景常驻、淡入淡出、句柄随游戏释放） | `Assets/Scripts/HotUpdate/Home/AudioManager.cs` |
| 暂停（含切后台自动暂停 + 菜单给「继续」） | `Assets/Scripts/HotUpdate/Home/GamePause.cs` |
| 游戏内系统菜单（Esc/Android 返回键：继续/设置/返回大厅带确认） | `Assets/Scripts/HotUpdate/Home/SystemMenu.cs` |
| 事件总线（类型安全，解耦模块） | `Assets/Scripts/HotUpdate/Home/EventBus.cs` |
| GameObject 对象池 | `Assets/Scripts/HotUpdate/Home/ObjectPool.cs` |
| 极简补间（数值/移动/缩放/透明度） | `Assets/Scripts/HotUpdate/Home/Tween.cs` |
| 关卡切换加载遮罩 | `Assets/Scripts/HotUpdate/Home/LoadingOverlay.cs`（GameFlow 自动调用） |
| 资源加载（句柄登记、退出统一释放） | `Assets/Scripts/HotUpdate/Home/ResLoader.cs` |
| 退出清场作用域（常驻对象/清理回调登记） | `Assets/Scripts/HotUpdate/Home/GameScope.cs` |
| 全局玩家设置（音乐/音效/震动/帧率，主包与热更同源） | `Assets/Scripts/Common/Settings/PlayerSettings.cs` |
| 代码构建 UI（含安全区适配） | `Assets/Scripts/Common/UI/UiBuilder.cs`（主包与热更共用） |
| 设置面板（开关/帧率/语言/缓存清理，启动期与游戏内共用） | `Assets/Scripts/Common/UI/SettingsPanel.cs` |
| 安全区适配 / 返回键 / 震动 | `Common/UI/SafeAreaFitter`、`Common/Utilities/BackKey`、`Common/Utilities/Haptics` |
| 多语言（文案表 + 切换 + 事件，界面文案已接入） | `Assets/Scripts/Common/Localization/Localization.cs` |
| 多档存档（0..99 槽位，切换/枚举/清空） | `Assets/Scripts/HotUpdate/Home/SaveSystem.cs` |
| 最小可玩示例（加分/存档/切关卡，可删） | `Assets/Scripts/HotUpdate/Home/SampleGame.cs`、`LevelView.cs`、`LevelMarker.cs` |
| 新建游戏脚手架（菜单纯 C#） | 菜单 `Game/新建游戏…`、`tools/new_game.py`（命令行） |
| 一键 CI | `tools/ci.sh`（editmode / playmode / smoke / all 四种模式） |
| 热更诊断台（体检/清单比对/缓存校验/上线预检） | 菜单 `Game/热更诊断台` |
| 内置本地热更服务器（无需 Python） | 菜单 `Game/本地热更服务器` |
| 环境切换（dev/test/prod 多套服务器地址） | 菜单 `Game/切换环境…` |
| 部署上传（按资源→DLL→清单的安全顺序） | `tools/deploy.py` |
| 出包冒烟（Player 自检退出码） | 菜单 `Game/出包并冒烟`（出包→起服→自检一条龙）；或 Player 加 `--smoke-test` 启动，`tools/player_smoke.py` 一条命令 |
| 调试 HUD（FPS/内存/清单与游戏版本） | Player 加 `--debug-hud`，或菜单 `Game/调试/显示调试 HUD` |
| 清单签名（防 games.json 被篡改） | 菜单 `Game/清单签名/生成密钥对`，见 [docs/CRYPTO.md](docs/CRYPTO.md) |
| 资源/源码加密（默认关闭） | `Packages/com.tx7do.addressables-crypto/`，见 [docs/CRYPTO.md](docs/CRYPTO.md) |
| 热更 DLL 混淆（默认关闭） | 同上，`ObfuscateHotUpdateDlls` 勾选后接 Obfuz，含字符串加密 |
| 密钥三级下发（Server → Registry → Embedded） | 同上，「密钥来源」一节 |
| 入口名保护（清单存混淆名） | 同上，「入口名保护」一节 |
| 移动端小件（安全区适配 / 返回键 / 震动封装） | `Common/UI/SafeAreaFitter`、`Common/Utilities/BackKey`、`Common/Utilities/Haptics` |
| 出包 / 构建产物 / 存档目录 / 日志目录 | 菜单 `Game/…` |

容器、热更、版本门禁、离线兜底、失败重试这些底层机制已经写好并测过，
你要做的只是往 `Home/` 和各个游戏目录里写玩法。

## 目录约定

```
Assets/
├── Scripts/
│   ├── HotUpdate/              ← 你的游戏代码（全部可热更）
│   │   ├── Home/               ← 大厅游戏逻辑（入口、流程、存档、音频）
│   │   └── Games/
│   │       ├── Shared/         ← 所有游戏共用的代码
│   │       └── <GameName>/     ← 单个游戏，独立程序集
│   ├── Main/                   ← 容器（基本不用动）
│   └── Common/                 ← 主包与热更共享的契约/工具
├── AddressableAssets/
│   ├── Games/<gameId>/         ← 该游戏的场景/预制体/音频（自动打 label）
│   └── Scenes/Splash.unity     ← Splash 场景（主包内置）
└── HotUpdate/games.json        ← 游戏清单
```

资源放进 `Games/<gameId>/` 就会被自动标记为 Addressable，地址 `games/<gameId>/<相对路径>`，
label `games/<gameId>`。不用手点。

## 单游戏还是多游戏

| | 单游戏 | 多游戏矩阵 |
|---|---|---|
| `games.json` | 1 条 | N 条 |
| 启动 | 自动进入 | 先显示游戏大厅 |
| 下载 | 启动时下载该游戏 | 点哪个下哪个 |

两种形态用同一份代码。先用 1 条（`main`）把游戏做出来，之后加条目就变矩阵。

## 文档

- [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md) — 环境准备、第一份可玩内容、出包
- [docs/GAME_DEV.md](docs/GAME_DEV.md) — 写玩法时的约定与坑（场景、资源、程序集）
- [docs/HOTUPDATE_GUIDE.md](docs/HOTUPDATE_GUIDE.md) — 热更机制、打包链路、部署与排错
- [docs/CRYPTO.md](docs/CRYPTO.md) — 资源与热更 DLL 加密、混淆、密钥下发、入口名保护

## 注意事项

- HybridCLR 版本必须与 Unity 版本严格匹配，升级 Unity 时同步升级 `Packages/manifest.json` 里的包版本并重跑 Installer
- 热更 MonoBehaviour 不能挂在**主包**资源上（脚本会丢），要么放 Addressables，要么用主包占位组件转发
- 公共层（`Games/Shared`）会话内只加载一次，改了它要重启客户端
- 上线前把 `Game/打开部署配置` 里的 `serverBaseUrl` 换成正式 CDN（多套环境用 `Game/切换环境…`）
- 开了加密/混淆后，`games.json` 必须与热更 DLL **同批产出**（入口名与 DLL 内容一一对应），别单独替换其中一个；打包脚本会在加密后自动按密文回填清单哈希并签名
- 密钥不入库：`CryptoSettings.asset` 与 `symbol-mapping.xml`、签名私钥都已 gitignore，见 `docs/CRYPTO.md`
