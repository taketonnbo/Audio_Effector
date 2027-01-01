# ミニプレイヤー UI仕様書

- **対応する原典（Canon）**: [楽曲再生・再生制御 原典](../../../原典/機能要件/01_楽曲再生・再生制御.md) / [設定・カスタマイズ 原典](../../../原典/機能要件/10_設定・カスタマイズ.md)
- **実装ファイル**: `MiniPlayerWindow.xaml` / `MiniPlayerWindow.xaml.cs` / `MainViewModel.cs`

## 1. 概要

メインウィンドウを最小化した状態（または `--mini-player` 起動・メニュー切替時）にデスクトップ上へ常駐し、現在再生中の楽曲（`Track`）の情報確認・再生操作・一体型再生キュー（`PlayQueue`）の開閉を提供する独立コンパクトウィンドウです。
`DataContext` には親 `MainWindow` と共有する `MainViewModel` を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
【横長デザイン (Standard): 通常 350×100px / キュー展開時 350×350px】
+-------------------------------------------------------------------+
| +-------+  Midnight City            [⏮] [ ⏯ ] [⏭] [☰] [⤢]        |
| | [Art] |  M83                      (28) (34)  (28)(26)(28)       |
| | 78x78 |                                                         |
| +-------+                                                         |
+-------------------------------------------------------------------+
| ☰ 再生キュー (12)                                        [🗑] [▲] | <- キュー展開時のみ連結表示
| [▶] Starboy / The Weeknd                                      [×] |
| [▶] Get Lucky / Daft Punk                                     [×] |
+-------------------------------------------------------------------+

【正方形デザイン (SquareAlbumArt): 通常 220×284px / キュー展開時 220×534px】
+---------------------------------------+
|                                 [⤢]   | <- 上部アート領域ホバー時のみ表示 (32x32 円形枠線付)
|        . - - - - - - - - - .          |
|      /     (Album Art)       \        | <- 回転ON時は丸い窓(184x184px)で時計回り回転
|     |   +-------------------+ |       |
|     |   |  [⏮]  [▶/⏸]  [⏭]  | |       | <- ホバー時のみ表示 (回転しない前面層)
|     |   +-------------------+ |       |
|      \                       /        |
|        ' - - - - - - - - - '          |
+---------------------------------------+
| Midnight City                         | <- 曲名 (MarqueeTextBlock)
| Hurry Up, We're Dreaming              | <- アルバム名 (MarqueeTextBlock)
| 01:23 ━━━━━━━━●──────────── 04:03     | <- 常時表示シークバー (SquareSeekSlider)
+---------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: 独立フレームレスウィンドウ（`WindowStyle="None"`, `AllowsTransparency="True"`, `ResizeMode="NoResize"`, 外枠角丸 `8px`・`BorderThickness="1"`）。前回終了座標（`UiSettings.MiniPlayerLeft` / `MiniPlayerTop`）を復元し、仮想スクリーン外の場合は画面内へ補正する。`Topmost` は `UiSettings.MiniPlayerTopmostBehavior` に連動する。
- **レイアウト構造（2 行 `Grid`：`Row 0 (Auto)` ヘッダー領域 `MiniPlayerHeaderHost`、`Row 1 (*)` 下部連結再生キュー領域 `QueueDrawerContainer`〔初期 `Collapsed`〕）**:
  - **横長デザイン（`Standard` / 既定）**: 幅 `350px`、高さ `100px`（キュー展開時 `350px`）。`StandardLayoutGrid`（高さ `98px`）内に `78×78px` アルバムアート、曲名・アーティスト、5 操作ボタン（`⏮` `28px` / `⏯` `34px` / `⏭` `28px` / `☰` `26px` / 拡大復帰 `StandardRestoreButton` `28px`〔16×16 対称ベクター `Path`〕）を横配置。
  - **正方形デザイン（`SquareAlbumArt`）**: 幅 `220px`、高さ `284px`（キュー展開時 `534px`）。`SquareLayoutGrid`（`218×282px`）を 2 行構成：
    - `Row 0 (218px)` 上部アート領域（`SquareArtAreaGrid`）：回転 ON 時は直径 `184×184px` の円形クリップ窓、回転 OFF 時は全面静止表示、前面にホバー時のみ表示される非回転オーバーレイ層（右上拡大復帰 `SquareRestoreButton` `32×32px`〔`CornerRadius="16"` 円形・1px 枠線付、16×16 対称ベクター `Path`〕＋中央カプセル `⏮` / `▶・⏸` / `⏭`）。
    - `Row 1 (64px)` 下部情報＆シークドック（`SquareInfoDockGrid`）：曲名・アルバム名（フォールバック付）・シークバーと経過／総時間。
  - **下部連結キュー領域（`QueueDrawerContainer`）**: サブヘッダー（`再生キュー ({TotalPlayQueueCount})`・全クリア・格納 `▲`）および `MiniQueueListBox`（各行：再生・曲名/アーティスト・削除 `×`）。

