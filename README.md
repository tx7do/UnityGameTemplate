# UnityGameTemplate

**English** | [简体中文](README.zh-CN.md) | [日本語](README.ja.md)

A production-ready game engineering template built with **Unity 6 + HybridCLR + Addressables**.

Out of the box you get a working game container with saving, audio, pause, localization, settings, system menu, hot-update pipeline, diagnostics, encryption/obfuscation hooks, and CI scripts. Put all gameplay code inside `Assets/Scripts/HotUpdate/`, rebuild, and ship updates without republishing the base binary.

> **Container Model**: One codebase supports both **single-game** and **multi-game matrix** modes. Switch simply by changing the number of entries in `Assets/HotUpdate/games.json` — zero code changes required.

---

## Quick Start (30 Seconds)

```bash
python tools/new_game.py mygame "My Game"   # or Unity menu: Game/New Game... (pure C#, no Python required)
```

Then:
1. Open the generated `Assets/AddressableAssets/Games/mygame/Scenes/Main.unity` and build your scene.
2. Run `HotUpdate/1. Build HotUpdate Package` → `HotUpdate/Addressables/2. Build Addressables`.
3. Open `Game/Local HotUpdate Server` (auto-starts in Play mode; or run `python tools/serve_hotupdate.py`).
4. Press **Play**.

For one-time machine setup, see [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md). If anything fails, open `Game/HotUpdate Doctor` to run diagnostics.

---

## What's Included

| Capability | Location |
|---|---|
| Game entry / exit / scene-ready lifecycle (auto-cleanup of persistent objects, handles, and levels) | `Assets/Scripts/HotUpdate/Home/GameMain.cs` |
| Level switching, restart, and additive scene unload | `Assets/Scripts/HotUpdate/Home/GameFlow.cs` |
| Save system (multi-slot `0..99`, atomic write, backup recovery, version migration, optional encryption) | `Assets/Scripts/HotUpdate/Home/SaveSystem.cs` |
| BGM / SFX audio (cached, persistent, fade in/out, auto-released on exit) | `Assets/Scripts/HotUpdate/Home/AudioManager.cs` |
| Pause (auto-pause on background, explicit resume from menu) | `Assets/Scripts/HotUpdate/Home/GamePause.cs` |
| In-game System Menu (`Esc` / Android back: Resume / Settings / Return to Hall with confirmation) | `Assets/Scripts/HotUpdate/Home/SystemMenu.cs` |
| Type-safe EventBus (decoupled modules) | `Assets/Scripts/HotUpdate/Home/EventBus.cs` |
| GameObject Object Pool | `Assets/Scripts/HotUpdate/Home/ObjectPool.cs` |
| Lightweight Tween (value / move / scale / fade) | `Assets/Scripts/HotUpdate/Home/Tween.cs` |
| Loading Overlay (wired automatically into `GameFlow`) | `Assets/Scripts/HotUpdate/Home/LoadingOverlay.cs` |
| Addressables ResLoader (handle tracking & unified exit release) | `Assets/Scripts/HotUpdate/Home/ResLoader.cs` |
| GameScope exit cleanup scope | `Assets/Scripts/HotUpdate/Home/GameScope.cs` |
| Global Player Settings (music / SFX / vibration / FPS, shared across main & hot-update) | `Assets/Scripts/Common/Settings/PlayerSettings.cs` |
| Code-built UI & SafeArea adapter | `Assets/Scripts/Common/UI/UiBuilder.cs`, `SettingsPanel.cs`, `SafeAreaFitter.cs` |
| Localization (table + fallback + event, built-in `zh-CN`/`en`) | `Assets/Scripts/Common/Localization/Localization.cs` |
| GoWind UBA Analytics integration | `Assets/Scripts/Common/Uba/` |
| Minimal playable sample (removable) | `Assets/Scripts/HotUpdate/Home/SampleGame.cs`, `LevelView.cs`, `LevelMarker.cs` |
| New game scaffold (menu & CLI) | Unity menu `Game/New Game…`, `tools/new_game.py` |
| One-command CI (`editmode` / `playmode` / `smoke` / `all`) | `tools/ci.sh` |
| Hot-Update Doctor & built-in local server | Unity menu `Game/HotUpdate Doctor`, `Game/Local HotUpdate Server` |
| Environment switching (`dev`/`test`/`prod`) & deploy script | Unity menu `Game/Switch Environment…`, `tools/deploy.py` |
| Player smoke test & Debug HUD | `--smoke-test`, `--debug-hud`, `tools/player_smoke.py` |
| Manifest signing, asset/DLL encryption & obfuscation (Obfuz) | `Packages/com.tx7do.addressables-crypto/`, [docs/CRYPTO.md](docs/CRYPTO.md) |
| Key delivery (Server → Registry → Embedded) & entry-name protection | [docs/CRYPTO.md](docs/CRYPTO.md) |
| Mobile helpers (`SafeAreaFitter`, `BackKey`, `Haptics`) | `Assets/Scripts/Common/UI/`, `Assets/Scripts/Common/Utilities/` |

---

## Directory Layout

```text
Assets/
├── Scripts/
│   ├── HotUpdate/              # All game code (hot-updatable)
│   │   ├── Home/               # Shared game logic (entry, flow, save, audio, UI)
│   │   └── Games/
│   │       ├── Shared/         # Shared code across all games (loaded once per session)
│   │       └── <GameName>/     # Per-game isolated assembly
│   ├── Main/                   # Container & hot-update loader
│   └── Common/                 # Shared contracts/utilities (Main & HotUpdate)
├── AddressableAssets/
│   ├── Games/<gameId>/         # Game scenes, prefabs, audio (auto-labeled)
│   └── Scenes/Splash.unity     # Built-in Splash scene
└── HotUpdate/games.json        # Game manifest
```

Assets placed under `Games/<gameId>/` are automatically marked Addressable with address `games/<gameId>/<relative-path>` and label `games/<gameId>`.

---

## Single-Game vs Multi-Game Mode

| | Single-Game | Multi-Game Matrix |
|---|---|---|
| `games.json` | 1 entry | N entries |
| Startup | Enters directly | Shows Game Hall |
| Download | Downloads on boot | Downloads on demand |

---

## Documentation

Full index: [docs/README.md](docs/README.md)

- [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md) — Environment setup, first playable scene, and builds
- [docs/GAME_DEV.md](docs/GAME_DEV.md) — Gameplay conventions, subsystems, and pitfalls
- [docs/HOTUPDATE_GUIDE.md](docs/HOTUPDATE_GUIDE.md) — Hot-update mechanics, packaging, deployment, and troubleshooting
- [docs/CRYPTO.md](docs/CRYPTO.md) — Asset/DLL encryption, obfuscation, key delivery, and manifest signing

---

## Notes

- HybridCLR version must strictly match your Unity version; upgrade both together when updating Unity.
- Do not attach hot-update `MonoBehaviour` scripts directly onto base-package assets (scripts will be missing).
- `Games/Shared` is loaded once per session; restart the client after modifying it.
- Secrets (`CryptoSettings.asset`, `symbol-mapping.xml`, signing private keys) are gitignored — see [docs/CRYPTO.md](docs/CRYPTO.md).

## License

[MIT](LICENSE) © tx7do
