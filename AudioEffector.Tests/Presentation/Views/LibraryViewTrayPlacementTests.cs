using AudioEffector.Presentation.Views;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="LibraryView.ShouldFlipTrayUp"/> の上下スマート反転境界判定ロジックを検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class LibraryViewTrayPlacementTests
{
    /// <summary>
    /// 4 段階のアルバムアートサイズそれぞれについて、下端余白が十分・境界値ちょうど・不足のケースで期待通りの反転判定を返すことを検証します
    /// </summary>
    [Theory]
    // Small (cardHeight = 140)
    [InlineData(0.0, 140.0, 500.0, false)]
    [InlineData(212.0, 140.0, 500.0, false)]
    [InlineData(212.5, 140.0, 500.0, true)]
    [InlineData(350.0, 140.0, 500.0, true)]
    // Medium (cardHeight = 170)
    [InlineData(0.0, 170.0, 500.0, false)]
    [InlineData(182.0, 170.0, 500.0, false)]
    [InlineData(182.5, 170.0, 500.0, true)]
    [InlineData(320.0, 170.0, 500.0, true)]
    // Large (cardHeight = 210)
    [InlineData(0.0, 210.0, 600.0, false)]
    [InlineData(242.0, 210.0, 600.0, false)]
    [InlineData(242.5, 210.0, 600.0, true)]
    [InlineData(380.0, 210.0, 600.0, true)]
    // ExtraLarge (cardHeight = 250)
    [InlineData(0.0, 250.0, 600.0, false)]
    [InlineData(202.0, 250.0, 600.0, false)]
    [InlineData(202.5, 250.0, 600.0, true)]
    [InlineData(340.0, 250.0, 600.0, true)]
    public void ShouldFlipTrayUp_4段階アートサイズと下端余白境界_期待通りの反転判定を返す(
        double cardTop,
        double cardHeight,
        double viewportHeight,
        bool expectedFlipUp)
    {
        // Arrange
        const double trayHeight = LibraryView.SocketTrayHeight;
        const double margin = LibraryView.SocketTrayMargin;

        // Act
        var sut = LibraryView.ShouldFlipTrayUp(cardTop, cardHeight, viewportHeight, trayHeight, margin);

        // Assert
        Assert.Equal(expectedFlipUp, sut);
    }

    /// <summary>
    /// 上下どちらも必要高さを満たさない低いビューポートでは、空き領域が広い方向を選択し、同値時は下向きを維持することを検証します
    /// </summary>
    [Theory]
    [InlineData(100.0, 170.0, 300.0, true)]  // 上 100 > 下 30 -> 上向き
    [InlineData(30.0, 170.0, 300.0, false)]  // 上 30 < 下 100 -> 下向き
    [InlineData(65.0, 170.0, 300.0, false)]  // 上 65 == 下 65 -> 下向き
    public void ShouldFlipTrayUp_上下どちらも余白不足の場合_空きが大きい方向を選択する(
        double cardTop,
        double cardHeight,
        double viewportHeight,
        bool expectedFlipUp)
    {
        // Arrange
        const double trayHeight = LibraryView.SocketTrayHeight;
        const double margin = LibraryView.SocketTrayMargin;

        // Act
        var sut = LibraryView.ShouldFlipTrayUp(cardTop, cardHeight, viewportHeight, trayHeight, margin);

        // Assert
        Assert.Equal(expectedFlipUp, sut);
    }

    /// <summary>
    /// ビューポート高さが 0 以下または座標が NaN / Infinity の異常値の場合は安全に false を返すことを検証します
    /// </summary>
    [Theory]
    [InlineData(100.0, 170.0, 0.0)]
    [InlineData(100.0, 170.0, -50.0)]
    [InlineData(double.NaN, 170.0, 500.0)]
    [InlineData(100.0, double.PositiveInfinity, 500.0)]
    [InlineData(100.0, 170.0, double.NaN)]
    public void ShouldFlipTrayUp_異常な座標またはビューポートサイズの場合_falseを返す(
        double cardTop,
        double cardHeight,
        double viewportHeight)
    {
        // Arrange
        const double trayHeight = LibraryView.SocketTrayHeight;
        const double margin = LibraryView.SocketTrayMargin;

        // Act
        var sut = LibraryView.ShouldFlipTrayUp(cardTop, cardHeight, viewportHeight, trayHeight, margin);

        // Assert
        Assert.False(sut);
    }
}
