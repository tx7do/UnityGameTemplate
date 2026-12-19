# 环境准备与第一个可玩内容

一次性准备大概 10 分钟，之后每次改玩法只要打包 + 重启客户端。

## 1. 打开项目

用 Unity **6000.3.19f1** 或更高版本打开仓库根目录。首次导入会拉包，等它跑完。

## 2. 安装 HybridCLR

菜单 `HybridCLR/Installer…` → Install。命令行等价物：`-executeMethod EditorTools.HybridClrCliInstaller.Install`。

安装器会自动下载与本机 Unity 版本匹配的 hybridclr / il2cpp_plus 源码。
**HybridCLR 版本与 Unity 版本必须严格匹配**，不匹配时编辑器一切正常、真机会在热更初始化阶段直接崩，
日志几乎没有线索。

## 3. 切 IL2CPP

`Project Settings → Player → Other Settings → Scripting Backend` 改成 **IL2CPP**。
Mono 下也能跑，但热更的 AOT 元数据路径只在 IL2CPP 下生效，早切早发现兼容问题。

## 4. 初始化 Addressables（一次）

`HotUpdate/Addressables/0. Setup Addressables Settings`

会自动建 Settings、把 Remote.LoadPath 指到本机 8080、建好远程 Group。

## 5. 生成一次全量

`HybridCLR/Generate/All`，或直接跑一次 `HotUpdate/1. Build HotUpdate Package`。

## 6. 起本地服务器

三选一（推荐第一个，不用装 Python、不用开终端）：

- Unity 菜单 `Game/本地热更服务器` → 启动（默认「进入 Play 时自动启动」，端口 8080）
- `python tools/serve_hotupdate.py`
- `python tools/deploy.py --local <目录>`（要先部署到别处时）

客户端固定走 `127.0.0.1:8080` 并绕过系统代理，不会被 Clash 之类劫持。

## 7. 跑通初始场景

Play `Assets/AddressableAssets/Scenes/Splash.unity`，应该看到进度面板 → 自动进入 Main 场景，
中间出现一个旋转的蓝色方块。

日志里应出现：

```
[GameMain] 游戏初始化
[SceneProbe] 热更预制体实例化成功
[SmokeProbe] 热更组件启动
```

跑通说明代码热更、资源热更、按游戏下载三条链路都正常。按 Esc（或 Android 返回键）呼出游戏内菜单，
从「返回大厅」可以走一遍退出清场流程。

确认没问题后，把 `SceneProbe`/`SmokeProbe`/`Probe.prefab` 换成自己的玩法即可。

> 框架自带的能力（事件总线、对象池、补间、加载遮罩、存档、音频、暂停、TMP 中文字体）见
> [GAME_DEV.md](GAME_DEV.md)，写玩法前先扫一眼，别重复造。

## 8. 加一个游戏

初始清单只有 `main` 一条，可以直接在 `Assets/Scripts/HotUpdate/Games/` 下写玩法。

要加第二个游戏（变成游戏大厅矩阵形态）：Unity 菜单 `Game/新建游戏…`（纯 C# 实现，不依赖 Python），
或命令行 `python tools/new_game.py mygame "我的游戏"`。它会生成：

- `Assets/Scripts/HotUpdate/Games/Mygame/` — 程序集 + 入口类
- `Assets/AddressableAssets/Games/mygame/Scenes/Main.unity` — 入口场景占位
- `Assets/HotUpdate/games.json` 追加一条记录（自动登记为热更程序集）
- `Assets/Editor/GameScenes.json` 追加一条场景登记（地址 + label）

打开那个场景摆点东西，在 `GameEntry.Run()` 里写初始化，然后打包（`HotUpdate/1` + `HotUpdate/Addressables/2`）。
场景的资源地址按目录约定自动生成（`games/mygame/Scenes/Main`，label `games/mygame`），
`GameScenes.json` 只用于菜单 `HotUpdate/Addressables/3` 的手工/增量登记，内容与目录约定一致。

## 9. 出包验证

菜单 `Game/打包当前平台（开发包）`，产物在 `Build/`。

出包后跑一遍，确认日志里出现（Editor 下不会有这几行）：

```
[HotUpdateLoader] 读取已下载的 DLL: ...\Data\games\mygame\dlls\...
[HotUpdateLoader] 已加载程序集: Hot.Game.Mygame
```

一条命令的自动化验证：菜单 `Game/出包并冒烟`（或 `python tools/player_smoke.py`）——它用 `--smoke-test` 启动刚出的包，
进入游戏自动退出，退出码 0 即链路通过（需要本地热更服务器在跑）。

真机连本地服务器时，把部署配置里的 `serverBaseUrl` 换成电脑的局域网 IP（多套环境用 `Game/切换环境…`），
并重跑 `HotUpdate/Addressables/0. Setup` + `2. Build Addressables`（资源 URL 烘焙在 catalog 里）。

## 上线前清单

- [ ] `Game/热更诊断台` 的「上线预检」分区没有红色错误项
- [ ] `serverBaseUrl` 换成 HTTPS CDN（或用 `Game/切换环境…` 切到 prod）
- [ ] 主包版本号 `1.0.0`，`minAppVersion` 留空或按需设置
- [ ] 上传 `HybridCLRData/ServerOutput/` 全部内容到 CDN（`python tools/deploy.py` 按安全顺序传）
- [ ] 真机装包验证一次（不要只信编辑器；`python tools/player_smoke.py` 可自动判定）

开了加密/混淆的话，再加这几条（详见 [CRYPTO.md](CRYPTO.md)）：

- [ ] `CryptoSettings.asset` 没有进版本库（密钥不入库），生产密钥另行保管
- [ ] `games.json` 与热更 DLL 是**同批产出**的（入口名与 DLL 内容一一对应，别单独替换）
- [ ] 密钥来源想清楚：内嵌 / 随清单 / 服务端下发，强度差很多
- [ ] 勾上 `QuietLogs`（别让发布版日志泄露路径与内部结构）
- [ ] `symbol-mapping.xml` 没进版本库
- [ ] 8 个测试套件全跑过一遍，见 CRYPTO.md 的「自检」
