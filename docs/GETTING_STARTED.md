# 环境准备与第一个可玩内容

一次性准备大概 10 分钟，之后每次改玩法只要打包 + 重启客户端。

## 1. 打开项目

用 Unity **6000.3.19f1** 或更高版本打开仓库根目录。首次导入会拉包，等它跑完。

## 2. 安装 HybridCLR

菜单 `HybridCLR/Installer…` → Install。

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

```bash
python tools/serve_hotupdate.py
```

客户端固定走 `127.0.0.1:8080` 并绕过系统代理，不会被 Clash 之类劫持。

## 7. 跑通示例

Play `Assets/AddressableAssets/Scenes/SampleScene.unity`，应该看到进度面板 → 进入 demo 场景看到橙色方块。
日志里应出现 `Hello, World`。

跑通说明代码热更、资源热更、按游戏下载三条链路都正常。

## 8. 换成你的游戏

```bash
python tools/new_game.py mygame "我的游戏"
```

或 Unity 菜单 `Game/新建游戏…`。它会生成：

- `Assets/Scripts/HotUpdate/Games/Mygame/` — 程序集 + 入口类
- `Assets/AddressableAssets/Games/mygame/Scenes/Main.unity` — 入口场景占位
- `Assets/HotUpdate/games.json` 追加一条记录（自动登记为热更程序集）

打开那个场景摆点东西，在 `GameEntry.Run()` 里写初始化，然后打包。

想只留自己的游戏：把 `games.json` 里的 `demo` 条目删掉，`Assets/HotUpdateDemo/` 和
`Assets/AddressableAssets/Prefabs/DemoCube.prefab` 一并删除即可。

## 9. 出包验证

菜单 `Game/打包当前平台（开发包）`，产物在 `Build/`。

出包后跑一遍，确认日志里出现（Editor 下不会有这几行）：

```
[HotUpdateLoader] 读取已下载的 DLL: ...\Data\games\mygame\dlls\...
[HotUpdateLoader] 已加载程序集: Hot.Game.Mygame
```

真机连本地服务器时，把部署配置里的 `serverBaseUrl` 换成电脑的局域网 IP，并重跑
`HotUpdate/Addressables/0. Setup` + `2. Build Addressables`（资源 URL 烘焙在 catalog 里）。

## 上线前清单

- [ ] `serverBaseUrl` 换成 HTTPS CDN
- [ ] 主包版本号 `1.0.0`，`minAppVersion` 留空
- [ ] 上传 `HybridCLRData/ServerOutput/` 全部内容到 CDN
- [ ] 真机装包验证一次（不要只信编辑器）
