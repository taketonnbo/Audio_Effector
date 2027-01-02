# プレイリスト追加ダイアログ UI仕様書

- **対応する原典（Canon）**: [プレイリスト管理 原典](../../../原典/機能要件/04_プレイリスト管理.md)
- **実装ファイル**: `PlaylistSelectionDialog.xaml` / `PlaylistSelectionDialog.xaml.cs` / `PlaylistViewModel.cs`

## 1. 概要

単曲・アルバム全曲・または複数選択された楽曲（`Track`）を追加する先のプレイリスト（`UserPlaylist`）を検索・選択する共通モーダルダイアログです。
全曲一覧・アルバム・アーティスト・お気に入り・最近再生した曲・リスニング統計など複数画面のコンテキストメニューから起動され、インクリメンタル検索・2×2 サムネイル一覧・ダブルクリック即時確定を提供します。

## 2. 画面イメージ（ASCII モックアップ）

```text
+---------------------------------------------------+
| プレイリストに追加                           [ ✕ ]|
+---------------------------------------------------+
| 「Midnight City」を追加するプレイリストを選択:    |
| +-----------------------------------------------+ |
| | プレイリストを検索...                     [✕] | |
| +-----------------------------------------------+ |
| +-----------------------------------------------+ |
| | [2x2] Driving Beats                           | | <- 選択行 (NeonCyan 文字 + 強調背景)
| |       32 曲                                   | |
| | [2x2] Chillout Lounge                         | |
| |       45 曲                                   | |
| | [2x2] Synthwave 80s                           | |
| |       28 曲                                   | |
| | [ ♪ ] Empty Playlist                          | | <- 0曲時は ♪ フォールバック
| |       0 曲                                    | |
| +-----------------------------------------------+ |
|                        [   追加   ] [ キャンセル ]|
+---------------------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: 独立モーダルダイアログ（ウィンドウタイトル `プレイリストに追加`, `400×480px`, `ResizeMode="NoResize"`, `WindowStartupLocation="CenterOwner"`）。
- **レイアウト構造（ルート `Grid`, `Margin="16"`, 4 行構成：`Auto / Auto / * / Auto`）**:
  - **Row 0（見出し：`Auto`）**: `HeaderTextBlock`（対象楽曲名／曲数案内、`14pt / SemiBold`, 省略表示・フルテキスト `ToolTip` 付き）。
  - **Row 1（検索ボックス：`Auto`）**: `SearchBoxBorderStyle` 内に `SearchTextBox`・プレースホルダー（`プレイリストを検索...`, 空文字時のみ表示）・クリアボタン `✕`（`26×26px`, 入力あり時のみ表示）を配置。
  - **Row 2（プレイリスト一覧＋エンプティ状態：`*`）**: 外枠 `Border`（角丸 `4px`）内に `PlaylistsListBox`（各行：`36×36px` 角丸 `4px` の 2×2 ミニサムネイル〔0 曲時は `♪` フォールバック〕＋プレイリスト名 `13pt`〔最大 100 文字、`UserPlaylist.MaxNameLength` 統一〕＋曲数 `{N} 曲` `11pt`〔合計再生時間は非表示〕）と、0 件／検索該当なし時のエンプティ状態表示（`EmptyTitle` / `EmptySubtitle`）を重ね配置。
  - **Row 3（アクションボタン：`Auto`）**: 右寄せで `追加`（`92×32px`）・`キャンセル`（`92×32px`, `IsCancel="True"`, 間隔 `10px`）を配置。

## 4. 適用するデザインシステム要素

- **サーフェス区分**: 不透明維持サーフェス（ウィンドウ・検索欄・リスト枠・サムネイル背景・ボタンのすべてを不透明維持）。OS 標準タイトルバーは `WindowThemeHelper.EnableTitleBarTheme(this)` により現在の UI テーマ（`Dark` / `Light` / `System`）へ即時追従する。
- **主要カラートークン**:
  - `WindowBackgroundBrush`（ダイアログ背景）、`ControlBackgroundBrush`（リスト枠背景）、`PanelBackgroundBrush`（サムネイル枠下地）、`BorderBrush`（リスト枠・サムネイル枠境界線）
  - `NeonCyanBrush`（選択中プレイリスト名強調・`追加` ボタン背景・検索欄フォーカス枠）
  - `TextForegroundBrush`（見出し・通常プレイリスト名）、`SecondaryTextForegroundBrush`（エンプティ見出し）、`MutedTextForegroundBrush`（プレースホルダー・クリアボタン・サムネイル `♪`・曲数・エンプティ補足）
- **共通コントロールスタイル**: `SearchBoxBorderStyle`, `SearchBoxTextBoxStyle`, `StandardListBoxItemStyle`（プレイリスト一覧行）, `PrimaryButtonStyle`（`OkButton`）, `SecondaryButtonStyle`（`CancelButton`）。

## 5. 構成要素と状態表現

- **検索ボックス状態**: `SearchKeyword` が空文字のときはプレースホルダーを表示してクリアボタン `✕` を `Collapsed` とし、入力あり時はプレースホルダーを隠してクリアボタンを表示する。絞り込みで選択中項目が除外された場合は選択状態をクリアする。
- **一覧行選択状態**: `ListBoxItem.IsSelected == true` のとき、行コンテナが共通ハイライト表示となるとともに、プレイリスト名が `NeonCyanBrush`・`SemiBold` へ切り替わる。
- **エンプティ状態（`IsEmpty == true`）**: プレイリスト 0 件時と検索ヒット 0 件時で案内見出し・補足を出し分けて中央表示する。
- **`追加` ボタンの無効状態**: プレイリスト未選択時（`CanAdd == false`）は `OkButton` を無効化（`Opacity="0.45"`）し、`ToolTipService.ShowOnDisabled="True"` で案内ツールチップ（`AddButtonToolTip`）を表示する。

## 6. インタラクション

- **操作トリガー**:
  - 検索ボックス入力（`UpdateSourceTrigger=PropertyChanged`）で `FilteredPlaylists` をリアルタイム絞り込みし、`✕` ボタン（`ClearSearchButton_Click`）で検索語をクリアする。
  - プレイリスト行選択後の `追加` ボタンクリック（`OkButton_Click`）、またはプレイリスト行のダブルクリック（`PlaylistsListBox_MouseDoubleClick`）で確定（`DialogResult = true`）し、呼び出し元が対象楽曲の追加と非ブロッキングトースト通知を行う。
  - `キャンセル` ボタンクリックまたは `Esc` キー押下で取り消し（`DialogResult = false`）する。
  - ダイアログへ供給される一覧（`PlaylistViewModel.UserPlaylists`）は手動画面リフレッシュ（`ReloadPlaylistsFromRepositoryAsync`）および MCP サーバからの IPC 自動同期（`SyncPlaylistsFromRepositoryAsync`）によって外部変更を含む最新状態へ同期される。本ダイアログは左サイドバーのピン留め状態に依存せず全プレイリストを追加候補として表示し、楽曲追加に伴う `UpdatedAt` 更新は `PlaylistViewModel.PlaylistsChanged` を通じて左サイドバーの表示順へ反映される。なお、楽曲追加の永続化時に例外が発生した場合は `PlaylistViewModel` 側で元例外を NLog へ記録したうえで、`UserFacingErrorMessageResolver` による日本語エラーメッセージを通知する。
