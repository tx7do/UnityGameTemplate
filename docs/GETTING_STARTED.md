# Getting Started

One-time environment setup takes about 10 minutes. After that, updating gameplay is just rebuild + restart.

## 1. Open the Project

Open the repository root with **Unity 6000.3.19f1** or newer. Wait for the initial package import to finish.

## 2. Install HybridCLR

Open menu **HybridCLR / Installer…** → **Install** (CLI equivalent: `-executeMethod EditorTools.HybridClrCliInstaller.Install`).

The installer downloads `hybridclr` and `il2cpp_plus` matching your installed Unity version.
**HybridCLR must strictly match your Unity version** — a mismatch may look fine in the Editor yet crash immediately during hot-update initialization on device.

## 3. Switch Scripting Backend to IL2CPP

`Project Settings → Player → Other Settings → Scripting Backend` → **IL2CPP**.
AOT metadata patching only runs under IL2CPP, so switch early to catch compatibility issues.

## 4. Initialize Addressables (Once)

Run **HotUpdate / Addressables / 0. Setup Addressables Settings**.

This creates Settings, points `Remote.LoadPath` at `127.0.0.1:8080`, and sets up the remote Group.

## 5. Run Full Generation

Run **HybridCLR / Generate / All**, or simply run **HotUpdate / 1. Build HotUpdate Package**.

## 6. Start the Local Hot-Update Server

Pick one (the first requires no Python or terminal):
- Unity menu **Game / Local HotUpdate Server** → Start (auto-starts on Play by default, port `8080`)
- `python tools/serve_hotupdate.py`
- `python tools/deploy.py --local <dir>`

The client connects directly to `127.0.0.1:8080` and bypasses system proxies.

## 7. Run the Initial Scene

Play `Assets/AddressableAssets/Scenes/Splash.unity`. You should see the progress panel → automatic transition to `Main` → a rotating blue cube.

Expected logs:

```text
[GameMain] 游戏初始化
[SceneProbe] 热更预制体实例化成功
[SmokeProbe] 热更组件启动
```

Press `Esc` (or Android back) to open the System Menu and test *Return to Hall* cleanup.

## 8. Add a New Game

Use Unity menu **Game / New Game…** or:

```bash
python tools/new_game.py mygame "My Game"
```

This generates:
- `Assets/Scripts/HotUpdate/Games/Mygame/` — assembly & entry class
- `Assets/AddressableAssets/Games/mygame/Scenes/Main.unity` — entry scene placeholder
- A new entry in `Assets/HotUpdate/games.json` and `Assets/Editor/GameScenes.json`

## 9. Build & Smoke Test

Use Unity menu **Game / Build Current Platform (Development)** (output in `Build/`), or run **Game / Build & Smoke** (`python tools/player_smoke.py`), which launches the player with `--smoke-test` and checks exit code `0`.

For real-device testing against your local server, change `serverBaseUrl` to your LAN IP (or switch via **Game / Switch Environment…**) and re-run **Setup** + **Build Addressables**.

## Pre-Release Checklist

- [ ] No red errors in **Game / HotUpdate Doctor** → *Pre-release*
- [ ] `serverBaseUrl` switched to HTTPS CDN (`prod`)
- [ ] Base version set (`1.0.0`) and `minAppVersion` configured as needed
- [ ] All contents of `HybridCLRData/ServerOutput/` uploaded via `python tools/deploy.py`
- [ ] Verified on a real IL2CPP device build
- [ ] If encryption/obfuscation is enabled: `CryptoSettings.asset` and `symbol-mapping.xml` are not committed, `QuietLogs` is enabled, and `games.json` is deployed from the same build batch as the DLLs (see [CRYPTO.md](CRYPTO.md)).
