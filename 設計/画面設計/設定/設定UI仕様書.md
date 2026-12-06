# 設定 UI仕様書

## 1. 概要 (Overview)

テーマ、起動、オーディオ、再生、ショートカットの設定を変更する。対象は Domain 層の不変 `AppSettings`（5 つの関心事別 VO）、Application 層の不変 `SystemAppSettings`、および Presentation 層の `UiSettings`。変更は各プロパティの Setter で不変更新・保存する。

## 2. 実装イメージ（モックアップ）

### 2.1 ASCIIモックアップ

```text
+---------------------------------------------------------------------------------------------------+
| 設定 (Settings)                                                                                   |
+---------------------+-----------------------------------------------------------------------------+
| > [ 一般          ] | 一般                                                                        |
|   [ オーディオデバイス] |-----------------------------------------------------------------------------|
|   [ エフェクト・再生] | テーマ設定:                                                                 |
|   [ ショートカット] |   アプリケーションのテーマ: [ システム設定に合わせる ▼ ]                    |
|   [ データ管理・その他] |                                                                             |
|                     | 起動設定:                                                                   |
|                     |   [✓] Windows 起動時に自動的に起動する                                      |
|                     |   [ ] 起動時に最小化状態で開始する                                          |
|                     |   MCP 起動時の既定起動モード: [ ミニプレイヤーで起動 ▼ ]                    |
|                     |       ※AI エージェント等の MCP ツール（launch_app）で省略時に適用されます。 |
|                     |                                                                             |
|                     | ミニプレイヤー設定:                                                         |
|                     |   最前面表示の挙動: [ 音楽を再生中のみ最前面に表示 ▼ ]                      |
|                     |   [ ] 画面最小化時にコンパクトプレイヤーを表示しない                        |
|                     |   ミニプレイヤーのデザイン: [ 横長（標準） ▼ ]                              |
|                     |   [✓] 楽曲再生中にアルバムアートを回転させる                                |
|                     |       ※「正方形（アルバムアート）」デザイン選択時に有効です。               |
|                     |                                                                             |
|                     | ライブラリ表示設定:                                                         |
|                     |   アルバム一覧のアートサイズ: [ 中 (標準 130px) ▼ ]                         |
+---------------------+-----------------------------------------------------------------------------+
|                                                                                        [ 閉じる ] |
+---------------------------------------------------------------------------------------------------+
```

