using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="TitleBarView"/> の 3 ゾーン骨格・ヒットテスト設定・ウィンドウ制御イベント移譲・テーマ切替描画を検証するテストクラス。
/// </summary>
[Trait("Category", "Integration")]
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
    /// および IDE 操作ボタンスタイルすべてに IsKeyboardFocused トリガーが定義されていることを検証します。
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

            var iconStyle = Assert.IsType<Style>(titleBarDict["TitleBarIconButtonStyle"]);
            var toggleStyle = Assert.IsType<Style>(titleBarDict["TitleBarIconToggleButtonStyle"]);
            var statusChipStyle = Assert.IsType<Style>(titleBarDict["TitleBarStatusChipToggleButtonStyle"]);
            var commandCenterStyle = Assert.IsType<Style>(titleBarDict["TitleBarCommandCenterTriggerStyle"]);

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

                // Assert: IDE 操作ボタンスタイルすべてに IsKeyboardFocused=True の BorderBrush トリガーがあること
                foreach (var style in new[] { iconStyle, toggleStyle, statusChipStyle, commandCenterStyle })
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
    /// TitleBarView の右ゾーン拡張エリア（クイックレイアウトトグル 4 種および EQ 状態チップ）が、
    /// Dark / Light 両テーマでバインディングエラー 0 件で描画され、1 クリックごとに ViewModel 状態・IsChecked・ToolTip・チップ表記が
    /// 二重トグルせず正しく同期することを検証します
    /// </summary>
    [Fact]
    public void TitleBarView_クイックレイアウトトグルおよびEQチップ_クリックで状態反転し両テーマでバインディングエラー0件であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = new FakeTitleBarDataContext();
            var sut = new TitleBarView { DataContext = vm };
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

                var eqChip = Assert.IsType<ToggleButton>(sut.FindName("EqualizerStatusChipButton"));
                var eqChipText = Assert.IsType<TextBlock>(sut.FindName("EqualizerStatusChipTextBlock"));
                var sidebarPinBtn = Assert.IsType<ToggleButton>(sut.FindName("SidebarPinToggleButton"));
                var spectrumBtn = Assert.IsType<ToggleButton>(sut.FindName("SpectrumToggleButton"));
                var rightPanelBtn = Assert.IsType<ToggleButton>(sut.FindName("RightPanelToggleButton"));
                var playQueueBtn = Assert.IsType<ToggleButton>(sut.FindName("PlayQueueToggleButton"));

                // Assert: 初期状態
                Assert.True(eqChip.IsChecked);
                Assert.True(eqChip.IsEnabled);
                Assert.Equal("EQ ON", eqChipText.Text);
                Assert.Contains("Flat", eqChip.ToolTip as string ?? string.Empty, StringComparison.Ordinal);
                Assert.False(sidebarPinBtn.IsChecked);
                Assert.True(spectrumBtn.IsChecked);
                Assert.False(rightPanelBtn.IsChecked);
                Assert.False(playQueueBtn.IsChecked);

                // Act 1: 各トグルを 1 回ずつクリック（UI Automation Invoke で実クリック相当を発火）
                InvokeToggleButton(eqChip);
                InvokeToggleButton(sidebarPinBtn);
                InvokeToggleButton(spectrumBtn);
                InvokeToggleButton(rightPanelBtn);
                InvokeToggleButton(playQueueBtn);
                hostWindow.UpdateLayout();

                // Assert 1: すべて 1 回だけ反転（二重トグルしていないこと）
                Assert.False(vm.Equalizer!.IsEqualizerEnabled);
                Assert.False(eqChip.IsChecked);
                Assert.Equal("EQ OFF", eqChipText.Text);

                Assert.True(vm.IsSidebarPinned);
                Assert.Equal(SidebarDisplayMode.PinnedExpanded, vm.SidebarMode);
                Assert.True(sidebarPinBtn.IsChecked);
                Assert.Equal("左サイドバー: 常時展開（クリックで常時閉）", sidebarPinBtn.ToolTip as string);

                // Act 1.5: サイドバー固定トグルをもう 1 回クリック -> 常時閉、さらにもう 1 回 -> 自動展開
                InvokeToggleButton(sidebarPinBtn);
                hostWindow.UpdateLayout();
                Assert.Equal(SidebarDisplayMode.PinnedCollapsed, vm.SidebarMode);
                Assert.True(vm.IsSidebarCollapsedPinned);
                Assert.True(sidebarPinBtn.IsChecked);
                Assert.Equal("左サイドバー: 常時閉（クリックで自動展開）", sidebarPinBtn.ToolTip as string);

                InvokeToggleButton(sidebarPinBtn);
                hostWindow.UpdateLayout();
                Assert.Equal(SidebarDisplayMode.AutoExpand, vm.SidebarMode);
                Assert.False(sidebarPinBtn.IsChecked);
                Assert.Equal("左サイドバー: 自動展開（クリックで常時展開）", sidebarPinBtn.ToolTip as string);

                Assert.False(vm.SpectrumAnalyzer!.IsSpectrumVisible);
                Assert.False(spectrumBtn.IsChecked);
                Assert.Equal("スペクトラムアナライザを表示", spectrumBtn.ToolTip as string);

                Assert.True(vm.IsRightPanelOpen);
                Assert.True(rightPanelBtn.IsChecked);
                Assert.Equal("右側情報パネルを閉じる", rightPanelBtn.ToolTip as string);

                Assert.True(vm.IsPlayQueuePanelOpen);
                Assert.True(playQueueBtn.IsChecked);
                Assert.Equal("再生キューを閉じる", playQueueBtn.ToolTip as string);

                // Act 2: Light テーマへ切替＋Equalizer を null にしたとき非活性になること
                hostWindow.Resources.MergedDictionaries.Clear();
                hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("LightTheme.xaml"));
                vm.Equalizer = null;
                hostWindow.UpdateLayout();

                // Assert 2
                Assert.False(eqChip.IsEnabled);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    /// <summary>
    /// TitleBarStatusChipToggleButtonStyle が IsChecked=True 時にアクティブ背景・アクセント前景を適用し、
    /// IsKeyboardFocused トリガーを持つことを検証します
    /// </summary>
    [Fact]
    public void TitleBarResources_状態チップスタイル_アクティブ配色とフォーカス枠トリガーが定義されていること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var themeDict = WpfStaTestHelper.CreateThemeDictionary("LightTheme.xaml");
            var titleBarDict = WpfStaTestHelper.CreateThemeDictionary("TitleBarResources.xaml");
            var expectedActiveBg = Assert.IsType<SolidColorBrush>(themeDict["TitleBarActiveIndicatorBrush"]).Color;
            var expectedAccentFg = Assert.IsType<SolidColorBrush>(themeDict["NeonCyanBrush"]).Color;
            var chipStyle = Assert.IsType<Style>(titleBarDict["TitleBarStatusChipToggleButtonStyle"]);

            var sut = new ToggleButton
            {
                Style = chipStyle,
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
                bool hasKeyboardFocusTrigger = chipStyle.Triggers
                    .OfType<Trigger>()
                    .Any(t => t.Property == UIElement.IsKeyboardFocusedProperty && Equals(t.Value, true));

                // Assert
                Assert.Equal(expectedActiveBg, actualBg);
                Assert.Equal(expectedAccentFg, actualFg);
                Assert.True(hasKeyboardFocusTrigger);
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    /// <summary>
    /// 上部メニューバーに 5 つのトップレベルメニュー（ファイル・再生・表示・ウィンドウ・ツール）が構成され、
    /// 各チェック状態の即時同期・常に手前に表示ピンインジケータ切替・EQ プリセット動的バインドが
    /// Dark / Light 両テーマでバインディングエラー 0 件で動作することを検証します
    /// </summary>
    [Fact]
    public void TitleBarView_上部メニューバー_5トップレベルメニューとチェック同期およびピン状態表示が両テーマで正常動作すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = new FakeTitleBarDataContext();
            var sut = new TitleBarView { DataContext = vm };
            var hostWindow = new Window
            {
                Width = 1100,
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

                var menu = Assert.IsType<Menu>(sut.FindName("HeaderMenuBar"));
                var fileMenu = Assert.IsType<MenuItem>(sut.FindName("FileMenuItem"));
                var editMenu = Assert.IsType<MenuItem>(sut.FindName("EditMenuItem"));
                var editUndoItem = Assert.IsType<MenuItem>(sut.FindName("EditUndoMenuItem"));
                var editRedoItem = Assert.IsType<MenuItem>(sut.FindName("EditRedoMenuItem"));
                var playbackMenu = Assert.IsType<MenuItem>(sut.FindName("PlaybackMenuItem"));
                var viewMenu = Assert.IsType<MenuItem>(sut.FindName("ViewMenuItem"));
                var windowMenu = Assert.IsType<MenuItem>(sut.FindName("WindowMenuItem"));
                var toolsMenu = Assert.IsType<MenuItem>(sut.FindName("ToolsMenuItem"));
                var helpMenu = Assert.IsType<MenuItem>(sut.FindName("HelpMenuItem"));
                var helpShortcutItem = Assert.IsType<MenuItem>(sut.FindName("HelpShortcutListMenuItem"));
                var helpAboutItem = Assert.IsType<MenuItem>(sut.FindName("HelpAboutMenuItem"));
                var pinIndicator = Assert.IsType<Button>(sut.FindName("AlwaysOnTopPinIndicator"));

                var viewSidebarItem = Assert.IsType<MenuItem>(sut.FindName("ViewSidebarPinMenuItem"));
                var viewSidebarAutoItem = Assert.IsType<MenuItem>(sut.FindName("ViewSidebarModeAutoMenuItem"));
                var viewSidebarExpandedItem = Assert.IsType<MenuItem>(sut.FindName("ViewSidebarModeExpandedMenuItem"));
                var viewSidebarCollapsedItem = Assert.IsType<MenuItem>(sut.FindName("ViewSidebarModeCollapsedMenuItem"));
                var viewRightPanelItem = Assert.IsType<MenuItem>(sut.FindName("ViewRightPanelMenuItem"));
                var viewPlayQueueItem = Assert.IsType<MenuItem>(sut.FindName("ViewPlayQueueMenuItem"));
                var viewSpectrumItem = Assert.IsType<MenuItem>(sut.FindName("ViewSpectrumMenuItem"));
                var viewBreadcrumbItem = Assert.IsType<MenuItem>(sut.FindName("ViewBreadcrumbMenuItem"));
                var viewThemeItem = Assert.IsType<MenuItem>(sut.FindName("ViewToggleThemeMenuItem"));
                var windowAlwaysOnTopItem = Assert.IsType<MenuItem>(sut.FindName("WindowAlwaysOnTopMenuItem"));
                var eqPresetsItem = Assert.IsType<MenuItem>(sut.FindName("PlaybackEqPresetsMenuItem"));

                // Assert: 7 メニュー構成（編集メニュー含む）と WindowChrome ヒットテスト
                Assert.Equal(7, menu.Items.Count);
                Assert.True(WindowChrome.GetIsHitTestVisibleInChrome(menu));
                Assert.NotNull(fileMenu);
                Assert.NotNull(editMenu);
                editMenu.IsSubmenuOpen = true;
                hostWindow.UpdateLayout();
                Assert.Same(vm.UndoCommand, editUndoItem.Command);
                Assert.Same(vm.RedoCommand, editRedoItem.Command);
                Assert.False(editUndoItem.IsEnabled);
                Assert.False(editRedoItem.IsEnabled);
                editMenu.IsSubmenuOpen = false;
                Assert.NotNull(playbackMenu);
                Assert.NotNull(viewMenu);
                Assert.NotNull(windowMenu);
                Assert.NotNull(toolsMenu);
                Assert.NotNull(helpMenu);
                Assert.Same(vm.ShowShortcutListCommand, helpShortcutItem.Command);
                Assert.Same(vm.ShowAboutDialogCommand, helpAboutItem.Command);
                Assert.Equal(2, eqPresetsItem.Items.Count);

                // Assert: 初期チェック状態とピンインジケータ非表示
                Assert.Equal(3, viewSidebarItem.Items.Count);
                Assert.True(viewSidebarAutoItem.IsChecked);
                Assert.False(viewSidebarExpandedItem.IsChecked);
                Assert.False(viewSidebarCollapsedItem.IsChecked);
                Assert.False(viewRightPanelItem.IsChecked);
                Assert.False(viewPlayQueueItem.IsChecked);
                Assert.True(viewSpectrumItem.IsChecked);
                Assert.True(viewBreadcrumbItem.IsChecked);
                Assert.True(viewThemeItem.IsChecked);
                Assert.False(windowAlwaysOnTopItem.IsChecked);
                Assert.Equal(Visibility.Collapsed, pinIndicator.Visibility);

                // Act: ドロップダウンを開いてメニュー項目クリックで状態トグル
                viewMenu.IsSubmenuOpen = true;
                viewSidebarItem.IsSubmenuOpen = true;
                hostWindow.UpdateLayout();
                InvokeMenuItem(viewSidebarExpandedItem);
                viewSidebarItem.IsSubmenuOpen = false;
                InvokeMenuItem(viewRightPanelItem);
                InvokeMenuItem(viewPlayQueueItem);
                InvokeMenuItem(viewSpectrumItem);
                InvokeMenuItem(viewBreadcrumbItem);
                InvokeMenuItem(viewThemeItem);
                viewMenu.IsSubmenuOpen = false;

                windowMenu.IsSubmenuOpen = true;
                hostWindow.UpdateLayout();
                InvokeMenuItem(windowAlwaysOnTopItem);
                windowMenu.IsSubmenuOpen = false;
                hostWindow.UpdateLayout();

                // Assert: 二重トグルなく 1 回反転し、ピンインジケータが表示されること
                Assert.True(vm.IsSidebarPinned);
                Assert.Equal(SidebarDisplayMode.PinnedExpanded, vm.SidebarMode);
                Assert.False(viewSidebarAutoItem.IsChecked);
                Assert.True(viewSidebarExpandedItem.IsChecked);
                Assert.False(viewSidebarCollapsedItem.IsChecked);

                // Act: 表示サブメニューから「常時閉」を選択
                viewMenu.IsSubmenuOpen = true;
                viewSidebarItem.IsSubmenuOpen = true;
                hostWindow.UpdateLayout();
                InvokeMenuItem(viewSidebarCollapsedItem);
                viewSidebarItem.IsSubmenuOpen = false;
                viewMenu.IsSubmenuOpen = false;
                hostWindow.UpdateLayout();

                Assert.Equal(SidebarDisplayMode.PinnedCollapsed, vm.SidebarMode);
                Assert.False(viewSidebarAutoItem.IsChecked);
                Assert.False(viewSidebarExpandedItem.IsChecked);
                Assert.True(viewSidebarCollapsedItem.IsChecked);
                Assert.True(vm.IsRightPanelOpen);
                Assert.True(viewRightPanelItem.IsChecked);
                Assert.True(vm.IsPlayQueuePanelOpen);
                Assert.True(viewPlayQueueItem.IsChecked);
                Assert.False(vm.SpectrumAnalyzer!.IsSpectrumVisible);
                Assert.False(viewSpectrumItem.IsChecked);
                Assert.False(vm.IsBreadcrumbVisible);
                Assert.False(viewBreadcrumbItem.IsChecked);
                Assert.False(vm.IsDarkTheme);
                Assert.False(viewThemeItem.IsChecked);
                Assert.True(vm.IsAlwaysOnTop);
                Assert.True(windowAlwaysOnTopItem.IsChecked);
                Assert.Equal(Visibility.Visible, pinIndicator.Visibility);

                // Act: Light テーマへ切替
                hostWindow.Resources.MergedDictionaries.Clear();
                hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("LightTheme.xaml"));
                hostWindow.UpdateLayout();

                // Assert: 両テーマでバインディングエラー 0 件
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    /// <summary>
    /// TitleBarResources のメニュー用テンプレート（トップレベル・サブメニュー項目・サブメニューヘッダー）すべてに
    /// IsKeyboardFocused トリガーが定義され、サブメニュー項目に IsChecked トリガーが定義されていることを検証します
    /// </summary>
    [Fact]
    public void TitleBarResources_メニュースタイル_キーボードフォーカス枠とチェックマークトリガーが定義されていること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var titleBarDict = WpfStaTestHelper.CreateThemeDictionary("TitleBarResources.xaml");
            var topTemplate = Assert.IsType<ControlTemplate>(titleBarDict["TitleBarTopLevelHeaderTemplate"]);
            var subItemTemplate = Assert.IsType<ControlTemplate>(titleBarDict["TitleBarSubmenuItemTemplate"]);
            var subHeaderTemplate = Assert.IsType<ControlTemplate>(titleBarDict["TitleBarSubmenuHeaderTemplate"]);

            // Act & Assert
            foreach (var template in new[] { topTemplate, subItemTemplate, subHeaderTemplate })
            {
                bool hasFocusTrigger = template.Triggers
                    .OfType<Trigger>()
                    .Any(t => t.Property == UIElement.IsKeyboardFocusedProperty && Equals(t.Value, true));
                Assert.True(hasFocusTrigger, "メニューテンプレートに IsKeyboardFocused トリガーが定義されていません");
            }

            bool hasCheckTrigger = subItemTemplate.Triggers
                .OfType<Trigger>()
                .Any(t => t.Property == MenuItem.IsCheckedProperty && Equals(t.Value, true));
            Assert.True(hasCheckTrigger);
        });
    }

    /// <summary>
    /// ウィンドウメニューのフォーカスモード（Zen Mode）およびレイアウトプリセット 3 種（鑑賞／歌詞・タグ編集／初期状態）が
    /// クリックで正しくコマンド実行・チェック状態連動し、Dark / Light 両テーマでバインディングエラー 0 件であることを検証します
    /// </summary>
    [Fact]
    public void TitleBarView_ウィンドウメニューのZenModeとレイアウトプリセット_クリックで連動し両テーマでエラー0件であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = new FakeTitleBarDataContext();
            var sut = new TitleBarView { DataContext = vm };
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

                var zenItem = Assert.IsType<MenuItem>(sut.FindName("WindowZenModeMenuItem"));
                var presetsSubmenu = Assert.IsType<MenuItem>(sut.FindName("WindowLayoutPresetsMenuItem"));
                var listeningItem = Assert.IsType<MenuItem>(sut.FindName("WindowPresetListeningMenuItem"));
                var editingItem = Assert.IsType<MenuItem>(sut.FindName("WindowPresetEditingMenuItem"));
                var defaultItem = Assert.IsType<MenuItem>(sut.FindName("WindowPresetDefaultMenuItem"));

                Assert.NotNull(presetsSubmenu);
                Assert.False(zenItem.IsChecked);

                // Act 1: Zen Mode 切替
                InvokeMenuItem(zenItem);
                hostWindow.UpdateLayout();

                // Assert 1
                Assert.True(vm.IsZenMode);
                Assert.True(zenItem.IsChecked);

                // Act 2: 各レイアウトプリセットをクリック実行
                InvokeMenuItem(listeningItem);
                Assert.Equal(WorkspaceLayoutPreset.Listening, vm.LastAppliedPreset);

                InvokeMenuItem(editingItem);
                Assert.Equal(WorkspaceLayoutPreset.Editing, vm.LastAppliedPreset);

                InvokeMenuItem(defaultItem);
                Assert.Equal(WorkspaceLayoutPreset.Default, vm.LastAppliedPreset);

                // Act 3: Light テーマへ切替
                hostWindow.Resources.MergedDictionaries.Clear();
                hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("LightTheme.xaml"));
                hostWindow.UpdateLayout();

                // Assert 3
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    /// <summary>
    /// 画面リフレッシュの 2 導線（表示メニュー ViewRefreshMenuItem およびタイトルバー拡張エリア RefreshWorkspaceButton）の
    /// コマンドバインディング・InputGestureText・ToolTip・AutomationProperties.Name・実行中非活性連動が
    /// Dark / Light 両テーマでバインディングエラー 0 件で動作することを検証します
    /// </summary>
    [Fact]
    public void TitleBarView_画面リフレッシュ導線_メニュー項目とタイトルバーボタンのバインディング属性および活性連動が仕様通りであること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = new FakeTitleBarDataContext();
            var sut = new TitleBarView { DataContext = vm };
            var hostWindow = new Window
            {
                Width = 1100,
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

                var viewMenu = Assert.IsType<MenuItem>(sut.FindName("ViewMenuItem"));
                var refreshMenuItem = Assert.IsType<MenuItem>(sut.FindName("ViewRefreshMenuItem"));
                var refreshButton = Assert.IsType<Button>(sut.FindName("RefreshWorkspaceButton"));

                viewMenu.IsSubmenuOpen = true;
                hostWindow.UpdateLayout();

                // Assert: 初期プロパティ・アクセシビリティ・WindowChrome ヒットテスト
                Assert.Equal("表示を最新の状態に更新", refreshMenuItem.Header);
                Assert.Equal("F5", refreshMenuItem.InputGestureText);
                Assert.Same(vm.RefreshWorkspaceCommand, refreshMenuItem.Command);
                Assert.True(refreshMenuItem.IsEnabled);

                Assert.Same(vm.RefreshWorkspaceCommand, refreshButton.Command);
                Assert.Equal("画面を最新の状態に更新 (F5)", refreshButton.ToolTip as string);
                Assert.Equal(
                    "画面を最新の状態に更新",
                    System.Windows.Automation.AutomationProperties.GetName(refreshButton));
                Assert.True(WindowChrome.GetIsHitTestVisibleInChrome(refreshButton));
                Assert.True(refreshButton.IsEnabled);

                // Act 1: タイトルバーボタンおよびメニュー項目から実行
                WpfStaTestHelper.InvokeControlCommandAndFlush(refreshButton);
                WpfStaTestHelper.InvokeMenuItemCommandAndFlush(refreshMenuItem);

                // Assert 1
                Assert.Equal(2, vm.RefreshExecutionCount);

                // Act 2: リフレッシュ実行中（IsRefreshing=true）に遷移した際、追加ユーザー入力なしで即座に非活性になること
                vm.IsRefreshing = true;
                hostWindow.UpdateLayout();

                // Assert 2
                Assert.False(refreshButton.IsEnabled);
                Assert.False(refreshMenuItem.IsEnabled);

                // Act 3: 完了（IsRefreshing=false）＋ Light テーマ切替で活性復帰・エラー 0 件であること
                vm.IsRefreshing = false;
                hostWindow.Resources.MergedDictionaries.Clear();
                hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("LightTheme.xaml"));
                hostWindow.UpdateLayout();

                // Assert 3
                Assert.True(refreshButton.IsEnabled);
                Assert.True(refreshMenuItem.IsEnabled);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    /// <summary>
    /// ツールメニューの「機器転送画面へ移動」（ToolsDeviceSyncMenuItem）が機器接続状態（IsDeviceConnected）に応じて
    /// 非活性（薄文字・Opacity=0.45）・活性へ即時連動し、Dark / Light 両テーマでバインディングエラー 0 件かつ
    /// 非活性項目にホバー背景トリガーが適用されないことを検証します
    /// </summary>
    [Fact]
    public void TitleBarView_ツールメニューの機器転送項目_機器接続状態と活性非活性および薄文字スタイルが両テーマで連動すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var titleBarDict = WpfStaTestHelper.CreateThemeDictionary("TitleBarResources.xaml");
            var subItemTemplate = Assert.IsType<ControlTemplate>(titleBarDict["TitleBarSubmenuItemTemplate"]);
            var subHeaderTemplate = Assert.IsType<ControlTemplate>(titleBarDict["TitleBarSubmenuHeaderTemplate"]);

            foreach (var template in new[] { subItemTemplate, subHeaderTemplate })
            {
                bool hasGuardedHoverTrigger = template.Triggers
                    .OfType<MultiTrigger>()
                    .Any(mt =>
                        mt.Conditions.Any(c => c.Property == MenuItem.IsHighlightedProperty && Equals(c.Value, true))
                        && mt.Conditions.Any(c => c.Property == UIElement.IsEnabledProperty && Equals(c.Value, true)));
                Assert.True(hasGuardedHoverTrigger, "非活性項目を除外する IsHighlighted + IsEnabled MultiTrigger が定義されていません");
            }

            var vm = new FakeTitleBarDataContext();
            var sut = new TitleBarView { DataContext = vm };
            var hostWindow = new Window
            {
                Width = 1100,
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

                var toolsMenu = Assert.IsType<MenuItem>(sut.FindName("ToolsMenuItem"));
                var deviceSyncItem = Assert.IsType<MenuItem>(sut.FindName("ToolsDeviceSyncMenuItem"));

                toolsMenu.IsSubmenuOpen = true;
                hostWindow.UpdateLayout();

                // Assert: 初期（未接続・Dark）は非活性かつ薄文字（Opacity 0.45）
                Assert.Equal("機器転送画面へ移動", deviceSyncItem.Header);
                Assert.Same(vm.SwitchToDeviceSyncCommand, deviceSyncItem.Command);
                Assert.False(deviceSyncItem.IsEnabled);
                Assert.Equal(0.45, deviceSyncItem.Opacity, precision: 2);

                WpfStaTestHelper.InvokeMenuItemCommandAndFlush(deviceSyncItem);
                Assert.Equal(0, vm.DeviceSyncExecutionCount);

                // Act 1: 機器接続（IsDeviceConnected=true）で追加操作なしに即時活性化
                vm.IsDeviceConnected = true;
                hostWindow.UpdateLayout();

                Assert.True(deviceSyncItem.IsEnabled);
                Assert.Equal(1.0, deviceSyncItem.Opacity, precision: 2);

                WpfStaTestHelper.InvokeMenuItemCommandAndFlush(deviceSyncItem);
                Assert.Equal(1, vm.DeviceSyncExecutionCount);

                // Act 2: Light テーマへ切替＋機器切断（IsDeviceConnected=false）で非活性・薄文字へ復帰
                hostWindow.Resources.MergedDictionaries.Clear();
                hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("LightTheme.xaml"));
                vm.IsDeviceConnected = false;
                hostWindow.UpdateLayout();

                Assert.False(deviceSyncItem.IsEnabled);
                Assert.Equal(0.45, deviceSyncItem.Opacity, precision: 2);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    /// <summary>
    /// 1000px 既定幅相当（998px および最前面ピン表示時）と 1240px 通常幅相当でレイアウトを実行した際、
    /// Ctrl+K バッジがクリップされずボタン境界内に完全に収まり、幅に応じて短縮表示（「検索...」）と
    /// フル表示（「AudioEffector を検索...」）が自動切替され、両テーマでバインディングエラー 0 件であることを検証します
    /// </summary>
    [Fact]
    public void TitleBarView_検索トリガー幅変更時_狭幅で短縮表示とCtrlK完全表示となり拡大でフル表示へ復帰すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var vm = new FakeTitleBarDataContext();
            var sut = new TitleBarView { DataContext = vm, Width = 998 };
            // 1024x768 等の低解像度 CI 環境における Win32 WM_GETMINMAXINFO の Window 幅クランプおよび
            // ResizeMode.CanResize の非クライアント境界幅(14px)の影響を受けず、TitleBarView 実幅を厳密に再現する
            var layoutHost = new Canvas();
            layoutHost.Children.Add(sut);
            var hostWindow = new Window
            {
                Width = 800,
                Height = 120,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Left = -20000,
                Top = -20000,
                Content = layoutHost
            };
            hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("LightTheme.xaml"));

            try
            {
                hostWindow.Show();
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                var commandCenterHost = Assert.IsType<Grid>(sut.FindName("CommandCenterHost"));
                var triggerButton = Assert.IsType<Button>(sut.FindName("CommandCenterTriggerButton"));
                var fullPrompt = Assert.IsType<Grid>(sut.FindName("FullSearchPromptPanel"));
                var compactPrompt = Assert.IsType<TextBlock>(sut.FindName("CompactSearchPromptTextBlock"));
                var shortcutBadge = Assert.IsType<Border>(sut.FindName("CommandCenterShortcutBadge"));
                var shortcutText = Assert.IsType<TextBlock>(sut.FindName("CommandCenterShortcutTextBlock"));
                var rightZone = Assert.IsType<StackPanel>(sut.FindName("RightZonePanel"));

                // Assert 1: 1000px 既定幅（MainWindow 枠線 2px 考慮の 998px・Light テーマ）
                Assert.Equal(998.0, sut.ActualWidth, precision: 1);
                Assert.Equal("グローバル検索・コマンドパレット (Ctrl+K / Ctrl+Shift+P)", triggerButton.ToolTip as string);
                Assert.Equal(
                    "グローバル検索とコマンドパレットを開く",
                    System.Windows.Automation.AutomationProperties.GetName(triggerButton));
                Assert.Equal("検索...", compactPrompt.Text);
                Assert.Equal("Ctrl+K", shortcutText.Text);
                Assert.Equal(Visibility.Collapsed, fullPrompt.Visibility);
                Assert.Equal(Visibility.Visible, compactPrompt.Visibility);
                AssertCommandCenterFitsWithinBounds(sut, commandCenterHost, triggerButton, shortcutBadge, shortcutText, rightZone, "998px(Light)");

                // Act 2: 最前面ピン表示（IsAlwaysOnTop=true）時もクリップされないこと
                vm.IsAlwaysOnTop = true;
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                // Assert 2
                Assert.Equal(998.0, sut.ActualWidth, precision: 1);
                Assert.Equal(Visibility.Collapsed, fullPrompt.Visibility);
                Assert.Equal(Visibility.Visible, compactPrompt.Visibility);
                AssertCommandCenterFitsWithinBounds(sut, commandCenterHost, triggerButton, shortcutBadge, shortcutText, rightZone, "998px+Pin(Light)");

                // Act 3: 1240px 相当へ拡大 ＋ Dark テーマ切替
                vm.IsAlwaysOnTop = false;
                hostWindow.Resources.MergedDictionaries.Clear();
                hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("DarkTheme.xaml"));
                sut.Width = 1240;
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                // Assert 3: フル表示へ自動復帰し、Ctrl+K バッジが完全に収まること
                Assert.Equal(1240.0, sut.ActualWidth, precision: 1);
                Assert.Equal(Visibility.Visible, fullPrompt.Visibility);
                Assert.Equal(Visibility.Collapsed, compactPrompt.Visibility);
                AssertCommandCenterFitsWithinBounds(sut, commandCenterHost, triggerButton, shortcutBadge, shortcutText, rightZone, "1240px(Dark)");

                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    private static void AssertCommandCenterFitsWithinBounds(
        TitleBarView titleBarView,
        Grid commandCenterHost,
        Button triggerButton,
        Border shortcutBadge,
        TextBlock shortcutText,
        FrameworkElement rightZone,
        string scenarioLabel)
    {
        const double tolerance = 0.5;

        Rect buttonInHost = triggerButton.TransformToAncestor(commandCenterHost)
            .TransformBounds(new Rect(0, 0, triggerButton.ActualWidth, triggerButton.ActualHeight));
        Assert.True(
            buttonInHost.Right <= commandCenterHost.ActualWidth + tolerance,
            $"[{scenarioLabel}] 検索ボタン右端 ({buttonInHost.Right:F1}) が CommandCenterHost 幅 ({commandCenterHost.ActualWidth:F1}) を超過しています。");

        Rect buttonInTitleBar = triggerButton.TransformToAncestor(titleBarView)
            .TransformBounds(new Rect(0, 0, triggerButton.ActualWidth, triggerButton.ActualHeight));
        Rect rightZoneInTitleBar = rightZone.TransformToAncestor(titleBarView)
            .TransformBounds(new Rect(0, 0, rightZone.ActualWidth, rightZone.ActualHeight));
        Assert.True(
            buttonInTitleBar.Right <= rightZoneInTitleBar.Left + tolerance,
            $"[{scenarioLabel}] 検索ボタン右端 ({buttonInTitleBar.Right:F1}) が右ゾーン左端 ({rightZoneInTitleBar.Left:F1}) と重なっています。");

        Rect badgeInButton = shortcutBadge.TransformToAncestor(triggerButton)
            .TransformBounds(new Rect(0, 0, shortcutBadge.ActualWidth, shortcutBadge.ActualHeight));
        Assert.True(
            badgeInButton.Left >= -tolerance && badgeInButton.Right <= triggerButton.ActualWidth + tolerance,
            $"[{scenarioLabel}] Ctrl+K バッジ ({badgeInButton.Left:F1}..{badgeInButton.Right:F1}) がボタン幅 ({triggerButton.ActualWidth:F1}) に収まっていません。");

        shortcutText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Assert.True(
            shortcutText.ActualWidth + tolerance >= shortcutText.DesiredSize.Width,
            $"[{scenarioLabel}] Ctrl+K テキスト実幅 ({shortcutText.ActualWidth:F1}) が必要幅 ({shortcutText.DesiredSize.Width:F1}) を下回っています。");
    }

    private static void InvokeToggleButton(ToggleButton button)
    {
        MethodInfo? onClick = typeof(ToggleButton).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(onClick);
        onClick!.Invoke(button, null);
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

    private static void InvokeMenuItem(MenuItem menuItem)
    {
        MethodInfo? onClick = typeof(MenuItem).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(onClick);
        onClick!.Invoke(menuItem, null);
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
            static () => { },
            System.Windows.Threading.DispatcherPriority.Background);
    }

    private sealed class FakeTitleBarDataContext : INotifyPropertyChanged
    {
        private SidebarDisplayMode _sidebarMode = SidebarDisplayMode.AutoExpand;
        private bool _isRightPanelOpen;
        private bool _isPlayQueuePanelOpen;
        private bool _isAlwaysOnTop;
        private bool _isZenMode;
        private bool _isBreadcrumbVisible = true;
        private bool _isStatusBarVisible = true;
        private bool _isDarkTheme = true;
        private bool _isLyricsViewVisible;
        private bool _isDashboardViewVisible;
        private bool _isTagsViewVisible;
        private bool _isLrcGeneratorViewVisible;
        private bool _isRefreshing;
        private bool _isDeviceConnected;
        private readonly RelayCommand _refreshWorkspaceCommand;
        private readonly RelayCommand _switchToDeviceSyncCommand;
        private FakeEqualizerState? _equalizer = new();

        public event PropertyChangedEventHandler? PropertyChanged;

        public FakeTitleBarDataContext()
        {
            PlayerControl = new FakePlayerControlState();
            SpectrumAnalyzer = new FakeSpectrumAnalyzerState();
            ToggleSidebarPinCommand = new RelayCommand(_ => SidebarMode = _sidebarMode switch
            {
                SidebarDisplayMode.AutoExpand => SidebarDisplayMode.PinnedExpanded,
                SidebarDisplayMode.PinnedExpanded => SidebarDisplayMode.PinnedCollapsed,
                _ => SidebarDisplayMode.AutoExpand
            });
            SetSidebarModeCommand = new RelayCommand(param =>
            {
                if (param is SidebarDisplayMode mode)
                {
                    SidebarMode = mode;
                }
            });
            ToggleRightPanelCommand = new RelayCommand(_ => IsRightPanelOpen = !IsRightPanelOpen);
            TogglePlayQueuePanelCommand = new RelayCommand(_ => IsPlayQueuePanelOpen = !IsPlayQueuePanelOpen);
            ToggleAlwaysOnTopCommand = new RelayCommand(_ => IsAlwaysOnTop = !IsAlwaysOnTop);
            ToggleZenModeCommand = new RelayCommand(_ => IsZenMode = !IsZenMode);
            ApplyLayoutPresetCommand = new RelayCommand(param =>
            {
                if (param is WorkspaceLayoutPreset preset)
                {
                    LastAppliedPreset = preset;
                }
            });
            ToggleBreadcrumbVisibilityCommand = new RelayCommand(_ => IsBreadcrumbVisible = !IsBreadcrumbVisible);
            ToggleStatusBarCommand = new RelayCommand(_ => IsStatusBarVisible = !IsStatusBarVisible);
            ToggleThemeCommand = new RelayCommand(_ => IsDarkTheme = !IsDarkTheme);
            OpenCommandPaletteCommand = new RelayCommand(_ => { });
            _refreshWorkspaceCommand = new RelayCommand(_ => RefreshExecutionCount++, _ => !IsRefreshing);
            RefreshWorkspaceCommand = _refreshWorkspaceCommand;
            ScanFolderCommand = new RelayCommand(_ => { });
            CreatePlaylistCommand = new RelayCommand(_ => { });
            OpenDataDirectoryCommand = new RelayCommand(_ => { });
            ShowSettingsCommand = new RelayCommand(_ => { });
            ExitApplicationCommand = new RelayCommand(_ => { });
            UndoCommand = new RelayCommand(_ => { }, _ => false);
            RedoCommand = new RelayCommand(_ => { }, _ => false);
            TogglePlayPauseCommand = new RelayCommand(_ => { });
            PreviousCommand = new RelayCommand(_ => { });
            NextCommand = new RelayCommand(_ => { });
            ToggleShuffleCommand = new RelayCommand(_ => PlayerControl.IsShuffleEnabled = !PlayerControl.IsShuffleEnabled);
            ToggleRepeatCommand = new RelayCommand(_ => PlayerControl.IsAlbumRepeat = !PlayerControl.IsAlbumRepeat);
            OpenRightExtensionTabCommand = new RelayCommand(_ => { });
            SwitchToMiniPlayerCommand = new RelayCommand(_ => { });
            ResetLayoutCommand = new RelayCommand(_ => { });
            _switchToDeviceSyncCommand = new RelayCommand(_ => DeviceSyncExecutionCount++, _ => IsDeviceConnected);
            SwitchToDeviceSyncCommand = _switchToDeviceSyncCommand;
            SwitchViewCommand = new RelayCommand(_ => { });
            ShowMcpServerStatusCommand = new RelayCommand(_ => { });
            ShowShortcutListCommand = new RelayCommand(_ => { });
            ShowAboutDialogCommand = new RelayCommand(_ => { });
        }

        public SidebarDisplayMode SidebarMode
        {
            get => _sidebarMode;
            set
            {
                if (_sidebarMode != value)
                {
                    _sidebarMode = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsSidebarPinned));
                    OnPropertyChanged(nameof(IsSidebarAutoExpand));
                    OnPropertyChanged(nameof(IsSidebarCollapsedPinned));
                    OnPropertyChanged(nameof(IsSidebarPinActive));
                }
            }
        }

        public bool IsSidebarPinned
        {
            get => _sidebarMode == SidebarDisplayMode.PinnedExpanded;
            set => SidebarMode = value ? SidebarDisplayMode.PinnedExpanded : SidebarDisplayMode.AutoExpand;
        }

        public bool IsSidebarAutoExpand => _sidebarMode == SidebarDisplayMode.AutoExpand;

        public bool IsSidebarCollapsedPinned => _sidebarMode == SidebarDisplayMode.PinnedCollapsed;

        public bool IsSidebarPinActive => _sidebarMode != SidebarDisplayMode.AutoExpand;

        public bool IsRightPanelOpen
        {
            get => _isRightPanelOpen;
            set
            {
                if (_isRightPanelOpen != value)
                {
                    _isRightPanelOpen = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsPlayQueuePanelOpen
        {
            get => _isPlayQueuePanelOpen;
            set
            {
                if (_isPlayQueuePanelOpen != value)
                {
                    _isPlayQueuePanelOpen = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsAlwaysOnTop
        {
            get => _isAlwaysOnTop;
            set
            {
                if (_isAlwaysOnTop != value)
                {
                    _isAlwaysOnTop = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsZenMode
        {
            get => _isZenMode;
            set
            {
                if (_isZenMode != value)
                {
                    _isZenMode = value;
                    OnPropertyChanged();
                }
            }
        }

        public WorkspaceLayoutPreset? LastAppliedPreset { get; private set; }

        public bool IsBreadcrumbVisible
        {
            get => _isBreadcrumbVisible;
            set
            {
                if (_isBreadcrumbVisible != value)
                {
                    _isBreadcrumbVisible = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsStatusBarVisible
        {
            get => _isStatusBarVisible;
            set
            {
                if (_isStatusBarVisible != value)
                {
                    _isStatusBarVisible = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsDarkTheme
        {
            get => _isDarkTheme;
            set
            {
                if (_isDarkTheme != value)
                {
                    _isDarkTheme = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsLyricsViewVisible
        {
            get => _isLyricsViewVisible;
            set
            {
                if (_isLyricsViewVisible != value)
                {
                    _isLyricsViewVisible = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsDashboardViewVisible
        {
            get => _isDashboardViewVisible;
            set
            {
                if (_isDashboardViewVisible != value)
                {
                    _isDashboardViewVisible = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsTagsViewVisible
        {
            get => _isTagsViewVisible;
            set
            {
                if (_isTagsViewVisible != value)
                {
                    _isTagsViewVisible = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsLrcGeneratorViewVisible
        {
            get => _isLrcGeneratorViewVisible;
            set
            {
                if (_isLrcGeneratorViewVisible != value)
                {
                    _isLrcGeneratorViewVisible = value;
                    OnPropertyChanged();
                }
            }
        }

        public FakePlayerControlState? PlayerControl { get; }

        public FakeSpectrumAnalyzerState? SpectrumAnalyzer { get; }

        public FakeEqualizerState? Equalizer
        {
            get => _equalizer;
            set
            {
                if (!ReferenceEquals(_equalizer, value))
                {
                    _equalizer = value;
                    OnPropertyChanged();
                }
            }
        }

        public ICommand ToggleSidebarPinCommand { get; }

        public ICommand SetSidebarModeCommand { get; }

        public ICommand ToggleRightPanelCommand { get; }

        public ICommand TogglePlayQueuePanelCommand { get; }

        public ICommand ToggleAlwaysOnTopCommand { get; }

        public ICommand ToggleZenModeCommand { get; }

        public ICommand ApplyLayoutPresetCommand { get; }

        public ICommand ToggleBreadcrumbVisibilityCommand { get; }

        public ICommand ToggleStatusBarCommand { get; }

        public ICommand ToggleThemeCommand { get; }

        public ICommand OpenCommandPaletteCommand { get; }

        public ICommand RefreshWorkspaceCommand { get; }

        public int RefreshExecutionCount { get; private set; }

        public bool IsRefreshing
        {
            get => _isRefreshing;
            set
            {
                if (_isRefreshing != value)
                {
                    _isRefreshing = value;
                    OnPropertyChanged();
                    _refreshWorkspaceCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public ICommand ScanFolderCommand { get; }

        public ICommand CreatePlaylistCommand { get; }

        public ICommand OpenDataDirectoryCommand { get; }

        public ICommand ShowSettingsCommand { get; }

        public ICommand ExitApplicationCommand { get; }

        public ICommand UndoCommand { get; }

        public ICommand RedoCommand { get; }

        public string UndoMenuHeader => "元に戻す";

        public string RedoMenuHeader => "やり直す";

        public string UndoToolTip => "元に戻せる操作はありません (Ctrl+Z)";

        public string RedoToolTip => "やり直せる操作はありません (Ctrl+Y / Ctrl+Shift+Z)";

        public ICommand TogglePlayPauseCommand { get; }

        public ICommand PreviousCommand { get; }

        public ICommand NextCommand { get; }

        public ICommand ToggleShuffleCommand { get; }

        public ICommand ToggleRepeatCommand { get; }

        public ICommand OpenRightExtensionTabCommand { get; }

        public ICommand SwitchToMiniPlayerCommand { get; }

        public ICommand ResetLayoutCommand { get; }

        public ICommand SwitchToDeviceSyncCommand { get; }

        public int DeviceSyncExecutionCount { get; private set; }

        public bool IsDeviceConnected
        {
            get => _isDeviceConnected;
            set
            {
                if (_isDeviceConnected != value)
                {
                    _isDeviceConnected = value;
                    OnPropertyChanged();
                    _switchToDeviceSyncCommand.RaiseCanExecuteChanged();
                }
            }
        }

        public ICommand SwitchViewCommand { get; }

        public ICommand ShowMcpServerStatusCommand { get; }
        public ICommand ShowShortcutListCommand { get; }
        public ICommand ShowAboutDialogCommand { get; }
        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }

    private sealed class FakePlayerControlState : INotifyPropertyChanged
    {
        private bool _isShuffleEnabled;
        private bool _isAlbumRepeat;

        public event PropertyChangedEventHandler? PropertyChanged;

        public bool IsShuffleEnabled
        {
            get => _isShuffleEnabled;
            set
            {
                if (_isShuffleEnabled != value)
                {
                    _isShuffleEnabled = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsShuffleEnabled)));
                }
            }
        }

        public bool IsAlbumRepeat
        {
            get => _isAlbumRepeat;
            set
            {
                if (_isAlbumRepeat != value)
                {
                    _isAlbumRepeat = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsAlbumRepeat)));
                }
            }
        }
    }

    private sealed class FakeSpectrumAnalyzerState : INotifyPropertyChanged
    {
        private bool _isSpectrumVisible = true;

        public event PropertyChangedEventHandler? PropertyChanged;

        public FakeSpectrumAnalyzerState()
        {
            ToggleSpectrumCommand = new RelayCommand(_ => IsSpectrumVisible = !IsSpectrumVisible);
        }

        public bool IsSpectrumVisible
        {
            get => _isSpectrumVisible;
            set
            {
                if (_isSpectrumVisible != value)
                {
                    _isSpectrumVisible = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSpectrumVisible)));
                }
            }
        }

        public ICommand ToggleSpectrumCommand { get; }
    }

    private sealed class FakeEqualizerState : INotifyPropertyChanged
    {
        private bool _isEqualizerEnabled = true;

        public event PropertyChangedEventHandler? PropertyChanged;

        public FakeEqualizerState()
        {
            ToggleBypassCommand = new RelayCommand(_ => IsEqualizerEnabled = !IsEqualizerEnabled);
            SelectPresetCommand = new RelayCommand(_ => { });
            Presets.Add(EqualizerPreset.CreateFlat("Flat"));
            Presets.Add(EqualizerPreset.CreateFlat("Rock"));
        }

        public ObservableCollection<EqualizerPreset> Presets { get; } = new();

        public bool IsEqualizerEnabled
        {
            get => _isEqualizerEnabled;
            set
            {
                if (_isEqualizerEnabled != value)
                {
                    _isEqualizerEnabled = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEqualizerEnabled)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HeaderStatusText)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HeaderStatusToolTip)));
                }
            }
        }

        public string HeaderStatusText => _isEqualizerEnabled ? "EQ ON" : "EQ OFF";

        public string HeaderStatusToolTip => _isEqualizerEnabled
            ? "イコライザー: ON（プリセット: Flat）\nクリックでバイパス切替"
            : "イコライザー: OFF（プリセット: Flat）\nクリックで有効化";

        public ICommand ToggleBypassCommand { get; }

        public ICommand SelectPresetCommand { get; }
    }
}
