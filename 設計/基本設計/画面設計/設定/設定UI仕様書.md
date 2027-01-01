# 設定 UI仕様書

- **対応する原典（Canon）**: [設定・カスタマイズ 原典](../../../原典/機能要件/10_設定・カスタマイズ.md)
- **実装ファイル**: `SettingsDialog.xaml` / `SettingsDialog.xaml.cs` / `SettingsViewModel.cs` / `DataMigrationDialog.xaml` / `DataMigrationDialog.xaml.cs`

## 1. 概要

テーマ・起動動作・外観背景・オーディオ出力・エフェクトおよび再生・キーボードショートカット・データ管理および機器転送設定を変更するモーダルダイアログです。
対象は `AppSettings`（Domain 設定）、`SystemAppSettings`（Application 運用設定）、および `UiSettings`（Presentation 設定）であり、`DataContext` に `SettingsViewModel` を使用します。データ保存先変更時に表示される専用モーダル `DataMigrationDialog` の UI 構成も本仕様書へ統合記載します（イコライザー自動切替ルールのタグ／ジャンル／デバイス紐づけは `SettingsDialog` 外の `EqualizerAutoSwitchSettingsDialog` で編集し、詳細は [イコライザーUI仕様書](../イコライザー/イコライザーUI仕様書.md) を参照。スマートタグキーは大文字・小文字区別 `StringComparer.Ordinal`）。

## 2. 画面イメージ（ASCII モックアップ）

```text
+---------------------------------------------------------------------------------------------------+
| 設定                                                                                      [_][□][✕]|
+----------------------+----------------------------------------------------------------------------+
| > 一般               | 一般設定                                                                   |
|   外観・背景         |   UI テーマ: [ システム設定に合わせる ▼ ]                                  |
|   オーディオデバイス |                                                                            |
|   エフェクト・再生   | 起動設定                                                                   |
|   ショートカット     |   [ ] OS起動時に自動起動する                                               |
|   データ管理・その他 |   [ ] 起動時に最小化状態で開始する                                         |
|                      |   MCP 起動時の既定起動モード: [ ミニプレイヤーで起動 ▼ ]                   |
|                      |                                                                            |
|                      | ミニプレイヤー設定                                                         |
|                      |   最前面表示の挙動: [ 最前面に表示しない ▼ ]                               |
|                      |   [ ] 画面最小化時にコンパクトプレイヤーを表示しない                       |
|                      |   ミニプレイヤーのデザイン: [ 横長（標準） ▼ ]                             |
|                      |   [✓] 楽曲再生中にアルバムアートを回転させる                               |
|                      |                                                                            |
|                      | ライブラリ表示設定                                                         |
|                      |   アルバム一覧のアートサイズ: [ 中 (標準 130px) ▼ ]                        |
+----------------------+----------------------------------------------------------------------------+
|                                                                                        [ 閉じる ] |
+---------------------------------------------------------------------------------------------------+
```

## 3. 画面配置とペインレイアウト

- **配置位置**: 独立モーダルダイアログ（ウィンドウタイトル `設定`, `800×600px`, `WindowStartupLocation="CenterOwner"`, `UseLayoutRounding="True"`）。
- **レイアウト構造（ルート `Grid`, `Margin="20"`, 3 行構成：`Auto / * / Auto`）**:
  - **Row 0（見出し：`Auto`）**: `設定`（`24pt / Bold`）。
  - **Row 1（2 ペイン本体：`*` / 列構成 `200px / 20px / *`）**:
    - **左ペイン（`CategoryListBox`, 幅 `200px`）**: 6 カテゴリ（`一般` / `外観・背景` / `オーディオデバイス` / `エフェクト・再生` / `ショートカット` / `データ管理・その他`）を縦並び表示。
    - **中央セパレータ（幅 `20px`）**: `1px` 縦線（`BorderBrush`）。
    - **右ペイン（`SettingsContentScrollViewer`, `*`）**: 単一 `ScrollViewer` 内に 6 カテゴリの `StackPanel` を配置し、`SelectedCategory` の `DataTrigger` で選択中カテゴリのみ `Visible`（他は `Collapsed`）とする。カテゴリ切替時はスクロール位置を先頭へリセットする。
  - **Row 2（フッター：`Auto`）**: 左側に統計リセット結果用の固定高さフィードバック領域（`ResetListeningStatsStatusBorder`, 高さ `30px`, 初期 `Visibility="Hidden"` でレイアウトシフト防止、成功／エラー状態を表示）、右側に `閉じる` ボタン（`CloseButton`, `100×30px`）を配置（保存・キャンセルボタンは設けず各項目の変更で即時反映）。
