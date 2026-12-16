# 04. オーディオパイプライン・ネイティブランタイム・外部 I/O 結合シナリオ (`IT-AUDIO`)

NAudio 再生パイプライン（`WaveBuffer` 互換・DSD/DoP・EQ DSP・出力切替・フォーマット変換）、ネイティブランタイムロード、LRC 生成 I/O、および機器転送アダプタの実 I/O 結合を検証するシナリオを定義します。

参照原典:
- [01_楽曲再生・再生制御.md](../../../設計/原典/機能要件/01_楽曲再生・再生制御.md)（`CN-PLY-007`〜`CN-PLY-011`, `CN-PLY-014`, `CN-PLY-INV-001`, `CN-PLY-INV-004`, `CN-PLY-INV-005`）
- [05_イコライザー・オーディオエフェクト.md](../../../設計/原典/機能要件/05_イコライザー・オーディオエフェクト.md)（`CN-EQ-001`〜`CN-EQ-006`, `CN-EQ-INV-002`〜`CN-EQ-INV-004`）
- [06_機器転送・同期.md](../../../設計/原典/機能要件/06_機器転送・同期.md)（`CN-DEV-005`〜`CN-DEV-011`, `CN-DEV-INV-001`〜`CN-DEV-INV-005`）
- [07_歌詞表示・LRC自動生成.md](../../../設計/原典/機能要件/07_歌詞表示・LRC自動生成.md)（`CN-LYR-007`〜`CN-LYR-011`, `CN-LYR-INV-001`〜`CN-LYR-INV-004`）

---

## 実装済みシナリオ

### `IT-AUDIO-001` オーディオ出力ファクトリ・再生エンジン・連続曲切替結合
- **関連原典 ID**: `CN-PLY-007`, `CN-PLY-008`, `CN-PLY-009`, `CN-PLY-014`, `CN-PLY-INV-001`, `CN-PLY-INV-003`
- **検証観点**:
  - `AudioOutputFactory` による WASAPI 排他／共有／WaveOut の段階的フォールバックとサンプルレート追従。
  - `AudioService` / `NAudioPlaybackEngine` における実 WAV ファイル再生・連続曲切替トランザクション・旧デバイス確実解放。
- **対応テストクラス**:
  - `AudioEffector.Infrastructure.Tests/Audio/AudioOutputFactoryTests.cs` (`AudioOutputFactoryTests`)
  - `AudioEffector.Infrastructure.Tests/Audio/AudioServicePlayTrackAsyncTests.cs` (`AudioServicePlayTrackAsyncTests`)
  - `AudioEffector.Infrastructure.Tests/Audio/NAudioPlaybackEngineTests.cs` (`NAudioPlaybackEngineTests`)

### `IT-AUDIO-002` `ISampleProvider` / DSP / `WaveBuffer` 互換パイプライン結合
- **関連原典 ID**: `CN-PLY-010`, `CN-EQ-001`, `CN-EQ-004`, `CN-EQ-006`, `CN-EQ-INV-002`, `CN-EQ-INV-004`
- **検証観点**:
  - `BufferedAsyncSampleProvider`・`EqualizerDsp`・`SampleToPcmWaveProvider` に対して NAudio 実出力経路相当の `WaveBuffer.FloatBuffer` を渡し、`ArrayTypeMismatchException` 非発生・バイパス無劣化・クリッピング防止を検証する。
- **対応テストクラス**:
  - `AudioEffector.Infrastructure.Tests/Audio/BufferedAsyncSampleProviderTests.cs` (`BufferedAsyncSampleProviderTests`)
  - `AudioEffector.Infrastructure.Tests/Audio/EqualizerDspTests.cs` (`EqualizerDspTests`)
  - `AudioEffector.Infrastructure.Tests/Audio/SampleToPcmWaveProviderTests.cs` (`SampleToPcmWaveProviderTests`)

### `IT-AUDIO-003` DSD / DoP 読み込み・MediaFoundation トランスコード結合
- **関連原典 ID**: `CN-PLY-008`, `CN-PLY-INV-005`, `CN-DEV-007`
- **検証観点**:
  - `DsdAudioFileReader` / `DsdDoPWaveProvider` の実 DSD バイナリ読み込み・DoP パッキング。
  - `MediaFoundationAudioTranscodeService` の実一時ファイル変換・キャンセル時不完全ファイル削除。
