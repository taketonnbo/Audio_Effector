# ST-LYR-003: LRC 自動生成の初回利用ガイドライン承諾ガード

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-LYR-003` |
| **対象領域 (`<AREA>`)** | `LYR`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-LYR-011`, `CN-LYR-012` |
| **優先度** | `P2` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 50 秒 |

---

## 1. 検証目的

- クリーン状態の初回起動時に LRC 自動生成画面（`LrcGeneratorView`）を開いた際、著作権・利用ガイドライン未承諾カード（`CopyrightGuidelineAcceptBanner`）が表示され、未承諾のまま生成処理を実行できないようガードされていることを検証する（`CN-LYR-011`, `CN-LYR-012`）。
- バナー内の承諾ボタン（`AcceptCopyrightGuidelineButton`）をクリックすると、ガイドライン承諾状態へ切り替わり、`CopyrightGuidelineAcceptBanner` が非表示になって常設のガイドライン通知バー（`CopyrightGuidelineNoticeBar`）へ遷移するとともに、LRC 自動生成 UI のガードが解除されることを検証する。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` により `%APPDATA%\AudioEffector` 退避済み・クリーン状態（ガイドライン未承諾状態）で起動済み、かつ `.agent_logs/system_tests/fixtures/` をスキャン済みであること。
- **使用フィクスチャ**: `.agent_logs/system_tests/fixtures/Album_Alpha/02_Sine_880Hz.wav`（同名 `.lrc` が存在しないトラック）。
- **初期画面状態**: 左サイドバー「すべての曲」表示中。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のウィンドウおよび子ダイアログに厳格限定する。Whisper モデルの実ダウンロードやネットワーク通信を伴う生成実行は本シナリオのスコープ外とする。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | 「すべての曲」で `.lrc` 未存在トラック `Sine 880Hz` を右クリック →「LRC を自動生成...」をクリックする（または再生／一時停止で `CurrentTrack` を設定し「表示(_V)」→「右側下部拡張タブ」→「LRC エディタ」を開く） | `LrcGeneratorView` が入力・待機状態で開き、上部に著作権・利用ガイドライン未承諾カード（`CopyrightGuidelineAcceptBanner`）が表示され、生成実行系ボタンが未承諾ガード（無効／ロック）状態になっている | `ST-LYR-003_01_guideline_banner_visible.png` |
| 2 | 未承諾状態のまま、生成実行系ボタンが無効化／ブロックされており生成処理が走らないことを確認する | 未承諾のまま生成が開始されない（`CN-LYR-011`, `CN-LYR-012`） | `ST-LYR-003_02_generation_blocked.png` |
| 3 | バナー内の承諾ボタン（`AcceptCopyrightGuidelineButton`、`AutomationProperties.Name`: `著作権・利用ガイドラインを確認して利用する`）をクリックする | `CopyrightGuidelineAcceptBanner` が非表示になって常設のガイドライン通知バー（`CopyrightGuidelineNoticeBar`）へ切り替わり、LRC 自動生成の各操作（テキスト読込／音声文字起こしモード）のガードが解除される | `ST-LYR-003_03_guideline_accepted.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] 初回未承諾状態で `CopyrightGuidelineAcceptBanner` が表示され、承諾前に生成実行がブロックされること（`CN-LYR-011`, `CN-LYR-012`）。
- [ ] `AcceptCopyrightGuidelineButton` クリック後に `CopyrightGuidelineAcceptBanner` が非表示・`CopyrightGuidelineNoticeBar` が表示され、自動生成 UI のガードが解除されること。
- [ ] 実行中の NLog `ERROR` および XAML `BindingError` が 0 件であること。

### FAIL / BLOCKED 判定基準
- **FAIL**: 初回起動でバナーが表示されない／未承諾でも生成が走る、承諾ボタン押下後もバナーが消えない／ガード解除されない、またはクラッシュ／`ERROR` / `BindingError` が発生した場合。
- **BLOCKED**: 環境がクリーン状態ではなく既にガイドライン承諾済み設定が残っていた場合（`Setup` のクリーン状態を再確認し `BLOCKED` として記録）。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- ガイドライン未承諾カード（`CopyrightGuidelineAcceptBanner`）および常設通知バー（`CopyrightGuidelineNoticeBar`）の文言視認性・折り返し（`category: "ui_ux"`）
- ワンクリック即時承諾 UI の誤操作防止観点での使い勝手（`category: "spec_question"`）
- 承諾後の UI 状態切替レスポンス（`category: "performance"`）
- `.lrc` 未存在曲（`02_Sine_880Hz.wav`）を使うことで状態 3（入力・待機状態）へ確実に遷移させる運用メモ（`category: "test_infra"`）