- **専用モーダル（`DataMigrationDialog`）**: 固定幅 `540px`・高さ自動（`SizeToContent="Height"`, `ResizeMode="NoResize"`, `CenterOwner`）。見出し、変更前／変更後パスカード、変更先既存データ上書き警告バナー（条件表示）、注記、および右寄せ 4 ボタン（`コピーして切り替え` / `移動して切り替え` / `移行せず切り替え` / `キャンセル`）の 5 行構成。

## 4. 適用するデザインシステム要素

- **サーフェス区分**: 不透明維持サーフェス（設定ダイアログ全体・プレビュー枠・入力欄・ドロップダウン・`DataMigrationDialog` のすべてを不透明維持）。
- **OS 標準タイトルバーのテーマ追従**: `SettingsDialog` および `DataMigrationDialog` を含む OS 標準タイトルバーを持つ全サブダイアログ（カスタムタイトルバー採用の `MainWindow` / `MiniPlayerWindow` を除く全 12 ウィンドウ）は、`WindowThemeHelper.EnableTitleBarTheme(this)` により Win32 `DwmSetWindowAttribute`（`DWMWA_USE_IMMERSIVE_DARK_MODE` = `20`、非対応旧環境は属性 `19` フォールバック）を用いて現在の UI テーマ（`Dark` / `Light` / `System` 連動の実効テーマ）へ即時同期する。ダイアログを開いたままテーマを切り替えた場合も `ThemeManager.ThemeChanged` 経由でタイトルバーへ即時反映され、ウィンドウ `Closed` 時に購読を確実に解除する。
- **主要カラートークン**:
  - `WindowBackgroundBrush`（ダイアログ背景・背景プレビューのテーマ連動オーバーレイ）
  - `PanelBackgroundBrush`（背景プレビュー枠下地）、`ControlBackgroundBrush` / `ControlBackgroundHighlightBrush` / `BorderBrush`（入力欄・オフセット表示枠・区切り線・警告枠）
  - `NeonCyanBrush`（全体見出し・選択中カテゴリ文字・シャッフル現在値・LRC デフォルトオフセット値・`DataMigrationDialog` 見出しおよび警告枠）
  - `TextForegroundBrush`（カテゴリ／節見出し・設定ラベル・チェックボックス・フッターフィードバック本文）、`SecondaryTextForegroundBrush`（項目サブタイトル・補足注記）、`MutedTextForegroundBrush`（出力モード注意事項）、`WarningBrush`（グローバルショートカット登録警告）、`SuccessBrush`（統計リセット成功フィードバック枠線・`✓` アイコン）、`DangerBrush`（統計リセット失敗フィードバック枠線・`×` アイコン）
- **共通コントロールスタイル**: `StandardListBoxItemStyle`（左カテゴリ一覧）, `NeonComboBoxStyle`（全 14 箇所のコンボボックス）, `StandardTextBoxStyle`（カスタム画像パス・データ保存先パス・ログ保存先パスの読み取り専用表示）, `SecondaryButtonStyle`（再検出・参照・リセット・クリア・フォルダを開く・オフセット微調整・閉じる・移行補助ボタン）, `PrimaryButtonStyle`（`DataMigrationDialog` 既定ボタン）, `DestructiveButtonStyle`（`ResetListeningStatsButton`）。