### 2.2 Figmaモックアップ
- [Figmaデザイン（準備中 / 別タスクにて作成予定）](#)

## 3. 画面配置とペインレイアウト

`800×600px`、`WindowStartupLocation="CenterOwner"` で親ウィンドウ中央に表示するモーダルダイアログ。ルートは見出し `Auto`、設定本文 `*`、閉じるボタン行 `Auto` の3行構成。本文は左カテゴリ `ListBox` 幅 `200px`、区切り `20px`、右詳細領域 `*`。右詳細領域全体を単一の `ScrollViewer`（`VerticalScrollBarVisibility="Auto"`, `HorizontalScrollBarVisibility="Disabled"`）でラップし、カテゴリ選択で内部の `StackPanel` を切り替える。カテゴリ切替時はスクロール位置を先頭へリセットする。

## 4. デザイントークンの適用

| トークン名 | カラー見本 (Preview) | カラーコード | 用途 |
| :--- | :---: | :--- | :--- |
| `WindowBackgroundBrush` | <span style="background-color:#161920;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #161920</span> | `#161920` | ダイアログ背景 |
| `ControlBackgroundBrush` | <span style="background-color:#232934;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #232934</span> | `#232934` | カテゴリリスト・入力・ボタン背景 |
| `TextForegroundBrush` | <span style="background-color:#F0F4F8;color:#161920;padding:2px 8px;border-radius:3px;">■ #F0F4F8</span> | `#F0F4F8` | 見出し・設定ラベル |
| `BorderBrush` | <span style="background-color:#343E4E;color:#F0F4F8;padding:2px 8px;border-radius:3px;">■ #343E4E</span> | `#343E4E` | 境界線 |
| `NeonCyanBrush` | <span style="background-color:#00FFFF;color:#161920;padding:2px 8px;border-radius:3px;">■ #00FFFF</span> | `#00FFFF` | 選択カテゴリ・スライダーアクセント |

全体見出し `24pt / Bold`、カテゴリ内見出し `20pt`、節見出し `18pt`。テーマ・音声設定 `ComboBox` 幅 `200px`、最前面設定 `ComboBox` 幅 `250px`。閉じるボタン `100×30px`。

## 5. 構成要素と共通コントロール

| カテゴリ（全6件） | 設定項目・既定値・表示仕様 |
| :--- | :--- |
| **一般** | ・アプリケーションのテーマ: `Light` / `Dark` / `System`（既定: `ThemeType.System`）<br>・Windows起動時に自動起動: `AutoStart`（既定: `false`）<br>・起動時に最小化状態で開始: `StartMinimized`（既定: `false`）<br>・MCP 起動時の既定起動モード: `McpDefaultLaunchMode`（`MiniPlayer`: ミニプレイヤーで起動［既定］ / `Normal`: 通常画面で起動、`ComboBox` 幅 `250px`、直下に `launch_app` 省略時適用の補足テキストを配置、Issue #318）<br>・ミニプレイヤー最前面表示の挙動: `None`（最前面に表示しない、既定） / `Always`（常に最前面に表示） / `WhenPlaying`（音楽を再生中のみ最前面に表示）<br>・画面最小化時にコンパクトプレイヤーを表示しない: `DisableMiniPlayerOnMinimize`（既定: `false`。有効時は最小化時に `MiniPlayerWindow` を表示せず OS 標準のタスクバー最小化を維持）<br>・ミニプレイヤーのデザイン: `Standard`（横長（標準）、既定） / `SquareAlbumArt`（正方形（アルバムアート））<br>・楽曲再生中にアルバムアートを回転させる: `MiniPlayerRotateAlbumArt`（既定: `true`。「正方形（アルバムアート）」選択時のみ `IsEnabled` 有効）<br>・ライブラリ表示設定 — アルバム一覧のアートサイズ: `AlbumArtSize`（`Small`: 小 (100px) / `Medium`: 中 (標準 130px)［既定］ / `Large`: 大 (170px) / `ExtraLarge`: 特大 (210px)、`ComboBox` 幅 `250px`、Issue #190） |
| **外観・背景** | ・サイドパネル各タブの背景設定（Issue #130、`DefaultTabBackground` / `TabBackgrounds`）: 対象タブ（「すべてのタブ共通」＋サイドパネル各タブ）選択＋「共通設定に戻す」リセットボタン、背景の種類（`デフォルト（なし）`［既定］ / `カスタム画像` / `再生中のアルバムアート`）、カスタム画像ファイル選択（`OpenFileDialog`、PNG/JPEG/BMP/WebP）＆クリア、不透明度（`0.0`〜`1.0`、既定 `0.35`）・ぼかし半径（`0`〜`50` px、既定 `12` px）スライダー、簡易プレビュー枠（高さ `140px`、テーマ連動半透明オーバーレイ付き） |
| **オーディオデバイス** | ・サンプルレート: `44100`（既定） / `48000` / `88200` / `96000` / `192000` Hz<br>・オーディオバッファサイズ: `50` / `100`（既定） / `200` / `300` / `500` ms |
| **エフェクト・再生** | ・マスター音量: `0.0`〜`1.0`（既定: `1.0`、右横にパーセント `P0` 表示）<br>・ピーク・ノーマライズを有効にする: `EnableNormalize`（既定: `false`）<br>・アルバム再生終了後に次のアルバムへ自動移行する（再生キューに追加）: `AutoPlayNextAlbum`（既定: `true`、Issue #223。直下に「※チェックを外すと、アルバムの最終曲終了時に次のアルバムをキューに追加せず、再生を停止します。」の補足テキストを配置）<br>・シャッフル再生設定（Issue #663）: `ShuffleModeComboBox`（一巡保証モード `FullCycle`［既定］／確率抽選モード `Probabilistic`）＋モード説明テキスト、連続性・分散両方向スライダー 3 本（アーティスト／アルバム／年代、`-1.0`〜`+1.0`・`0.1` 刻み）、再生回数バランス両方向スライダー 1 本（`-1.0`〜`+1.0`・`0.1` 刻み）、各現在値表示（`NeonCyanBrush`）、および「既定値に戻す」ボタン（`ResetShuffleSettingsButton`、既定値から変更時のみ有効）。スライダー変更は 150ms デバウンス保存＋ダイアログ終了時フラッシュで `Settings.json` 永続化および `IAudioService.ApplyShuffleSettings` へ反映<br>・歌詞作成（LRC 自動生成）設定 — オフセットのデフォルト値: `LrcDefaultOffsetSeconds`（既定: `0.0`、有効範囲: `-10.0`〜`+10.0` 秒、Issue #444）。現在値表示（`Consolas`・`NeonCyanBrush`）＋微調整ボタン（`-0.5s` / `-0.1s` / `+0.1s` / `+0.5s`）＋`リセット (0.0s)` ボタンを配置し、直下に正負シフト方向（`00:00.00` 下限クランプ）と次回 LRC 自動生成完了時への自動適用を案内する補足テキストを配置 |
| **ショートカット** | `ShortcutInputBox` 7項目（再生/一時停止、停止、次の曲、前の曲、ミュート、音量を上げる、音量を下げる） |
| **データ管理・その他** | ・データ保存先フォルダ: `DataDirectoryPath`（既定: `%APPDATA%\AudioEffector`）。読み取り専用パス表示＋「参照...」（`OpenFolderDialog`）・「リセット」ボタンを配置。既存データファイル（`tracks.json` / `playlists.json` / `favorites.json` / `ListeningStats.json` / `RecentTracks.json` / `presets.json`）が存在する場合は確認ダイアログ（`DataMigrationDialog`）でコピー／移動／移行せず切替／キャンセルを選択し（変更先にも既存データがある場合は上書き警告を表示し「移行せず切り替え」を既定ボタンへ切替）、変更後に各画面へ即時再読込反映（`settings.json` は既定フォルダに残す）<br>・ログ出力レベル: `LogLevel`（`Trace` / `Debug` / `Info`［既定］ / `Warn` / `Error` / `Off`、`ComboBox` 幅 `200px`）<br>・ログ保存先フォルダ: `LogDirectoryPath`（既定: `<AppBaseDirectory>\logs`）。読み取り専用パス表示＋「参照...」「リセット」「フォルダを開く」ボタンを配置。書き込み不可時は既定フォルダへ安全フォールバック<br>・再スキャン時に更新されたファイルのメタデータを再読み込みする: `DetectMetadataChangesOnRescan`（既定: `false`。有効時は既存ファイルの最終更新日時変更を検知してタグ情報を再解析）<br>・再生履歴・リスニング統計をすべてリセット: `ResetListeningStatsButton`（`ResetListeningStatsCommand`、`ListeningStatsApplicationService` 注入時のみ有効）。ボタン直下に削除対象（再生履歴・再生回数・累計再生時間・ランキング・推移グラフ）および非対象（音楽ファイル・プレイリスト・お気に入り）を明記した注意テキストを配置。押下時は既定「いいえ」の警告確認ダイアログ（`IDialogService` / `CommonMessageDialog`、`isDestructive: true`）を表示し、承認時のみ `ListeningStats.json` を全消去して完了通知を表示（データ移行・ログ保存先・リセット書き込み失敗時のエラー／警告通知も `IDialogService` 経由で表示）<br>・転送時に MP4 を M4A に変換する: `ConvertMp4ToM4a`（既定: `false`。有効時は機器転送時に `.mp4` を `.m4a`（AAC）形式へ自動変換して転送し、一時ファイルを自動クリーンアップ）<br>・転送時に FLAC を MP3 に変換してデータ量を削減する: `ConvertFlacToMp3`（既定: `false`。有効時は機器転送時に `.flac` を `.mp3`（320 kbps・メタデータおよびカバーアート引継ぎ）へ自動変換して転送し、一時ファイルを自動クリーンアップ）<br>・歌詞ファイル（`.lrc`）の同梱転送（Issue #442、既定すべて `false`）: ①`TransferManualLrcFiles`（自動生成以外［手動作成・外部取得等］の `.lrc` を転送に含める）、②`TransferTextAlignedLrcFiles`（テキストから自動生成した `.lrc` を転送に含める）、③`TransferTranscribedLrcFiles`（音声から自動文字起こし生成した `.lrc` を転送に含める）。チェックボックス直下に、同階層・同名 `.lrc` の同名ベース同梱・識別タグ未付与既存 `.lrc` の手動/外部扱い・音声自動文字起こしでの誤認識可能性を案内する補足テキストを配置（他項目は関連Issue: #44 にて拡張計画） |

保存・キャンセルボタンは設けず、各項目変更時に即時保存して下端の「閉じる」ボタンで終了する（追加設定項目は関連 Issue にて順次拡張計画）。

### 5.1 適用する共通コントロールスタイル (`CommonControlStyles.xaml`)
本ダイアログは不透明維持サーフェスとして設計し、全主要コントロールへ `CommonControlStyles.xaml` の共通スタイルを `{DynamicResource}` 参照で統一適用する：
- **コンボボックス（全 13 箇所）**: `NeonComboBoxStyle`（`PART_Popup` 不透明分離・フォーカス／展開時 `NeonCyanBrush` 枠線）
- **テキスト入力欄（全 3 箇所）**: `StandardTextBoxStyle`（不透明 `ControlBackgroundBrush`・読み取り専用パス表示含む）
- **操作ボタン・閉じるボタン**: `SecondaryButtonStyle`（参照、リセット、フォルダを開く、微調整ボタン、閉じる等）
- **破壊的操作ボタン**: `DestructiveButtonStyle`（`ResetListeningStatsButton`: 再生履歴・リスニング統計をすべてリセット）
- **左カテゴリナビゲーション項目**: `StandardListBoxItemStyle`（選択・ホバー・フォーカス枠統一）

## 6. アニメーションとインタラクション

各入力は `TwoWay` バインディングで `SettingsViewModel` のプロパティSetterへ即時反映され、ドメイン／オーディオ／システム設定は `settings.json`（`ISettingsService` の非同期単一公開 API および同期コンテキスト用 `SettingsSyncRunner` 経由、#894）、UI テーマ・外観・背景・ミニプレイヤー・ショートカット等のプレゼンテーション設定は `ui_settings.json`（`IUiSettingsService`、既存 `settings.json` からの初回自動移行対応、#815）へ保存されると同時に以下の副作用がリアルタイム実行される：
- **テーマ変更**: `ThemeManager.ApplyTheme()` によりアプリ全体のテーマリソースを即時差し替え。
- **サイドパネル各タブの背景変更 (Issue #130 / #579)**: `SettingsViewModel.TabBackgroundSettingsChanged` 経由で `MainViewModel.ApplyTabBackgroundSettings()` を即時呼び出し、メインウィンドウの背景表示へバックグラウンド非同期・世代番号ガード付きで反映する。設定画面プレビュー枠のぼかし半径スライダー操作時はキャッシュヒット時即時反映・ミス時 `50ms` UI デバウンスで縮小オフスクリーン事前ブラー画像を更新し、ディスク書き込みは UI スレッド上で `150ms` デバウンスしてタブ切替・ダイアログ終了時（`FlushPendingTabBackgroundSave()`）に確実に永続化する。
- **アルバム一覧のアートサイズ変更 (Issue #190)**: `SettingsViewModel.AlbumArtSizeChanged` 経由で `MainViewModel` から `LibraryViewModel.ApplyAlbumArtSize()` を即時呼び出し、アルバム一覧グリッド表示のカード・アート・ソケットトレイ・再生ボタンサイズをリアルタイム更新する。
- **次アルバム自動移行設定変更 (Issue #223)**: `SettingsViewModel.AutoPlayNextAlbumChanged` 経由およびダイアログ終了時の再同期により `MainViewModel` の再生終了判定へ即時反映し、`true` の場合のみ次アルバム探索・キュー追加・再生継続を実行、`false` の場合は再生停止状態を維持する。
- **LRC 自動生成デフォルトオフセット変更 (Issue #444)**: `LrcDefaultOffsetSeconds` を有効範囲（`-10.0`〜`+10.0` 秒、小数点第 2 位丸め）へ正規化して `settings.json` へ即時保存し、次回以降の LRC 自動生成完了時にアプリ再起動なしで初期オフセットとして自動適用される。
- **自動起動変更**: `StartupManager.SetAutoStart()` により Windows レジストリ（`Run` キー）を更新。
- **MCP 起動時の既定起動モード変更 (Issue #318)**: `settings.json` の `McpDefaultLaunchMode` を即時更新し、MCP サーバの `launch_app` ツールで `mode` 引数を省略した際の起動モードへ MCP サーバ再起動なしで反映する。
- **最前面挙動変更**: 表示中の `MiniPlayerWindow` に対して `UpdateTopmostBehavior()` を即時反映。
- **ミニプレイヤーデザイン・回転設定変更 (Issue #261)**: 表示中の `MiniPlayerWindow` に対して `UpdateDesignSettings()` を即時反映し、レイアウト・ウィンドウサイズ・回転アニメーションを切り替える。
- **サンプルレート / バッファサイズ / 出力モード / ソースサンプルレート自動追従 / DSD 出力方式変更 (Issue #563)**: `IAudioService.UpdateAudioProperties()` および `IAudioService.UpdateAudioOutputSettings()` へ即時反映し、`settings.json` へ永続化する。「オーディオデバイス」カテゴリに、出力モード（WASAPI 共有 / WASAPI 排他 / WaveOut）、ソースサンプルレート自動追従（ON 時は手動サンプリングレート選択を非活性）、手動サンプリングレート（`44100`〜`352800` Hz）、DSD 出力方式（リアルタイム PCM 変換 / DoP）、および排他・DoP 時の注意事項・自動フォールバック案内（`OutputModeNoticeText`）を配置する。
- **ショートカット変更**: ダイアログを閉じた後に `MainViewModel.SettingsUpdated` イベント経由で `MainWindow` および `MiniPlayerWindow` の `WindowShortcutHandler` へ最新設定を反映。
- **データ保存先変更 (Issue #45 / #714 / #894)**: `DataDirectoryMigrationHelper` による同一ディレクトリ／既存データ有無判定のうえ、`IDataDirectoryMigrationService.ChangeDataDirectoryAsync` で非同期に既存データ移行（コピー／移動／移行なし）と `IDataDirectoryProvider.UpdateDataDirectory()` を実行し、`SettingsViewModel.DataDirectoryChanged` 経由で `MainViewModel` がプレイリスト・お気に入り・再生履歴・イコライザープリセットを即時再読込するとともに、警告なしでの切替完了時に成功トースト通知（`IToastService.ShowSuccess`）を発行する。
- **ログ出力設定変更 (Issue #46)**: `ILogConfigurationManager.ApplyConfiguration()` により NLog の `LoggingRules` 最小レベルおよび `FileTarget`（`logfile`）の出力先・アーカイブ先を動的更新し、`LogManager.ReconfigExistingLoggers()` でアプリ再起動なしに即時反映する。
- **再生履歴・リスニング統計全リセット (Issue #454 / #713 / #714)**: 共通カスタムダイアログによる警告確認（`IDialogService` / `CommonMessageDialog`、既定「いいえ」）で承認された場合、`ListeningStatsApplicationService.ResetAllStats()` が `ListeningStats.json` を空データへ原子初期化して `StatsReset` イベントを発火し、「最近再生した曲」・右側「ダッシュボード」・左側「リスニング統計」の 3 画面を即座に空状態へ同期して非ブロッキングの成功トースト通知（`IToastService.ShowSuccess`）を表示する（従来の完了 `MessageBox` は廃止）。キャンセル時はデータを一切変更せず保持する。

## 7. パフォーマンス最適化要件

カテゴリは6件の固定リスト。詳細はDataTriggerで選択カテゴリだけVisible、それ以外Collapsed。右側コンテンツ領域全体を単一の `ScrollViewer` でスクロールする構成とし、個別カテゴリ内の二重スクロールは設けない。プレビュー枠はリアルタイム `BlurEffect` を使用せず、`CacheMode="BitmapCache"` を設定した単一の `TabBackgroundPreviewImage` へ縮小オフスクリーン事前ブラー済み（長辺 `360px`）・`Freeze()` 済みキャッシュ画像を表示する（#579）。

共通要件は[共通パフォーマンス設計方針](../../詳細設計/速度改善/00_共通パフォーマンス設計方針.md)に従う。多数の項目の標準指定は `IsVirtualizing=True / VirtualizationMode=Recycling / ScrollUnit=Pixel / CanContentScroll=True`。上記の個別構成と区別して適用範囲を判断する。

## 8. 関連Issue・仕様書

- [SettingsDialog.xaml](../../../AudioEffector/Presentation/Views/SettingsDialog.xaml)
- [ユースケース](../../ユースケース/06_設定・カスタマイズ.md)
- [主要オブジェクト一覧](../../主要オブジェクト/index.md)
- [デザイントークン](../../デザインシステム/01_デザイントークン仕様書.md)・[共通コントロール](../../デザインシステム/02_共通コントロールスタイル仕様書.md)
- [ショートカット入力UI仕様書](../ショートカット入力/ショートカット入力UI仕様書.md)
- [コードビハインド](../../../AudioEffector/Presentation/Views/SettingsDialog.xaml.cs)
- [SettingsViewModel](../../../AudioEffector/Presentation/ViewModels/SettingsViewModel.cs)
- [イコライザーUI仕様書](../イコライザー/イコライザーUI仕様書.md)（イコライザー自動切替ルール設定ダイアログ `EqualizerAutoSwitchSettingsDialog.xaml` は `AppSettings.Equalizer` へ統合永続化）
- 共通スタイル同期（#750）: `SettingsDialog.xaml`（`SecondaryButtonStyle` / `DestructiveButtonStyle`）・`DataMigrationDialog.xaml`・`EqualizerAutoSwitchSettingsDialog.xaml` のインラインボタンを共通ボタンスタイルへ統一。
- 共通スタイル同期（#751）: `SettingsDialog.xaml` の全 13 個の `ComboBox` を `NeonComboBoxStyle`、全 3 個の `TextBox` を `StandardTextBoxStyle` へ統一。
- 共通スタイル同期（#752）: `SettingsDialog.xaml` のカテゴリナビゲーション行コンテナを `StandardListBoxItemStyle` へ統一。

- レイヤー境界分離同期（#820）: `SettingsViewModel` の自動起動設定・ディレクトリ操作を `IStartupManager` / `IFileSystemService` ポート経由へ移譲（UI 仕様への変更なし）。
- 内部型同期（#871）: `AppSettings` を 5 つの関心事別不変設定 VO へ分割し、システム運用設定（`SystemAppSettings` / `McpLaunchMode`）を `AudioEffector.Application.Settings` へ分離したことに伴い `SettingsViewModel` の参照を不変更新 API へ追従（UI 仕様への変更なし）。
- 内部型同期（#868）: `ShuffleSettings` の `AudioEffector.Domain.ValueObjects` 移設・不変化（`With*` / `ShuffleSettings.Default`）に伴い `SettingsViewModel` の更新・リセット処理を追従（UI 仕様への変更なし）。
- 1 対 1 リファクタリング同期（#894）: `ISettingsService` / `IDataDirectoryMigrationService` の非同期単一公開統一および `SettingsSyncRunner`・`DataDirectoryMigrationHelper` 分離に伴い `SettingsViewModel` の設定読み書き・保存先変更フローを追従（UI 仕様への変更なし）。
