# 全体レイアウト・ペイン構成 UI仕様書

- **対応する原典（Canon）**: [プロジェクト憲法](../../../原典/共通/00_プロジェクト憲法.md) / [楽曲再生・再生制御 原典](../../../原典/機能要件/01_楽曲再生・再生制御.md) / [設定・カスタマイズ 原典](../../../原典/機能要件/10_設定・カスタマイズ.md)
- **実装ファイル**: `MainWindow.xaml` / `MainWindow.xaml.cs` / `MainViewModel.cs` / `BreadcrumbBarView.xaml` / `BreadcrumbBarViewModel.cs` / `StatusBarView.xaml` / `StatusBarViewModel.cs`

## 1. 概要

Audio Effector のメインウィンドウ（`MainWindow`）全体のペイン構造・オーバーレイ層、および右側情報パネルの開閉・表示サイズ切り替え（最大化／コンパクト＋下部 3 タブ拡張領域）を定義します。
主要な表示対象は `Track`・`Album`・`UserPlaylist`・`PlayQueue`・`Device` であり、`DataContext` には `MainViewModel` を使用します。`MainViewModel` が保持する共通 `IUndoRedoService` は DI 経路・非 DI フォールバック経路の双方で `LibraryViewModel` / `SmartTagsViewModel` 等と共有し、LRC 手動編集パネル表示中のみ `LrcGeneratorViewModel.LocalUndoRedoService` へ自動ルーティングしてタイトルバー「編集」メニュー・ショートカットへ反映します。

## 2. 画面イメージ（ASCII モックアップ）

```text
【基本構成：右パネル閉状態（初期状態 IsRightPanelOpen=False）】
+----------------------------------------------------------------------------------------------------------+
| [♪] ファイル 編集 再生 表示 ウィンドウ ツール ヘルプ [ 🔍 AudioEffector を検索... Ctrl+K ] [● EQ][↻] [◧][⬓][◨][☰][_][口][X] | <- タイトルバー (36px)
+----+-----------------------------------------------------------------------------------------------------+
|    | [Art] Title / Artist   [🔀] [|<] [ ▶ ] [>|] [🔁] [≡]   01:23 ======O======= 03:45           [🔊]    | <- 上部コンパクトプレイヤー (60px)
|    +-----------------------------------------------------------------------------------------------------+
| [=]| パンくずリスト (28px: アルバム > アルバム名 ▾)                                                      |
| [♪]+-----------------------------------------------------------------------------------------------------+
| [◎]|                                                                                                  [<|| <- 右パネル開閉ノッチタブ (18→24×68px オーバーレイ)
| [👤]| 中央ワークスペース (CachedViewHost: 12画面切替 / 共通タブ背景レイヤー連動 / 右端まで隙間なく表示)   |
| [📁]|                                                                    [トースト通知 ZIndex=60]        |
| ... |                                                                                                    |
| [⚙]+-----------------------------------------------------------------------------------------------------+
|    | [▲] スペクトラムアナライザ (ハンドル 22px / 展開時 140px)                                           |
+----+-----------------------------------------------------------------------------------------------------+
| Playing | 1,234 曲 / 98 アルバム | EQ: Flat             | [Hi-Res] FLAC 96kHz/24bit | 📱 Walkman | MCP  | <- 下部ステータスバー (24px)
+----------------------------------------------------------------------------------------------------------+
  ^ 左サイドバー (50px / 展開時 200px, ZIndex=10)        ※Row 1..2 右端に再生キューオーバーレイ (360px, ZIndex=30)

【右側情報パネル開状態（IsRightPanelOpen=True）：最大化表示（通常幅 / 狭幅） vs コンパクト表示】
┌─ 最大化・通常幅（右ペイン幅 ≧ 580px復帰 / 初期 2 列）─────────┐ ┌─ コンパクト表示モード（IsAlbumViewMaximized=False）───────┐
│                                                      [🗗]     │ │ [Art 50] Title / Artist  [Hi-Res] FLAC 96kHz/24bit  [🗖] │
│ +-------------------------+ +-------------------------------+ │ │ [🔀][|<][▶][>|][🔁][≡] 01:23 ===O=== 04:03      [+][★]  │
│ | [Art 260/330px ベゼル]  | | Playlist: Album    14 Tracks  | │ +---------------------------------------------------------+
│ | Album Title / Artist    | |-------------------------------| │ |       歌詞        |    ダッシュボード    |     タグ     |
│ | [Hi-Res] FLAC 96/24     | | 01. Track 01            03:45 | │ +===================+----------------------+--------------+
│ | +---------------------+ | | ▶   Current Track       04:03 | │ | 下部拡張領域 (Grid.Row="1"):                            |
│ | | Track Title [+][★][≡]| | | 03. Track 03            03:55 | │ | LyricsView / LrcGeneratorView /                         |
│ | | [🔀][|<][▶][>|][🔁]  | | | ...                           | │ | ListeningStatsView / SmartTagsView を排他表示           |
│ | | ======O====== 01/04 | | |                               | │ |                                                         |
│ | +---------------------+ | +-------------------------------+ │ |                                                         |
└───────────────────────────┴───────────────────────────────────┘ └─────────────────────────────────────────────────────────┘
┌─ 最大化・狭幅（右ペイン幅 < 560px 遷移 / 縦 1 列自動切替）────┐
│                                                      [🗗]     │
│ [Art 80] Album Title / Artist / [Hi-Res] FLAC 96kHz/24bit     │
│ +-----------------------------------------------------------+ │
│ | Track Title                                  [≡][+][★]    | │
│ |             [🔀] [|<] [ ▶ 34px ] [>|] [🔁]                | │
│ | ==================O==================  01:23 / 04:03      | │
│ +-----------------------------------------------------------+ │
│ +-----------------------------------------------------------+ │
│ | Playlist: Album                                14 Tracks  | │
│ |-----------------------------------------------------------| │
│ | 01. Track 01                                        03:45 | │
│ | ▶   Current Track                                   04:03 | │
│ +-----------------------------------------------------------+ │
└───────────────────────────────────────────────────────────────┘
```

