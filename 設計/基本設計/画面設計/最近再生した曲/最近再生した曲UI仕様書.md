# 最近再生した曲 UI仕様書

- **対応する原典（Canon）**: [リスニング統計 原典](../../../原典/機能要件/09_リスニング統計.md) / [楽曲再生・再生制御 原典](../../../原典/機能要件/01_楽曲再生・再生制御.md)
- **実装ファイル**: `RecentView.xaml` / `RecentView.xaml.cs` / `TrackListColumnLayout.cs` / `RecentViewModel.cs` / `RecentTrackItemViewModel.cs`

## 1. 概要

再生履歴（`RecentTrackItemViewModel` / `Track`）を新しい順（最大 100 件）に一覧表示し、履歴内検索・再再生・お気に入り登録・個別除外・全クリアを行うメイン画面です。
`DataContext` には `MainViewModel.Recent`（`RecentViewModel`）を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
+--------------------------------------------------------------------------------------------------------------------+
| [▶ 履歴から再生]  [履歴をクリア]    [履歴内を検索...                            ✕]              最近再生した 42 曲 |
+--------------------------------------------------------------------------------------------------------------------+
|   | [Art] | 再生日時         | ★ | タイトル                     | アーティスト          | アルバム         | 時間  |
|---+-------+------------------+---+------------------------------+-----------------------+------------------+-------|
| | | [24]  | 2026/09/11 21:15 | ★ | Midnight City                | M83                   | Hurry Up, We'... | 04:03 |
|   | [24]  | 2026/09/11 21:11 | ☆ | Starboy                      | The Weeknd            | Starboy          | 03:50 |
|   | [24]  | 2026/09/11 21:05 | ★ | Get Lucky (feat. Pharrell)   | Daft Punk             | Random Access... | 06:09 |
|   | [24]  | 2026/09/11 20:59 | ☆ | Instant Crush                | Daft Punk             | Random Access... | 05:37 |
+--------------------------------------------------------------------------------------------------------------------+
  ^ 選択行または再生中行: 左端 3px アクセント縦バー / ダブルクリックで即時再生
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow` 中央ワークスペース（`CurrentViewType = ViewType.Recent`）。
- **レイアウト構造（ルート 3 行 `Grid`, `Background="Transparent"`）**:
  - `Row 0 (Auto)`: ツールバー（`Padding="12,10"`, 下部 `1px` 境界線）。通常幅（`>= 700px`）は 1 行 3 列構成（操作ボタン群 `Auto`、検索ボックス `*` `MinWidth="120"` `MaxWidth="360"`、件数サマリー `Auto`）。狭幅（`< 700px`）では 2 段配置（上段: 操作ボタン群＋サマリー、下段: 検索ボックス全幅）へ自動切替する。
  - `Row 1 (Auto, Height="30")`: 固定カラムヘッダー（`Padding="2,0"`, 8 列：`4` / `32` / `125` / `34` / `2.5*` / `1.6*` / `1.6*` / `80`）。`TrackListColumnState`（`Profile="Recent"`）によりヘッダーと全行の列幅・表示状態を同期し、表示幅 `< 700px` でアルバム列、`< 560px` で再生日時列、`< 440px` でアーティスト列を段階的に非表示化してタイトル列の表示幅を確保する。WPF 既定 `ListBox` テンプレート内 `Border` の `Padding="1"`（1px、`BorderThickness="0"` 指定時も残存）および `StandardListBoxItemStyle` の `BorderThickness="1"`（1px）と列位置を一致させるため左右 `2px` パディングを設け、右端「時間」列は右側にオーバーレイされる右側パネル開閉ハンドル `<`（通常幅 `18px`・ホバー時 `24px`）との重なりを回避するため、ヘッダ・行とも右余白 **`28px`**（`Margin="4,0,28,0"`）を確保し、テキスト表示領域 `48px` を維持する。また縦スクロールバー表示幅に応じてヘッダー右マージンを自動同期する。
  - `Row 2 (*)`: 履歴リスト `RecentListBox`（行高 `36px`）および 0 件時の Empty State 表示（`Margin="24"`, `TextWrapping="Wrap"`, `TextAlignment="Center"`）。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **透過対象サーフェス**: ツールバーおよび列ヘッダー（`SurfacePanelBorderStyle`）、ルート `Grid`・`ListBox` 背景は `Transparent`。
  - **不透明維持サーフェス**: 検索ボックス（`SearchBoxBorderStyle` / `SearchBoxTextBoxStyle`）、操作ボタン・コンテキストメニュー。
- **主要カラートークン**:
  - `NeonCyanBrush`（左端 `3px` 縦バー、お気に入り `★`、再生中曲名）
  - `TextForegroundBrush`（曲名）、`SecondaryTextForegroundBrush`（アーティスト名・サマリー・Empty State 見出し）、`MutedTextForegroundBrush`（再生日時・アルバム名・再生時間・未登録 `☆`・Empty State 補足）
  - `ControlBackgroundBrush`（サムネイル枠背景）
- **共通コントロールスタイル**:
  - `SurfacePanelBorderStyle`、`PrimaryButtonStyle`、`SecondaryButtonStyle`、`SearchBoxBorderStyle`、`SearchBoxTextBoxStyle`、`ColumnHeaderTextStyle`、`StandardListBoxItemStyle`。

## 5. 構成要素と状態表現

- **ツールバー**:
  - 「▶ 履歴から再生」（`PrimaryButtonStyle`, `PlayFromHistoryCommand`）。
  - 「履歴をクリア」（`SecondaryButtonStyle`, `IsEnabled="{Binding HasHistory}"`）。履歴 0 件時は無効化（`Opacity="0.45"`）。
  - 検索ボックス（曲名・アーティスト・アルバム横断フィルタ、空文字時はクリア `✕` ボタンを非表示）。
  - 履歴件数サマリー（`SummaryText`）。
- **履歴リスト行（`RecentListBox`）**:
  - 左端 `3px` 縦バー（選択中または再生中で `Opacity="1"`）、`24×24px` 角丸 `3px` サムネイル、再生日時（`PlayedAtDisplay`, `11pt`）、お気に入りトグル（`☆`/`★`）、曲名（`13pt / SemiBold`、再生中 `NeonCyanBrush`）、アーティスト（`11pt`）、アルバム（`11pt`）、再生時間（列幅 `80px`, 右寄せ `11pt`, 右余白 `28px`）。
- **空状態（Empty State）**: `IsEmpty == true` 時に表示。`HasHistory == false` の場合は「再生履歴がありません」、`HasHistory == true`（検索 0 件）の場合は「検索条件に一致する履歴がありません」へ見出しと案内文言を切り替える。
- **ヘルプ表示方針**: 履歴閲覧・クリア中心の単純一覧画面のため、視覚ノイズ抑制を優先し `HelpInfoButton`（`？` アイコン）は配置せず、短い操作説明は `ToolTip` のみで提供する。

## 6. インタラクション

- **操作トリガー**:
  - **ダブルクリック**: 対象行のダブルクリックで表示中履歴リストをコンテキストとして即時再生（`PlayEntryCommand`）。行内ボタン・スクロールバー・余白起点は除外する。
  - **シングルクリック**: 行選択、および行内お気に入りボタンによる `ToggleFavoriteCommand` 実行。
  - **履歴をクリア**: クリック時に共通カスタム確認ダイアログを表示し、確定で全件クリアおよびトースト通知を発行する。
  - **右クリックメニュー**: 再生、次に再生、最後に再生（キューに追加）、お気に入りに追加／解除、プレイリストに追加...、履歴から削除（`RemoveEntryCommand`）。
  - **手動リフレッシュ同期**: 手動画面リフレッシュ時は `LoadHistoryAsync` により永続化リポジトリから再生履歴をバックグラウンド非同期で再読み込みし表示リストを更新する（読み込み失敗時は既存表示を破壊せずエラーを通知）。
