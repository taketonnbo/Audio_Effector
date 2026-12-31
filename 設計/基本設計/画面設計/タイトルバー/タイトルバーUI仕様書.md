# タイトルバー UI仕様書

- **対応する原典（Canon）**: [プロジェクト憲法](../../../原典/共通/00_プロジェクト憲法.md) / [設定・カスタマイズ 原典](../../../原典/機能要件/10_設定・カスタマイズ.md)
- **実装ファイル**: `TitleBarView.xaml` / `TitleBarView.xaml.cs` / `CommandPaletteOverlayView.xaml` / `CommandPaletteOverlayView.xaml.cs` / `CommandPaletteViewModel.cs` / `TitleBarResources.xaml`

## 1. 概要

メインウィンドウ最上端に常駐する IDE 風カスタムタイトルバー（`TitleBarView`）および、中央の検索トリガーから起動するウィンドウ内グローバル検索・コマンドパレットオーバーレイ（`CommandPaletteOverlayView`）の UI 仕様を定義します。
`DataContext` には親 `MainWindow` の `MainViewModel`（コマンドパレットは `MainViewModel.CommandPalette`）を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
+------------------------------------------------------------------------------------------------------------------------+
| [♪] ファイル 編集 再生 表示 ウィンドウ ツール ヘルプ [📌] [ 🔍 AudioEffector を検索... Ctrl+K ] [● EQ ON] [↻] | [◧][⬓][◨][☰] [_][口][X] |
+------------------------------------------------------------------------------------------------------------------------+
  ^ 左ゾーン (Auto)                             ^ 中央ゾーン (*)                       ^ 右ゾーン (Auto)
    アプリアイコン(18x18)+メニューバー+ピン表示   コマンドセンタートリガー(140-360px)   EQチップ+更新+レイアウトトグル4種+ウィンドウ操作(46x36px)
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow` ルート `Grid` の `Row 0`（高さ `36px`、`WindowChrome.CaptionHeight="36"`, `ResizeBorderThickness="6"`、下部 `1px` 境界線）。
- **3 ゾーン構成（`Auto` / `*` / `Auto`）**:
  - **左ゾーン（`Column 0`, `Auto`）**: 左余白 `10px` に `18×18px` アプリアイコン（`IsHitTestVisible="False"`）、右隣に上部メニューバー `HeaderMenuBar`（7 トップレベルメニュー）および `IsAlwaysOnTop == true` 時のみ表示される最前面ピン解除ボタン（`AlwaysOnTopPinIndicator`, `24×24px`）。
  - **中央ゾーン（`Column 1`, `*`）**: 左右マージン `8px` の `CommandCenterHost` 中央に検索トリガーボタン `CommandCenterTriggerButton`（高さ `24px`、幅 `140〜360px` のレスポンシブ伸縮、内側パディング `8,0`）を配置。周囲の空き領域はウィンドウドラッグ領域として維持する。
  - **右ゾーン（`Column 2`, `Auto`）**: 拡張アクション領域 `TitleBarExtensionArea`（右余白 `8px`：EQ 状態チップ、手動画面リフレッシュボタン `RefreshWorkspaceButton`、`1×14px` 縦セパレータ、クイックレイアウトトグル 4 種）および最小化・最大化／復元・閉じるの 3 ウィンドウ制御ボタン（各 `46×36px`）。
- **ウィンドウ外枠**: `MainWindow` 通常時は枠線 `1px`（`TitleBarBorderBrush`）、最大化時は DWM はみ出し防止のため枠線 `0px`・`Margin="7"` に切り替える。
- **コマンドパレットオーバーレイ（`CommandPaletteOverlayView`）**: `MainWindow` ルート `Grid` 全域（`Row 0..2`, `Panel.ZIndex="100"`）の上部中央へモーダル風に重ねて表示する（閉鎖時は `Visibility="Collapsed"`）。

## 4. 適用するデザインシステム要素

- **サーフェス区分**: 不透明維持サーフェス（タイトルバー本体・メニュードロップダウン・コマンドパレットオーバーレイのいずれも常に不透明を維持）。
- **主要カラートークン**:
  - `TitleBarBackgroundBrush`（タイトルバー背景）、`TitleBarForegroundBrush`（文字・アイコン前景色）、`TitleBarBorderBrush`（下部境界線・ウィンドウ外枠・縦セパレータ）
  - `TitleBarButtonHoverBrush` / `TitleBarButtonPressedBrush`（メニュー項目・最小化／最大化ボタンのホバー・押下背景）
  - `TitleBarCloseButtonHoverBrush` / `TitleBarCloseButtonPressedBrush`（閉じるボタンの赤系ホバー・押下背景）
  - `TitleBarSurfaceBrush` / `TitleBarSurfaceHoverBrush`（検索トリガー・EQ 状態チップの通常／ホバー背景）
  - `TitleBarDropdownBackgroundBrush` / `TitleBarDropdownBorderBrush` / `TitleBarDropdownItemHoverBrush`（ドロップダウンメニュー背景・枠線・ホバー背景）
  - `TitleBarActiveIndicatorBrush` / `NeonCyanBrush`（アクティブトグル・EQ ON・最前面ピン・チェックマーク・フォーカス枠）
  - `MutedTextForegroundBrush`（虫眼鏡アイコン・プレースホルダー・`Ctrl+K` バッジ文字）
- **共通コントロールスタイル**:
  - `TitleBarResources.xaml`: `TitleBarButtonStyle` / `TitleBarMinimizeButtonStyle` / `TitleBarMaximizeButtonStyle` / `TitleBarCloseButtonStyle`、`TitleBarIconButtonStyle` / `TitleBarIconToggleButtonStyle`、`TitleBarStatusChipToggleButtonStyle`、`TitleBarCommandCenterTriggerStyle`、`TitleBarDropdownBorderStyle`、`TitleBarMenuStyle` / `TitleBarMenuItemStyle` / `TitleBarMenuSeparatorStyle`。
  - `CommonControlStyles.xaml`: `FormatBadgeBorderStyle`（`Ctrl+K` ヒントバッジ）。
- **アイコン・ロゴアセット**: アプリロゴは透過マルチサイズ `AudioEffector.ico`（`256..16px`）、各種ベクターアイコンは `Presentation/Themes/Icons.xaml`（`IconPushPin`, `IconSearch`, `IconRefresh`, `IconLeftPanelOpen`, `IconLeftPanelClose`, `IconBottomPanelOpen`, `IconRightPanelOpen`, `IconPlaylistPlay`, `IconCropSquare`, `IconFilterNone`, `IconClose`, `IconCheck`, `IconChevronRight`）を参照する。

## 5. 構成要素と状態表現

- **上部メニューバー（`HeaderMenuBar`）**:
  - `ファイル(_F)`: フォルダをスキャン、新規プレイリスト作成、データ保存先フォルダを開く、設定、アプリを終了。
  - `編集(_E)`: 元に戻す（`EditUndoMenuItem`, `InputGestureText="Ctrl+Z"`, `UndoCommand`, 動的ラベル `UndoMenuHeader` / `UndoToolTip`）、やり直す（`EditRedoMenuItem`, `InputGestureText="Ctrl+Y"`, `RedoCommand`, 動的ラベル `RedoMenuHeader` / `RedoToolTip`）。履歴が空のときは無効状態（`Opacity="0.45"`・ホバー強調抑止）。
  - `再生(_P)`: 再生 / 一時停止、前の曲、次の曲、イコライザー有効化（チェック連動）、EQ プリセットサブメニュー（動的バインド）、シャッフル・リピート（チェック連動）。
  - `表示(_V)`: コマンドパレットを開く（`Ctrl+K`）、表示を最新の状態に更新（`ViewRefreshMenuItem`, `InputGestureText="F5"`, `RefreshWorkspaceCommand`）、パンくずリスト表示、下部ステータスバー表示、左サイドバーの表示サブメニュー（自動展開／常時展開／常時閉）、右側情報パネル、右側下部拡張タブサブメニュー（歌詞／ダッシュボード／タグ／LRC エディタ）、再生キュースライドパネル、下部スペクトラムアナライザ、ダークテーマ切替。
  - `ウィンドウ(_W)`: ミニプレイヤーへ切替、常に手前に表示（チェック連動＋`AlwaysOnTopPinIndicator` 連動）、フォーカスモード (Zen Mode)、レイアウトプリセット（鑑賞モード／歌詞・タグ編集モード／初期状態にリセット）、レイアウトを初期状態にリセット。
  - `ツール(_T)`: LRC 自動生成エディタを開く、機器転送画面へ移動（`ToolsDeviceSyncMenuItem`、`SwitchToDeviceSyncCommand`：機器未接続時 `IsDeviceConnected == false` は非活性・薄文字表示 `Opacity="0.45"` かつホバー背景抑止）、リスニング統計へ移動、MCP サーバー状態表示。
  - `ヘルプ(_H)`: キーボードショートカット一覧（`HelpShortcutListMenuItem`, `ShowShortcutListCommand` → `ShortcutListDialog`）、Audio Effector について（バージョン・ライセンス）（`HelpAboutMenuItem`, `ShowAboutDialogCommand` → `AboutDialog`）。
- **コマンドセンタートリガー＆オーバーレイ**:
  - トリガーは虫眼鏡アイコン（左 `Auto`）、中央テキスト（`*`）、`Ctrl+K` バッジ（右 `Auto`、`CommandCenterShortcutBadge`）を表示する。
  - ボタン実幅が `230px` 以上の通常幅では `FullSearchPromptPanel`（`AudioEffector を検索...`、後半テキストは `TextTrimming="CharacterEllipsis"`）を表示し、`230px` 未満の狭幅（1000×650 既定起動幅および最前面ピン表示時を含む）では `CompactSearchPromptTextBlock`（`検索...`、`TextTrimming="CharacterEllipsis"`）へ自動切替してアイコンと `Ctrl+K` バッジの完全表示を確保する。ウィンドウ拡大時はフル表示へ自動復帰し、ツールチップ「グローバル検索・コマンドパレット (Ctrl+K / Ctrl+Shift+P)」および `AutomationProperties.Name` は常時維持する。
  - オーバーレイは先頭プレフィックスに応じて通常横断検索（楽曲・アルバム・アーティスト・プレイリスト）、`>` / `＞`（アプリコマンド実行）、`#` / `＃`（スマートタグ検索・スマートミックス即時起動）の 3 モードを切り替え、上位 50 件の候補を提示する。