## 3. 画面配置とペインレイアウト

- **配置位置**: アプリケーションのルートウィンドウ（`MainWindow`、初期サイズ `1000×650` DIP、`WindowStartupLocation="CenterScreen"`、`Topmost` は `IsAlwaysOnTop` と連動）。
- **ルート 3 行構成**:
  - `Row 0 (Auto)`: カスタムタイトルバー `TitleBarView`（高さ `36px`、`WindowChrome.CaptionHeight="36"`、`ResizeBorderThickness="6"`）。
  - `Row 1 (*)`: メインクライアント領域（左サイドバー `Panel.ZIndex="10"`、本文ルート `MainWorkspaceRootGrid`、フォーカスモード解除フロートボタン `Panel.ZIndex="40"`、右下トースト通知オーバーレイ `Panel.ZIndex="60"`）。
  - `Row 2 (Auto)`: IDE 風下部ステータスバー `StatusBarView`（高さ `24px`、`IsStatusBarVisible` で表示切替）。
  - ルート全域（`Row 0..2`, `Panel.ZIndex="100"`）に `CommandPaletteOverlayView` を配置する。
- **本文ルート（`MainWorkspaceRootGrid`）**:
  - 左余白は `IsSidebarPinned`（`SidebarDisplayMode.PinnedExpanded` 時のみ `true`）に応じて `50px` / `200px` を切り替える。
  - 3 行構成：`Row 0 (Auto)` 上部コンパクトプレイヤー（通常高 `60px`／右パネル開時 `0px`）、`Row 1 (*)` メインコンテンツペイン `MainContentPaneGrid`、`Row 2 (Auto)` 下部スペクトラムドロワー `SpectrumAnalyzerDrawerView`（ハンドル `22px`＋展開時 `140px`）。
  - 右端再生キューホスト `PlayQueueSidePanelHost`（幅 `360px`, `HorizontalAlignment="Right"`, `ClipToBounds="True"`, `Panel.ZIndex="30"`）は `MainWorkspaceRootGrid` 内の `Row 1..2`（`Grid.Row="1" Grid.RowSpan="2"`）に配置し、通常表示時は上部コンパクトプレイヤー（高さ `60px`）の下から、右パネル開時は Top Bar 高 `0px` のため全高オーバーレイで表示する（`MainViewModel` 経由で `RemainingUserQueueCount` / `RemainingAlbumQueueCount` / `TotalPlayQueueCount` の実残り総曲数と同期する）。
  - 共通タブ背景レイヤー（`WorkspaceBackgroundBase` および `TabBackgroundLayer`）は `Row 1..2`（`Grid.RowSpan="2"`, `Panel.ZIndex="0"`）へ配置し、`MainContentPaneGrid` 側のみ半透明オーバーレイ `TabBackgroundOverlay`（`Opacity="0.45"`）を重ねて中央ペインと下部スペクトラムの背景を連続表示する。
