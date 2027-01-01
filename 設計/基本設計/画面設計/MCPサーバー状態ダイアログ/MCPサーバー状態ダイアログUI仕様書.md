# MCPサーバー状態ダイアログ UI仕様書

- **対応する原典（Canon）**: [プロジェクト憲法](../../../原典/共通/00_プロジェクト憲法.md) / [MCPサーバー連携 原典](../../../原典/機能要件/11_MCPサーバー連携.md)
- **実装ファイル**: `McpServerStatusDialog.xaml` / `McpServerStatusDialog.xaml.cs` / `MainViewModel.cs`

## 1. 概要

MCP サーバー（Named Pipe IPC）の稼働状態・IPC パイプ名・既定起動モード・データ保存先パスをテーマ準拠で表示し、パイプ名およびデータ保存先のクリップボードコピー・最新状態の再取得を提供する共通モーダルダイアログです。
タイトルバーの「ツール → MCP サーバー状態表示...」および下部ステータスバーの MCP 状態項目の 2 入口から `MainViewModel.ShowMcpServerStatus` を経由して呼び出されます。

## 2. 画面イメージ（ASCII モックアップ）

```text
+----------------------------------------------------------------------+
| MCP サーバー状態                                               [ ✕ ] |
+======================================================================+  <- 3px アクセントバー (稼働: Cyan / 停止: Amber)
|                                                                      |
|  MCP サーバー状態                    [ ● 稼働中（Named Pipe IPC...）] |
|  Named Pipe IPC 連携の稼働状態と関連設定を確認できます               |
|                                                                      |
|  +-- 接続状態 ----------------------------------------------------+  |
|  | 稼働ステータス  稼働中（Named Pipe IPC 待受中）                |  |
|  | IPC パイプ名    +-----------------------------+ +------------+ |  |
|  |                 | AudioEffector.McpIpc.12345  | |   コピー   | |  |
|  |                 +-----------------------------+ +------------+ |  |
|  +----------------------------------------------------------------+  |
|                                                                      |
|  +-- 連携設定サマリ ----------------------------------------------+  |
|  | 既定起動モード  ミニプレイヤー                                 |  |
|  | データ保存先    +-----------------------------+ +------------+ |  |
|  |                 | C:\Users\...\AudioEffector  | |   コピー   | |  |  <- ReadOnly / Consolas / ToolTip
|  |                 +-----------------------------+ +------------+ |  |
|  +----------------------------------------------------------------+  |
|                                                                      |
|  最新の状態に更新しました                                            |  <- 常時 1 行高確保 (初期 Hidden)
|  [ 最新の状態に更新 ]                                    [ 閉じる ]  |
+----------------------------------------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: 独立モーダルダイアログ（幅 `600px`, `MinWidth="520"`, `MaxWidth="680"`, `SizeToContent="Height"`, `ResizeMode="NoResize"`, `WindowStartupLocation="CenterOwner"`, `ShowInTaskbar="False"`, `UseLayoutRounding="True"`）。
- **レイアウト構造（外側 2 行 `Grid`：`3px` 上部アクセントバー＋`Auto` 本体エリア `Margin="20,16,20,18"`）**:
  - **Row 0（上部アクセントバー）**: 高さ `3px` の全幅 `Border`（`AccentTopBar`）。
  - **Row 1（本体 4 行 `Grid`：すべて `Auto`）**:
    1. ヘッダー（2 列 `Grid`: `*` タイトル・説明文／`Auto` 稼働ステータスバッジ `StatusBadgeBorder`〔丸インジケータ `8×8px`＋ラベル〕）。
    2. 接続状態カード（`DialogSectionCardStyle`、ラベル列 `116px`・値列 `*` の 2 行：稼働ステータス、IPC パイプ名読み取り専用 `TextBox`＋`CopyPipeNameButton`）。
    3. 連携設定サマリカード（`DialogSectionCardStyle`、ラベル列 `116px`・値列 `*` の 2 行：既定起動モード、データ保存先読み取り専用 `TextBox`〔`MaxHeight="68"`, 縦スクロール対応, 折り返し有効, 全文 `ToolTip`〕＋`CopyDataDirectoryButton`）。
    4. フィードバック＆アクション列（上段 `ActionFeedbackTextBlock`〔初期 `Visibility="Hidden"`・`MinHeight="18"`・単一行省略表示で常時 1 行分の高さを確保〕、下段左寄せに `RefreshStatusButton`、右寄せに `CloseButton`）。

## 4. 適用するデザインシステム要素

- **サーフェス区分**: 不透明維持サーフェス（ウィンドウ本体・各セクションカード・入力欄・ボタンすべて不透明維持）。OS 標準タイトルバーは `WindowThemeHelper.EnableTitleBarTheme(this)` で現在の UI テーマ（Dark / Light / System）へ即時追従する。
- **主要カラートークン**:
  - `WindowBackgroundBrush`（ダイアログ背景）
  - `NeonCyanBrush`（稼働中時の上部アクセントバー・ステータスバッジ枠線／ドット／文字色、成功フィードバック文字色、プライマリボタン背景）
  - `TextForegroundBrush`（見出し・プロパティ値）、`SecondaryTextForegroundBrush`（説明文・プロパティラベル）
  - `PanelBackgroundBrush` / `ControlBackgroundBrush` / `BorderBrush` / `InverseTextForegroundBrush`（共通カード・入力欄・ボタン経由）
  - **補足（コードビハインド固定ブラシ）**: 停止中時の上部アクセントバー・ステータスバッジ強調色（警告系）およびコピー失敗時のエラーフィードバック文字色にはコードビハインド定義の固定色ブラシを使用する。
- **共通コントロールスタイル**:
  - `DialogSectionCardStyle`（各情報セクションカード）
  - `DialogSectionHeaderTextStyle`（セクション見出し）
  - `DialogPropertyLabelTextStyle` / `DialogPropertyValueTextStyle`（項目ラベル・値）
  - `StatusBadgeBorderStyle`（ヘッダー右上の稼働ステータスバッジ）
  - `StandardTextBoxStyle`（IPC パイプ名・データ保存先の読み取り専用 `TextBox`、`FontFamily="Consolas"`）
  - `SecondaryButtonStyle`（`CopyPipeNameButton` / `CopyDataDirectoryButton` / `RefreshStatusButton`）
  - `PrimaryButtonStyle`（`CloseButton`）
  - `HelpInfoButtonStyle`（ヘッダー内 `McpServerStatusHelpButton`、`Icons.xaml` の `IconHelp` を参照）

## 5. 構成要素と状態表現

- **稼働ステータス表示**:
  - **稼働中（`IsRunning == true`）**: `稼働中（Named Pipe IPC 待受中）` を表示し、上部バー・バッジ枠線・ドット・文字色に `NeonCyanBrush` を適用する。
  - **停止中（`IsRunning == false`）**: `停止中` を表示し、上部バー・バッジ枠線・ドット・文字色に停止状態用の警告系固定ブラシを適用する。
- **IPC パイプ名とコピーボタン**:
  - パイプ名が非空の場合はパイプ名を表示して `CopyPipeNameButton` を有効化する。
  - 未設定／空白の場合は `未接続` を表示し、`CopyPipeNameButton` を無効化して未接続理由の `ToolTip` を表示する。
- **連携設定サマリ**:
  - 既定起動モードは `McpLaunchMode.Normal` → `通常ウィンドウ`、`McpLaunchMode.MiniPlayer` → `ミニプレイヤー` として表示する。
  - データ保存先パスが非空の場合はパスを表示し、`ToolTip` に全文を設定して `CopyDataDirectoryButton` を有効化する。未設定／空白の場合は `-` を表示して `ToolTip` を未設定とし、`CopyDataDirectoryButton` を無効化して未設定理由の `ToolTip` を表示する。
- **操作フィードバック（`ActionFeedbackTextBlock`）**: 初期状態は `Hidden`（`MinHeight="18"`、`TextWrapping="NoWrap"`、`TextTrimming="CharacterEllipsis"` により常時 1 行分の高さを確保し、通知表示・切替時に「閉じる」ボタンの Y 座標が変動しないようにする）。コピーや状態更新時に `Visible` 化し、成功時は `NeonCyanBrush`、失敗時はエラー用固定ブラシで表示する。コピー結果のみ `IToastService` へも通知する。

## 6. インタラクション

- **初期フォーカス**: `Loaded` 時に `CloseButton` へフォーカスする。
- **IPC パイプ名コピー（`CopyPipeNameButton`）**: 現在の IPC パイプ名をクリップボードへコピーし、成功／失敗のインラインフィードバックおよびトースト通知を表示する。
- **データ保存先コピー（`CopyDataDirectoryButton`）**: 現在のデータ保存先パスをクリップボードへコピーし、成功／失敗のインラインフィードバックおよびトースト通知を表示する。
- **最新の状態に更新（`RefreshStatusButton`）**: 呼び出し元から注入された `refreshSnapshotProvider`（`MainViewModel.BuildMcpServerStatusSnapshot`）を再実行して全表示項目・アクセント色・コピーボタン活性状態を即時更新し、インラインフィードバックを表示する。
- **閉じる（`CloseButton`）**: クリック、`Enter`（`IsDefault="True"`）、`Esc`（`IsCancel="True"`）、またはタイトルバーの閉じるボタンでダイアログを閉じる。
- **ヘルプ表示（`McpServerStatusHelpButton`）**: 稼働ステータスの意味、Named Pipe IPC 連携と直接ストア連携の違い、`PipeNameTextBox` / `DataDirectoryTextBox` の確認用途をモードレス表示する。