## 5. 構成要素と状態表現

| カテゴリ | 主な UI 構成要素と状態制御 |
| :--- | :--- |
| **一般** | `UI テーマ`（`200px`）、起動設定（自動起動・最小化開始・`MCP 起動時の既定起動モード` `250px`＋補足文）、ミニプレイヤー設定（最前面挙動 `250px`・最小化時非表示・デザイン `250px`・アルバムアート回転〔`IsSquareMiniPlayerDesignSelected` 時のみ有効〕）、ライブラリ表示設定（アルバム一覧アートサイズ `250px`）。 |
| **外観・背景** | 設定対象タブ `ComboBox`（`250px`）＋`共通設定に戻す` ボタン＋適用状態テキスト、背景の種類 `ComboBox`（`250px`）、カスタム画像パス表示＋`参照...`＋`クリア`（`IsCustomImageBackgroundSelected` 連動）、不透明度スライダー（`0%〜100%`）・ぼかし半径スライダー（`0〜50 px`）（`IsTabBackgroundEffectEnabled` 連動）、高さ `140px` プレビュー枠（`TabBackgroundPreviewBorder`：画像あり時は事前ブラー画像＋半透明オーバーレイ、なし時はプレースホルダー文言）。 |
| **オーディオデバイス** | 出力デバイス `ComboBox`（`340px`, `OutputDeviceComboBox`：先頭に「システム既定（Windows の設定に従う）」を配置し、続けてアクティブ出力デバイス一覧を表示。保存済みデバイスが未接続時は `<デバイス名>（未接続）` を選択状態で表示）＋`再検出` ボタン（`RefreshOutputDevicesButton`）＋未接続時自動フォールバック案内テキスト（`OutputDeviceFallbackNoticeTextBlock`）、出力モード `ComboBox`（`340px`）、サンプリングレート自動追従チェックボックス、2 列構成の手動サンプリングレート `ComboBox`（`200px`, `IsManualSampleRateEnabled` 時のみ有効）＆バッファサイズ `ComboBox`（`200px`）、DSD 出力方式 `ComboBox`（`360px`）、注意事項テキスト（`OutputModeNoticeTextBlock` / `OutputModeNoticeText`：DoP 選択時はビットパーフェクト維持のためアプリ側音量調整・ミュート・スペクトラムアナライザー OFF・EQ・ノーマライズがバイパスされ、音量は DAC・出力機器側で調整する旨を案内）。 |
| **エフェクト・再生** | マスター音量スライダー（`0%〜100%`）、ピーク・ノーマライズ、次アルバム自動移行、シャッフル再生設定（`既定値に戻す` ボタン・シャッフル方式 `ComboBox`＋説明〔確率抽選モードではシャッフル ON 時に全曲リピートが自動有効化され先読みキューを逐次補充する旨を表示〕・両方向スライダー 4 本〔アーティスト／アルバム／年代／再生回数バランス：`-1.0`〜`+1.0`, `0.1` 刻み〕と現在値表示）、歌詞作成（LRC 自動生成）デフォルトオフセット表示枠（`Consolas`）＋微調整ボタン 4 種（`-0.5s` / `-0.1s` / `+0.1s` / `+0.5s`）＋`リセット (0.0s)`。 |
| **ショートカット** | グローバルショートカット有効化 `CheckBox`（`EnableGlobalShortcutsCheckBox`：既定 OFF）＋補足説明 `TextBlock`（`GlobalShortcutsNoteTextBlock`：修飾キー付きまたはハードウェアメディアキーのみ対象・単一キー／競合キー自動スキップ案内）＋登録警告 `TextBlock`（`GlobalShortcutWarningTextBlock`：`HasGlobalShortcutStatusMessage` 時のみ `Visible`、`WarningBrush` 表示）、および `ShortcutInputBox` 7 項目（再生 / 一時停止、停止、次の曲へ、前の曲へ、ミュート切り替え、音量を上げる、音量を下げる）。 |
| **データ管理・その他** | データ保存先フォルダ（パス＋`参照...`＋`リセット`）、ログ出力レベル `ComboBox`（`200px`）・ログ保存先フォルダ（既定 `%LocalAppData%\AudioEffector\logs`、パス＋`参照...`＋`リセット`＋`フォルダを開く`）、再スキャン時メタデータ再読込チェックボックス、`再生履歴・リスニング統計をすべてリセット`（`DestructiveButtonStyle`）、機器転送設定（MP4→M4A 変換・FLAC→MP3 変換・`.lrc` 種別別同梱転送チェックボックス 3 種）。 |

