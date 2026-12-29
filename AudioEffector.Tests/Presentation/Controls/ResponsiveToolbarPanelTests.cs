using System.Windows;
using System.Windows.Controls;
using AudioEffector.Presentation.Controls;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Controls;

/// <summary>
/// <see cref="ResponsiveToolbarPanel"/> の 1 行／2 段自動切替、右寄せ・左寄せ、境界ケースを検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class ResponsiveToolbarPanelTests
{
    /// <summary>
    /// 十分な幅がある場合は 1 行配置になり、先頭要素が左寄せ、2 番目要素が MaxWidth 上限で右寄せされることを検証します。
    /// </summary>
    [Fact]
    public void MeasureArrange_十分な幅がある場合_1行配置で2番目要素が右寄せになること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var primary = new Border { Width = 300, Height = 32 };
            var secondary = new Border { MinWidth = 160, MaxWidth = 280, Height = 28 };
            var sut = new ResponsiveToolbarPanel
            {
                HorizontalSpacing = 12,
                VerticalSpacing = 8
            };
            sut.Children.Add(primary);
            sut.Children.Add(secondary);

            // Act
            sut.Measure(new Size(700, double.PositiveInfinity));
            sut.Arrange(new Rect(0, 0, 700, sut.DesiredSize.Height));
            sut.UpdateLayout();

            var primaryTopLeft = primary.TranslatePoint(new Point(0, 0), sut);
            var secondaryTopLeft = secondary.TranslatePoint(new Point(0, 0), sut);

            // Assert
            Assert.False(sut.IsWrapped);
            Assert.Equal(32, sut.DesiredSize.Height, 1);
            Assert.Equal(0, primaryTopLeft.X, 1);
            Assert.Equal(0, primaryTopLeft.Y, 1);
            Assert.Equal(280, secondary.ActualWidth, 1);
            Assert.Equal(420, secondaryTopLeft.X, 1);
            Assert.Equal(2, secondaryTopLeft.Y, 1);
        });
    }

    /// <summary>
    /// 2 番目要素が MinWidth〜MaxWidth の範囲に収まる中間幅では、1 行のまま残り幅へ縮小して右寄せされることを検証します。
    /// </summary>
    [Fact]
    public void MeasureArrange_中間幅の場合_1行のまま残り幅へ縮小して右寄せされること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var primary = new Border { Width = 300, Height = 32 };
            var secondary = new Border { MinWidth = 160, MaxWidth = 280, Height = 28 };
            var sut = new ResponsiveToolbarPanel
            {
                HorizontalSpacing = 12,
                VerticalSpacing = 8
            };
            sut.Children.Add(primary);
            sut.Children.Add(secondary);

            // Act: 300 + 12 + 200 = 512
            sut.Measure(new Size(512, double.PositiveInfinity));
            sut.Arrange(new Rect(0, 0, 512, sut.DesiredSize.Height));
            sut.UpdateLayout();

            var secondaryTopLeft = secondary.TranslatePoint(new Point(0, 0), sut);

            // Assert
            Assert.False(sut.IsWrapped);
            Assert.Equal(200, secondary.ActualWidth, 1);
            Assert.Equal(312, secondaryTopLeft.X, 1);
        });
    }

    /// <summary>
    /// 1 行に収まらない狭幅の場合は 2 段配置へ自動折り返しされ、下段要素が左寄せかつ MaxWidth 以内で配置されることを検証します。
    /// </summary>
    [Fact]
    public void MeasureArrange_狭幅の場合_2段配置で下段要素が左寄せかつ見切れないこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var primary = new Border { Width = 300, Height = 32 };
            var secondary = new Border { MinWidth = 160, MaxWidth = 280, Height = 28 };
            var sut = new ResponsiveToolbarPanel
            {
                HorizontalSpacing = 12,
                VerticalSpacing = 8
            };
            sut.Children.Add(primary);
            sut.Children.Add(secondary);

            // Act: 300 + 12 + 160 = 472 > 400
            sut.Measure(new Size(400, double.PositiveInfinity));
            sut.Arrange(new Rect(0, 0, 400, sut.DesiredSize.Height));
            sut.UpdateLayout();

            var primaryTopLeft = primary.TranslatePoint(new Point(0, 0), sut);
            var secondaryTopLeft = secondary.TranslatePoint(new Point(0, 0), sut);

            // Assert
            Assert.True(sut.IsWrapped);
            Assert.Equal(68, sut.DesiredSize.Height, 1);
            Assert.Equal(0, primaryTopLeft.X, 1);
            Assert.Equal(0, primaryTopLeft.Y, 1);
            Assert.Equal(0, secondaryTopLeft.X, 1);
            Assert.Equal(40, secondaryTopLeft.Y, 1);
            Assert.Equal(280, secondary.ActualWidth, 1);
        });
    }

    /// <summary>
    /// 2 番目要素が MaxWidth よりさらに狭い極端な幅でも、上段 WrapPanel の折り返し後に下段が利用可能幅に収まることを検証します。
    /// </summary>
    [Fact]
    public void MeasureArrange_極狭幅の場合_上段折り返し後も2段判定が維持され幅内に収まること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var primary = new WrapPanel { Orientation = Orientation.Horizontal };
            primary.Children.Add(new Border { Width = 140, Height = 30 });
            primary.Children.Add(new Border { Width = 140, Height = 30 });
            primary.Children.Add(new Border { Width = 140, Height = 30 });
            var secondary = new Border { MinWidth = 160, MaxWidth = 280, Height = 28 };
            var sut = new ResponsiveToolbarPanel
            {
                HorizontalSpacing = 12,
                VerticalSpacing = 8
            };
            sut.Children.Add(primary);
            sut.Children.Add(secondary);

            // Act
            sut.Measure(new Size(260, double.PositiveInfinity));
            sut.Arrange(new Rect(0, 0, 260, sut.DesiredSize.Height));
            sut.UpdateLayout();

            var secondaryTopLeft = secondary.TranslatePoint(new Point(0, 0), sut);

            // Assert: primary が 3 行 (90px) に折り返しても 2 段配置を維持
            Assert.True(sut.IsWrapped);
            Assert.Equal(90 + 8 + 28, sut.DesiredSize.Height, 1);
            Assert.Equal(0, secondaryTopLeft.X, 1);
            Assert.Equal(98, secondaryTopLeft.Y, 1);
            Assert.Equal(260, secondary.ActualWidth, 1);
        });
    }

    /// <summary>
    /// 広幅 → 狭幅 → 広幅と幅を変更した際、レイアウトが 1 行 ⇔ 2 段 ⇔ 1 行と可逆的に切り替わることを検証します。
    /// </summary>
    [Fact]
    public void MeasureArrange_幅変更往復時_1行と2段が可逆的に切り替わること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var primary = new Border { Width = 300, Height = 32 };
            var secondary = new Border { MinWidth = 160, MaxWidth = 280, Height = 28 };
            var sut = new ResponsiveToolbarPanel
            {
                HorizontalSpacing = 12,
                VerticalSpacing = 8
            };
            sut.Children.Add(primary);
            sut.Children.Add(secondary);

            // Act & Assert 1: 広幅 -> 1 行
            sut.Measure(new Size(700, double.PositiveInfinity));
            sut.Arrange(new Rect(0, 0, 700, sut.DesiredSize.Height));
            Assert.False(sut.IsWrapped);

            // Act & Assert 2: 狭幅 -> 2 段
            sut.Measure(new Size(400, double.PositiveInfinity));
            sut.Arrange(new Rect(0, 0, 400, sut.DesiredSize.Height));
            Assert.True(sut.IsWrapped);

            // Act & Assert 3: 広幅へ戻す -> 1 行
            sut.Measure(new Size(700, double.PositiveInfinity));
            sut.Arrange(new Rect(0, 0, 700, sut.DesiredSize.Height));
            Assert.False(sut.IsWrapped);
            Assert.Equal(420, secondary.TranslatePoint(new Point(0, 0), sut).X, 1);
        });
    }

    /// <summary>
    /// 子要素が 0 件・1 件・Collapsed 要素を含む場合、および負の間隔値でも例外なく配置されることを検証します。
    /// </summary>
    [Fact]
    public void MeasureArrange_子要素0件1件Collapsed負間隔の場合_安全に動作すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var emptySut = new ResponsiveToolbarPanel
            {
                HorizontalSpacing = -10,
                VerticalSpacing = -5
            };

            // Act & Assert 1: 0 件
            emptySut.Measure(new Size(400, 100));
            emptySut.Arrange(new Rect(0, 0, 400, 100));
            Assert.False(emptySut.IsWrapped);
            Assert.Equal(new Size(0, 0), emptySut.DesiredSize);

            // Act & Assert 2: Collapsed + 1 件
            var collapsed = new Border { Width = 300, Height = 30, Visibility = Visibility.Collapsed };
            var single = new Border { Width = 200, Height = 28 };
            emptySut.Children.Add(collapsed);
            emptySut.Children.Add(single);
            emptySut.Measure(new Size(400, 100));
            emptySut.Arrange(new Rect(0, 0, 400, 28));
            Assert.False(emptySut.IsWrapped);
            Assert.Equal(new Size(200, 28), emptySut.DesiredSize);
        });
    }
}
