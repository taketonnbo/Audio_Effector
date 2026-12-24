# 左サイドバー UI仕様書

- **対応する原典（Canon）**: [プロジェクト憲法](../../../原典/共通/00_プロジェクト憲法.md) / [設定・カスタマイズ 原典](../../../原典/機能要件/10_設定・カスタマイズ.md)
- **実装ファイル**: `SidebarControl.xaml` / `SidebarControl.xaml.cs` / `MainViewModel.cs`

## 1. 概要

中央ワークスペースに表示する各画面（ライブラリ・プレイリスト・統計・イコライザー・機器転送）の切り替えおよび設定ダイアログの起動を行う、常駐ナビゲーションサイドバーです。
`DataContext` には親 `MainWindow` から継承する `MainViewModel` を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
【格納状態: 幅 50px】            【展開・固定状態: 幅 200px】
+----+                          +------------------------+
| |[♪|                          | | [♪] すべての曲       | <- 選択中: 左端4pxアクセントバー
| [◎]|                          |   [◎] アルバム         |
| [👤]|                          |   [👤] アーティスト     |
| [📁]|                          |   [📁] フォルダ         |
| [★]|                          |   [★] お気に入り       |
| [📋]|                          |   [📋] プレイリスト     |
| [🕒]|                          |   [🕒] 最近再生した曲   |
| [📊]|                          |   [📊] リスニング統計   |
| [🎚]|                          |   [🎚] イコライザー     |
| [📱]|                          |   [📱] 機器転送         | <- 機器接続時のみ表示
|    |                          |                        |
| [⚙]|                          |   [⚙] 設定             |
+----+                          +------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow` のクライアント領域左端（`HorizontalAlignment="Left"`, `Panel.ZIndex="10"`）。
- **レイアウト構造**:
  - `RootBorder` の格納幅は `50px`、展開・固定幅は `200px`（`ClipToBounds="True"`）。
  - 内部 `Grid` は幅 `200px` 固定、上下マージン `10px`、`Row 0 (Auto)` ナビゲーション項目群、`Row 1 (*)` 余白、`Row 2 (Auto)` 設定ボタンの 3 行構成。
  - 各ナビゲーション行は高さ `40px`、アイコン `20×20px`、ラベル `FontSize="14"`・左余白 `15px`。
- **3 つの表示・固定モード（`SidebarDisplayMode` / `DisplayMode`）**:
  - **自動展開（`AutoExpand`、既定）**: 通常幅 `50px` で本文左余白 `50px`、ホバー時のみ幅 `200px` へ本文上にオーバーレイ展開する。
  - **常時展開（`PinnedExpanded`）**: 幅 `200px` 固定とし、`MainWorkspaceRootGrid` の左余白も `200px` へ連動して本文と重ならない配置とする。
  - **常時閉（`PinnedCollapsed`）**: 幅 `50px` 固定（本文左余白 `50px`）とし、ホバーによる自動展開を抑止する。このモード中のみ各項目の `ToolTip` を有効化する。

## 4. 適用するデザインシステム要素

- **サーフェス区分**: 不透明維持サーフェス（`AutoExpand` オーバーレイ展開時の背面コンテンツ透け込み防止のため、全モード共通で不透明を維持）。
- **主要カラートークン**:
  - `PanelBackgroundBrush`（サイドバー `RootBorder` 背景）
  - `BorderBrush`（右端 `1px` 境界線 `BorderThickness="0,0,1,0"`）
  - `StateHoverOverlayBrush` / `StateSelectedOverlayBrush` / `StatePressedOverlayBrush`（ナビゲーション項目 `SidebarRadioButtonStyle` および設定ボタン `SidebarButtonStyle` 内の `StateOverlay` 重ね掛け）
  - `TextForegroundBrush`（通常時の文字・アイコン前景色）
  - `NeonCyanBrush`（選択中の左端 `4px` アクセント縦バーおよび選択時／設定ホバー時の文字・アイコン前景色）
- **ローカルスタイル**: `SidebarRadioButtonStyle`、`SidebarButtonStyle`、`SidebarIconStyle`、`SidebarTextStyle`。
- **アイコンアセット**: `Presentation/Themes/Icons.xaml`（Google Material Symbols `Outlined / wght@400 / GRAD@0 / opsz@24`、Apache License 2.0）から `{DynamicResource Icon...}` で参照。アルバムは `library_music`、アーティストは `artist`、イコライザーは `discover_tune` を採用し、描画色はテーマトークンで動的適用する。

## 5. 構成要素と状態表現

- **主要 UI 要素**:
  - 上部 `StackPanel` 内に 10 個のナビゲーション `RadioButton`（`GroupName="SidebarNavigation"`、区切り線なし）を順に配置する：「すべての曲」「アルバム」「アーティスト」「フォルダ」「お気に入り」「プレイリスト」「最近再生した曲」「リスニング統計」「イコライザー」「機器転送」。
  - 「機器転送」は `IsDeviceConnected == true` のときのみ表示し、未接続時は `Visibility="Collapsed"`。
  - 最下部に「設定」ボタン（`SettingsSidebarButton`）を配置する。
- **状態スタイル**:
  - **Normal**: 背景 `Transparent`、`StateOverlay` 透明、文字・アイコン `TextForegroundBrush`、左端アクセントバー `Opacity="0"`。
  - **Hover（非選択時）**: `StateOverlay` へ `StateHoverOverlayBrush` を重ね掛け（設定ボタンは前景も `NeonCyanBrush`）。
  - **Selected（`IsChecked == true`）**: `StateOverlay` へ `StateSelectedOverlayBrush` を重ね掛け、左端 `4px` 縦バー `NeonCyanBrush`（`Opacity="1"`）、文字・アイコン `NeonCyanBrush`。なお「アルバム」項目は `IsAlbumsSectionActive`（`OneWay`）へバインドし、`ViewType.Albums` と `ViewType.AlbumDetail` の双方で選択状態を維持する。
  - **Pressed**: `StateOverlay` へ `StatePressedOverlayBrush` を重ね掛け（押下フィードバックを最優先）。
  - **ToolTip**: `DisplayMode == PinnedCollapsed` のときのみ `ToolTipService.IsEnabled="True"` とし、各項目名を表示する。
  - **UIA アクセシビリティ（`AutomationProperties.Name`）**: 折りたたみ時・展開時のいずれの表示モードでも UI Automation ツリー上で画面名を一意に識別できるよう、全 10 個のナビゲーション `RadioButton`（「すべての曲」「アルバム」「アーティスト」「フォルダ」「お気に入り」「プレイリスト」「最近再生した曲」「リスニング統計」「イコライザー」「機器転送」）および下部「設定」ボタン（`SettingsSidebarButton`）へ対応する日本語の `AutomationProperties.Name` を常時設定する。

## 6. インタラクション

- **操作トリガー**:
  - 各ナビゲーション項目クリックで `SwitchViewCommand` に該当 `ViewType` を渡して中央ワークスペースを切り替える。
  - 最下部の設定ボタンクリックで `ShowSettingsCommand` を実行し `SettingsDialog` を開く。
  - 表示モードはタイトルバーのサイドバー固定トグル（`ToggleSidebarPinCommand`）、上部 `表示` メニューのサブメニュー（`SetSidebarModeCommand`）、コマンドパレットから切替可能。
