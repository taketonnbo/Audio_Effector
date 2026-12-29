using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Application.Ports;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="PlayQueueSidePanel"/> のヘッダーおよび各行アクションボタンの UIA AutomationProperties.Name 露出を検証するテストクラス。
/// </summary>
[Trait("Category", "Integration")]
[Collection(AppServiceProviderTestGroup.Name)]
public sealed class PlayQueueSidePanelTests
{
    /// <summary>
    /// 初期表示（再生リストタブ）のクリアボタン・閉じるボタン・キュー行削除ボタンおよび履歴タブの履歴行削除ボタンに
    /// 期待する AutomationProperties.Name と UIA 名が露出することを検証します。
    /// </summary>
    [Fact]
    public void PlayQueueSidePanel_主要操作ボタン_初期表示と履歴行にAutomationPropertiesNameとUIA名が露出すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var converterResources = WpfStaTestHelper.EnsureAppConverterResources();
            var app = WpfStaTestHelper.EnsureApplication();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/DarkTheme.xaml");
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            var iconsDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/Icons.xaml");

            app.Resources.MergedDictionaries.Add(themeDict);
            app.Resources.MergedDictionaries.Add(commonStylesDict);
            app.Resources.MergedDictionaries.Add(iconsDict);

            var sampleTrack = new Track(
                TrackId.New(),
                AudioPath.Create(@"C:\music\sample.flac"),
                "Sample Track",
                "Sample Artist",
                "Sample Album",
                TimeSpan.FromMinutes(3));

            var vm = new PlayQueueTestViewModel(sampleTrack);
            Window? hostWindow = null;

