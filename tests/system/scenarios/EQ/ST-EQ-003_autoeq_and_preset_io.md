# ST-EQ-003: AutoEQ テキスト取込とプリセット JSON エクスポート／インポート

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-EQ-003` |
| **対象領域 (`<AREA>`)** | `EQ`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-EQ-010` |
| **優先度** | `P2` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 60 秒 |

---

## 1. 検証目的

- イコライザー画面（`EqualizerView`）の `AutoEQ` ボタンから「AutoEQ プロファイル取込」ダイアログ（`AutoEqImportDialog`）を開き、Equalizer APO 形式テキストを取り込んで新規プリセットとして適用・保存できることを検証する（`CN-EQ-010`）。
- `EXPORT` ボタンで現在のプリセットをテスト専用一時フォルダ（`.agent_logs/system_tests/` 配下）へ JSON エクスポートし、さらに `IMPORT` ボタンでその JSON ファイルを再インポートできることを検証する（`CN-EQ-010`）。
- 不正テキスト（空文字やパース不能文字列）を AutoEQ 入力欄へ入れた場合でもクラッシュせず安全にバリデーションされることを検証する。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` によりクリーン起動済みであること。
- **使用フィクスチャ**: サンプル AutoEQ テキスト（例: `Preamp: -2.0 dB` + `Filter 1: ON PK Fc 64 Hz Gain 3.0 dB Q 1.41` + `Filter 2: ON PK Fc 1000 Hz Gain -1.5 dB Q 1.41`）。エクスポート先パスは `.agent_logs/system_tests/` 配下の一時ディレクトリのみ使用する。
- **初期画面状態**: 左サイドバー「イコライザー」（`EqualizerView`）表示中。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のウィンドウおよび子ダイアログ（`AutoEqImportDialog`、ファイル保存／開くダイアログ）に厳格限定する。ユーザーの個人フォルダへファイルを書き出してはならない。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | `EqualizerView` の `AutoEQ` ボタンをクリックする | 「AutoEQ プロファイル取込」ダイアログ（`AutoEqImportDialog`）が開き、`PresetNameTextBox`・テキスト入力欄・`ImportApplyButton` が表示される | `ST-EQ-003_01_autoeq_dialog_open.png` |
| 2 | まず不正テキスト（例: `INVALID_AUTOEQ_DATA`）を入力して取込バリデーション動作を確認し、続けて有効な AutoEQ テキストとプリセット名 `ST_AutoEQ_Test` を入力して `ImportApplyButton` をクリックする | 不正テキスト時はクラッシュせずエラー／無効状態となり、有効テキスト確定後は `ST_AutoEQ_Test` が作成・適用され 10 バンドスライダーが更新される | `ST-EQ-003_02_autoeq_imported.png` |
| 3 | `EqualizerView` の `EXPORT` ボタンをクリックし、`.agent_logs/system_tests/` 配下の一時パス（例: `st_eq_export.json`）へ書き出す | エクスポートが完了し、有効な JSON ファイルが生成される | `ST-EQ-003_03_preset_exported.png` |
| 4 | `ST_AutoEQ_Test` を一度削除した後、`IMPORT` ボタンから手順 3 で書き出した JSON ファイルを選択して取り込む | プリセット一覧へ `ST_AutoEQ_Test` が復元され、スライダー値が一致する | `ST-EQ-003_04_preset_reimported.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] AutoEQ テキストのバリデーション（不正入力時の安全拒否）および有効テキストからのプリセット生成・適用が正常動作すること（`CN-EQ-010`）。
- [ ] JSON プリセットのエクスポートおよび再インポートでゲイン・プリセット名が欠損なく往復復元されること（`CN-EQ-010`）。
- [ ] **許容ログ vs 想定外エラーの境界**:
  - **許容**: 不正 AutoEQ テキスト入力時の入力バリデーション `WARN` / インラインエラーメッセージ。
  - **想定外（FAIL）**: パース例外によるクラッシュ、JSON 書出／読込失敗に伴う未処理 `ERROR`、または XAML `BindingError`（1 件でも FAIL）。

### FAIL / BLOCKED 判定基準
- **FAIL**: 不正入力でアプリが落ちる、有効 AutoEQ が取り込めない、エクスポート JSON が空／壊れている、再インポートで値が戻らない、または `BindingError` が発生した場合。
- **BLOCKED**: 環境要因によりファイルダイアログ操作を完遂できない場合。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- AutoEQ 取込ダイアログの変換プレビュー・エラーメッセージの分かりやすさ（`category: "ui_ux"`）
- ParametricEQ 形式と GraphicEQ 形式の双方に対する変換精度（`category: "spec_question"`）
- エクスポート／インポート完了時のトースト・ダイアログ応答速度（`category: "performance"`）
- エクスポートした一時 JSON ファイルのテスト終了時クリーンアップ手順メモ（`category: "test_infra"`）
