# 热更新完整使用指南

本项目使用 **HybridCLR** 实现代码热更新，**Addressables** 实现资源热更新，
并在两者之上实现**容器模型**：同一套代码支持单游戏与多游戏矩阵两种形态。

> 想直接开工：先看 [GETTING_STARTED.md](GETTING_STARTED.md)，玩法约定见 [GAME_DEV.md](GAME_DEV.md)。
> 本文是热更机制本身的说明。

---

## 架构总览

```
┌─ Splash.unity (Splash场景，打进主包) ──────────────────────────────┐
│  GameBootstrap（容器）+ PatchUI（进度/重试）                           │
│    ① HybridCLR 初始化（加载 AOT 补充元数据）                           │
│    ② 获取 games.json：远程 → 失败回退 StreamingAssets 内置             │
│    ③ 全局最低 App 版本门禁                                             │
│    ④ Addressables 初始化                                              │
│    ⑤ 分形态                                                            │
│       ├ games 仅 1 条 → 自动进入（单游戏体验）                         │
│       └ games N 条    → GameHallUI 大厅 → 点击游戏时按需下载并进入      │
└────────────────────────────────────────────────────────────────────────┘
                              ↓ 进入单个游戏
┌─ EnterGameRoutine ───────────────────────────────────────────────────┐
│  1. 按游戏对比版本（本地 Data/games/{id}/state.json vs 注册表）        │
│  2. 缺/旧 → 下载该游戏的 DLL（逐个 MD5 校验）                          │
│  3. Assembly.Load（跨游戏去重，同名程序集只加载一次）                   │
│  4. 反射调用该游戏入口（entryClass.entryMethod）                       │
│  5. 按该游戏 label 解析资源位置并下载（LoadResourceLocations + Download）│
│  6. Addressables.LoadSceneAsync(该游戏入口场景)                        │
└──────────────────────────────────────────────────────────────────────┘
                              ↓
┌─ 子游戏场景 (Addressable远程资源，如 games/main/Scenes/Main) ──────────┐
│  SceneProbe → InstantiateAsync("games/main/Scenes/Probe")            │
│    → 预制体上挂热更程序集的 SmokeProbe                                 │
└──────────────────────────────────────────────────────────────────────┘
```

### 单游戏与矩阵的统一

没有任何"模式开关"。**清单条目数决定形态**：

| | 单游戏 | 多游戏矩阵 |
|---|---|---|
| `games.json` | 1 条 | N 条 |
| 启动 | 自动进入 | 显示大厅 |
| 版本粒度 | 该游戏整体 | 每游戏独立版本（改一个只下一个） |

单游戏就是"N=1 的矩阵"，走的完全同一条代码路径。切换形态 = 改清单 + 重新打包，主包代码零改动。

### 三份 games.json 各自的角色

| 文件 | 谁写 | 内容 | 用途 |
|------|------|------|------|
| `Assets/HotUpdate/games.json` | 开发者手写 | 只要 id/name/dlls/入口/scene/label | **定义**（随工程管理，无版本/MD5） |
| `ServerOutput/games.json` | 打包工具生成 | 定义 + 整体版本 + 每游戏版本 + 每 DLL 的 MD5/大小 | **发布**（服务器提供） |
| `StreamingAssets/games.json` | 打包工具生成 | 与服务器一致，但对应内置 DLL | **兜底**（离线/首次安装） |

运行时优先拉远程注册表；拉不到时用内置清单 + 内置 DLL，离线也能进内置版本。

### 部署配置（HotUpdateConfig）

`Assets/Resources/HotUpdateConfig.asset`（菜单 `HotUpdate/0. HotUpdate Config` 打开）：

| 字段 | 默认值 | 消费方 | 说明 |
|------|--------|--------|------|
| `serverBaseUrl` | `http://127.0.0.1:8080` | `GameUpdateManager`；编辑器 Addressables Setup | 代码与资源热更共用的服务器根地址 |
| `requestTimeoutSeconds` | `30` | HttpClient | 请求超时 |
| `minAppVersion` | 空 | 打包工具 → games.json | 最低 App 版本门禁 |