            try
            {
                var sut = new PlayQueueSidePanel
                {
                    DataContext = vm,
                    Visibility = Visibility.Visible,
                    IsHitTestVisible = true
                };

                hostWindow = new Window
                {
                    Width = 400,
                    Height = 600,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Opacity = 0,
                    Content = sut
                };

                // Act 1: 再生リストタブ表示
                hostWindow.Show();
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();

                var clearButton = Assert.IsType<Button>(sut.FindName("ClearQueueOrHistoryButton"));
                Assert.Equal("再生キューをすべてクリア", AutomationProperties.GetName(clearButton));
                Assert.Equal("再生キューをすべてクリア", new ButtonAutomationPeer(clearButton).GetName());

                var allButtonsTab0 = new List<Button>();
                CollectVisualChildren(sut, allButtonsTab0);

                var closeButton = Assert.Single(allButtonsTab0, b => string.Equals(AutomationProperties.GetName(b), "再生キューを閉じる", StringComparison.Ordinal));
                Assert.Equal("再生キューを閉じる", new ButtonAutomationPeer(closeButton).GetName());

                var removeFromQueueButton = Assert.Single(allButtonsTab0, b => string.Equals(AutomationProperties.GetName(b), "キューから削除", StringComparison.Ordinal));
                Assert.Equal("キューから削除", new ButtonAutomationPeer(removeFromQueueButton).GetName());

                // Act 2: 履歴タブへ切替
                vm.SelectedQueueTabIndex = 1;
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();

                // Assert 2: 履歴削除ボタンにも UIA 名が露出すること
                var allButtonsTab1 = new List<Button>();
                CollectVisualChildren(sut, allButtonsTab1);

                var removeFromHistoryButton = Assert.Single(allButtonsTab1, b => string.Equals(AutomationProperties.GetName(b), "履歴から削除", StringComparison.Ordinal));
                Assert.Equal("履歴から削除", new ButtonAutomationPeer(removeFromHistoryButton).GetName());
            }
            finally
            {
                hostWindow?.Close();
                app.Resources.MergedDictionaries.Remove(iconsDict);
                app.Resources.MergedDictionaries.Remove(commonStylesDict);
                app.Resources.MergedDictionaries.Remove(themeDict);
            }
        });
    }

    /// <summary>
    /// 実 <see cref="MainViewModel"/> を <see cref="FrameworkElement.DataContext"/> に注入した状態で
    /// <see cref="MainViewModel.SelectedQueueTabIndex"/> を 0 → 1 → 0 へ切り替えた際、
    /// クリアボタンの AutomationProperties.Name と UIA 名が
    /// 「再生キューをすべてクリア」→「再生履歴をすべてクリア」→「再生キューをすべてクリア」へ即時追従することを検証します。
    /// </summary>
    [Fact]
    public void PlayQueueSidePanel_クリアボタン_実MainViewModelのタブ切替に追従してUIA名が切り替わること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_PlayQueueUia_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            IServiceProvider? previousProvider = App.ServiceProvider;

            using var converterResources = WpfStaTestHelper.EnsureAppConverterResources();
            var app = WpfStaTestHelper.EnsureApplication();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/DarkTheme.xaml");
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            var iconsDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/Icons.xaml");

            app.Resources.MergedDictionaries.Add(themeDict);
            app.Resources.MergedDictionaries.Add(commonStylesDict);
            app.Resources.MergedDictionaries.Add(iconsDict);

            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
            var uiSettingsMock = new Mock<IUiSettingsService>();
            uiSettingsMock.Setup(s => s.LoadSettings()).Returns(new UiSettings());

            var dataDirMock = new Mock<IDataDirectoryProvider>();
            dataDirMock.Setup(d => d.DataDirectory).Returns(tempDir);
            dataDirMock.Setup(d => d.DefaultDataDirectory).Returns(tempDir);
            dataDirMock.Setup(d => d.GetFilePath(It.IsAny<string>())).Returns<string>(name => Path.Combine(tempDir, name));

            var audioServiceMock = new Mock<IAudioService>();
            audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
            audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

            var trackRepoMock = new Mock<ITrackRepository>();
            trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
            var favoriteRepoMock = new Mock<IFavoriteRepository>();
            favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
            var recentRepoMock = new Mock<IRecentTrackRepository>();
            recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<RecentTrackEntry>());
            var statsRepoMock = new Mock<IListeningStatsRepository>();
            statsRepoMock.Setup(r => r.GetAllTrackStatsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<TrackListeningStat>());
            statsRepoMock.Setup(r => r.GetPlayRecordsAsync(It.IsAny<StatsDateRange?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<TrackPlayRecord>());
            var playlistRepoMock = new Mock<IPlaylistRepository>();
            playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<UserPlaylist>());
            var tagRepoMock = new Mock<ITagRepository>();
            tagRepoMock.Setup(r => r.GetAllTagAssignmentsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<TrackId, IReadOnlyList<TagName>>());
            tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<TagName>());

            using var toastService = new FakeToastService();
            var eventBus = new InMemoryEventBus();
            var libraryService = new LibraryApplicationService(
                trackRepoMock.Object,
                favoriteRepoMock.Object,
                new TagLibMetadataExtractor(),
                eventBus);
            var lyricsService = new LyricsApplicationService(new Mock<ILyricsProvider>().Object, eventBus);
            var playlistService = new PlaylistApplicationService(playlistRepoMock.Object, trackRepoMock.Object, eventBus, favoriteRepoMock.Object);
            var smartTagsService = new SmartTagsApplicationService(tagRepoMock.Object);
            var audioAppService = AudioApplicationServiceFactory.CreateForAudioService(audioServiceMock.Object, eventBus);
            using var playlistViewModel = new PlaylistViewModel(playlistService, libraryService, audioServiceMock.Object, eventBus, new FakeDialogService(), toastService);
            var uiDispatcher = new DispatcherUiDispatcherStub(Dispatcher.CurrentDispatcher);

            var services = new ServiceCollection();
            services.AddSingleton<IEventBus>(eventBus);
            services.AddSingleton<IUiDispatcher>(uiDispatcher);
            services.AddSingleton(dataDirMock.Object);
            services.AddSingleton<IToastService>(toastService);
            services.AddSingleton(settingsMock.Object);
            services.AddSingleton(uiSettingsMock.Object);
            services.AddSingleton(audioServiceMock.Object);
            services.AddSingleton(audioAppService);
            services.AddSingleton(new Mock<IAudioEngine>().Object);
            services.AddSingleton(statsRepoMock.Object);
            services.AddSingleton(recentRepoMock.Object);
            services.AddSingleton(playlistRepoMock.Object);
            services.AddSingleton(tagRepoMock.Object);
            services.AddSingleton(playlistService);
            services.AddSingleton(playlistViewModel);
            services.AddSingleton(smartTagsService);
            services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
            services.AddSingleton(libraryService);
            services.AddSingleton(lyricsService);
            services.AddSingleton<ListeningStatsApplicationService>();
            services.AddSingleton<PlayerControlViewModel>();

            using var provider = services.BuildServiceProvider();
            Window? hostWindow = null;

            try
            {
                App.ServiceProvider = provider;
                using var vm = new MainViewModel();
                if (vm.Playlist != null)
                {
                    WpfStaTestHelper.WaitForTaskWithDispatcherPump(
                        vm.Playlist.EnsurePlaylistsLoadedAsync(),
                        TimeSpan.FromSeconds(5));
                }

                vm.IsPlayQueuePanelOpen = true;
                var sut = new PlayQueueSidePanel
                {
                    DataContext = vm
                };

                hostWindow = new Window
                {
                    Width = 400,
                    Height = 600,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Opacity = 0,
                    Content = sut
                };

                try
                {
                    // Act 1: 初期表示（タブ 0: 再生リスト）
                    hostWindow.Show();
                    hostWindow.UpdateLayout();
                    WpfStaTestHelper.FlushDispatcher();

                    var clearButton = Assert.IsType<Button>(sut.FindName("ClearQueueOrHistoryButton"));
                    Assert.Equal("再生キューをすべてクリア", AutomationProperties.GetName(clearButton));
                    Assert.Equal("再生キューをすべてクリア", new ButtonAutomationPeer(clearButton).GetName());

                    // Act 2: 履歴タブ（タブ 1）へ切替
                    vm.SelectedQueueTabIndex = 1;
                    hostWindow.UpdateLayout();
                    WpfStaTestHelper.FlushDispatcher();

                    // Assert 2
                    Assert.Equal("再生履歴をすべてクリア", AutomationProperties.GetName(clearButton));
                    Assert.Equal("再生履歴をすべてクリア", new ButtonAutomationPeer(clearButton).GetName());

                    // Act 3: 再生リストタブ（タブ 0）へ復帰
                    vm.SelectedQueueTabIndex = 0;
                    hostWindow.UpdateLayout();
                    WpfStaTestHelper.FlushDispatcher();

                    // Assert 3
                    Assert.Equal("再生キューをすべてクリア", AutomationProperties.GetName(clearButton));
                    Assert.Equal("再生キューをすべてクリア", new ButtonAutomationPeer(clearButton).GetName());
                }
                finally
                {
                    hostWindow?.Close();
                    hostWindow = null;
                }
            }
            finally
            {
                hostWindow?.Close();
                app.Resources.MergedDictionaries.Remove(iconsDict);
                app.Resources.MergedDictionaries.Remove(commonStylesDict);
                app.Resources.MergedDictionaries.Remove(themeDict);
                App.ServiceProvider = previousProvider;
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        });
    }

    /// <summary>
    /// タブインデックスに応じてクリアボタンの UIA 名が「再生キューをすべてクリア」／「再生履歴をすべてクリア」へ切り替わることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0, "再生キューをすべてクリア")]
    [InlineData(1, "再生履歴をすべてクリア")]
    public void ResolveClearButtonAutomationName_タブインデックス指定時_対応するUIA名を返すこと(int tabIndex, string expectedName)
    {
        // Act
        string actual = PlayQueueSidePanel.ResolveClearButtonAutomationName(tabIndex);

        // Assert
        Assert.Equal(expectedName, actual);
    }

    /// <summary>
    /// Light / Dark 両テーマ適用時、再生キューパネルのヘッダーアイコン／タイトル、
    /// 選択中タブ文字・カウント・下端インジケーター、および「予約をクリア」ボタンの描画色が
    /// テーマ連動の NeonCyanBrush（Light: #0078D7 / Dark: #00FFFF）に解決されることを検証します。
    /// （Issue #1245 再発防止）
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/LightTheme.xaml", 0x00, 0x78, 0xD7)]
    [InlineData("Presentation/Themes/DarkTheme.xaml", 0x00, 0xFF, 0xFF)]
    public void PlayQueueSidePanel_テーマ適用時_ヘッダーとタブと予約クリアがテーマ連動のアクセント色で解決されること(
        string themeRelativePath,
        byte expectedR,
        byte expectedG,
        byte expectedB)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            Color expectedColor = Color.FromRgb(expectedR, expectedG, expectedB);
            using var converterResources = WpfStaTestHelper.EnsureAppConverterResources();
            var app = WpfStaTestHelper.EnsureApplication();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themeRelativePath);
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            var iconsDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/Icons.xaml");

            app.Resources.MergedDictionaries.Add(themeDict);
            app.Resources.MergedDictionaries.Add(commonStylesDict);
            app.Resources.MergedDictionaries.Add(iconsDict);

            var sampleTrack = new Track(
                TrackId.New(),
                AudioPath.Create(@"C:\music\sample.flac"),
                "Sample Track",
                "Sample Artist",
                "Sample Album",
                TimeSpan.FromMinutes(3));

            var vm = new PlayQueueTestViewModel(sampleTrack);
            Window? hostWindow = null;

            try
            {
                var sut = new PlayQueueSidePanel
                {
                    DataContext = vm,
                    Visibility = Visibility.Visible,
                    IsHitTestVisible = true
                };

                hostWindow = new Window
                {
                    Width = 400,
                    Height = 600,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Opacity = 0,
                    Content = sut
                };

                // Act 1: タブ 0（再生リスト）表示
                hostWindow.Show();
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();

                // Assert 1: ヘッダータイトル・アイコン・「予約をクリア」ボタン
                var textBlocks = new List<TextBlock>();
                CollectVisualChildren(sut, textBlocks);
                var headerTitle = Assert.Single(textBlocks, tb => tb.Text == "再生キュー");
                Assert.Equal(expectedColor, Assert.IsType<SolidColorBrush>(headerTitle.Foreground).Color);

                var headerStack = Assert.IsType<StackPanel>(headerTitle.Parent);
                var headerIcon = Assert.Single(headerStack.Children.OfType<System.Windows.Shapes.Path>());
                Assert.Equal(expectedColor, Assert.IsType<SolidColorBrush>(headerIcon.Fill).Color);

                var allButtons = new List<Button>();
                CollectVisualChildren(sut, allButtons);
                var clearUserQueueButton = Assert.Single(allButtons, b => Equals(b.Content, "予約をクリア"));
                Assert.Equal(expectedColor, Assert.IsType<SolidColorBrush>(clearUserQueueButton.Foreground).Color);

                // タブ 0 選択時のタイトル・カウント・下端インジケーター
                var queueTabButton = Assert.Single(allButtons, b => Equals(b.CommandParameter, "0"));
                AssertTabAccentColor(queueTabButton, expectedColor);

                // Act 2: タブ 1（履歴）へ切替
                vm.SelectedQueueTabIndex = 1;
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();

                // Assert 2: タブ 1 選択時のタイトル・カウント・下端インジケーター
                var historyTabButton = Assert.Single(allButtons, b => Equals(b.CommandParameter, "1"));
                AssertTabAccentColor(historyTabButton, expectedColor);
            }
            finally
            {
                hostWindow?.Close();
                app.Resources.MergedDictionaries.Remove(iconsDict);
                app.Resources.MergedDictionaries.Remove(commonStylesDict);
                app.Resources.MergedDictionaries.Remove(themeDict);
            }
        });
    }

    private static void AssertTabAccentColor(Button tabButton, Color expectedColor)
    {
        var tabTitle = Assert.IsType<TextBlock>(tabButton.Template.FindName("TabTitle", tabButton));
        var tabCount = Assert.IsType<TextBlock>(tabButton.Template.FindName("TabCount", tabButton));
        var activeIndicator = Assert.IsType<Border>(tabButton.Template.FindName("ActiveIndicator", tabButton));

        Assert.Equal(Visibility.Visible, activeIndicator.Visibility);
        Assert.Equal(expectedColor, Assert.IsType<SolidColorBrush>(tabTitle.Foreground).Color);
        Assert.Equal(expectedColor, Assert.IsType<SolidColorBrush>(tabCount.Foreground).Color);
        Assert.Equal(expectedColor, Assert.IsType<SolidColorBrush>(activeIndicator.Background).Color);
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

    private sealed class DispatcherUiDispatcherStub(Dispatcher dispatcher) : IUiDispatcher
    {
        public void Invoke(Action action)
        {
            if (dispatcher.CheckAccess())
            {
                action();
            }
            else if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
            {
                dispatcher.Invoke(action);
            }
        }

        public void BeginInvoke(Action action)
        {
            if (dispatcher.CheckAccess())
            {
                action();
            }
            else if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
            {
                dispatcher.BeginInvoke(action);
            }
        }
    }

    private sealed class PlayQueueTestViewModel : INotifyPropertyChanged
    {
        private int _selectedQueueTabIndex;

        public PlayQueueTestViewModel(Track track)
        {
            var item = new TrackItemViewModel(track);
            PlayQueue = [track];
            UserQueue = [track];
            UserQueueItems = [item];
            AlbumQueueItems = [];
            PlayHistory = [track];
            PlayHistoryItems = [item];
            NoOpCommand = new RelayCommand(_ => { });
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public int SelectedQueueTabIndex
        {
            get => _selectedQueueTabIndex;
            set
            {
                if (_selectedQueueTabIndex != value)
                {
                    _selectedQueueTabIndex = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedQueueTabIndex)));
                }
            }
        }

        public ObservableCollection<Track> PlayQueue { get; }

        public ObservableCollection<Track> UserQueue { get; }

        public ObservableCollection<TrackItemViewModel> UserQueueItems { get; }

        public ObservableCollection<TrackItemViewModel> AlbumQueueItems { get; }

        public ObservableCollection<Track> PlayHistory { get; }

        public ObservableCollection<TrackItemViewModel> PlayHistoryItems { get; }

        public bool HasUserQueue => UserQueue.Count > 0;

        public bool HasAlbumQueue => AlbumQueueItems.Count > 0;

        public int TotalPlayQueueCount => PlayQueue.Count;

        public int RemainingUserQueueCount => UserQueue.Count;

        public int RemainingAlbumQueueCount => AlbumQueueItems.Count;

        public string AlbumQueueTitle => "Test Album";

        public ICommand NoOpCommand { get; }

        public ICommand ClearCurrentTabCommand => NoOpCommand;

        public ICommand ClosePlayQueuePanelCommand => NoOpCommand;

        public ICommand SelectQueueTabCommand => NoOpCommand;

        public ICommand ClearUserQueueCommand => NoOpCommand;

        public ICommand PlayFromQueueCommand => NoOpCommand;

        public ICommand PlayNextCommand => NoOpCommand;

        public ICommand RemoveFromQueueCommand => NoOpCommand;

        public ICommand ToggleFavoriteCommand => NoOpCommand;

        public ICommand ShowTrackPropertiesCommand => NoOpCommand;

        public ICommand OpenFileLocationCommand => NoOpCommand;

        public ICommand PlayFromHistoryCommand => NoOpCommand;

        public ICommand EnqueueTrackCommand => NoOpCommand;

        public ICommand RemoveFromHistoryCommand => NoOpCommand;
    }
}
