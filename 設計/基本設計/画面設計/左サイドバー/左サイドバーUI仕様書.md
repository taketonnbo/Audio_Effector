# 左サイドバー UI仕様書

- **対応する原典（Canon）**: [プロジェクト憲法](../../../原典/共通/00_プロジェクト憲法.md) / [プレイリスト管理 原典](../../../原典/機能要件/04_プレイリスト管理.md) / [設定・カスタマイズ 原典](../../../原典/機能要件/10_設定・カスタマイズ.md)
- **実装ファイル**: `SidebarControl.xaml` / `SidebarControl.xaml.cs` / `MainViewModel.cs` / `SidebarPlaylistItemViewModel.cs` / `UiSettings.cs`

## 1. 概要

中央ワークスペースに表示する各画面（ライブラリ・プレイリスト・統計・イコライザー・機器転送）の切り替えおよび設定ダイアログの起動を行う、常駐ナビゲーションサイドバーです。
`DataContext` には親 `MainWindow` から継承する `MainViewModel` を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
【格納状態: 幅 50px】            【展開・固定状態: 幅 232px】
+----+                          +----------------------------+
| |[♪|                          | | [♪] すべての曲           | <- 選択中: 左端4pxアクセントバー
| [◎]|                          |   [◎] アルバム             |
| [👤]|                          |   [👤] アーティスト         |
| [📁]|                          |   [📁] フォルダ             |
| [★]|                          |   [★] お気に入り           |
| [📋]|                          |   [📋] プレイリスト [＋][∨]| <- ホバー時＋表示・∨で子開閉
|    |                          |   | | [📌] Driving   32 曲 | <- インデント子項目（最大5件）
|    |                          |   |   Chillout       45 曲 |    縦ガイド線＋右端曲数
|    |                          |   |   すべて表示...（他N件）| <- 6件以上時のみ表示
| [🕒]|                          |   [🕒] 最近再生した曲       |
| [📊]|                          |   [📊] リスニング統計       |
| [🎚]|                          |   [🎚] イコライザー         |
| [📱]|                          |   [📱] 機器転送             | <- 機器接続時のみ表示
|    |                          |                            | <- 低画面高時は上記領域のみ縦スクロール
| [⚙]|                          |   [⚙] 設定                 | <- 下部固定
+----+                          +----------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow` のクライアント領域左端（`HorizontalAlignment="Left"`, `Panel.ZIndex="10"`）。
- **レイアウト構造**:
  - `RootBorder` の格納幅は `50px`、展開・固定幅は `232px`（`ClipToBounds="True"`）。
  - 内部 `Grid` は幅 `232px` 固定、上下マージン `10px`、`Row 0 (*)` スクロール可能ナビゲーション項目領域（`ScrollViewer`、`VerticalScrollBarVisibility="Auto"`）、`Row 1 (Auto)` 下部固定「設定」ボタンの 2 行構成。ウィンドウ高が低い場合もナビゲーション項目のみ縦スクロールし、「設定」ボタンは常時固定表示する。
  - 各ナビゲーション行は高さ `40px`、アイコン `20×20px`、ラベル `FontSize="14"`・左余白 `15px`（末尾省略表示）。
  - インデント子プレイリスト領域（`PlaylistsAccordionContainer`）は親「プレイリスト」行直下に配置し、親アイコン中心（`X=25px`）に揃えた `1px` 縦ツリーガイド線、各子項目行（高さ `32px`・左インデント `36px`・ピンアイコン `12×12px`・名称 `FontSize="13"` 省略表示・曲数 `FontSize="11"`）、空状態文言、および上限超過時リンク（高さ `28px`、`すべて表示...（他 N 件）`）で構成する。
- **3 つの表示・固定モード（`SidebarDisplayMode` / `DisplayMode`）**:
  - **自動展開（`AutoExpand`、既定）**: 通常幅 `50px` で本文左余白 `50px`、ホバー時のみ幅 `232px` へ本文上にオーバーレイ展開する。格納中（`50px`）は親アクションボタンおよび子プレイリスト領域を非表示（`Collapsed`）とし、ホバー展開中のみ展開設定に応じて表示する。
  - **常時展開（`PinnedExpanded`）**: 幅 `232px` 固定とし、`MainWorkspaceRootGrid` の左余白も `232px` へ連動して本文と重ならない配置とする。展開状態（`IsSidebarPlaylistsExpanded`）に従い子項目を常時表示する。
  - **常時閉（`PinnedCollapsed`）**: 幅 `50px` 固定（本文左余白 `50px`）とし、ホバーによる自動展開を抑止する。親アクションボタンおよび子プレイリスト領域は非表示とし、このモード中のみ親ナビゲーション項目の `ToolTip` を有効化する。

## 4. 適用するデザインシステム要素

- **サーフェス区分**: 不透明維持サーフェス（`AutoExpand` オーバーレイ展開時の背面コンテンツ透け込み防止のため、全モード共通で不透明を維持）。
- **主要カラートークン**:
  - `PanelBackgroundBrush`（サイドバー `RootBorder` 背景）
  - `BorderBrush`（右端 `1px` 境界線 `BorderThickness="0,0,1,0"`）
  - `StateHoverOverlayBrush` / `StateSelectedOverlayBrush` / `StatePressedOverlayBrush`（ナビゲーション項目 `SidebarRadioButtonStyle` および設定ボタン `SidebarButtonStyle` 内の `StateOverlay` 重ね掛け）
  - `TextForegroundBrush`（通常時の文字・アイコン前景色）
  - `NeonCyanBrush`（選択中の左端 `4px` アクセント縦バーおよび選択時／設定ホバー時の文字・アイコン前景色）
- **ローカルスタイル**: `SidebarRadioButtonStyle`、`SidebarPlaylistParentRadioButtonStyle`、`SidebarMiniActionButtonStyle`、`SidebarPlaylistChildButtonStyle`、`SidebarShowAllPlaylistsButtonStyle`、`SidebarButtonStyle`、`SidebarIconStyle`、`SidebarTextStyle`。
- **アイコンアセット**: `Presentation/Themes/Icons.xaml`（Google Material Symbols `Outlined / wght@400 / GRAD@0 / opsz@24`、Apache License 2.0）から `{DynamicResource Icon...}` で参照。アルバムは `library_music`、アーティストは `artist`、イコライザーは `discover_tune`、新規プレイリスト作成は `IconAdd`、展開シェブロンは `IconChevronRight`、ピン留めは `IconPushPin` を採用し、描画色はテーマトークンで動的適用する。

## 5. 構成要素と状態表現

- **主要 UI 要素**:
  - 上部 `ScrollViewer` 内に 10 個のナビゲーション `RadioButton`（`GroupName="SidebarNavigation"`、区切り線なし）を順に配置する：「すべての曲」「アルバム」「アーティスト」「フォルダ」「お気に入り」「プレイリスト」「最近再生した曲」「リスニング統計」「イコライザー」「機器転送」。
  - 「プレイリスト」親行（`PlaylistParentRow`）の右端には展開時のみ表示する新規作成「＋」ボタン（`CreatePlaylistSidebarButton`、親行ホバーまたはフォーカス時に可視化）および開閉シェブロンボタン（`TogglePlaylistsExpandButton`）を配置し、直下にインデント子プレイリスト項目（`Button` 要素・`SidebarPlaylists`：ピン留め分を登録順で先頭固定 → 残りを最終更新日時 `UpdatedAt` 降順で最大 5 件補完）と上限超過時リンク（`ShowAllPlaylistsSidebarButton`：「すべて表示...（他 N 件）」）を配置する。
  - 「機器転送」は `IsDeviceConnected == true` のときのみ表示し、未接続時は `Visibility="Collapsed"`。
  - 最下部に「設定」ボタン（`SettingsSidebarButton`）を固定配置する。
- **状態スタイル**:
  - **Normal**: 背景 `Transparent`、`StateOverlay` 透明、文字・アイコン `TextForegroundBrush`、左端アクセントバー `Opacity="0"`。
  - **Hover（非選択時）**: `StateOverlay` へ `StateHoverOverlayBrush` を重ね掛け（設定ボタン・小型アクションボタン・「すべて表示...」リンクは前景も `NeonCyanBrush`）。
  - **Selected（`IsChecked == true` / 子項目 `IsSelected == true`）**: `StateOverlay` へ `StateSelectedOverlayBrush` を重ね掛け、左端縦バー `NeonCyanBrush`（親 `4px` / 子 `3px`、`Opacity="1"`）、文字・アイコン `NeonCyanBrush`。なお「アルバム」項目は `IsAlbumsSectionActive`（`OneWay`）へバインドし、`ViewType.Albums` と `ViewType.AlbumDetail` の双方で選択状態を維持する。「プレイリスト」は展開中かつサイドバー表示中の子項目が選択されているとき（`IsSidebarPlaylistChildSelected == true`）、子項目側を主ハイライトとし、親行は控えめな左端アクセントバー（`Opacity="0.4"`）のみで示す。
  - **Pressed**: `StateOverlay` へ `StatePressedOverlayBrush` を重ね掛け（押下フィードバックを最優先）。
  - **ToolTip**: `DisplayMode == PinnedCollapsed` のときのみ親項目の `ToolTipService.IsEnabled="True"` とし、各項目名を表示する。子プレイリスト項目には常時プレイリスト名のツールチップを設定する。
  - **UIA アクセシビリティ（`AutomationProperties.Name`）**: 折りたたみ時・展開時のいずれの表示モードでも UI Automation ツリー上で画面名を一意に識別できるよう、全 10 個のナビゲーション `RadioButton`・下部「設定」ボタン（`SettingsSidebarButton`）・親行アクション（「新規プレイリスト作成」「プレイリスト一覧を開閉」）・各子プレイリスト項目（ピン留め有無と曲数を含む）・「すべて表示...（他 N 件）」リンクへ日本語の `AutomationProperties.Name` を設定する。

## 6. インタラクション

- **操作トリガー**:
  - 各ナビゲーション項目（および「プレイリスト」親行本体）クリックで `SwitchViewCommand` に該当 `ViewType` を渡して中央ワークスペースを切り替える。
  - 「プレイリスト」親行右端のシェブロンクリックで `ToggleSidebarPlaylistsExpandedCommand` を実行し、インデント子項目を開閉（`UiSettings.IsSidebarPlaylistsExpanded` に永続化）する。展開時に未読込であれば `PlaylistViewModel.EnsurePlaylistsLoadedAsync()` を開始する。
  - 「プレイリスト」親行ホバー時の「＋」クリックで `CreatePlaylistFromSidebarCommand` を実行し、プレイリスト一覧画面へ遷移したうえで新規作成ダイアログを開く。
  - 子プレイリスト項目クリックで `OpenPlaylistFromSidebarCommand` を実行し、`ViewType.Playlists` へ遷移したうえで該当プレイリストを直接選択表示する。上限超過時の「すべて表示...（他 N 件）」クリックで一覧画面へ遷移する。
  - 子プレイリスト項目の右クリックメニューから「開く」および「ピン留め／ピン留めを解除」（`TogglePinPlaylistCommand` → `UiSettings.PinnedPlaylistIds` へ即時永続化・一覧画面とも状態同期）を実行可能。
  - 最下部の設定ボタンクリックで `ShowSettingsCommand` を実行し `SettingsDialog` を開く。
  - 表示モードはタイトルバーのサイドバー固定トグル（`ToggleSidebarPinCommand`）、上部 `表示` メニューのサブメニュー（`SetSidebarModeCommand`）、コマンドパレットから切替可能。
