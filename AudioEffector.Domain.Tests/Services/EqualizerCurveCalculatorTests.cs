using System;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Services;
using Xunit;

namespace AudioEffector.Domain.Tests.Services;

/// <summary>
/// <see cref="EqualizerCurveCalculator"/> の対数周波数・dB 座標変換および合成周波数特性応答計算を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class EqualizerCurveCalculatorTests
{
    /// <summary>
    /// 対数周波数と正規化 X 座標の相互変換が端値および中間周波数で正確に往復できることを検証します。
    /// </summary>
    [Fact]
    public void 対数周波数と正規化X座標_往復変換時_元の周波数へ正確に復元されること()
    {
        // Arrange
        double[] testFrequencies = [20.0, 31.25, 250.0, 1000.0, 4000.0, 20000.0];

        // Act & Assert
        Assert.Equal(0.0, EqualizerCurveCalculator.FrequencyToNormalizedX(20.0), 6);
        Assert.Equal(1.0, EqualizerCurveCalculator.FrequencyToNormalizedX(20000.0), 6);
        Assert.Equal(0.0, EqualizerCurveCalculator.FrequencyToNormalizedX(double.NaN), 6);

        foreach (double freq in testFrequencies)
        {
            double nx = EqualizerCurveCalculator.FrequencyToNormalizedX(freq);
            double restored = EqualizerCurveCalculator.NormalizedXToFrequency(nx);
            Assert.InRange(restored, freq * 0.999, freq * 1.001);
        }
    }

    /// <summary>
    /// ゲイン dB と正規化 Y 座標の相互変換が範囲クランプおよび 0.1dB 丸めを含めて正しく動作することを検証します。
    /// </summary>
    [Fact]
    public void ゲインdBと正規化Y座標_変換およびクランプ時_仕様どおりの値を返すこと()
    {
        // Arrange & Act
        double yZero = EqualizerCurveCalculator.GainDbToNormalizedY(0.0);
        double yTop = EqualizerCurveCalculator.GainDbToNormalizedY(12.0);
        double yBottom = EqualizerCurveCalculator.GainDbToNormalizedY(-12.0);
        float gainAtTop = EqualizerCurveCalculator.NormalizedYToBandGainDb(0.0);
        float gainAtBottom = EqualizerCurveCalculator.NormalizedYToBandGainDb(1.0);
        float gainAtCenter = EqualizerCurveCalculator.NormalizedYToBandGainDb(0.5);

        // Assert
        Assert.Equal(0.5, yZero, 6);
        Assert.Equal(0.0, yTop, 6);
        Assert.Equal(1.0, yBottom, 6);
        Assert.Equal(10.0f, gainAtTop, 3);
        Assert.Equal(-10.0f, gainAtBottom, 3);
        Assert.Equal(0.0f, gainAtCenter, 3);
    }

    /// <summary>
    /// 10 バンド合成周波数特性応答が全フラット時は 0dB、特定バンドブースト時は中心周波数で期待ゲインとなることを検証します。
    /// </summary>
    [Fact]
    public void EvaluateCompositeResponseDb_フラットおよび1kHzブースト時_期待される合成dB応答を返すこと()
    {
        // Arrange
        float[] freqs = EqualizerPreset.STANDARD_10_BAND_FREQUENCIES;
        float[] flatGains = new float[10];
        float[] boostedGains = [0f, 0f, 0f, 0f, 0f, 6.0f, 0f, 0f, 0f, 0f];

        // Act
        double flatAt1k = EqualizerCurveCalculator.EvaluateCompositeResponseDb(1000.0, freqs, flatGains);
        double boostAt1k = EqualizerCurveCalculator.EvaluateCompositeResponseDb(1000.0, freqs, boostedGains);
        double boostAt31 = EqualizerCurveCalculator.EvaluateCompositeResponseDb(31.25, freqs, boostedGains);

        // Assert
        Assert.Equal(0.0, flatAt1k, 4);
        Assert.InRange(boostAt1k, 5.7, 6.3);
        Assert.InRange(Math.Abs(boostAt31), 0.0, 0.3);
    }
}
