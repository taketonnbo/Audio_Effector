# タイトルバー UI仕様書

## 1. 概要 (Overview)

アプリ名とウィンドウ操作を表示する、メインウィンドウ上端の領域。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
+--------------------------------------------------------------------------------------------------------------------+
| [♪] ファイル 再生 表示 ウィンドウ ツール [📌] [ 🔍 AudioEffector を検索... Ctrl+K ] [● EQ ON] | [◧][⬓][◨][☰] [_][口][X] |
+--------------------------------------------------------------------------------------------------------------------+
  ^ 左ゾーン (Auto)                             ^ 中央ゾーン (*)                       ^ 右ゾーン (Auto)
    AppIcon (18x18) + 上部メニューバー + ピン表示  検索＆コマンドパレット (CommandCenter)  EQチップ + レイアウトトグル4種 + ウィンドウ操作 (各46x36px)
```

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

独立した `UserControl`（`TitleBarView.xaml`）として抽出し、`MainWindow.xaml` ルート `Grid` の行 0（高さ `36px`、下部 `1px` 境界線）に配置する。内部は IDE 風の **3 ゾーン構成（`Auto` / `*` / `Auto`）** とする。

- **左ゾーン（`Column 0`, `Auto`）**: `18×18px` アプリアイコン（左余白 `10px`, `IsHitTestVisible="False"`）およびメニューバーホスト領域 `MenuBarHost`（`StackPanel`, `Margin="8,0,0,0"`）。`MenuBarHost` 内には IDE 風の上部メニューバー `HeaderMenuBar`（`ファイル` / `再生` / `表示` / `ウィンドウ` / `ツール` の 5 トップレベルメニュー、`WindowChrome.IsHitTestVisibleInChrome="True"`）および、`IsAlwaysOnTop = True` 時のみ表示される「常に手前に表示」ピン状態インジケータボタン（`AlwaysOnTopPinIndicator`、クリックで解除可能）を配置する。
- **中央ゾーン（`Column 1`, `*`）**: コマンドセンター／検索トリガーホスト領域 `CommandCenterHost`（`Grid`, `Margin="12,0"`）。中央に検索バー風トリガーボタン `CommandCenterTriggerButton`（`TitleBarCommandCenterTriggerStyle`、高さ `24px`、幅 `220〜360px` のレスポンシブ伸縮、虫眼鏡アイコン＋`"AudioEffector を検索..."`＋`Ctrl+K` ヒントバッジ、`WindowChrome.IsHitTestVisibleInChrome="True"`）を配置し、左右の余白はドラッグ移動可能領域として保持する。
- **右ゾーン（`Column 2`, `Auto`）**: 拡張アクション領域 `TitleBarExtensionArea`（`StackPanel`, `Margin="0,0,8,0"`, `WindowChrome.IsHitTestVisibleInChrome="True"`）および最小化・最大化／復元・閉じるの 3 ボタン（各 `46×36px`）。`TitleBarExtensionArea` 内には左から **EQ 状態チップ（`EQ ON` / `EQ OFF` トグル）**、縦セパレータ（`1×14px`）、**クイックレイアウトトグル 4 種（左サイドバー固定・下部スペクトラム・右側情報パネル・再生キュー）** を配置する。

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
| :--- | :---: | :--- | :--- |
| `TitleBarBackgroundBrush` | <span style="background-color:#161920;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #161920</span> | Dark `#161920` / Light `#F5F5F5` | タイトルバー背景 |
| `TitleBarForegroundBrush` | <span style="background-color:#1B2028;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | Dark `#F0F4F8` / Light `#1E1E1E` | タイトル文字・ボタンアイコン色 |
| `TitleBarBorderBrush` | <span style="background-color:#2A323D;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #2A323D</span> | Dark `#2A323D` / Light `#E2E8F0` | ウィンドウ外枠（通常時 1px）およびタイトルバー下部境界線 |
| `TitleBarButtonHoverBrush` | <span style="background-color:#2A323D;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #2A323D</span> | Dark `#2A323D` / Light `#E5E5E5` | タイトルバーボタンホバー |
| `TitleBarButtonPressedBrush` | <span style="background-color:#384454;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #384454</span> | Dark `#384454` / Light `#CCCCCC` | タイトルバーボタン押下 |
| `TitleBarCloseButtonHoverBrush` | <span style="background-color:#E81123;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #E81123</span> | `#E81123` | 閉じるボタンホバー |
| `TitleBarCloseButtonPressedBrush` | <span style="background-color:#B2101E;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #B2101E</span> | Dark `#B2101E` / Light `#C4101E` | 閉じるボタン押下 |
| `TitleBarSurfaceBrush` | <span style="background-color:#1E242E;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #1E242E</span> | Dark `#1E242E` / Light `#EAEAEA` | 検索トリガー・状態チップ背景 |
| `TitleBarSurfaceHoverBrush` | <span style="background-color:#262E3B;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #262E3B</span> | Dark `#262E3B` / Light `#E0E0E0` | 検索トリガー・状態チップホバー背景 |
| `TitleBarDropdownBackgroundBrush` | <span style="background-color:#1B2028;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #1B2028</span> | Dark `#1B2028` / Light `#FFFFFF` | メニュードロップダウン・ポップアップ背景 |
| `TitleBarDropdownBorderBrush` | <span style="background-color:#343E4E;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #343E4E</span> | Dark `#343E4E` / Light `#CBD5E1` | メニュードロップダウン外枠 |
| `TitleBarDropdownItemHoverBrush` | <span style="background-color:#2A323D;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #2A323D</span> | Dark `#2A323D` / Light `#E5E5E5` | ドロップダウン項目ホバー背景 |
| `TitleBarActiveIndicatorBrush` | <span style="background-color:#1A3A44;color:#00FFFF;padding:2px 8px;border-radius:3px;">■ #2600FFFF</span> | Dark `#2600FFFF` / Light `#200078D7` | アクティブトグル・状態チップ強調背景 |

