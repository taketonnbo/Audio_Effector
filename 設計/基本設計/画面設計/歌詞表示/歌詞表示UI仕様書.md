# 歌詞表示 UI仕様書

- **対応する原典（Canon）**: [歌詞表示・LRC自動生成 原典](../../../原典/機能要件/07_歌詞表示・LRC自動生成.md)
- **実装ファイル**: `LyricsView.xaml` / `LyricsView.xaml.cs` / `LyricsViewModel.cs`

## 1. 概要

現在再生中楽曲（`Track`）の同期歌詞（外部 `.lrc` / 埋め込みタイムタグ付き歌詞）および非同期（プレーン）歌詞（`LyricsDocument` / `LyricLine`）を表示し、アクティブ行のハイライト追従・自動中央寄せスクロール・歌詞行クリックシークを提供する再利用可能 `UserControl` です。
`DataContext` には `MainViewModel.Lyrics`（`LyricsViewModel`）を使用し、依存関係プロパティ `IsCompactMode` によりメインウィンドウ右側パネル下部向けの通常モード（`False`）とコンパクト組み込み向けのコンパクトモード（`True`）を切り替えます。
`IsCompactMode` を参照する各 `DataTrigger`（仮想化 `LyricsListBox` の行テンプレート内を含む）は、`UserControl.Resources` に配置した `BindingProxy`（`LyricsViewProxy`、`Data` に `LyricsView` 自身を設定）経由で `Data.IsCompactMode` を参照し、仮想化コンテナの着脱・リサイクル時の親探索失敗による XAML `BindingError` を防止します。

## 2. 画面イメージ（ASCII モックアップ）

```text
【通常モード（右側パネル下部・同期歌詞表示状態）】
+-----------------------------------------------------------------------------------------+
|         歌詞          |      ダッシュボード      |          タグ                         |
| +==================+                                                                    |
+-----------------------------------------------------------------------------------------+
| ♪ 歌詞  [LRC 同期]                                                    [↻] [✨] [✕]      |
+-----------------------------------------------------------------------------------------+
|     Waiting in a car                                                <- 既歌唱行 (Muted)  |
|     Waiting for a ride in the dark                                  <- 近接行 (Secondary)|
|  ┃  The night city grows                                            <- アクティブ行      |
|  ┃  夜の街が広がっていく                                            <- 同一時刻同時強調  |
|     Look and see her eyes, they glow                                <- 近接行 (Secondary)|
|     • • •                                                           <- 間奏空行          |
|                                                                                         |
|                             ( ↓ 現在の再生行へ戻る )                <- 手動スクロール時  |
+-----------------------------------------------------------------------------------------+

【状態別バリエーション（エンプティ／ローディング／エラー）】
+-------------------------------------------+  +------------------------------------------+
|                    ♪                      |  |                   •••                    |
|           歌詞が見つかりません            |  |          歌詞を読み込んでいます...       |
|  同フォルダの .lrc または埋め込み歌詞が   |  +------------------------------------------+
|  見つかりませんでした                     |  +------------------------------------------+
|  [ LRC を自動生成する ]  [ 再読み込み ]   |  |                    !                     |
+-------------------------------------------+  |         歌詞を読み込めませんでした       |
                                               |   [ 再読み込み ] [ LRC を自動生成する ]  |
                                               +------------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow.xaml` 右側パネル（`Grid.Column="2"`）下部拡張領域（`Grid.Row="1"`）の 3 タブバー（`歌詞` / `ダッシュボード` / `タグ`）直下に、他拡張パネル（`LrcGeneratorView`, `ListeningStatsView`, `SmartTagsView`）と排他配置する（コンパクト表示時の既定タブは `歌詞`）。
- **レイアウト構造（外側 `Border`＋2 行 `Grid`：`Row 0 (Auto)` ヘッダー、`Row 1 (*)` コンテンツ領域）**:
  - **通常モード（`IsCompactMode="False"`）**:
    - `Row 0`（`LyricsHeaderBorder`, 高さ `36px`, `Padding="16,0,12,0"`）：左側に音符アイコン（`14×14px`）＋`歌詞` 見出し（`14pt / SemiBold`）＋ソース種別バッジ（`SourceTypeBadge`）、右側に `28×28px` アクションボタン 3 種（再読み込み・LRC 自動生成／再生成・閉じる）。
    - `Row 1`（コンテンツ領域）：6 つの状態コンテナ（仮想化 `LyricsListBox`・フローティング復帰ボタン `ResumeAutoScrollButton`・`LyricsNotFoundContainer`・`NoTrackContainer`・`LoadingContainer`・`ErrorContainer`）を重ね配置し、`Visibility` で排他表示する。
  - **コンパクトモード（`IsCompactMode="True"`）**:
    - `LyricsHeaderBorder` を `Collapsed` とし、歌詞行余白・フォントサイズ（非アクティブ `11pt` / アクティブ `13pt`）を縮小する。エンプティ／エラー時はアイコン・補足文・ボタンを `Collapsed` にして見出しテキストのみ中央表示する。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - 通常モードの外側 `Border`・ヘッダー・コンテンツ領域は `Background="Transparent"` とし、親ペインの共通背景レイヤーを透過表示する（上部・ヘッダー下部は `1px` の `BorderBrush` で区切り）。
  - コンパクトモードは外側 `Border` を不透明維持（`WindowBackgroundBrush`, 枠線なし）へ切り替える。
