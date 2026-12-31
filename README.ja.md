# UnityGameTemplate（Unity ゲーム開発テンプレート）

[English](README.md) | [简体中文](README.zh-CN.md) | **日本語**

**Unity 6 + HybridCLR + Addressables** をベースにした、すぐに開発を始められるゲームフレームワークテンプレートです。

セーブ、オーディオ、ポーズ、多言語対応、設定パネル、システムメニュー、ホットアップデート、診断ツール、暗号化/難読化フック、CI スクリプトを標準搭載しています。ゲームロジックを `Assets/Scripts/HotUpdate/` に書くだけで、ベースアプリを再配布せず更新を配信できます。

> **コンテナモデル**：1 つのコードベースで「単一ゲーム」と「マルチゲームマトリクス」の両方に対応します。`Assets/HotUpdate/games.json` のエントリ数を変えるだけで切り替わり、コード変更は不要です。

## クイックスタート（30 秒）

```bash
python tools/new_game.py mygame "My Game"   # または Unity メニュー: Game/新建游戏…
```

1. 生成された `Assets/AddressableAssets/Games/mygame/Scenes/Main.unity` を開いてシーンを配置
2. `HotUpdate/1. Build HotUpdate Package` → `HotUpdate/Addressables/2. Build Addressables` を実行
3. `Game/本地热更服务器` を起動（Play 時に自動起動、`python tools/serve_hotupdate.py` でも可）
4. **Play** を押して動作確認

初回セットアップは [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md) を参照してください。

## 主な収録機能

| 機能 | 場所 |
|---|---|
| エントリ/終了/シーン準備コールバック（自動クリーンアップ） | `Assets/Scripts/HotUpdate/Home/GameMain.cs` |
| レベル切替・リスタート・アンロード | `Assets/Scripts/HotUpdate/Home/GameFlow.cs` |
| マルチスロットセーブ（`0..99`、アトミック書込、バックアップ復旧、暗号化対応） | `Assets/Scripts/HotUpdate/Home/SaveSystem.cs` |
| BGM / SFX オーディオ（フェード・永続化・終了時解放） | `Assets/Scripts/HotUpdate/Home/AudioManager.cs` |
| 一時停止（バックグラウンド自動停止）& システムメニュー（`Esc`） | `GamePause.cs`, `SystemMenu.cs` |
| 型安全イベントバス / オブジェクトプール / Tween / ローディングオーバーレイ | `EventBus.cs`, `ObjectPool.cs`, `Tween.cs`, `LoadingOverlay.cs` |
| Addressables リソースローダー & 終了時クリーンアップスコープ | `ResLoader.cs`, `GameScope.cs` |
| プレイヤー設定 / 多言語（`zh-CN`/`en`） / セーフエリア / UI ビルダー | `Assets/Scripts/Common/` |
| GoWind UBA 分析 SDK 統合 | `Assets/Scripts/Common/Uba/` |
| 一括 CI / デプロイ / スモークテスト / デバッグ HUD | `tools/ci.sh`, `deploy.py`, `player_smoke.py` |
| マニフェスト署名・暗号化・DLL 難読化（Obfuz） | `Packages/com.tx7do.addressables-crypto/`, [docs/CRYPTO.md](docs/CRYPTO.md) |

## ディレクトリ構成

```text
Assets/
├── Scripts/
│   ├── HotUpdate/              # ゲームコード（すべてホットアップデート対象）
│   │   ├── Home/               # 共通ゲームロジック
│   │   └── Games/
│   │       ├── Shared/         # ゲーム間共有コード
│   │       └── <GameName>/     # ゲーム別アセンブリ
│   ├── Main/                   # コンテナ & ローダー
│   └── Common/                 # 共通契約/ユーティリティ
├── AddressableAssets/
│   ├── Games/<gameId>/         # ゲーム別シーン/プレハブ/オーディオ
│   └── Scenes/Splash.unity     # 組み込み Splash シーン
└── HotUpdate/games.json        # ゲームマニフェスト
```

## ドキュメント

インデックス：[docs/README.md](docs/README.md)

- [docs/GETTING_STARTED.md](docs/GETTING_STARTED.md) — 環境構築・ビルド・動作確認
- [docs/GAME_DEV.md](docs/GAME_DEV.md) — 開発規約と注意点
- [docs/HOTUPDATE_GUIDE.md](docs/HOTUPDATE_GUIDE.md) — ホットアップデートとデプロイ手順
- [docs/CRYPTO.md](docs/CRYPTO.md) — 暗号化・難読化・鍵配信・署名

## ライセンス

[MIT](LICENSE) © tx7do
