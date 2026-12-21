# 楽曲プロパティダイアログ UI仕様書

- **対応する原典（Canon）**: [プロジェクト憲法](../../../原典/共通/00_プロジェクト憲法.md) / [楽曲ライブラリ管理 原典](../../../原典/機能要件/03_楽曲ライブラリ管理.md)
- **実装ファイル**: `TrackPropertiesDialog.xaml` / `TrackPropertiesDialog.xaml.cs` / `LibraryViewModel.cs`

## 1. 概要

楽曲（`Track`）の基本メタデータ・音質／フォーマット詳細・ファイル情報をテーマ準拠で一覧表示し、ファイルパスのクリップボードコピーおよびエクスプローラーでの保存場所表示を提供する共通モーダルダイアログです。
全曲一覧・アルバム情報・アーティスト一覧・お気に入り・プレイリスト内楽曲・再生キュースライドパネル・右側情報パネル・ミニプレイヤーなど複数画面の楽曲コンテキストメニュー「プロパティ」（ミニプレイヤーは「プロパティ表示」）から共通で呼び出されます。

## 2. 画面イメージ（ASCII モックアップ）

```text
+----------------------------------------------------------------------+
| 楽曲のプロパティ                                               [ ✕ ] |
+======================================================================+  <- 3px NeonCyan アクセントバー
|                                                                      |
|  Sample Track Title                                    [ Hi-Res ]    |  <- 曲名・アーティスト・音質バッジ
|  Sample Artist                                                       |
|                                                                      |
|  +-- 基本情報 ----------------------------------------------------+  |
|  | タイトル        Sample Track Title                             |  |
|  | アーティスト    Sample Artist                                  |  |
|  | アルバム        Sample Album                                   |  |
|  | ジャンル        Jazz                                           |  |
|  | リリース年      2024                                           |  |
|  | トラック番号    1                                              |  |
|  | 再生時間        04:12                                          |  |
|  +----------------------------------------------------------------+  |
|                                                                      |
|  +-- 音質・フォーマット ------------------------------------------+  |
|  | フォーマット    FLAC                                           |  |
|  | 音質ラベル      Hi-Res                                         |  |
|  | サンプルレート  96.0 kHz (96,000 Hz)                           |  |
|  | 量子化ビット数  24 bit                                         |  |
|  | ビットレート    3,120 kbps                                     |  |
|  +----------------------------------------------------------------+  |
|                                                                      |
|  +-- ファイル情報 ------------------------------------------------+  |
|  | ファイルサイズ  92.45 MB (96,941,056 B)                        |  |
|  | ファイルパス    +--------------------------------------------+ |  |
|  |                 | C:\Music\Sample Album\01_Track.flac        | |  |  <- ReadOnly / Consolas
|  |                 +--------------------------------------------+ |  |
|  +----------------------------------------------------------------+  |
|                                                                      |
|  ファイルパスをクリップボードにコピーしました                        |  <- 操作時のみ表示
|  [ パスをコピー ] [ ファイルの場所を開く ]              [ 閉じる ]   |
+----------------------------------------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: 独立モーダルダイアログ（幅 `540px`, `MinWidth="460"`, `MaxWidth="640"`, `SizeToContent="Height"`, `ResizeMode="NoResize"`, `WindowStartupLocation="CenterOwner"`, `ShowInTaskbar="False"`, `UseLayoutRounding="True"`）。
- **レイアウト構造（外側 2 行 `Grid`：`3px` 上部アクセントバー＋`Auto` 本体エリア `Margin="20,16,20,18"`）**:
  - **Row 0（上部アクセントバー）**: 高さ `3px` の全幅 `Border`（`AccentTopBar`）。
  - **Row 1（本体 5 行 `Grid`：すべて `Auto`）**:
    1. ヘッダー（2 列 `Grid`: `*` 曲名・アーティスト／`Auto` 音質バッジ `QualityBadgeBorder`）。
    2. 基本情報カード（`DialogSectionCardStyle`、ラベル列 `120px`・値列 `*` の 7 行：タイトル・アーティスト・アルバム・ジャンル・リリース年・トラック番号・再生時間）。
    3. 音質・フォーマットカード（`DialogSectionCardStyle`、ラベル列 `120px`・値列 `*` の 5 行：フォーマット・音質ラベル・サンプルレート・量子化ビット数・ビットレート）。
    4. ファイル情報カード（`DialogSectionCardStyle`、ラベル列 `120px`・値列 `*` の 2 行：ファイルサイズ・ファイルパス読み取り専用 `TextBox`〔`MaxHeight="68"`, 縦スクロール対応, 折り返し有効〕）。
    5. フィードバック＆アクション列（上段 `ActionFeedbackTextBlock`、下段左寄せに `CopyPathButton`・`OpenLocationButton`、右寄せに `CloseButton`）。

## 4. 適用するデザインシステム要素

- **サーフェス区分**: 不透明維持サーフェス（ウィンドウ本体・各セクションカード・入力欄・ボタンすべて不透明維持）。OS 標準タイトルバーは `WindowThemeHelper.EnableTitleBarTheme(this)` で現在の UI テーマ（Dark / Light / System）へ即時追従する。
- **主要カラートークン**:
  - `WindowBackgroundBrush`（ダイアログ背景）
  - `NeonCyanBrush`（上部 `3px` アクセントバー、標準以外の音質バッジ〔`Hi-Res` 以外〕、成功フィードバック文字色、プライマリボタン背景）
  - `TextForegroundBrush`（曲名見出し・プロパティ値）、`SecondaryTextForegroundBrush`（アーティスト副題・プロパティラベル）
  - `PanelBackgroundBrush` / `ControlBackgroundBrush` / `BorderBrush` / `InverseTextForegroundBrush`（共通カード・入力欄・ボタン経由）
  - **補足（コードビハインド固定ブラシ）**: `Hi-Res` 音質バッジの枠線・文字色、およびエラーフィードバック文字色にはコードビハインド定義の固定色ブラシを使用する。
- **共通コントロールスタイル**:
  - `DialogSectionCardStyle`（各情報セクションカード）
  - `DialogSectionHeaderTextStyle`（セクション見出し）
  - `DialogPropertyLabelTextStyle` / `DialogPropertyValueTextStyle`（項目ラベル・値）
  - `StatusBadgeBorderStyle`（ヘッダー右上の音質バッジ）
  - `StandardTextBoxStyle`（ファイルパス読み取り専用 `TextBox`、`FontFamily="Consolas"`）
  - `SecondaryButtonStyle`（`CopyPathButton` / `OpenLocationButton`）
  - `PrimaryButtonStyle`（`CloseButton`）

## 5. 構成要素と状態表現

- **未設定・取得不可項目**: 文字列・数値・再生時間・ファイルサイズが未設定または無効値の場合はフォールバック記号 `-` を表示する。音質ラベルが空の場合は基本一覧の「音質ラベル」欄に `標準` を表示し、ヘッダー右上の `QualityBadgeBorder` は `Collapsed` にする。
- **音質バッジ（`QualityBadgeBorder`）**:
  - `Hi-Res`: 強調用のゴールド系固定色ブラシ（枠線・文字色）。
  - その他（`Lossless` 等）: `NeonCyanBrush` 動的リソース参照。
- **ファイル操作ボタンの活性状態**:
  - `CopyPathButton`: ファイルパスが非空のとき有効、空のとき無効。
  - `OpenLocationButton`: `Track.IsAvailable == true` かつファイルが実在する場合に有効。オフライン楽曲またはファイル不在時は無効化し、理由別 `ToolTip` を表示する。
- **操作フィードバック（`ActionFeedbackTextBlock`）**: 初期状態は `Collapsed`。操作実行時に `Visible` 化し、成功時は `NeonCyanBrush`、失敗時はエラー用固定色ブラシで表示するとともに、任意注入の `IToastService` へ同内容を通知する。

## 6. インタラクション

- **初期フォーカス**: `Loaded` 時に `CloseButton` へフォーカスする。
- **パスをコピー（`CopyPathButton`）**: 表示中のファイルパスをクリップボードへ書き込み、成功／失敗のインラインフィードバックおよびトースト通知を表示する。
- **ファイルの場所を開く（`OpenLocationButton`）**: クリック時点でオフライン状態とファイル実在性を再確認し、存在する場合は `explorer.exe /select,"<path>"` で保存場所を開く。不在時はボタンを無効化し警告表示へ更新する。
- **閉じる（`CloseButton`）**: クリック、`Enter`（`IsDefault="True"`）、`Esc`（`IsCancel="True"`）、またはタイトルバーの閉じるボタンでダイアログを閉じる。