- **中央 3 列と右側情報パネル（`MainContentPaneGrid`）**:
  - `Column 0 (1*, MinWidth="200")`: 左ワークスペース `LeftPaneGrid`（`Row 0` パンくずリスト `BreadcrumbBarView` 高 `28px`、`Row 2` `CachedViewHost`、`Row 0..2` 読込中オーバーレイ）。
  - `Column 1 (Auto)`: 右パネル閉時は幅 `0px`、開時は `1px` 縦区切り線（`MainContentSeparatorBorder`）のみの幅 `1px` とし、`LeftPaneGrid`（パンくずリスト・ワークスペース）が画面右端／中央境界線まで隙間なく密着する構成とする。開閉ノッチタブ `RightPanelToggleButton`（高さ `68px`・通常幅 `18px` → ホバー時 `24px`、外枠コンテナ幅 `24px`, `Panel.ZIndex="10"`）は列幅を占有しないオーバーレイ配置（閉時 `HorizontalAlignment="Right"`, `Margin="-24,0,0,0"` で右端から左側へ飛び出し / 開時 `HorizontalAlignment="Left"`, `Margin="1,0,-24,0"` で中央セパレーターから右側へ飛び出し）とし、開閉アニメーション中およびホバー拡幅時も列幅変化やクリッピング崩れなく境界位置へ追従する（`GridSplitter` による手動リサイズは非採用）。
  - `Column 2 (1* / 0*)`: 右側情報パネル `RightPaneGrid`（初期状態 `IsRightPanelOpen = false` の閉状態）。内部は 2 行構成で、最大化時（`IsAlbumViewMaximized = true`、初期）は `Row 0: 1*` / `Row 1: 0*`、コンパクト時（`IsAlbumViewMaximized = false`）は `Row 0: Auto` / `Row 1: 1*` とする。
  - **右側最大化時のレスポンシブ 2 カラム／縦 1 列切替**: 通常幅では左カラム幅が `SpectrumAnalyzer.IsSpectrumVisible == true` 時に `340px`（アート `260×260px`）、非表示時に `380px`（アート `330×330px`）へ伸縮し、右カラム（`*`）に収録曲リストコンテナを配置する。右ペイン実幅が `560px` 未満の狭幅状態（既定 `1000×650` 表示時を含む）では自動で縦 1 列レイアウトへ切り替わり（上段: フル幅のコンパクトアートサムネイル `80×80px`＋アルバム情報＋コンパクト Player Pod、下段: フル幅の収録曲リストコンテナ）、`580px` 以上へ広がると従来の横 2 列レイアウトへ復帰する（`20px` ヒステリシス）。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **透過対象サーフェス**: 上部コンパクトプレイヤー（`SurfacePanelBrush`）、右側パネル開閉ノッチタブ（`RightPanelToggleButton`: `SurfacePanelBrush` / `SurfacePanelBorderBrush`）、右側パネル右上サイズ切替ボタン（`AlbumViewSizeModeButton`: `SurfacePanelBrush` / `SurfacePanelBorderBrush`）、右側最大化時の Player Pod カードおよび収録曲コンテナ・アートベゼル（`MetallicCardBackgroundBrush` / `MetallicCardBorderBrush`）。`LeftPaneGrid` / `RightPaneGrid` / `RightExtensionAreaGrid` は `Transparent` として共通タブ背景を透過させる。
  - **不透明維持サーフェス**: ルート背景（`WindowBackgroundBrush`）、背面ベース（`WorkspaceBackgroundBase`: `PanelBackgroundBrush`）、左サイドバー（`PanelBackgroundBrush` / `BorderBrush`）、タイトルバー・ステータスバー、フォーカスモード解除ボタン（`TitleBarDropdownBackgroundBrush` / `TitleBarDropdownBorderBrush`）、トースト通知カード（`ControlBackgroundBrush` / `BorderBrush`）。