每个游戏的入口/依赖/场景不在这个资产里——在 `Assets/HotUpdate/games.json`。

### 失败策略

| 阶段 | 失败时行为 |
|------|-----------|
| 获取远程注册表 | 回退 StreamingAssets 内置清单（离线可玩内置版本）；清单配了签名时验不过同样回落 |
| 拉不到清单且无内置 | 阻断 + 重试按钮 |
| App 版本低于 `minAppVersion` | **阻断**：提示更新 App（清单给了 `appUpdateUrl` 时附「去更新」按钮跳商店） |
| 服务器开启停服维护 | **阻断**：显示维护提示，停在启动界面（离线内置清单不受影响） |
| 某游戏 DLL 下载/校验失败 | 阻断 + 重试按钮；单文件失败自动重试（间隔逐次加倍），超时按「空闲」判定而非总时长 |
| 更新中途失败 | **事务化**：新 DLL 先下到临时目录，全部校验通过才整体切换，现有版本不受影响 |
| 该游戏入口执行失败 | 阻断 + 重试（游戏逻辑不可用，不同于整体降级） |
| 本地 DLL 被损坏 | 加载前复验失败时自动回落到保留的上一版（`dlls.prev/`），不行再重新下载 |
| 资源预下载失败 | 记录日志，场景加载时按需拉取 |
| 场景加载失败 | 阻断 + 重试按钮 |

### 退出子游戏、返回大厅

容器对象是 `DontDestroyOnLoad` 的：子游戏场景以 Single 模式加载后 Bootstrap 场景被卸载，
但容器（GameBootstrap / PatchUI / GameHallUI）继续存活，因此游戏运行期间仍能响应返回请求。

入口名一样，退出的调用链也是反射 + 混淆名。

**热更侧的调用方式**（`Common` 已被 HotUpdate 程序集引用）：

```csharp
using Common.GameModule;

GameRuntime.RequestReturnToHall();   // 返回 false = 没有容器接管
```

玩家通常不用直接调它：游戏内系统菜单（`SystemMenu`，Esc / Android 返回键）的
「返回大厅」带二次确认，确认后才触发。

**热更侧自己先清场**（`GameMain.Exit`，容器会先调它）：

1. 清空事件总线、恢复暂停
2. `GameFlow.UnloadCurrent()` 卸载自己 Additive 加载的关卡场景
3. `GameScope.DisposeAll()` 销毁登记的常驻对象、跑清理回调、释放资源句柄

**容器侧的处理顺序**（`GameBootstrap.ReturnToHallRoutine`）：

1. 调用该游戏的退出方法（`games.json` 的 `exitMethod`，缺省约定 `"Exit"`；未声明则跳过）
2. 卸载该游戏入口场景并释放句柄
   - Unity 不允许卸载「最后一个已加载场景」：先 `SceneManager.CreateScene` 建空场景承托再卸载
     （占位场景只建一次，之后复用）
   - `Addressables.UnloadSceneAsync` 的 `autoReleaseHandle` **默认是 true**，不要对返回句柄再 Release
3. 重跑容器流程：矩阵形态回到大厅（状态刷新），单游戏形态重新进入该游戏

---

## 首次环境准备（一次性）

### 1. 安装 HybridCLR

打开 Unity 后执行菜单 `HybridCLR/Installer...` → Install。
安装器会自动下载与本机 Unity 版本匹配的 hybridclr/il2cpp_plus 源码（v9 起无需 git 子模块）。
**HybridCLR 版本必须与 Unity 版本严格匹配**，否则真机会在热更初始化阶段崩溃。

### 2. 确认包

- `HybridCLR`（代码热更）
- `Addressables 2.9.1`（资源热更）
- `Test Framework`（跑单元测试）

### 3. Player Settings

