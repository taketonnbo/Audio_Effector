# ST-LIB-001: フィクスチャフォルダのスキャンとライブラリ表示

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-LIB-001` |
| **対象領域 (`<AREA>`)** | `LIB`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-LIB-001`, `CN-LIB-006`, `CN-LIB-007`, `CN-LIB-008` |
| **優先度** | `P0` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 60 秒 |

---

## 1. 検証目的

- テスト専用フィクスチャフォルダ（`.agent_logs/system_tests/fixtures/`）を指定してフォルダスキャンを実行し、WAV / MP3・日本語および記号付きファイル名・タグ欠損ファイルが取り込まれることを検証する（`CN-LIB-001`）。
- ライブラリ画面（アルバム一覧・アルバム詳細・すべての曲・アーティスト・フォルダ）で楽曲一覧とメタデータ（タイトル・アーティスト・アルバム・再生時間・形式）が正しく表示されることを検証する（`CN-LIB-006`, `CN-LIB-007`, `CN-LIB-008`）。
- ユーザーの既存音楽フォルダには一切触れず、フィクスチャ音源のみを対象とすることを担保する（`CN-APP-INV-001`）。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` により `%APPDATA%\AudioEffector` 退避済み・クリーン状態で `AudioEffector.exe` 起動済みであること。
- **使用フィクスチャ**: `tools/generate_system_test_fixtures.py` で生成した `.agent_logs/system_tests/fixtures/` 全体（`Album_Alpha/`、`Album_Beta_日本語アルバム/`、`Album_EdgeCases/`）。
- **初期画面状態**: メインウィンドウ表示中、ライブラリ未登録状態。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のウィンドウおよび子ダイアログ（フォルダ選択ダイアログ含む）に厳格限定する。ユーザーの個人音楽フォルダを選択してはならない。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | タイトルバーの「ファイル(_F)」→「フォルダをスキャン...」（`FileScanFolderMenuItem`）をクリックする | フォルダ選択ダイアログが表示される | `ST-LIB-001_01_scan_dialog.png` |
| 2 | フォルダ選択ダイアログで `.agent_logs/system_tests/fixtures` を指定して確定する | スキャン処理が開始・完了し、フリーズせずライブラリへ楽曲が反映される | `ST-LIB-001_02_after_scan.png` |
| 3 | 左サイドバーの「アルバム」をクリックし、アルバムカード一覧を確認する | `Album Alpha` および `Album Beta 日本語アルバム` 等のアルバムカードが表示される | `ST-LIB-001_03_albums_view.png` |
| 4 | 左サイドバーの「すべての曲」をクリックし、取り込まれた楽曲一覧を確認する | `Sine 440Hz`、`Sine 880Hz`、`Long Sine 660Hz 30s`、`桜と風 (Live & Acoustic)`、`Minimal MP3 Frame`、タグ欠損 WAV（ファイル名フォールバック表示）が一覧に表示される | `ST-LIB-001_04_all_songs_view.png` |
| 5 | 左サイドバーの「アーティスト」「フォルダ」を順にクリックして階層表示を確認する | アーティスト別一覧およびフィクスチャ配下のフォルダ階層が正しく表示される | `ST-LIB-001_05_artists_and_folders.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] `.agent_logs/system_tests/fixtures` のスキャンがクラッシュ・ハングせず完了すること。
- [ ] 日本語・記号・括弧を含むトラック（`桜と風 (Live & Acoustic)`）や MP3（`Minimal MP3 Frame`）、長尺 WAV（`Long Sine 660Hz 30s`）が文字化けなくライブラリに表示されること。
- [ ] アルバム・すべての曲・アーティスト・フォルダの各ビューで表示崩れがないこと。
- [ ] 0 バイト破損ファイル（`corrupted_zero_byte.wav` / `.mp3`）によりアプリがクラッシュしないこと（破損ファイルスキップ時の NLog `WARN` は許容、想定外の未処理例外 `ERROR` および XAML `BindingError` は 0 件であること）。

### FAIL / BLOCKED 判定基準
- **FAIL**: スキャンが無限ローディングになる、正常フィクスチャ曲が一覧に表示されない、日本語ファイル名が文字化けする、またはクラッシュ／`BindingError` が発生した場合。
- **BLOCKED**: フィクスチャディレクトリが未生成、またはフォルダ選択ダイアログの操作が環境要因で中断した場合。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- タグ欠損 WAV のフォールバックタイトル・アルバム表記のわかりやすさ（`category: "ui_ux"`）
- 0 バイト破損ファイル混在時のスキャン完了通知やステータスバー表示（`category: "spec_question"`）
- スキャン開始から UI 反映までの体感時間（`category: "performance"`）
- フォルダ選択ダイアログのパス入力操作における自動化上の注意点（`category: "test_infra"`）
