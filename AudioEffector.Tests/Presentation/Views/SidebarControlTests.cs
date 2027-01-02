using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
            Assert.Equal(232.0, SidebarControl.ExpandedWidth);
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

    /// <summary>
    /// すべてのナビゲーション RadioButton と設定ボタンに一定の日本語 AutomationProperties.Name および UIA Peer 名が設定され、
    /// 折りたたみ時（PinnedCollapsed）および展開時（PinnedExpanded）のいずれでも取得できることを検証します。
    /// </summary>
    [Theory]
    [InlineData(SidebarDisplayMode.PinnedCollapsed)]
    [InlineData(SidebarDisplayMode.PinnedExpanded)]
    public void SidebarControl_全ナビゲーション項目と設定ボタン_表示モードに関わらずAutomationPropertiesNameとUIA名が露出すること(SidebarDisplayMode displayMode)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var _ = WpfStaTestHelper.EnsureAppConverterResources();
            var sut = new SidebarControl
            {
                DisplayMode = displayMode
            };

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

            var expectedNavNames = new[]
            {
                "すべての曲",
                "アルバム",
                "アーティスト",
                "フォルダ",
                "お気に入り",
                "プレイリスト",
                "最近再生した曲",
                "リスニング統計",
                "イコライザー",
                "機器転送"
            };

            try
            {
                // Act
                hostWindow.Show();
                hostWindow.UpdateLayout();

                var radioButtons = new List<RadioButton>();
                CollectVisualChildren(sut, radioButtons);
                var settingsButton = Assert.IsType<Button>(sut.FindName("SettingsSidebarButton"));

                // Assert: ナビゲーション 10 項目すべての AutomationProperties.Name / Peer 名が一致
                Assert.Equal(expectedNavNames.Length, radioButtons.Count);
                for (int i = 0; i < expectedNavNames.Length; i++)
                {
                    Assert.Equal(expectedNavNames[i], AutomationProperties.GetName(radioButtons[i]));
                    Assert.Equal(expectedNavNames[i], new RadioButtonAutomationPeer(radioButtons[i]).GetName());
                }

                // Assert: 下部設定ボタンの AutomationProperties.Name / Peer 名が一致
                Assert.Equal("設定", AutomationProperties.GetName(settingsButton));
                Assert.Equal("設定", new ButtonAutomationPeer(settingsButton).GetName());
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    /// <summary>
    /// 展開幅 232px の 3 表示モードそれぞれにおいて、プレイリスト子項目アコーディオンの表示・非表示および
    /// 親アクションボタンの AutomationProperties.Name が正しく制御されることを検証します
    /// </summary>
    [Fact]
    public void SidebarControl_プレイリストアコーディオン_3表示モードで子項目表示が正しく制御されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var _ = WpfStaTestHelper.EnsureAppConverterResources();
            var sut = new SidebarControl
            {
                IsPlaylistsExpanded = true
            };
            var rootBorder = Assert.IsType<Border>(sut.FindName("RootBorder"));
            var accordion = Assert.IsType<Grid>(sut.FindName("PlaylistsAccordionContainer"));
            var createButton = Assert.IsType<Button>(sut.FindName("CreatePlaylistSidebarButton"));
            var toggleButton = Assert.IsType<Button>(sut.FindName("TogglePlaylistsExpandButton"));

            // Assert 1: AutoExpand 格納中（50px）は子項目非表示
            Assert.False(sut.IsSidebarExpanded);
            Assert.Equal(Visibility.Collapsed, accordion.Visibility);

            // Act 2: AutoExpand ホバー展開（232px）時は子項目表示
            rootBorder.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
            Assert.True(sut.IsSidebarExpanded);
            Assert.Equal(SidebarControl.ExpandedWidth, rootBorder.Width);
            Assert.Equal(Visibility.Visible, accordion.Visibility);

            // Act 3: AutoExpand ホバー離脱時は子項目即非表示
            rootBorder.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseLeaveEvent });
            Assert.False(sut.IsSidebarExpanded);
            Assert.Equal(Visibility.Collapsed, accordion.Visibility);

            // Act 4: PinnedExpanded（232px 固定）時は IsPlaylistsExpanded に連動
            sut.DisplayMode = SidebarDisplayMode.PinnedExpanded;
            Assert.True(sut.IsSidebarExpanded);
            Assert.Equal(Visibility.Visible, accordion.Visibility);

            sut.IsPlaylistsExpanded = false;
            Assert.Equal(Visibility.Collapsed, accordion.Visibility);

            // Act 5: PinnedCollapsed（50px 固定）時は IsPlaylistsExpanded=true でも非表示
            sut.IsPlaylistsExpanded = true;
            sut.DisplayMode = SidebarDisplayMode.PinnedCollapsed;
            Assert.False(sut.IsSidebarExpanded);
            Assert.Equal(Visibility.Collapsed, accordion.Visibility);

            // Assert: 親アクションボタンの UIA 名
            Assert.Equal("新規プレイリスト作成", AutomationProperties.GetName(createButton));
            Assert.Equal("プレイリスト一覧を開閉", AutomationProperties.GetName(toggleButton));
        });
    }

    private static void CollectVisualChildren<T>(DependencyObject root, List<T> results)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed)
            {
                results.Add(typed);
            }

            CollectVisualChildren(child, results);
        }
    }
}