`File/Build Settings` → Scripting Backend 改为 **IL2CPP**。

### 4. 初始化 Addressables（仅需一次）

```
HotUpdate / Addressables / 0. Setup Addressables Settings
```

自动创建 Settings、配置 Profile（Remote.LoadPath = `<serverBaseUrl>/Addressables/[BuildTarget]`）、
创建默认 Group 并配置为远程打包。

---

## 日常打包流程

### 步骤 0：维护游戏清单

编辑 `Assets/HotUpdate/games.json`：

```json
{
    "games": [
        {
            "id": "main",
            "name": "我的游戏",
            "dlls": ["Hot.Game.Shared.dll", "HotUpdate.dll"],
            "entryAssembly": "HotUpdate",
            "entryClass": "HotUpdate.Home.GameMain",
            "entryMethod": "Run",
            "scene": "games/main/Scenes/Main",
            "label": "games/main"
        }
    ]
}
```

- `dlls`：该游戏依赖的全部热更程序集（含公共程序集），**按依赖序**排列
- `dlls` 中的程序集必须已加入 HybridCLR Settings 的 `hotUpdateAssemblyDefinitions`
  （`Assets/Scripts/HotUpdate/` 下的 asmdef 由打包工具自动登记，无需手改）
- `scene` / `label`：必须与该游戏资源的 Addressable 地址/label 对应

> **这里写的是真名**（`HotUpdate.Home.GameMain` / `Run`）—— 这份是开发者维护的**定义**。
> 打包后 `ServerOutput/games.json` 里的入口名会变成**混淆名**（如 `$B.$b` / `$F`），
> 因为开启了混淆时入口类名与方法名也参与改名。别手改打包产物里的入口名，
> 下次打包会被覆盖回去。
> 详见 [docs/CRYPTO.md](CRYPTO.md) 的「入口名保护」。

### 步骤 1：代码热更打包

```
HotUpdate / 1. Build HotUpdate Package (一键打包)
```

产出：`HybridCLRData/ServerOutput/`（games.json + 全部被引用的热更 DLL）。

> 打包工具只发布 `games.json` 里声明的 DLL。HybridCLR 编译输出目录里还有主包等程序集，不会混入。
> 一键打包的完整链路：编译 → Obfuz 混淆 → 拷贝并生成清单 → DLL 加密（开着的话）→
> **按密文回填清单哈希** → 清单签名（生成过密钥对的话）→ Addressables 打包。
> 会把 DLL 与内置 games.json 拷进 `Assets/StreamingAssets/`（内置兜底版本）；
> 只想更新服务器而不重新出主包时，执行 `HotUpdate/6. Generate Server Output` 即可
> （它同样走加密 → 回填 → 签名，产物与一键打包一致）。

### 步骤 2：资源热更打包

```
HotUpdate / Addressables / 2. Build Addressables (一键打包资源)
```

把 `Assets/AddressableAssets/Games/<gameId>/` 下的资源按目录批量打 label
（地址 `games/<gameId>/*`，label `games/<gameId>`）→ 构建 →
拷贝到 `HybridCLRData/ServerOutput/Addressables/[平台]/`。

### 步骤 3：启动服务器

```bash
cd <项目根目录>
python3 tools/serve_hotupdate.py
```

### 步骤 4：运行测试

Play 场景，PatchUI 显示进度；单游戏形态日志示例：

```
[GameBootstrap] ① 初始化 HybridCLR
[GameBootstrap] ② 获取游戏注册表
[GameUpdateManager] 远程注册表: 1 个游戏 (version=20261030180442)
[GameBootstrap] ⑤ 单游戏形态，自动进入
[GameBootstrap] [main] 发现新版本 20261030180442，开始下载
[GameUpdateManager] MD5 校验通过: HotUpdate.dll
[GameBootstrap] [main] 资源就绪
[SceneProbe] 热更预制体实例化成功
[SmokeProbe] 热更组件启动 @ Probe(Clone)
```