- **主要カラートークン**:
  - `NeonCyanBrush`（音符アイコン・同期バッジ文字・アクティブ行の左端 `3px` 縦バーおよび文字・ローディングドット・フローティング復帰ボタン文字／枠線／ホバー背景）
  - `TextForegroundBrush`（見出し・非同期歌詞本文・ホバー中シーク可能行・エンプティ／エラー見出し）
  - `SecondaryTextForegroundBrush`（アクティブ前後近接行・補足メッセージ）、`MutedTextForegroundBrush`（既歌唱／遠方行・間奏ドット `• • •`・同期なしバッジ文字・ローディング文言）
  - `ControlBackgroundBrush` / `BorderBrush`（バッジ・フローティング復帰ボタン・境界線）、`StateHoverOverlayBrush` / `StateSelectedOverlayBrush`（`LyricRowBorder` 内 `StateOverlay` によるシーク可能行ホバーおよびアクティブ行の半透明重ね掛け）、`InverseTextForegroundBrush`（フローティング復帰ボタンホバー時文字）
- **共通コントロールスタイル・ローカルスタイル**:
  - 共通スタイル: `FormatBadgeBorderStyle`（`SourceTypeBadge`）, `IconButtonStyle`（ヘッダー 3 ボタン）, `PrimaryButtonStyle`（未検出時 `LRC を自動生成する`）, `SecondaryButtonStyle`（再読み込み）, `SubtleButtonStyle`（エラー時 `LRC を自動生成する`）。
  - ローカルスタイル: `LyricsFloatingResumeButtonStyle`（角丸 `9999px` ピルボタン）, `LyricsListBoxTemplate`。
- **アイコンアセット**: `Presentation/Themes/Icons.xaml`（Google Material Symbols `Outlined`）から `IconMusicNote`, `IconRefresh`, `IconAutoAwesome`, `IconClose`, `IconArrowDownward`, `IconError`, `IconHelp`（`HelpInfoButton`）を参照する。

## 5. 構成要素と状態表現

- **ソース・同期種別バッジ（`SourceTypeBadge`）**: `HasSourceBadge == true` で表示し、`IsSynced == true` のとき `NeonCyanBrush`、`false`（`同期なし`）のとき `MutedTextForegroundBrush` で表示する。
- **歌詞行の状態別スタイル**:
  - **アクティブ行（`IsActive == true`）**: 左端 `3px` 縦バー（`ActiveAccentBar`）を `NeonCyanBrush`、行内 `StateOverlay`（角丸 `4px`・`IsHitTestVisible="False"`）を `StateSelectedOverlayBrush`、テキストを `NeonCyanBrush`・`SemiBold`（通常 `14pt` / コンパクト `13pt`）で強調。同一タイムスタンプ複数行は同時に強調する。
  - **前後近接行（`IsNearActive == true`）**: `SecondaryTextForegroundBrush`、それ以外の同期行は `MutedTextForegroundBrush`。
  - **非同期歌詞行（`IsSynced == false`）**: 全行を `TextForegroundBrush` で均一表示し、シーク不可（`Cursor="Arrow"`）。
  - **間奏空行（`IsInstrumental == true`）**: `• • •`（`11pt`, `MutedTextForegroundBrush`）を表示し、シーク・ホバー対象外とする。
  - **シーク可能行ホバー（`IsSeekable == true`）**: `Cursor="Hand"`・ツールチップに `[mm:ss]`（`TimestampDisplay`）を表示し、非アクティブ時は `StateOverlay` へ `StateHoverOverlayBrush` を重ね掛けして文字を `TextForegroundBrush` へ強調する。
- **ローディング・エンプティ・エラー状態**: `IsLoading` は 3 ドット＋「歌詞を読み込んでいます...」、`IsLyricsNotFoundState` / `IsNoTrackState` / `HasError` は中央配置案内＋対象アクションボタンを排他表示する。未再生・読込中は再読み込み・LRC 生成ボタンを無効化する。
- **フローティング復帰ボタン（`ResumeAutoScrollButton`）**: 手動スクロール一時停止時（`ShowResumeAutoScrollButton == true`）のみ下部中央（`Bottom="16"`, `Panel.ZIndex="10"`）に表示する。

## 6. インタラクション

- **操作トリガー**:
  - シーク可能歌詞行の左クリック（`LyricRow_PreviewMouseLeftButtonDown` / `Up`）で該当時刻へ再生位置をシークし、自動スクロール追従へ即時復帰する。
  - マウスホイール（`PreviewMouseWheel`）や方向キー・`PageUp` / `PageDown`（`PreviewKeyDown`）による手動スクロールで自動追従を一時停止し、フローティングボタンを表示する（復帰ボタンクリック・行クリックシーク・楽曲切替・無操作 5 秒経過のいずれかで追従復帰）。
  - ヘッダー／エンプティ／エラーの「再読み込み」で `ReloadLyricsCommand`、「LRC を自動生成する」で `RequestGenerateLrcCommand`（`LrcGeneratorView` へ切替）、閉じるボタンで `ClosePanelCommand` を実行する。LRC 自動生成・手動編集パネルへ切り替えた間は、Undo / Redo の対象が独立ローカル履歴（`LrcGeneratorViewModel.LocalUndoRedoService`）へ自動ルーティングされ、歌詞表示へ戻るとグローバル履歴へ復帰する。
  - ヘッダー内 `LyricsHelpButton`（`HelpInfoButton`, `PopupPlacement="Bottom"`）クリックで、歌詞ソースの探索優先順位・フォールバック・同期行クリックシーク・再読み込み／LRC 自動生成ボタンの役割をモードレス表示する。
