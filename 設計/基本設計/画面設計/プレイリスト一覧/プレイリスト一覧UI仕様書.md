# プレイリスト一覧 UI仕様書

- **対応する原典（Canon）**: [プレイリスト管理 原典](../../../原典/機能要件/04_プレイリスト管理.md) / [楽曲再生・再生制御 原典](../../../原典/機能要件/01_楽曲再生・再生制御.md)
- **実装ファイル**: `PlaylistSelectorView.xaml` / `PlaylistSelectorView.xaml.cs` / `PlaylistViewModel.cs` / `PlaylistItemViewModel.cs`

## 1. 概要

ユーザーが作成したプレイリスト（`UserPlaylist` / `PlaylistItemViewModel`）を一覧表示・検索・ソート・新規作成・名称変更・削除する、2 ペイン統合ビュー（`PlaylistSelectorView`）の全体骨格および左ペイン（マスター一覧）の UI 仕様を定義します。
`DataContext` には `MainViewModel.Playlist`（`PlaylistViewModel`）を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
+-----------------------------------+----+-------------------------------------------------------------------+
| [  ＋ 新規プレイリスト作成       ] |    |                                                                   |
| [プレイリストを検索...         ✕] |    |                                                                   |
| [更新日順 ▼]                 [▼] |    |                                                                   |
+-----------------------------------+    |  右ペイン: 選択中プレイリスト詳細＆楽曲一覧                       |
| | [2x2] Driving Beats             |    |  （コンパクト Hero ヘッダー・楽曲内検索・D&D対応楽曲テーブル）     |
| |       32 曲                     |    |                                                                   |
|   [2x2] Chillout Lounge           | || |  ※詳細は「プレイリスト内楽曲 UI仕様書」を参照                      |
|         45 曲                     |    |                                                                   |
|   [2x2] Synthwave 80s             |    |                                                                   |
|         28 曲                     |    |                                                                   |
|   [ ♪ ] Empty Playlist            |    |                                                                   |
|         0 曲                      |    |                                                                   |
+-----------------------------------+    |                                                                   |
| 全 4 件のプレイリスト              |    |                                                                   |
+-----------------------------------+----+-------------------------------------------------------------------+
  ^ 左ペイン (260px / 160〜420px・狭幅時は上限を動的制限)  ^ GridSplitter (4px)
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow` 中央ワークスペース（`CurrentViewType = ViewType.Playlists` および互換ルート `ViewType.PlaylistTracks` で同一キャッシュを共有）。
- **レイアウト構造（ルート 3 列 `Grid`, `Background="Transparent"`）**:
  - `Column 0 (Width="260", MinWidth="160", MaxWidth="420")`: 左ペイン（マスター一覧）。全体幅 `< 720px` の狭幅時は右ペインの潰れを防ぐため `MaxWidth` を `160px〜220px`（全体幅の 34%）へ動的制限する。3 行構成：`Row 0 (Auto)` 上部操作（新規作成ボタン・検索ボックス・ソート行）、`Row 1 (*)` プレイリスト一覧 `PlaylistsListBox`＋Empty State、`Row 2 (Auto)` 総件数フッター（`TextTrimming="CharacterEllipsis"`）。
  - `Column 1 (Width="4")`: `GridSplitter`（`ResizeBehavior="PreviousAndNext"`, `Cursor="SizeWE"`, 背景 `Transparent`）。
  - `Column 2 (*)`: 右ペイン（選択中プレイリスト詳細・楽曲一覧。Hero ヘッダーツールバーは幅に応じて 1 行 ⇔ 2 段自動切替、詳細は「プレイリスト内楽曲 UI仕様書」を参照）。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **透過対象サーフェス**: 左ペイン外枠（`SurfacePanelBrush` / `SurfacePanelBorderBrush`, 右端 `1px` 境界線）、ルート `Grid`・`ListBox` 背景は `Transparent`。
  - **不透明維持サーフェス**: 検索ボックス（`SearchBoxBorderStyle` / `SearchBoxTextBoxStyle`）、ソート `ComboBox`（`NeonComboBoxStyle`）、サムネイル枠（`ControlBackgroundBrush` / `BorderBrush`）、操作ボタン・コンテキストメニュー。
- **主要カラートークン**:
  - `NeonCyanBrush`（左端 `3px` 選択アクセントバー）
  - `TextForegroundBrush`（プレイリスト名 `13pt / SemiBold`）、`SecondaryTextForegroundBrush`（フッター件数・Empty State 見出し）、`MutedTextForegroundBrush`（曲数・プレースホルダー・フォールバック `♪`・Empty State 補足）
- **共通コントロールスタイル**:
  - `PrimaryButtonStyle`、`SecondaryButtonStyle`、`SearchBoxBorderStyle`、`SearchBoxTextBoxStyle`、`NeonComboBoxStyle`、`StandardListBoxItemStyle`。

## 5. 構成要素と状態表現

- **上部操作エリア**:
  - 「＋ 新規プレイリスト作成」ボタン（`PrimaryButtonStyle`, 高さ `32px`, `CreatePlaylistCommand`）。
  - 検索ボックス（`PlaylistSearchKeyword` バインド、空文字時はプレースホルダー表示かつクリア `✕` 非表示）。
  - ソート基準 `ComboBox`（更新日順／名前順／曲数順）および昇降順トグルボタン（`▲` / `▼`）。
- **プレイリスト一覧（`PlaylistsListBox`）**:
  - 各行は左端 `3px` 選択バー（選択時のみ `Opacity="1"`）、`40×40px` 角丸 `4px` の 2×2 分割サムネイル（背景にフォールバック `♪`、`Thumbnail1`〜`Thumbnail4` を左上→右上→右下→左下へ配置）、プレイリスト名（省略表示）、曲数（`{TrackCount} 曲`）で構成する（合計再生時間は右ペインの Hero ヘッダーのみに表示し、左ペイン一覧行では非表示。表記規則は「プレイリスト内楽曲 UI仕様書」を参照）。
- **空状態・フッター**:
  - `IsPlaylistListEmpty == true` 時は `PlaylistListEmptyTitle` / `PlaylistListEmptySubtitle` を中央表示する。
  - 最下部フッターに上部 `1px` 境界線（`BorderBrush`）と総数サマリー（`PlaylistCountSummaryText`）を表示する。
- **ヘルプボタン配置方針**: 左ペイン一覧（狭幅・操作密度高）には `HelpInfoButton` を配置せず、短い操作説明は `ToolTip` に委ねる。永続識別子・重複スキップ・オフライン保持・ドラッグ＆ドロップ並べ替え等の詳細ヘルプは右ペイン見出しの `PlaylistTracksHelpButton`（詳細は「プレイリスト内楽曲 UI仕様書」を参照）へ集約する。

## 6. インタラクション

- **操作トリガー**:
  - **選択切替**: 左ペイン行クリック（またはパンくずドロップダウン選択）で `SelectedPlaylistItem` を切り替え、画面遷移なしで右ペイン詳細・楽曲一覧を即時更新する。
  - **新規作成・名称変更**: 「＋ 新規プレイリスト作成」または右クリック「名前の変更」で `InputBox`（日本語入力・最大 100 文字〔`UserPlaylist.MaxNameLength` 統一〕・重複バリデーション付き。OS 標準タイトルバーは `WindowThemeHelper` で UI テーマ追従）を表示し、完了時に成功トーストを発行する。
  - **右クリックメニュー**: 再生（`PlayPlaylistCommand`）、シャッフル再生（`ShufflePlayPlaylistCommand`）（いずれもオフライン状態の楽曲を除外し利用可能楽曲のみを再生対象とし、利用可能楽曲が 0 件の場合は再生しない）、名前の変更（`RenamePlaylistCommand`）、削除（`DeletePlaylistCommand`、`CommonMessageDialog` 確認〔OS 標準タイトルバーは `WindowThemeHelper` で UI テーマ追従〕後に削除し情報トーストを発行）。名称変更・削除の UI 操作は共通 `IUndoRedoService` へ記録され、`Ctrl+Z` / `Ctrl+Y` 等から同一 `PlaylistId` で復元・再適用できる。
  - **ペイン幅変更**: 中央 `GridSplitter` ドラッグで左ペイン幅を `160px〜420px`（全体幅 `< 720px` 時は上限 `160px〜220px`）の範囲で調整可能。
  - **手動リフレッシュ・MCP IPC 自動同期**: 手動画面リフレッシュ（`ReloadPlaylistsFromRepositoryAsync`）および MCP サーバからの IPC 通知（`sync_playlists` → `SyncPlaylistsFromRepositoryAsync`）時は、初回ロード済みであってもバックグラウンド非同期で永続化リポジトリから一覧を強制再読み込みし、左ペイン検索・ソート条件を維持したまま外部追加・改名・削除を反映する（読み込み・保存・削除失敗時は既存一覧を破壊せず、元例外を NLog へ記録のうえ `UserFacingErrorMessageResolver` による日本語エラーメッセージを `LastErrorMessage` および通知ダイアログへ表示する）。
