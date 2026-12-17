# ST-DEV-001: 機器転送画面の未接続時安全表示（※実機器接続時は `ST-DEV-002` として任意拡張）

| 項目 | 内容 |
| :--- | :--- |
| **シナリオ ID** | `ST-DEV-001` |
| **対象領域 (`<AREA>`)** | `DEV`（[設計/原典/index.md](../../../../設計/原典/index.md) の領域コード） |
| **関連原典 ID** | `CN-DEV-001`, `CN-DEV-004`, `CN-DEV-010` |
| **優先度** | `P2` |
| **ステータス** | `Active` |
| **想定所要時間** | 約 45 秒 |

---

## 1. 検証目的

- 外部オーディオ機器（USB マスストレージ / MTP / WALKMAN 等）が接続されていない通常環境において、左サイドバーの「機器転送」項目が自動非表示（`IsDeviceConnected == false`）または安全状態になっていることを検証する（`CN-DEV-001`）。
- タイトルバー「ツール(_T)」→「機器転送画面へ移動」（`ToolsDeviceSyncMenuItem`）から機器転送画面（`DeviceSyncView`）へ直接遷移した場合でも、未接続時の安全ガイダンス（「接続された機器が見つかりません」「USB ケーブルで機器を接続し、再検出ボタンを押してください。」）が表示され、転送実行ボタン（`TransferSelectedButton`）が無効ガードされて誤転送や例外が発生しないことを検証する（`CN-DEV-004`, `CN-DEV-010`）。
- 環境依存（実 USB/MTP 機器が接続されている環境 vs 未接続環境）の確認条件を明記し、機器接続有無による誤 `FAIL` を防止する。

---

## 2. 前提条件・テストデータ

- **環境状態**: `tools/system_test_env.ps1 -Action Setup` によりクリーン起動済みであること。
- **使用フィクスチャ**: なし（またはスキャン済みでも可）。
- **機器接続状態の事前判定（環境依存ガード）**:
  - **未接続環境（標準）**: 外部転送対象デバイス（登録済み USB/MTP 機器）が PC に接続されていない状態。本シナリオの全手順を実行する。
  - **実機器接続環境**: 既に転送対象デバイスが認識されておりサイドバー「機器転送」が表示されている場合は、実機器への意図しない書き込みを防止するため転送実行は絶対に行わず、本シナリオは `SKIP`（または未接続検証不可として `BLOCKED`）と記録し、実機器接続時検証は別途 `ST-DEV-002` として実施する。
- **初期画面状態**: メインウィンドウ表示中。

---

## 3. 操作手順とエビデンス撮影ポイント

> [!IMPORTANT]
> 操作対象は `Audio Effector` のメインウィンドウおよび子ダイアログ（`DeviceManagerDialog`）に厳格限定する。実 USB/MTP 機器が接続されている場合は、いかなる場合も `TRANSFER SELECTED`（転送実行）をクリックしてはならない。`Snapshot`（UI ツリー取得）で要素を確認したうえで操作すること。

| 手順 | 操作内容（Windows-MCP） | 確認・期待する UI 変化 | エビデンス PNG ファイル名（任意） |
| :---: | :--- | :--- | :--- |
| 1 | 左サイドバー（`SidebarControl`）を展開し、「機器転送」メニュー項目の表示状態を確認する | 機器未接続時は左サイドバーに「機器転送」項目が表示されていない（`Collapsed`）。※表示されている場合は実機器接続環境のため以降の手順を中止し `SKIP` / 備考記録する | `ST-DEV-001_01_sidebar_hidden_when_disconnected.png` |
| 2 | タイトルバー「ツール(_T)」→「機器転送画面へ移動」（`ToolsDeviceSyncMenuItem`）をクリックする | 機器転送画面（`DeviceSyncView`）が開き、「接続された機器が見つかりません」「USB ケーブルで機器を接続し、再検出ボタンを押してください。」の空状態ガイダンスが表示される | `ST-DEV-001_02_device_sync_disconnected_view.png` |
| 3 | 「↻ 機器を再検出」ボタンをクリックし、下部 `TransferSelectedButton`（`TRANSFER SELECTED`）および `TransferDisabledHintTextBlock` の状態を確認する | 再検出がクラッシュせず完了し、未接続のまま `TransferSelectedButton` が無効状態（クリック不可）で安全にガードされている | `ST-DEV-001_03_refresh_and_transfer_disabled.png` |
| 4 | 画面上部の「⚙ Manage」ボタンをクリックして機器管理ダイアログ（`DeviceManagerDialog`）を開閉する | `DeviceManagerDialog` がクラッシュ・レイアウト崩れなく開閉でき、元の画面へ復帰できる | `ST-DEV-001_04_device_manager_dialog.png` |

---

## 4. 合否判定基準

### PASS 条件（すべて満たすこと）
- [ ] 機器未接続時に左サイドバー「機器転送」が非表示であること（`CN-DEV-001`）。
- [ ] 「ツール(_T)」→「機器転送画面へ移動」から開いた `DeviceSyncView` で未接続ガイダンスが表示され、再検出・`DeviceManagerDialog` 開閉でクラッシュしないこと（`CN-DEV-004`）。
- [ ] 機器未接続時に `TransferSelectedButton` が無効化され、誤って転送処理が起動しないこと（`CN-DEV-010`）。
- [ ] 実行中の NLog `ERROR` および XAML `BindingError` が 0 件であること（未接続検出に伴う `INFO` / `WARN` は許容）。

### FAIL / BLOCKED / SKIP 判定基準
- **FAIL**: 未接続なのに転送ボタンが有効でクリックすると例外が発生する、`DeviceSyncView` や `DeviceManagerDialog` でクラッシュする、または想定外の `ERROR` / `BindingError` が発生した場合。
- **SKIP / BLOCKED**: テスト実行 PC に転送対象の実 USB/MTP 機器が常時接続されており未接続状態を再現できない場合（誤 `FAIL` とせず `SKIP` または `BLOCKED` として備考に環境状況を記録）。

---

## 5. 備考・気づき記録ガイド（Observations / Notes）

合否が `PASS` であっても、実行中に以下のような観察事項があれば必ず `results.json` の `observations` / `notes` へ記録すること：
- 未接続ガイダンスと `TransferDisabledHintTextBlock` の視認性・日本語文言の統一感（英語ラベル `CONNECTED DEVICE:` / `TRANSFER SELECTED` との混在含む）（`category: "ui_ux"`）
- 「↻ 機器を再検出」押下時の探索レスポンス体感（`category: "performance"`）
- サイドバー非表示時に「ツール」メニューからは遷移可能である仕様の妥当性確認（`category: "spec_question"`）
- 将来的な実機器接続シナリオ `ST-DEV-002` 追加時の前提環境メモ（`category: "test_infra"`）
