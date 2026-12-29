using System;
using AudioEffector.Infrastructure.Audio;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// <see cref="VolumeCurve"/> の対数（dB）音量カーブ変換および境界・異常値クランプを検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class VolumeCurveTests
{
    /// <summary>
    /// UI 音量が 0 以下・NaN・負の無限大の場合、厳密に 0.0f（完全無音）が返されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0.0f)]
    [InlineData(-0.0001f)]
    [InlineData(-1.0f)]
    [InlineData(float.NaN)]
    [InlineData(float.NegativeInfinity)]
    public void ToLinearGain_0以下またはNaNおよび負の無限大_厳密に0を返す(float uiVolume)
    {
        // Arrange & Act
        float gain = VolumeCurve.ToLinearGain(uiVolume);

        // Assert
        Assert.Equal(0.0f, gain);
    }

    /// <summary>
    /// UI 音量が 1.0f 以上および正の無限大の場合、厳密に 1.0f（0.0 dB）へ安全クランプされることを検証します。
    /// </summary>
    [Theory]
    [InlineData(1.0f)]
    [InlineData(1.0001f)]
    [InlineData(2.0f)]
    [InlineData(float.PositiveInfinity)]
    public void ToLinearGain_1以上または正の無限大_厳密に1を返す(float uiVolume)
    {
        // Arrange & Act
        float gain = VolumeCurve.ToLinearGain(uiVolume);

        // Assert
        Assert.Equal(1.0f, gain);
    }

    /// <summary>
    /// 代表的な小音量から最大音量の各 UI 音量値に対して、期待される dB 減衰範囲のリニア振幅ゲインが算出されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0.01f, -59.4)]
    [InlineData(0.05f, -57.0)]
    [InlineData(0.10f, -54.0)]
    [InlineData(0.25f, -45.0)]
    [InlineData(0.50f, -30.0)]
    [InlineData(0.75f, -15.0)]
    [InlineData(1.00f, 0.0)]
    public void ToLinearGain_代表的なUI音量値_期待されるdB減衰範囲のゲインを返す(float uiVolume, double expectedDb)
    {
        // Arrange & Act
        float gain = VolumeCurve.ToLinearGain(uiVolume);
        double actualDb = 20.0 * Math.Log10(gain);

        // Assert
        Assert.True(float.IsFinite(gain));
        Assert.InRange(gain, 0.0f, 1.0f);
        Assert.InRange(actualDb, expectedDb - 0.05, expectedDb + 0.05);
        if (uiVolume < 1.0f)
        {
            Assert.True(gain < uiVolume, $"UI 音量 {uiVolume} の対数ゲイン {gain} はリニア値より小さくなる必要があります。");
        }
    }

    /// <summary>
    /// 0% から 100% まで 1% 刻みで UI 音量を増加させたとき、リニア振幅ゲインが厳密に単調増加し [0.0f, 1.0f] に収まることを検証します。
    /// </summary>
    [Fact]
    public void ToLinearGain_0から100パーセントまで1パーセント刻み_厳密に単調増加する()
    {
        // Arrange
        float previous = VolumeCurve.ToLinearGain(0.0f);

        // Assert (0%)
        Assert.Equal(0.0f, previous);

        // Act & Assert (1% 〜 100%)
        for (int percent = 1; percent <= 100; percent++)
        {
            float uiVolume = percent / 100.0f;
            float current = VolumeCurve.ToLinearGain(uiVolume);

            Assert.True(float.IsFinite(current));
            Assert.True(current > previous, $"{percent}% のゲイン {current} が {percent - 1}% のゲイン {previous} より大きくありません。");
            Assert.InRange(current, 0.0f, 1.0f);
            previous = current;
        }

        Assert.Equal(1.0f, previous);
    }

    /// <summary>
    /// ショートカット操作に相当する 5% 刻みの音量変更で、dB 変化量が約 3.0 dB 間隔の均一ステップとなることを検証します。
    /// </summary>
    [Fact]
    public void ToLinearGain_5パーセント刻み操作時_約3dB間隔で均等に変化する()
    {
        // Arrange
        const double expectedStepDb = VolumeCurve.DynamicRangeDb * 0.05;

        // Act & Assert
        for (int percent = 5; percent <= 95; percent += 5)
        {
            double lowerDb = 20.0 * Math.Log10(VolumeCurve.ToLinearGain(percent / 100.0f));
            double upperDb = 20.0 * Math.Log10(VolumeCurve.ToLinearGain((percent + 5) / 100.0f));
            double stepDb = upperDb - lowerDb;

            Assert.InRange(stepDb, expectedStepDb - 0.05, expectedStepDb + 0.05);
        }
    }
}
