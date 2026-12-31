# Game Development Guide

The container, hot-update loader, downloads, and scene loading are already handled. Follow these conventions when writing gameplay.

## Where Code Lives

| Purpose | Directory | Why |
|---|---|---|
| Your gameplay | `Assets/Scripts/HotUpdate/Games/<GameName>/` | Isolated, hot-updatable assembly |
| Global game logic (entry, save, audio, UI) | `Assets/Scripts/HotUpdate/Home/` | Shared by all games |
| Multi-game shared code | `Assets/Scripts/HotUpdate/Games/Shared/` | Downloaded once per session |
| Container & hot-update loader | `Assets/Scripts/Main/` | Rarely needs changes |

Every `.asmdef` under `Assets/Scripts/HotUpdate/` is automatically registered as a hot-update assembly during build.

## Where Assets Live

```text
Assets/AddressableAssets/Games/<gameId>/
├── Scenes/     # Entry scene Main.unity + level scenes
├── Prefabs/
└── Audio/
```

Assets are automatically marked Addressable with address `games/<gameId>/<relative-path>` and label `games/<gameId>`. Always load scenes by address (not `SceneManager.LoadScene("name")`).

## UI, Fonts & Mobile Helpers

- Use **TextMeshPro** (`TextMeshProUGUI`) with default CJK font `NotoSansSC SDF.asset` (backed by subset `NotoSansSC-Subset.ttf`).
- Build runtime UI with `Common.UI.UiBuilder` (`CreateText`, `CreateButton`, `CreateOverlayCanvas`, `SetBox`, `Stretch`).
- Apply safe-area handling to edge-pinned UI with `UiBuilder.FitSafeArea(rectTransform)`.
- Use `Common.Utilities.BackKey.PressedThisFrame()` for back/Esc handling.
- Use `Common.Utilities.Haptics.Vibrate()` (respects player settings).
- Apply target FPS (`30/60/120`) with `FrameRate.Apply()`.

## Core Systems Quick Reference

### EventBus
```csharp
struct PlayerDied { public int score; }
EventBus.Subscribe<PlayerDied>(OnPlayerDied);
EventBus.Publish(new PlayerDied { score = 100 });
EventBus.Unsubscribe<PlayerDied>(OnPlayerDied);
```
Snapshot iteration makes subscribe/unsubscribe inside callbacks safe. `GameMain.Exit()` clears all subscriptions automatically.

### Object Pool
```csharp
var pool = new GameObjectPool(prefab, parent: transform, prewarm: 10);
var go = pool.Get(position, rotation);
pool.Release(go);
pool.Clear();
```

### Tween
```csharp
Tween.To(1f, 0f, 0.3f, v => canvasGroup.alpha = v);
Tween.FadeTo(canvasGroup, 0f, 0.25f);
Tween.MoveTo(transform, targetPos, 0.25f, Tween.Ease.OutQuad);
Tween.ScaleTo(transform, Vector3.one * 1.1f, 0.15f, Tween.Ease.OutBack);
var handle = Tween.Delay(0.5f, () => Debug.Log("0.5s"));
handle.Stop();
```

### Loading Overlay & Pause
- `LoadingOverlay.Show("Loading…")` / `SetProgress(0.5f)` / `Hide()` (called automatically by `GameFlow.LoadLevel`).
- `GamePause.Pause()` / `Resume()` / `Toggle()`. `GamePauseWatcher` auto-pauses on backgrounding; `SystemMenu` pops up so the player resumes explicitly.

### Player Settings & Localization
- `Common.PlayerSettings` (`Music`, `Sfx`, `Vibration`, `TargetFrameRate`) persists globally to `persistentDataPath/save/player_settings.json` (independent of save slots).
- `Common.Localization` (`Init`, `Language`, `Get`, `SetTable`, `LanguageChanged`) falls back `current → zh-CN → key`.

### ResLoader & GameScope
```csharp
var loader = ResLoader.Create();                    // Released on exit
var go = loader.Instantiate("games/main/Prefabs/Enemy");

var svc = new GameObject("[MyService]");
DontDestroyOnLoad(svc);
GameScope.Track(svc);                               // Destroyed on exit
GameScope.OnDispose(() => connection.Dispose());    // Runs LIFO before GameObjects are destroyed
```

### Save System (Multi-Slot, Atomic, Versioned, Optional Encryption)
```csharp
SaveSystem.Init();
SaveSystem.SwitchSlot(2);                           // Slots 0..99 (slot 0 = save/ root)
SaveSystem.Save("progress", data);
var loaded = SaveSystem.Load<SaveData>("progress");

SaveSystem.SaveVersioned("progress", data, version: 3);
var migrated = SaveSystem.LoadVersioned<Progress>("progress", 3, Migrate);

SaveSystem.SetEncryptionKey("passphrase");          // Optional AES-256
```

## Entry & Exit Order

`GameMain.Run()` applies FPS, initializes save slots/settings, ensures `GamePauseWatcher` & `SystemMenu`, and subscribes to `sceneLoaded`.
`GameMain.Exit()` unsubscribes, resumes pause, clears `EventBus`, unloads additive levels via `GameFlow.UnloadCurrent()`, and calls `GameScope.DisposeAll()`.

## Important Pitfalls

- Never attach hot-update `MonoBehaviour` scripts onto base-package assets.
- `Games/Shared` is loaded once per session; restart the client after modifying it.
- Keep `dlls` in `games.json` in dependency order (`Hot.Game.Shared.dll` first).
- Use lowercase + underscores for `gameId`.
- Hot-update code must not reference `Main` assembly directly — go through `Common`.

## Unit Tests & CI

```bash
bash tools/ci.sh            # Full pipeline (EditMode + build + server + PlayMode)
bash tools/ci.sh editmode   # EditMode tests only
bash tools/ci.sh playmode   # PlayMode tests only
bash tools/ci.sh smoke      # Packaged player smoke test
```