- **主要カラートークン**:
  - `WindowBackgroundBrush`（ルート背景、`TabBackgroundOverlay` 暗幕 `Opacity="0.45"`）
  - `PanelBackgroundBrush`（背面ベース、トーストアイコン円形バッジ背景）
  - `MetallicCardBackgroundBrush` / `MetallicCardBorderBrush` / `MetallicFrameOuterEdgeBrush` / `MetallicFrameInnerEdgeBrush`（右側メタリックカード・7px アートベゼル）
  - `NeonCyanBrush` / `AlwaysNeonCyanBrush`（開閉ノッチタブのホバー時枠線・シェブロン・グリップライン強調、再生中曲名・アイコン、フォーカス枠、読込中テキスト）
  - `TextForegroundBrush` / `SecondaryTextForegroundBrush` / `MutedTextForegroundBrush` / `InverseTextForegroundBrush`（見出し・本文・補足・反転文字）
  - `ZebraOddBackgroundBrush`（右側収録曲リスト奇数行ゼブラ）
  - `AccentHoverBackgroundBrush` / `AccentSelectedBackgroundBrush`（右側収録曲行ホバー・再生中背景）
  - `HiResBadgeBrush`（音質ラベル前景）、`OverlayBackdropBrush`（読込中オーバーレイ暗幕・大判アルバムアートホバー暗幕）、`OverlaySurfaceBrush` / `OverlayForegroundBrush` / `OverlayBorderBrush`（大判アルバムアート下部クイックアクションドックの背景・前景・枠線・ボタンホバー強調）
  - `StateHoverOverlayBrush` / `StatePressedOverlayBrush`（右パネル開閉ハンドル、`AlbumViewSizeModeButton`、`ZenModeExitButton`、`ToastCloseButton`、パンくずバーのセグメント／シェブロンボタン内 `StateOverlay` のホバー・押下重ね掛け）
  - `SuccessBrush` / `WarningBrush` / `DangerBrush`（トースト通知種別アクセント）
- **共通コントロールスタイル・リソース**:
  - `PlayPauseButtonStyle`（上部コンパクトプレイヤー・右側拡大 Player Pod・右側拡大大判アルバムアートオーバーレイ・右側コンパクトの再生／一時停止ボタン）
  - `AlbumArtQuickActionButtonStyle`（`MainWindow.xaml` 定義：大判アルバムアートホバー下部ドックの `歌詞` / `統計` / `タグ` 3 ボタン）
  - `UnderlineTabButtonStyle`（右側下部 3 タブバー `歌詞` / `ダッシュボード` / `タグ`）
  - `FormatBadgeBorderStyle`（音質ラベルバッジ）
  - `NeonSliderStyle`（上部コンパクトプレイヤー・右側最大化／コンパクトシークバー）
  - `AlbumArtDropShadowEffect` / `CardDropShadowEffect`（右側アートベゼル・Player Pod・収録曲カード）
