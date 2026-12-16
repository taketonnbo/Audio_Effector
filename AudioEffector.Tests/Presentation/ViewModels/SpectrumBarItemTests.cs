using AudioEffector.Presentation.ViewModels;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="SpectrumBarItem"/> のプロパティおよびプロパティ変更通知の検証を行うテストクラス。
/// </summary>
[Trait("Category", "Unit")]
public class SpectrumBarItemTests
{
    /// <summary>
    /// Valueプロパティの変更時にPropertyChangedイベントが発火することを検証します。
    /// </summary>
    [Fact]
    public void Value_変更時_PropertyChangedイベントが発火する()
    {
        // Arrange
        var sut = new SpectrumBarItem();
        string? changedProp = null;
        sut.PropertyChanged += (s, e) => changedProp = e.PropertyName;

        // Act
        sut.Value = 42.5;

        // Assert
        Assert.Equal(42.5, sut.Value);
        Assert.Equal(nameof(SpectrumBarItem.Value), changedProp);
    }

    /// <summary>
    /// PeakValueプロパティの変更時にPropertyChangedイベントが発火することを検証します。
    /// </summary>
    [Fact]
    public void PeakValue_変更時_PropertyChangedイベントが発火する()
    {
        // Arrange
        var sut = new SpectrumBarItem();
        string? changedProp = null;
        sut.PropertyChanged += (s, e) => changedProp = e.PropertyName;

        // Act
        sut.PeakValue = 65.0;

        // Assert
        Assert.Equal(65.0, sut.PeakValue);
        Assert.Equal(nameof(SpectrumBarItem.PeakValue), changedProp);
    }

    /// <summary>
    /// PeakHoldCountプロパティに値を代入・取得できることを検証します。
    /// </summary>
    [Fact]
    public void PeakHoldCount_値の設定と取得ができる()
    {
        // Arrange
        var sut = new SpectrumBarItem();

        // Act
        sut.PeakHoldCount = 15;

        // Assert
        Assert.Equal(15, sut.PeakHoldCount);
    }

    /// <summary>
    /// Value から ScaleY への正規化・最小高保証・上限クランプ・境界値（0/負値/NaN）を検証します。
    /// </summary>
    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(-10.0, 0.0)]
    [InlineData(double.NaN, 0.0)]
    [InlineData(1.0, 3.0 / 80.0)]
    [InlineData(3.0, 3.0 / 80.0)]
    [InlineData(40.0, 0.5)]
    [InlineData(80.0, 1.0)]
    [InlineData(120.0, 1.0)]
    public void CalculateScaleY_各種入力値_正規化と境界クランプが正しいこと(double value, double expected)
    {
        // Act
        double actual = SpectrumBarItem.CalculateScaleY(value);

        // Assert
        Assert.Equal(expected, actual, precision: 6);
    }

    /// <summary>
    /// 閾値（0.5）未満の微小変化では PropertyChanged が発火せず、0.0 へのリセット時は確実に通知されることを検証します。
    /// </summary>
    [Fact]
    public void Value_閾値未満の微小変動とゼロリセット_不要通知抑止とゼロ復帰通知が正しく動作すること()
    {
        // Arrange
        var sut = new SpectrumBarItem();
        int eventCount = 0;
        sut.PropertyChanged += (_, _) => eventCount++;

        // Act 1: 閾値以下の微小変化（0.0 -> 0.4）は通知しない
        sut.Value = 0.4;
        Assert.Equal(0, eventCount);
        Assert.Equal(0.0, sut.ScaleY);

        // Act 2: 有意な変化（0.0 -> 40.0）は ScaleY と Value を通知
        sut.Value = 40.0;
        Assert.Equal(2, eventCount);
        Assert.Equal(0.5, sut.ScaleY, precision: 6);

        // Act 3: 閾値以下の微小変化（40.0 -> 40.3）は通知しない
        eventCount = 0;
        sut.Value = 40.3;
        Assert.Equal(0, eventCount);

        // Act 4: ゼロリセット（40.0 -> 0.0）は確実に 0.0 へ復帰通知
        sut.Value = 0.0;
        Assert.Equal(2, eventCount);
        Assert.Equal(0.0, sut.ScaleY);
    }

    /// <summary>
    /// 連続更新時に渡される PropertyChangedEventArgs が静的キャッシュされた同一インスタンスであることを検証します。
    /// </summary>
    [Fact]
    public void PropertyChanged_連続更新時_キャッシュ済み同一EventArgsインスタンスが再利用されること()
    {
        // Arrange
        var sut = new SpectrumBarItem();
        System.ComponentModel.PropertyChangedEventArgs? firstValueArgs = null;
        System.ComponentModel.PropertyChangedEventArgs? secondValueArgs = null;
        System.ComponentModel.PropertyChangedEventArgs? firstScaleArgs = null;
        System.ComponentModel.PropertyChangedEventArgs? secondScaleArgs = null;
        System.ComponentModel.PropertyChangedEventArgs? firstPeakArgs = null;
        System.ComponentModel.PropertyChangedEventArgs? secondPeakArgs = null;

        sut.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SpectrumBarItem.Value))
            {
                if (firstValueArgs == null) firstValueArgs = e;
                else secondValueArgs = e;
            }
            else if (e.PropertyName == nameof(SpectrumBarItem.ScaleY))
            {
                if (firstScaleArgs == null) firstScaleArgs = e;
                else secondScaleArgs = e;
            }
            else if (e.PropertyName == nameof(SpectrumBarItem.PeakValue))
            {
                if (firstPeakArgs == null) firstPeakArgs = e;
                else secondPeakArgs = e;
            }
        };

        // Act
        sut.Value = 20.0;
        sut.Value = 60.0;
        sut.PeakValue = 30.0;
        sut.PeakValue = 70.0;

        // Assert
        Assert.NotNull(firstValueArgs);
        Assert.Same(firstValueArgs, secondValueArgs);
        Assert.NotNull(firstScaleArgs);
        Assert.Same(firstScaleArgs, secondScaleArgs);
        Assert.NotNull(firstPeakArgs);
        Assert.Same(firstPeakArgs, secondPeakArgs);
    }
}