矩阵形态则显示"游戏大厅"（每个游戏一行，标注 待下载/可更新/已就绪），点击后进入。

---

## 验证热更新

### 验证代码热更

1. 修改 `GameMain.cs` 的日志文本
2. 执行 `HotUpdate/1. Build HotUpdate Package`
3. 重启 Python 服务器
4. 启动客户端 → 自动下载新 DLL → 显示新文本

### 验证资源热更

1. 修改 `Assets/AddressableAssets/Games/main/Scenes/Probe.prefab` 的颜色/大小，或 `SmokeProbe.cs` 的旋转速度
2. 执行 `HotUpdate/Addressables/2. Build Addressables`
3. 重启 Python 服务器
4. 启动客户端 → 自动下载新资源 → 观察新效果

### 验证矩阵形态

1. `python tools/new_game.py second "第二个游戏"`（或在 `games.json` 里复制条目改成 `id: "second"` 复用同一套 DLL/场景）
2. 重新执行 `HotUpdate/1. Build HotUpdate Package`（或只 `6. Generate Server Output`）
3. 启动客户端 → 应显示「游戏大厅」而不是自动进入
4. 删回一条 → 重新打包 → 又变回自动进入

### 模拟首次安装

菜单 `HotUpdate/8. Clear Local HotUpdate Cache (清本地缓存)`：
删除 `persistentDataPath/Data/`（含 `Data/games/{id}/` 各游戏的 DLL 与状态）并清空 AssetBundle 缓存。

---

## 新增一个子游戏（矩阵扩编）

最省事的方式是脚手架：

```bash
python tools/new_game.py <gameId> "显示名"
```

或 Unity 菜单 `Game/新建游戏…`。它会生成程序集、入口类、入口场景占位，
把记录追加到 `games.json`、把 asmdef 登记为热更程序集，并在
`Assets/Editor/GameScenes.json` 里登记场景地址/label（`HotUpdate/Addressables/2` 按目录约定
自动标记，登记表是同一份约定的显式记录，方便脚本与增量标记对照）。

手工做的话对应五步：

1. **建程序集**：在 `Assets/Scripts/HotUpdate/Games/<Name>/` 新建 asmdef，入口类提供 `public static Run()`
2. **登记热更程序集**：放在上面的目录下即可被自动登记；也可手改 `HybridCLR/Settings` 的 `hotUpdateAssemblyDefinitions`
3. **放资源**：场景/预制体放 `Assets/AddressableAssets/Games/<gameId>/`，
   打包时自动打地址 `games/<gameId>/*` 与 label `games/<gameId>`
4. **加清单记录**：`Assets/HotUpdate/games.json` 追加一条（`dlls` 里公共程序集排第一位）
5. **打包**：一键代码打包 + Addressables 打包

公共程序集（`Assets/Scripts/HotUpdate/Games/Shared/`，`Hot.Game.Shared`）已被每个游戏按依赖序排在第一位：
跨游戏去重加载，只下载一次。

## 菜单命令一览

### 日常开发（Game/）

| 菜单 | 说明 |
|------|------|
| `Game/热更诊断台` | 一键体检：环境（含本地服务器状态）、清单一致性（DLL 哈希逐个比对 + catalog 版本与主包一致）、本地缓存、上线预检；底部有清缓存/打开目录快捷按钮 |
| `Game/本地热更服务器` | Unity 内置热更服务器（启停/端口/局域网/请求日志），进 Play 自动启动 |
| `Game/新建游戏…` | 纯 C# 脚手架：程序集 + 入口类 + 入口场景 + 清单登记 |
| `Game/切换环境…` | dev/test/prod 多套服务器地址一键切换 |
| `Game/清单签名/生成密钥对` | RSA 密钥对：私钥不入库，公钥写入部署配置 |
| `Game/调试/显示调试 HUD` | Play 时显示 FPS / 内存 / 清单与游戏版本 |
| `Game/出包并冒烟` | 出包 → 起本地服务器 → `--smoke-test` 自检一条龙（另有「出包冒烟（已有产物）」单独跑） |
| `Game/打开部署配置`、`Game/打包当前平台（开发包）`、`Game/打开构建产物目录（Build）`、`Game/打开存档目录` 等 | 配置与目录快捷方式 |

