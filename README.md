# UnityGameTemplate

**English** | [简体中文](README.zh-CN.md) | [日本語](README.ja.md)

A production-ready game engineering template built with **Unity 6 + HybridCLR + Addressables**, featuring saving, audio, pause, localization, global settings, system menu, hot-update pipeline, diagnostics, encryption/obfuscation hooks, CI scripts, and the **GoWind UBA Analytics SDK**.

> **Container Model**: One codebase supports both **single-game** and **multi-game matrix** deployments. Switch modes simply by changing the number of entries in `Assets/HotUpdate/games.json` — zero code changes required.

---

## Table of Contents

- [Quick Start](#quick-start)
- [What's Included](#whats-included)
- [Directory Structure](#directory-structure)
- [Single-Game vs Multi-Game Mode](#single-game-vs-multi-game-mode)
- [Launch Arguments & Commands](#launch-arguments--commands)
- [Documentation](#documentation)
- [Requirements](#requirements)
- [Notes](#notes)
- [License](#license)

---

## Quick Start

### 1. Scaffold a New Game Entry

```bash
python tools/new_game.py mygame "My Game"   # or Unity menu: Game/New Game… (pure C#, no Python required)
```

### 2. Build Hot-Update Assets & Code

1. Open the generated `Assets/AddressableAssets/Games/mygame/Scenes/Main.unity` and build your scene.
2. Run `HotUpdate/1. Build HotUpdate Package` → `HotUpdate/Addressables/2. Build Addressables`.
3. Open `Game/Local HotUpdate Server` (auto-starts in Play mode; or run `python tools/serve_hotupdate.py`).
4. Press **Play**.

For one-time machine setup (HybridCLR installer, IL2CPP, Addressables setup), see [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md). If anything fails, open `Game/HotUpdate Doctor`.

### 3. Run CI (Tests + Build + Smoke)

```bash
bash tools/ci.sh editmode   # EditMode unit tests
bash tools/ci.sh playmode   # PlayMode tests (starts/stops local server)
bash tools/ci.sh smoke      # Player --smoke-test check
bash tools/ci.sh all        # Full pipeline
```

---

## What's Included

| Category | Capability | Key Files |
|---|---|---|
| **Bootstrap & Container** | Entry/exit/scene-ready lifecycle, auto-cleanup, `--smoke-test` & `--debug-hud` | `Assets/Scripts/Main/Bootstrap/GameBootstrap.cs`, `SmokeTest.cs`, `DebugHud.cs`, `HotUpdate/Home/GameMain.cs` |
| **Game Registry** | `games.json` parser, single/matrix mode switching | `Assets/HotUpdate/games.json`, `Assets/Scripts/Main/Games/GameRegistry.cs` |
| **Flow & Loading** | Level transitions, restart, additive unload, automatic loading overlay | `Assets/Scripts/HotUpdate/Home/GameFlow.cs`, `LoadingOverlay.cs` |
| **Save System** | Multi-slot (`0..99`), atomic write, `.bak` recovery, version migration, optional AES | `Assets/Scripts/HotUpdate/Home/SaveSystem.cs`, `Common/Utilities/AtomicFile.cs` |
| **Player Settings** | Music, SFX, vibration, target FPS (`30/60/120`), language (shared across main & hot-update) | `Assets/Scripts/Common/Settings/PlayerSettings.cs` |
| **Localization** | Table + fallback + change event (`zh-CN` / `en` built in) | `Assets/Scripts/Common/Localization/Localization.cs`, `Main/UI/DefaultLocalization.cs` |
| **Gameplay Helpers** | EventBus, ObjectPool, Tween, Pause (auto-pause on background), GameScope, ResLoader, AudioManager | `Assets/Scripts/HotUpdate/Home/` |
| **UI & Mobile Helpers** | Code-built UI (`UiBuilder`), Settings Panel, System Menu (`Esc`/back), `SafeAreaFitter`, `BackKey`, `Haptics` | `Assets/Scripts/Common/UI/`, `Assets/Scripts/Common/Utilities/`, `HotUpdate/Home/SystemMenu.cs` |
| **Hot-Update & Security** | HybridCLR + Addressables, manifest signing, asset/DLL encryption, Obfuz obfuscation, 3-tier key delivery | `Packages/com.tx7do.addressables-crypto/`, `Assets/Scripts/Main/Games/` |
| **Analytics (UBA)** | GoWind UBA SDK facade + optional `Resources/UbaConfig.asset` (no-op when unconfigured) | `Assets/Scripts/Common/Uba/` |
| **Editor & CLI Tools** | HotUpdate Doctor, built-in local server, env switcher, scaffold, deploy, smoke test, CI | `Assets/Editor/`, `tools/` |
| **Tests** | 48 test files across `EditorTests` & `PlayModeTests` | `Assets/Tests/` |

---

## Directory Structure

```text
Assets/
├── Scripts/
│   ├── HotUpdate/              # All game code (hot-updatable)
│   │   ├── Home/               # Shared logic (entry, flow, save, audio, UI)
│   │   └── Games/
│   │       ├── Shared/         # Shared across all games (loaded once per session)
│   │       └── <GameName>/     # Per-game isolated assembly
│   ├── Main/                   # Container & hot-update loader
│   └── Common/                 # Shared contracts, UI, UBA, utilities
├── AddressableAssets/
│   ├── Games/<gameId>/         # Game scenes, prefabs, audio (auto-labeled)
│   └── Scenes/Splash.unity     # Built-in Splash scene
├── HotUpdate/games.json        # Game manifest
└── Tests/                      # EditorTests & PlayModeTests (48 files)
```

---

## Single-Game vs Multi-Game Mode

| Mode | Entries in `games.json` | Startup | Download |
|---|---|---|---|
| Single-Game | `1` | Enters directly | Downloads on boot |
| Multi-Game Matrix | `N` | Shows Game Hall | Downloads on demand |

---

## Launch Arguments & Commands

| Flag / Command | Effect |
|---|---|
| `--smoke-test` | Runs Player self-check and exits with `0` (pass) / `1` (fail) |
| `--debug-hud` | Displays FPS / memory / manifest & game version overlay |
| `python tools/deploy.py` | Uploads artifacts in safe order (assets → DLLs → manifest) |
| `python tools/serve_hotupdate.py` | Local static HTTP server (`127.0.0.1:8080`) |

---

## Documentation

Full index: [docs/README.md](docs/README.md)

- [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md) — Environment setup, HybridCLR, Addressables, first playable scene
- [docs/GAME_DEV.md](docs/GAME_DEV.md) — Gameplay conventions, subsystems, and pitfalls
- [docs/HOTUPDATE_GUIDE.md](docs/HOTUPDATE_GUIDE.md) — Hot-update mechanics, packaging, deployment, and troubleshooting
- [docs/CRYPTO.md](docs/CRYPTO.md) — Asset/DLL encryption, Obfuz obfuscation, key delivery, and manifest signing
- [docs/UBA_GUIDE.md](docs/UBA_GUIDE.md) — GoWind UBA SDK configuration and usage

---

## Requirements

- **Unity 6** (6000.3.19f1 or later) with **IL2CPP** build support
- **HybridCLR** (version must strictly match Unity)
- **Python 3** (optional, for CLI tools in `tools/`)

---

## Notes

- Do not attach hot-update `MonoBehaviour` scripts directly to base-package assets.
- `Games/Shared` is loaded once per session; restart the client after modifying it.
- Keep secrets (`CryptoSettings.asset`, `symbol-mapping.xml`, signing private keys, `UbaConfig.asset` secrets) out of version control.

## License

[MIT](LICENSE) © tx7do
