# ST-SET-003: オーディオ出力モード／デバイス設定変更とデータ保存先移行ダイアログ

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-SET-003` |
| **対象領域 (`<AREA>`)** | `SET`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-PLY-007`, `CN-SET-003`, `CN-SET-005`, `CN-SET-008` |
| **優先度** | `P2` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 60 秒 |

---

## 1. 検証目的

- 設定ダイアログ（`SettingsDialog`）の「オーディオ」カテゴリで、出力デバイス一覧（`OutputDeviceComboBox`）・デバイス再検出（`RefreshOutputDevicesButton`）・出力モード（WaveOut / WASAPI 共有 等）・DSD 出力方式の選択肢が正常に表示・切替でき、フォールバック注意文言（`OutputDeviceFallbackNoticeTextBlock`）が確認できることを検証する（`CN-PLY-007`, `CN-SET-003`）。
- 「データ管理」カテゴリの「データ保存先設定」（`DataDirectoryPathTextBox`, `BrowseDataDirectoryButton`, `ResetDataDirectoryButton`）からテスト用一時フォルダを指定した際、「データ保存先の変更」ダイアログ（`DataMigrationDialog`）が表示され、移行オプション（「コピーして切り替え」「移動して切り替え」「移行せず切り替え」「キャンセル」）が安全に選択・キャンセルできることを検証する（`CN-SET-005`, `CN-SET-008`）。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` により `%APPDATA%\AudioEffector` 退避済み・クリーン状態で起動済みであること。
- **使用フィクスチャ**: データ保存先移行テスト用に `.agent_logs/system_tests/` 配下へ空の一時フォルダ（例: `.agent_logs/system_tests/tmp_migration_target/`）を用意する（ユーザーの個人フォルダや本番データフォルダを指定してはならない）。
- **初期画面状態**: メインウィンドウ表示中。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のメインウィンドウおよび子ダイアログ（`SettingsDialog`, `DataMigrationDialog`, フォルダ選択ダイアログ）に厳格限定する。`WASAPI 排他` モードはテスト環境デバイスによって非対応の場合があるため、非対応時の安全なフォールバック・エラー通知確認に留め無理な固定変更を避けること。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | 「設定」（`SettingsSidebarButton`）を開き、左カテゴリ一覧で「オーディオ」を選択する | `OutputDeviceComboBox`, `RefreshOutputDevicesButton`, 「出力モード」「DSD 出力方式」および `OutputDeviceFallbackNoticeTextBlock` が崩れなく表示される | `ST-SET-003_01_audio_settings.png` |
| 2 | `RefreshOutputDevicesButton` をクリックし、`OutputDeviceComboBox` および出力モードの選択切替（および元設定への復帰）を行う | デバイス一覧再取得およびモード切替がフリーズ・クラッシュなく完了する | `ST-SET-003_02_audio_mode_switched.png` |
| 3 | 左カテゴリ一覧で「データ管理」を選択し、「データ保存先フォルダ」の参照ボタン（`BrowseDataDirectoryButton`）からテスト用一時フォルダ（`.agent_logs/system_tests/tmp_migration_target/`）を選択する | 既存データが存在する場合は「データ保存先の変更」ダイアログ（`DataMigrationDialog`）が表示され、移行方式の選択肢（「コピーして切り替え」「移動して切り替え」「移行せず切り替え」「キャンセル」）が確認できる | `ST-SET-003_03_data_migration_dialog.png` |
| 4 | `DataMigrationDialog` でまず「キャンセル」をクリックして保存先パスが変わらないことを確認し、必要に応じて再度「移行せず切り替え」→「リセット」（`ResetDataDirectoryButton`）の復帰動作を確認して設定ダイアログを閉じる | キャンセル時は `DataDirectoryPathTextBox` が元のテスト用データパスのまま維持され、設定ダイアログを閉じた後もアプリが安定稼働する | `ST-SET-003_04_migration_cancelled_safe.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] 「オーディオ」カテゴリでデバイス再検出・出力デバイス／モード切替がクラッシュせず動作すること（`CN-PLY-007`, `CN-SET-003`）。
- [ ] 「データ管理」カテゴリで保存先変更時に `DataMigrationDialog` が表示され、キャンセル操作で既存パス・データが一切変更されないこと（`CN-SET-005`, `CN-SET-008`）。
- [ ] **許容ログ vs 想定外エラーの境界**:
  - **許容**: 環境非対応の出力モード（例: 排他モード非対応ドライバ）試行時のフォールバックに伴う NLog `WARN` 通知。
  - **想定外（FAIL）**: オーディオ設定変更や移行ダイアログ操作での未処理例外 `ERROR`、クラッシュ、または XAML `BindingError`（1 件でも FAIL）。

### FAIL / BLOCKED 判定基準
- **FAIL**: オーディオ設定画面が開かない／切替でクラッシュする、`DataMigrationDialog` でキャンセルしたのにパスが変わる／データが消える、または想定外の `ERROR` / `BindingError` が発生した場合。
- **BLOCKED**: 環境にオーディオ出力デバイスが 1 つも存在しない、またはフォルダ選択ダイアログ操作が環境要因で中断した場合。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- `DataMigrationDialog` の 3 つの移行方式（コピー／移動／移行せず）の説明文言の分かりやすさ（`category: "ui_ux"`）
- 変更先フォルダに既存データがある場合の警告メッセージ表示有無（`category: "spec_question"`）
- デバイス再検出（`RefreshOutputDevicesButton`）押下時の応答時間（`category: "performance"`）
- `system_test_env.ps1 -Action Setup` が設定するテスト用 `DataDirectoryPath` と `ResetDataDirectoryButton` の関係に関するメモ（`category: "test_infra"`）