## 4. 適用するデザインシステム要素

- **サーフェス区分**: 不透明維持サーフェス（ウィンドウ本体・下部ドック・連結キュー・コンテキストメニューのすべてを不透明維持）。
- **主要カラートークン**:
  - `WindowBackgroundBrush`（ウィンドウ背景・下部ドック背景・シークバーサム枠線）、`BorderBrush`（外枠・ドック境界線・円形窓枠線・シークバートラック）
  - `ControlBackgroundHighlightBrush`（アート読み込み失敗時の背面プレースホルダ背景〔非ホバー用途〕）
  - `StateHoverOverlayBrush` / `StatePressedOverlayBrush`（`IconButtonStyle`・`QueueActionButtonStyle`・`SquareOverlayRestoreButtonStyle`・連結キュー行 `QueueItemBorder` 内 `StateOverlay` のホバー・押下重ね掛け）
  - `OverlaySurfaceBrush` / `OverlayForegroundBrush` / `OverlayBorderBrush`（正方形アート上のホバー操作カプセル・拡大復帰ボタン `SquareRestoreButton` の背景／前景／1px 枠線）
  - `NeonCyanBrush` / `AlwaysNeonCyanBrush`（再生ボタン強調・展開中キューアイコン・シークバー進捗およびサム、`StandardRestoreButton` ホバー時アイコン強調〔`NeonCyanBrush`〕、`SquareRestoreButton` ホバー時枠線・アイコン強調〔`AlwaysNeonCyanBrush`〕）
  - `TextForegroundBrush`（曲名・通常アイコン）、`SecondaryTextForegroundBrush`（アーティスト・アルバム名）、`MutedTextForegroundBrush`（経過／総時間・既定画像未読込時の安全フォールバック `♫`）
  - `DangerBrush`（右クリックメニュー「削除」）
- **共通・ローカルスタイル**: 共通 `PlayPauseButtonStyle`（`CommonControlStyles.xaml` 定義：横長 `BarPlayPauseButton` `34×34px` および正方形 `SquarePlayPauseButton` `38×38px` へ `{DynamicResource}` 適用）、ローカル `IconButtonStyle`、`QueueActionButtonStyle`、`SquareOverlayIconButtonStyle`、`SquareOverlayRestoreButtonStyle`、`MiniPlayerSeekSliderStyle`（トラック高 `3px`, サム通常 `6px` / ホバー・ドラッグ時 `10px`）。
- **アイコンアセット**: `Presentation/Themes/Icons.xaml`（Google Material Symbols `Outlined`）から `IconFormatListBulleted`, `IconDelete`, `IconKeyboardArrowUp`, `IconPlayArrow`, `IconClose` を参照する（元に戻すボタンの `16×16` 対称対角矢印のみ整数グリッド自作プリミティブを維持）。

## 5. 構成要素と状態表現

