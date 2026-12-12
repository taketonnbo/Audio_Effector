# 文字入力ダイアログ UI仕様書

## 1. 概要 (Overview)

プレイリスト名やイコライザープリセット名など、呼出元から指定された文字列を入力して返す汎用モーダルダイアログ（`InputBox`）。
`IDialogService.ShowInput` / `ShowInputAsync` を経由して表示され、共通カスタムダイアログ（`CommonMessageDialog`）と統一感のある Dark / Light 両テーマ対応デザイン、日本語 UI、およびリアルタイムのインラインバリデーションを提供する（#725）。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
+====================================================================+
| 新規プレイリスト                                             [ X ] |
+--------------------------------------------------------------------+
| [======================== 3px NeonCyan ==========================] |
|                                                                    |
|   新規プレイリスト                                                 |
|   プレイリスト名を入力してください:                                |
|                                                                    |
|   +------------------------------------------------------------+   |
|   | My Favorite Tracks 2024                                    |   | <- TextBox (Loaded時に全選択フォーカス)
|   +------------------------------------------------------------+   |
|   同じ名前のプレイリストが既に存在します。                         | <- ValidationError (エラー時のみ赤字表示)
|                                                                    |
|                                         [   OK   ]  [ キャンセル ] |
+--------------------------------------------------------------------+
```

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

- **ウィンドウ構成**: 幅 `440px`（`MinWidth="380"`, `MaxWidth="520"`）、高さ `SizeToContent="Height"`、`ResizeMode="NoResize"`、`WindowStartupLocation="CenterOwner"`（オーナー未解決時は `CenterScreen` かつ `ShowInTaskbar="True"` へフォールバック）、`UseLayoutRounding="True"`。
- **上部アクセントバー**: 高さ `3px` の `NeonCyanBrush` バーを最上部に配置し、`CommonMessageDialog` と視覚的統一を図る。
- **本体エリア（`Margin="20,18,20,20"`）**:
  1. **タイトルヘッダー（`HeaderTextBlock`）**: `DialogTitle`（既定値 `"入力"`）を `15pt / Bold` で表示。
  2. **プロンプトメッセージ（`MessageTextBlock`）**: `Message` を `13pt / LineHeight="20"`・`SecondaryTextForegroundBrush` で折り返し表示。
  3. **テキスト入力欄（`InputTextBox`）**: `Padding="8,6"`・`FontSize="13"`・`BorderThickness="1"`。バリデーションエラー発生時は枠線を `#E53E3E` へ切り替える。
  4. **インラインエラー表示（`ValidationErrorTextBlock`）**: `ValidationError` を `12pt`・`#E53E3E` で折り返し表示。正常時は `Visibility="Collapsed"`。
  5. **アクションボタン列**: 右寄せ横並びで「`OK`」（プライマリ、`IsDefault="True"`、`IsEnabled="{Binding CanConfirm}"`）→「`キャンセル`」（セカンダリ、`IsCancel="True"`）の順に配置（ボタン間隔 `8px`、最小幅 `92px`）。

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
| :--- | :---: | :--- | :--- |
| `WindowBackgroundBrush` | <span style="background-color:#161920;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #161920</span> | `#161920` | ダイアログ背景（テーマ連動） |
| `ControlBackgroundBrush` | <span style="background-color:#232934;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #232934</span> | `#232934` | 入力欄背景・キャンセルボタン背景（テーマ連動） |
| `BorderBrush` | <span style="background-color:#343E4E;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #343E4E</span> | `#343E4E` | 通常時の入力欄枠線・キャンセルボタン枠線（テーマ連動） |
| `TextForegroundBrush` | <span style="background-color:#F0F4F8;color:#161920;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | `#F0F4F8` | タイトルヘッダー・入力文字・キャンセルボタン文字（テーマ連動） |
| `SecondaryTextForegroundBrush` | <span style="background-color:#A0AEC0;color:#161920;padding:2px 8px;border-radius:3px;">■ #A0AEC0</span> | `#A0AEC0` | プロンプトメッセージ（テーマ連動） |
| `NeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` | 上部アクセントバー・OKボタン背景・キーボードフォーカス枠線 |
| `InverseTextForegroundBrush` | <span style="background-color:#161920;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #161920</span> | `#161920` | OKボタン文字（テーマ連動） |
| エラー強調色（固定） | <span style="background-color:#E53E3E;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #E53E3E</span> | `#E53E3E` | インラインバリデーションエラー文言・エラー時入力欄枠線 |

