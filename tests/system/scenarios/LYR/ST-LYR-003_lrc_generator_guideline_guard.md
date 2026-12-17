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
- ガイドライン確認ダイアログで「キャンセル／未承諾」とした場合はバナーが残存してガードが維持され、「承諾（同意）」を実行した後のみバナーが消えて自動生成 UI がアンロックされることを検証する。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` により `%APPDATA%\AudioEffector` 退避済み・クリーン状態（ガイドライン未承諾状態）で起動済み、かつ `.agent_logs/system_tests/fixtures/` をスキャン済みであること。
- **使用フィクスチャ**: `.agent_logs/system_tests/fixtures/Album_Alpha/02_Sine_880Hz.wav`（同名 `.lrc` が存在しないトラック）。
- **初期画面状態**: 左サイドバー「すべての曲」表示中。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のウィンドウおよび子ダイアログ（ガイドライン確認ダイアログ）に厳格限定する。Whisper モデルの実ダウンロードやネットワーク通信を伴う生成実行は本シナリオのスコープ外とする。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | 「すべての曲」で `.lrc` 未存在トラック `Sine 880Hz` を右クリック →「LRC を自動生成...」をクリックする（または再生／一時停止で `CurrentTrack` を設定し「表示(_V)」→「右側下部拡張タブ」→「LRC エディタ」を開く） | `LrcGeneratorView` が待機状態で開き、上部に著作権・利用ガイドライン警告カード（`CopyrightGuidelineAcceptBanner`）が表示され、生成実行系ボタンが未承諾ガード状態になっている | `ST-LYR-003_01_guideline_banner_visible.png` |
| 2 | バナー内の確認ボタン（`AutomationProperties.Name`: `著作権・利用ガイドラインを確認して利用する`）をクリックし、表示された確認ダイアログで一度「キャンセル」を選択する | ダイアログが閉じ、`CopyrightGuidelineAcceptBanner` が引き続き表示されたまま生成ガードが維持される | `ST-LYR-003_02_guideline_cancelled.png` |
| 3 | 再度確認ボタンをクリックし、ガイドライン確認ダイアログで承諾（同意）を確定する | `CopyrightGuidelineAcceptBanner` が非表示になり、LRC 自動生成の各操作（テキスト読込／音声文字起こしモード）が利用可能状態へ遷移する | `ST-LYR-003_03_guideline_accepted.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] 初回未承諾状態で `CopyrightGuidelineAcceptBanner` が表示され、承諾前に生成実行がブロックされること（`CN-LYR-011`, `CN-LYR-012`）。
- [ ] キャンセル操作で未承諾状態（ガード維持）が保たれ、承諾操作後にのみガードが解除されること。
- [ ] 実行中の NLog `ERROR` および XAML `BindingError` が 0 件であること。

### FAIL / BLOCKED 判定基準
- **FAIL**: 初回起動でバナーが表示されない／未承諾でも生成が走る、キャンセルしたのに承諾扱いになる、またはクラッシュ／`ERROR` / `BindingError` が発生した場合。
- **BLOCKED**: 環境がクリーン状態ではなく既にガイドライン承諾済み設定が残っていた場合（`Setup` のクリーン状態を再確認し `BLOCKED` として記録）。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- ガイドライン警告カードおよび確認ダイアログの文言視認性・折り返し（`category: "ui_ux"`）
- 確認ダイアログの既定フォーカスボタンが安全側（キャンセル）になっているかの確認（`category: "spec_question"`）
- 承諾後の UI 状態切替レスポンス（`category: "performance"`）
- `.lrc` 未存在曲（`02_Sine_880Hz.wav`）を使うことで状態 3（入力・待機状態）へ確実に遷移させる運用メモ（`category: "test_infra"`）
