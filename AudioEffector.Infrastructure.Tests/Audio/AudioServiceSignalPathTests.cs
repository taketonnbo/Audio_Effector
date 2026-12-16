using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Audio;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// AudioService のシグナルパス情報構築・Bit-Exact 判定およびテレメトリ取得 API を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class AudioServiceSignalPathTests
{
    /// <summary>
    /// 未再生状態の AudioService で GetCurrentSignalPathInfo を呼ぶと Empty を返し、ResetAudioClipCount が例外なく完了することを検証します。
    /// </summary>
    [Fact]
    public void GetCurrentSignalPathInfo_未再生時_Emptyを返しResetAudioClipCountが安全に完了すること()
    {
        // Arrange
        using var sut = new AudioService();

        // Act
        AudioSignalPathInfo info = sut.GetCurrentSignalPathInfo();
        var ex = Record.Exception(() => sut.ResetAudioClipCount());

        // Assert
        Assert.Equal(AudioSignalPathInfo.Empty, info);
        Assert.Null(ex);
    }

    /// <summary>
    /// WASAPI 排他・リサンプリング無し・EQ バイパス・ノーマライズ無しの場合に IsBitExact が true となることを検証します。
    /// </summary>
    [Fact]
    public void BuildSignalPathInfo_WASAPI排他かつDSPバイパス時_IsBitExactがtrueとなること()
    {
        // Arrange
        var track = new Track
        {
            FilePath = @"C:\Music\hi_res.flac",
            Format = "FLAC",
            SampleRate = 96000,
            BitsPerSample = 24,
            Bitrate = 2800
        };

        // Act
        AudioSignalPathInfo info = AudioService.BuildSignalPathInfo(
            track: track,
            sourceFilePath: track.FilePath,
            sourceSampleRate: 96000,
            sourceBitDepth: 24,
            sourceChannels: 2,
            isResampled: false,
            dspSampleRate: 96000,
            isEqualizerActive: false,
            equalizerPreampDb: 0.0f,
            isLimiterEnabled: false,
            isPeakNormalizationActive: false,
            isDoP: false,
            outputBackend: AudioOutputBackend.WasapiExclusiveEventSync,
            outputDeviceName: "USB DAC",
            outputLatencyMs: 50);

        // Assert
        Assert.Equal("FLAC 96k/24b", info.SourceFormatLabel);
        Assert.Equal("WASAPI Exclusive", info.OutputModeLabel);
        Assert.True(info.IsBitExact);
        Assert.False(info.IsResampled);
        Assert.Equal(96000, info.OutputSampleRate);
        Assert.Equal(50, info.OutputLatencyMs);
    }

    /// <summary>
    /// DoP ネイティブ出力（WASAPI 排他）時に OutputModeLabel が WASAPI DoP・IsBitExact が true となることを検証します。
    /// </summary>
    [Fact]
    public void BuildSignalPathInfo_DoP排他出力時_WASAPIDoPかつIsBitExactがtrueとなること()
    {
        // Arrange
        var track = new Track
        {
            FilePath = @"C:\Music\sacd.dsf",
            Format = "DSD128",
            SampleRate = 5644800,
            BitsPerSample = 1
        };

        // Act
        AudioSignalPathInfo info = AudioService.BuildSignalPathInfo(
            track: track,
            sourceFilePath: track.FilePath,
            sourceSampleRate: 352800,
            sourceBitDepth: 1,
            sourceChannels: 2,
            isResampled: false,
            dspSampleRate: 352800,
            isEqualizerActive: false,
            equalizerPreampDb: 0.0f,
            isLimiterEnabled: false,
            isPeakNormalizationActive: false,
            isDoP: true,
            outputBackend: AudioOutputBackend.WasapiExclusiveEventSync,
            outputDeviceName: string.Empty,
            outputLatencyMs: 100);

        // Assert
        Assert.Equal("DSD128", info.SourceFormatLabel);
        Assert.Equal("WASAPI DoP", info.OutputModeLabel);
        Assert.True(info.IsBitExact);
    }

    /// <summary>
    /// 共有モード・リサンプリング・EQ有効・プリアンプ非ゼロ・リミッター有効・ノーマライズ有効のいずれかに該当する場合、IsBitExact が false となることを検証します。
    /// </summary>
    [Theory]
    [InlineData(AudioOutputBackend.WasapiSharedEventSync, false, false, 0.0f, false, false)]
    [InlineData(AudioOutputBackend.WaveOutEvent, false, false, 0.0f, false, false)]
    [InlineData(AudioOutputBackend.WasapiExclusiveEventSync, true, false, 0.0f, false, false)]
    [InlineData(AudioOutputBackend.WasapiExclusiveEventSync, false, true, 0.0f, false, false)]
    [InlineData(AudioOutputBackend.WasapiExclusiveEventSync, false, false, -3.0f, false, false)]
    [InlineData(AudioOutputBackend.WasapiExclusiveEventSync, false, false, 0.0f, true, false)]
    [InlineData(AudioOutputBackend.WasapiExclusiveEventSync, false, false, 0.0f, false, true)]
    public void BuildSignalPathInfo_非ビットパーフェクト条件該当時_IsBitExactがfalseとなること(
        AudioOutputBackend backend,
        bool isResampled,
        bool isEqActive,
        float preampDb,
        bool isLimiterEnabled,
        bool isNormalizeActive)
    {
        // Arrange
        var track = new Track
        {
            FilePath = @"C:\Music\track.mp3",
            Format = "MP3",
            SampleRate = 44100,
            BitsPerSample = 16,
            Bitrate = 320
        };

        // Act
        AudioSignalPathInfo info = AudioService.BuildSignalPathInfo(
            track: track,
            sourceFilePath: track.FilePath,
            sourceSampleRate: 44100,
            sourceBitDepth: 16,
            sourceChannels: 2,
            isResampled: isResampled,
            dspSampleRate: isResampled ? 48000 : 44100,
            isEqualizerActive: isEqActive,
            equalizerPreampDb: preampDb,
            isLimiterEnabled: isLimiterEnabled,
            isPeakNormalizationActive: isNormalizeActive,
            isDoP: false,
            outputBackend: backend,
            outputDeviceName: string.Empty,
            outputLatencyMs: 100);

        // Assert
        Assert.Equal("MP3 44.1k/16b", info.SourceFormatLabel);
        Assert.False(info.IsBitExact);
    }

    /// <summary>
    /// プリアンプやソフトリミッターが設定されていても EQ 全体がバイパス（無効）時は実効値が無効化され、IsBitExact が true となることを検証します。
    /// </summary>
    [Fact]
    public void EvaluateBitExact_EQバイパス時はプリアンプやリミッター設定に依らず無効化されtrueとなること()
    {
        // Arrange: AudioService 側で !isDoP && _equalizerEnabled が false のときは preamp=0, limiter=false が渡される契約
        bool isEqStageEnabled = false;
        float effectivePreamp = isEqStageEnabled ? 3.0f : 0.0f;
        bool effectiveLimiter = isEqStageEnabled && true;

        // Act
        bool isBitExact = AudioSignalPathInfo.EvaluateBitExact(
            isDoP: false,
            isWasapiExclusive: true,
            isResampled: false,
            isEqualizerActive: isEqStageEnabled,
            equalizerPreampDb: effectivePreamp,
            isLimiterEnabled: effectiveLimiter,
            isPeakNormalizationActive: false);

        // Assert
        Assert.True(isBitExact);
    }

    /// <summary>
    /// AudioService.Frequencies がドメイン正本 EqualizerPreset.STANDARD_10_BAND_FREQUENCIES（特に低域 2 バンド 31.25f / 62.5f）と完全一致し、静的配列のコピーであることを検証します。
    /// </summary>
    [Fact]
    public void Frequencies_初期化時_ドメイン正本10バンド周波数と完全一致すること()
    {
        // Arrange
        using var sut = new AudioService();

        // Act
        float[] frequencies = sut.Frequencies;

        // Assert
        Assert.Equal(EqualizerPreset.STANDARD_10_BAND_FREQUENCIES, frequencies);
        Assert.Equal(31.25f, frequencies[0]);
        Assert.Equal(62.5f, frequencies[1]);
        Assert.NotSame(EqualizerPreset.STANDARD_10_BAND_FREQUENCIES, frequencies);
    }
}
