# 全曲一覧 UI仕様書

- **対応する原典（Canon）**: [楽曲ライブラリ管理 原典](../../../原典/機能要件/03_楽曲ライブラリ管理.md) / [楽曲再生・再生制御 原典](../../../原典/機能要件/01_楽曲再生・再生制御.md)
- **実装ファイル**: `AllSongsView.xaml` / `AllSongsView.xaml.cs` / `TrackListColumnLayout.cs` / `AllSongsViewModel.cs` / `AllSongsTrackItem.cs`

## 1. 概要

ライブラリ内のすべての楽曲（`Track` / `AllSongsTrackItem`）をフラットな一覧形式で表示し、検索・6 項目ソート・連続再生・シャッフル再生・お気に入り切替を行うメイン画面です。
`DataContext` には `MainViewModel.AllSongs`（`AllSongsViewModel`）を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
+----------------------------------------------------------------------------------------------------------------------+
| [▶ すべて再生] [シャッフル]   [楽曲を検索...                        ✕]   [タイトル ▼] [▲]     全 1,248 曲 (78.5 時間) |
+----------------------------------------------------------------------------------------------------------------------+
|   | [Art] | #  | ★ | タイトル ▲               | アーティスト        | アルバム            | 時間  | 形式 | ジャンル  |
|---+-------+----+---+--------------------------+---------------------+---------------------+-------+------+-----------|
| | | [24]  | 1  | ★ | Midnight City            | M83                 | Hurry Up, We're ... | 04:03 | FLAC | Synthpop  |
|   | [24]  | 2  | ☆ | Starboy                  | The Weeknd          | Starboy             | 03:50 | MP3  | R&B       |
| | | [▶24] | 3  | ★ | Get Lucky                | Daft Punk           | Random Access Me... | 06:09 | FLAC | Disco     |
|   | [24]  | 4  | ☆ | Instant Crush            | Daft Punk           | Random Access Me... | 05:37 | FLAC | Synthpop  |
+----------------------------------------------------------------------------------------------------------------------+
  ^ 選択行または再生中行: 左端 3px アクセント縦バー / 再生中サムネイル: 暗幕 + ▶
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow` 中央ワークスペース（`CurrentViewType = ViewType.AllSongs`）。
- **レイアウト構造（ルート 3 行 `Grid`, `Background="Transparent"`）**:
  - `Row 0 (Auto)`: ツールバー（`Padding="12,10"`, 下部 `1px` 境界線）。通常幅（`>= 760px`）は 1 行 4 列構成（再生アクション `Auto`、検索ボックス `*` `MaxWidth="360"`、ソート操作 `Auto`、サマリー `Auto`）。狭幅（`< 760px`）では 2 段配置（上段: 再生アクション＋サマリー、下段: 検索ボックス＋ソート操作）へ自動切替する。
  - `Row 1 (Auto, Height="30")`: 固定カラムヘッダー（10 列：`4` / `32` / `36` / `34` / `2.5*` / `1.6*` / `1.6*` / `62` / `64` / `100`）。`TrackListColumnState`（`Profile="Standard"`）によりヘッダーと全行の列幅・表示状態を同期し、表示幅 `< 760px` でジャンル列、`< 600px` でアルバム・形式列、`< 440px` でアーティスト列を段階的に非表示化してタイトル列の表示幅を確保する。縦スクロールバー表示時は `ColumnHeaderGrid` の右マージンをスクロールバー幅へ自動追従させ列ズレを防止する。
  - `Row 2 (*)`: 楽曲リスト `TracksListBox`（行高 `36px`）および 0 件時の Empty State オーバーレイ（`Margin="24"`, `TextWrapping="Wrap"`, `TextAlignment="Center"`）。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **透過対象サーフェス**: ツールバーおよび列ヘッダー（`SurfacePanelBorderStyle`）、ルート `Grid`・`ListBox` 背景は `Transparent` として共通タブ背景を表示する。
  - **不透明維持サーフェス**: 検索ボックス（`SearchBoxBorderStyle` / `SearchBoxTextBoxStyle`）、ソート `ComboBox`（`NeonComboBoxStyle`）、操作ボタン・形式バッジ・コンテキストメニュー。
- **主要カラートークン**:
  - `NeonCyanBrush`（左端 `3px` アクセントバー、選択中ソート列見出し・方向矢印、お気に入り `★`、再生中曲名）
  - `AlwaysNeonCyanBrush` / `OverlaySurfaceBrush`（再生中サムネイル暗幕上の `▶` アイコン）
  - `TextForegroundBrush`（曲名）、`SecondaryTextForegroundBrush`（アーティスト名・サマリー）、`MutedTextForegroundBrush`（連番・アルバム名・時間・ジャンル・プレースホルダー・未登録 `☆`）
  - `ControlBackgroundBrush`（サムネイル枠背景）
- **共通コントロールスタイル**:
  - `SurfacePanelBorderStyle`、`PrimaryButtonStyle`、`SecondaryButtonStyle`、`HelpInfoButtonStyle`（`HelpInfoButton` / `IconHelp`）、`SearchBoxBorderStyle`、`SearchBoxTextBoxStyle`、`NeonComboBoxStyle`、`ColumnHeaderTextStyle`、`SortableColumnHeaderButtonStyle`、`FormatBadgeBorderStyle`、`StandardListBoxItemStyle`。

## 5. 構成要素と状態表現

- **ツールバー**:
  - 「▶ すべて再生」（`PrimaryButtonStyle`, `PlayAllCommand`）および「シャッフル」（`SecondaryButtonStyle`, `ShufflePlayCommand`）。
  - 検索ボックス（`SearchKeyword` へ即時バインド、空文字時はプレースホルダーを表示しクリア `✕` ボタンを非表示）。
  - ソート基準 `ComboBox`（タイトル／アーティスト／アルバム／時間／形式／ジャンル）および昇降順切替ボタン（`▲` / `▼`）。
  - 件数・総時間サマリー（`SummaryText`）および右隣のヘルプボタン `AllSongsHelpButton`（`HelpInfoButton`、`18×18px` / `IconSize="12"`、`PopupPlacement="Left"`、横断検索・6 項目ソート・オフライン楽曲非表示・削除時もディスク実ファイル非削除を案内。`ToolbarSummaryPanel` として狭幅 2 段切替に追従し、仮想化楽曲行テンプレート内には配置しない）。合計再生時間の表記は `TrackDisplayFormatter.FormatTotalDuration` に従い、0 秒以下は `0 分`、0 秒超〜1 分未満は `1分未満`、1 分以上〜1 時間未満は `{0} 分`（四捨五入整数分）、1 時間以上は `{0:F1} 時間` で表示する。
- **固定カラムヘッダー**:
  - `#`・`★` は非ソート見出し（`ColumnHeaderTextStyle`）。
  - `タイトル`・`アーティスト`・`アルバム`・`時間`・`形式`・`ジャンル` の 6 列はクリック可能な `SortableColumnHeaderButtonStyle` ボタンとし、選択中の列見出しと昇降順矢印（`▲` / `▼`）を `NeonCyanBrush` で強調する。