- **アイコン・背景アセット**: ウィンドウアイコンは `AudioEffector.ico`、既定カバー／フォールバック背景は `default_now_playing_bg.png`（`1152×864`、凍結済みインスタンスを `MainViewModel` 経由でミニプレイヤーとも共有再利用）を使用する。ペイン／タブ操作アイコンは `Presentation/Themes/Icons.xaml`（`IconDescription`, `IconInsertChart`, `IconLabel`, `IconFullscreenExit` 等）を参照する（右パネル開閉シェブロンと拡大縮小対角矢印は整数グリッド自作プリミティブを維持）。

## 5. 構成要素と状態表現

- **パンくずリスト（`BreadcrumbBarView`）**: `LeftPaneGrid` の `Row 0` に配置し、現在ビュー・階層パス・兄弟切替ドロップダウンを表示（`BreadcrumbSegmentButtonStyle` / `BreadcrumbChevronButtonStyle` は `StateOverlay` へ `StateHoverOverlayBrush` / `StatePressedOverlayBrush` / ドロップダウン開時 `TitleBarActiveIndicatorBrush` を重ね掛け、`BreadcrumbRootBorder` およびドロップダウン外枠は不透明維持）。イコライザー画面ではバンド／プリアンプ手動変更による未保存編集時に末尾を「カスタム」表示とし兄弟ドロップダウンの保存済み項目ハイライトを解除して同一プリセット再選択を可能にするほか、適用中カスタムプリセット削除時は下部プリセット `ComboBox`・ステータスバーと揃えて `Flat` 表示へ同期する。`BreadcrumbItemViewModel` / `BreadcrumbSiblingItemViewModel` は `ToString()` で `Label` を返し、UIA 項目コンテナ上でクラス名ではなく表示ラベルを露出させる。左サイドバーの各ナビゲーション項目・設定ボタン、および上部プレイヤーバー・右側パネルの主要操作ボタンにも日本語の `AutomationProperties.Name` を設定し、UIA ツリー上で一意に識別可能とする。`IsBreadcrumbVisible == false` で `Visibility="Collapsed"`。
- **読込中オーバーレイ**: `IsMainLoadingOverlayVisible == true`（`IsLoading == true` かつ `CurrentViewType != ViewType.Folders`）のとき `OverlayBackdropBrush` 上に `LOADING...` を表示。
- **右側パネル開閉ノッチタブ（`RightPanelToggleButton`）**: `IsRightPanelOpen` に双方向バインドし、`Panel.ZIndex="10"` でレイアウト幅を消費しないオーバーレイ配置とする（`SurfacePanelBrush` 背景・`SurfacePanelBorderBrush` 1px 枠線、高さ `68px`・通常幅 `18px` → ホバー時 `24px` 拡幅、`SnapsToDevicePixels="True"` / `UseLayoutRounding="True"`、非ホバー余白部は `Background="{x:Null}"` によりヒットテスト透過）。閉状態（`False`）は縦区切り線 `Collapsed`（`Column 1` 幅 `0px`）かつウィンドウ右端から左側へ飛び出すノッチ型（左向きシェブロン `<`＋上下 `2×10px` グリップライン、外枠 `CornerRadius="12,0,0,12"`・`BorderThickness="1,1,0,1"`、内部 `StateOverlay` 角丸 `11,0,0,11`）、開状態（`True`）は縦区切り線 `Visible`（`Column 1` 幅 `1px`）かつ中央セパレーター右端から右側へ飛び出すノッチ型（右向きシェブロン `>`＋上下グリップライン、外枠 `CornerRadius="0,12,12,0"`・`BorderThickness="0,1,1,1"`、内部 `StateOverlay` 角丸 `0,11,11,0"`）へ切り替わる。通常時のシェブロンは `SecondaryTextForegroundBrush`・グリップラインは `MutedTextForegroundBrush`（`Opacity="0.55"`）、ホバー時は `HandleBorder` を飛び出し方向へ `18px → 24px` へ拡幅しつつ `StateOverlay`（`IsHitTestVisible="False"`）へ `StateHoverOverlayBrush` を重ね、枠線・シェブロン・グリップライン（`Opacity="0.75"`）を `NeonCyanBrush` へ強調する。押下時は `StatePressedOverlayBrush`、キーボードフォーカス時は枠線を `NeonCyanBrush` へ変化させる。
- **右側パネル右上サイズ切替ボタン（`AlbumViewSizeModeButton`, `32×32px`）**: 右上余白 `Margin="0,5,15,0"` に配置し、最大化ビュー（上余白 `42px`）のプレイリストカード上辺との間に `5px` のクリアランスを確保した拡大／縮小の単一サーフェスボタン（`ToggleAlbumViewSizeModeCommand`、`CornerRadius="8"`、`SurfacePanelBrush` 背景、`SurfacePanelBorderBrush` 1px 枠線、内部 `StateOverlay` 角丸 `7px`・`IsHitTestVisible="False"`）。`16×16px` 整数グリッド完全対称の対角 2 方向矢印（`SnapsToDevicePixels="True"` / `UseLayoutRounding="True"`）を表示し、最大化時は内向き縮小アイコン、コンパクト時は外向き拡大アイコンへ切り替える。通常時のアイコン色は `TextForegroundBrush`、ホバー時は `StateOverlay` へ `StateHoverOverlayBrush` を重ねつつ枠線とアイコンを `NeonCyanBrush`、押下時は `StatePressedOverlayBrush`、キーボードフォーカス時は枠線を `NeonCyanBrush` へ変化させる。楽曲未再生時は無効化（`Opacity="0.4"`, `Cursor="Arrow"`, ツールチップ「楽曲を再生すると拡張パネルを開けます」）。
- **右側パネル（最大化表示 `IsAlbumViewMaximized = True`）**:
  - 通常幅（横 2 列）左カラム: 7px メタリックベゼル付き大判アルバムアート（`ExpandedAlbumArtFrameBorder`：非ホバー時および未再生時はアートワークのみ表示しオーバーレイ `ExpandedAlbumArtOverlayGrid` は `Collapsed`。`HasCurrentTrack == true` でのホバー時は暗幕＋中央 `56×56px` `PlayPauseButtonStyle`＋下部 3 ボタン `歌詞` / `統計` / `タグ` のクイックアクションドックを表示し、右クリックで 9 項目コンテキストメニュー `ExpandedAlbumArtContextMenu` を開く。未再生時は全項目を非活性ガード）、`PlaybackListName` / `PlaybackListSubtitle`（`MarqueeTextBlock`）、音質バッジ・詳細、Player Pod（曲名 `MarqueeTextBlock`、キュー／プレイリスト追加／お気に入り星ボタン、シャッフル・前・`48×48px` 円形再生/一時停止・次・リピート、`NowPlayingSeekSlider`、経過／総時間）。
  - 通常幅（横 2 列）右カラム: ヘッダー（`Playlist: {PlaybackListName}` と `{TotalPlaybackListCount} Tracks`、0 件時は件数非表示）および収録曲リスト `PlaybackListBox`（`PlaybackListTrackItems`：最大 100 曲のスライディングウィンドウ表示・再生進行や削除に連動して自動補充、0 件時は空状態「プレイリストは空です」を表示）。各行は左端に表示連番 `PlaybackListNumber`（`TrackItemViewModel.IsPlaying` かつ `IsAudioPlaying == true` で `▶`、`IsPlaying` かつ `IsAudioPlaying == false` で `⏸` を親 `Window` 参照なしに直接バインド表示）、中央に曲名（`MarqueeTextBlock`）、右端に再生時間を配置し、奇数行ゼブラ（`IsPlaybackListOddRow`）・ホバー時 `AccentHoverBackgroundBrush`・再生中 `AccentSelectedBackgroundBrush` ＋曲名 `NeonCyanBrush` を適用する。
  - 狭幅（縦 1 列、右ペイン幅 `< 560px` 遷移・`>= 580px` 復帰）: 上段に `80×80px` のコンパクトアートサムネイル（`Padding="4"`, `CornerRadius="8"`、ホバー時中央再生／一時停止ボタンを `36×36px` へ縮小し下部クイックアクションドックは `Collapsed`）とアルバム情報（`Header2` / `Caption` スケール）、その直下に曲名（`Body` スケール）と右寄せクイック操作を同一行にまとめたコンパクト Player Pod（中央再生／一時停止ボタン `34×34px`）を配置し、下段にフル幅の `Playlist:` カード（トラック数右端余白を除去し、空状態余白を縮小）を配置する。
