# 機器ストレージ管理 UI仕様書

- **対応する原典（Canon）**: [機器転送・同期 原典](../../../原典/機能要件/06_機器転送・同期.md)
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
|  +-------------------------------------------+   +-------------------------------------------+    |
|  | [v] Random Access Memories       [⬇] [🗑] |   | [>] Starboy                      [⬇] [🗑] |    |
|  |     Daft Punk                             |   |     The Weeknd                            |    |
|  |     13 tracks                             |   |     18 tracks                             |    |
|  |       01 Give Life Back...       [⬇] [✖] |   +-------------------------------------------+    |
|  |       02 The Game of Love        [⬇] [✖] |                                                    |
|  +-------------------------------------------+                                                    |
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
  - **Row 1（メイン領域：`*`）**: 走査中（`IsLoading == true`）は中央配置のローディング表示（`Scanning device...` `18pt`＋幅 `200px` / 高さ `4px` 不定 `ProgressBar`）、完了後は縦スクロール可能な `ScrollViewer` 内の `ItemsControl`（`WrapPanel` 水平折り返し・中央寄せ）を排他表示する。
    - 各アルバム要素は幅 `320px` の `Expander`（ヘッダー `Grid` 幅 `296px`: アルバム名 `14pt / Bold`・アーティスト名 `12pt`・曲数 `{Tracks.Count} tracks` `10pt`、右端に PC 取り込みボタン `⬇`・削除ボタン `🗑` 各 `30×30px`）。
    - `Expander` 展開部の収録曲一覧は各行に曲名（`12pt`）、右端に曲単位の取り込みボタン `⬇`・削除ボタン `✖`（各 `24×24px`）を配置する。
  - **Row 2（逆転送進捗パネル：`Auto`）**: `IsImporting == true` のときのみ表示（`ImportProgressPanel`）。上段にフェーズ・処理中ファイル名・件数／割合、下段に `ProgressBar`（`0..100`, `Height="10"`）と中止ボタン（`Height="28"`）を配置する。
  - **Row 3（フッター：`Auto`）**: 右寄せで `Close` ボタン（`100×30px`）を配置する。

## 4. 適用するデザインシステム要素

- **サーフェス区分**: 不透明維持サーフェス（モーダルダイアログ全体・進捗パネル・操作ボタンのすべてを不透明維持）。
- **主要カラートークン**:
  - `WindowBackgroundBrush`（ウィンドウ背景）、`ControlBackgroundBrush`（進捗パネル背景）、`ControlBackgroundHighlightBrush`（進捗トラック・中止ボタン背景）、`BorderBrush`（進捗パネル・中止ボタン枠線）
  - `NeonCyanBrush`（見出し `Installed Albums on Device`・不定／確定プログレスバー・PC 取り込みアイコン `⬇`・取り込みフェーズテキスト）
  - `DangerBrush`（アルバム削除アイコン `🗑`・楽曲削除アイコン `✖`）
  - `TextForegroundBrush`（アルバム名・処理中ファイル名・中止ボタン文字）、`SecondaryTextForegroundBrush`（走査中テキスト・収録曲名・件数表示）、`MutedTextForegroundBrush`（アーティスト名・曲数表示）
- **共通コントロールスタイル**: `IconButtonStyle`（アルバム／楽曲の取り込み・削除ボタン）、`SecondaryButtonStyle`（`Close` ボタン）。

## 5. 構成要素と状態表現

- **走査中状態（`IsLoading == true`）**: アルバム一覧 `ScrollViewer` を `Collapsed` とし、`Scanning device...` と不定 `ProgressBar` を中央表示する。
- **逆転送実行中状態（`IsImporting == true`）**: アルバム一覧 `ScrollViewer` を非活性化（`IsEnabled="False"`）して誤操作を防止し、`ImportProgressPanel` を表示する。
- **取り込み中止要求中（`IsCancellingImport == true`）**: 中止ボタン（`CancelImportButton`）の文言を `✕ 取り込みを中止` から `中止中...` へ切り替える。
- **アルバム展開状態**: 各 `Expander.IsExpanded` は `DeviceAlbumItemViewModel.IsExpanded` と双方向バインドし、展開・格納状態を保持する。

## 6. インタラクション

- **操作トリガー**:
  - アルバム `Expander` クリックで配下の収録曲一覧を展開／格納する。
  - アルバムまたは楽曲の `⬇` ボタンクリックで `ImportAlbumCommand` / `ImportTrackCommand` を実行し、保存先フォルダ選択後に PC 逆転送を開始する（中止は `CancelImportCommand`）。完了時は完全成功なら成功トースト、失敗・スキップ・中断ありなら `TransferResultDialog` を表示する。
  - アルバムまたは楽曲の `🗑` / `✖` ボタンクリックで `DeleteAlbumCommand` / `DeleteTrackCommand` を実行し、共通確認ダイアログ（安全側既定）を経て削除する。アルバム読み込み・ファイル削除・アルバム削除で例外が発生した場合は、元例外を NLog へ記録したうえで `DeviceTransferErrorMessageResolver` による日本語メッセージを `IDialogService.ShowError` の本文へ、元例外詳細を折りたたみ詳細エリアへ格納して表示する。
  - `Close` ボタンまたはウィンドウ閉じる操作でダイアログを閉じる（逆転送中は中断確認ダイアログを表示）。終了後は呼び出し元の機器転送画面で現在フォルダ・重複状態・空き容量表示を最新化する。
