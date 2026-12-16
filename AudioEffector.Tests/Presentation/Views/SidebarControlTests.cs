using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="SidebarControl"/> の固定展開（IsPinned）およびホバー展開挙動を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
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

    /// <summary>
    /// DisplayMode が PinnedCollapsed（常時閉）のときは幅が 50px に固定され、MouseEnter が発生しても展開されないこと、
    /// および PinnedExpanded から PinnedCollapsed へ切り替えると 50px へ格納され、常時閉時のみ項目 ToolTip が有効化されることを検証します
    /// </summary>
    [Fact]
    public void SidebarControl_常時閉モード_MouseEnterでも展開されず常時閉時のみToolTipが有効になること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var _ = WpfStaTestHelper.EnsureAppConverterResources();
            var sut = new SidebarControl();
            var rootBorder = Assert.IsType<Border>(sut.FindName("RootBorder"));
            var listeningStatsRadio = Assert.IsType<RadioButton>(sut.FindName("ListeningStatsSidebarRadioButton"));
            var settingsButton = Assert.IsType<Button>(sut.FindName("SettingsSidebarButton"));

            var hostWindow = new Window
            {
                Width = 300,
                Height = 600,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Left = -20000,
                Top = -20000,
                Content = sut
            };

            try
            {
                hostWindow.Show();
                hostWindow.UpdateLayout();

                // Assert: 自動展開時は ToolTip 無効
                Assert.Equal(SidebarDisplayMode.AutoExpand, sut.DisplayMode);
                Assert.False(ToolTipService.GetIsEnabled(listeningStatsRadio));
                Assert.False(ToolTipService.GetIsEnabled(settingsButton));

                // Act 1: 常時展開 -> 常時閉へ切替
                sut.DisplayMode = SidebarDisplayMode.PinnedExpanded;
                Assert.True(sut.IsPinned);

                sut.DisplayMode = SidebarDisplayMode.PinnedCollapsed;
                hostWindow.UpdateLayout();

                // Assert 1: 常時閉時は IsPinned=false、ToolTip が有効化されること
                Assert.False(sut.IsPinned);
                Assert.True(ToolTipService.GetIsEnabled(listeningStatsRadio));
                Assert.True(ToolTipService.GetIsEnabled(settingsButton));
                Assert.Equal("リスニング統計", listeningStatsRadio.ToolTip as string);
                Assert.Equal("設定", settingsButton.ToolTip as string);
            }
            finally
            {
                hostWindow.Close();
            }

            // 未ロード状態（アニメーションなし）で幅固定と MouseEnter 抑止を厳密検証
            var unloadedSut = new SidebarControl();
            var unloadedRootBorder = Assert.IsType<Border>(unloadedSut.FindName("RootBorder"));
            unloadedSut.DisplayMode = SidebarDisplayMode.PinnedExpanded;
            Assert.Equal(SidebarControl.ExpandedWidth, unloadedRootBorder.Width);

            unloadedSut.DisplayMode = SidebarDisplayMode.PinnedCollapsed;
            Assert.Equal(SidebarControl.CollapsedWidth, unloadedRootBorder.Width);

            unloadedRootBorder.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
            Assert.Equal(SidebarControl.CollapsedWidth, unloadedRootBorder.Width);
        });
    }
}
