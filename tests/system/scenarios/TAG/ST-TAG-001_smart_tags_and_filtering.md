# ST-TAG-001: スマートタグ付与・正規化・タグクラウド・AND/OR フィルタ

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-TAG-001` |
| **対象領域 (`<AREA>`)** | `TAG`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-TAG-001`, `CN-TAG-002`, `CN-TAG-004`, `CN-TAG-005` |
| **優先度** | `P1` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 60 秒 |

---

## 1. 検証目的

- 右側下部拡張タブ「タグ」（`SmartTagsView`）から楽曲に対してスマートタグを付与・解除でき、前後空白および先頭 `#` / `＃` のトリム正規化と大文字・小文字の区別（`Chill` と `chill` は別タグとして独立管理）が適用されることを検証する（`CN-TAG-001`, `CN-TAG-002`）。
- 付与したタグがタグクラウド一覧へ集計表示され、複数タグ選択時の AND / OR フィルタ切替によって該当楽曲一覧が正確に絞り込まれることを検証する（`CN-TAG-004`, `CN-TAG-005`）。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` によりクリーン起動済み、かつ `.agent_logs/system_tests/fixtures/` をスキャン済みであること。
- **使用フィクスチャ**: `.agent_logs/system_tests/fixtures/Album_Alpha/` の 2 曲以上（`Sine 440Hz`, `Long Sine 660Hz 30s`）。
- **初期画面状態**: 左サイドバー「すべての曲」表示中、タグ未付与状態。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のウィンドウおよび子ダイアログに厳格限定する。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | `Long Sine 660Hz 30s` を再生開始（または一時停止して `CurrentTrack` を設定）した状態で、タイトルバー「表示(_V)」→「右側下部拡張タブ」→「タグ」（`ViewRightExtensionTagsMenuItem`）をクリックする（※アルバム詳細画面から対象曲を右クリック →「タグを表示」でも可） | 右側拡張パネルに `SmartTagsView` が開き、`TargetTrackTitleText` に `Long Sine 660Hz 30s`、スコープ「この曲」（`TrackScopeRadioButton`）が表示される | `ST-TAG-001_01_tags_panel_open.png` |
| 2 | タグ入力欄（`TagInputTextBox`）へ `  Chill  `（前後空白付き）と `Ambient` を順に入力し「追加」（`AddTagButton`）をクリックする。さらに再度 `Chill` を入力して追加を試みる | 前後空白がトリムされて `#Chill` / `#Ambient` のタグチップが `TargetTrackTagsItemsControl` に追加され、完全一致する再入力 `Chill` は重複付与されない | `ST-TAG-001_02_tags_added_normalized.png` |
| 3 | 別トラック `Sine 440Hz` を再生開始（またはアルバム詳細右クリック →「タグを表示」）して対象曲を切り替え、小文字タグ `chill` のみを追加する | 大文字・小文字を区別するため、`#Chill` に統合されず、タグクラウド（`TagCloudItemsControl`）に `#Ambient (1)`・`#Chill (1)`・`#chill (1)` の 3 タグがコードポイント順で独立集計表示される | `ST-TAG-001_03_tag_cloud_counts.png` |
| 4 | タグクラウドで `#Chill` と `#chill` の両方を選択し、`MatchModeAndButton`（「AND」）と `MatchModeOrButton`（「OR」）を切り替える | `AND` 時は `MatchedTrackCountText` に `0 曲一致`（別タグとして区別されるため）・`PreviewSmartMixNameText` に `#Chill & #chill`、`OR` 時は `2 曲一致`・`#Chill | #chill` が表示される | `ST-TAG-001_04_and_or_filtering.png` |
| 5 | 付与済みタグチップの `×` ボタン（ToolTip「このタグを解除」）をクリックする | 対象タグのみが解除され（大小違いのタグは残る）、タグクラウド件数および一致件数表示も即座に減算更新される | `ST-TAG-001_05_tag_removed.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] 前後空白のトリム正規化が機能しつつ、`Chill` と `chill` が別個のタグとして管理され、完全一致のみ重複排除されること（`CN-TAG-001`, `CN-TAG-002`, `CN-TAG-INV-007`）。
- [ ] タグクラウドの件数表示および AND / OR フィルタ結果が実データと完全一致すること（`CN-TAG-004`, `CN-TAG-005`）。
- [ ] タグ解除が即座に反映され、音源ファイル本体を改変しないこと。
- [ ] 実行中の NLog `ERROR` および XAML `BindingError` が 0 件であること。

### FAIL / BLOCKED 判定基準
- **FAIL**: タグ追加・解除が反映されない、AND/OR の絞り込み件数が誤っている、クラッシュまたは `ERROR` / `BindingError` が発生した場合。
- **BLOCKED**: ライブラリ未スキャンまたは環境要因により入力操作を完遂できない場合。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- タグチップの折り返しレイアウトや削除ボタン（`×`）の押しやすさ（`category: "ui_ux"`）
- フィルタ切替時の描画レスポンス（`category: "performance"`）
- 「アルバム全曲」（`AlbumScopeRadioButton`）切替時の挙動確認（`category: "spec_question"`）
- 右側拡張タブ内のスクロール領域と `Snapshot` 取得安定性（`category: "test_infra"`）