### 配置与代码热更新（HotUpdate/）

| 菜单 | 说明 |
|------|------|
| `HotUpdate/0. HotUpdate Config (部署配置)` | 打开/创建 HotUpdateConfig 资产 |
| `HotUpdate/1. Build HotUpdate Package` | 一键代码打包（编译→混淆→发布→加密→哈希回填→签名→资源） |
| `HotUpdate/2-5. ...` | 分步代码打包（高级） |
| `HotUpdate/6. Generate Server Output` | 仅重新生成服务器输出（同样走加密/回填/签名） |
| `HotUpdate/7. Open Server Output Folder` | 打开服务器输出目录 |
| `HotUpdate/8. Clear Local HotUpdate Cache` | 清本地缓存，模拟首次安装 |

### 资源热更新（HotUpdate/Addressables/）

| 菜单 | 说明 |
|------|------|
| `HotUpdate/Addressables/0. Setup Addressables Settings` | **首次初始化**（仅1次） |
| `HotUpdate/Addressables/1. Check Addressables Status` | 检查配置状态 |
| `HotUpdate/Addressables/2. Build Addressables` | **一键资源打包**（每个游戏一个 Group） |
| `HotUpdate/Addressables/3. Mark Assets as Addressable` | 仅标记资源 |
| `HotUpdate/Addressables/4. Clean Build Cache` | 清理构建缓存 |

## 单元测试

`Window → General → Test Runner → Run All`：

**EditMode（随处可跑）**
- `GameRegistryTests` — games.json 序列化契约（含旧格式/缺字段兼容）
- `VersionUtilsTests` — 版本比较与门禁语义（数字段比较、空值不拦截）
- `CryptoUtilsTests` — MD5 输出格式（下载校验依赖 32 位小写 hex）

**PlayMode（端到端冒烟，需先打包并启动服务器）**
- `HotUpdateFlowSmokeTests` — 清空本地缓存后加载 Bootstrap 场景，断言单游戏形态
  自动进入：注册表获取 → 按游戏下载（state.json 落盘）→ 进入 Main 场景且 Probe 挂着热更组件

命令行运行：
```
Unity -batchmode -nographics -projectPath <项目> -runTests -testPlatform PlayMode -testResults <xml>
```

> 注意：PlayMode 测试的程序集必须用 `defineConstraints: ["UNITY_INCLUDE_TESTS"]`
> （而不是限定 Editor 平台），否则会被 HybridCLR 的 player 目标裁剪编译拦截，或测试发现不到。

## IL2CPP 真机路径验证（重要）

Editor 与 PlayMode 测试都跑在 Mono 下，且 `HotUpdateLoader.EnsureLoaded` 在 `#if UNITY_EDITOR`
下直接放行（编辑器里程序集由 Unity 自动加载）。因此 **player 侧的"读已下载 DLL → 去重 →
Assembly.Load(bytes)"这条路径只能靠出包验证**，HybridCLR 的 AOT 元数据机制也只在 IL2CPP 下生效。

出 Windows IL2CPP 开发包并跑一遍：

```
# 1. 打包（代码 + 资源，已在上面步骤完成）
# 2. 出包（Standalone 的 scriptingBackend 必须是 IL2CPP）
Unity -batchmode -quit -nographics -projectPath <项目> ^
      -executeMethod <你的出包脚本方法> -logFile build.log

# 3. 启动本地服务器后运行 exe，日志在
#    %USERPROFILE%\AppData\LocalLow\<Company>\<Product>\Player.log
```

玩家侧日志里应出现这几条（Editor 下不会有的）：

