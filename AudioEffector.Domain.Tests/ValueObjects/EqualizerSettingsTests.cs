using System;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.ValueObjects;

/// <summary>
/// <see cref="EqualizerSettings"/> の純粋計算ロジック（Auto Gain 推奨プリアンプ算出等）を検証する単体テストです
/// </summary>
[Trait("Category", "Unit")]
public sealed class EqualizerSettingsTests
{
    /// <summary>
    /// CalculateAutoGainPreampDb が null・空・負ゲインのみの場合は 0dB を返し、正ブースト時は最大値の負値（下限 -12dB クランプ）を返すことを検証します
    /// </summary>
    [Fact]
    public void CalculateAutoGainPreampDb_入力パターンに応じて適切な推奨プリアンプゲインを算出すること()
    {
        // Arrange
        float[] negativeOnly = [-6.0f, -1.5f, 0.0f];
        float[] mixedBoost = [-3.0f, 5.5f, 2.0f];
        float[] overLimit = [15.0f, 4.0f];
        float[] withNonFinite = [float.NaN, float.PositiveInfinity, 4.0f];

        // Act
        float nullResult = EqualizerSettings.CalculateAutoGainPreampDb(null);
        float emptyResult = EqualizerSettings.CalculateAutoGainPreampDb(Array.Empty<float>());
        float negativeResult = EqualizerSettings.CalculateAutoGainPreampDb(negativeOnly);
        float mixedResult = EqualizerSettings.CalculateAutoGainPreampDb(mixedBoost);
        float clampedResult = EqualizerSettings.CalculateAutoGainPreampDb(overLimit);
        float nonFiniteIgnoredResult = EqualizerSettings.CalculateAutoGainPreampDb(withNonFinite);

        // Assert
        Assert.Equal(0.0f, nullResult);
        Assert.Equal(0.0f, emptyResult);
        Assert.Equal(0.0f, negativeResult);
        Assert.Equal(-5.5f, mixedResult, precision: 2);
        Assert.Equal(-12.0f, clampedResult, precision: 2);
        Assert.Equal(-4.0f, nonFiniteIgnoredResult, precision: 2);
    }
}
