using System;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.ValueObjects;

/// <summary>
/// <see cref="EqualizerSettings"/> の純粋計算ロジック（Auto Gain 推奨プリアンプ算出等）を検証する単体テストです
/// </summary>
public sealed class EqualizerSettingsTests
{
    /// <summary>
    /// CalculateAutoGainPreampDb が null・空・負ゲインのみの場合は 0dB を返し、正ブースト時は最大値の負値（下限 -12dB クランプ）を返すことを検証します
    /// </summary>
    [Fact]
    public void CalculateAutoGainPreampDb_入力パターンに応じて適切な推奨プリアンプゲインを算出すること()
    {
        Assert.Equal(0.0f, EqualizerSettings.CalculateAutoGainPreampDb(null));
        Assert.Equal(0.0f, EqualizerSettings.CalculateAutoGainPreampDb(Array.Empty<float>()));
        Assert.Equal(0.0f, EqualizerSettings.CalculateAutoGainPreampDb([-6.0f, -1.5f, 0.0f]));
        Assert.Equal(-5.5f, EqualizerSettings.CalculateAutoGainPreampDb([-3.0f, 5.5f, 2.0f]), precision: 2);
        Assert.Equal(-12.0f, EqualizerSettings.CalculateAutoGainPreampDb([15.0f, 4.0f]), precision: 2);
        Assert.Equal(-4.0f, EqualizerSettings.CalculateAutoGainPreampDb([float.NaN, float.PositiveInfinity, 4.0f]), precision: 2);
    }
}