## 6. インタラクション

- **操作トリガーと即時反映**:
  - 左カテゴリ選択（`CategoryListBox_SelectionChanged`）で右詳細パネルを切り替え、スクロール位置を先頭へ戻す。
  - 各コンボボックス・チェックボックス・スライダー・ボタン操作は即時反映・保存される（背景スライダーおよびシャッフルスライダーはデバウンス保存＋ダイアログ終了時フラッシュで反映）。
  - 出力デバイス選択変更時は `AppSettings.Playback.OutputDeviceId` / `OutputDeviceName` を即時保存し、`IAudioService.UpdateOutputDevice(...)` へ反映する（再生中／一時停止中の場合は現在の再生位置と再生状態を維持したまま出力デバイスを再初期化する）。`再検出` ボタン（`RefreshOutputDevicesCommand`）押下で接続中デバイス一覧を再取得する。
  - データ保存先変更時、既存データがある場合は `DataMigrationDialog` を表示し（変更先にも既存データがある場合は `DestinationOverwriteWarningBorder` を表示して安全側選択肢を案内）、切替完了後に各画面を再読込＋成功トースト通知を行う。データ保存先変更やログフォルダオープンで例外が発生した場合は、元例外を NLog へ記録したうえで `UserFacingErrorMessageResolver` による日本語エラーメッセージを表示する（生の英語例外文字列は本文へ露出させず、必要時は折りたたみ詳細へ格納）。
  - `再生履歴・リスニング統計をすべてリセット` クリック時は破壊的操作確認ダイアログ（安全側既定）を経て初期化し、キャンセル時は通知・状態更新を行わない。成功時は統計関連画面を空状態へ即時同期し、フッターの固定高さフィードバック領域（`ResetListeningStatsStatusBorder`）への成功表示＋`IToastService` 成功トースト通知を行う。失敗時はエラーダイアログ・フッターのエラーフィードバック表示＋`IToastService` エラートースト通知を行う。
  - グローバルショートカット設定（`EnableGlobalShortcuts`）の切替および有効状態でのショートカット変更時は `UiSettings` へ即時保存し、`IGlobalHotkeyManager` へ即時反映する（単一キー除外や他アプリ競合がある場合は `GlobalShortcutWarningTextBlock` および有効化時の警告トーストで案内）。`ShortcutInputBox` 入力フォーカス中は自アプリ登録キーとの誤競合を防ぐため一時サスペンドし、フォーカス喪失時に再開する。
  - `閉じる` ボタンクリックでダイアログを終了し、変更されたショートカットや設定をメインウィンドウ・ミニプレイヤーへ反映する。
  - なお、設定画面から参照・連携する関連モーダル（`EqualizerAutoSwitchSettingsDialog`）には優先順位・競合時挙動を確認できるモードレスヘルプボタン（`AutoSwitchPriorityHelpButton`）を備える。
  - 設定ダイアログ本体にも、概念・影響範囲の説明が必要な主要 6 項目（`McpLaunchModeHelpButton` / `AppearanceBackgroundHelpButton` / `AudioDeviceHelpButton` / `ShuffleAffinityHelpButton` / `GlobalShortcutsHelpButton` / `DataDirectoryHelpButton`）へ `HelpInfoButton`（`IconHelp`）を厳選配置する。カテゴリ切替・`SettingsContentScrollViewer` スクロール・非表示化時は開いているポップアップを自動クローズする。
