using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Services;

/// <summary>
/// AudioQualityClassifier のフォーマット名正規化および Lossless / Hi-Res 統一判定を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class AudioQualityClassifierTests
{
    /// <summary>
    /// サンプリング周波数・ビット深度・フォーマット名の境界値に対して統一 Hi-Res 判定が期待通りの結果を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(44100, 16, "FLAC", false)]
    [InlineData(48000, 16, "WAV", false)]
    [InlineData(48000, 20, "FLAC", true)]
    [InlineData(48000, 24, "FLAC", true)]
    [InlineData(88200, 16, "FLAC", true)]
    [InlineData(96000, 24, "ALAC", true)]
    [InlineData(192000, 24, "WAV", true)]
    [InlineData(2822400, 1, "DSF", true)]
    [InlineData(5644800, 1, "DFF", true)]
    public void IsHiRes_各種境界値とフォーマット_統一基準通りの判定結果を返すこと(
        int sampleRate,
        int bitsPerSample,
        string format,
        bool expected)
    {
        // Arrange & Act
        bool actual = AudioQualityClassifier.IsHiRes(sampleRate, bitsPerSample, format);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// M4A 内 ALAC / AAC、WMA 内 WMA Lossless / WMA、および .aif のフォーマット名正規化と Lossless 判定を検証します。
    /// </summary>
    [Theory]
    [InlineData(@"C:\Music\song.m4a", "MPEG-4 Audio (alac)", "ALAC", true)]
    [InlineData(@"C:\Music\song.m4a", "Apple Lossless Audio Codec", "ALAC", true)]
    [InlineData(@"C:\Music\song.m4a", "MPEG-4 Audio (mp4a)", "M4A", false)]
    [InlineData(@"C:\Music\song.wma", "Windows Media Audio 9 Lossless", "WMA Lossless", true)]
    [InlineData(@"C:\Music\song.wma", "Windows Media Audio 9", "WMA", false)]
    [InlineData(@"C:\Music\song.aif", null, "AIFF", true)]
    [InlineData(@"C:\Music\song.aiff", null, "AIFF", true)]
    [InlineData(@"C:\Music\song.opus", "Opus Audio", "OPUS", false)]
    [InlineData(@"C:\Music\song.dsf", null, "DSF", true)]
    [InlineData(@"C:\Music\song.wav", "ADPCM", "WAV", true)]
    [InlineData(@"C:\Music\song.mp3", "IMA ADPCM", "MP3", false)]
    [InlineData(@"C:\Music\song.mp4", "Apple Lossless Audio Codec", "ALAC", true)]
    [InlineData(".hidden.aif", null, "AIFF", true)]
    [InlineData(".hidden.mp3", null, "MP3", false)]
    [InlineData(null, null, "AUDIO", false)]
    [InlineData("", null, "AUDIO", false)]
    public void ResolveFormatNameとIsLossless_コーデック説明と拡張子_期待通りのフォーマット名とロスレス判定を返すこと(
        string? filePath,
        string? codecDescription,
        string expectedFormat,
        bool expectedLossless)
    {
        // Arrange
        string?[]? codecs = codecDescription != null ? [codecDescription] : null;

        // Act
        string actualFormat = AudioQualityClassifier.ResolveFormatName(filePath, codecs);
        bool actualLossless = AudioQualityClassifier.IsLossless(filePath, codecs, actualFormat);

        // Assert
        Assert.Equal(expectedFormat, actualFormat);
        Assert.Equal(expectedLossless, actualLossless);
    }

    /// <summary>
    /// AudioPath.SupportedExtensions と AudioPath.LosslessExtensions に .aif / .opus / .dsf / .dff が漏れなく含まれることを検証します。
    /// </summary>
    [Fact]
    public void AudioPath_共通拡張子定義_期待する拡張子が含まれること()
    {
        // Arrange & Act & Assert
        Assert.Contains(".aif", AudioPath.SupportedExtensions);
        Assert.Contains(".opus", AudioPath.SupportedExtensions);
        Assert.Contains(".mp4", AudioPath.SupportedExtensions);
        Assert.Contains(".dsf", AudioPath.SupportedExtensions);
        Assert.Contains(".dff", AudioPath.SupportedExtensions);

        Assert.Contains(".aif", AudioPath.LosslessExtensions);
        Assert.Contains(".dsf", AudioPath.LosslessExtensions);
        Assert.Contains(".dff", AudioPath.LosslessExtensions);
        Assert.DoesNotContain(".mp3", AudioPath.LosslessExtensions);
        Assert.DoesNotContain(".opus", AudioPath.LosslessExtensions);
        Assert.True(AudioPath.IsSupportedAudioExtension(".hidden.mp3"));
        Assert.True(AudioPath.IsLosslessExtension(".hidden.flac"));
    }
}
