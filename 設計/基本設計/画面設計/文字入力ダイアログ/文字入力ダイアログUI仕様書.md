# 文字入力ダイアログ UI仕様書

- **対応する原典（Canon）**: [プロジェクト憲法](../../../原典/共通/00_プロジェクト憲法.md)
- **実装ファイル**: `InputBox.xaml` / `InputBox.xaml.cs`

## 1. 概要

プレイリスト名やイコライザープリセット名など、呼び出し元から要求された単一行文字列を入力・検証して返す共通モーダルダイアログです。
`IDialogService.ShowInput` / `ShowInputAsync` を経由して複数画面から共通で呼び出され、Dark / Light 両テーマ追従とリアルタイムのインラインバリデーションを提供します。

## 2. 画面イメージ（ASCII モックアップ）

```text
+--------------------------------------------------------------------+
| 新規プレイリスト                                             [ ✕ ] |
+====================================================================+  <- 3px NeonCyan アクセントバー
|                                                                    |
|   新規プレイリスト                                                 |
|   プレイリスト名を入力してください:                                |
|                                                                    |
|   +------------------------------------------------------------+   |
|   | My Favorite Tracks 2024                                    |   |  <- Loaded 時にフォーカス＆全選択
|   +------------------------------------------------------------+   |
|   同じ名前のプレイリストが既に存在します。                         |  <- エラー時のみ DangerBrush 表示
|                                                                    |
|                                         [   OK   ]  [ キャンセル ] |
+--------------------------------------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: 独立モーダルダイアログ（幅 `440px`, `MinWidth="380"`, `MaxWidth="520"`, `SizeToContent="Height"`, `ResizeMode="NoResize"`, `WindowStartupLocation="CenterOwner"`, `ShowInTaskbar="False"`, `UseLayoutRounding="True"`）。オーナー未解決時は画面中央・タスクバー表示へフォールバックする。
- **レイアウト構造（外側 2 行 `Grid`：`3px` 上部アクセントバー＋`Auto` 本体エリア `Margin="20,18,20,20"`）**:
  - **Row 0（上部アクセントバー）**: 高さ `3px` の全幅 `Border`（`AccentTopBar`）。
  - **Row 1（本体 5 行 `Grid`：すべて `Auto`）**:
    1. `HeaderTextBlock`: タイトル見出し（`DialogTitle`, `15pt / Bold`, 折り返し対応）。
    2. `MessageTextBlock`: プロンプト文言（`Message`, `13pt`, `LineHeight="20"`, 折り返し対応）。
    3. `InputTextBox`: 単一行テキスト入力欄（`FontSize="13"`, `Padding="8,6"`）。
    4. `ValidationErrorTextBlock`: インラインエラーメッセージ（`12pt`, 正常時 `Collapsed`）。
    5. アクションボタン列（右寄せ横並び、`Margin="0,18,0,0"`）：`OK`（`IsDefault="True"`, `MinWidth="92"`）→ `キャンセル`（`IsCancel="True"`, `MinWidth="92"`, 間隔 `8px`）。

## 4. 適用するデザインシステム要素

- **サーフェス区分**: 不透明維持サーフェス（ウィンドウ本体・入力欄・ボタンのすべてを不透明維持）。OS 標準タイトルバーは `WindowThemeHelper.EnableTitleBarTheme(this)` により現在の UI テーマ（`Dark` / `Light` / `System`）へ即時追従する。
- **主要カラートークン**:
  - `WindowBackgroundBrush`（ダイアログ背景）
  - `NeonCyanBrush`（上部 `3px` アクセントバー `AccentTopBar`・`OK` ボタン背景・入力欄フォーカス枠）
  - `TextForegroundBrush`（タイトル見出し・入力文字）、`SecondaryTextForegroundBrush`（プロンプトメッセージ）
  - `DangerBrush`（インラインバリデーションエラー文言およびエラー時の入力欄枠線）
  - `ControlBackgroundBrush` / `BorderBrush` / `InverseTextForegroundBrush`（共通入力欄・ボタン経由で適用）
- **共通コントロールスタイル・ローカルスタイル**:
  - 共通スタイル: `StandardTextBoxStyle`（`InputTextBox`）, `PrimaryButtonStyle`（`OkButton`）, `SecondaryButtonStyle`（`CancelButton`）。
  - ローカルスタイル: `ValidationErrorTextStyle`（`HasValidationError == true` で `Visible`・`DangerBrush` 表示）。

## 5. 構成要素と状態表現

- **リアルタイム検証とボタン活性**: `InputText`（`UpdateSourceTrigger=PropertyChanged`）の変更ごとに空文字チェック・`MaxLength` 上限チェック・呼び出し元指定 `Validator` デリゲートを評価する。
- **正常状態**: `ValidationErrorTextBlock` は `Collapsed`、`CanConfirm == true` で `OkButton` を有効化する。
- **バリデーションエラー状態（`HasValidationError == true`）**: `ValidationErrorTextBlock` を `DangerBrush` で表示し、`CanConfirm == false` により `OkButton` を無効化（`Opacity="0.45"`）する。

## 6. インタラクション

- **操作トリガー**:
  - `Loaded` 時に自動で `InputTextBox.Focus()` および `SelectAll()` を実行し、即座に入力・上書き可能な状態とする。
  - 有効な入力状態で `OK` ボタンクリックまたは `Enter` キー（`IsDefault="True"`）押下により確定（`DialogResult = true`）する。
  - `キャンセル` ボタンクリック、`Esc` キー（`IsCancel="True"`）、または閉じるボタンにより取り消し（`DialogResult = false`）する。
