using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="SidebarControl"/> の固定展開（IsPinned）およびホバー展開挙動を検証するテストクラス
/// </summary>
public sealed class SidebarControlTests
{
    /// <summary>
    /// IsPinned を True に設定すると幅が 200px に固定され、False に戻すと 50px に戻ることを検証します
    /// </summary>
    [Fact]
    public void SidebarControl_IsPinned切替時_固定時は200pxで解除時は50pxになること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var _ = WpfStaTestHelper.EnsureAppConverterResources();
            var sut = new SidebarControl();
            var rootBorder = Assert.IsType<Border>(sut.FindName("RootBorder"));

            // Assert: 既定値（未固定）
            Assert.False(sut.IsPinned);
            Assert.Equal(SidebarControl.CollapsedWidth, rootBorder.Width);

            // Act & Assert: 固定 ON
            sut.IsPinned = true;
            Assert.Equal(SidebarControl.ExpandedWidth, rootBorder.Width);

            // Act & Assert: 固定 OFF
            sut.IsPinned = false;
            Assert.Equal(SidebarControl.CollapsedWidth, rootBorder.Width);
        });
    }

    /// <summary>
    /// IsPinned が False のときは MouseEnter / MouseLeave で 200px / 50px へ切り替わり、
    /// IsPinned が True のときは MouseLeave が発生しても 200px 固定が維持されることを検証します
    /// </summary>
    [Fact]
    public void SidebarControl_ホバーおよび固定状態_未固定時はホバー連動し固定時はMouseLeaveでも200pxを維持すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var _ = WpfStaTestHelper.EnsureAppConverterResources();
            var sut = new SidebarControl();
            var rootBorder = Assert.IsType<Border>(sut.FindName("RootBorder"));

            // Act 1: 未固定時の MouseEnter -> 200px
            rootBorder.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
            Assert.Equal(SidebarControl.ExpandedWidth, rootBorder.Width);

            // Act 2: 未固定時の MouseLeave -> 50px
            rootBorder.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseLeaveEvent });
            Assert.Equal(SidebarControl.CollapsedWidth, rootBorder.Width);

            // Act 3: 固定 ON -> 200px、そのまま MouseLeave が来ても 200px を維持
            sut.IsPinned = true;
            Assert.Equal(SidebarControl.ExpandedWidth, rootBorder.Width);
            rootBorder.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseLeaveEvent });

            // Assert
            Assert.Equal(SidebarControl.ExpandedWidth, rootBorder.Width);
        });
    }
}
