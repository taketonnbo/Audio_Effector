# 再生キュースライドパネル UI仕様書

- **対応する原典（Canon）**: [再生キュー 原典](../../../原典/機能要件/02_再生キュー.md) / [楽曲再生・再生制御 原典](../../../原典/機能要件/01_楽曲再生・再生制御.md)
- **実装ファイル**: `PlayQueueSidePanel.xaml` / `PlayQueueSidePanel.xaml.cs` / `PlayQueueDragDropHelper.cs` / `QueueInsertionAdorner.cs` / `PlayerControlViewModel.cs`

## 1. 概要

メインウィンドウ右端からオーバーレイスライド展開し、これから再生される未再生楽曲のキュー（`PlayQueue`：予約キュー `UserQueue`＋アルバムの残り曲 `AlbumQueue`）の確認・D&D 並び替え・昇格・削除、およびセッション内の再生履歴（`PlayHistory`）の確認・再再生を行うパネルです。
`DataContext` には親 `MainWindow` の `MainViewModel` を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
+------------------------------------+
| ≡ 再生キュー             [🗑] [✕]  | <- ヘッダー (SurfacePanelBorderStyle)
+------------------------------------+
|  再生リスト (10)  |    履歴 (12)   | <- タブバー (選択中下端 2px インジケーター)
+===================+----------------+
| [ここにドロップして予約キューへ追加] | <- 空予約キュー＋AlbumQueueドラッグ中のみ表示
| 予約キュー (2)        [予約をクリア] |
| ⋮⋮ [36] Starboy              03:50 |
|         The Weeknd             [✕] |
| ====== (NeonCyanBrush 挿入線) ==== |
| ⋮⋮ [36] Get Lucky            06:09 |
|         Daft Punk              [✕] |
|                                    |
| 次のアルバムから: Random... 残り8曲 |
| ⋮⋮ [36] Instant Crush        05:37 |
|         Daft Punk              [✕] |
| ⋮⋮ [36] Lose Yourself        05:53 |
|         Daft Punk              [✕] |
+------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow` の `MainWorkspaceRootGrid` 内 `Grid.Row="1" Grid.RowSpan="2"` 右端ホスト（`PlayQueueSidePanelHost`、幅 `360px`, `HorizontalAlignment="Right"`, `ClipToBounds="True"`, `Panel.ZIndex="30"`）。通常表示時（`IsRightPanelOpen == False`）は上部コンパクトプレイヤー（高さ `60px`）の下からオーバーレイ表示され、右パネル開時（`IsRightPanelOpen == True`, Top Bar 高 `0px`）は全高オーバーレイとなる。格納時は `TranslateTransform.X="380"` かつ `Visibility="Collapsed"`, `IsHitTestVisible="False"`。
- **レイアウト構造（3 行 `Grid`, 幅 `360px`, 左枠線 `1px`）**:
  - `Row 0 (Auto)`: ヘッダー（`Padding="14,10"`, 下部 `1px` 境界線）。左にアイコン＋「再生キュー」、右に現在タブ全クリアのゴミ箱ボタン（`28×28px`）と閉じるボタン（`28×28px`）。
  - `Row 1 (Auto)`: 2 等分タブバー（高さ `36px`, 下部 `1px` 境界線）：タブ 0「`再生リスト ({TotalPlayQueueCount})`」（予約キューおよびアルバム残り曲の未補充バックログを含む実残り総曲数）、タブ 1「`履歴 ({PlayHistory.Count})`」。
  - `Row 2 (*)`: タブ別コンテンツ領域（非選択タブは `Collapsed`）。
    - タブ 0: 空状態表示、または `ScrollViewer`＋`AdornerDecorator` 内に空予約キュードロップゾーン・予約キューセクション・アルバム残り曲セクションを縦積み配置。
    - タブ 1: 空状態表示または履歴 `ListBox`（`PlayHistoryItems`）。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **不透明維持サーフェス**: パネル本体（`WindowBackgroundBrush`, 左枠線 `BorderBrush`）、セクションヘッダー・ドロップゾーン・サムネイル枠（`ControlBackgroundBrush`）、コンテキストメニュー。
  - **透過対象サーフェス**: ヘッダー・タブバー（`SurfacePanelBorderStyle`）。
- **主要カラートークン**:
  - `NeonCyanBrush`（パネル見出し・アイコン、アクティブタブ文字・下端 `2px` インジケーター、「予約をクリア」ボタン前景、D&D 挿入ライン `QueueInsertionAdorner`、空予約キュードロップゾーン枠線 `1.5px` およびガイド文字）
  - `TextForegroundBrush`（曲名 `13pt / SemiBold`・セクション見出し・閉じるボタン）、`SecondaryTextForegroundBrush`（アーティスト名 `11pt`）、`MutedTextForegroundBrush`（非選択タブ・時間・グリップアイコン・ゴミ箱・空状態文言）
  - `StateHoverOverlayBrush` / `StatePressedOverlayBrush`（キュー行 `ItemBorder`・履歴行 `HistoryItemBorder` 内 `StateOverlay` のホバー重ね掛け、および `IconButtonStyle` のヘッダー・削除ボタン状態表現）
  - `ControlBackgroundHighlightBrush`（空予約キュードロップゾーンのドラッグオーバー強調）
- **共通コントロールスタイル**: `SurfacePanelBorderStyle`、`IconButtonStyle`（ヘッダークリア／閉じるボタン、キュー行・履歴行の削除ボタン）。
- **アイコンアセット**: `Presentation/Themes/Icons.xaml`（Google Material Symbols `Outlined`）から `IconDragIndicator`, `IconClose`, `IconFormatListBulleted`, `IconDelete`, `IconMusicNote`, `IconSchedule`, `IconHelp`（`HelpInfoButton`）を参照する。

## 5. 構成要素と状態表現

- **ヘッダー操作**: ゴミ箱ボタン（`ClearQueueOrHistoryButton` / `ClearCurrentTabCommand`）および閉じるボタン（`ClosePlayQueuePanelCommand`）は共通 `IconButtonStyle` を適用する。ゴミ箱ボタンは `SelectedQueueTabIndex` に応じてツールチップおよび `AutomationProperties.Name` を「再生キューをすべてクリア」／「再生履歴をすべてクリア」へ切り替え、閉じるボタン（「再生キューを閉じる」）・キュー行削除ボタン（「キューから削除」）・履歴行削除ボタン（「履歴から削除」）にも `AutomationProperties.Name` を設定する。
- **タブ 0「再生リスト」**:
  - **予約キュー（`HasUserQueue == true` 時）**: ヘッダー左に `予約キュー ({RemainingUserQueueCount})`、右に「予約をクリア」（`ClearUserQueueCommand`）。表示一覧は最大 100 件の自動補充スライディングウィンドウで、ヘッダーは未補充バックログを含む実残り総曲数を表示する。
  - **アルバムの残り曲（`HasAlbumQueue == true` 時）**: ヘッダー左に `AlbumQueueTitle`（省略表示＋`ToolTip`）、右に `残り {RemainingAlbumQueueCount} 曲`（表示一覧は最大 100 件の自動補充スライディングウィンドウ、確率抽選シャッフル有効時は全曲リピート強制 ON により最大 20 曲の先読みキューを逐次補充、ヘッダーは未補充バックログを含む実残り総曲数を表示）。
  - **楽曲カード行**: 左端 8 ドットグリップアイコン（通常 `Opacity="0.45"`, 行ホバー時 `0.95`＋`ItemBorder` 内 `StateOverlay` へ `StateHoverOverlayBrush` を重ね掛け）、`36×36px` 角丸 `4px` サムネイル、曲名・アーティスト、再生時間（`mm:ss`）、行末削除 `✕` ボタン（`IconButtonStyle`・`Tag="NoDrag"`）。
  - **空状態（`PlayQueue.Count == 0`）**: 「再生キューは空です」および案内文言を表示（リピート OFF での末尾終了停止時もキューは空状態へ遷移しつつ、プレイヤー側の現在再生中楽曲は最後の楽曲のまま保持される）。
- **タブ 1「履歴」**:
  - `PlayHistoryItems`（インメモリ最大 100 件）を表示。各行は `HistoryItemBorder` 内 `StateOverlay`（ホバー時 `StateHoverOverlayBrush`）とサムネイル・曲名・アーティスト・時間・削除 `✕` ボタン（`IconButtonStyle`）で構成する。0 件時は「再生履歴はありません」を表示。

## 6. インタラクション

- **ドラッグ＆ドロップ並び替え・昇格**:
  - `Tag="NoDrag"` 以外の領域をシステム閾値以上ドラッグすると開始し、`QueueInsertionAdorner`（`NeonCyanBrush` `2px` 水平ライン）と上下端 `32px` での自動スクロール（`14px`/ステップ）を表示する。
  - `UserQueueItems` / `AlbumQueueItems`（`TrackItemViewModel` ラッパーコレクション）上で、`UserQueue` 内・`AlbumQueue` 内の並び替え、および `AlbumQueue → UserQueue` の予約昇格を許可し、ドラッグ開始時およびドロップ時の双方で要素を `Track` へアンラップして参照同一性を照合する。`UserQueue → AlbumQueue` の逆方向移動は `DragDropEffects.None` で禁止し、予約キュー 0 件時の `AlbumQueue` ドラッグ中は `EmptyUserQueueDropZone` を表示して昇格ドロップを受け付ける。
- **再生・削除・クリア・右クリックメニュー**:
  - 再生リスト行クリックまたは右クリック「再生」で `PlayFromQueueCommand`、履歴行クリックまたは右クリック「再生」で `PlayFromHistoryCommand`（実行後タブ 0 へ切替）。曲切替・再生／一時停止時は共有 `TrackItemViewModel` の `IsPlaying` / `IsAudioPlaying` が排他同期される。再生準備中はプレイヤー側再生ボタンのスピナー（`IsPlaybackLoading`）と連動し、再生開始時に排他モードや DoP からの段階的自動フォールバックが発生した場合も、パネル開閉状態に右余白が自動追従する非ブロッキング警告トースト通知（`ToastOverlayHost`）で提示し、パネル操作を阻害しない。
  - ゴミ箱ボタン押下時、タブ 0 ではキューに 1 件以上の楽曲（`TotalPlayQueueCount > 0`：予約キュー・アルバムの残り曲・未補充バックログのいずれか）がある場合に `CommonMessageDialog`（安全側既定「いいえ」）の確認後に現在再生中楽曲を維持したままキューのみを全消去し（キューが空のときは再生中であっても確認せず無操作）、タブ 1 では履歴に 1 件以上（`PlayHistory.Count > 0`）がある場合に `CommonMessageDialog`（タイトル「再生履歴のクリア」・安全側既定「いいえ」）の確認後に再生キューへ影響せず履歴のみを全消去する（履歴が空のときは確認せず無操作）。
  - 右クリックメニューから「再生」「次に再生」「最後に再生」（履歴のみ）「キュー／履歴から削除」「お気に入りに追加／解除」「プレイリストに追加...」「プロパティ」「ファイルの場所を開く」を実行できる。なお、オフライン状態（`IsAvailable == false`）の楽曲に対する「次に再生」「最後に再生」は `PlayerControlViewModel` の `CanExecute` および実行ガードで抑止される。
  - ヘッダー見出し横の `PlayQueueHelpButton`（`HelpInfoButton`, `PopupPlacement="Bottom"`）クリックで、2 層キュー構造・最大 100 曲ウィンドウ＋自動補充・ドラッグ＆ドロップ並べ替え／昇格・セッション限定データ（履歴タブ最大 100 件含む）をモードレス表示する。
