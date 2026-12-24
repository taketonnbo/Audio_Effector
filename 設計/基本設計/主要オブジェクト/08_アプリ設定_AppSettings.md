# 主要オブジェクト仕様書: アプリ設定 (AppSettings)

- **対応する原典（Canon）**: [ドメインルール 原典](../../原典/共通/01_ドメインルール.md)
- **正本実装**: `AudioEffector.Domain/Entities/AppSettings.cs`（構成値オブジェクト: `AudioPlaybackSettings.cs`, `EqualizerSettings.cs`, `LibrarySettings.cs`, `DeviceTransferSettings.cs`, `LrcGenerationSettings.cs`）

## 1. 基本情報（ドメイン責務）

- **オブジェクト名**: アプリ設定（ドメイン設定ルート）
- **英語名**: `AppSettings`
- **分類**: 不変設定ルートモデル（`sealed record`、5 つの不変設定値オブジェクトを集約）
- **責務**: 音楽再生・イコライザー・ライブラリ・外部機器転送・LRC 歌詞自動生成の 5 つの音楽ドメイン設定のみを不変値オブジェクト群として束ね、数値・列挙・コレクションの範囲検証・正規化と安全な不変更新 API（`With*`）を提供する。システム運用設定（データ保存先・ログ・OS 自動起動・MCP 起動モード等）および UI 外観設定（テーマ・レイアウト・ショートカット等）はドメイン境界外として混在させない（`[CN-DOM-INV-009]`）。

## 2. 主要属性の定義

### 2.1 `AppSettings` ルート属性

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **Playback** | `AudioPlaybackSettings` | オーディオ再生・出力方式・シャッフルに関する不変設定（`null` 指定時は `AudioPlaybackSettings.Default` へ正規化）。 |
| **Equalizer** | `EqualizerSettings` | イコライザー DSP・プリセット・自動切替ルールに関する不変設定（`null` 指定時は `EqualizerSettings.Default` へ正規化）。 |
| **Library** | `LibrarySettings` | ライブラリ参照パス・クイックアクセス・最近のスキャン履歴に関する不変設定（`null` 指定時は `LibrarySettings.Default` へ正規化）。 |
| **DeviceTransfer** | `DeviceTransferSettings` | 外部機器転送時の音声変換・歌詞同梱・機器別既定転送先に関する不変設定（`null` 指定時は `DeviceTransferSettings.Default` へ正規化）。 |
| **LrcGeneration** | `LrcGenerationSettings` | LRC 歌詞自動生成に関する不変設定（`null` 指定時は `LrcGenerationSettings.Default` へ正規化）。 |

### 2.2 構成値オブジェクトの主要属性と不変制約