```
[HotUpdateLoader] 读取已下载的 DLL: ...\Data\games\main\dlls\HotUpdate.dll
[HotUpdateLoader] 已加载程序集: HotUpdate
[GameMain] 游戏初始化
```

Android 额外验证 StreamingAssets 读取路径（AOT 元数据 + 内置 DLL 走 UnityWebRequest）。

---

## 文件结构说明

```
项目根/
├── Assets/
│   ├── Editor/
│   │   ├── HotUpdateBuildEditor.cs       ← 代码打包 + games.json 注册表生成
│   │   ├── HotUpdateCacheMenu.cs         ← 清本地缓存（模拟首次安装）
│   │   ├── GameDevEditor.cs              ← 新建游戏 / 出包 / 打开存档与日志目录
│   │   ├── EditorInputDialog.cs          ← 输入弹窗
│   │   ├── AddressablesSetupEditor.cs    ← Addressables初始化
│   │   └── AddressablesBuildEditor.cs    ← Addressables打包（按游戏打 label）
│   ├── HotUpdate/
│   │   └── games.json                    ← 游戏清单定义（开发者维护）
│   ├── AddressableAssets/
│   │   ├── Games/<gameId>/               ← 各游戏资源（打包自动打 label）
│   │   └── Scenes/Splash.unity      ← Splash场景(打进主包)
│   ├── Resources/HotUpdateConfig.asset   ← 部署配置
│   ├── Scripts/
│   │   ├── Main/
│   │   │   ├── Bootstrap/GameBootstrap.cs   ← 容器流程 + 失败策略
│   │   │   ├── Games/                       ← GameRegistry + GameUpdateManager
│   │   │   ├── UI/                          ← PatchUI + GameHallUI + UiBuilder
│   │   │   ├── Config/HotUpdateConfig.cs
│   │   │   ├── HybridCLR/HybridClrManager.cs
│   │   │   └── HotUpdateLoader.cs           ← 按游戏加载程序集 + 入口调用
│   │   ├── HotUpdate/
│   │   │   ├── Home/                        ← 大厅游戏逻辑（入口/流程/存档/音频/探针）
│   │   │   └── Games/Shared/                ← 公共热更层（各游戏共用）
│   │   └── Common/Utilities/                ← CryptoUtils / VersionUtils
│   ├── StreamingAssets/                     ← (打包生成)
│   │   ├── AOT/                             ← AOT补充元数据
│   │   ├── *.dll                            ← 内置热更DLL（兜底版本）
│   │   └── games.json                       ← 内置注册表（兜底）
│   └── Tests/                               ← Editor / PlayMode 测试
├── ServerData/                              ← Addressables构建输出(打包生成)
├── HybridCLRData/ServerOutput/              ← Python serve此目录
│   ├── games.json                           ← 游戏注册表（含版本/MD5）
│   ├── *.dll                                ← 全部热更DLL（平铺）
│   └── Addressables/[平台]/                 ← 资源热更产物
├── tools/serve_hotupdate.py
└── docs/HOTUPDATE_GUIDE.md
```

---

## 关键配置说明

### Addressables Profile（由 Setup 脚本自动配置）

| 变量 | 值 | 说明 |
|------|-----|------|
| `Remote.BuildPath` | `ServerData/[BuildTarget]` | 构建输出目录 |
| `Remote.LoadPath` | `<serverBaseUrl>/Addressables/[BuildTarget]` | 运行时加载URL |

### 资源地址映射

`Assets/AddressableAssets/Games/<gameId>/` 下的资源在打包时按目录自动生成地址与 label：
地址 `games/<gameId>/<相对路径>`（去扩展名），label `games/<gameId>`。
`games.json` 的 `scene` 填地址，`label` 填同一个 label。

### 切换到正式 CDN

**只改一处**：`HotUpdate/0. HotUpdate Config` → `serverBaseUrl` 改为 `https://your-cdn.com`，然后：

