# UnityGameTemplate（Unity 6 ゲーム開発テンプレート）

[English](README.md) | [简体中文](README.zh-CN.md) | **日本語**

**Unity 6 + HybridCLR + Addressables** をベースにした、すぐに開発を始められるゲームフレームワークテンプレートです。セーブ、オーディオ、ポーズ、多言語対応、設定パネル、システムメニュー、ホットアップデート、診断ツール、暗号化/難読化フック、CI スクリプト、**GoWind UBA 分析 SDK** を標準搭載しています。

> **コンテナモデル**：1 つのコードベースで「単一ゲーム」と「マルチゲームマトリクス」の両方に対応します。`Assets/HotUpdate/games.json` のエントリ数を変えるだけで切り替わり、コード変更は不要です。

---

## 目次

- [クイックスタート](#クイックスタート)
- [主な収録機能](#主な収録機能)
- [ディレクトリ構成](#ディレクトリ構成)
- [シングルゲーム vs マルチゲーム](#シングルゲーム-vs-マルチゲーム)
- [起動引数とコマンド](#起動引数とコマンド)
- [ドキュメント](#ドキュメント)
- [動作要件](#動作要件)
- [ライセンス](#ライセンス)

---

## クイックスタート

### 1. 新しいゲームを作成

```bash
python tools/new_game.py mygame "My Game"   # または Unity メニュー: Game/新建游戏…
```

### 2. ビルドして実行

1. 生成された `Assets/AddressableAssets/Games/mygame/Scenes/Main.unity` を編集。
2. `HotUpdate/1. Build HotUpdate Package` → `HotUpdate/Addressables/2. Build Addressables` を実行。
3. `Game/本地热更服务器` を起動（Play 時自動起動、`python tools/serve_hotupdate.py` でも可）。
4. **Play** を押して確認。

初回セットアップは [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md) を参照してください。

### 3. CI 実行

```bash
bash tools/ci.sh editmode   # EditMode 単体テスト
bash tools/ci.sh playmode   # PlayMode テスト
bash tools/ci.sh smoke      # --smoke-test 検証
bash tools/ci.sh all        # 全工程
```

---

## 主な収録機能

| カテゴリ | 機能 | 主なファイル |
|---|---|---|
| **ブート & コンテナ** | エントリ/終了/自動クリーンアップ、`--smoke-test` / `--debug-hud` | `GameBootstrap.cs`, `SmokeTest.cs`, `DebugHud.cs`, `GameMain.cs` |
| **ゲームマニフェスト** | `games.json` パーサー、単一/マトリクス切替 | `Assets/HotUpdate/games.json`, `GameRegistry.cs` |
| **フロー & ローディング** | レベル切替、リスタート、自動ローディングオーバーレイ | `GameFlow.cs`, `LoadingOverlay.cs` |
| **セーブ** | マルチスロット（`0..99`）、アトミック書込、`.bak` 復旧、暗号化 | `SaveSystem.cs`, `AtomicFile.cs` |
| **設定 & 多言語** | 音楽/SFX/振動/FPS/言語（`zh-CN` / `en`） | `PlayerSettings.cs`, `Localization.cs` |
| **ゲーム基盤** | EventBus、ObjectPool、Tween、Pause、GameScope、ResLoader、AudioManager | `Assets/Scripts/HotUpdate/Home/` |
| **ホットアップデート & セキュリティ** | HybridCLR + Addressables、署名、暗号化、Obfuz 難読化 | `Packages/com.tx7do.addressables-crypto/` |
| **分析（UBA）** | GoWind UBA SDK ファサード + `Resources/UbaConfig.asset` | `Assets/Scripts/Common/Uba/` |
| **ツール & テスト** | 診断台、ローカルサーバー、デプロイ、CI、48 テストファイル | `Assets/Editor/`, `tools/`, `Assets/Tests/` |

---

## ディレクトリ構成

```text
Assets/
├── Scripts/
│   ├── HotUpdate/              # ゲームコード（ホットアップデート対象）
│   ├── Main/                   # コンテナ & ローダー
│   └── Common/                 # 共通契約 / UI / UBA / ユーティリティ
├── AddressableAssets/
│   ├── Games/<gameId>/         # ゲーム別アセット
│   └── Scenes/Splash.unity     # 組み込み Splash シーン
├── HotUpdate/games.json        # ゲームマニフェスト
└── Tests/                      # EditorTests & PlayModeTests（48 ファイル）
```

---

## シングルゲーム vs マルチゲーム

| モード | `games.json` エントリ数 | 起動 | ダウンロード |
|---|---|---|---|
| シングルゲーム | `1` | 直接開始 | 起動時 |
| マルチゲーム | `N` | ロビー表示 | オンデマンド |

---

## 起動引数とコマンド

| フラグ / コマンド | 動作 |
|---|---|
| `--smoke-test` | セルフチェック後に終了（`0` 成功 / `1` 失敗） |
| `--debug-hud` | FPS / メモリ / バージョン情報を表示 |
| `python tools/deploy.py` | 安全な順序でアップロード |
| `python tools/serve_hotupdate.py` | ローカル HTTP サーバー（`127.0.0.1:8080`） |

---

## ドキュメント

インデックス：[docs/README.md](docs/README.md)

- [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md) — 環境構築と初回起動
- [docs/GAME_DEV.md](docs/GAME_DEV.md) — 開発規約と注意点
- [docs/HOTUPDATE_GUIDE.md](docs/HOTUPDATE_GUIDE.md) — ホットアップデートとデプロイ
- [docs/CRYPTO.md](docs/CRYPTO.md) — 暗号化・難読化・署名
- [docs/UBA_GUIDE.md](docs/UBA_GUIDE.md) — GoWind UBA SDK 設定と使い方

---

## 動作要件

- **Unity 6**（6000.3.19f1 以降）+ **IL2CPP**
- **HybridCLR**（Unity バージョンと厳密に一致）
- **Python 3**（任意、`tools/` の CLI 用）

## ライセンス

[MIT](LICENSE) © tx7do
