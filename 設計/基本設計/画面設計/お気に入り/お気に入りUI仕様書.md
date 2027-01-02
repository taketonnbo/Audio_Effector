# お気に入り UI仕様書

- **対応する原典（Canon）**: [楽曲ライブラリ管理 原典](../../../原典/機能要件/03_楽曲ライブラリ管理.md) / [楽曲再生・再生制御 原典](../../../原典/機能要件/01_楽曲再生・再生制御.md)
- **実装ファイル**: `FavoritesView.xaml` / `FavoritesView.xaml.cs` / `TrackListColumnLayout.cs` / `FavoritesViewModel.cs`

## 1. 概要

お気に入り登録済みの楽曲（`Track.IsFavorite == true` / `AllSongsTrackItem`、オフライン状態の楽曲を含む）を専用一覧ビューとして表示し、検索・7 項目ソート・一括再生・シャッフル再生・お気に入り解除を行うメイン画面です。
`DataContext` には `MainViewModel.Favorites`（`FavoritesViewModel`）を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
+----------------------------------------------------------------------------------------------------------------------+
| [▶ すべて再生] [シャッフル]   [お気に入りを検索...                 ✕]   [登録順 ▼] [▲]         全 84 曲 (5.7 時間)   |
+----------------------------------------------------------------------------------------------------------------------+
|   | (☐) | [Art] | #  | ★ | タイトル ▲             | アーティスト      | アルバム          | 時間  | 形式 | ジャンル |
|---+-----+-------+----+---+------------------------+-------------------+-------------------+-------+------+----------|
| | | (☐) | [▶24] | 1  | ★ | Midnight City          | M83               | Hurry Up, We'...  | 04:03 | FLAC | Synthpop |
|   | (☐) | [24]  | 2  | ★ | Get Lucky              | Daft Punk         | Random Access...  | 06:09 | FLAC | Disco    |
|   | (☐) | [24]  | 3  | ★ | Instant Crush          | Daft Punk         | Random Access...  | 05:37 | FLAC | Synthpop |
+----------------------------------------------------------------------------------------------------------------------+
  ^ 選択行または再生中行: 左端 3px 縦バー / (☐)は機器転送選択モード時のみ表示
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow` 中央ワークスペース（`CurrentViewType = ViewType.Favorites`、独立キャッシュビュー）。
- **レイアウト構造（ルート 3 行 `Grid`, `Background="Transparent"`）**:
  - `Row 0 (Auto)`: ツールバー（`Padding="12,10"`, 下部 `1px` 境界線）。通常幅（`>= 760px`）は 1 行 4 列構成（再生アクション `Auto`、検索ボックス `*` `MaxWidth="360"`、ソート操作 `Auto`、件数・総時間サマリー `Auto`）。狭幅（`< 760px`）では 2 段配置（上段: 再生アクション＋サマリー、下段: 検索ボックス＋ソート操作）へ自動切替する。
  - `Row 1 (Auto, Height="30")`: 固定カラムヘッダー（11 列：`4` / `Auto`〔転送選択スペーサー `26px`〕 / `32` / `36` / `34` / `2.5*` / `1.6*` / `1.6*` / `62` / `64` / `100`）。`TrackListColumnState`（`Profile="Standard"`）によりヘッダーと全行の列幅・表示状態を同期し、表示幅 `< 760px` でジャンル列、`< 600px` でアルバム・形式列、`< 440px` でアーティスト列を段階的に非表示化してタイトル列の表示幅を確保する。縦スクロールバー表示幅に応じて右余白を自動補正する。
  - `Row 2 (*)`: 楽曲リスト `TracksListBox`（行高 `36px`）および Empty State 表示（`Margin="24"`, `TextWrapping="Wrap"`, `TextAlignment="Center"`）。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **透過対象サーフェス**: ツールバーおよび固定列ヘッダー（`SurfacePanelBorderStyle`）、ルート `Grid`・`ListBox` 背景は `Transparent`。
  - **不透明維持サーフェス**: 検索ボックス（`SearchBoxBorderStyle` / `SearchBoxTextBoxStyle`）、ソート `ComboBox`（`NeonComboBoxStyle`）、操作ボタン・形式バッジ・コンテキストメニュー。
- **主要カラートークン**:
  - `NeonCyanBrush`（左端 `3px` 縦バー、ソート選択中列見出し・方向矢印、お気に入り `★`、再生中曲名）
  - `AlwaysNeonCyanBrush` / `OverlaySurfaceBrush`（サムネイル暗幕上の再生中 `▶` アイコン）
  - `TextForegroundBrush`（曲名 `13pt / SemiBold`）、`SecondaryTextForegroundBrush`（アーティスト名・サマリー・形式バッジ文字）、`MutedTextForegroundBrush`（連番・アルバム名・時間・ジャンル・プレースホルダー）
  - `ControlBackgroundBrush`（サムネイル枠背景）
- **共通コントロールスタイル**:
  - `SurfacePanelBorderStyle`、`PrimaryButtonStyle`、`SecondaryButtonStyle`、`SearchBoxBorderStyle`、`SearchBoxTextBoxStyle`、`NeonComboBoxStyle`、`ColumnHeaderTextStyle`、`SortableColumnHeaderButtonStyle`、`FormatBadgeBorderStyle`、`StandardListBoxItemStyle`。

## 5. 構成要素と状態表現

- **ツールバー**: 「▶ すべて再生」（`PrimaryButtonStyle`）、「シャッフル」（`SecondaryButtonStyle`）（いずれも表示中の利用可能楽曲が 1 件以上ある場合のみ有効化し、オフライン楽曲を除外して再生）、4 項目横断検索ボックス（クリア `✕` ボタン付き）、ソート基準 `ComboBox`（登録順／タイトル／アーティスト／アルバム／時間／形式／ジャンル）＋昇降順トグル、サマリー（`SummaryText`：合計再生時間は `TrackDisplayFormatter.FormatTotalDuration` に従い、0 秒以下は `0 分`、0 秒超〜1 分未満は `1分未満`、1 分以上〜1 時間未満は `{0} 分`〔四捨五入整数分〕、1 時間以上は `{0:F1} 時間`）。
- **固定列ヘッダー**: `#`・`★` は `ColumnHeaderTextStyle`、ソート対象 6 列（タイトル／アーティスト／アルバム／時間／形式／ジャンル）は `SortableColumnHeaderButtonStyle`（選択中列へ `NeonCyanBrush`＋`▲` / `▼` 表示、`登録順` 時は列矢印非表示）。
- **楽曲リスト行（`TracksListBox`）**: 左端 `3px` 選択／再生中縦バー、機器転送選択 `CheckBox`（`IsSelectionMode == true` 時のみ表示・転送中無効）、`24×24px` サムネイル＋再生中暗幕 `▶`、連番、`★` 解除ボタン、曲名（再生中 `NeonCyanBrush`）、アーティスト、アルバム、時間、形式バッジ（`FormatBadgeBorderStyle`）、ジャンル。
- **空状態（Empty State）**: お気に入り 0 件時（「お気に入りの楽曲がありません」）と検索ヒット 0 件時（「条件に一致するお気に入り楽曲がありません」）で案内を出し分ける。
- **ヘルプ表示方針**: 操作が直感的な単純一覧画面のため、視覚ノイズ抑制を優先し `HelpInfoButton`（`？` アイコン）は配置せず、短い操作説明は `ToolTip` のみで提供する。

