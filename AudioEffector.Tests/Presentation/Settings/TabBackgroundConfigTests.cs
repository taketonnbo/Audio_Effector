using AudioEffector.Presentation.Settings;
using Xunit;

namespace AudioEffector.Tests.Presentation.Settings;

/// <summary>
/// <see cref="TabBackgroundConfig"/> の既定値・範囲クランプ・不正値フォールバック・複製・等価比較を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class TabBackgroundConfigTests
{
    /// <summary>
    /// 既定コンストラクタで各プロパティが仕様通りの既定値で初期化されることを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_既定初期化時_既定値が正しく設定されること()
    {
        // Arrange & Act
        var sut = new TabBackgroundConfig();

        // Assert
        Assert.Equal(TabBackgroundType.Default, sut.BackgroundType);
        Assert.Null(sut.ImagePath);
        Assert.Equal(TabBackgroundConfig.DefaultOpacity, sut.Opacity);
        Assert.Equal(TabBackgroundConfig.DefaultBlurRadius, sut.BlurRadius);
    }

    /// <summary>
    /// Opacity に範囲外または非数値を設定した場合、0.0〜1.0 または既定値へ安全にクランプされることを検証します。
    /// </summary>
    [Theory]
    [InlineData(-0.5, 0.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(0.6, 0.6)]
    [InlineData(1.0, 1.0)]
    [InlineData(2.5, 1.0)]
    [InlineData(double.NaN, TabBackgroundConfig.DefaultOpacity)]
    [InlineData(double.PositiveInfinity, TabBackgroundConfig.DefaultOpacity)]
    [InlineData(double.NegativeInfinity, TabBackgroundConfig.DefaultOpacity)]
    public void Opacity_境界値および異常値設定時_安全値へクランプされること(double input, double expected)
    {
        // Arrange
        var sut = new TabBackgroundConfig();

        // Act
        sut.Opacity = input;

        // Assert
        Assert.Equal(expected, sut.Opacity);
    }

    /// <summary>
    /// BlurRadius に範囲外または非数値を設定した場合、0.0〜50.0 または既定値へ安全にクランプされることを検証します。
    /// </summary>
    [Theory]
    [InlineData(-10.0, 0.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(18.5, 18.5)]
    [InlineData(50.0, 50.0)]
    [InlineData(120.0, 50.0)]
    [InlineData(double.NaN, TabBackgroundConfig.DefaultBlurRadius)]
    [InlineData(double.PositiveInfinity, TabBackgroundConfig.DefaultBlurRadius)]
    [InlineData(double.NegativeInfinity, TabBackgroundConfig.DefaultBlurRadius)]
    public void BlurRadius_境界値および異常値設定時_安全値へクランプされること(double input, double expected)
    {
        // Arrange
        var sut = new TabBackgroundConfig();

        // Act
        sut.BlurRadius = input;

        // Assert
        Assert.Equal(expected, sut.BlurRadius);
    }

    /// <summary>
    /// BackgroundType に未定義の列挙値が設定された場合、Default へ安全にフォールバックされることを検証します。
    /// </summary>
    [Fact]
    public void BackgroundType_未定義列挙値設定時_Defaultへフォールバックすること()
    {
        // Arrange
        var sut = new TabBackgroundConfig();

        // Act
        sut.BackgroundType = (TabBackgroundType)999;

        // Assert
        Assert.Equal(TabBackgroundType.Default, sut.BackgroundType);
    }

    /// <summary>
    /// ImagePath に空白のみまたは前後空白付き文字列を設定した場合、null またはトリム済み文字列へ正規化されることを検証します。
    /// </summary>
    [Fact]
    public void ImagePath_空白文字および前後空白設定時_正規化されること()
    {
        // Arrange
        var sut = new TabBackgroundConfig();

        // Act & Assert
        sut.ImagePath = "   ";
        Assert.Null(sut.ImagePath);

        sut.ImagePath = @"  C:\Images\bg.png  ";
        Assert.Equal(@"C:\Images\bg.png", sut.ImagePath);
    }

    /// <summary>
    /// Clone が全プロパティを複製した独立インスタンスを返し、ContentEquals で同値判定できることを検証します。
    /// </summary>
    [Fact]
    public void Clone_複製時_元インスタンスと独立した同値コピーを返すこと()
    {
        // Arrange
        var sut = new TabBackgroundConfig
        {
            BackgroundType = TabBackgroundType.CustomImage,
            ImagePath = @"C:\Wallpapers\studio.png",
            Opacity = 0.72,
            BlurRadius = 20.0
        };

        // Act
        TabBackgroundConfig clone = sut.Clone();
        bool equalsBeforeModify = sut.ContentEquals(clone);
        clone.Opacity = 0.25;
        bool equalsAfterModify = sut.ContentEquals(clone);

        // Assert
        Assert.NotSame(sut, clone);
        Assert.True(equalsBeforeModify);
        Assert.False(equalsAfterModify);
        Assert.Equal(0.72, sut.Opacity);
        Assert.False(sut.ContentEquals(null));
    }
}
