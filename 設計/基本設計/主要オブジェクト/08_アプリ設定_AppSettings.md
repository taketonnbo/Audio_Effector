# オブジェクト抽出テーブル: アプリ設定 (AppSettings)

## 1. 基本情報
- **オブジェクト名**: アプリ設定（ドメイン設定ルート）
- **英語名**: AppSettings（構成 VO: `AudioPlaybackSettings`, `EqualizerSettings`, `LibrarySettings`, `DeviceTransferSettings`, `LrcGenerationSettings`）
- **分類**: セカンダリオブジェクト / 不変設定ルートモデル
- **責務**: 音楽再生・イコライザー・ライブラリ・外部機器転送・LRC 歌詞自動生成の 5 つのドメイン関心事に属するユーザー設定を不変値オブジェクト群として束ね、範囲検証・正規化・安全な不変更新 API（`With*`）を提供する。

## 2. コレクション / シングル構成

> [!IMPORTANT]
> **コレクション / シングル構成**:
> - **シングル表示**: `SettingsDialog.xaml`（`ViewType.Settings`、[設定UI仕様書](../画面設計/設定/設定UI仕様書.md)）にてカテゴリ別セクション（オーディオ再生・出力・シャッフル、ライブラリ・フォルダ、機器転送・変換・`.lrc` 同梱、LRC 自動生成、外観・UI、システム・ログ・データ保存先・MCP）として編集する。
> - **関連画面からの部分更新**: 再生画面の音量・シャッフル設定、イコライザー画面のプリセット・DSP・AutoSwitch 設定、フォルダ画面のクイックアクセス／スキャン履歴、機器転送画面の既定転送先フォルダ等からも `SettingsApplicationService.UpdateSettingsAsync(...)` 経由で不変更新される。

## 3. 属性（プロパティ）定義と 3 層設定境界

設定モデルは以下の 3 層へ責務分離されており、`AppSettings` は音楽ドメイン設定のみを保持します（#815, #871）。

| 設定モデル | 配置層 | 永続化ファイル | 担当する関心事 |
| :--- | :--- | :--- | :--- |
| **`AppSettings`** | Domain (`AudioEffector.Domain.Entities`) | `settings.json`（`SettingsFileDto` 経由） | 音楽ドメイン設定（再生・EQ・ライブラリ・機器転送・LRC 生成） |
| **`SystemAppSettings`** | Application (`AudioEffector.Application.Settings`) | `settings.json`（`SettingsFileDto` 経由） | システム運用設定（`DataDirectoryPath`, `LogLevel`, `LogDirectoryPath`, `AutoStart`, `StartMinimized`, `McpDefaultLaunchMode`） |
| **`UiSettings`** | Presentation (`AudioEffector.Presentation.Settings`) | `ui_settings.json`（初回自動移行対応） | UI・外観設定（テーマ、レイアウト、グリッドサイズ、タブ背景、ショートカット、スペクトラム表示等） |

### 3.1 `AppSettings` 構成要素 ([AppSettings.cs](../../../AudioEffector.Domain/Entities/AppSettings.cs))

`AppSettings` は `sealed record` であり、`AppSettings.Default` 共有インスタンスと各関心事別 VO の置換／変換更新 API（`WithPlayback`, `WithEqualizer`, `WithLibrary`, `WithDeviceTransfer`, `WithLrcGeneration`）を提供します。