- **アートワーク**: `MiniPlayerAlbumArtImage` を表示し、未設定・未再生時はメイン画面と同一の凍結済みデフォルトアート（`Assets/Images/default_now_playing_bg.png`、`MainViewModel.DefaultNowPlayingImage` を再利用し都度デコードを避ける）を Standard / Square（回転 ON / OFF 双方）に表示する。正方形レイアウト回転 ON 時は再生中にデフォルトアートも円形クリップ窓内で時計回り回転する（アートワーク付き楽曲では埋め込みアートワークを優先表示し、未設定・未選択へ戻るとデフォルトアートへ復帰する）。既定画像の読み込み失敗時や `PlayerControlViewModel` 単体バインド時のみ正方形背面の `♫` を最終安全フォールバックとして残す。
- **テキスト表示**: 横長では曲名（`14pt / Bold`）・アーティスト（`12pt`）が `MiniPlayerInfoArea` ホバー連動、正方形では曲名（`12.5pt / Bold`）・アルバム名（`11pt`, `AlbumDisplayFallbackConverter` 経由）が `SquareInfoDockGrid` ホバー連動の `MarqueeTextBlock` となる。
- **正方形オーバーレイ層（`SquareOverlayControlsLayer`）**: `SquareArtAreaGrid.IsMouseOver == true` のときのみ `Visible`（通常時 `Collapsed`）。全オーバーレイボタンは `Focusable="False"` としフォーカス残留による表示固定を防止する。
- **再生・一時停止ボタン（`BarPlayPauseButton` / `SquarePlayPauseButton`）**: 両モード共通で `PlayPauseButtonStyle` を適用し、`IsPlaying` に応じた `▶` / `⏸` ベクターアイコン切替、`IsPlaybackLoading` 連動の読み込み中スピナー・呼吸パルス、およびホバー拡大・押下縮小・再生開始リップルを提供する（横長モードは `NeonCyanBrush`、正方形ダークオーバーレイ上は `AlwaysNeonCyanBrush` を使用し、正方形モードは `Focusable="False"` とする）。
- **拡大（元に戻す）ボタン（`SquareRestoreButton` / `StandardRestoreButton`）**: 両モード共通で `16×16` 整数グリッド完全対称の対角 2 方向拡大矢印ベクター `Path`（`Stretch="None"`, `SnapsToDevicePixels="True"`, `UseLayoutRounding="True"`）を使用する。スクエアモードは `32×32px` の円形枠線付きサーフェス（`OverlaySurfaceBrush` 背景 + `OverlayBorderBrush` 1px 枠線 + `StateOverlay`、ホバー時は `AlwaysNeonCyanBrush` で枠線とアイコンを強調）、標準横長モードは `28×28px`（`IconButtonStyle`、通常 `TextForegroundBrush`、ホバー時は `NeonCyanBrush` でアイコンを強調）とする。
- **キュー開閉トグル・キュー行状態**: 横長ヘッダーの `☰` ボタンは `IsMiniPlayerQueueOpen == true` で `NeonCyanBrush` へ強調し、ツールチップを「再生キューを表示」／「再生キューを閉じる」へ切り替える。操作ボタン（`IconButtonStyle` / `QueueActionButtonStyle`）および連結キュー行（`QueueItemBorder`）は不透明サーフェス上に `StateOverlay`（`StateHoverOverlayBrush` / `StatePressedOverlayBrush`）を重ね掛けする。
- **UI オートメーション（UIA Name）露出**: 横長・正方形の各アイコンのみボタン（前/次曲、`BarPlayPauseButton` / `SquarePlayPauseButton`、`StandardRestoreButton` / `SquareRestoreButton`、キュー全クリア・閉じる・行再生・削除）へ `ToolTip` と一致する `AutomationProperties.Name` を付与する。横長ヘッダーの `ToggleQueueButton` は `IsMiniPlayerQueueOpen` に連動して `AutomationProperties.Name` も「再生キューを表示」／「再生キューを閉じる」へ切り替える。
- **ヘルプ表示方針**: 省スペースの常駐ミニウィンドウであるため `HelpInfoButton`（`？` アイコン）は配置せず、すべてのボタン説明は `ToolTip` のみで提供する。

## 6. インタラクション

- **移動・復帰・安全制御**:
  - ウィンドウ左ドラッグ（`DragMove()`）で一体型のまま自由移動する（`SquareSeekSlider` 上の操作時は `DragMove()` を抑止）。
  - 復帰ボタン（`⤢`）クリックまたは OS 最大化要求（`Win + ↑` / Aero Snap 等）時にメインウィンドウを正常復帰させてミニプレイヤーを閉じる。終了時に座標を永続化し `IsMiniPlayerQueueOpen` をリセットする。
- **シーク・ショートカット・右クリックメニュー**:
  - `SquareSeekSlider` は `SeekSliderInteractionController` と同等のクリック／ドラッグ排他シーク制御を行う。
  - メイン画面と同じカスタムショートカット（`PreviewKeyDown`）およびハードウェアメディアキー（`WM_APPCOMMAND`）を `WindowShortcutHandler` 経由で処理する（修飾キー状態との組み合わせ判定を含み、未割り当ての修飾キー併用時は標準メディアキーへフォールバックしない。グローバルショートカット有効時は `--mini-player` 直接起動時も非表示 `MainWindow` の HWND を確定してグローバルホットキーを稼働させ、`IGlobalHotkeyManager` 登録済みキーのアクティブ時二重発火を抑止する）。
  - 右クリックメニュー（両デザイン共通）：お気に入りに追加／解除、プレイリストに追加...、プロパティ表示（`TrackPropertiesDialog`）、ファイルの場所を開く、再生キューを表示／閉じる、削除。
