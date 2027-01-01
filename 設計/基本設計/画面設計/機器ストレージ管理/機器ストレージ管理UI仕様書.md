# 機器ストレージ管理 UI仕様書

- **対応する原典（Canon）**: [機器転送・同期 原典](../../../原典/機能要件/06_機器転送・同期.md) / [プロジェクト憲法](../../../原典/共通/00_プロジェクト憲法.md)（`[CN-APP-010]`）
- **実装ファイル**: `DeviceManagerDialog.xaml` / `DeviceManagerDialog.xaml.cs` / `DeviceManagerViewModel.cs`

## 1. 概要

接続中機器（`Device`）に保存されているアルバム（`DeviceAlbumItemViewModel`）および楽曲（`DeviceTrackItemViewModel`）を一覧表示し、不要データの削除および PC 指定フォルダへの逆転送（インポート）を行うモーダルダイアログです。
機器転送画面の `⚙ Manage` ボタンから起動され、`DataContext` に `DeviceManagerViewModel` を使用します。

## 2. 画面イメージ（ASCII モックアップ）

```text
+---------------------------------------------------------------------------------------------------+
| Device Storage Manager                                                                    [_][□][✕]|
+---------------------------------------------------------------------------------------------------+
| Installed Albums on Device                                                                        |
|                                                                                                   |
|  +---------------------------------------------------------------------------------------------+  |
|  | [v] Random Access Memories                                                         [⬇] [🗑] |  |
|  |     Daft Punk                                                                               |  |
|  |     13 tracks                                                                               |  |
|  |       01 Give Life Back to Music.flac                                              [⬇] [✖] |  |
|  |       02 The Game of Love.flac                                                     [⬇] [✖] |  |
|  +---------------------------------------------------------------------------------------------+  |
|  +---------------------------------------------------------------------------------------------+  |
|  | [>] Starboy                                                                        [⬇] [🗑] |  |
|  |     The Weeknd                                                                              |  |
|  +---------------------------------------------------------------------------------------------+  |
|                                                                                                   |
| (逆転送実行中のみ表示)                                                                            |
| +-----------------------------------------------------------------------------------------------+ |
| | 取り込み中  01 Give Life Back to Music.flac                                     3 / 13 (23%)  | |
| | [========================-----------------------------------------------]  [ ✕ 取り込みを中止 ] |
| +-----------------------------------------------------------------------------------------------+ |
|                                                                                         [ Close ] |
+---------------------------------------------------------------------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: 独立モーダルダイアログ（ウィンドウタイトル `Device Storage Manager`, `820×640px`, `WindowStartupLocation="CenterOwner"`）。
- **レイアウト構造（ルート `Grid`, `Margin="20"`, 4 行構成：`Auto / * / Auto / Auto`）**:
  - **Row 0（ヘッダー：`Auto`）**: 見出し `Installed Albums on Device`（`24pt / Bold`）。
  - **Row 1（メイン領域：`*`）**: 初回ディレクトリ走査中（`IsLoading == true`）は中央配置のローディング表示（`Scanning device...` `18pt`＋幅 `200px` / 高さ `4px` 不定 `ProgressBar`）、完了後は内蔵 `ScrollViewer`＋`VirtualizingStackPanel`（`IsVirtualizing="True"`, `VirtualizationMode="Recycling"`, `ScrollUnit="Pixel"`）による UI 仮想化 `ItemsControl`（`DeviceAlbumsItemsControl`）を排他表示する。
    - 各アルバム要素は横幅ストレッチの `Expander`（ヘッダー `Grid` 幅 `700px`: アルバム名 `14pt / Bold`・アーティスト名 `12pt`・状態に応じた曲数表示／読み込み中表示 `10pt`、右端に PC 取り込みボタン `⬇`・削除ボタン `🗑` 各 `30×30px`）。
    - `Expander` 展開部にはオンデマンド読み込み中インジケータ（`読み込み中...`＋幅 `120px` / 高さ `3px` 不定 `ProgressBar`）、空フォルダ時の `楽曲がありません (0 tracks)` 表示、または読み込み完了後の収録曲一覧（各行に曲名 `12pt`、右端に曲単位の取り込みボタン `⬇`・削除ボタン `✖` 各 `24×24px`）を配置する。
  - **Row 2（逆転送進捗パネル：`Auto`）**: `IsImporting == true` のときのみ表示（`ImportProgressPanel`）。上段にフェーズ・処理中ファイル名・件数／割合、下段に `ProgressBar`（`0..100`, `Height="10"`）と中止ボタン（`Height="28"`）を配置する。
  - **Row 3（フッター：`Auto`）**: 右寄せで `Close` ボタン（`100×30px`）を配置する。

## 4. 適用するデザインシステム要素

- **サーフェス区分**: 不透明維持サーフェス（モーダルダイアログ全体・進捗パネル・操作ボタンのすべてを不透明維持）。OS 標準タイトルバーは `WindowThemeHelper.EnableTitleBarTheme(this)` により現在の UI テーマ（`Dark` / `Light` / `System`）へ即時追従する。
- **主要カラートークン**:
  - `WindowBackgroundBrush`（ウィンドウ背景）、`ControlBackgroundBrush`（進捗パネル背景）、`ControlBackgroundHighlightBrush`（進捗トラック・中止ボタン背景）、`BorderBrush`（進捗パネル・中止ボタン枠線）
  - `NeonCyanBrush`（見出し `Installed Albums on Device`・不定／確定プログレスバー・PC 取り込みアイコン `⬇`・取り込みフェーズテキスト）
  - `DangerBrush`（アルバム削除アイコン `🗑`・楽曲削除アイコン `✖`）
  - `TextForegroundBrush`（アルバム名・処理中ファイル名・中止ボタン文字）、`SecondaryTextForegroundBrush`（走査中テキスト・収録曲名・件数表示）、`MutedTextForegroundBrush`（アーティスト名・曲数表示）
- **共通コントロールスタイル**: `IconButtonStyle`（アルバム／楽曲の取り込み・削除ボタン）、`SecondaryButtonStyle`（`Close` ボタン）、`HelpInfoButtonStyle`（`DeviceManagerHelpButton`、`Icons.xaml` の `IconHelp` を参照）。

## 5. 構成要素と状態表現

- **走査中状態（`IsLoading == true`）**: アルバム一覧 `DeviceAlbumsItemsControl` を `Collapsed` とし、`Scanning device...` と不定 `ProgressBar` を中央表示する。
- **逆転送実行中状態（`IsImporting == true`）**: アルバム一覧 `DeviceAlbumsItemsControl` を非活性化（`IsEnabled="False"`）して誤操作を防止し、`ImportProgressPanel` を表示する。
- **取り込み中止要求中（`IsCancellingImport == true`）**: 中止ボタン（`CancelImportButton`）の文言を `✕ 取り込みを中止` から `中止中...` へ切り替える。
- **アルバム展開・オンデマンド読み込み状態**:
  - 未展開・未読み込み時（`IsTracksLoaded == false && IsTracksLoading == false`）: ヘッダーの曲数表示を非表示とする。
  - 展開時オンデマンド読み込み中（`IsTracksLoading == true`）: ヘッダーおよび展開部に `読み込み中...`（展開部は不定 `ProgressBar` 付き）を表示する。
  - 読み込み完了後（`ShowTrackCount == true`）: ヘッダーに `{Tracks.Count} tracks` を表示し、0 曲時は展開部に `楽曲がありません (0 tracks)` を表示する。再展開時は読み込み済みキャッシュを再利用する。

## 6. インタラクション

- **操作トリガー**:
  - アルバム `Expander` クリックで展開／格納する。未読み込みアルバムの初回展開時にのみ対象アルバムの収録楽曲をオンデマンド取得し、PC 側トラック番号優先・自然順で表示する。
  - アルバムまたは楽曲の `⬇` ボタンクリックで `ImportAlbumCommand` / `ImportTrackCommand` を実行し、未展開アルバムの場合は直前に当該 1 アルバム分のみオンデマンド取得したうえで保存先フォルダ選択・PC 逆転送を開始する（中止は `CancelImportCommand`）。直前オンデマンド取得で例外が発生した場合は下記の読み込みエラーと同様に日本語メッセージと折りたたみ詳細へ分離して通知し、取り込みを中断する。完了時は完全成功なら成功トースト、失敗・スキップ・中断ありなら `TransferResultDialog` を表示する。
  - アルバムまたは楽曲の `🗑` / `✖` ボタンクリックで `DeleteAlbumCommand` / `DeleteTrackCommand` を実行し、共通確認ダイアログ（安全側既定）を経て削除する（未展開アルバムのまま削除可能）。アルバム一覧読み込み・収録楽曲オンデマンド読み込み（展開時／逆転送前）・ファイル削除・アルバム削除で例外が発生した場合は、元例外を NLog へ記録したうえで `DeviceTransferErrorMessageResolver` による日本語メッセージを `IDialogService.ShowError` の本文へ、元例外詳細（`ex.ToString()`）を折りたたみ詳細エリアへ格納して表示する（`[CN-APP-010]`）。
  - `Close` ボタンまたはウィンドウ閉じる操作でダイアログを閉じる（逆転送中は中断確認ダイアログを表示）。終了後は呼び出し元の機器転送画面で現在フォルダ・重複状態・空き容量表示を最新化する。
  - 見出し右横の `DeviceManagerHelpButton`（`HelpInfoButton`, `PopupPlacement="Bottom"`）クリックで、オンデマンド読み込み・「PC へ取り込み」と「機器から削除」の対象範囲（PC 元音源は削除されない旨等）をモードレス表示する。
