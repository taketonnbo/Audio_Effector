# ST-LIB-003: 楽曲プロパティ表示とコマンドパレット操作

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-LIB-003` |
| **対象領域 (`<AREA>`)** | `LIB`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-LIB-006`, `CN-APP-006` |
| **優先度** | `P1` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 50 秒 |

---

## 1. 検証目的

- 楽曲のコンテキストメニューから「プロパティ」（`TrackPropertiesDialog`、タイトル「楽曲のプロパティ」）を開き、基本情報（タイトル・アーティスト・アルバム・ファイル情報・音質バッジ等）が正しく表示されることを検証する（`CN-LIB-006`）。
- `Ctrl+K` またはタイトルバー「表示(_V)」→「コマンドパレットを開く...」（`ViewCommandPaletteMenuItem`）からコマンドパレット（`CommandPaletteOverlayView`）を開き、キーワード絞り込み・コマンド実行・`Esc` クローズが動作することを検証する（`CN-APP-006`）。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` によりクリーン起動済み、かつ `.agent_logs/system_tests/fixtures/` をスキャン済みであること。
- **使用フィクスチャ**: `.agent_logs/system_tests/fixtures/Album_Beta_日本語アルバム/01_桜と風 (Live & Acoustic) [Test].wav` および `Album_Alpha/03_Long_Sine_660Hz_30s.wav`。
- **初期画面状態**: 左サイドバー「すべての曲」表示中。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のメインウィンドウおよび子ダイアログ（`TrackPropertiesDialog`）に厳格限定する。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | 「すべての曲」で `桜と風 (Live & Acoustic)` を右クリック →「プロパティ表示」（または「プロパティ」）をクリックする | 「楽曲のプロパティ」ダイアログが開き、`TitleValueTextBlock`, `ArtistValueTextBlock`, `AlbumValueTextBlock` に日本語メタデータと WAV 品質バッジが正しく表示される | `ST-LIB-003_01_track_properties.png` |
| 2 | 「楽曲のプロパティ」ダイアログを閉じる | メインウィンドウへフォーカスが正常復帰する | — |
| 3 | `Shortcut` で `Ctrl+K` を送信する（または「表示(_V)」→「コマンドパレットを開く...」をクリック） | コマンドパレットオーバーレイ（`CommandPaletteOverlayView`）が開き、`SearchInputTextBox` へフォーカスされる | `ST-LIB-003_02_command_palette_open.png` |
| 4 | 検索欄へ `Long Sine` または `イコライザー` と入力し、候補一覧（`ResultsListBox`）から Enter で実行する | 入力に応じて候補がリアルタイムに絞り込まれ、選択したアクション（楽曲再生または画面遷移）が実行されてパレットが閉じる | `ST-LIB-003_03_command_palette_execute.png` |
| 5 | 再度 `Ctrl+K` でコマンドパレットを開き、`Esc` キーを送信する | オーバーレイが即座に閉じ、元の画面状態が崩れない | `ST-LIB-003_04_command_palette_esc.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] 「楽曲のプロパティ」ダイアログにタイトル・アーティスト・アルバム・ファイル詳細が文字化け・見切れなく表示されること（`CN-LIB-006`）。
- [ ] `Ctrl+K` でコマンドパレットが開き、絞り込み・Enter 実行・`Esc` クローズがいずれも正常動作すること（`CN-APP-006`）。
- [ ] 実行中の NLog `ERROR` および XAML `BindingError` が 0 件であること。

### FAIL / BLOCKED 判定基準
- **FAIL**: プロパティダイアログが空／文字化け／クラッシュする、コマンドパレットが開かない・閉じられない・候補実行に失敗する、または `ERROR` / `BindingError` が発生した場合。
- **BLOCKED**: ライブラリ未スキャンまたは環境要因によりショートカット送信を完遂できない場合。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- 長いファイルパスや日本語記号を含むタイトルのプロパティ表示折り返し（`category: "ui_ux"`）
- コマンドパレットの検索ヒット応答速度（`category: "performance"`）
- コマンドモード（`>` プレフィックス等）と楽曲検索モードの切替分かりやすさ（`category: "spec_question"`）
- オーバーレイ表示中の `Snapshot` 要素取得のしやすさ（`category: "test_infra"`）
