# アーティスト一覧 UI仕様書

- **対応する原典（Canon）**: [楽曲ライブラリ管理 原典](../../../原典/機能要件/03_楽曲ライブラリ管理.md) / [楽曲再生・再生制御 原典](../../../原典/機能要件/01_楽曲再生・再生制御.md)
- **実装ファイル**: `ArtistsView.xaml` / `ArtistsView.xaml.cs` / `ArtistsViewModel.cs` / `ArtistGroup.cs`

## 1. 概要

ライブラリ内の楽曲をアーティスト単位（`ArtistGroup`）に集約し、左ペインのアーティスト一覧と右ペインの詳細（ヘッダー・所属アルバム横リスト・所属楽曲一覧）の 2 ペイン構成でブラウズ・再生するメイン画面です。
`DataContext` には `MainViewModel.Artists`（`ArtistsViewModel`）を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
+--------------------------------------------------------------------------------------------------------------------+
| [名前順 ▼] [▲]   [アーティストを検索...                        ✕]                                 全 64 アーティスト |
+---------------------------+----------------------------------------------------------------------------------------+
| | ( 👤 ) Daft Punk        | ( 👤 ) Daft Punk                                         [▶ すべて再生] [シャッフル]   |
| |        4 アルバム • 68 曲 |        4 アルバム • 68 曲                                                               |
|                           +----------------------------------------------------------------------------------------+
|   ( 👤 ) M83              | アルバム                                                                               |
|          3 アルバム • 45 曲 |  [Art] Random Access Memories  [Art] Discovery        [Art] Homework                   |
|                           |        13 曲                         14 曲                    16 曲                     |
|   ( 👤 ) The Weeknd       +----------------------------------------------------------------------------------------+
|          5 アルバム • 82 曲 | 楽曲一覧（ダブルクリックで再生）                                                       |
|                           |   1   ★  Get Lucky                           Random Access Memories           06:09   |
|   ( 👤 ) Tame Impala      |   2   ☆  Instant Crush                       Random Access Memories           05:37   |
|          4 アルバム • 54 曲 |   3   ★  One More Time                       Discovery                        05:20   |
+---------------------------+----------------------------------------------------------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow` 中央ワークスペース（`CurrentViewType = ViewType.Artists`）。
- **レイアウト構造（ルート 2 行 `Grid`, `Background="Transparent"`）**:
  - `Row 0 (Auto)`: ツールバー（`Padding="12,10"`, 下部 `1px` 境界線）。ソート操作（`ComboBox` 幅 `120px`＋昇降順トグル `30×28px`）、検索ボックス（`MinWidth="200"`, `MaxWidth="360"`）、アーティスト総数サマリー。
  - `Row 1 (*)`: 2 ペイン `Grid`。
    - `Column 0 (260px, MinWidth="200")`: 左ペイン（アーティスト一覧 `ArtistsListBox`、`IsEmpty == true` 時は `Collapsed`）。
    - `Column 1 (*)`: 右ペイン（`HasSelectedArtist == true` 時のみ表示）。3 行構成：`Row 0 (Auto)` アーティスト詳細ヘッダー、`Row 1 (Auto)` 所属アルバム横スクロール帯、`Row 2 (*)` 所属楽曲リスト `ArtistTracksListBox`（行高 `36px`）。
    - Empty State（`Grid.ColumnSpan="2"`）：`IsEmpty == true` 時に中央表示。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **透過対象サーフェス**: ツールバー・アーティスト詳細ヘッダー（`SurfacePanelBorderStyle`）、左ペイン（`SurfacePanelBrush` / `SurfacePanelBorderBrush`）。
  - **不透明維持サーフェス**: 検索ボックス（`SearchBoxBorderStyle` / `SearchBoxTextBoxStyle`）、ソート `ComboBox`（`NeonComboBoxStyle`）、アルバムカードボタン（`ControlBackgroundBrush` / `BorderBrush`）、操作ボタン、Empty State オーバーレイ（`WindowBackgroundBrush`）。
- **主要カラートークン**:
  - `NeonCyanBrush`（左ペイン選択行の左端 `3px` 縦バー、詳細ヘッダー円形アバター枠線、アルバムカードホバー枠線、お気に入り `★`、再生中曲名）
  - `TextForegroundBrush`（アーティスト名・曲名・アルバム名）、`SecondaryTextForegroundBrush`（サマリー・Empty State 見出し）、`MutedTextForegroundBrush`（件数・アルバム名補足・再生時間・セクション見出し・未登録 `☆`）
  - `StateHoverOverlayBrush` / `StateSelectedOverlayBrush` / `StatePressedOverlayBrush`（リスト行 `StandardListBoxItemStyle` およびアルバムカード `AlbumCard` 内 `StateOverlay` のホバー・選択・押下重ね掛け）
- **共通コントロールスタイル**:
  - `SurfacePanelBorderStyle`、`PrimaryButtonStyle`、`SecondaryButtonStyle`、`HelpInfoButtonStyle`（`HelpInfoButton` / `IconHelp`）、`SearchBoxBorderStyle`、`SearchBoxTextBoxStyle`、`NeonComboBoxStyle`、`StandardListBoxItemStyle`。

## 5. 構成要素と状態表現

- **ツールバー**: ソート基準（名前順／曲数順／アルバム数順）・昇降順切替、横断検索ボックス（クリア `✕` ボタン付き）、アーティスト数サマリー、およびヘルプボタン `ArtistsHelpButton`（`HelpInfoButton`、`18×18px` / `IconSize="12"`、`PopupPlacement="Left"`、2 ペイン連携・横断検索・3 項目ソート・通常一覧でのオフライン楽曲非表示を案内。仮想化一覧行テンプレート内には配置しない）。
- **左ペイン（`ArtistsListBox`）**: 左端 `3px` 選択アクセントバー、`36×36px` 円形アバター（代表曲アルバムアート）、アーティスト名（`13pt / SemiBold`）、`N アルバム • M 曲` サマリー（`11pt`）。
- **右ペイン（選択アーティスト詳細）**:
  - **詳細ヘッダー**: `56×56px` 円形アバター（`NeonCyanBrush` 枠線）、アーティスト名（`18pt / Bold`）、サマリー、「▶ すべて再生」（`PrimaryButtonStyle`）、「シャッフル」（`SecondaryButtonStyle`）。
  - **所属アルバム横リスト**: 幅 `180px`・角丸 `6px` のボタンカード（`40×40px` 角丸 `4px` ジャケット＋タイトル＋曲数）。`AlbumCard` 内の `StateOverlay`（角丸 `5px`・`IsHitTestVisible="False"`）により、ホバー時に `StateHoverOverlayBrush` と枠線 `NeonCyanBrush`、押下時に `StatePressedOverlayBrush` を重ね掛けする。
  - **所属楽曲リスト（`ArtistTracksListBox`）**: 連番（`ArtistGroup.DisplayTracks` の `AllSongsTrackItem.DisplayNumber` による 1 始まり連番、列幅 `Auto` / `MinWidth="36"`）、お気に入りトグル（`☆`/`★`）、曲名（再生中 `NeonCyanBrush`）、アルバム名、再生時間。`AlternationCount="2"` と `StandardListBoxItemStyle` により偶数行のゼブラ背景を交互適用する。
- **空状態（Empty State）**: 表示対象アーティストが 0 件のとき「表示するアーティストがありません」および案内文言を表示する。

## 6. インタラクション

- **操作トリガー**:
  - **クリック**: 左ペイン行クリックで選択アーティスト切替（右ペインの楽曲選択はリセット）、アルバムカードクリックで該当アルバム再生（`PlayAlbumCommand`）、ヘッダーボタンでアーティスト全曲再生／シャッフル再生。
  - **ダブルクリック**: 左ペインのアーティスト行でアーティスト全曲を再生（`PlayArtistCommand`）、右ペインの楽曲行でアーティスト全曲コンテキスト再生（`PlayTrackCommand`）。いずれも子ボタン・スクロールバー・余白起点は除外する。
  - **右クリックメニュー**:
    - アーティスト行: アーティスト全曲を再生、シャッフル再生、次に再生、最後に再生（キューに追加）。
    - 楽曲行: 再生、次に再生、最後に再生（キューに追加）、お気に入りに追加／解除、プレイリストに追加...、プロパティ、ファイルの場所を開く、ライブラリから削除。
