# LRC自動生成 UI仕様書

- **対応する原典（Canon）**: [歌詞表示・LRC自動生成 原典](../../../原典/機能要件/07_歌詞表示・LRC自動生成.md)
- **実装ファイル**: `LrcGeneratorView.xaml` / `LrcGeneratorView.xaml.cs` / `LrcGeneratorViewModel.cs`

## 1. 概要

対象楽曲（`Track`）の音声からタイムタグ付き同期歌詞ファイル（`.lrc`）をローカル生成・プレビュー確認・全体オフセット調整・個別行編集・保存するための専用 UI パネルです。
`DataContext` に `MainViewModel.LrcGenerator`（`LrcGeneratorViewModel`）を使用し、テキストファイル（`.txt`）からの強制アライメントと、音声からの直接文字起こしの 2 つの独立生成導線を提供します。

## 2. 画面イメージ（ASCII モックアップ）

```text
【入力・待機状態（モデル準備済み）】
+-----------------------------------------------------------------------------------------+
| ✨ LRC 自動生成   Midnight City - M83                              [← 歌詞へ戻る] [✕]   |
+-----------------------------------------------------------------------------------------+
| Whisper (base) [準備完了]  言語: [自動判定 ▼]                      [モデル指定] [再DL]  |
+-----------------------------------------------------------------------------------------+
| (未承諾時: 著作権ガイドライン確認カード / 承諾後: 常設注意バー + [詳細])                |
| 1. テキストファイル (.txt) から LRC を生成                                              |
| +-------------------------------------------------------------------------------------+ |
| | midnight_city.txt (UTF-8 / 32行)                                         [変更] [✕] | |
| +-------------------------------------------------------------------------------------+ |
| (非 UTF-8 検出時: 警告バナー [UTF-8 に変換して続行] [キャンセル])                       |
| [ テキストから LRC を生成 ]                                                             |
| --------------------------------------------------------------------------------------- |
| 2. 音声から直接文字起こし（.txt 不要）                                                  |
| [ 音声から文字起こしして LRC を生成 ]                                                   |
+-----------------------------------------------------------------------------------------+

【結果プレビュー・微調整・保存状態】
+-----------------------------------------------------------------------------------------+
| ✨ LRC 自動生成   Midnight City - M83                              [← 歌詞へ戻る] [✕]   |
+-----------------------------------------------------------------------------------------+
| オフセット: [-0.5s][-0.1s][+0.1s][+0.5s][リセット] +0.0s                   [↺ 再生成]  |
+-----------------------------------------------------------------------------------------+
|   [00:12.40]  Waiting in a car                                                    [✎]  |
| ┃ [00:16.85]  Waiting for a ride in the dark                                      [✎]  |
|   [00:21.10]  The night city grows                                                [✎]  |
+-----------------------------------------------------------------------------------------+
| (既存 .lrc あり時: 上書き確認バー [上書き保存する] [キャンセル])                        |
| 保存先: ...\Midnight City.lrc (UTF-8)                                    (保存完了通知) |
| [ LRC を保存 ]  [ 保存先フォルダを開く ]                                                |
+-----------------------------------------------------------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `MainWindow.xaml` 右側パネル（`Grid.Column="2"`）下部拡張領域（`Grid.Row="1"`）に `LyricsView`・`ListeningStatsView`・`SmartTagsView` と排他配置する（最小サイズ `MinWidth="260"`, `MinHeight="220"`）。
- **レイアウト構造（4 行 `Grid`: `Auto / Auto / * / Auto`）**:
  - **Row 0（パネルヘッダー：高さ `36px`）**: 左にアイコン＋`LRC 自動生成`（`14pt / SemiBold`）、中央に対象楽曲名（`TargetTrackDisplay`, 省略表示）、右に `← 歌詞へ戻る` と `✕`（`28×28px`）ボタン。
  - **Row 1（状態別ツールバー：`Auto`）**:
    - 入力・待機状態（`IsInputState`）：モデル名・状態バッジ・言語選択 `ComboBox`（`Width="112"`, `Height="24"`）・`モデル指定`・`再DL` ボタン。
    - 結果プレビュー状態（`IsPreviewState`）：オフセット調整ボタン群（`-0.5s` / `-0.1s` / `+0.1s` / `+0.5s` / `リセット`）・累計補正表示（`Consolas`）・`↺ 再生成` ボタン。
  - **Row 2（6 排他状態メインコンテンツ：`*`）**:
    1. **モデル未配置ガイド（`IsModelMissingState`）**: 案内文・バリデーションメッセージ・`標準モデルをダウンロード` / `配置済みモデル (.bin) を指定` ボタン。
    2. **モデルダウンロード中（`IsModelDownloadingState`）**: 見出し・進捗バー（`Height="6"`）・進捗文言・`キャンセル` ボタン。
    3. **入力・待機状態（`IsInputState`, `ScrollViewer` 内）**: 著作権ガイドライン確認カード（未承諾時）または常設注意バー＋詳細展開パネル（承諾後）、セクション 1（`.txt` ドロップゾーン・音声欠損／バリデーション／非 UTF-8 警告インラインバナー・`テキストから LRC を生成` ボタン）、区切り線、セクション 2（説明・AI 文字起こし注意書き・`音声から文字起こしして LRC を生成` ボタン）。
    4. **生成・文字起こし実行中（`IsGeneratingState`）**: フェーズ見出し・進捗バー（確定／不定切替）・パーセント表示・ステータスメッセージ・`キャンセル` ボタン。
    5. **結果プレビュー（`IsPreviewState`）**: `PreviewLinesListBox`（各行：左端 `3px` 縦バー・タイムスタンプ `Consolas`・歌詞本文・`✎` 編集ボタン。編集中は時刻 `TextBox` 幅 `82px`＋歌詞 `TextBox`＋`確定` / `取消`＋インラインエラーへ切替）。
    6. **エラー状態（`IsErrorState`）**: エラー見出し・説明文・`再試行` / `戻る` ボタン。
  - **Row 3（プレビュー時フッター：`Auto`, `IsPreviewState` のみ表示）**: 既存 `.lrc` 上書き確認インラインバー（`OverwriteConfirmBanner`）、保存失敗エラーインラインバー（`SaveErrorBanner`）、および保存先パス・完了メッセージ・`LRC を保存`・`保存先フォルダを開く` ボタン。

## 4. 適用するデザインシステム要素

- **サーフェス区分**:
  - **透過対象サーフェス**: 外側コンテナ・ヘッダー・ツールバー・フッターは `Transparent`（`1px` `BorderBrush` 区切り）。著作権ガイドラインカード／注意バー・`.txt` ドロップゾーン・各種インライン通知／非 UTF-8 警告バナーには `SurfaceCardBorderStyle`、上書き確認／保存エラーバーには `SurfacePanelBorderStyle` を適用。
  - **不透明維持サーフェス**: 言語 `ComboBox`、インライン編集 `TextBox`、バッジ、各ボタンは不透明維持。
- **主要カラートークン**:
  - `NeonCyanBrush`（アイコン・モデル状態バッジ・インラインバー左端 `3px` 強調縦バー・プレビュー選択行左端 `3px` 縦バー・タイムスタンプ・進捗バー充填・保存完了通知・エラー／検証メッセージ強調）
  - `TextForegroundBrush`（見出し・歌詞本文・ファイル名）、`SecondaryTextForegroundBrush`（対象曲名・補足説明・保存先パス）、`MutedTextForegroundBrush`（ヒント・注意書き）
  - `ControlBackgroundHighlightBrush` / `BorderBrush` / `ZebraOddBackgroundBrush`（進捗トラック・区切り線・プレビューリスト奇数行）
- **共通コントロールスタイル・ローカルスタイル**:
  - 共通スタイル: `SurfaceCardBorderStyle`, `SurfacePanelBorderStyle`, `PrimaryButtonStyle`, `SecondaryButtonStyle`, `AccentOutlineButtonStyle`（音声文字起こしボタン）, `SubtleButtonStyle`, `NeonComboBoxStyle`, `FormatBadgeBorderStyle`, `StandardListBoxItemStyle`, `StandardTextBoxStyle`。
  - ローカルスタイル: `LrcProgressBarStyle`（角丸 `4px`・確定／不定両対応）, `LrcPreviewListBoxTemplate`。
- **アイコンアセット**: `Presentation/Themes/Icons.xaml`（Google Material Symbols `Outlined`）から `IconAutoAwesome`（AI 自動生成スパークル）および `IconHelp`（`HelpInfoButton`）を参照する。

## 5. 構成要素と状態表現

- **著作権ガイドライン承諾状態**: 未承諾時（`NeedsCopyrightGuidelineAcceptance == true`）は `CopyrightGuidelineAcceptBanner` を表示して両生成ボタンを無効化し、承諾後（`HasAcceptedCopyrightGuideline == true`）は 1〜2 行の `CopyrightGuidelineNoticeBar` へ切り替え、`詳細` / `閉じる` で `CopyrightGuidelineDetailPanel` を開閉する。
- **`.txt` ドロップゾーンと非 UTF-8 警告**: ファイル未選択時と選択済み時（ファイル名・要約・`変更` / `✕`）を排他表示する。非 UTF-8 検出時は `EncodingWarningBanner` をドロップゾーン直下へ表示してテキスト生成ボタンをガードする。
- **キャンセル中表示**: モデル DL および生成実行中のキャンセル要求時（`IsCancelling == true`）はキャンセルボタン文言を `キャンセル中...` へ切り替える。
- **プレビュー行の選択・インライン編集**: 選択行は左端 `3px` の `NeonCyanBrush` 縦バーで強調する。`IsEditing == true` の行のみ入力欄と `確定` / `取消` ボタンへ切り替え、書式エラー時は行内に `EditErrorMessage` を表示する。
- **既存 `.lrc` がある楽曲での初期状態**: 対象楽曲に既存 `.lrc` が存在する場合は自動読込してプレビュー編集状態（`IsPreviewState`）で表示し、元の生成種別メタデータ（`[re:]`）を保持したまま全体オフセット調整・個別行編集・再保存を行える。ツールバーの `↺ 再生成` で入力・待機またはモデル未配置状態へ遷移する。

## 6. インタラクション

- **操作トリガー**:
  - `.txt` ドロップゾーンのクリック（`TextFileDropZone_MouseLeftButtonUp`）でファイル選択、ドラッグ＆ドロップ（`PreviewDragOver` / `DragLeave` / `Drop`）で `.txt` 読込を行う。
  - プレビュー行のクリック（`PreviewLineBorder_MouseLeftButtonUp`、非編集中のみ）で対象時刻へシーク確認を行い、`✎` で行編集開始、編集欄内の `Enter` / `Esc`（`EditTextBox_KeyDown`）で確定／取消を実行する。
  - 個別行編集確定および全体オフセット調整（連続操作合算）／リセットは独立ローカル履歴（`LocalUndoRedoService`）へ記録され、LRC 編集パネル表示中のみタイトルバー「編集」メニュー・`Ctrl+Z` / `Ctrl+Y` がローカル履歴へルーティングされる（インライン編集中はテキスト編集標準 Undo / Redo および `Esc` を最優先）。別曲切替・再生成・`.lrc` 再読込時はローカル履歴のみクリアし、`[re:]` メタデータと未保存状態を正確に追従させる。
  - ヘッダーの `← 歌詞へ戻る`（`BackToLyricsCommand`）で `LyricsView` へ戻り、`✕`（`CloseGeneratorCommand`）で下部拡張パネルを閉じる（生成・DL 中は無効化）。
  - `LRC を保存`（`SaveLrcCommand`）実行時、既存ファイルがある場合は `OverwriteConfirmBanner` を表示して上書き確認後に保存し、`保存先フォルダを開く`（`OpenSavedFolderCommand`）で保存先を開く。
  - モードレスヘルプボタン（`HelpInfoButton`）として、ヘッダーの `LrcGeneratorHelpButton`（2 つの生成方式と元音声非改変・上書き確認）、モデルバーの `LrcModelHelpButton`（`tiny` / `base` / `small` モデル管理・オフライン動作）、オフセットバーの `LrcOffsetHelpButton`（オフセット正負方向・個別行編集・`[re:]` メタデータ保持・上書き保護）を配置する。
