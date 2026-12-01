using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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

    /// <summary>
    /// TitleBarIconToggleButtonStyle が IsChecked=True 時にアクティブ背景（TitleBarActiveIndicatorBrush）と
    /// アクセント前景（NeonCyanBrush）を Style.Triggers 経由で適用し、ControlTemplate.Triggers での背景上書きを持たないこと、
    /// および操作ボタン 3 スタイルすべてに IsKeyboardFocused トリガーが定義されていることを検証します。
    /// </summary>
    [Fact]
    public void TitleBarResources_トグル選択状態とキーボードフォーカス_アクティブ配色維持とフォーカス枠トリガーが定義されていること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var themeDict = WpfStaTestHelper.CreateThemeDictionary("DarkTheme.xaml");
            var titleBarDict = WpfStaTestHelper.CreateThemeDictionary("TitleBarResources.xaml");
            var expectedActiveBg = Assert.IsType<SolidColorBrush>(themeDict["TitleBarActiveIndicatorBrush"]).Color;
            var expectedAccentFg = Assert.IsType<SolidColorBrush>(themeDict["NeonCyanBrush"]).Color;

            var menuStyle = Assert.IsType<Style>(titleBarDict["TitleBarMenuButtonStyle"]);
            var iconStyle = Assert.IsType<Style>(titleBarDict["TitleBarIconButtonStyle"]);
            var toggleStyle = Assert.IsType<Style>(titleBarDict["TitleBarIconToggleButtonStyle"]);

            var sut = new ToggleButton
            {
                Style = toggleStyle,
                IsChecked = true
            };
            var hostWindow = new Window
            {
                Width = 200,
                Height = 100,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Left = -20000,
                Top = -20000,
                Content = sut
            };
            hostWindow.Resources.MergedDictionaries.Add(themeDict);
            hostWindow.Resources.MergedDictionaries.Add(titleBarDict);

            try
            {
                // Act
                hostWindow.Show();
                hostWindow.UpdateLayout();

                var actualBg = Assert.IsType<SolidColorBrush>(sut.Background).Color;
                var actualFg = Assert.IsType<SolidColorBrush>(sut.Foreground).Color;
                var toggleTemplate = Assert.IsType<ControlTemplate>(
                    toggleStyle.Setters.OfType<Setter>().Single(s => s.Property == Control.TemplateProperty).Value);

                // Assert: 選択中アクティブ背景・前景が適用され、Template.Triggers での背景無条件上書きがないこと
                Assert.Equal(expectedActiveBg, actualBg);
                Assert.Equal(expectedAccentFg, actualFg);
                Assert.Empty(toggleTemplate.Triggers);

                // Assert: IDE 操作ボタン 3 スタイルすべてに IsKeyboardFocused=True の BorderBrush トリガーがあること
                foreach (var style in new[] { menuStyle, iconStyle, toggleStyle })
                {
                    bool hasKeyboardFocusTrigger = style.Triggers
                        .OfType<Trigger>()
                        .Any(t => t.Property == UIElement.IsKeyboardFocusedProperty && Equals(t.Value, true));
                    Assert.True(hasKeyboardFocusTrigger, $"IsKeyboardFocused トリガーが定義されていません: {style.TargetType?.Name}");
                }
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    /// <summary>
    /// 中央 CommandCenterHost 内の検索トリガーボタンに WindowChrome.IsHitTestVisibleInChrome=True が設定され、
    /// 周囲余白のドラッグ領域を保持したままクリックでコマンドが実行されることを検証します
    /// </summary>
    [Fact]
    public void TitleBarView_中央コマンドセンタートリガー_ヒットテスト設定とコマンド実行が仕様通りであること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            int openCount = 0;
            var context = new CommandCenterStubContext(() => openCount++);
            var sut = new TitleBarView
            {
                DataContext = context
            };
            var hostWindow = new Window
            {
                Width = 1000,
                Height = 120,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Left = -20000,
                Top = -20000,
                Content = sut
            };
            hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("DarkTheme.xaml"));

            try
            {
                hostWindow.Show();
                hostWindow.UpdateLayout();

                var commandCenterHost = Assert.IsType<Grid>(sut.FindName("CommandCenterHost"));
                var triggerButton = Assert.IsType<Button>(sut.FindName("CommandCenterTriggerButton"));

                // Act
                Assert.NotNull(triggerButton.Command);
                var invokeProvider = Assert.IsAssignableFrom<System.Windows.Automation.Provider.IInvokeProvider>(
                    new System.Windows.Automation.Peers.ButtonAutomationPeer(triggerButton)
                        .GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke));
                invokeProvider.Invoke();
                var frame = new System.Windows.Threading.DispatcherFrame();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    new System.Action(() => frame.Continue = false));
                System.Windows.Threading.Dispatcher.PushFrame(frame);

                // Assert
                Assert.False(WindowChrome.GetIsHitTestVisibleInChrome(commandCenterHost));
                Assert.True(WindowChrome.GetIsHitTestVisibleInChrome(triggerButton));
                Assert.Equal(1, openCount);
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    /// <summary>
    /// 中央コマンドセンタートリガーのコマンドバインディング検証用スタブコンテキスト
    /// </summary>
    public sealed class CommandCenterStubContext
    {
        /// <summary>
        /// スタブコンテキストを初期化します
        /// </summary>
        /// <param name="onOpen">コマンド実行時コールバック</param>
        public CommandCenterStubContext(System.Action onOpen)
        {
            OpenCommandPaletteCommand = new AudioEffector.Presentation.ViewModels.RelayCommand(_ => onOpen());
        }

        /// <summary>
        /// コマンドパレットを開くコマンド
        /// </summary>
        public System.Windows.Input.ICommand OpenCommandPaletteCommand { get; }
    }
}