1. 代码热更：运行时直接生效，无需重编主包
2. 资源热更：URL 烘焙在 catalog 里，需重跑 `HotUpdate/Addressables/0. Setup` + `2. Build Addressables`
3. 将 `HybridCLRData/ServerOutput/` 下所有文件上传到对应 CDN 路径

---

## 常见问题

### Q: Editor 下 Addressables 报 "catalog not found"

首次必须执行 `HotUpdate/Addressables/2. Build Addressables` 生成 catalog。

### Q: Build Addressables 报 "Settings not found"

先执行 `HotUpdate/Addressables/0. Setup Addressables Settings`。

### Q: 增量构建后资源没更新

执行 `HotUpdate/Addressables/4. Clean Build Cache` 后重新打包。

### Q: 打包报 "游戏 xxx 引用的 DLL 不在 HybridCLR Settings 的热更程序集中"

`games.json` 里的 dlls 必须是 HybridCLR Settings 声明的热更程序集。
把 asmdef 放到 `Assets/Scripts/HotUpdate/` 下（自动登记），或在 `HybridCLR/Settings` 的
`hotUpdateAssemblyDefinitions` 里手工添加。

### Q: 真机无法连接服务器

- 确认 Python 服务器在运行
- 真机使用电脑的局域网 IP，并同步修改 `HotUpdateConfig.serverBaseUrl`（改完重跑 Addressables Setup + Build）
- 客户端不走系统代理（`UseProxy=false`），本地测试不会被 Clash 等代理劫持

### Q: 运行时提示「需要更新 App」

触发了最低版本门禁：games.json 的 `minAppVersion` 高于当前 App 版本（Player Settings → Version）。
属预期行为；调试时可清空 `minAppVersion` 重新打包。

### Q: 新游戏的场景加载报找不到地址

场景必须在 `Assets/AddressableAssets/Games/<gameId>/` 下、且执行过 `HotUpdate/Addressables/2. Build Addressables`。
`games.json` 的 `scene` 写的是地址不是文件路径，形如 `games/<gameId>/Scenes/Main`。

### Q: Probe 加载后看不到

- 检查摄像机位置和朝向（Main 场景的 Main Camera 在 z=-10）
- Probe 实例化在 z=5 位置，摄像机应该能看到

### Q: 进入第二个子游戏后，公共程序集的改动没生效

共享程序集在本次会话内只加载一次（跨游戏去重）。公共程序集的更新需要重启应用生效——
这是刻意设计：避免会话中途替换已引用类型（会导致类型身份不一致）。

### Q: MD5 校验能防篡改吗

不能——MD5 只保证下载完整性（防传输损坏），不防恶意篡改。模板内置了清单签名：
菜单 `Game/清单签名/生成密钥对`，再把部署配置的「清单签名 → 策略」设为 `Warn`（验不过警告）
或 `Enforce`（验不过就拒收远程清单、回落内置）。细节见 [docs/CRYPTO.md](CRYPTO.md) 的「清单签名」。

MD5 会在**两处**用到：

- 下载时：`GameUpdateManager.DownloadGame` 校验每个 DLL，不通过就重下
- 加载前：`HotUpdateLoader.EnsureLoaded` 开头再复验一次本地文件（`GameUpdateManager.VerifyLocal`），
  当前版本目录对不上会先回落 `dlls.prev/` 里上一版的完好文件，再不行才拒载重新下载

注意 MD5 挡的是「随手替换」和「下载损坏」，有心人能连 `games.json` 一起改。
要真正防篡改，请开清单签名（上面那段）或加密（见 [docs/CRYPTO.md](CRYPTO.md)）。

### Q: 热更组件挂不上 / Missing 脚本

热更 MonoBehavour 不能被**主包**资源直接引用（序列化会丢脚本）。
正确示范：预制体放进 Addressables（加载晚于热更 DLL 加载），组件脚本在热更程序集中随资源实例化生效。
主包预制体需要热更逻辑时，用主包占位组件 + 运行时接口转发到热更程序集。