アプリ名 `12pt / SemiBold`。タイトルボタン `46×36px`。通常表示時のルート `WindowRootBorder` は枠線 `1px`（`TitleBarBorderBrush`）、最大化時は DWM はみ出し防止のため枠線 `0px`・`Margin="7"` に切り替える。`WindowChrome` は `CaptionHeight="36"`, `ResizeBorderThickness="6"`。

## 5. 構成要素と共通コントロール

`TitleBarResources.xaml`（`App.xaml` および `TitleBarView.xaml` へマージ）に共通スタイル群を集約する。

- ウィンドウ制御ボタン: `TitleBarButtonStyle` を基に `TitleBarMinimizeButtonStyle` / `TitleBarMaximizeButtonStyle` / `TitleBarCloseButtonStyle` を構成し、最大化中はアイコンと `ToolTip` が「元に戻す」へ切り替わる。
- IDE ヘッダー拡張用スタイル: `TitleBarIconButtonStyle`・`TitleBarIconToggleButtonStyle`・`TitleBarStatusChipToggleButtonStyle`・`TitleBarDropdownBorderStyle`・`TitleBarCommandCenterTriggerStyle` に加え、上部メニューバー用の `TitleBarMenuStyle`・`TitleBarMenuItemStyle`（トップレベル／サブメニューヘッダー／サブメニュー項目テンプレート）・`TitleBarMenuSeparatorStyle` を定義し、全操作要素に `WindowChrome.IsHitTestVisibleInChrome="True"` とキーボードフォーカス枠（`NeonCyanBrush`）を明示する（未使用だった `TitleBarMenuButtonStyle` は #745 で整理済み）。
- コマンドパレットオーバーレイ（`CommandPaletteOverlayView`）: `CommandCenterTriggerButton` クリック、「表示 → コマンドパレットを開く」、または `Ctrl+K`（通常検索モード）／`Ctrl+Shift+P`（コマンドモード `>`）でウィンドウ上部中央にモーダル風オーバーレイを表示する。入力先頭プレフィックスに応じて通常検索（楽曲・アルバム・アーティスト・プレイリスト横断検索）、`>` / `＞`（登録済みアプリコマンド実行）、`#` / `＃`（スマートタグ検索・スマートミックス即時起動）の 3 モードをリアルタイム切替し、候補リストは `VirtualizingStackPanel`（`IsVirtualizing="True"`, `VirtualizationMode="Recycling"`, `ScrollUnit="Pixel"`, `CanContentScroll="True"`）および上位 50 件上限で描画する。
- 上部メニューバー（`HeaderMenuBar`）の 5 トップレベルメニュー構成:
  1. **ファイル（`_F`）**: フォルダをスキャン（`ScanFolderCommand`）、新規プレイリスト作成（`CreatePlaylistCommand`）、データ保存先フォルダを開く（`OpenDataDirectoryCommand`）、設定（`ShowSettingsCommand`）、アプリを終了（`ExitApplicationCommand` → `MainWindow` の `OnClosing` 経由）
  2. **再生（`_P`）**: 再生 / 一時停止（`TogglePlayPauseCommand`）、前の曲（`PreviousCommand`）、次の曲（`NextCommand`）、イコライザー有効化（`Equalizer.IsEqualizerEnabled` チェック連動 / `Equalizer.ToggleBypassCommand`）、EQ プリセットサブメニュー（`Equalizer.Presets` 動的バインド / `Equalizer.SelectPresetCommand`）、シャッフル（`PlayerControl.IsShuffleEnabled` チェック連動 / `ToggleShuffleCommand`）、リピート（`PlayerControl.IsAlbumRepeat` チェック連動 / `ToggleRepeatCommand`）
  3. **表示（`_V`）**: コマンドパレットを開く（`OpenCommandPaletteCommand`）、パンくずリストを表示（`IsBreadcrumbVisible` チェック連動 / `ToggleBreadcrumbVisibilityCommand`）、下部ステータスバーを表示（`IsStatusBarVisible` チェック連動 / `ToggleStatusBarCommand`、#683）、左サイドバーの表示サブメニュー（自動展開 `AutoExpand`・常時展開 `PinnedExpanded`・常時閉 `PinnedCollapsed` を `SetSidebarModeCommand` で直接選択、#731）、右側情報パネル（`IsRightPanelOpen`）、右側下部拡張タブサブメニュー（歌詞・ダッシュボード・タグ・LRC エディタへ `OpenRightExtensionTabCommand` で直接遷移）、再生キュースライドパネル（`IsPlayQueuePanelOpen`）、下部スペクトラムアナライザ（`SpectrumAnalyzer.IsSpectrumVisible`）、ダークテーマ切替（`IsDarkTheme` / `ToggleThemeCommand`）
  4. **ウィンドウ（`_W`）**: ミニプレイヤーへ切替（`SwitchToMiniPlayerCommand` → `MainWindow.SwitchToMiniPlayer()`）、常に手前に表示（`IsAlwaysOnTop` チェック連動＋`MainWindow.Topmost` バインド＋`AlwaysOnTopPinIndicator` ピン表示 / `ToggleAlwaysOnTopCommand`）、フォーカスモード (Zen Mode)（`IsZenMode` チェック連動 / `ToggleZenModeCommand`）、レイアウトプリセットサブメニュー（鑑賞モード `Listening`・歌詞・タグ編集モード `Editing`・初期状態にリセット `Default` を `ApplyLayoutPresetCommand` で一括適用）、レイアウトを初期状態にリセット（`ResetLayoutCommand`、`LayoutResetRequested` フック付き）
  5. **ツール（`_T`）**: LRC 自動生成エディタを開く（`OpenRightExtensionTabCommand`）、機器転送画面へ移動（`SwitchToDeviceSyncCommand`）、リスニング統計へ移動（`SwitchViewCommand`）、MCP サーバー状態表示（`ShowMcpServerStatusCommand`）
