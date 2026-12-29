# ST-LYR-001: 外部 `.lrc` 同期表示・アクティブ行追従・行クリックシーク

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-LYR-001` |
| **対象領域 (`<AREA>`)** | `LYR`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-LYR-001`, `CN-LYR-005`, `CN-LYR-006` |
| **優先度** | `P1` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 60 秒 |

---

## 1. 検証目的

- 音源と同名の外部 `.lrc` ファイルが存在する長尺フィクスチャ楽曲を再生した際、右側拡張パネルの「歌詞」タブ（`LyricsView`）へ同期歌詞が自動読み込み・表示されることを検証する（`CN-LYR-001`）。
- 再生経過時間の進行に合わせて、`LyricsListBox` 上のアクティブ歌詞行ハイライトが `[00:00.50]` → `[00:02.50]` → `[00:05.00]` へ自動追従することを検証する（`CN-LYR-005`）。
- 任意の歌詞行（例: `[00:05.00]` 行）をクリックした際、該当タイムスタンプ位置へ再生がシークされることを検証する（`CN-LYR-006`）。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` によりクリーン起動済み、かつ `.agent_logs/system_tests/fixtures/` をスキャン済みであること。
- **使用フィクスチャ**: Phase 1 で拡充した長尺フィクスチャペア
  - `.agent_logs/system_tests/fixtures/Album_Alpha/03_Long_Sine_660Hz_30s.wav`（30 秒）
  - `.agent_logs/system_tests/fixtures/Album_Alpha/03_Long_Sine_660Hz_30s.lrc`（`[00:00.50]`, `[00:02.50]`, `[00:05.00]`, `[00:07.50]`, `[00:15.00]`, `[00:25.00]` の 6 行）
- **初期画面状態**: メインウィンドウ表示中。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のウィンドウおよび子ダイアログに厳格限定する。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | タイトルバー「表示(_V)」→「右側下部拡張タブ」→「歌詞」（`ViewRightExtensionLyricsMenuItem`）をクリックして `LyricsView` を開く | 右側パネルが開き、「歌詞」ヘッダおよび歌詞表示領域（`LyricsListBox`）が表示される | `ST-LYR-001_01_lyrics_panel_open.png` |
| 2 | 「すべての曲」から `Long Sine 660Hz 30s` を再生開始する | `LyricsListBox` に外部 `.lrc` の 6 行が読み込まれ、ソース種別バッジ（`SourceTypeBadgeText`）に外部 LRC 相当の表示が出る | `ST-LYR-001_02_lrc_loaded.png` |
| 3 | 約 3 秒待機し、再生経過時間が `00:02.50` を超えた時点の表示を確認する | アクティブハイライト行が 1 行目（`00:00.50`）から 2 行目（`00:02.50`）へ自動追従している | `ST-LYR-001_03_active_line_follow.png` |
| 4 | 3 行目（`Line 3 at 5.0 seconds after 3-second rule threshold`）をクリックする | 再生位置が `00:05` 付近へシークされ、3 行目がアクティブハイライト状態になる | `ST-LYR-001_04_click_seek_to_5s.png` |
| 5 | 歌詞ヘッダの再読み込みボタン（`HeaderReloadButton`、ToolTip「歌詞を再読み込み」）をクリックする | クラッシュや歌詞消失なく再読み込みが完了する | `ST-LYR-001_05_reload_lyrics.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] 同名外部 `.lrc` の全 6 行が文字化け・欠落なく読み込まれること（`CN-LYR-001`）。
- [ ] 再生経過に伴いアクティブ行ハイライトがタイムスタンプ通りに自動追従すること（`CN-LYR-005`）。
- [ ] 歌詞行クリックで対応タイムスタンプ位置へシークされること（`CN-LYR-006`）。
- [ ] 実行中の NLog `ERROR` および XAML `BindingError` が 0 件であること。

### FAIL / BLOCKED 判定基準
- **FAIL**: `.lrc` が読み込まれない、ハイライトが追従しない、行クリックでシークされない、または `ERROR` / `BindingError` が発生した場合。
- **BLOCKED**: 長尺フィクスチャ（`03_Long_Sine_660Hz_30s.wav` / `.lrc`）未生成、またはオーディオ出力デバイス不在により再生追従検証を完遂できない場合。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- アクティブ行の強調スタイル・コントラスト・自動スクロールの滑らかさ（`category: "ui_ux"`）
- クリックシークからハイライト反映までの体感遅延（`category: "performance"`）
- 日本語 `.lrc`（`01_桜と風 (Live & Acoustic) [Test].lrc`）での表示確認メモ（`category: "spec_question"`）
- 30 秒曲のタイムスタンプ間隔とスクリーンショット撮影タイミングの取りやすさ（`category: "test_infra"`）