- **EQ 状態チップ（`EqualizerStatusChipButton`）**: `Equalizer.IsEqualizerEnabled` に応じて `EQ ON` / `EQ OFF` と現在プリセット名を含む `ToolTip` を表示。ON 時は `TitleBarActiveIndicatorBrush` 背景＋`NeonCyanBrush` 前景・枠線で強調。`Equalizer == null` 時は無効化。
- **手動画面リフレッシュボタン（`RefreshWorkspaceButton`）**: `TitleBarIconButtonStyle`（`28×26px`）を適用したリフレッシュアイコンボタン。`RefreshWorkspaceCommand` にバインドし、`ToolTip="画面を最新の状態に更新 (F5)"`（`ToolTipService.ShowOnDisabled="True"`）および `AutomationProperties.Name="画面を最新の状態に更新"` を設定する。リフレッシュ実行中（`IsRefreshing == true`）はコマンド非活性に連動して無効状態（`Opacity="0.45"`）へ遷移し多重実行を防ぐ。
- **クイックレイアウトトグル 4 種**:
  1. `SidebarPinToggleButton`: 左サイドバー表示モード循環切替（自動展開 → 常時展開 → 常時閉、`PinnedCollapsed` 時は折りたたみ専用アイコンおよび状態別 `ToolTip`）。
  2. `SpectrumToggleButton`: 下部スペクトラム開閉（`SpectrumAnalyzer == null` 時は無効化）。
  3. `RightPanelToggleButton`: 右側情報パネル開閉。
  4. `PlayQueueToggleButton`: 再生キュースライドパネル開閉。
