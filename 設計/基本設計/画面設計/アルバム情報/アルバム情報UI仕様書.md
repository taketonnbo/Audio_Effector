# アルバム情報 UI仕様書

- **対応する原典（Canon）**: [楽曲ライブラリ管理 原典](../../../原典/機能要件/03_楽曲ライブラリ管理.md) / [楽曲再生・再生制御 原典](../../../原典/機能要件/01_楽曲再生・再生制御.md)
- **実装ファイル**: `AlbumDetailView.xaml` / `AlbumDetailView.xaml.cs` / `TrackListColumnLayout.cs` / `AlbumDetailViewModel.cs`

## 1. 概要

選択した単一アルバム（`Album`）の詳細メタデータ、高精細カバーアート、一括クイックアクション、および収録曲一覧（`TrackItemViewModel`）を中央ワークスペース全体へ表示するシングル詳細画面です。
`DataContext` には `MainViewModel.AlbumDetail`（`AlbumDetailViewModel`）を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
+--------------------------------------------------------------------------------------------------------------------+
| [← アルバム一覧に戻る]                                                                                             |
+--------------------------------------------------------------------------------------------------------------------+
|  +----------------------+   Random Access Memories                                                                 |
|  |                      |   Daft Punk                                                                              |
|  |                      |   2013 • Electronic • 13 曲 • 1:14:24                                                    |
|  |     [Album Art]      |   [FLAC] [Hi-Res]                                                                        |
|  |      200 x 200       |                                                                                          |
|  |                      |   [▶ 全曲再生]  [🔀 シャッフル]  [⏭ 次に再生]  [＋ 最後に再生]                          |
|  |                      |   [＋ プレイリストに追加]  [🗑 削除]                                                     |
|  +----------------------+                                                                                          |
+--------------------------------------------------------------------------------------------------------------------+
|   | (☐) |  #  | ★ | タイトル                       | アーティスト        | 形式            |  時間 | 操作       |
|---+-----+-----+---+--------------------------------+---------------------+-----------------+-------+------------|
|   | (☐) |  1  | ☆ | Give Life Back to Music        | Daft Punk           | [FLAC][Hi-Res]  | 04:34 |    [+]     |
|   | (☐) |  2  | ☆ | The Game of Love               | Daft Punk           | [FLAC][Hi-Res]  | 05:22 |    [+]     |
| | | (☐) |  ▶  | ★ | Giorgio by Moroder             | Daft Punk           | [FLAC][Hi-Res]  | 09:04 |    [+]     |
|   | (☐) |  4  | ☆ | Within                         | Daft Punk           | [FLAC][Hi-Res]  | 03:48 |    [+]     |
+--------------------------------------------------------------------------------------------------------------------+
  ^ 選択中・再生中行: 左端 3px 縦バー                 ^ (☐) は機器転送選択モード (IsSelectionMode) 時のみ表示
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow` 中央ワークスペース（`CurrentViewType = ViewType.AlbumDetail`）。表示中も左サイドバーの「アルバム」をアクティブ状態に維持する。
- **レイアウト構造（ルート 3 行 `Grid`, `Background="Transparent"`）**:
  - `Row 0 (Auto)`: 上部ナビゲーションバー（`Padding="16,12,16,8"`、「← アルバム一覧に戻る」左寄せ配置）。
  - `Row 1 (Auto)`: Hero セクション（`Padding="16,8,16,16"`, 下部 `1px` 境界線）。2 列構成：`Column 0 (Auto)` 高精細カバーアート（通常 `200×200px`／`< 640px` で `120×120px`／`< 480px` で `84×84px`、角丸クリップ矩形も同期更新）、`Column 1 (*)` メタデータ群（タイトル・アーティスト・メタデータに `TextWrapping="Wrap"`）＋`WrapPanel` 折り返し対応クイックアクションボタン群（`< 640px` ではカバーアート下の全幅行 `Grid.Row="1", Grid.ColumnSpan="2"` へ移動）。
  - `Row 2 (*)`: 収録曲リスト領域（2 行：`Row 0` 固定列ヘッダー 高 `32px`、`Row 1` 収録曲 `TracksListBox` 各行 `MinHeight="40"`）。9 列構成（`4` / `Auto` / `36` / `32` / `2*` / `1.2*` / `130` / `64` / `36`）をヘッダーとデータ行で共有し、`TrackListColumnState`（`Profile="AlbumDetail"`）により `< 600px` で形式列、`< 440px` でアーティスト列を段階的に非表示化してタイトル列の表示幅を確保する。縦スクロールバー表示幅に応じて列ヘッダー右余白を自動補正する。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **透過対象サーフェス**: 上部ナビゲーションバー・Hero セクション・列ヘッダー（`SurfacePanelBorderStyle`）、ルート `Grid`・`ListBox` 背景は `Transparent`。
  - **不透明維持サーフェス**: カバーアート枠（`ControlBackgroundBrush` / `BorderBrush`）、音質・フォーマットバッジ、操作ボタン群、コンテキストメニュー。
- **主要カラートークン**:
  - `NeonCyanBrush`（左端 `3px` 選択／再生中縦バー、再生中 `▶`・曲名、`Hi-Res` バッジ枠線・文字、お気に入り `★`、`+` ボタン前景）
  - `TextForegroundBrush`（アルバムタイトル `20pt / Bold`・曲名 `13pt`）、`SecondaryTextForegroundBrush`（アーティスト名 `14pt / SemiBold`・メタデータ行 `13pt`・トラックアーティスト・標準バッジ文字）、`MutedTextForegroundBrush`（トラック番号・時間 `Consolas 12pt`・未登録 `☆`）
  - `ZebraOddBackgroundBrush`（奇数行ゼブラ背景：`AlternationCount="2"`）
- **共通コントロールスタイル**:
  - `SurfacePanelBorderStyle`、`PrimaryButtonStyle`、`SecondaryButtonStyle`、`DestructiveButtonStyle`、`SubtleButtonStyle`、`IconButtonStyle`、`FormatBadgeBorderStyle`、`ColumnHeaderTextStyle`、`StandardListBoxItemStyle`。

## 5. 構成要素と状態表現

- **上部ナビゲーションバー**: 「← アルバム一覧に戻る」（`SubtleButtonStyle`, `BackToAlbumsCommand`）。
- **Hero セクション**:
  - カバーアート（`200×200px`, 角丸 `8px`）：`CoverImage == null` のときはフォールバック画像（`default_now_playing_bg.png`）を表示。
  - アルバムタイトル・アーティスト名（省略表示＋`ToolTip`）、メタデータ行（年・ジャンル・曲数・総再生時間の非空値のみ `•` 連結）、代表フォーマットバッジ（`FormatBadgeBorderStyle`）＋音質バッジ（`Hi-Res` は `NeonCyanBrush` 強調、空時は `Collapsed`）。
  - クイックアクション 6 ボタン：`▶ 全曲再生`（`PrimaryButtonStyle`）、`🔀 シャッフル`・`⏭ 次に再生`・`＋ 最後に再生`・`＋ プレイリストに追加`（`SecondaryButtonStyle`）、`🗑 削除`（`DestructiveButtonStyle`）。収録曲 0 件時は再生・キュー・プレイリスト追加ボタンを無効化する。
- **収録曲リスト（`TracksListBox`）**:
  - 左端 `3px` 縦バー（選択中または再生中で表示）、機器転送選択 `CheckBox`（`IsSelectionMode == true` 時のみ表示・転送中は `IsEnabled="False"`, `Opacity="0.4"`）、トラック番号（`0` は `-`、再生中は `▶`）、お気に入りトグル（`IconButtonStyle`, `☆`/`★`）、曲名（再生中 `NeonCyanBrush`＋`SemiBold`）、アーティスト、形式＋音質バッジ（`ToolTip` に `QualityInfo`）、再生時間、プレイリスト追加 `+` ボタン（`IconButtonStyle`）。

## 6. インタラクション

- **操作トリガー**:
  - **戻り操作**: 「← アルバム一覧に戻る」ボタン、パンくずリストの親階層クリック、左サイドバー「アルバム」クリック、または表示中アルバム削除時の自動復帰により `ViewType.Albums` へ戻る。
  - **Hero 操作**: 全曲再生・シャッフル再生・次に再生・最後に再生・プレイリストに追加（`PlaylistSelectionDialog`）・削除（`CommonMessageDialog` 確認後に除外＆一覧へ復帰）。
  - **収録曲行操作**: 行クリック（`MouseLeftButtonDown` / `MouseLeftButtonUp`）で再生開始（子ボタン・`CheckBox` 押下時は行クリック再生を抑止）。
  - **右クリックメニュー**: 再生／停止、次に再生、最後に再生、お気に入りに追加／解除、プレイリストに追加...、プロパティ（`TrackPropertiesDialog`）、ファイルの場所を開く、削除（`CommonMessageDialog` 確認）。