- EQ 状態チップ（`EqualizerStatusChipButton`）: `TitleBarStatusChipToggleButtonStyle` を適用し、`Equalizer.IsEqualizerEnabled`（`Mode=OneWay`）・`Equalizer.ToggleBypassCommand`・`Equalizer.HeaderStatusText`（`"EQ ON"` / `"EQ OFF"`）・`Equalizer.HeaderStatusToolTip`（現在のプリセット名 `SelectedPreset.Name` を含む）へバインドする。`Equalizer` 未接続時は非活性とする。
- クイックレイアウトトグル 4 種（`TitleBarIconToggleButtonStyle`、ベクター `Path` `14×14px`、アクティブ時は `TitleBarActiveIndicatorBrush` 背景＋`NeonCyanBrush` 前景で強調、状態連動の動的 `ToolTip` 付き）:
  1. `SidebarPinToggleButton`: 左サイドバー表示モード循環切替（`SidebarMode` / `IsSidebarPinActive` / `ToggleSidebarPinCommand`: 自動展開 → 常時展開 → 常時閉 → 自動展開、常時閉時は専用折りたたみアイコンおよび状態別 `ToolTip` を表示、#731）
  2. `SpectrumToggleButton`: 下部スペクトラムアナライザ開閉（`SpectrumAnalyzer.IsSpectrumVisible` / `SpectrumAnalyzer.ToggleSpectrumCommand`）
  3. `RightPanelToggleButton`: 右側情報パネル開閉（`IsRightPanelOpen` / `ToggleRightPanelCommand`）
  4. `PlayQueueToggleButton`: 再生キュースライドパネル開閉（`IsPlayQueuePanelOpen` / `TogglePlayQueuePanelCommand`）
