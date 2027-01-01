# 機器転送 UI仕様書

- **対応する原典（Canon）**: [機器転送・同期 原典](../../../原典/機能要件/06_機器転送・同期.md)
- **実装ファイル**: `DeviceSyncView.xaml` / `DeviceSyncView.xaml.cs` / `DeviceBrowserViewModel.cs` / `TransferConfirmationDialog.xaml` / `TransferConfirmationDialog.xaml.cs` / `TransferResultDialog.xaml` / `TransferResultDialog.xaml.cs`

## 1. 概要

接続中の USB リムーバブルドライブまたは MTP デバイスのフォルダ階層を閲覧し、PC ライブラリ内のアルバム（`Album`）および楽曲（`Track`）を選択して接続機器（`Device`）へ転送するメインワークスペース画面です。
`DataContext` には `MainViewModel.DeviceBrowser`（`DeviceBrowserViewModel`）を使用します。転送前確認用の `TransferConfirmationDialog` および結果サマリ用の `TransferResultDialog` の UI 構成も本仕様書へ統合記載します。

## 2. 画面イメージ（ASCII モックアップ）

```text
【通常状態（機器接続時）】
+------------------------------------------------------------------------------------------------------------+
| CONNECTED DEVICE:                                                                                          |
| [ WALKMAN NW-A100 (E:\)                                  ▼ ] [ ↻ 機器を再検出 ] [ ⚙ Manage ]               |
| [USB]  [==========================------------------]                         空き 24.5 GB / 64.0 GB       |
| [ .. ] E:\Music\                                                                     [ ☆ 既定 ] [ ↻ ]     |
| +--------------------------------------------------------------------------------------------------------+ |
| | 📁 Hi-Res                                                                                              | |
| | 📁 Pop & Rock                                                                                          | |
| | 📄 sample.flac                                                                                         | |
| +--------------------------------------------------------------------------------------------------------+ |
|=========================================== GridSplitter (5px) =============================================|
| SELECT ALBUMS / TRACKS TO TRANSFER:                               選択中: 3 アルバム, 38 曲 (2.1 GB)       |
| +--------------------------------------------------------------------------------------------------------+ |
| | [>] [✓] [Art 40] Random Access Memories / Daft Punk                                                    | |
| | [v] [✓] [Art 40] Hurry Up, We're Dreaming / M83                                                        | |
| |         [✓] 01. Intro                                                                                  | |
| |         [ ] 02. Midnight City  (既転送曲は無効化・半透明)                                               | |
| +--------------------------------------------------------------------------------------------------------+ |
| (無効理由ヒント: 未接続・対象未選択時のみ表示)                                                              |
| [                                         TRANSFER SELECTED                                              ] |
+------------------------------------------------------------------------------------------------------------+

【転送実行中（下部パネル展開）】
+------------------------------------------------------------------------------------------------------------+
| 転送中  Midnight City.flac                                                                 14 / 38 (42%)   |
| [====================================--------------------------------------]             [ ✕ 転送を中止 ]  |
+------------------------------------------------------------------------------------------------------------+
| [                                          TRANSFERRING...                                               ] |
+------------------------------------------------------------------------------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: 中央ワークスペース（`CurrentViewType = DeviceSync`）。ルート `Grid`（`Margin="20"`）の 4 行構成（`1* / Auto / 1* / Auto`）。
- **行レイアウト構成**:
  - **Row 0（機器側エクスプローラー：`1*`）**:
    - 機器選択行：`CONNECTED DEVICE:` ラベル、接続機器 `ComboBox`（`*`, `Height="30"`）、`↻ 機器を再検出` ボタン、`⚙ Manage` ボタン（各 `Height="30"`）。機器接続時のみ下段に詳細情報行（接続種別バッジ `USB` / `MTP`・使用率 `ProgressBar` `Height="8"`・容量テキスト `StorageSummaryText`）を表示。
    - ナビゲーションバー（機器接続時のみ）：`..` ボタン（`30×25px`）、現在パス（`CurrentDevicePath`）、既定転送先トグルボタン（`☆ 既定` / `★ 既定`, `Height="25"`）、`↻` 再読込ボタン（`30×25px`）、およびフォールバック案内テキスト（`DefaultFolderStatusMessage`）。
    - コンテンツ領域（`*`）：機器接続時はフォルダ／ファイル一覧 `ListBox`（`DeviceDirectories`）、機器未接続時はエンプティ状態カード（案内メッセージ＋`↻ 機器を再検出` ボタン）を排他表示。
  - **Row 1（分割スプリッター：`Auto`）**: 高さ `5px` の水平 `GridSplitter` で上下ペインの比率をドラッグ調整可能。
  - **Row 2（PC 側アルバム／楽曲選択：`1*`）**: ヘッダー行（左: `SELECT ALBUMS / TRACKS TO TRANSFER:`、右: 選択サマリ `SelectedSizeSummaryText`）と、アルバム単位の `Expander` を格納する `ListBox`（`Albums`）。各 `Expander` ヘッダー（幅 `250px`）にアルバム `CheckBox`・`40×40px` アルバムアート・アルバム名（`14pt`）／アーティスト名（`11pt`）を配置し、展開部に配下楽曲の `CheckBox` と曲名（`12pt`）を表示する。
  - **Row 3（転送進捗・実行エリア：`Auto`）**: 転送中のみ表示する詳細進捗パネル（`TransferProgressPanel`：フェーズ・処理中ファイル名・件数／割合・`ProgressBar` `Height="10"`・`✕ 転送を中止` ボタン）、無効理由インラインヒント（`TransferDisabledHintTextBlock`）、および全幅の転送実行ボタン（`TransferSelectedButton`, `Height="50"`）。
- **画面専用モーダルダイアログ**:
  - **`TransferConfirmationDialog`**: 固定幅 `520px`・高さ自動（`SizeToContent="Height"`, `CenterOwner`）。ヘッダー、容量不足警告セクション（`DangerBrush` 枠・選択曲数／必要容量／空き容量／不足容量の表・概算注記）、形式変換確認セクション（変換内訳一覧）、右下アクションボタン（実行・`キャンセル`）。
  - **`TransferResultDialog`**: 固定幅 `560px`・高さ自動（`CenterOwner`）。ヘッダー、3 列件数サマリカード（成功／スキップ／失敗）、致命的エラー枠、失敗楽曲一覧 `ListBox`（`MaxHeight="220"`）、右下 `閉じる` ボタン。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **透過対象サーフェス**: 機器未接続エンプティ状態カードおよび転送中詳細進捗パネル（`TransferProgressPanel`）に `SurfaceCardBorderStyle` を適用。
  - **不透明維持サーフェス**: 接続機器 `ComboBox`、フォルダ一覧 `ListBox`（`ControlBackgroundBrush` / `BorderBrush`）、各操作ボタン、および専用モーダル 2 種（`WindowBackgroundBrush` / `ControlBackgroundBrush` / `BorderBrush`）は不透明維持。
- **主要カラートークン**:
  - `NeonCyanBrush`（接続種別バッジ文字・空き容量／転送進捗バー・既定フォルダ登録中アイコン・転送フェーズテキスト・モーダル見出し）
  - `TextForegroundBrush`（主要テキスト・ファイル／アルバム名）、`SecondaryTextForegroundBrush`（パス・容量・曲名・件数）、`MutedTextForegroundBrush`（セクション見出し・アーティスト名・無効理由ヒント）
  - `HiResBadgeBrush`（フォルダアイコン `📁`）、`DangerBrush`（空き容量不足時の選択サマリ強調・警告枠・失敗件数）
  - `ControlBackgroundBrush` / `ControlBackgroundHighlightBrush` / `BorderBrush`（入力・リスト・スプリッター・進捗トラック）
- **共通コントロールスタイル**: `SurfaceCardBorderStyle`, `NeonComboBoxStyle`, `PrimaryButtonStyle`（`TRANSFER SELECTED`・モーダル主ボタン）, `SecondaryButtonStyle`（再検出・Manage・ナビゲーション・中止・キャンセル）, `StatusBadgeBorderStyle`（接続種別バッジ）, `StandardListBoxItemStyle`（機器ディレクトリ一覧行）, `HelpInfoButtonStyle`（`DeviceExplorerHelpButton` / `DeviceTransferHelpButton`、`Icons.xaml` の `IconHelp` を参照）。

## 5. 構成要素と状態表現

- **機器未接続状態（`HasConnectedDevices == false`）**: 詳細情報行・ナビゲーションバー・フォルダ一覧を `Collapsed` とし、未接続案内カードを表示する。
- **既定転送先トグル**: `IsCurrentFolderDefault == false` では `☆ 既定`（`TextForegroundBrush`）、`true` では `★ 既定`（`NeonCyanBrush` / `SemiBold`）へ切り替わる。
- **容量不足警告**: `IsInsufficientSpace == true` のとき、選択サマリテキストを `DangerBrush`・`Bold` へ切り替える。
- **既転送アルバム／楽曲の無効化**: `IsOnDevice == true` のアルバムおよび楽曲は `CheckBox` を無効化・未選択固定・`Opacity="0.5"` とし、タイトル表示も `Opacity="0.5"` でグレーアウトする。
- **転送中ロックと状態遷移（`IsTransferring == true`）**: 上部機器選択・ナビゲーション・フォルダ一覧・PC 側選択リストを非活性化し、進捗パネルを表示して実行ボタン文言を `TRANSFER SELECTED` から `TRANSFERRING...` へ切り替える。中止要求中（`IsCancelling == true`）は中止ボタン文言を `中止中...` へ変更する。
- **転送ボタン無効状態**: 実行不可時は `TransferSelectedButton` を無効化し（ツールチップ `TransferDisabledToolTip` 付き）、直上に `TransferDisabledHintTextBlock` をインライン表示する。

## 6. インタラクション

- **操作トリガー**:
  - 画面遷移時（`ViewType.DeviceSync`）に機器再検出を自動実行し、下部スペクトラムアナライザを格納する。
  - フォルダ一覧行の左ダブルクリックで `NavigateDirectoryCommand` を実行して下位階層へ移動し、`..`（`NavigateUpCommand`）・`↻`（`RefreshDirectoryCommand`）・`☆/★ 既定`（`ToggleDefaultFolderCommand`）でフォルダ操作を行う。
  - `↻ 機器を再検出` で `RefreshDrivesCommand`、`⚙ Manage` で `ShowDeviceManagerCommand`（`DeviceManagerDialog` 起動）を実行する。手動画面リフレッシュ（`F5` 等）が機器転送画面表示中に実行された場合は、`RefreshDrivesAsync` により接続機器検出をバックグラウンド非同期で実行して一覧へ反映する（転送実行中は抑止）。
  - `TRANSFER SELECTED` クリックで `TransferSelectedCommand` を実行し、必要時のみ `TransferConfirmationDialog` を表示後、`SelectedDevice.RootPath` を `DeviceRootPath` として転送リクエストへ渡して転送を開始する（FileSystem / MTP 双方でルート境界外・パストラバーサルを拒否）。転送完了時は完全成功なら非ブロッキング成功トースト、失敗・スキップ・中断ありなら `TransferResultDialog` を表示する（`TransferResultDialog` の失敗理由・致命的中断文言および接続・フォルダ読込・転送エラーダイアログ本文には、`DeviceTransferErrorMessageResolver` による日本語メッセージのみを表示し、元例外詳細は NLog および折りたたみ詳細エリアへ格納する）。
  - 転送中の `✕ 転送を中止` クリックで `CancelTransferCommand` を実行する。
  - モードレスヘルプボタンとして、機器一覧見出し横の `DeviceExplorerHelpButton`（未接続時の確認ポイント・既定転送先記憶・階層探索）、および転送ボタン上部の `DeviceTransferHelpButton`（空き容量チェック・重複スキップ・中断時一時ファイル削除）を配置する。