- **楽曲リスト行（`TracksListBox`）**:
  - 左端 `3px` 縦バー（選択中または再生中で `Opacity="1"`）、`24×24px` 角丸 `3px` サムネイル（再生中は暗幕＋`▶`）、連番（`DisplayNumber`）、お気に入りトグルボタン（`☆` / `★`）、曲名（`13pt / SemiBold`、再生中 `NeonCyanBrush`）、アーティスト（`11pt`）、アルバム（`11pt`）、時間（右寄せ `11pt`）、形式バッジ（`FormatBadgeBorderStyle`）、ジャンル（`11pt`）。
- **状態スタイル**: `StandardListBoxItemStyle` に従いホバー・選択背景およびフォーカス枠を適用。表示件数 0 件時は Empty State メッセージを表示する。

## 6. インタラクション

- **操作トリガー**:
  - **列ヘッダーワンクリックソート（`SortByColumnCommand`）**: 別列クリックで該当列の昇順へ切替、同一列再クリックで昇順⇔降順をトグルし、ツールバーのソート操作と双方向同期する。
  - **ダブルクリック**: 対象行のダブルクリックで表示リスト全体をコンテキストとして再生開始（`PlayTrackCommand`）。お気に入りボタン・スクロールバー・余白起点のダブルクリックは除外する。
  - **シングルクリック**: 行選択および行内お気に入りボタンでの `ToggleFavoriteCommand` 実行。
  - **右クリックメニュー**: 再生、次に再生、最後に再生（キューに追加）、お気に入りに追加／解除、プレイリストに追加...、LRC を自動生成...、プロパティ、ファイルの場所を開く、ライブラリから削除。