- 非操作領域（背景・アプリアイコン・`CommandCenterHost` の空きスペース・縦セパレータ）は `WindowChrome.IsHitTestVisibleInChrome="False"`（既定）または `IsHitTestVisible="False"` とし、`WindowChrome` のドラッグ移動およびダブルクリック最大化を通す。

## 6. アニメーションとインタラクション

`TitleBarView` の各ウィンドウ制御ボタン押下時は `MinimizeRequested` / `MaximizeRestoreRequested` / `CloseRequested` イベントを `MainWindow` へ移譲し（未購読時は親 `Window` へフォールバック）、`SystemCommands` でウィンドウを操作する。最小化時は `MiniPlayerWindow` への移行が連動し、閉じる操作時は機器へのデータ転送中（`DeviceBrowser.IsTransferring`）であれば中断確認 `MessageBox` を表示する。

コマンドパレット表示中は検索入力欄へ自動フォーカスし、`↑` / `↓` で候補循環選択、`Enter` / 項目クリックで確定実行、`Esc` / 背景クリックで閉じる操作を提供する。表示中は `Space` 等の再生系ショートカットを発火させず文字入力を優先する。

## 7. パフォーマンス最適化要件

タイトルバー本体は固定要素のみで構成され、動的な `DropShadowEffect` / `BlurEffect` を使わず `SolidColorBrush` とベクター `Path` のみで軽量に描画する。`CommandPaletteOverlayView` は閉鎖時に `Visibility="Collapsed"` として描画コストをゼロに抑え、開時はデバウンス付き非同期フィルタリング（既定 `80ms`）＋上位 `50` 件上限＋UI 仮想化 `ListBox`（`VirtualizingStackPanel` + `Recycling`）により大規模ライブラリでも UI スレッドをブロックせず応答する。

## 8. 関連Issue・仕様書

- [TitleBarView.xaml](../../../../AudioEffector/Presentation/Views/TitleBarView.xaml) / [TitleBarView.xaml.cs](../../../../AudioEffector/Presentation/Views/TitleBarView.xaml.cs)
- [CommandPaletteOverlayView.xaml](../../../../AudioEffector/Presentation/Views/CommandPaletteOverlayView.xaml) / [CommandPaletteOverlayView.xaml.cs](../../../../AudioEffector/Presentation/Views/CommandPaletteOverlayView.xaml.cs)
- [CommandPaletteViewModel.cs](../../../../AudioEffector/Presentation/ViewModels/CommandPaletteViewModel.cs) / [CommandPaletteItem.cs](../../../../AudioEffector/Presentation/ViewModels/CommandPaletteItem.cs)
- [TitleBarResources.xaml](../../../../AudioEffector/Presentation/Themes/TitleBarResources.xaml)
- [MainWindow.xaml](../../../../AudioEffector/Presentation/Views/MainWindow.xaml)
- [ユースケース](../../ユースケース/06_設定・カスタマイズ.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [コードビハインド](../../../../AudioEffector/Presentation/Views/MainWindow.xaml.cs)
- [MainViewModel](../../../../AudioEffector/Presentation/ViewModels/MainViewModel.cs)
- 関連Issue（設計経緯）: [#51](https://github.com/taketonnbo/Audio_Effector/issues/51)、[#165](https://github.com/taketonnbo/Audio_Effector/issues/165)、[#676](https://github.com/taketonnbo/Audio_Effector/issues/676)、[#677](https://github.com/taketonnbo/Audio_Effector/issues/677)、[#678](https://github.com/taketonnbo/Audio_Effector/issues/678)、[#679](https://github.com/taketonnbo/Audio_Effector/issues/679)、[#681](https://github.com/taketonnbo/Audio_Effector/issues/681)、[#682](https://github.com/taketonnbo/Audio_Effector/issues/682)、[#683](https://github.com/taketonnbo/Audio_Effector/issues/683)、[#731](https://github.com/taketonnbo/Audio_Effector/issues/731)
- 共通スタイル同期（#752）: `TitleBarView.xaml` の `Ctrl+K` ショートカットヒントバッジを `FormatBadgeBorderStyle`（角丸 4 統一）へ統一。
- UI設定分離同期（#815）: `SidebarDisplayMode` の XAML 参照先を `AudioEffector.Presentation.Settings` へ移設（視覚・操作仕様変更なし）。