## 5. 構成要素と共通コントロール

- **公開プロパティ**:
  - `DialogTitle`（既定値 `"入力"`、`Window.Title` と同期）
  - `Message`（プロンプトメッセージ）
  - `InputText`（双方向バインド・`UpdateSourceTrigger=PropertyChanged`）
  - `MaxLength`（既定値 `100`、`0` 以下で上限チェック無効）
  - `Validator`（`Func<string, string?>?` カスタム検証デリゲート）
  - `ValidationError` / `HasValidationError` / `CanConfirm`（バリデーション結果と確定可否）
- **後方互換性**: 既存の 2 引数コンストラクタ `InputBox(string message, string defaultText = "")` を維持しつつ、`title`・`maxLength`・`validator` を指定できる拡張コンストラクタを提供する。
- **呼び出し元統合 (`IDialogService.ShowInput`)**:
  - プレイリスト新規作成（タイトル「新規プレイリスト」・重複チェック）
  - プレイリスト名の変更（タイトル「プレイリスト名の変更」・自身除外の重複チェック）
  - リスニング統計からのプレイリスト作成（タイトル「新規プレイリスト」・重複チェック）
  - イコライザープリセット保存（タイトル「プリセットの保存」・組み込みプリセット衝突チェック、カスタム同名上書きは許可）

## 6. アニメーションとインタラクション

- ダイアログの `Loaded` 時に自動で `InputTextBox.Focus()` および `SelectAll()` を実行し、即座にタイピング・上書き入力できる状態にする。
- 入力ごとに `UpdateSourceTrigger=PropertyChanged` で即座にバリデーションを実行する：
  1. 空文字または空白のみの場合はエラー（「入力内容を入力してください。」）を表示し「OK」ボタンを無効化する。
  2. `MaxLength > 0` かつ文字数が上限を超過した場合はエラー（「`{MaxLength}` 文字以内で入力してください。」）を表示し「OK」ボタンを無効化する。
  3. `Validator` が非空エラー文字列を返した場合はその文言をインライン表示し「OK」ボタンを無効化する。
- 有効な入力状態での「OK」クリックまたは `Enter` キーで確定（`DialogResult = true`）、「キャンセル」クリックまたは `Esc` キーで取り消し（`DialogResult = false`、`IDialogService.ShowInput` からは `null` 返却）とする。

## 7. パフォーマンス最適化要件

固定要素のみの軽量フラットなモーダルダイアログ（`DropShadowEffect` 非使用）であるためコレクションのUI仮想化および動的エフェクトは対象外。表示要求時にインスタンス生成し、閉じた後は保持しない。

## 8. 関連Issue・仕様書

- [InputBox.xaml](../../../../AudioEffector/Presentation/Views/InputBox.xaml)
- [コードビハインド](../../../../AudioEffector/Presentation/Views/InputBox.xaml.cs)
- [ユースケース](../../ユースケース/03_プレイリスト管理.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [プレゼンテーション層詳細設計書](../../../詳細設計/アーキテクチャ/プレゼンテーション層詳細設計書.md)
- [ショートカット入力UI仕様書](../ショートカット入力/ショートカット入力UI仕様書.md)（`ShortcutInputBox` の警告インライン表示化に伴う文字入力ダイアログ影響なし確認、#715）
- 関連Issue: [#710](https://github.com/taketonnbo/Audio_Effector/issues/710), [#725](https://github.com/taketonnbo/Audio_Effector/issues/725)
- テーマトークン同期（#746）: `InputBox.xaml` のバリデーションエラー枠線・文言色を `DangerBrush` へ統一。
- 共通スタイル同期（#750）: `InputBox.xaml` の重複ボタンスタイルを撤去し、`PrimaryButtonStyle` / `SecondaryButtonStyle` へ統一。
- 共通スタイル同期（#751）: InputBox.xaml のローカル InputDialogTextBoxStyle を撤去して StandardTextBoxStyle へ統一（バリデーションエラー時は DangerBrush 枠線を維持）。
- UI設定分離同期（#815）: `ShortcutInputBox` の `ShortcutKeyConfig` 参照先を `AudioEffector.Presentation.Settings` へ移設（文字入力ダイアログ仕様への変更なし）。