## 6. インタラクション

- **操作トリガー**:
  - **列ヘッダーワンクリックソート（`SortByColumnCommand`）**: 別列クリックで昇順切替、同一列再クリックで昇降順トグルし、ツールバーのソート操作と双方向同期する。
  - **ダブルクリック再生**: 対象行が利用可能（`IsAvailable == true`）な場合のみ、ダブルクリックでお気に入り表示リスト内の利用可能楽曲をコンテキストとして再生開始する。オフライン楽曲および行内ボタン・`CheckBox`・スクロールバー・余白起点の操作は再生しない。
  - **お気に入り解除**: 行内の `★` ボタンまたは右クリック「お気に入りから解除」押下により、オフライン状態の楽曲を含め確認ダイアログなしで即座に解除・一覧から除去する（実際の状態変化が発生した UI 操作は共通 `IUndoRedoService` へ記録され、`Ctrl+Z` / `Ctrl+Y` 等で全画面同期を伴って復元・再適用できる）。
  - **右クリックメニュー**: 再生、次に再生、最後に再生（キューに追加）、お気に入りから解除、プレイリストに追加...、LRC を自動生成...、プロパティ（`TrackPropertiesDialog`）、ファイルの場所を開く、ライブラリから削除。オフライン状態の楽曲（`IsAvailable == false`）に対しては、再生・次に再生・最後に再生・LRC を自動生成・プロパティ・ファイルの場所を開くコマンドが無効化および実行抑止される（プロパティ・ファイルの場所を開くは実ファイル不在時も抑止）。
