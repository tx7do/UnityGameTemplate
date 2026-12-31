# UnityGameTemplate（Unity 6 游戏工程模板）

[English](README.md) | **简体中文** | [日本語](README.ja.md)

基于 **Unity 6 + HybridCLR + Addressables** 的可直接开工的游戏工程模板，内置存档、音频、暂停、多语言、全局设置、系统菜单、热更链路、诊断台、加密/混淆钩子、CI 脚本以及 **GoWind UBA 埋点 SDK**。

> **容器模型**：同一套代码既支持「单游戏」也支持「多游戏矩阵」，靠 `Assets/HotUpdate/games.json` 的条目数切换，代码零改动。

---

## 目录

- [快速开始](#快速开始)
- [内置能力一览](#内置能力一览)
- [目录结构](#目录结构)
- [单游戏 vs 多游戏模式](#单游戏-vs-多游戏模式)
- [启动参数与常用命令](#启动参数与常用命令)
- [文档导航](#文档导航)
- [环境要求](#环境要求)
- [注意事项](#注意事项)
- [许可](#许可)

---

## 快速开始

### 1. 新建子游戏

```bash
python tools/new_game.py mygame "我的游戏"   # 或 Unity 菜单 Game/新建游戏…（纯 C#，不依赖 Python）
```

### 2. 打包与运行

1. 打开生成的 `Assets/AddressableAssets/Games/mygame/Scenes/Main.unity` 搭场景。
2. 运行 `HotUpdate/1. Build HotUpdate Package` → `HotUpdate/Addressables/2. Build Addressables`。
3. 菜单 `Game/本地热更服务器`（进 Play 自动启动，也可运行 `python tools/serve_hotupdate.py`）。
4. 点击 **Play**。

首次环境准备（HybridCLR 安装、IL2CPP、Addressables 初始化）见 [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md)；遇到链路问题先开 `Game/热更诊断台`。

### 3. 一键 CI

```bash
bash tools/ci.sh editmode   # EditMode 单测
bash tools/ci.sh playmode   # PlayMode 测试（自动起停本地服）
bash tools/ci.sh smoke      # 出包冒烟（--smoke-test）
bash tools/ci.sh all        # 全流程
```

---

## 内置能力一览

| 分类 | 能力 | 关键文件 |
|---|---|---|
| **启动与容器** | 入口/退出/场景就绪与自动清场、`--smoke-test` / `--debug-hud` | `Main/Bootstrap/GameBootstrap.cs`、`SmokeTest.cs`、`DebugHud.cs`、`HotUpdate/Home/GameMain.cs` |
| **游戏清单** | `games.json` 解析、单游戏/矩阵模式切换 | `Assets/HotUpdate/games.json`、`Main/Games/GameRegistry.cs` |
| **流程与遮罩** | 关卡切换、重开、Additive 卸载、自动加载遮罩 | `HotUpdate/Home/GameFlow.cs`、`LoadingOverlay.cs` |
| **存档系统** | 多槽位（`0..99`）、原子写、`.bak` 恢复、版本迁移、可选 AES | `HotUpdate/Home/SaveSystem.cs`、`Common/Utilities/AtomicFile.cs` |
| **玩家设置** | 音乐、音效、震动、帧率（`30/60/120`）、语言（主包与热更同源） | `Common/Settings/PlayerSettings.cs` |
| **多语言** | 文案表 + 兜底 + 切换事件（内置 `zh-CN` / `en`） | `Common/Localization/Localization.cs`、`Main/UI/DefaultLocalization.cs` |
| **玩法基础设施** | EventBus、ObjectPool、Tween、Pause（切后台自动暂停）、GameScope、ResLoader、AudioManager | `Assets/Scripts/HotUpdate/Home/` |
| **UI 与移动端小件** | 代码构建 UI（`UiBuilder`）、设置面板、系统菜单（`Esc`/返回键）、安全区、震动 | `Common/UI/`、`Common/Utilities/`、`HotUpdate/Home/SystemMenu.cs` |
| **热更与安全** | HybridCLR + Addressables、清单签名、资源/DLL 加密、Obfuz 混淆、三级密钥下发 | `Packages/com.tx7do.addressables-crypto/`、`Main/Games/` |
| **UBA 埋点** | GoWind UBA SDK 门面 + `Resources/UbaConfig.asset`（未配置自动 no-op） | `Assets/Scripts/Common/Uba/` |
| **编辑器与 CLI** | 热更诊断台、内置本地服、环境切换、脚手架、部署、冒烟、CI | `Assets/Editor/`、`tools/` |
| **单元测试** | `EditorTests` 与 `PlayModeTests` 共 48 个测试文件 | `Assets/Tests/` |

---

## 目录结构

```text
Assets/
├── Scripts/
│   ├── HotUpdate/              # 你的游戏代码（全部可热更）
│   │   ├── Home/               # 公共逻辑（入口、流程、存档、音频、UI）
│   │   └── Games/
│   │       ├── Shared/         # 所有游戏共用（会话内只加载一次）
│   │       └── <GameName>/     # 单个游戏独立程序集
│   ├── Main/                   # 容器与热更加载器
│   └── Common/                 # 共享契约、UI、UBA 与工具
├── AddressableAssets/
│   ├── Games/<gameId>/         # 该游戏场景/预制体/音频（自动打 label）
│   └── Scenes/Splash.unity     # 主包内置 Splash 场景
├── HotUpdate/games.json        # 游戏清单
└── Tests/                      # EditorTests 与 PlayModeTests（48 个文件）
```

---

## 单游戏 vs 多游戏模式

| 模式 | `games.json` 条目数 | 启动行为 | 下载时机 |
|---|---|---|---|
| 单游戏 | `1` | 自动进入 | 启动时下载 |
| 多游戏矩阵 | `N` | 显示游戏大厅 | 点哪个下哪个 |

---

## 启动参数与常用命令

| 参数 / 命令 | 作用 |
|---|---|
| `--smoke-test` | 启动后自检退出（`0` 通过 / `1` 失败） |
| `--debug-hud` | 显示 FPS / 内存 / 清单与游戏版本 |
| `python tools/deploy.py` | 按安全顺序上传（资源 → DLL → 清单） |
| `python tools/serve_hotupdate.py` | 本地静态 HTTP 服务（`127.0.0.1:8080`） |

---

## 文档导航

文档索引：[docs/README.md](docs/README.md)

- [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md) — 环境准备、HybridCLR、Addressables、第一份可玩内容
- [docs/GAME_DEV.md](docs/GAME_DEV.md) — 玩法开发约定、子系统与常见坑
- [docs/HOTUPDATE_GUIDE.md](docs/HOTUPDATE_GUIDE.md) — 热更机制、打包链路、部署与排错
- [docs/CRYPTO.md](docs/CRYPTO.md) — 加密、Obfuz 混淆、密钥下发与清单签名
- [docs/UBA_GUIDE.md](docs/UBA_GUIDE.md) — GoWind UBA 埋点配置与用法

---

## 环境要求

- **Unity 6**（6000.3.19f1 或更高）及 **IL2CPP** 构建支持
- **HybridCLR**（版本须与 Unity 严格匹配）
- **Python 3**（可选，用于 `tools/` 下 CLI 工具）

---

## 注意事项

- 热更 `MonoBehaviour` 不能直接挂在主包资源上（会丢失脚本）。
- 公共层（`Games/Shared`）会话内只加载一次，改完需重启客户端。
- 密钥不入库：`CryptoSettings.asset`、`symbol-mapping.xml`、签名私钥及生产 `UbaConfig.asset` 密钥请妥善保管。

## 许可

[MIT](LICENSE) © tx7do
