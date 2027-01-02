# タグクラウド管理・スマートミックス生成 UI仕様書

- **対応する原典（Canon）**: [スマートタグ・スマートミックス 原典](../../../原典/機能要件/08_スマートタグ・スマートミックス.md)
- **実装ファイル**: `SmartTagsView.xaml` / `SmartTagsView.xaml.cs` / `SmartTagsViewModel.cs`

## 1. 概要

対象楽曲（`Track`）または所属アルバム全曲に対するカスタムタグの付与・解除、および全タグのタグクラウドと AND / OR 条件指定によるスマートミックス即時再生を行う上下 2 分割パネルです。
メインウィンドウ右側パネル下部拡張領域の `タグ` タブに配置され、`DataContext` に `MainViewModel.SmartTags`（`SmartTagsViewModel`）を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
+-----------------------------------------------------------------------------------------+
|         歌詞          |      ダッシュボード      |          タグ                         |
|                                                  +==================+                   |
+-----------------------------------------------------------------------------------------+
| +-------------------------------------------------------------------------------------+ |
| | [選択中の曲を表示中]                                           [ 再生中の曲に戻す ] | |
| | Midnight City                                                                       | |
| | M83                                                                                 | |
| | (●) この曲   ( ) アルバム全曲 (12曲)                                                | |
| | [#Chill ×]  [#Night ×]                                                              | |
| | [ ch________________________ ]  [ 追加 ]                                            | |
| | +---------------------------------------------------------------------------------+ | |
| | | #Chillout                                                                       | | |
| | | #MyChill                                                                        | | |
| | +---------------------------------------------------------------------------------+ | |
| +-------------------------------------------------------------------------------------+ |
| +-------------------------------------------------------------------------------------+ |
| | タグクラウド & スマートミックス                        [ AND | OR ]    [ クリア ]   | |
| | 8 曲一致                                                          #Chill & #Night   | |
| |                                                                                     | |
| | [*#Chill (18)*]  [*#Night (12)*]  [#Drive (9)]  [#Study (7)]  [#Ambient (4)]        | |
| |                                                                                     | |
| | [     ▶ スマートミックスを再生     ] [  ＋ プレイリスト保存  ] | |
| +-------------------------------------------------------------------------------------+ |
+-----------------------------------------------------------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow.xaml` 右側パネル（`Grid.Column="2"`）下部拡張領域（`Grid.Row="1"`）内、3 タブバー直下に他拡張パネルと排他配置する（`IsTagsViewVisible` 連動）。
- **レイアウト構造（ルート `Grid`, `Margin="14,10"`, 上下 2 分割：`Row 0 (*, MinHeight=150)` / `Row 1 (10px)` / `Row 2 (*, MinHeight=150)`）**:
  - **上部カード（この曲のタグ編集：`ScrollViewer` 内包）**:
    1. 再生中以外の曲表示バナー（`選択中の曲を表示中` バッジ＋`再生中の曲に戻す` ボタン、`IsShowingNonPlayingTrack` 時のみ表示）
    2. 対象曲名（`13pt / SemiBold`）・アーティスト名（`11pt`）
    3. 編集スコープ切替ラジオボタン（`この曲` / `AlbumScopeLabel`）
    4. 付与済みタグチップ一覧（`WrapPanel` 折り返し、各チップに `#タグ名`＋`×` ボタン。未付与時は案内文を表示）
    5. タグ入力欄（`*`）＋`追加` ボタン（`Auto`）
    6. オートコンプリート候補パネル（`AutocompleteSuggestionsPanel`、`HasAutocompleteSuggestions` 時のみ展開。空クエリ時も既存タグがあれば上限 8 件を展開表示）
  - **下部カード（タグクラウド＆スマートミックス：4 行 `Grid` `Auto / Auto / * / Auto`）**:
    1. ヘッダー行：タイトル `タグクラウド & スマートミックス`、`[AND | OR]` セグメント切替、`クリア` ボタン
    2. ステータス行：一致曲数（`MatchedTrackCountDisplay`）＋右寄せミックス名プレビュー（`PreviewSmartMixName`）
    3. タグクラウド領域（`ScrollViewer`＋`WrapPanel` で `#タグ名 (N)` チップ一覧、未登録時はエンプティ案内文）
    4. 下部アクション行（横 2 列 `Grid`: `1.25* / 8px / *`）：左側に `▶ スマートミックスを再生`（`GenerateSmartMixButton`）、右側に `＋ プレイリスト保存`（`SaveSmartMixAsPlaylistButton`）を並置

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **透過対象サーフェス**: 外側 `Border` は `Transparent`、上下 2 つのセクションカードには `SurfaceCardBorderStyle` を適用。
  - **不透明維持サーフェス**: タグ入力欄（`SearchBoxBorderStyle` / `SearchBoxTextBoxStyle`）、オートコンプリート候補パネル（`PanelBackgroundBrush` / `BorderBrush`, 角丸 `6px`）、AND/OR セグメント外枠（`PanelBackgroundBrush` / `BorderBrush`）、タグチップ・各ボタンは不透明維持。
- **主要カラートークン**:
  - `NeonCyanBrush`（選択中曲バッジ・付与済みタグ文字・選択中タグクラウドチップ背景／枠線・一致曲数強調・候補ホバー文字・`×` ホバー文字）
  - `InverseTextForegroundBrush`（選択中タグクラウドチップ文字・選択中 AND/OR 文字）
  - `TextForegroundBrush`（曲名・見出し・選択中スコープ・非選択タグチップ文字）、`SecondaryTextForegroundBrush`（アーティスト名・ミックス名プレビュー・非選択スコープ）、`MutedTextForegroundBrush`（未登録案内文）
  - `PanelBackgroundBrush` / `ControlBackgroundHighlightBrush` / `BorderBrush`（候補パネル・非選択チップ・ホバー背景・境界線）
- **共通コントロールスタイル・ローカルスタイル**:
  - 共通スタイル: `SurfaceCardBorderStyle`, `StatusBadgeBorderStyle`, `AccentOutlineButtonStyle`（`再生中の曲に戻す`・`クリア`・`＋ プレイリスト保存`）, `TagChipBorderStyle`, `SearchBoxBorderStyle`, `SearchBoxTextBoxStyle`, `PrimaryButtonStyle`（`追加`・`▶ スマートミックスを再生`）, `SegmentToggleButtonStyle`（`AND` / `OR`）。
  - ローカルスタイル: `TagChipRemoveButtonStyle`（`×`）, `TagCloudChipButtonStyle`（角丸 `12px` ピル、選択時 `NeonCyanBrush`＋`InverseTextForegroundBrush`）, `AutocompleteItemButtonStyle`, `ScopeRadioButtonStyle`。

## 5. 構成要素と状態表現

- **再生中以外の曲表示バナー**: 右側プレイリスト等から他楽曲を表示しているとき（`IsShowingNonPlayingTrack == true`）のみバッジを表示し、再生中楽曲が存在する場合（`CanReturnToPlayingTrack == true`）は `再生中の曲に戻す` ボタンを表示する。
- **タグ付与済み／未付与の排他表示**: `HasTargetTrackTags` に応じて付与済みタグチップ一覧と「この曲にはまだタグが登録されていません。」を排他表示する。
- **タグクラウド選択状態とエンプティ状態**: `HasAnyTags == false` 時は案内文を中央表示する。各タグチップは `IsSelected == true` で `NeonCyanBrush` 背景＋`InverseTextForegroundBrush` 文字・`SemiBold` へ切り替わり、非選択ホバー時は枠線を `NeonCyanBrush` へ強調する。
- **ミックス名プレビューと操作ボタン**: タグ選択中（`HasSelectedTags == true`）のみプレビュー名を表示し、一致曲数 0 件時は `GenerateSmartMixCommand` / `SaveSmartMixAsPlaylistCommand` 無効化により両ボタンを非活性表示（`Opacity="0.45"`）とする。保存実行中（`IsSavingSmartMix == true`）は `SaveSmartMixAsPlaylistCommand` のみを一時非活性として二重実行を防止する。

## 6. インタラクション

- **操作トリガー**:
  - タグ入力欄への入力（`UpdateSourceTrigger=PropertyChanged`）・空クエリ表示・スコープ切替・タグ追加／解除に連動して既存タグのオートコンプリート候補（大文字・小文字区別、前方一致優先→使用件数降順→コードポイント順、最大 8 件、単曲スコープ時は既付与タグ除外）を即時更新・表示し、候補クリック（`SelectSuggestionCommand`）または `Enter` キー／`追加` ボタン（`AddTagCommand`）で現在スコープ（`この曲` / `アルバム全曲`）へタグを追加する。
  - タグ表記は大文字・小文字を区別して独立管理し（例: `#Chill` と `#chill` は別タグ）、前後空白および先頭 `#` / `＃` 除去後の完全一致のみ重複排除する。
  - 付与済みタグチップの `×` クリックで `RemoveTagCommand` を実行してタグを解除する。
  - 単曲・アルバム全曲一括のタグ追加・解除は、大文字・小文字を区別して実際に変化した楽曲差分のみを共通 `IUndoRedoService` へ 1 操作 = 1 履歴で記録する（変更 0 件時は非記録）。Undo / Redo で既存付与曲を剥がさずに復元・0 件消滅タグの復活・タグクラウド／オートコンプリート即時同期を行い、タグ入力欄フォーカス中の `Ctrl+Z` / `Ctrl+Y` はテキスト編集標準 Undo / Redo を優先する。
  - タグクラウドチップクリック（`ToggleTagSelectionCommand`）・`AND` / `OR` 切替（`SetMatchModeCommand`）・`クリア`（`ClearSelectedTagsCommand`）で選択状態と一致曲数を即時更新する。
  - `▶ スマートミックスを再生` クリック（`GenerateSmartMixCommand`）で一致楽曲のスマートミックスを再生開始し、完了時に非ブロッキング成功トースト通知を表示する。
  - `＋ プレイリスト保存` クリック（`SaveSmartMixAsPlaylistCommand`）で `SmartTagsApplicationService.GenerateSmartMixAsync`（`SaveAsPlaylist = true`、名称は `Smart Mix: <PreviewSmartMixName>` ベース・最大 100 文字）を実行し、既存同名プレイリスト重複時は警告トーストで安全中止、保存失敗時はエラートーストで安全復帰、保存成功時は左サイドバー「プレイリスト」一覧（`PlaylistViewModel.ReloadPlaylistsFromRepositoryAsync`）を即時最新化して成功トースト通知を表示する。
  - 再生中以外の曲表示時は `再生中の曲に戻す`（`ReturnToPlayingTrackCommand`）で対象を現在再生中楽曲へ戻す。
  - MCP サーバからの IPC 自動同期通知（`sync_smart_tags` → `SmartTagsViewModel.SyncFromRepository`）受信時は、タグパネル表示中であればタグクラウド・対象曲タグ一覧・一致曲数（削除済み選択タグの自動解除含む）を即時最新化し、非表示時は次回表示時の遅延再描画を予約する。
  - モードレスヘルプボタン（`HelpInfoButton` / `IconHelp`）として、スコープ切替横の `SmartTagsHelpButton`（表記ルール・大文字小文字区別・0 件自動消滅・元音声非改変・単曲／アルバム全曲スコープ）および AND/OR 切替横の `SmartMixHelpButton`（AND/OR 抽出・0 件時未実行）を配置する。