| プロパティ名 | 型（不変 `sealed record`） | 主な保持設定・不変条件 | 定義ファイル |
| :--- | :--- | :--- | :--- |
| **Playback** | `AudioPlaybackSettings` | `Volume`（`Volume` VO、NaN/Infinity 時 `1.0`）、`SampleRate`（既定 `44100`）、`AudioBufferSizeMs`（既定 `100`）、`AudioOutputMode`（`WasapiShared` / `WasapiExclusive` / `WaveOut`）、`FollowSourceSampleRate`、`DsdOutputMode`（`PcmConversion` / `DoP`）、`EnableNormalize`、`AutoPlayNextAlbum`、`ShuffleSettings` | [AudioPlaybackSettings.cs](../../../AudioEffector.Domain/ValueObjects/AudioPlaybackSettings.cs) |
| **Equalizer** | `EqualizerSettings` | `IsEqualizerEnabled`、`LastUsedEffectPreset`、`PreampGain`（`Gain` VO、`-12.0`〜`+12.0 dB` クランプ）、`EnableAutoGain`、`EnableLimiter`、`EnableAutoSwitch`、読み取り専用マッピング辞書（`DevicePresetMappings`, `TagPresetMappings`, `GenrePresetMappings`、大文字小文字非区別・空白エントリ除去） | [EqualizerSettings.cs](../../../AudioEffector.Domain/ValueObjects/EqualizerSettings.cs) |
| **Library** | `LibrarySettings` | `LastLibraryPath`（`FolderPath?`）、`QuickAccessFolders`（`IReadOnlyList<QuickAccessFolderEntry>`、パス重複排除・空名時フォルダ名補完）、`RecentScannedFolders`（`IReadOnlyList<RecentScannedFolderEntry>`、上限 `MaxRecentScannedFolders = 10` 件）、`DetectMetadataChangesOnRescan` | [LibrarySettings.cs](../../../AudioEffector.Domain/ValueObjects/LibrarySettings.cs) |
| **DeviceTransfer** | `DeviceTransferSettings` | `ConvertMp4ToM4a`、`ConvertFlacToMp3`、`TransferManualLrcFiles`、`TransferTextAlignedLrcFiles`、`TransferTranscribedLrcFiles`、`DeviceDefaultTransferFolders`（`IReadOnlyDictionary<string, string>`、大文字小文字非区別、`WithDeviceDefaultTransferFolder` で追加・更新・削除） | [DeviceTransferSettings.cs](../../../AudioEffector.Domain/ValueObjects/DeviceTransferSettings.cs) |
| **LrcGeneration** | `LrcGenerationSettings` | `HasAcceptedCopyrightGuideline`、`DefaultOffsetSeconds`（`-10.0`〜`+10.0` 秒クランプ・小数第 2 位丸め・NaN/Infinity 時 `0.0`） | [LrcGenerationSettings.cs](../../../AudioEffector.Domain/ValueObjects/LrcGenerationSettings.cs) |

### 3.2 永続化・後方互換契約
- `SettingsApplicationService`（`ISettingsService`）が `SettingsFileDto` / `SettingsFileDocument` を介して既存フラット JSON 形式の `settings.json` との相互変換を行い、`AppSettings` と `SystemAppSettings` を相互非干渉で更新する。
- ミュータブルな `List<T>` / `Dictionary<K,V>` の直接公開を排除し、`FileMetadataSnapshot` 鮮度監視付きメモリキャッシュによりディープコピー不要で安全に共有返却する。

## 4. アクション（操作）定義

| アクション名 | 動詞 | トリガー / 操作 | 影響・結果 | 状態 | 関連コマンド / 実装 |
| :--- | :--- | :--- | :--- | :---: | :--- |
| **ドメイン設定の読み込み・保存** | Load / Save | アプリ起動時、設定画面の変更操作 | `settings.json` から `AppSettings` を復元・原子的保存 | 実装済み | `SettingsApplicationService.LoadSettingsAsync` / `SaveSettingsAsync` / `UpdateSettingsAsync` ([SettingsApplicationService.cs](../../../AudioEffector.Application/ApplicationServices/SettingsApplicationService.cs)) |
| **システム運用設定の読み込み・保存** | Manage System | 設定画面のログ・自動起動・MCP・データ保存先設定 | `SystemAppSettings` を独立更新し、ドメイン設定へ干渉せず永続化 | 実装済み | `LoadSystemSettingsAsync` / `SaveSystemSettingsAsync` / `UpdateSystemSettingsAsync` |
| **データ保存先ディレクトリ変更・移行** | Migrate Data Dir | 設定画面「データ保存先変更」操作 | `IDataDirectoryMigrationService.ChangeDataDirectoryAsync` により既存データ移行（`None` / `Copy` / `Move`）と `SystemAppSettings.DataDirectoryPath` 更新 | 実装済み | [DataDirectoryMigrationService.cs](../../../AudioEffector.Application/ApplicationServices/DataDirectoryMigrationService.cs) |

## 5. 関連仕様書
- [設定UI仕様書](../画面設計/設定/設定UI仕様書.md)
- [06. 設定・カスタマイズ（ユースケース）](../ユースケース/06_設定・カスタマイズ.md)
- [ドメイン層詳細設計書](../../詳細設計/アーキテクチャ/ドメイン層詳細設計書.md) / [アプリケーション層詳細設計書](../../詳細設計/アーキテクチャ/アプリケーション層詳細設計書.md)