| 属性名 | 型 | 意味・不変制約 |
| :--- | :--- | :--- |
| **Playback.Volume** | `Volume` | マスター音量（`0.0`〜`1.0`、既定 `1.0`）。`NaN`・無限大は既定値 `1.0`、範囲外は `0.0`〜`1.0` へクランプ（`[CN-DOM-INV-007]`）。 |
| **Playback.SampleRate** / **AudioBufferSizeMs** | `int` / `int` | サンプリングレート（Hz、既定 `44100`）およびバッファサイズ（ms、既定 `100`）。`0` 以下指定時は各既定値へフォールバックする。 |
| **Playback.AudioOutputMode** / **DsdOutputMode** | `AudioOutputMode` / `DsdOutputMode` | 出力モード（既定 `WasapiShared`）および DSD 出力方式（既定 `PcmConversion`）。未定義列挙値は既定値へフォールバックする。 |
| **Playback.FollowSourceSampleRate** / **EnableNormalize** / **AutoPlayNextAlbum** | `bool` | ソースサンプルレート追従（既定 `false`）、音量正規化（既定 `false`）、次アルバム自動再生（既定 `true`）。 |
| **Playback.OutputDeviceId** / **OutputDeviceName** | `string?` / `string?` | 音声出力デバイス識別子（WASAPI `MMDevice.ID`。`null` または空白はシステム既定デバイス）および未接続時の UI 案内用表示名（各プロパティ `init` は前後空白トリム・空白は `null`、`WithOutputDevice` 経由時は `OutputDeviceId` が `null` のとき `OutputDeviceName` も `null` へ正規化）。 |
| **Playback.ShuffleSettings** | `ShuffleSettings` | シャッフル選曲モード（既定 `FullCycle`）および 4 係数（`ArtistAffinity`, `AlbumAffinity`, `YearAffinity`, `PlayCountBalance`、各 `-1.0`〜`+1.0` クランプ、非有限値は `0.0`、`[CN-DOM-INV-007]`）。`null` 時は `ShuffleSettings.Default`。 |
| **Equalizer.IsEqualizerEnabled** / **EnableAutoGain** / **EnableLimiter** / **EnableAutoSwitch** | `bool` | EQ 有効（既定 `true`）、オートゲイン（既定 `true`）、ソフトリミッター（既定 `true`）、自動切替（既定 `false`）。 |
| **Equalizer.LastUsedEffectPreset** | `string?` | 前回適用されていたプリセット名（未設定時は `null`）。 |
| **Equalizer.PreampGain** | `Gain` | プリアンプゲイン（既定 `Gain.Zero`、`-12.0`〜`+12.0 dB` クランプ、`NaN`・無限大は `0.0f` へ正規化、`[CN-DOM-INV-007]`）。 |
| **Equalizer.DevicePresetMappings** / **TagPresetMappings** / **GenrePresetMappings** | `IReadOnlyDictionary<string, string>` | 出力デバイス・タグ・ジャンル別のプリセット紐づけ辞書。`TagPresetMappings` はスマートタグ仕様に従い大文字・小文字を区別（`StringComparer.Ordinal`）、`DevicePresetMappings` / `GenrePresetMappings` は大文字・小文字非区別。いずれもキーまたは値が空白のエントリを除外し前後空白をトリムする。 |
| **Library.LastLibraryPath** | `FolderPath?` | 最終参照ライブラリフォルダパス（空パス指定時は `null` へ正規化）。 |
| **Library.QuickAccessFolders** | `IReadOnlyList<QuickAccessFolderEntry>` | クイックアクセスフォルダ一覧。空パス除外・大文字小文字非区別でパス重複排除・表示名空白時はフォルダ末尾名へ補完する。 |
| **Library.RecentScannedFolders** | `IReadOnlyList<RecentScannedFolderEntry>` | 最近スキャンしたフォルダ履歴一覧。空パス除外・パス重複排除・最大 `MaxRecentScannedFolders = 10` 件へ制限する。 |
| **Library.DetectMetadataChangesOnRescan** | `bool` | 再スキャン時のメタデータ変更検知フラグ（既定 `false`）。 |
| **DeviceTransfer.ConvertMp4ToM4a** / **ConvertFlacToMp3** | `bool` | 転送時の MP4→M4A / FLAC→MP3 自動変換フラグ（既定 `false`）。 |
| **DeviceTransfer.TransferManualLrcFiles** / **TransferTextAlignedLrcFiles** / **TransferTranscribedLrcFiles** | `bool` | 種別別 `.lrc` 歌詞ファイルの同梱転送フラグ（既定 `false`）。 |
| **DeviceTransfer.DeviceDefaultTransferFolders** | `IReadOnlyDictionary<string, string>` | 機器識別子ごとの既定転送先フォルダ辞書（大文字・小文字非区別、空白キー・`null` 値を除外）。 |
| **LrcGeneration.HasAcceptedCopyrightGuideline** | `bool` | LRC 自動生成の著作権・利用ガイドライン承諾状態（既定 `false`）。 |
| **LrcGeneration.DefaultOffsetSeconds** | `double` | LRC 自動生成時の初期全体オフセット秒数（既定 `0.0`、`-10.0`〜`+10.0` 秒クランプ・小数点第 2 位四捨五入、`NaN`・無限大は `0.0` へ正規化、`[CN-DOM-INV-007]`）。 |

## 3. アクション（操作）定義

| アクション名 | 動詞 | 状態変化・結果 |
| :--- | :--- | :--- |
| **既定設定取得（`AppSettings.Default`）** | Get Default | 5 つの構成 VO がすべて既定値で初期化された不変共有インスタンスを返す。 |
| **区分別不変更新（`WithPlayback` / `WithEqualizer` / `WithLibrary` / `WithDeviceTransfer` / `WithLrcGeneration`）** | Update Section | 対象区分の VO 置換または変換関数（`Func<T, T>`）により新しい `AppSettings` を生成する（`null` 指定時は該当区分の既定 VO を適用、元インスタンスは不変）。 |
| **個別項目不変更新（各 VO の `With*`）** | Update Field | 各構成 VO の個別設定を範囲正規化・クランプ付きで更新した新しいインスタンスを返す（`AudioPlaybackSettings.WithOutputDevice` は空白識別子時に識別子・表示名の双方を `null` へ正規化、`DeviceTransferSettings.WithDeviceDefaultTransferFolder` は空白パス指定で該当機器エントリを削除）。 |
| **オートゲイン推奨プリアンプ算出（`EqualizerSettings.CalculateAutoGainPreampDb`）** | Calculate | バンドゲイン群の最大正ブースト量からクリッピング防止用の推奨プリアンプ値（`-12.0`〜`0.0 dB`）を算出する（状態変更なし）。 |
| **数値・範囲正規化（`NormalizeVolume` / `NormalizePreampDb` / `NormalizeParameter` / `NormalizeDefaultOffsetSeconds`）** | Normalize | `NaN`・無限大・範囲外入力を有効範囲または安全既定値へ正規化する（`[CN-DOM-INV-007]`）。 |
