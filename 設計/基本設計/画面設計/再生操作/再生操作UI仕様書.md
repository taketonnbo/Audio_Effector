# 再生操作 UI仕様書

- **対応する原典（Canon）**: [楽曲再生・再生制御 原典](../../../原典/機能要件/01_楽曲再生・再生制御.md) / [再生キュー 原典](../../../原典/機能要件/02_再生キュー.md)
- **実装ファイル**: `MainWindow.xaml` / `MainWindow.xaml.cs` / `PlayerControlViewModel.cs` / `NowPlayingViewModel.cs` / `SeekSliderInteractionController.cs`

## 1. 概要

現在再生中の楽曲（`Track` / `CurrentTrackItem`）の再生・一時停止・前後トラック移動・シーク・シャッフル・リピート・ミュート・お気に入り・プレイリスト追加・再生キュー開閉を提供するメインウィンドウ内のプレイヤー操作 UI 仕様を定義します。
`DataContext` には `MainViewModel`（内部で `PlayerControlViewModel` / `NowPlayingViewModel` へ委譲）を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
【上部コンパクトプレイヤーバー：高さ 60px（右パネル閉状態 IsRightPanelOpen=False）】
+----------------------------------------------------------------------------------------------------------+
| [Art] Current Track Title            [🔀] [|<] [ ▶ ] [>|] [🔁] [≡]                                  [🔊] |
| (40)  Artist Name              01:23 ============O================== 03:45                               |
+----------------------------------------------------------------------------------------------------------+
  ^ 左列 (1*): アート+曲名/アーティスト    ^ 中央列 (Auto): 再生制御 + シークバー(400px)   ^ 右列 (1*): ミュート