- **ウィンドウ制御ボタン**: 最大化時は最大化ボタンのアイコンと `ToolTip` が「元に戻す」へ切り替わる。全操作要素に `WindowChrome.IsHitTestVisibleInChrome="True"` とキーボードフォーカス枠（`NeonCyanBrush`）を付与し、非操作領域はウィンドウドラッグを通す。

## 6. インタラクション

- **ウィンドウ操作**: 最小化・最大化／復元・閉じるボタンは `MinimizeRequested` / `MaximizeRestoreRequested` / `CloseRequested` イベントを `MainWindow` へ通知して `SystemCommands` で実行する。非操作領域のドラッグ移動およびダブルクリック最大化は `WindowChrome` に委譲する。閉じる操作時に転送中・LRC 生成中・モデルダウンロード中・未保存 LRC がある場合は共通カスタム確認ダイアログ（`CommonMessageDialog`）を表示する。
- **コマンドパレット操作**: トリガー押下、`表示` メニュー、または `Ctrl+K`（検索モード）／`Ctrl+Shift+P`（コマンドモード）で開き、検索入力欄へ自動フォーカスする。`↑` / `↓` で候補移動、`Enter` または項目クリックで確定実行して閉じ、`Esc` または背景クリックでキャンセルする。表示中は再生系ショートカットを抑止し文字入力（および IME 変換）を優先する。
- **手動画面リフレッシュ操作**: `RefreshWorkspaceButton` クリック、`表示 → 表示を最新の状態に更新`、キーボード `F5`、またはコマンドパレットの「表示を最新の状態に更新（リフレッシュ）」から `RefreshWorkspaceCommand` を実行する。再生中の音声出力や適用中イコライザーゲインを中断・上書きせず各画面データを非同期で最新化し、完了時に非ブロッキングトーストで通知する。
