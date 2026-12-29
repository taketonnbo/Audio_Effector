# システムテスト実行レポート (`<RunId>`)

> 本テンプレートは `tools/generate_system_test_report.py` により `.agent_logs/system_tests/<RunId>/results.json` から自動生成される `report.md` の標準フォーマットを定義します。

---

## 1. 実行サマリ

| 項目 | 値 |
| :--- | :--- |
| **Run ID** | `<run_id>` |
| **実行日時** | `<executed_at>` |
| **ブランチ / コミット** | `<branch>` (`<commit_sha>`) |
| **ビルド構成** | `<build_configuration>` |
| **OS / 音声出力デバイス** | `<os_version>` / `<audio_device>` |
| **ディスプレイ / DPI** | `<display.name>` (`<display.resolution>`, DPI `<display.dpi_scale>x`) |

### 合否集計

| 総数 | PASS | FAIL | BLOCKED | SKIP | 通過率 | 気づき・備考件数 |
| :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| `<total>` | `<pass>` | `<fail>` | `<blocked>` | `<skip>` | `<pass_rate>%` | `<observation_count>` |

---

## 2. 領域別・原典 ID カバレッジ

> 実行された `results.json` 内の領域コード（`<AREA>`）のみを動的に集計する（特定領域数に固定しない）。

| 領域 (`<AREA>`) | 総数 | PASS | FAIL | BLOCKED | SKIP | 検証済み原典 ID |
| :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| `<AREA>` | `N` | `N` | `N` | `N` | `N` | `CN-<AREA>-001`, ... |

---

## 3. シナリオ別結果一覧

| シナリオ ID | 領域 | タイトル | 関連原典 ID | 結果 | 所要時間 (s) | 異常ログ件数 | エビデンス | 備考抜粋 |
| :--- | :---: | :--- | :--- | :---: | :---: | :---: | :--- | :--- |
| `ST-<AREA>-001` | `<AREA>` | `<title>` | `CN-<AREA>-001` | `PASS` | `12.4` | `0` | [PNG](evidence/ST-AREA-001_01.png) | `<notes / observation summary>` |

### FAIL / BLOCKED 詳細（該当がある場合のみ出力）

- **`ST-<AREA>-NNN` (`FAIL`)**: `<failure_reason>`

---

## 4. 気づいた点・備考（Observations / Notes）横断集計一覧

> `PASS` したシナリオで観察された違和感・仕様確認事項・改善提案も含めてすべて集約表示する。

| # | 発生元 | 種別 (`category`) | 重要度 (`severity`) | 要約 (`summary`) | 詳細 (`detail`) | 推奨アクション | エビデンス |
| :---: | :--- | :---: | :---: | :--- | :--- | :---: | :--- |
| 1 | `ST-<AREA>-001` (`PASS`) | `ui_ux` | `low` | `<summary>` | `<detail>` | `ux_improvement` | [PNG](evidence/...) |
| 2 | `(実行全体)` | `spec_question` | `medium` | `<summary>` | `<detail>` | `spec_check` | - |

---

## 5. 異常ログサマリ

| ログ種別 | 件数 | 詳細ファイル |
| :--- | :---: | :--- |
| NLog `ERROR` | `<nlog_error_count>` | [errors_summary.txt](logs/errors_summary.txt) |
| NLog `WARN` | `<nlog_warn_count>` | [errors_summary.txt](logs/errors_summary.txt) |
| XAML `BindingError` | `<binding_error_count>` | [errors_summary.txt](logs/errors_summary.txt) |
