# 左サイドバー UI仕様書

## 1. 概要 (Overview)

ワークスペースの表示先と設定画面を選択する。対象はライブラリの分類、プレイリスト、接続機器。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
【通常状態: 幅50px (縮小時)】     【展開状態: 幅200px (ホバー時オーバーレイ / ピン留め固定時)】
+----+                          +------------------------+
| |  |                          | |                      |
| |[♪|                          | | [♪] すべての曲       |  <- 選択中: 左端4pxシアンバー
| |  |                          | |                      |
| [◎]|                          |   [◎] アルバム         |
|    |                          |                        |
| [👤]|                          |   [👤] アーティスト     |
|    |                          |                        |
| [📁]|                          |   [📁] フォルダ         |
|----+                          +------------------------+
| [★]|                          |   [★] お気に入り       |
|    |                          |                        |
| [📋]|                          |   [📋] プレイリスト     |
|    |                          |                        |
| [🕒]|                          |   [🕒] 最近再生した曲   |
|    |                          |                        |
| [📊]|                          |   [📊] リスニング統計   |
|----+                          +------------------------+
| [🎚]|                          |   [🎚] イコライザー     |
|    |                          |                        |
| [📱]|                          |   [📱] 機器転送         |  <- 機器接続時のみ表示
|    |                          |                        |
| ~  |                          | ~                      |
| [⚙]|                          |   [⚙] 設定             |
+----+                          +------------------------+
```

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

クライアント領域の左端に `Panel.ZIndex=10` で配置する。`RootBorder` は格納幅 `50px`、展開・固定幅 `200px`。内側 Grid は幅 `200px`、上下余白 `10px`、行は `Auto / * / Auto`。表示・固定モードは Presentation 層 `SidebarDisplayMode`（`DisplayMode` / `MainViewModel.SidebarMode` 連動・`UiSettings.SidebarMode` 永続化・旧 `IsSidebarPinned` 後方互換対応、#815）の 3 状態で制御する（#678 / #731）：
- **自動展開（`AutoExpand`、既定）**: メイン本文の左余白は `50px` のままなので、ホバー展開した `150px` 分は本文にオーバーレイ表示される。
- **常時展開（`PinnedExpanded`、`IsSidebarPinned = true`）**: `RootBorder` の幅を `200px` に固定し、`MainWindow.xaml` の本文ルート（`MainWorkspaceRootGrid`）の左余白も `200px` へ連動させることで、本文コンテンツと重ならずに常時展開表示する。
- **常時閉（`PinnedCollapsed`、折りたたみ固定）**: `RootBorder` の幅を `50px` に固定し、`MainWorkspaceRootGrid` の左余白は `50px` のまま、マウスホバーしても自動展開しない。アイコンのみ表示されるため、このモード中のみ各ナビゲーション項目・設定ボタンの `ToolTip`（項目名）を有効化する。

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード (Dark / Light) | 用途 |
| :--- | :---: | :--- | :--- |
| `PanelBackgroundBrush` | <span style="background-color:#1B2028;color:#F0F4F8;padding:2px 8px;border-radius:3px;border:1px solid #343E4E;">■ #1B2028</span> | `#1B2028` / `#EAEAEA` | サイドバー `RootBorder` の不透明パネル背景（自動展開のオーバーレイ表示時を含め、全表示モードで背面コンテンツの透け込みを防止する不透明維持サーフェス、#842） |
| `BorderBrush` | <span style="background-color:#1B2028;color:#343E4E;padding:2px 8px;border-radius:3px;border:2px solid #343E4E;">■ #343E4E</span> | `#343E4E` / `#CCCCCC` | 右端 `1px`（`BorderThickness="0,0,1,0"`）の不透明ペイン境界線（#842） |
| `ControlBackgroundHighlightBrush` | <span style="background-color:#2F3746;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #2F3746</span> | `#2F3746` / `#F0F0F0` | ナビゲーション項目のホバー・選択背景（不透明維持） |
| `NeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` / `#0078D7` | 選択中左端 `4px` アクセントバーおよびアクティブ文字・アイコン |

行高40、アイコン20×20、文字14、文字左余白15。

## 5. 構成要素と共通コントロール

単一の `StackPanel` 内に10個のナビゲーション `RadioButton`（区切り線なし）と、最下部に設定 `Button` を配置する。順序は「すべての曲」「アルバム」「アーティスト」「フォルダ」「お気に入り」「プレイリスト」「最近再生した曲」「リスニング統計」「イコライザー」「機器転送」。機器転送は `IsDeviceConnected = True` のときのみ表示。

`SidebarRadioButtonStyle` は通常透明、`Hover` / `Checked` でハイライト背景。`Checked` は文字とアイコンがシアンになり、左端幅 `4px` のシアンバーを表示する（「アルバム」項目は `IsAlbumsSectionActive` に `OneWay` バインドし、`ViewType.Albums` および `ViewType.AlbumDetail` 表示中もアクティブ状態を維持する。プレイリスト項目は `CurrentViewType == ViewType.Playlists` にバインド）。`SidebarButtonStyle` はホバー時に背景と文字色を変更する。

## 6. アニメーションとインタラクション

自動展開時（`DisplayMode = AutoExpand`）は `MouseEnter` で幅 `50` → `200`、`MouseLeave` で `200` → `50`、モード切替時（タイトルバー右上の `SidebarPinToggleButton` / `ToggleSidebarPinCommand`、表示メニューのサブメニュー / `SetSidebarModeCommand`、コマンドパレット）も同様に `200ms`・`QuadraticEase` (`EaseOut`) でアニメーションする。`PinnedExpanded` の間は `MouseLeave` が発生しても `200px` 固定を維持し、`PinnedCollapsed` の間は `MouseEnter` が発生しても `50px` 固定を維持する（各項目ホバー時は `ToolTip` を表示）。各項目クリックで `SwitchViewCommand` に `ViewType` を渡す。設定ボタンは `ShowSettingsCommand` を実行する（サイドバーへのD&Dによるプレイリスト追加は Issue #71 にて構想）。

## 7. パフォーマンス最適化要件

固定数のナビゲーションボタンのみで構成されるため、コレクション表示向けのUI仮想化は対象外。機器未接続時は該当 `RadioButton` を `Visibility="Collapsed"` にする。ルートの `ClipToBounds="True"` で格納時のラベル領域を切り取り、`DropShadowEffect` / `BlurEffect` は使用しない。

## 8. 関連Issue・仕様書

- [SidebarControl.xaml](../../../../AudioEffector/Presentation/Views/SidebarControl.xaml)
- [ユースケース](../../ユースケース/06_設定・カスタマイズ.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [コードビハインド](../../../../AudioEffector/Presentation/Views/SidebarControl.xaml.cs)
- [MainViewModel](../../../../AudioEffector/Presentation/ViewModels/MainViewModel.cs)
- 関連Issue（設計経緯）: [#65](https://github.com/taketonnbo/Audio_Effector/issues/65)、[#73](https://github.com/taketonnbo/Audio_Effector/issues/73)、[#678](https://github.com/taketonnbo/Audio_Effector/issues/678)、[#731](https://github.com/taketonnbo/Audio_Effector/issues/731)
- テーマトークン同期（#746）: `SidebarControl.xaml` のアクセントライン・選択／ホバー前景色直書きを `NeonCyanBrush` へ統一。
- 共通スタイル同期（#749）: SidebarControl.xaml の RootBorder へ SurfacePanelBorderStyle を適用。
- アイコン統一（#734）: お気に入りタブ（`ViewType.Favorites`）のアイコンをハート型 `Path` から星型ベクター `Path`（24×24 viewBox、`SidebarIconStyle` / 選択時 `NeonCyanBrush`）へ統一。
- 不透明背景統一（#842）: スライドモード（`AutoExpand`）展開時の背面コンテンツ透け込みを防止するため、`RootBorder` から `SurfacePanelBorderStyle` を外し、全モード共通の不透明維持トークン（`PanelBackgroundBrush` / `BorderBrush`）へ統一。
