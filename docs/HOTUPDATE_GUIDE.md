# Hot-Update Guide

This project uses **HybridCLR** for code hot-updates and **Addressables** for asset hot-updates under a unified **container model**: one codebase serves both single-game and multi-game matrix deployments.

## Architecture Overview

```text
Splash.unity (base package)
  GameBootstrap + PatchUI
    1. Initialize HybridCLR (load AOT supplemental metadata)
    2. Fetch games.json (remote → fallback to StreamingAssets)
    3. Enforce minAppVersion gate
    4. Initialize Addressables
    5. 1 game → enter directly | N games → show GameHallUI

EnterGameRoutine
    1. Compare local Data/games/{id}/state.json vs registry
    2. Download missing/updated DLLs (per-file MD5 check)
    3. Assembly.Load (deduplicated across games)
    4. Invoke entryClass.entryMethod via reflection
    5. Download Addressables by game label
    6. LoadSceneAsync(game entry scene)
```

## Three `games.json` Roles

| Path | Maintained By | Contents |
|---|---|---|
| `Assets/HotUpdate/games.json` | Developers | Definition: `id`, `name`, `dlls`, entry, scene, label |
| `ServerOutput/games.json` | Build tool | Definition + global version + per-game version + DLL MD5/size |
| `StreamingAssets/games.json` | Build tool | Bundled fallback matching built-in DLLs |

## Failure Handling

- **Remote manifest unreachable / bad signature**: falls back to `StreamingAssets` bundled manifest.
- **App version < `minAppVersion` or maintenance enabled**: blocks entry with prompt (and optional *Update* button).
- **DLL download fails**: retries with backoff; uses idle timeout; downloads into staging and swaps atomically so the existing version stays intact.
- **Local DLL corrupted**: pre-load check falls back to `dlls.prev/` before re-downloading.

## Return to Hall Sequence

From hot-update code, call `Common.GameModule.GameRuntime.RequestReturnToHall()`:
1. Invoke `exitMethod` (`GameMain.Exit`) — clears `EventBus`, resumes pause, unloads additive levels, runs `GameScope.DisposeAll()`.
2. Unload entry scene via a reusable empty placeholder scene (never double-release `UnloadSceneAsync` handle since `autoReleaseHandle` defaults to `true`).
3. Re-run bootstrap (matrix returns to hall; single-game re-enters).

## Build Pipeline

```text
HotUpdate/1. Build HotUpdate Package
  Compile → Obfuz obfuscate → Copy & generate games.json
  → Encrypt DLLs (if enabled) → Backfill ciphertext MD5 → Sign manifest → Build Addressables

HotUpdate/Addressables/2. Build Addressables
  Auto-label Assets/AddressableAssets/Games/<gameId>/ → Build → Copy to ServerOutput/Addressables/<Platform>/
```

Local testing:

```bash
python3 tools/serve_hotupdate.py
```

## Menu Quick Reference

- **`Game/HotUpdate Doctor`** — checks environment, DLL hashes, catalog version, cache integrity, and pre-release rules.
- **`Game/Local HotUpdate Server`** — built-in HTTP server (auto-starts in Play).
- **`Game/New Game…`** / **`Game/Switch Environment…`** / **`Game/Build & Smoke`**.
- **`HotUpdate/8. Clear Local HotUpdate Cache`** — simulates first install.
