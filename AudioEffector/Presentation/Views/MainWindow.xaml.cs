using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.Controls;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// アプリケーションのメインウィンドウ
/// </summary>
public partial class MainWindow : Window
{
    private const int WM_SIZE = 0x0005;
    private const int WM_SHOWWINDOW = 0x0018;
    private const int WM_SYSCOMMAND = 0x0112;

    /// <summary>デバイス構成変更を通知する Win32 メッセージ</summary>
    internal const int WM_DEVICECHANGE = 0x0219;

    /// <summary>デバイスツリー変更通知（MTP / WPD デバイスを含む）</summary>
    internal const int DBT_DEVNODES_CHANGED = 0x0007;

    /// <summary>デバイス接続完了通知</summary>
    internal const int DBT_DEVICEARRIVAL = 0x8000;

    /// <summary>デバイス切断完了通知</summary>
    internal const int DBT_DEVICEREMOVECOMPLETE = 0x8004;

    private const int SC_MAXIMIZE = 0xF030;
    private const int SC_RESTORE = 0xF120;
    private const int SYSCOMMAND_MASK = 0xFFF0;
    private const int SIZE_RESTORED = 0;
    private const int SIZE_MAXIMIZED = 2;

    /// <summary>右側情報パネルを縦 1 列レスポンシブレイアウトへ切り替える幅しきい値（px 未満）</summary>
    internal const double RightPanelNarrowEnterWidthThreshold = 560.0;

    /// <summary>右側情報パネルを横 2 列通常レイアウトへ復帰する幅しきい値（px 以上、ヒステリシス 20px）</summary>
    internal const double RightPanelNarrowExitWidthThreshold = 580.0;

    private const double MainContentSeparatorWidth = 1.0;
    private const double LeftPaneMinWidth = 200.0;
    private const double ExpandedLeftColumnWidthWithSpectrum = 340.0;
    private const double ExpandedLeftColumnWidthWithoutSpectrum = 380.0;
    private const double NarrowAlbumArtThumbnailSize = 80.0;
    private const double ExpandedOverlayPlayButtonSize = 56.0;
    private const double NarrowOverlayPlayButtonSize = 36.0;
    private const double ExpandedPodPlayButtonSize = 48.0;
    private const double NarrowPodPlayButtonSize = 34.0;

    private readonly ISettingsService _settingsService;
    private readonly IUiSettingsService _uiSettingsService;
    private readonly IDialogService _dialogService;
    private readonly IGlobalHotkeyManager? _globalHotkeyManager;
    private readonly WindowShortcutHandler _shortcutHandler = new();
    private readonly SeekSliderInteractionController _seekSliderController = new();
    private MainViewModel? _subscribedViewModel;
    private SpectrumAnalyzerViewModel? _subscribedSpectrumAnalyzer;
    private Action? _settingsUpdatedHandler;
    private HwndSource? _hwndSource;
    private MiniPlayerWindow? _miniPlayer;
    private bool _isGlobalHotkeySubscribed;
    private bool _isRestoringFromMiniPlayer;
    private bool _suppressStartMinimized;
    private bool _isRightPanelNarrowLayout;
    private bool _isClosed;

    /// <summary>
    /// 右側情報パネルが現在縦 1 列の狭幅レスポンシブレイアウトかどうかを取得します
    /// </summary>
    internal bool IsRightPanelNarrowLayout => _isRightPanelNarrowLayout;

    /// <summary>
    /// インスタンスを初期化します
    /// </summary>
    public MainWindow()
        : this(
            App.ServiceProvider?.GetService<MainViewModel>() ?? new MainViewModel(),
            App.ServiceProvider?.GetService<IDialogService>(),
            App.ServiceProvider?.GetService<IGlobalHotkeyManager>())
    {
    }

    /// <summary>
    /// ViewModelを指定してインスタンスを初期化します
    /// </summary>
    /// <param name="viewModel">メインViewModel</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    /// <param name="globalHotkeyManager">グローバルホットキー管理サービス（任意）</param>
    [ActivatorUtilitiesConstructor]
    public MainWindow(
        MainViewModel viewModel,
        IDialogService? dialogService = null,
        IGlobalHotkeyManager? globalHotkeyManager = null)
    {
        InitializeComponent();
        AttachSeekSliderHandlers();
        DataContext = viewModel;

        _settingsService = (App.ServiceProvider != null
            ? Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<ISettingsService>(App.ServiceProvider)
            : null)
            ?? viewModel.SettingsService;
        _uiSettingsService = (App.ServiceProvider != null
            ? Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<IUiSettingsService>(App.ServiceProvider)
            : null)
            ?? viewModel.UiSettingsService;
        _dialogService = dialogService
            ?? App.ServiceProvider?.GetService<IDialogService>()
            ?? new DialogService();
        _globalHotkeyManager = globalHotkeyManager
            ?? App.ServiceProvider?.GetService<IGlobalHotkeyManager>();

        _shortcutHandler.SetGlobalHotkeyRegisteredPredicate(IsGlobalHotkeyRegistered);
        _shortcutHandler.UpdateSettings(_uiSettingsService.LoadSettings());
        this.Loaded += MainWindow_Loaded;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var systemSettings = SettingsSyncRunner.LoadSystemSettings(_settingsService) ?? AudioEffector.Application.Settings.SystemAppSettings.Default;
        if (systemSettings.StartMinimized && !_suppressStartMinimized)
        {
            this.WindowState = WindowState.Minimized;
        }

        EnsureViewModelSubscriptions();
        UpdateShortcuts(_uiSettingsService.LoadSettings());
        if (MainContentPaneGrid != null && MainContentPaneGrid.ActualWidth > 0)
        {
            UpdateRightPanelResponsiveLayoutForContentWidth(MainContentPaneGrid.ActualWidth);
        }
        else
        {
            ApplyExpandedPlayerSectionWidth(animate: false);
        }
    }

    private void EnsureViewModelSubscriptions()
    {
        if (this.DataContext is MainViewModel vm && _subscribedViewModel != vm)
        {
            DetachSettingsUpdatedHandler();
            _subscribedViewModel = vm;
            _settingsUpdatedHandler = () => UpdateShortcuts(_uiSettingsService.LoadSettings());
            _subscribedViewModel.SettingsUpdated += _settingsUpdatedHandler;
            _subscribedViewModel.SwitchToMiniPlayerRequested += OnSwitchToMiniPlayerRequested;
            _subscribedViewModel.ExitApplicationRequested += OnExitApplicationRequested;

            if (vm.SpectrumAnalyzer != null)
            {
                _subscribedSpectrumAnalyzer = vm.SpectrumAnalyzer;
                _subscribedSpectrumAnalyzer.PropertyChanged += OnSpectrumAnalyzerPropertyChanged;
            }
        }
    }

    private void DetachSettingsUpdatedHandler()
    {
        if (_subscribedSpectrumAnalyzer != null)
        {
            _subscribedSpectrumAnalyzer.PropertyChanged -= OnSpectrumAnalyzerPropertyChanged;
            _subscribedSpectrumAnalyzer = null;
        }

        if (_subscribedViewModel != null)
        {
            if (_settingsUpdatedHandler != null)
            {
                _subscribedViewModel.SettingsUpdated -= _settingsUpdatedHandler;
            }

            _subscribedViewModel.SwitchToMiniPlayerRequested -= OnSwitchToMiniPlayerRequested;
            _subscribedViewModel.ExitApplicationRequested -= OnExitApplicationRequested;
        }

        _subscribedViewModel = null;
        _settingsUpdatedHandler = null;
    }

    private void OnSpectrumAnalyzerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_isClosed && e.PropertyName == nameof(SpectrumAnalyzerViewModel.IsSpectrumVisible))
        {
            ApplyExpandedPlayerSectionWidth(animate: true);
        }
    }

    private void MainContentPaneGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateRightPanelResponsiveLayoutForContentWidth(e.NewSize.Width);
    }

    /// <summary>
    /// メインコンテンツ領域の利用可能幅から、右側情報パネル開時（<c>1* : 1px : 1*</c>）の目標幅を算出します
    /// </summary>
    /// <param name="mainContentPaneWidth"><c>MainContentPaneGrid</c> の幅（px）</param>
    /// <returns>右ペイン開時の目標幅（px）。非正値・<see cref="double.NaN"/>・無限大の場合は <c>0</c></returns>
    internal static double CalculateRightPanelTargetWidth(double mainContentPaneWidth)
    {
        if (mainContentPaneWidth <= 0 || double.IsNaN(mainContentPaneWidth) || double.IsInfinity(mainContentPaneWidth))
        {
            return 0.0;
        }

        double availableAfterSeparator = Math.Max(0.0, mainContentPaneWidth - MainContentSeparatorWidth);
        double equalSplitWidth = availableAfterSeparator / 2.0;
        double maxWidthAfterLeftMin = Math.Max(0.0, availableAfterSeparator - LeftPaneMinWidth);
        return Math.Min(equalSplitWidth, maxWidthAfterLeftMin);
    }

    /// <summary>
    /// メインコンテンツ領域幅から算出した右ペイン目標幅に基づき、開閉アニメーション中の実幅変動へ影響されずレイアウトを切り替えます
    /// </summary>
    /// <param name="mainContentPaneWidth"><c>MainContentPaneGrid</c> の幅（px）</param>
    internal void UpdateRightPanelResponsiveLayoutForContentWidth(double mainContentPaneWidth)
    {
        UpdateRightPanelResponsiveLayout(CalculateRightPanelTargetWidth(mainContentPaneWidth));
    }

    /// <summary>
    /// ヒステリシス付き閾値判定により、右側情報パネルを縦 1 列狭幅レイアウトにすべきかを返します
    /// </summary>
    /// <param name="availableWidth">右ペインの利用可能幅（px）</param>
    /// <param name="currentIsNarrow">現在の狭幅レイアウト状態</param>
    /// <returns>狭幅レイアウトにすべき場合は <c>true</c>、通常 2 列レイアウトの場合は <c>false</c></returns>
    internal static bool ResolveRightPanelNarrowLayout(double availableWidth, bool currentIsNarrow)
    {
        if (availableWidth <= 0 || double.IsNaN(availableWidth) || double.IsInfinity(availableWidth))
        {
            return currentIsNarrow;
        }

        return currentIsNarrow
            ? availableWidth < RightPanelNarrowExitWidthThreshold
            : availableWidth < RightPanelNarrowEnterWidthThreshold;
    }

    /// <summary>
    /// 右側情報パネルの利用可能幅に応じて、横 2 列レイアウトと縦 1 列レスポンシブレイアウトを軽量に自動切替します
    /// </summary>
    /// <param name="actualWidth">右ペインの実幅（px）</param>
    internal void UpdateRightPanelResponsiveLayout(double actualWidth)
    {
        if (_isClosed)
        {
            return;
        }

        bool nextIsNarrow = ResolveRightPanelNarrowLayout(actualWidth, _isRightPanelNarrowLayout);
        if (nextIsNarrow == _isRightPanelNarrowLayout)
        {
            return;
        }

        _isRightPanelNarrowLayout = nextIsNarrow;
        ApplyRightPanelResponsiveLayout(nextIsNarrow);
    }

    private void ApplyRightPanelResponsiveLayout(bool isNarrow)
    {
        if (ExpandedRightPanelGrid == null)
        {
            return;
        }

        bool isSpectrumVisible = (DataContext as MainViewModel)?.SpectrumAnalyzer?.IsSpectrumVisible ?? true;
        ApplyRightPanelResponsiveLayout(ExpandedRightPanelGrid, isNarrow, isSpectrumVisible);
    }

    /// <summary>
    /// 指定された <c>ExpandedRightPanelGrid</c> 名前スコープ配下の既存要素を、縦 1 列狭幅または横 2 列通常レイアウトへ軽量に再配置します
    /// </summary>
    /// <param name="expandedRightPanelGrid">最大化右パネルのルート <see cref="Grid"/></param>
    /// <param name="isNarrow">狭幅（縦 1 列）レイアウトを適用する場合は <c>true</c></param>
    /// <param name="isSpectrumVisible">通常幅時の左カラム幅決定に使用するスペクトラム表示状態（既定: <c>true</c>）</param>
    internal static void ApplyRightPanelResponsiveLayout(
        Grid expandedRightPanelGrid,
        bool isNarrow,
        bool isSpectrumVisible = true)
    {
        if (expandedRightPanelGrid.ColumnDefinitions.Count < 2
            || expandedRightPanelGrid.RowDefinitions.Count < 2
            || expandedRightPanelGrid.FindName("ExpandedPlayerSectionGrid") is not Grid playerSectionGrid
            || playerSectionGrid.ColumnDefinitions.Count < 2
            || playerSectionGrid.RowDefinitions.Count < 3
            || expandedRightPanelGrid.FindName("ExpandedAlbumArtFrameBorder") is not Border artFrameBorder
            || expandedRightPanelGrid.FindName("ExpandedAlbumArtInnerBorder") is not Border artInnerBorder
            || expandedRightPanelGrid.FindName("ExpandedAlbumArtPlayPauseButton") is not Button overlayPlayButton
            || expandedRightPanelGrid.FindName("ExpandedAlbumArtQuickActionDock") is not Border quickActionDock
            || expandedRightPanelGrid.FindName("ExpandedAlbumInfoPanel") is not StackPanel albumInfoPanel
            || expandedRightPanelGrid.FindName("ExpandedAlbumTitleText") is not FrameworkElement albumTitleText
            || expandedRightPanelGrid.FindName("ExpandedAlbumSubtitleText") is not FrameworkElement albumSubtitleText
            || expandedRightPanelGrid.FindName("ExpandedAlbumQualityPanel") is not StackPanel albumQualityPanel
            || expandedRightPanelGrid.FindName("ExpandedPlayerPodCard") is not Border playerPodCard
            || expandedRightPanelGrid.FindName("ExpandedCurrentTrackTitle") is not FrameworkElement currentTrackTitle
            || expandedRightPanelGrid.FindName("ExpandedQuickActionsPanel") is not StackPanel quickActionsPanel
            || expandedRightPanelGrid.FindName("ExpandedPlaybackControlsPanel") is not StackPanel playbackControlsPanel
            || expandedRightPanelGrid.FindName("ExpandedPlayPauseButton") is not Button podPlayButton
            || expandedRightPanelGrid.FindName("NowPlayingSeekSlider") is not Slider seekSlider
            || expandedRightPanelGrid.FindName("ExpandedPlaylistCardBorder") is not Border playlistCardBorder
            || expandedRightPanelGrid.FindName("ExpandedPlaylistHeaderGrid") is not Grid playlistHeaderGrid
            || expandedRightPanelGrid.FindName("ExpandedPlaylistTrackCountText") is not TextBlock trackCountText
            || expandedRightPanelGrid.FindName("ExpandedPlaylistEmptyStatePanel") is not StackPanel emptyStatePanel)
        {
            return;
        }

        var leftColumn = expandedRightPanelGrid.ColumnDefinitions[0];
        var rightColumn = expandedRightPanelGrid.ColumnDefinitions[1];
        var topRow = expandedRightPanelGrid.RowDefinitions[0];
        var bottomRow = expandedRightPanelGrid.RowDefinitions[1];
        var playerArtColumn = playerSectionGrid.ColumnDefinitions[0];
        var playerMetaColumn = playerSectionGrid.ColumnDefinitions[1];
        var playerRow2 = playerSectionGrid.RowDefinitions[2];

        if (isNarrow)
        {
            expandedRightPanelGrid.Margin = new Thickness(16, 42, 16, 12);
            leftColumn.Width = new GridLength(1, GridUnitType.Star);
            rightColumn.Width = new GridLength(0);
            topRow.Height = GridLength.Auto;
            bottomRow.Height = new GridLength(1, GridUnitType.Star);

            playerSectionGrid.BeginAnimation(FrameworkElement.WidthProperty, null);
            playerSectionGrid.Width = double.NaN;
            playerSectionGrid.Margin = new Thickness(0, 0, 0, 8);
            playerArtColumn.Width = GridLength.Auto;
            playerMetaColumn.Width = new GridLength(1, GridUnitType.Star);
            playerRow2.Height = new GridLength(0);

            artFrameBorder.MaxWidth = NarrowAlbumArtThumbnailSize;
            artFrameBorder.MaxHeight = NarrowAlbumArtThumbnailSize;
            artFrameBorder.Padding = new Thickness(4);
            artFrameBorder.Margin = new Thickness(0, 0, 12, 0);
            artFrameBorder.CornerRadius = new CornerRadius(8);
            artFrameBorder.HorizontalAlignment = HorizontalAlignment.Left;
            artFrameBorder.VerticalAlignment = VerticalAlignment.Center;
            artInnerBorder.CornerRadius = new CornerRadius(4);
            overlayPlayButton.Width = NarrowOverlayPlayButtonSize;
            overlayPlayButton.Height = NarrowOverlayPlayButtonSize;
            quickActionDock.Visibility = Visibility.Collapsed;

            Grid.SetRow(albumInfoPanel, 0);
            Grid.SetColumn(albumInfoPanel, 1);
            albumInfoPanel.Margin = new Thickness(0);
            albumInfoPanel.VerticalAlignment = VerticalAlignment.Center;
            albumTitleText.SetValue(TextElement.FontSizeProperty, 16.0);
            albumSubtitleText.SetValue(TextElement.FontSizeProperty, 11.0);
            albumSubtitleText.Margin = new Thickness(0, 2, 0, 0);
            albumQualityPanel.Margin = new Thickness(0, 4, 0, 0);

            Grid.SetRow(playerPodCard, 1);
            Grid.SetColumn(playerPodCard, 0);
            Grid.SetColumnSpan(playerPodCard, 2);
            playerPodCard.Padding = new Thickness(12, 8, 12, 8);
            playerPodCard.Margin = new Thickness(0, 8, 0, 0);

            Grid.SetRow(currentTrackTitle, 0);
            Grid.SetColumn(currentTrackTitle, 0);
            Grid.SetColumnSpan(currentTrackTitle, 1);
            currentTrackTitle.SetValue(TextElement.FontSizeProperty, 13.0);
            currentTrackTitle.Margin = new Thickness(0, 0, 8, 4);

            Grid.SetRow(quickActionsPanel, 0);
            Grid.SetColumn(quickActionsPanel, 1);
            Grid.SetColumnSpan(quickActionsPanel, 1);
            quickActionsPanel.Margin = new Thickness(0, 0, 0, 4);

            playbackControlsPanel.Margin = new Thickness(0, 2, 0, 8);
            podPlayButton.Width = NarrowPodPlayButtonSize;
            podPlayButton.Height = NarrowPodPlayButtonSize;
            seekSlider.Margin = new Thickness(0, 0, 0, 2);

            Grid.SetRow(playlistCardBorder, 1);
            Grid.SetColumn(playlistCardBorder, 0);
            playlistCardBorder.Padding = new Thickness(12);
            playlistHeaderGrid.Margin = new Thickness(0, 0, 0, 8);
            trackCountText.Margin = new Thickness(0);
            emptyStatePanel.Margin = new Thickness(0, 8, 0, 8);
        }
        else
        {
            expandedRightPanelGrid.Margin = new Thickness(20, 42, 20, 15);
            leftColumn.Width = GridLength.Auto;
            rightColumn.Width = new GridLength(1, GridUnitType.Star);
            topRow.Height = new GridLength(1, GridUnitType.Star);
            bottomRow.Height = new GridLength(0);

            playerSectionGrid.BeginAnimation(FrameworkElement.WidthProperty, null);
            playerSectionGrid.Width = isSpectrumVisible
                ? ExpandedLeftColumnWidthWithSpectrum
                : ExpandedLeftColumnWidthWithoutSpectrum;
            playerSectionGrid.Margin = new Thickness(0, 0, 20, 0);
            playerArtColumn.Width = new GridLength(1, GridUnitType.Star);
            playerMetaColumn.Width = new GridLength(0);
            playerRow2.Height = new GridLength(1, GridUnitType.Star);

            artFrameBorder.ClearValue(FrameworkElement.MaxWidthProperty);
            artFrameBorder.ClearValue(FrameworkElement.MaxHeightProperty);
            artFrameBorder.Padding = new Thickness(7);
            artFrameBorder.Margin = new Thickness(0, 6, 0, 30);
            artFrameBorder.CornerRadius = new CornerRadius(10);
            artFrameBorder.HorizontalAlignment = HorizontalAlignment.Center;
            artFrameBorder.ClearValue(FrameworkElement.VerticalAlignmentProperty);
            artInnerBorder.CornerRadius = new CornerRadius(5);
            overlayPlayButton.Width = ExpandedOverlayPlayButtonSize;
            overlayPlayButton.Height = ExpandedOverlayPlayButtonSize;
            quickActionDock.ClearValue(UIElement.VisibilityProperty);

            Grid.SetRow(albumInfoPanel, 1);
            Grid.SetColumn(albumInfoPanel, 0);
            albumInfoPanel.Margin = new Thickness(4, 4, 4, 12);
            albumInfoPanel.ClearValue(FrameworkElement.VerticalAlignmentProperty);
            albumTitleText.SetValue(TextElement.FontSizeProperty, 24.0);
            albumSubtitleText.SetValue(TextElement.FontSizeProperty, 13.0);
            albumSubtitleText.Margin = new Thickness(0, 4, 0, 0);
            albumQualityPanel.Margin = new Thickness(0, 6, 0, 0);

            Grid.SetRow(playerPodCard, 2);
            Grid.SetColumn(playerPodCard, 0);
            Grid.SetColumnSpan(playerPodCard, 1);
            playerPodCard.Padding = new Thickness(18, 16, 18, 16);
            playerPodCard.Margin = new Thickness(0);

            Grid.SetRow(currentTrackTitle, 0);
            Grid.SetColumn(currentTrackTitle, 0);
            Grid.SetColumnSpan(currentTrackTitle, 2);
            currentTrackTitle.SetValue(TextElement.FontSizeProperty, 16.0);
            currentTrackTitle.Margin = new Thickness(0, 0, 0, 8);

            Grid.SetRow(quickActionsPanel, 1);
            Grid.SetColumn(quickActionsPanel, 0);
            Grid.SetColumnSpan(quickActionsPanel, 2);
            quickActionsPanel.Margin = new Thickness(0, 0, 0, 14);

            playbackControlsPanel.Margin = new Thickness(0, 2, 0, 16);
            podPlayButton.Width = ExpandedPodPlayButtonSize;
            podPlayButton.Height = ExpandedPodPlayButtonSize;
            seekSlider.Margin = new Thickness(0, 0, 0, 6);

            Grid.SetRow(playlistCardBorder, 0);
            Grid.SetColumn(playlistCardBorder, 1);
            playlistCardBorder.Padding = new Thickness(16, 14, 16, 14);
            playlistHeaderGrid.Margin = new Thickness(0, 0, 0, 14);
            trackCountText.Margin = new Thickness(0, 0, 28, 0);
            emptyStatePanel.Margin = new Thickness(0, 40, 0, 40);
        }
    }

    private void ApplyExpandedPlayerSectionWidth(bool animate)
    {
        if (_isClosed || ExpandedPlayerSectionGrid == null)
        {
            return;
        }

        if (_isRightPanelNarrowLayout)
        {
            ExpandedPlayerSectionGrid.BeginAnimation(FrameworkElement.WidthProperty, null);
            ExpandedPlayerSectionGrid.Width = double.NaN;
            return;
        }

        bool isSpectrumVisible = (DataContext as MainViewModel)?.SpectrumAnalyzer?.IsSpectrumVisible ?? true;
        double targetWidth = isSpectrumVisible
            ? ExpandedLeftColumnWidthWithSpectrum
            : ExpandedLeftColumnWidthWithoutSpectrum;

        if (!animate)
        {
            ExpandedPlayerSectionGrid.BeginAnimation(FrameworkElement.WidthProperty, null);
            ExpandedPlayerSectionGrid.Width = targetWidth;
            return;
        }

        var animation = new DoubleAnimation
        {
            To = targetWidth,
            Duration = TimeSpan.FromMilliseconds(300),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
        };
        ExpandedPlayerSectionGrid.BeginAnimation(FrameworkElement.WidthProperty, animation);
    }

    private void OnSwitchToMiniPlayerRequested(object? sender, EventArgs e)
    {
        SwitchToMiniPlayer();
    }

    private void OnExitApplicationRequested(object? sender, EventArgs e)
    {
        if (!_isClosed)
        {
            SystemCommands.CloseWindow(this);
        }
    }

    /// <summary>
    /// メインウィンドウを非表示にし、ミニプレイヤーへ切り替えます
    /// </summary>
    public void SwitchToMiniPlayer()
    {
        if (_isClosed)
        {
            return;
        }

        this.Hide();
        ShowMiniPlayer();
    }

    private void UpdateShortcuts(UiSettings settings)
    {
        this.InputBindings.Clear();
        _shortcutHandler.UpdateSettings(settings);
        ApplyGlobalHotkeys(settings);
    }

    private void ApplyGlobalHotkeys(UiSettings? settings)
    {
        if (_isClosed || _globalHotkeyManager == null || !_globalHotkeyManager.IsAttached)
        {
            return;
        }

        if (settings?.EnableGlobalShortcuts == true)
        {
            _globalHotkeyManager.RegisterHotkeys(ShortcutKeyHelper.BuildGlobalHotkeyRequests(settings));
        }
        else
        {
            _globalHotkeyManager.UnregisterAll();
        }
    }

    private bool IsGlobalHotkeyRegistered(Key key, ModifierKeys modifiers)
    {
        if (_globalHotkeyManager == null)
        {
            return false;
        }

        uint virtualKey = ShortcutKeyHelper.ToVirtualKeyCode(key);
        if (virtualKey == 0)
        {
            return false;
        }

        return _globalHotkeyManager.IsRegistered(virtualKey, ShortcutKeyHelper.ToGlobalHotkeyModifiers(modifiers));
    }

    private void OnGlobalHotkeyPressed(GlobalHotkeyAction action)
    {
        if (_isClosed)
        {
            return;
        }

        ShortcutKeyHelper.TryExecuteGlobalHotkeyAction(action, DataContext as IShortcutCommandTarget);
    }

    /// <summary>
    /// トンネリングキー押下イベントでコマンドパレット操作・カスタムショートカットおよびハードウェアメディアキーを処理します
    /// </summary>
    /// <param name="e">キーイベントデータ</param>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!_isClosed && DataContext is MainViewModel vm)
        {
            Key resolvedKey = ShortcutKeyHelper.ResolveKey(e);
            CommandPaletteKeyHandlingResult paletteResult = HandleCommandPaletteKeyInput(
                resolvedKey,
                Keyboard.Modifiers,
                vm.CommandPalette,
                isImeProcessed: e.Key == Key.ImeProcessed);

            if (paletteResult == CommandPaletteKeyHandlingResult.Handled)
            {
                if (vm.CommandPalette.IsOpen
                    && ((resolvedKey == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
                        || (resolvedKey == Key.P && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))))
                {
                    CommandPaletteOverlay?.FocusSearchInput();
                }

                e.Handled = true;
                return;
            }

            if (paletteResult == CommandPaletteKeyHandlingResult.PassToTextInput)
            {
                // コマンドパレット表示中はメディア系ショートカットを発火させず文字入力を優先する
                base.OnPreviewKeyDown(e);
                return;
            }

            if (resolvedKey == Key.Escape && HandleZenModeKeyInput(
                    resolvedKey,
                    Keyboard.Modifiers,
                    vm,
                    isImeProcessed: e.Key == Key.ImeProcessed,
                    hasBlockingOverlayOrDialog: HasBlockingOverlayOrDialog()))
            {
                e.Handled = true;
                return;
            }
        }

        if (!_isClosed)
        {
            Key resolvedKey = ShortcutKeyHelper.ResolveKey(e);
            if (HandleShortcutOrWorkspaceRefreshKeyInput(
                    _shortcutHandler,
                    resolvedKey,
                    Keyboard.Modifiers,
                    DataContext as MainViewModel,
                    DataContext as IShortcutCommandTarget,
                    Keyboard.FocusedElement,
                    isRepeat: e.IsRepeat,
                    isImeProcessed: e.Key == Key.ImeProcessed,
                    hasBlockingOverlayOrDialog: (resolvedKey == Key.F5 || IsUndoRedoShortcut(resolvedKey, Keyboard.Modifiers)) && HasBlockingOverlayOrDialog()))
            {
                e.Handled = true;
                return;
            }
        }

        base.OnPreviewKeyDown(e);
    }

    /// <summary>
    /// コマンドパレット向けキー入力判定結果を表す列挙体
    /// </summary>
    internal enum CommandPaletteKeyHandlingResult
    {
        /// <summary>コマンドパレット対象外（通常ショートカット処理へ継続）</summary>
        NotHandled,

        /// <summary>コマンドパレット側で処理完了（e.Handled = true）</summary>
        Handled,

        /// <summary>コマンドパレット表示中の通常文字入力（ショートカットを抑止してテキスト入力へ通過）</summary>
        PassToTextInput
    }

    /// <summary>
    /// <c>Ctrl+K</c> / <c>Ctrl+Shift+P</c> およびパレット表示中の <c>↑</c> / <c>↓</c> / <c>Enter</c> / <c>Esc</c> とショートカット競合抑止を処理します
    /// </summary>
    /// <param name="key">解決済みキー</param>
    /// <param name="modifiers">修飾キー</param>
    /// <param name="palette">コマンドパレットViewModel</param>
    /// <param name="isImeProcessed">IME 変換処理中のキー入力（<see cref="Key.ImeProcessed"/>）かどうか</param>
    /// <returns>処理結果</returns>
    internal static CommandPaletteKeyHandlingResult HandleCommandPaletteKeyInput(
        Key key,
        ModifierKeys modifiers,
        CommandPaletteViewModel? palette,
        bool isImeProcessed = false)
    {
        if (palette == null)
        {
            return CommandPaletteKeyHandlingResult.NotHandled;
        }

        if (key == Key.K && modifiers == ModifierKeys.Control)
        {
            palette.Open(CommandPaletteMode.Search);
            return CommandPaletteKeyHandlingResult.Handled;
        }

        if (key == Key.P && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            palette.Open(CommandPaletteMode.Command);
            return CommandPaletteKeyHandlingResult.Handled;
        }

        if (!palette.IsOpen)
        {
            return CommandPaletteKeyHandlingResult.NotHandled;
        }

        if (isImeProcessed && modifiers == ModifierKeys.None)
        {
            // 日本語 IME 変換中の Enter / ↑ / ↓ / Esc を横取りせず IME 確定・候補操作へそのまま通過させる
            return CommandPaletteKeyHandlingResult.PassToTextInput;
        }

        if (modifiers == ModifierKeys.None)
        {
            switch (key)
            {
                case Key.Escape:
                    palette.Close();
                    return CommandPaletteKeyHandlingResult.Handled;
                case Key.Down:
                    palette.MoveSelectionDown();
                    return CommandPaletteKeyHandlingResult.Handled;
                case Key.Up:
                    palette.MoveSelectionUp();
                    return CommandPaletteKeyHandlingResult.Handled;
                case Key.Enter:
                    palette.ExecuteItem(palette.SelectedItem);
                    return CommandPaletteKeyHandlingResult.Handled;
            }
        }

        return CommandPaletteKeyHandlingResult.PassToTextInput;
    }

    /// <summary>
    /// フォーカスモード（Zen Mode）中の <c>Esc</c> キーによる解除判定を行います
    /// コマンドパレット・モーダルダイアログ・メニュー／ポップアップ表示中や IME 変換中の <c>Esc</c> は横取りしません
    /// </summary>
    /// <param name="key">解決済みキー</param>
    /// <param name="modifiers">修飾キー</param>
    /// <param name="viewModel">メインViewModel</param>
    /// <param name="isImeProcessed">IME 変換処理中のキー入力（<see cref="Key.ImeProcessed"/>）かどうか</param>
    /// <param name="hasBlockingOverlayOrDialog">ダイアログ・メニュー・ポップアップ等の優先モーダル要素が開いているかどうか</param>
    /// <returns>Zen Mode を解除してキーイベントを消費した場合は <c>true</c></returns>
    internal static bool HandleZenModeKeyInput(
        Key key,
        ModifierKeys modifiers,
        MainViewModel? viewModel,
        bool isImeProcessed = false,
        bool hasBlockingOverlayOrDialog = false)
    {
        if (viewModel == null || !viewModel.IsZenMode)
        {
            return false;
        }

        if (isImeProcessed || hasBlockingOverlayOrDialog)
        {
            return false;
        }

        if (viewModel.CommandPalette.IsOpen)
        {
            return false;
        }

        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            viewModel.ExitZenMode();
            return true;
        }

        return false;
    }

    /// <summary>
    /// <c>F5</c> キーによる手動画面リフレッシュの発火可否を判定し、対象条件を満たす場合はコマンドを実行します
    /// 編集可能なテキスト入力欄へのフォーカス中・IME 変換中・コマンドパレット開時・ブロッキングオーバーレイ／ダイアログ表示中は横取りしません
    /// </summary>
    /// <param name="key">解決済みキー</param>
    /// <param name="modifiers">修飾キー</param>
    /// <param name="viewModel">メインViewModel</param>
    /// <param name="focusedElement">現在キーボードフォーカスを持つ要素</param>
    /// <param name="isRepeat">キーリピートかどうか</param>
    /// <param name="isImeProcessed">IME 変換処理中のキー入力（<see cref="Key.ImeProcessed"/>）かどうか</param>
    /// <param name="hasBlockingOverlayOrDialog">ダイアログ・メニュー・ポップアップ等の優先モーダル要素が開いているかどうか</param>
    /// <returns>キーイベントを処理済みとして消費した場合は <c>true</c></returns>
    internal static bool HandleWorkspaceRefreshKeyInput(
        Key key,
        ModifierKeys modifiers,
        MainViewModel? viewModel,
        IInputElement? focusedElement,
        bool isRepeat = false,
        bool isImeProcessed = false,
        bool hasBlockingOverlayOrDialog = false)
    {
        if (viewModel == null || key != Key.F5 || modifiers != ModifierKeys.None)
        {
            return false;
        }

        if (isImeProcessed || hasBlockingOverlayOrDialog || viewModel.CommandPalette.IsOpen)
        {
            return false;
        }

        if (ShortcutKeyHelper.IsTextInputFocused(focusedElement))
        {
            return false;
        }

        if (isRepeat)
        {
            return true;
        }

        if (viewModel.RefreshWorkspaceCommand.CanExecute(null))
        {
            viewModel.RefreshWorkspaceCommand.Execute(null);
        }

        return true;
    }

    /// <summary>
    /// 指定されたキー組合せが標準の Undo / Redo ショートカット（<c>Ctrl+Z</c> / <c>Ctrl+Y</c> / <c>Ctrl+Shift+Z</c>）かどうかを判定します
    /// </summary>
    /// <param name="key">解決済みキー</param>
    /// <param name="modifiers">修飾キー</param>
    /// <returns>Undo / Redo ショートカットの場合は <see langword="true"/></returns>
    internal static bool IsUndoRedoShortcut(Key key, ModifierKeys modifiers)
    {
        return (key == Key.Z && modifiers == ModifierKeys.Control)
            || (key == Key.Y && modifiers == ModifierKeys.Control)
            || (key == Key.Z && modifiers == (ModifierKeys.Control | ModifierKeys.Shift));
    }

    /// <summary>
    /// 標準ショートカット（<c>Ctrl+Z</c> / <c>Ctrl+Y</c> / <c>Ctrl+Shift+Z</c>）による Undo / Redo の発火可否を判定して実行します
    /// 編集可能なテキスト入力欄フォーカス中・IME 変換中・コマンドパレット表示中・ブロッキングオーバーレイ／ダイアログ表示中は横取りしません
    /// </summary>
    /// <param name="key">解決済みキー</param>
    /// <param name="modifiers">修飾キー</param>
    /// <param name="viewModel">メインViewModel</param>
    /// <param name="focusedElement">現在キーボードフォーカスを持つ要素</param>
    /// <param name="isRepeat">キーリピートかどうか</param>
    /// <param name="isImeProcessed">IME 変換処理中かどうか</param>
    /// <param name="hasBlockingOverlayOrDialog">ダイアログ・メニュー・ポップアップ等の優先モーダル要素が開いているかどうか</param>
    /// <returns>キーイベントを処理済みとして消費した場合は <see langword="true"/></returns>
    internal static bool HandleUndoRedoKeyInput(
        Key key,
        ModifierKeys modifiers,
        MainViewModel? viewModel,
        IInputElement? focusedElement,
        bool isRepeat = false,
        bool isImeProcessed = false,
        bool hasBlockingOverlayOrDialog = false)
    {
        if (viewModel == null || !IsUndoRedoShortcut(key, modifiers))
        {
            return false;
        }

        if (isImeProcessed || hasBlockingOverlayOrDialog || viewModel.CommandPalette.IsOpen)
        {
            return false;
        }

        if (ShortcutKeyHelper.IsTextInputFocused(focusedElement))
        {
            return false;
        }

        bool isUndo = key == Key.Z && modifiers == ModifierKeys.Control;
        ICommand command = isUndo ? viewModel.UndoCommand : viewModel.RedoCommand;
        if (!command.CanExecute(null))
        {
            return false;
        }

        if (isRepeat)
        {
            return true;
        }

        command.Execute(null);
        return true;
    }

    /// <summary>
    /// カスタムショートカット優先・未割り当て時の <c>Ctrl+Z/Y</c> Undo/Redo・<c>F5</c> 手動画面リフレッシュ評価順を統合判定します
    /// </summary>
    /// <param name="shortcutHandler">カスタムショートカットハンドラ</param>
    /// <param name="key">解決済みキー</param>
    /// <param name="modifiers">修飾キー</param>
    /// <param name="viewModel">メインViewModel</param>
    /// <param name="shortcutTarget">カスタムショートカットのコマンド実行先</param>
    /// <param name="focusedElement">現在キーボードフォーカスを持つ要素</param>
    /// <param name="isRepeat">キーリピートかどうか</param>
    /// <param name="isImeProcessed">IME 変換処理中かどうか</param>
    /// <param name="hasBlockingOverlayOrDialog">ブロッキングオーバーレイ／ダイアログ表示中かどうか</param>
    /// <returns>カスタムショートカット・Undo/Redo・画面リフレッシュにより消費された場合は <c>true</c></returns>
    internal static bool HandleShortcutOrWorkspaceRefreshKeyInput(
        WindowShortcutHandler shortcutHandler,
        Key key,
        ModifierKeys modifiers,
        MainViewModel? viewModel,
        IShortcutCommandTarget? shortcutTarget,
        IInputElement? focusedElement,
        bool isRepeat = false,
        bool isImeProcessed = false,
        bool hasBlockingOverlayOrDialog = false)
    {
        ArgumentNullException.ThrowIfNull(shortcutHandler);

        if (shortcutHandler.HandleKeyInput(key, modifiers, isRepeat, shortcutTarget ?? viewModel, focusedElement))
        {
            return true;
        }

        if (HandleUndoRedoKeyInput(
            key,
            modifiers,
            viewModel,
            focusedElement,
            isRepeat: isRepeat,
            isImeProcessed: isImeProcessed,
            hasBlockingOverlayOrDialog: hasBlockingOverlayOrDialog))
        {
            return true;
        }

        return HandleWorkspaceRefreshKeyInput(
            key,
            modifiers,
            viewModel,
            focusedElement,
            isRepeat: isRepeat,
            isImeProcessed: isImeProcessed,
            hasBlockingOverlayOrDialog: hasBlockingOverlayOrDialog);
    }

    /// <summary>
    /// 指定されたフォーカス要素がインライン編集中の入力欄（例: LRC エディタ行編集）かどうかを判定します
    /// </summary>
    /// <param name="focused">現在キーボードフォーカスを持つ要素</param>
    /// <returns>インライン編集中で <c>Esc</c> キャンセルを優先すべき場合は <c>true</c></returns>
    internal static bool IsInlineEditFocused(DependencyObject? focused)
    {
        DependencyObject? current = focused;
        while (current != null)
        {
            if (current is TextBox { DataContext: LrcPreviewLineViewModel { IsEditing: true } })
            {
                return true;
            }

            if (current is Visual or System.Windows.Media.Media3D.Visual3D)
            {
                current = VisualTreeHelper.GetParent(current);
            }
            else
            {
                current = LogicalTreeHelper.GetParent(current);
            }
        }

        return false;
    }

    private bool HasBlockingOverlayOrDialog()
    {
        if (System.Windows.Application.Current != null)
        {
            foreach (Window window in System.Windows.Application.Current.Windows)
            {
                if (!ReferenceEquals(window, this) && window.IsVisible)
                {
                    return true;
                }
            }
        }

        if (TitleBar?.FindName("HeaderMenuBar") is Menu headerMenu)
        {
            foreach (object item in headerMenu.Items)
            {
                if (item is MenuItem menuItem && menuItem.IsSubmenuOpen)
                {
                    return true;
                }
            }
        }

        if (Keyboard.FocusedElement is DependencyObject focused)
        {
            if (IsInlineEditFocused(focused))
            {
                return true;
            }

            DependencyObject? current = focused;
            while (current != null)
            {
                if (IsBlockingOverlayFocusElement(current))
                {
                    return true;
                }

                if (current is Visual or System.Windows.Media.Media3D.Visual3D)
                {
                    current = VisualTreeHelper.GetParent(current);
                }
                else
                {
                    current = LogicalTreeHelper.GetParent(current);
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 指定した要素が `Esc` による Zen Mode 解除や `F5` によるリフレッシュより優先すべきオーバーレイ／開状態コントロールかどうかを判定します。
    /// </summary>
    /// <param name="element">判定対象の要素。</param>
    /// <returns>優先オーバーレイまたは開状態のヘルプ／コンボボックスである場合は <c>true</c>。</returns>
    internal static bool IsBlockingOverlayFocusElement(DependencyObject element)
    {
        return element is MenuBase or Popup
            || element is HelpInfoButton { IsChecked: true }
            || element is ComboBox { IsDropDownOpen: true };
    }

    /// <summary>
    /// ウィンドウハンドル初期化時にWin32メッセージフックを登録します
    /// </summary>
    /// <param name="e">イベントデータ</param>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwndSource = HwndSource.FromVisual(this) as HwndSource
            ?? HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _hwndSource?.AddHook(WndProc);

        if (_hwndSource != null && _globalHotkeyManager != null)
        {
            _globalHotkeyManager.Attach(_hwndSource.Handle);
            if (!_isGlobalHotkeySubscribed)
            {
                _globalHotkeyManager.HotkeyPressed += OnGlobalHotkeyPressed;
                _isGlobalHotkeySubscribed = true;
            }

            ApplyGlobalHotkeys(_uiSettingsService.LoadSettings());
        }
    }

    /// <summary>
    /// <see cref="WM_DEVICECHANGE"/> の <paramref name="wParam"/> が監視対象のデバイス着脱イベントかどうかを判定します
    /// </summary>
    /// <param name="wParam">Win32 メッセージの wParam 値</param>
    /// <returns>監視対象の着脱イベントの場合は <c>true</c>、それ以外は <c>false</c></returns>
    internal static bool IsRelevantDeviceChangeEvent(IntPtr wParam)
    {
        int eventType = unchecked((int)wParam.ToInt64());
        return eventType == DBT_DEVICEARRIVAL
            || eventType == DBT_DEVICEREMOVECOMPLETE
            || eventType == DBT_DEVNODES_CHANGED;
    }

    /// <summary>
    /// Win32 ウィンドウメッセージを処理します（メディアキー・デバイス着脱通知・ミニプレイヤー復帰）
    /// </summary>
    /// <param name="hwnd">ウィンドウハンドル</param>
    /// <param name="msg">メッセージ識別子</param>
    /// <param name="wParam">メッセージパラメータ（wParam）</param>
    /// <param name="lParam">メッセージパラメータ（lParam）</param>
    /// <param name="handled">処理済みフラグ</param>
    /// <returns>メッセージ処理結果</returns>
    internal IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_isClosed)
        {
            return IntPtr.Zero;
        }

        if (msg == IGlobalHotkeyManager.WmHotkey)
        {
            if (_globalHotkeyManager?.HandleWindowMessage(msg, wParam) == true)
            {
                handled = true;
            }

            return IntPtr.Zero;
        }

        if (msg == ShortcutKeyHelper.WM_APPCOMMAND)
        {
            if (_shortcutHandler.HandleAppCommand(lParam, DataContext as IShortcutCommandTarget))
            {
                handled = true;
                return new IntPtr(1);
            }

            return IntPtr.Zero;
        }

        if (msg == WM_DEVICECHANGE)
        {
            if (IsRelevantDeviceChangeEvent(wParam))
            {
                (DataContext as MainViewModel ?? _subscribedViewModel)?.NotifyDeviceChange();
            }

            return IntPtr.Zero;
        }

        if (_isRestoringFromMiniPlayer)
        {
            return IntPtr.Zero;
        }

        bool isMiniPlayerMode = _miniPlayer != null || this.Visibility != Visibility.Visible;
        if (!isMiniPlayerMode)
        {
            return IntPtr.Zero;
        }

        if (msg == WM_SYSCOMMAND)
        {
            int command = unchecked((int)wParam.ToInt64()) & SYSCOMMAND_MASK;
            if (command == SC_RESTORE || command == SC_MAXIMIZE)
            {
                // OSによる非表示MainWindowの直接復元（黒画面化）を抑止し、WPF正規フローで復帰する
                handled = true;
                RequestRestoreFromMiniPlayer();
            }
        }
        else if (msg == WM_SHOWWINDOW && wParam != IntPtr.Zero)
        {
            // OSがWin32レベルで非表示MainWindowを再表示した場合もWPF可視状態と描画を同期しミニプレイヤーを閉じる
            RequestRestoreFromMiniPlayer();
        }
        else if (msg == WM_SIZE)
        {
            int sizeType = unchecked((int)wParam.ToInt64());
            if (sizeType == SIZE_RESTORED || sizeType == SIZE_MAXIMIZED)
            {
                RequestRestoreFromMiniPlayer();
            }
        }

        return IntPtr.Zero;
    }

    private void RequestRestoreFromMiniPlayer()
    {
        if (_isClosed || _isRestoringFromMiniPlayer)
        {
            return;
        }

        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
        {
            if (!_isClosed)
            {
                RestoreFromMiniPlayer();
            }
        }));
    }

    /// <summary>
    /// 指定されたウィンドウを非表示（<see cref="Visibility.Hidden"/>）のまま HWND を確定し、<c>SourceInitialized</c> を発火させます
    /// </summary>
    /// <param name="window">HWND を確定する対象ウィンドウ</param>
    /// <returns>確定した Win32 ウィンドウハンドル</returns>
    internal static IntPtr EnsureHiddenWindowHandle(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.Visibility = Visibility.Hidden;
        return new WindowInteropHelper(window).EnsureHandle();
    }

    /// <summary>
    /// メインウィンドウを通常表示せず非表示のまま初期化し、直ちにミニプレイヤー状態で起動します
    /// </summary>
    public void StartInMiniPlayerMode()
    {
        if (_isClosed)
        {
            return;
        }

        _suppressStartMinimized = true;
        EnsureViewModelSubscriptions();
        EnsureHiddenWindowHandle(this);
        ShowMiniPlayer();
    }

    /// <summary>
    /// 「起動時に最小化」設定を抑止し、通常のメインウィンドウとして初回表示します
    /// </summary>
    public void StartInNormalMode()
    {
        if (_isClosed)
        {
            return;
        }

        _suppressStartMinimized = true;
        this.Show();
    }

    private void ShowMiniPlayer()
    {
        if (_miniPlayer == null)
        {
            _miniPlayer = new MiniPlayerWindow(_uiSettingsService);
            _miniPlayer.DataContext = this.DataContext;
            _miniPlayer.Closed += (_, _) => _miniPlayer = null;
        }

        _miniPlayer.Show();
        _miniPlayer.Activate();
    }

    /// <summary>
    /// ミニプレイヤー表示状態からメインウィンドウを正常に復帰させ、ミニプレイヤーを閉じます
    /// </summary>
    public void RestoreFromMiniPlayer()
    {
        if (_isClosed || _isRestoringFromMiniPlayer)
        {
            return;
        }

        _isRestoringFromMiniPlayer = true;
        try
        {
            var miniPlayer = _miniPlayer;
            _miniPlayer = null;
            if (miniPlayer != null)
            {
                miniPlayer.Close();
            }

            if (this.Visibility != Visibility.Visible)
            {
                this.Show();
            }

            if (this.WindowState == WindowState.Minimized)
            {
                this.WindowState = WindowState.Normal;
            }

            this.Activate();
            ForceRedrawWindow();
        }
        finally
        {
            _isRestoringFromMiniPlayer = false;
        }
    }

    private void ForceRedrawWindow()
    {
        this.InvalidateVisual();
        this.UpdateLayout();

        if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
            {
                if (_isClosed)
                {
                    return;
                }

                if (this.Visibility != Visibility.Visible && _miniPlayer == null)
                {
                    this.Show();
                }

                this.InvalidateVisual();
                this.UpdateLayout();
            }));
        }
    }

    /// <summary>
    /// 最小化時にコンパクトプレイヤー（ミニプレイヤー）を表示すべきかどうかを判定します
    /// </summary>
    /// <param name="settings">UI 設定（null の場合は既定動作として表示する）</param>
    /// <returns>コンパクトプレイヤーを表示する場合は true、OS標準のタスクバー最小化を維持する場合は false</returns>
    public static bool ShouldShowMiniPlayerOnMinimize(UiSettings? settings) =>
        settings?.DisableMiniPlayerOnMinimize != true;

    /// <summary>
    /// ウィンドウの状態が変更された際の処理を行います
    /// </summary>
    /// <param name="e">イベントデータ</param>
    protected override void OnStateChanged(System.EventArgs e)
    {
        base.OnStateChanged(e);

        if (_isClosed || _isRestoringFromMiniPlayer)
        {
            return;
        }

        if (this.WindowState == WindowState.Minimized)
        {
            if (!ShouldShowMiniPlayerOnMinimize(_uiSettingsService.LoadSettings()))
            {
                return;
            }

            this.Hide();
            ShowMiniPlayer();
        }
        else if (_miniPlayer != null)
        {
            RestoreFromMiniPlayer();
        }
        else if (this.WindowState == WindowState.Normal || this.WindowState == WindowState.Maximized)
        {
            ForceRedrawWindow();
        }
    }

    /// <summary>
    /// アプリ終了確認ダイアログを表示する必要があるかどうか、および表示する確認メッセージを解決します
    /// </summary>
    /// <param name="isTransferring">機器へのデータ転送が進行中か</param>
    /// <param name="hasUnsavedLrcEdits">LRC 自動生成画面に未保存の生成結果または編集が存在するか</param>
    /// <param name="isLrcGenerating">LRC 自動生成処理が進行中か</param>
    /// <param name="isLrcModelDownloading">Whisper モデルのダウンロード処理が進行中か</param>
    /// <returns>確認不要の場合は <see langword="null"/>、確認が必要な場合はダイアログ本文メッセージ</returns>
    internal static string? BuildClosingConfirmationMessage(
        bool isTransferring,
        bool hasUnsavedLrcEdits,
        bool isLrcGenerating = false,
        bool isLrcModelDownloading = false)
    {
        var activeReasons = new System.Collections.Generic.List<string>(4);
        if (isTransferring)
        {
            activeReasons.Add("・機器へのデータ転送中");
        }

        if (isLrcGenerating)
        {
            activeReasons.Add("・LRC 自動生成中");
        }

        if (isLrcModelDownloading)
        {
            activeReasons.Add("・Whisper モデルダウンロード中");
        }

        if (hasUnsavedLrcEdits)
        {
            activeReasons.Add("・未保存の LRC 生成結果・編集内容あり");
        }

        if (activeReasons.Count == 0)
        {
            return null;
        }

        if (activeReasons.Count == 1)
        {
            if (isTransferring)
            {
                return "現在データ転送中です。本当にアプリを終了してよろしいですか？\n（終了すると転送が中断されます）";
            }

            if (isLrcGenerating)
            {
                return "現在 LRC を自動生成中です。本当にアプリを終了してよろしいですか？\n（終了すると生成処理が中断されます）";
            }

            if (isLrcModelDownloading)
            {
                return "現在 Whisper モデルをダウンロード中です。本当にアプリを終了してよろしいですか？\n（終了するとダウンロードが中断されます）";
            }

            return "未保存の LRC 生成結果・編集内容があります。本当にアプリを終了してよろしいですか？\n（終了すると未保存の LRC 内容は破棄されます）";
        }

        bool hasRunningOperation = isTransferring || isLrcGenerating || isLrcModelDownloading;
        string impactNote = hasRunningOperation && hasUnsavedLrcEdits
            ? "（終了すると進行中の処理が中断され、未保存の LRC 内容は破棄されます）"
            : "（終了すると進行中の処理が中断されます）";

        return $"以下の処理または未保存データがあります。本当にアプリを終了してよろしいですか？\n{string.Join("\n", activeReasons)}\n{impactNote}";
    }

    /// <summary>
    /// アプリ終了前の確認ガードを実行し、終了を許可する場合は <see langword="true"/>、キャンセルする場合は <see langword="false"/> を返します
    /// </summary>
    /// <param name="isTransferring">機器へのデータ転送が進行中か</param>
    /// <param name="hasUnsavedLrcEdits">LRC 自動生成画面に未保存の生成結果または編集が存在するか</param>
    /// <param name="dialogService">確認ダイアログ表示サービス</param>
    /// <param name="cancelTransferAction">終了確定時に進行中の転送をキャンセルするコールバック</param>
    /// <param name="isLrcGenerating">LRC 自動生成処理が進行中か</param>
    /// <param name="isLrcModelDownloading">Whisper モデルのダウンロード処理が進行中か</param>
    /// <param name="cancelLrcOperationAction">終了確定時に進行中の LRC 生成・モデルダウンロードをキャンセルするコールバック</param>
    /// <returns>終了を許可する場合は <see langword="true"/>、終了をキャンセルする場合は <see langword="false"/></returns>
    internal static bool ConfirmClosing(
        bool isTransferring,
        bool hasUnsavedLrcEdits,
        IDialogService dialogService,
        Action? cancelTransferAction = null,
        bool isLrcGenerating = false,
        bool isLrcModelDownloading = false,
        Action? cancelLrcOperationAction = null)
    {
        string? message = BuildClosingConfirmationMessage(
            isTransferring,
            hasUnsavedLrcEdits,
            isLrcGenerating,
            isLrcModelDownloading);
        if (message is null)
        {
            return true;
        }

        bool shouldExit = dialogService.ShowConfirmation(
            message,
            "終了確認",
            DialogIcon.Warning,
            DialogButtons.YesNo,
            isDestructive: true);
        if (!shouldExit)
        {
            return false;
        }

        if (isTransferring)
        {
            cancelTransferAction?.Invoke();
        }

        if (isLrcGenerating || isLrcModelDownloading)
        {
            cancelLrcOperationAction?.Invoke();
        }

        return true;
    }

    /// <summary>
    /// ウィンドウが閉じられようとしている際の処理を行います
    /// </summary>
    /// <param name="e">キャンセル可能なイベントデータ</param>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            bool isTransferring = vm.DeviceBrowser.IsTransferring;
            bool hasUnsavedLrcChanges = vm.LrcGenerator?.HasUnsavedLrcChanges == true;
            bool isLrcGenerating = vm.LrcGenerator?.IsGenerating == true;
            bool isLrcModelDownloading = vm.LrcGenerator?.IsModelDownloading == true;
            if (!ConfirmClosing(
                isTransferring,
                hasUnsavedLrcChanges,
                _dialogService,
                () => vm.DeviceBrowser.CancelTransfer(suppressResultDialog: true),
                isLrcGenerating,
                isLrcModelDownloading,
                () => vm.LrcGenerator?.CancelActiveOperation()))
            {
                e.Cancel = true;
                return;
            }
        }

        base.OnClosing(e);
    }

    /// <summary>
    /// ウィンドウが閉じられた際の処理を行います
    /// ViewModelのクリーンアップを行います
    /// </summary>
    /// <param name="e">イベントデータ</param>
    protected override void OnClosed(System.EventArgs e)
    {
        _isClosed = true;
        DetachSeekSliderHandlers();
        _seekSliderController.ResetOnClose(CancelSeekDrag);
        DetachSettingsUpdatedHandler();

        if (_globalHotkeyManager != null)
        {
            if (_isGlobalHotkeySubscribed)
            {
                _globalHotkeyManager.HotkeyPressed -= OnGlobalHotkeyPressed;
                _isGlobalHotkeySubscribed = false;
            }

            _globalHotkeyManager.Dispose();
        }

        if (_hwndSource != null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        var miniPlayer = _miniPlayer;
        _miniPlayer = null;
        miniPlayer?.Close();

        LeftViewHost?.ClearCache();

        base.OnClosed(e);
        (DataContext as MainViewModel)?.Cleanup();
    }

    private void AttachSeekSliderHandlers()
    {
        AttachSeekSliderHandler(TopSeekSlider);
        AttachSeekSliderHandler(NowPlayingSeekSlider);
        AttachSeekSliderHandler(CompactSeekSlider);
    }

    private void AttachSeekSliderHandler(Slider? slider)
    {
        if (slider == null)
        {
            return;
        }

        SeekSliderInteractionController.AttachClickHandlers(
            slider,
            Slider_PreviewMouseLeftButtonDown,
            Slider_PreviewMouseLeftButtonUp);
    }

    private void DetachSeekSliderHandlers()
    {
        DetachSeekSliderHandler(TopSeekSlider);
        DetachSeekSliderHandler(NowPlayingSeekSlider);
        DetachSeekSliderHandler(CompactSeekSlider);
    }

    private void DetachSeekSliderHandler(Slider? slider)
    {
        if (slider == null)
        {
            return;
        }

        slider.RemoveHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(Slider_DragStarted));
        slider.RemoveHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(Slider_DragCompleted));
        SeekSliderInteractionController.DetachClickHandlers(
            slider,
            Slider_PreviewMouseLeftButtonDown,
            Slider_PreviewMouseLeftButtonUp);
        slider.LostMouseCapture -= Slider_LostMouseCapture;
        slider.MouseLeave -= Slider_MouseLeave;
    }

    private void BeginSeekDrag()
    {
        var vm = DataContext as MainViewModel;
        if (vm != null)
        {
            vm.IsDraggingProgress = true;
            if (vm.PlayerControl != null)
            {
                vm.PlayerControl.StartDragging();
            }
            else
            {
                vm.AudioService.PauseForSeek(); // シーク中は再生を一時停止する
            }
        }
    }

    private void CompleteSeekDrag(double? finalProgress)
    {
        var vm = DataContext as MainViewModel;
        if (vm != null)
        {
            if (vm.PlayerControl != null)
            {
                vm.PlayerControl.StopDragging(finalProgress);
                vm.IsDraggingProgress = false;
            }
            else
            {
                if (finalProgress.HasValue)
                {
                    vm.Seek(finalProgress.Value);
                }

                vm.IsDraggingProgress = false;
                vm.AudioService.ResumeAfterSeek(); // シーク後に再生を再開する
            }
        }
    }

    private void CancelSeekDrag()
    {
        var vm = DataContext as MainViewModel;
        if (vm != null)
        {
            if (vm.PlayerControl != null)
            {
                vm.PlayerControl.CancelDragging();
                vm.IsDraggingProgress = false;
            }
            else
            {
                vm.IsDraggingProgress = false;
                vm.AudioService.ResumeAfterSeek();
            }
        }
    }

    /// <summary>
    /// スライダーのドラッグ開始時のイベントハンドラ
    /// 再生を一時停止します
    /// </summary>
    private void Slider_DragStarted(object sender, DragStartedEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        _seekSliderController.OnDragStarted(BeginSeekDrag);
    }

    /// <summary>
    /// スライダーのドラッグ終了時のイベントハンドラ
    /// 最終位置へ 1 回だけシークしてから再生を再開します
    /// </summary>
    private void Slider_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_isClosed)
        {
            _seekSliderController.ResetOnClose(CancelSeekDrag);
            return;
        }

        double? finalProgress = sender is Slider slider ? slider.Value : null;
        _seekSliderController.OnDragCompleted(() => CompleteSeekDrag(finalProgress));
    }

    private void Slider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        _seekSliderController.OnPreviewMouseLeftButtonDown(sender as Slider);
    }

    private void Slider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isClosed)
        {
            return;
        }

        _seekSliderController.OnPreviewMouseLeftButtonUp(sender as Slider, value =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.Seek(value);
            }
        });
    }

    private void Slider_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _seekSliderController.OnLostMouseCapture(sender as Slider);
    }

    private void Slider_MouseLeave(object sender, MouseEventArgs e)
    {
        _seekSliderController.OnMouseLeave(sender as Slider, Mouse.LeftButton == MouseButtonState.Released);
    }

    /// <summary>
    /// タイトルバーの最小化要求時の処理を行います
    /// </summary>
    private void TitleBar_MinimizeRequested(object? sender, EventArgs e)
    {
        SystemCommands.MinimizeWindow(this);
    }

    /// <summary>
    /// タイトルバーの最大化/元に戻す要求時の処理を行います
    /// </summary>
    private void TitleBar_MaximizeRestoreRequested(object? sender, EventArgs e)
    {
        if (this.WindowState == WindowState.Maximized)
        {
            SystemCommands.RestoreWindow(this);
        }
        else
        {
            SystemCommands.MaximizeWindow(this);
        }
    }

    /// <summary>
    /// タイトルバーの閉じる要求時の処理を行います
    /// </summary>
    private void TitleBar_CloseRequested(object? sender, EventArgs e)
    {
        SystemCommands.CloseWindow(this);
    }
}
