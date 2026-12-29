# ST-LYR-002: LRC エディタ画面での既存 `.lrc` 読み込みと手動編集

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-LYR-002` |
| **対象領域 (`<AREA>`)** | `LYR`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-LYR-009`, `CN-LYR-010`, `CN-LYR-INV-002` |
| **優先度** | `P1` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 60 秒 |

---

## 1. 検証目的

- LRC エディタ画面（`LrcGeneratorView`）を開き、既存 `.lrc` を持つフィクスチャ楽曲の歌詞テキスト・タイムスタンプを読み込んで手動編集・オフセット調整・保存ができることを検証する（`CN-LYR-009`, `CN-LYR-010`）。
- 編集・保存後、歌詞表示ビュー（`LyricsView`）へ戻った際に編集内容が即座に反映され、かつ音源ファイル本体（`.wav`）が一切改変されていないことを検証する（`CN-LYR-INV-001`, `CN-LYR-INV-002`）。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` によりクリーン起動済み、かつ `.agent_logs/system_tests/fixtures/` をスキャン済みであること。
- **使用フィクスチャ**: `.agent_logs/system_tests/fixtures/Album_Alpha/03_Long_Sine_660Hz_30s.wav` および対応 `.lrc`（**安全手順**: テスト専用の自動生成フィクスチャ配下の `.lrc` のみを編集対象とし、ユーザーの既存音楽フォルダには一切触れない。また、WAV 音源本体は改変しないこと。必要に応じて終了後に `generate_system_test_fixtures.py --clean` で再生成する）。
- **初期画面状態**: 「すべての曲」表示中（または `Long Sine 660Hz 30s` を再生／一時停止中で `CurrentTrack` が設定済みであること）。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のウィンドウおよび子ダイアログに厳格限定する。音源ファイル（`.wav`）本体への破壊的変更を行わないこと。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | 「すべての曲」で `Long Sine 660Hz 30s` を右クリック →「LRC を自動生成...」をクリックする（または `Long Sine 660Hz 30s` を再生開始／一時停止して `CurrentTrack` を設定した状態で、タイトルバー「表示(_V)」→「右側下部拡張タブ」→「LRC エディタ」（`ViewRightExtensionLrcEditorMenuItem`）をクリックする） | 右側拡張パネルに「LRC 自動生成」（`LrcGeneratorView`）が開く | `ST-LYR-002_01_lrc_editor_open.png` |
| 2 | 既存 `.lrc` の読み込み（または自動読込されたエディタ欄）を確認する | `03_Long_Sine_660Hz_30s.lrc` のタイムタグ付き歌詞行がエディタへ表示される | `ST-LYR-002_02_existing_lrc_loaded.png` |
| 3 | 1 行目の歌詞テキスト末尾へ ` [Edited]` を追記し、保存ボタンをクリックする | 保存完了状態となり、クラッシュや文字化けが発生しない | `ST-LYR-002_03_lrc_edited_and_saved.png` |
| 4 | 「← 歌詞へ戻る」（`BackToLyricsButton`）をクリックして `LyricsView` へ遷移する | `LyricsView` の 1 行目に追記した `[Edited]` が反映されている | `ST-LYR-002_04_reflected_in_lyrics_view.png` |
| 5 | テスト検証後、`03_Long_Sine_660Hz_30s.wav` のファイルサイズ／更新時刻が変わっていないこと（音源本体非破壊）を確認する | `.lrc` ファイルのみ更新され、`.wav` 音源本体は未改変である | — |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] 既存 `.lrc` が LRC エディタへ正しく読み込まれ、手動編集・保存が完了すること（`CN-LYR-009`, `CN-LYR-010`）。
- [ ] 保存後の内容が `LyricsView` へ反映され、音源 `.wav` 本体が一切改変されないこと（`CN-LYR-INV-002`）。
- [ ] 実行中の NLog `ERROR` および XAML `BindingError` が 0 件であること。

### FAIL / BLOCKED 判定基準
- **FAIL**: 既存 `.lrc` が読み込めない、保存失敗・文字化け、`LyricsView` へ反映されない、または `ERROR` / `BindingError` が発生した場合。
- **BLOCKED**: フィクスチャ未生成または環境要因により編集・保存手順を完遂できない場合。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- エディタ欄のフォント視認性・タイムスタンプオフセット調整 UI の操作感（`category: "ui_ux"`）
- 未保存編集状態で画面遷移した際の確認ガード有無（`category: "spec_question"`）
- 保存・`LyricsView` 切替のレスポンス体感（`category: "performance"`）
- 編集テスト後にフィクスチャをクリーン再生成する運用上の注意点（`category: "test_infra"`）