- **対応テストクラス**:
  - `AudioEffector.Infrastructure.Tests/Audio/DsdAudioFileReaderTests.cs` (`DsdAudioFileReaderTests`)
  - `AudioEffector.Infrastructure.Tests/Audio/DsdDoPWaveProviderTests.cs` (`DsdDoPWaveProviderTests`)
  - `AudioEffector.Infrastructure.Tests/Audio/MediaFoundationAudioTranscodeServiceTests.cs` (`MediaFoundationAudioTranscodeServiceTests`)

### `IT-AUDIO-004` ネイティブランタイム（Whisper / 音声処理 DLL）スモーク結合
- **関連原典 ID**: `CN-LYR-007`, `CN-LYR-011`, `CN-LYR-INV-004`
- **検証観点**:
  - 配布ネイティブランタイムのロード・初期化スモーク検証および障害時の非クラッシュ保護。
- **対応テストクラス**:
  - `AudioEffector.Infrastructure.Tests/Integration/NativeRuntimeIntegrationSmokeTests.cs` (`NativeRuntimeIntegrationSmokeTests`)

### `IT-AUDIO-005` LRC 自動生成パイプライン（PCM デコード・文字コード・Whisper アライメント・モデル管理）結合
- **関連原典 ID**: `CN-LYR-007`, `CN-LYR-008`, `CN-LYR-010`, `CN-LYR-011`, `CN-LYR-INV-001`, `CN-LYR-INV-002`
- **検証観点**:
  - 実ファイルを用いた PCM デコード、非 UTF-8 歌詞テキストの文字コード判定／変換、ローカルモデル管理、アライメント出力および元ファイル非改変保証。
- **対応テストクラス**:
  - `AudioEffector.Application.Tests/ApplicationServices/LrcGenerationApplicationServiceTests.cs` (`LrcGenerationApplicationServiceTests`)
  - `AudioEffector.Application.Tests/ApplicationServices/LrcGenerationHelperTests.cs` (`LrcGenerationHelperTests`)
  - `AudioEffector.Application.Tests/Common/CompanionLrcResolverTests.cs` (`CompanionLrcResolverTests`)
  - `AudioEffector.Infrastructure.Tests/LrcGeneration/AudioPcmDecoderTests.cs` (`AudioPcmDecoderTests`)
  - `AudioEffector.Infrastructure.Tests/LrcGeneration/TextEncodingServiceTests.cs` (`TextEncodingServiceTests`)
  - `AudioEffector.Infrastructure.Tests/LrcGeneration/WhisperLocalAlignmentEngineTests.cs` (`WhisperLocalAlignmentEngineTests`)
  - `AudioEffector.Infrastructure.Tests/LrcGeneration/WhisperModelManagerTests.cs` (`WhisperModelManagerTests`)

### `IT-AUDIO-006` 機器転送・逆取り込み（MTP / ポータブルストレージ / パス境界防御）実 I/O 結合
- **関連原典 ID**: `CN-DEV-005`, `CN-DEV-006`, `CN-DEV-008`, `CN-DEV-009`, `CN-DEV-011`, `CN-DEV-INV-001`〜`CN-DEV-INV-005`
- **検証観点**:
  - 順転送・逆取り込み・`.lrc` 同梱転送におけるファイル名サニタイズ、ディレクトリ逸脱防御、既存ファイル上書き防止、途中キャンセル時の一時／不完全ファイル削除。
- **対応テストクラス**:
  - `AudioEffector.Application.Tests/ApplicationServices/DataTransferApplicationServiceTests.cs` (`DataTransferApplicationServiceTests`)
  - `AudioEffector.Application.Tests/ApplicationServices/DevicePathHelperTests.cs` (`DevicePathHelperTests`)
  - `AudioEffector.Infrastructure.Tests/DataTransfer/MtpDataTransferAdapterTests.cs` (`MtpDataTransferAdapterTests`)
  - `AudioEffector.Infrastructure.Tests/DataTransfer/PortableDeviceStorageGatewayTests.cs` (`PortableDeviceStorageGatewayTests`)