- **右側パネル（コンパクト表示 `IsAlbumViewMaximized = False`）**:
  - 上部プレイヤー行: `50×50px` サムネイル、曲名・アーティスト（`MarqueeTextBlock`、右上ボタン回避の右余白 `38px`）、音質バッジ、再生制御 6 ボタン、中央 `CompactSeekSlider`、右端にプレイリスト追加・お気に入り星ボタン。
  - 下部拡張領域（`RightExtensionAreaGrid`）: `UnderlineTabButtonStyle` による 3 タブバー（`歌詞` / `ダッシュボード` / `タグ`）の下に `LyricsView`・`LrcGeneratorView`・`ListeningStatsView`・`SmartTagsView` を排他表示する。
- **下部ステータスバー（`StatusBarView`）**: 左に再生状態・ライブラリ規模サマリ・EQ 状態＆プリセット名（バイパス時は `EQ: OFF`、保存済みプリセット〔組み込み・カスタム問わず〕選択かつ未保存変更なし時は `EQ: <プリセット名>`、未選択または未保存編集時は `EQ: Custom`、ツールチップにも同名称を反映）、右に音源フォーマット＆音質バッジ・接続中機器（接続時のみ）・MCP 稼働状態を表示。`IsStatusBarVisible == false` で `Collapsed`。
- **フォーカスモード解除ボタン（`ZenModeExitButton`）**: `IsZenMode == true` 時のみクライアント右上（`Panel.ZIndex="40"`）に表示。右パネル開時は右余白を `52px` へ広げてサイズ切替ボタンと重ならない位置へ調整する。ホバー／押下時は `ExitPillBorder` 内 `StateOverlay`（角丸 `13px`・`IsHitTestVisible="False"`）へ `StateHoverOverlayBrush` / `StatePressedOverlayBrush` を重ね掛けし、`NeonCyanBrush` 枠線と不透明度（`1.0` / `0.95`）を連動させる。
- **トースト通知オーバーレイ（`ToastOverlayHost`）**: クライアント右下（`Panel.ZIndex="60"`）に幅 `320px` の不透明カードを最大 3 件積載（`ToastCloseButton` のホバー／押下は `StateOverlay` へ `StateHoverOverlayBrush` / `StatePressedOverlayBrush`）。通知 0 件時は `Collapsed` かつ `IsHitTestVisible="False"`。`SpectrumAnalyzer.IsSpectrumVisible` と `IsPlayQueuePanelOpen` に応じて右・下マージンを 4 段階で自動調整する。
- **ヘルプ表示方針**: 再生ボタン・開閉ノッチタブ・拡大／縮小切替等の基本操作は操作密度と視認性を優先し、`MainWindow` 自体には `HelpInfoButton`（`？` アイコン）を配置せず `ToolTip` 主体で案内する。詳細ヘルプは各専門画面・ダイアログ（イコライザー・歌詞／LRC・機器転送・設定・スマートタグ・統計・再生キュー・ライブラリ各画面等）へ厳選配置する。

