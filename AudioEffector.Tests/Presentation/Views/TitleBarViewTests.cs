using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shell;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="TitleBarView"/> の 3 ゾーン骨格・ヒットテスト設定・ウィンドウ制御イベント移譲・テーマ切替描画を検証するテストクラス。
/// </summary>
public sealed class TitleBarViewTests
{
    /// <summary>
    /// 初期化時に高さ 36px の 3 ゾーン骨格（左メニューホスト・中央コマンドセンター・右拡張＆ウィンドウ操作ボタン）と
    /// ドラッグ移動を妨げない WindowChrome ヒットテスト設定が構成されていることを検証します。
    /// </summary>
    [Fact]
    public void TitleBarView_初期化時_高さ36pxの3ゾーン骨格とヒットテスト設定が仕様通りであること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange & Act
            var sut = new TitleBarView();
            var rootBorder = Assert.IsType<Border>(sut.FindName("TitleBarRootBorder"));
            var rootGrid = Assert.IsType<Grid>(sut.FindName("TitleBarRootGrid"));
            var appIcon = Assert.IsType<Image>(sut.FindName("AppIconImage"));
            var menuBarHost = Assert.IsType<StackPanel>(sut.FindName("MenuBarHost"));
            var commandCenterHost = Assert.IsType<Grid>(sut.FindName("CommandCenterHost"));
            var defaultTitle = Assert.IsType<TextBlock>(sut.FindName("DefaultTitleTextBlock"));
            var extensionArea = Assert.IsType<StackPanel>(sut.FindName("TitleBarExtensionArea"));
            var minButton = Assert.IsType<Button>(sut.FindName("TitleBarMinimizeButton"));
            var maxButton = Assert.IsType<Button>(sut.FindName("TitleBarMaximizeButton"));
            var closeButton = Assert.IsType<Button>(sut.FindName("TitleBarCloseButton"));

            // Assert
            Assert.Equal(36.0, sut.Height);
            Assert.Equal(36.0, rootBorder.Height);
            Assert.Equal(3, rootGrid.ColumnDefinitions.Count);
            Assert.True(rootGrid.ColumnDefinitions[0].Width.IsAuto);
            Assert.True(rootGrid.ColumnDefinitions[1].Width.IsStar);
            Assert.True(rootGrid.ColumnDefinitions[2].Width.IsAuto);

            Assert.Equal(18.0, appIcon.Width);
            Assert.Equal(18.0, appIcon.Height);
            Assert.False(appIcon.IsHitTestVisible);
            Assert.NotNull(menuBarHost);

            Assert.False(WindowChrome.GetIsHitTestVisibleInChrome(commandCenterHost));
            Assert.Equal("AudioEffector", defaultTitle.Text);
            Assert.False(defaultTitle.IsHitTestVisible);

            Assert.True(WindowChrome.GetIsHitTestVisibleInChrome(extensionArea));
            Assert.True(WindowChrome.GetIsHitTestVisibleInChrome(minButton));
            Assert.True(WindowChrome.GetIsHitTestVisibleInChrome(maxButton));
            Assert.True(WindowChrome.GetIsHitTestVisibleInChrome(closeButton));
            Assert.Equal(46.0, minButton.Width);
            Assert.Equal(36.0, minButton.Height);
            Assert.Equal(46.0, maxButton.Width);
            Assert.Equal(36.0, maxButton.Height);
            Assert.Equal(46.0, closeButton.Width);
            Assert.Equal(36.0, closeButton.Height);
        });
    }

    /// <summary>
    /// 最小化・最大化／元に戻す・閉じるの各ボタンをクリックした際に対応する要求イベントがそれぞれ発火することを検証します。
    /// </summary>
    [Fact]
    public void TitleBarView_ウィンドウ制御ボタンクリック時_対応する要求イベントが発火すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var sut = new TitleBarView();
            int minimizeCount = 0;
            int maximizeRestoreCount = 0;
            int closeCount = 0;
            sut.MinimizeRequested += (_, _) => minimizeCount++;
            sut.MaximizeRestoreRequested += (_, _) => maximizeRestoreCount++;
            sut.CloseRequested += (_, _) => closeCount++;

            var minButton = Assert.IsType<Button>(sut.FindName("TitleBarMinimizeButton"));
            var maxButton = Assert.IsType<Button>(sut.FindName("TitleBarMaximizeButton"));
            var closeButton = Assert.IsType<Button>(sut.FindName("TitleBarCloseButton"));

            // Act
            minButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            maxButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            closeButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            // Assert
            Assert.Equal(1, minimizeCount);
            Assert.Equal(1, maximizeRestoreCount);
            Assert.Equal(1, closeCount);
        });
    }

    /// <summary>
    /// ホスト Window 上で Dark / Light テーマを切り替えても例外およびバインディングエラーが発生せず、
    /// WindowState の通常・最大化遷移に応じて最大化ボタンの ToolTip が「最大化」と「元に戻す」へ切り替わることを検証します。
    /// </summary>
    [Fact]
    public void TitleBarView_テーマ切替およびWindowState変更時_バインディングエラーなくToolTipが連動すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var sut = new TitleBarView();
            var hostWindow = new Window
            {
                Width = 1000,
                Height = 650,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Left = -20000,
                Top = -20000,
                Content = sut
            };
            hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("DarkTheme.xaml"));

            try
            {
                // Act: 通常表示（DarkTheme）
                hostWindow.Show();
                hostWindow.UpdateLayout();
                var maxButton = Assert.IsType<Button>(sut.FindName("TitleBarMaximizeButton"));
                string? normalToolTip = maxButton.ToolTip as string;

                // Act: LightTheme 切替 + Maximized 遷移
                hostWindow.Resources.MergedDictionaries.Clear();
                hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("LightTheme.xaml"));
                hostWindow.WindowState = WindowState.Maximized;
                hostWindow.UpdateLayout();
                string? maximizedToolTip = maxButton.ToolTip as string;

                // Assert
                Assert.Equal("最大化", normalToolTip);
                Assert.Equal("元に戻す", maximizedToolTip);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }
}
