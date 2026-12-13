# ショートカット入力 UI仕様書

- **対応する原典（Canon）**: [設定・カスタマイズ 原典](../../../原典/機能要件/10_設定・カスタマイズ.md)
- **実装ファイル**: `ShortcutInputBox.xaml` / `ShortcutInputBox.xaml.cs`

## 1. 概要

設定ダイアログの「ショートカット」カテゴリ内で、1 つの操作機能に対してキーボードショートカット（修飾キー＋通常キーまたはハードウェアメディアキー）を割り当てる再利用可能入力コントロール（`UserControl`）です。
対象は Presentation 層の `ShortcutKeyConfig`（依存関係プロパティ `Label` / `Shortcut` / `WarningMessage`）です。

## 2. 画面イメージ（ASCII モックアップ）

```text
【通常状態（割当済み）】
  再生 / 一時停止
  +-----------------------------------+
  | Space                             |
  +-----------------------------------+

【キーボードフォーカス時（入力待機中）】
  次の曲へ
  +-----------------------------------+
  | キーを入力してください...         |  <- ControlBackgroundHighlightBrush 背景
  +-----------------------------------+

【重複・競合警告表示時】
  音量を上げる
  +-----------------------------------+
  | Ctrl + Up                         |
  +-----------------------------------+
  ⚠️ このショートカットは他のアプリまたはシステムで既に使われています。
```

## 3. 画面配置とペインレイアウト

- **配置位置**: `SettingsDialog.xaml` の「ショートカット」カテゴリ内に 7 項目（再生 / 一時停止、停止、次の曲へ、前の曲へ、ミュート切り替え、音量を上げる、音量を下げる）を縦積み配置する。
- **レイアウト構造（単一 `StackPanel`, `Margin="0,0,0,15"`）**:
  1. 機能名ラベル `TextBlock`（`Margin="0,0,0,5"`）
  2. 読み取り専用入力欄 `InputTextBox`（幅 `250px`, 左寄せ, `Padding="8,5"`, `IsReadOnly="True"`, `Cursor="Hand"`）
  3. インライン警告 `WarningTextBlock`（`FontSize="12"`, `Margin="0,5,0,0"`, `TextWrapping="Wrap"`, 通常時 `Collapsed`）

## 4. 適用するデザインシステム要素

- **サーフェス区分**: 不透明維持サーフェス（設定ダイアログ内の入力コントロールとして不透明維持）。
- **主要カラートークン**:
  - `SecondaryTextForegroundBrush`（機能名ラベル）
  - `ControlBackgroundBrush` / `TextForegroundBrush` / `BorderBrush` / `NeonCyanBrush`（`StandardTextBoxStyle` による通常時・ホバー・フォーカス枠）
  - `ControlBackgroundHighlightBrush`（キーボードフォーカス取得時の入力待機背景を動的リソース参照で一時適用）
  - `WarningBrush`（重複・競合インライン警告テキスト `WarningTextBlock`）
- **共通コントロールスタイル**: `StandardTextBoxStyle`（`InputTextBox`）。

## 5. 構成要素と状態表現

- **表示文字列の切り替え**:
  - 割当済み：`Ctrl` / `Shift` / `Alt` / `Win` ＋ キー名（ハードウェアメディアキーは可読表記を含む）
  - 未割当：`割り当てなし`
  - キーボードフォーカス中（入力待機）：`キーを入力してください...`（背景を `ControlBackgroundHighlightBrush` へ切替）
- **ツールチップ**: `InputTextBox.ToolTip` に「ここをクリックしてキーボードを入力するとショートカットを割り当てます。Delete/BackSpaceでクリア。」を常設する。
- **インライン警告表示（`WarningTextBlock`）**: アプリ内他機能との重複または OS／他アプリとのホットキー競合が検出された場合のみ `Visible`（`WarningBrush`）で表示し、有効なキー割当またはクリア操作時に自動で `Collapsed` へ戻す。

## 6. インタラクション

- **操作トリガー**:
  - 入力欄クリック（`PreviewMouseDown`）でキーボードフォーカスを取得し、入力待機状態へ移行するとともに `IGlobalHotkeyManager.Suspend()` で自アプリのグローバルホットキーを一時停止（入力横取り・誤競合防止）し、`HwndSource` フックで Win32 `WM_APPCOMMAND`（ハードウェアメディアキー）を受付開始する。
  - `PreviewKeyDown` で単一キー・修飾キー付きキー・IME 有効時実キー・メディアキーを受け付けて `Shortcut` を更新する（修飾キー単体や IME 切替キーは無視）。`Delete` / `BackSpace` 押下で割当をクリアする。
  - フォーカス喪失（`LostKeyboardFocus`）および `Unloaded` 時に `IGlobalHotkeyManager.Resume()` でグローバルホットキーを再開し、`HwndSource` フックを解除して一時背景をクリアし現在の `Shortcut` 表示文字列へ戻す。