## 6. インタラクション

- **右側パネル開閉**: 開閉ハンドル・タイトルバーボタン・メニューから `IsRightPanelOpen` を切り替えると、右側パネルと連動して上部コンパクトプレイヤーの表示状態が切り替わる。共通タブ背景は親 `Grid` に配置されているため、開閉中も縮尺変化や途切れを生じない。
- **右側パネルサイズ切替・レスポンシブ自動切替・大判アルバムアート操作・収録曲操作**: 右上サイズ切替ボタンで最大化／コンパクトを排他切替する（通常幅でのスペクトラム開閉時は左カラム幅・アート寸法が連動追従）。ウィンドウリサイズやペイン開閉で右ペイン実幅が `560px` 未満になると縦 1 列レイアウトへ、`580px` 以上へ戻ると横 2 列レイアウトへ自動で切り替わる。大判アルバムアート上では、ホバー時の中央ボタンまたはジャケット余白左クリックで再生／一時停止（Player Pod と即時同期）、通常幅では下部 3 ボタン（`歌詞` / `統計` / `タグ`）で対応する右側拡張タブへ 1 クリック遷移（背景ボタンと兄弟配置のため再生/一時停止を誤発火しない）、右クリックメニューから再生/一時停止（`IsPlaying` 連動文言）・歌詞表示・ダッシュボード表示・タグ表示・LRC エディタ・お気に入り追加/解除（`CurrentTrackItem.IsFavorite` 連動文言）・プレイリスト追加・プロパティ・ファイルの場所を開くを現在再生中楽曲に対して実行できる。右側収録曲行のクリックで再生／一時停止を切り替え、右クリックメニューから再生・キュー追加・お気に入り・プレイリスト追加・ダッシュボード／タグ／LRC エディタ直接遷移・プロパティ・ファイルの場所を開く・削除を実行できる。
- **フォーカスモード・レイアウトプリセット**: 上部メニューまたはコマンドパレットからフォーカスモード（Zen Mode）およびレイアウトプリセット（`Listening` / `Editing` / `Default`）を適用可能。Zen Mode 中は解除フロートボタンまたは `Esc` で開始前レイアウトへ復帰する（ただし開状態の `HelpInfoButton` ポップアップ・メニュー・ドロップダウン等がフォーカスを保持している間は、そちらのクローズを優先し Zen Mode 解除を抑止する）。
- **ウィンドウ状態・ショートカット・外部イベント**: `Ctrl+K` / `Ctrl+Shift+P` によるコマンドパレット起動（`cmd:undo` / `cmd:redo`、`cmd:show-about` / `cmd:show-shortcuts` により実行・起動可能。`cmd:nav-device-sync` は機器接続時 `IsDeviceConnected == true` のみ表示・実行可）、`Ctrl+Z` / `Ctrl+Y`（`Ctrl+Shift+Z`）による標準 Undo / Redo（文字入力欄・IME・パレット・モーダル表示中は横取りせず、ローカルスコーププロバイダ委譲に対応）、`F5` による手動画面リフレッシュ（文字入力中・IME 変換中・パレット開時・オーバーレイ表示中は抑止）、カスタムショートカット・ハードウェアメディアキーおよびグローバルホットキー（`WM_HOTKEY` / `IGlobalHotkeyManager`、終了時解放およびアクティブ時二重発火抑止付き）処理、USB/MTP デバイス着脱通知（`WM_DEVICECHANGE`）、アルバム一覧空状態（`Library.FolderScanRequested`）からの `ScanFolderFromMenu()` 遷移連携、最小化時のミニプレイヤー遷移、処理中・未保存時の終了確認ガードを統合制御する。
