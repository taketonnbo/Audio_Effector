using System;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Services;

/// <summary>
/// AudioAnalysisCalculator の位相相関・Peak/RMS・クレストファクター・LUFS・支配周波数・スペクトル特徴量算出を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class AudioAnalysisCalculatorTests
{
    /// <summary>
    /// 同相ステレオ正弦波（L == R）を入力した場合、位相相関が +1.0、クレストファクターが約 3.01 dB となることを検証します。
    /// </summary>
    [Fact]
    public void Analyze_同相正弦波入力時_位相相関プラス1とクレストファクター約3dBを算出すること()
    {
        // Arrange
        var sut = new AudioAnalysisCalculator();
        const int sampleRate = 48000;
        const int length = 4800; // 100ms（440Hz / 1000Hz いずれも十分な周期）
        var left = new float[length];
        var right = new float[length];
        for (int i = 0; i < length; i++)
        {
            float sample = MathF.Sin(2.0f * MathF.PI * 1000.0f * i / sampleRate);
            left[i] = sample;
            right[i] = sample;
        }

        // Act
        AudioAnalysisSnapshot snapshot = sut.Analyze(left, right, ReadOnlySpan<double>.Empty, sampleRate);

        // Assert
        Assert.InRange(snapshot.PhaseCorrelation, 0.999, 1.0);
        Assert.InRange(snapshot.PeakLeftDb, -0.05, 0.05);
        Assert.InRange(snapshot.PeakRightDb, -0.05, 0.05);
        Assert.InRange(snapshot.RmsLeftDb, -3.15, -2.90);
        Assert.InRange(snapshot.RmsRightDb, -3.15, -2.90);
        Assert.InRange(snapshot.CrestFactorDb, 2.95, 3.10);
        Assert.True(snapshot.MomentaryLufs > AudioAnalysisSnapshot.MinLufs);
    }

    /// <summary>
    /// 逆相ステレオ正弦波（L == -R）を入力した場合、位相相関が -1.0 となることを検証します。
    /// </summary>
    [Fact]
    public void CalculatePhaseCorrelation_逆相ステレオ入力時_マイナス1を返すこと()
    {
        // Arrange
        var sut = new AudioAnalysisCalculator();
        const int length = 1024;
        var left = new float[length];
        var right = new float[length];
        for (int i = 0; i < length; i++)
        {
            float sample = MathF.Sin(2.0f * MathF.PI * 440.0f * i / 44100.0f);
            left[i] = sample;
            right[i] = -sample;
        }

        // Act
        double correlation = sut.CalculatePhaseCorrelation(left, right);

        // Assert
        Assert.InRange(correlation, -1.0, -0.999);
    }

    /// <summary>
    /// 直交する独立信号（sin と cos の整数周期）を入力した場合、位相相関が約 0.0 となることを検証します。
    /// </summary>
    [Fact]
    public void CalculatePhaseCorrelation_直交する独立信号入力時_ほぼ0を返すこと()
    {
        // Arrange
        var sut = new AudioAnalysisCalculator();
        const int length = 1024;
        var left = new float[length];
        var right = new float[length];
        for (int i = 0; i < length; i++)
        {
            float phase = 2.0f * MathF.PI * 8.0f * i / length;
            left[i] = MathF.Sin(phase);
            right[i] = MathF.Cos(phase);
        }

        // Act
        double correlation = sut.CalculatePhaseCorrelation(left, right);

        // Assert
        Assert.InRange(correlation, -0.01, 0.01);
    }

    /// <summary>
    /// 無音および NaN/Infinity 混入入力でも NaN・Infinity を返さず安全なフロア値を返すことを検証します。
    /// </summary>
    [Fact]
    public void Analyze_無音および異常値混入時_NaNやInfinityを返さず安全値でガードされること()
    {
        // Arrange
        var sut = new AudioAnalysisCalculator();
        var silentLeft = new float[1024];
        var silentRight = new float[1024];
        var silentFft = new double[512];

        var invalidLeft = new float[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0f };
        var invalidRight = new float[] { float.NegativeInfinity, 0f, float.NaN, float.PositiveInfinity };
        var invalidFft = new double[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1.0 };

        // Act
        AudioAnalysisSnapshot silentSnapshot = sut.Analyze(silentLeft, silentRight, silentFft, 44100);
        AudioAnalysisSnapshot invalidSnapshot = sut.Analyze(invalidLeft, invalidRight, invalidFft, 44100);

        // Assert
        Assert.Equal(AudioAnalysisSnapshot.MinLevelDb, silentSnapshot.PeakLeftDb);
        Assert.Equal(AudioAnalysisSnapshot.MinLevelDb, silentSnapshot.RmsLeftDb);
        Assert.Equal(0.0, silentSnapshot.CrestFactorDb);
        Assert.Equal(0.0, silentSnapshot.PhaseCorrelation);
        Assert.Equal(AudioAnalysisSnapshot.MinLufs, silentSnapshot.MomentaryLufs);
        Assert.Equal(0.0, silentSnapshot.DominantFrequencyHz);
        Assert.Equal(string.Empty, silentSnapshot.DominantNoteName);
        Assert.Equal(0.0, silentSnapshot.SpectralCentroidHz);
        Assert.Equal(0.0, silentSnapshot.LowBandRatio);
        Assert.Equal(0.0, silentSnapshot.MidBandRatio);
        Assert.Equal(0.0, silentSnapshot.HighBandRatio);

        Assert.True(double.IsFinite(invalidSnapshot.PeakLeftDb));
        Assert.True(double.IsFinite(invalidSnapshot.PeakRightDb));
        Assert.True(double.IsFinite(invalidSnapshot.RmsLeftDb));
        Assert.True(double.IsFinite(invalidSnapshot.RmsRightDb));
        Assert.True(double.IsFinite(invalidSnapshot.CrestFactorDb));
        Assert.True(double.IsFinite(invalidSnapshot.PhaseCorrelation));
        Assert.True(double.IsFinite(invalidSnapshot.MomentaryLufs));
        Assert.True(double.IsFinite(invalidSnapshot.DominantFrequencyHz));
        Assert.True(double.IsFinite(invalidSnapshot.SpectralCentroidHz));
        Assert.Equal(AudioAnalysisSnapshot.MinLufs, invalidSnapshot.MomentaryLufs);
    }

    /// <summary>
    /// 440Hz 付近にピークを持つ FFT 振幅配列から支配周波数 440Hz 付近および音階名 A4 を算出できることを検証します。
    /// </summary>
    [Fact]
    public void CalculateDominantFrequency_440Hzピーク入力時_A4と正確な周波数を算出すること()
    {
        // Arrange
        var sut = new AudioAnalysisCalculator();
        const int sampleRate = 44100;
        const int fftLength = 1024;
        double binWidth = (double)sampleRate / fftLength; // 約 43.0664 Hz
        var magnitudes = new double[fftLength / 2];

        // 440Hz は bin 10.2167 付近（bin 10 = 430.66Hz, bin 11 = 473.73Hz）
        magnitudes[9] = 0.2;
        magnitudes[10] = 1.0;
        magnitudes[11] = 0.45;

        // Act
        (double freqHz, string noteName) = sut.CalculateDominantFrequency(magnitudes, sampleRate);

        // Assert
        Assert.InRange(freqHz, 430.0, 455.0);
        Assert.True(freqHz > 10 * binWidth, "二次補間により bin 10 より高周波側へ補正されること");
        Assert.Equal("A4", noteName);
    }

    /// <summary>
    /// 代表的な周波数から正しい 12 平均律音階名へ変換され、範囲外は空文字を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(440.0, "A4")]
    [InlineData(261.63, "C4")]
    [InlineData(880.0, "A5")]
    [InlineData(0.0, "")]
    [InlineData(10.0, "")]
    [InlineData(double.NaN, "")]
    public void FrequencyToNoteName_代表周波数および範囲外入力時_期待する音階名を返すこと(double frequencyHz, string expectedNote)
    {
        // Act
        string actual = AudioAnalysisCalculator.FrequencyToNoteName(frequencyHz);

        // Assert
        Assert.Equal(expectedNote, actual);
    }

    /// <summary>
    /// 低・中・高域それぞれにエネルギーを持つ FFT 振幅配列からスペクトル重心および合計 1.0 の 3 帯域比率を算出できることを検証します。
    /// </summary>
    [Fact]
    public void CalculateSpectralFeatures_各帯域にエネルギーがある場合_スペクトル重心と合計1の3帯域比率を算出すること()
    {
        // Arrange
        var sut = new AudioAnalysisCalculator();
        const int sampleRate = 48000;
        const int fftLength = 1024;
        double binWidth = (double)sampleRate / fftLength; // 46.875 Hz
        var magnitudes = new double[fftLength / 2];

        int lowBin = (int)Math.Round(100.0 / binWidth);   // < 250 Hz
        int midBin = (int)Math.Round(1000.0 / binWidth);  // 250 Hz - 2.5 kHz
        int highBin = (int)Math.Round(5000.0 / binWidth); // >= 2.5 kHz

        magnitudes[lowBin] = 1.0;  // energy = 1
        magnitudes[midBin] = 2.0;  // energy = 4
        magnitudes[highBin] = 1.0; // energy = 1 (total = 6)

        // Act
        (double centroidHz, double lowRatio, double midRatio, double highRatio) =
            sut.CalculateSpectralFeatures(magnitudes, sampleRate);

        // Assert
        Assert.Equal(1.0, lowRatio + midRatio + highRatio, precision: 6);
        Assert.Equal(1.0 / 6.0, lowRatio, precision: 6);
        Assert.Equal(4.0 / 6.0, midRatio, precision: 6);
        Assert.Equal(1.0 / 6.0, highRatio, precision: 6);
        Assert.InRange(centroidHz, 1500.0, 2000.0);
    }
}