【右側パネル Player Pod（右パネル開＋最大化時）】         【右側パネル コンパクトプレイヤー（右パネル開＋縮小時）】
+------------------------------------+                     +----------------------------------------------------------+
| Midnight City                      |                     | [Art 50] Midnight City / Artist  [Hi-Res] FLAC 96/24 [🗖]|
|                        [≡] [+] [★] |                     | [🔀][|<][▶][>|][🔁][≡]  01:23 ===O=== 04:03     [+] [★] |
|   [🔀]  [|<]  [ ▶ ]  [>|]  [🔁]    |                     +----------------------------------------------------------+
|              (48x48)               |
|   =============O===============    |
|   01:23                   04:03    |
+------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow` 内の 3 箇所（排他表示）：
  1. **上部コンパクトプレイヤーバー**（`MainWorkspaceRootGrid` の `Row 0`）：右パネル閉状態（`IsRightPanelOpen == false`）で高さ `60px` 表示。3 列（`1*` / `Auto` / `1*`）構成で、左列に `40×40px` アート＋曲名・アーティスト、中央列に再生操作 6 ボタン＋幅 `400px` シークバー（`TopSeekSlider`）、右列にミュート切替ボタンを配置する。
  2. **右側最大化 Player Pod**（`RightPaneGrid` 左カラム `Row 2`）：右パネル開＋最大化時（`IsAlbumViewMaximized == true`）に表示。5 行構成（曲名、クイックアクション 3 ボタン、再生制御 5 ボタン、`NowPlayingSeekSlider`、経過／総時間）。
  3. **右側コンパクトプレイヤー**（`RightPaneGrid` `Row 0`）：右パネル開＋縮小時（`IsAlbumViewMaximized == false`）に表示。2 行構成（`50×50px` サムネイル＋曲名・アーティスト・音質バッジ、左 6 ボタン＋中央 `CompactSeekSlider`＋右 2 ボタン）。
- ※音量スライダーはメインウィンドウ再生バーには配置せず、イコライザー画面および設定ダイアログに配置する。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **透過対象サーフェス**: 上部コンパクトプレイヤーバー（`SurfacePanelBrush`）、右側 Player Pod（`MetallicCardBackgroundBrush` / `MetallicCardBorderBrush`、角丸 `12px`＋`CardDropShadowEffect`）。
  - **不透明維持サーフェス**: サムネイル枠背景（`ControlBackgroundBrush`）、操作ボタン・シークバー。
- **主要カラートークン**:
  - `NeonCyanBrush`（上部・最大化再生ボタン背景、右側コンパクト再生ボタン枠線、アクティブなシャッフル／リピート／お気に入り `★`、シークバー再生済みトラック・サム枠線、Player Pod 曲名。なお再生キュー開閉先の `PlayQueueSidePanel` も含め通常テーマ背景上の強調色はテーマ追従の `NeonCyanBrush` で統一する）
  - `InverseTextForegroundBrush`（`NeonCyanBrush` 塗り再生ボタン上の `▶` / `⏸` アイコン色）
  - `TextForegroundBrush`（曲名、通常時アイコン）、`SecondaryTextForegroundBrush`（アーティスト名）、`MutedTextForegroundBrush`（経過・総時間、非アクティブトグル、ミュート時スピーカーアイコン）
  - `ControlBackgroundHighlightBrush` / `BorderBrush` / `SliderThumbBrush`（`NeonSliderStyle` のシークバートラック背景〔非ホバー用途として維持〕・枠線・サム塗り）
- **スタイル**:
  - `PlayPauseButtonStyle`（`CommonControlStyles.xaml` 定義：上部バー・右側拡大 Player Pod・右側拡大大判アルバムアートオーバーレイ・右側コンパクトの全 4 箇所の再生／一時停止ボタンへ `{DynamicResource}` 適用）。
  - `NeonSliderStyle`（`MainWindow.xaml` 定義：ヒット領域 `MinHeight="18"`, レール高 `4px`, つまみヒット `16×16px`・視覚径 通常 `10px` / ホバー・ドラッグ時 `12px`, `IsMoveToPointEnabled="True"`）。
  - `FormatBadgeBorderStyle`（右側プレイヤーの音質ラベルバッジ）。
- **アイコンアセット**: `Presentation/Themes/Icons.xaml`（Google Material Symbols `Outlined`）から再生バー・Quick Actions 用の `IconPlayArrow`, `IconPause`, `IconSkipPrevious`, `IconSkipNext`, `IconShuffle`, `IconRepeat`, `IconVolumeUp`, `IconVolumeOff`, `IconFormatListBulleted`, `IconAdd`, `IconStar`（未登録）, `IconStarFilled`（登録済）, `IconMusicNote` を参照する（再生ボタン外周スピナー円弧は `StrokeThickness="2.5"` の自作プリミティブを維持）。

## 5. 構成要素と状態表現

- **曲情報表示**: `CurrentTrack.Title`・`CurrentTrack.Artist`（未再生時フォールバック `No Track` / `Unknown Artist`）へ `MarqueeTextBlock` を適用し、親コンテナホバーでループスクロール連動する。
- **再生ボタン（`TogglePlayPauseCommand` / `PlayPauseButtonStyle`）**:
  - 上部バー（`TopBarPlayPauseButton`）: `32×32px` 正円（`NeonCyanBrush` 塗り、`InverseTextForegroundBrush` アイコン）。
  - 右側 Player Pod（`ExpandedPlayPauseButton`）: `48×48px` 正円（`NeonCyanBrush` 塗り、`InverseTextForegroundBrush` アイコン）。
  - 右側拡大 大判アルバムアートオーバーレイ（`ExpandedAlbumArtPlayPauseButton`）: `56×56px` 正円（`NeonCyanBrush` 塗り、`InverseTextForegroundBrush` アイコン）。`HasCurrentTrack == true` かつホバー時のみ表示され、ジャケット余白の左クリック（`ExpandedAlbumArtBackdropPlayButton`）および大判アルバムアート右クリックメニューの「再生 / 一時停止」からも同一の `TogglePlayPauseCommand` を実行して Player Pod と即時同期する。
  - 右側コンパクト（`CompactPlayPauseButton`）: `30×30px` 正円枠線（`Transparent` 背景、`NeonCyanBrush` `1.5px` 枠線、`TextForegroundBrush` アイコン）。
  - いずれも `IsPlaying` に応じて `▶` / `⏸` アイコンを切り替え、`IsPlaybackLoading` 連動の読み込み中スピナー・呼吸パルスおよびホバー拡大／押下縮小／再生開始リップル（詳細はインタラクション設計書）を備える。
- **モード・補助ボタン**:
  - シャッフル（`IsShuffleEnabled`）・リピート（`IsAlbumRepeat`）：ON 時 `NeonCyanBrush`、OFF 時 `MutedTextForegroundBrush`。確率抽選シャッフル有効中（シャッフル ON かつ確率抽選モード）は全曲リピートが自動的に ON へ同期され、OFF 切替操作を抑止して ON 表示を維持する。
  - ミュート（上部バー右端、`IsMuted`）：ミュート時は斜線スピーカー＋`MutedTextForegroundBrush`、非ミュート時は `TextForegroundBrush`。
  - クイックアクション（右側パネル）：再生キュー開閉（`TogglePlayQueuePanelCommand`）、プレイリスト追加（`+`）、星型お気に入りトグル（`CurrentTrackItem.IsFavorite` 連動、`ToolTip="お気に入り切り替え"`）。曲送り・進行・再生／一時停止切替時は右側再生リストおよび再生キューの残り総曲数（`RemainingUserQueueCount` / `RemainingAlbumQueueCount` / `TotalPlayQueueCount`）・行アイテム状態（`TrackItemViewModel.IsPlaying` / `IsAudioPlaying`）・再生中インジケータ（`▶` / `⏸`）が連動更新され、再生キューパネルの `UserQueueItems` / `AlbumQueueItems` 上での並び替え・昇格移動、キュー全クリア（空キュー時は再生中でも確認ダイアログを表示せず無操作、履歴タブ全クリアも同様に空時無操作・非空時は安全側既定「いいえ」の確認ダイアログ経由）、または最終 1 曲削除を行っても現在再生中楽曲の表示および再生状態は維持される。また、リピート OFF での末尾終了停止時（次アルバム自動移行なし）は再生状態が停止（`▶`）・再生位置が先頭（`00:00` / シークバー `0%`）へ戻りつつ、現在再生中楽曲の表示（タイトル・アーティスト・ジャケット・総時間）は最後の楽曲のまま保持される（再度再生ボタンを押すと最後の楽曲を先頭から再再生できる）。
  - **UIA アクセシビリティ（`AutomationProperties.Name`）**: 上部コンパクトプレイヤーバー・右側パネル最大化 Player Pod・右側パネルコンパクトプレイヤーの各操作ボタンすべてへ統一日本語名（「シャッフル」「前の曲」「再生 / 一時停止」「次の曲」「リピート」「再生キュー」「ミュート切り替え」「プレイリストに追加」「お気に入り切り替え」）を設定する（上部バーで `ToolTip` 未設定だった「前の曲」「次の曲」「ミュート切り替え」にも同名ツールチップを補完）。再生キュースライドパネル側ヘッダーには `PlayQueueHelpButton`（`HelpInfoButton`）を配置し、2 層キュー構造・最大 100 曲ウィンドウ・セッション限定データの説明を確認できる。

## 6. インタラクション

- **シーク操作（`SeekSliderInteractionController`）**: 全 3 箇所のシークバー（`TopSeekSlider` / `NowPlayingSeekSlider` / `CompactSeekSlider`）でトラック直接クリックとつまみドラッグを排他制御する。ドラッグ開始で一時停止して経過時間表示のみプレビュー更新し、ドラッグ終了時に最終位置へ 1 回シークして再開する。ドラッグなしのトラッククリックは左ボタン解放時に即座にシークする。
- **単曲再生・キュー追加ガード**: `PlayerControlViewModel` の `PlayTrackCommand` / `PlayNextCommand` / `EnqueueTrackCommand` / `PlayLastCommand` は `IsAvailable == true` の楽曲のみ実行可能とし、オフライン楽曲に対する再生およびキュー追加を `CanExecute` と実行ガードの双方で抑止する。
- **キーボードショートカット・メディアキー**: カスタムショートカット 7 種（再生/一時停止・停止・次・前・ミュート・音量上げ/下げ `±5%`）およびハードウェアメディアキー（`Key.Media*` / Win32 `WM_APPCOMMAND`、二重発火抑止付き）に対応する（編集可能テキスト入力中は修飾なし／`Shift` のみのショートカットを抑止）。また、グローバルショートカット有効時は Win32 `WM_HOTKEY` 経由で非アクティブ／最小化状態でも操作でき、アクティブ時の二重発火を抑止する。現在の割り当ておよび標準ショートカット（`Ctrl + Z` / `Ctrl + Y / Ctrl + Shift + Z` 含む）は「ヘルプ → キーボードショートカット一覧...」（`ShortcutListDialog`）から確認できる。
- **出力フォールバック時の非ブロッキング通知**: WASAPI 排他モードや DoP 出力の初期化に失敗して段階的自動フォールバックが発生したとき、`PlayerControlViewModel` が `IAudioService.OutputFallbackOccurred` を購読して `IToastService.ShowWarning` へ警告トーストを出力する。通常再生開始時（フォールバック非発生時）には通知せず、モーダルダイアログによる再生・操作ブロックも行わない（連続切替時の同一メッセージ短時間連打は `ToastService` のデバウンスで集約、`Dispose` 時に購読解除）。
