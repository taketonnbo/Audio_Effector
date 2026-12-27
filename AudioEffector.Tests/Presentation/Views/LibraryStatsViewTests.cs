using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Domain.Repositories;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using AudioEffector.Tests.TestDoubles;
using Moq;
using Xunit;
using Track = AudioEffector.Domain.Entities.Track;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="LibraryStatsView"/> の実 WPF 描画・Dark/Light 両テーマ適用・XAML バインディングエラー 0 件・コマンド活性連動を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class LibraryStatsViewTests
{
    private sealed class DispatcherUiDispatcherStub : IUiDispatcher
    {
        private readonly System.Windows.Threading.Dispatcher _dispatcher;

        public DispatcherUiDispatcherStub(System.Windows.Threading.Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
        }

        public void Invoke(Action action)
        {
            if (_dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                _dispatcher.Invoke(action);
            }
        }

        public void BeginInvoke(Action action)
        {
            if (_dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                _dispatcher.BeginInvoke(action);
            }
        }
    }

    private static void AttachThemeResources(ResourceDictionary target, string themeFileName)
    {
        var themeUri = new Uri($"pack://application:,,,/AudioEffector;component/Presentation/Themes/{themeFileName}", UriKind.Absolute);
        target.MergedDictionaries.Add(new ResourceDictionary { Source = themeUri });
    }

    private static (LibraryViewModel LibraryVm, PlaylistViewModel PlaylistVm) CreateLibraryAndPlaylist(IAudioService audioService)
    {
        var trackRepoMock = new Mock<ITrackRepository>();
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        var playlistRepoMock = new Mock<IPlaylistRepository>();
        var metadataMock = new Mock<IMetadataExtractor>();
        var settingsMock = new Mock<ISettingsService>();
        var eventBus = new InMemoryEventBus();

        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<UserPlaylist>());
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());

        var libraryService = new LibraryApplicationService(trackRepoMock.Object, favoriteRepoMock.Object, metadataMock.Object, eventBus);
        var playlistService = new PlaylistApplicationService(playlistRepoMock.Object, trackRepoMock.Object, eventBus);
        var playlistVm = new PlaylistViewModel(playlistService, libraryService, audioService, eventBus);
        var libraryVm = new LibraryViewModel(libraryService, audioService, settingsMock.Object, playlistVm);
        return (libraryVm, playlistVm);
    }

    /// <summary>
    /// Dark / Light 両テーマで LibraryStatsView を実 WPF ホストウィンドウ上へ描画し、データ 0 件→蓄積後の切替とコマンド活性・バインディングエラー 0 件を検証します。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void LibraryStatsView_DarkおよびLightテーマ描画時_バインディングエラー0件でエンプティと集計表示およびボタン活性が連動すること(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var now = new DateTime(2026, 5, 13, 21, 0, 0);
            var repo = new InMemoryListeningStatsRepository();
            var audioMock = new Mock<IAudioService>();
            var (libraryVm, playlistVm) = CreateLibraryAndPlaylist(audioMock.Object);
            var dispatcher = new DispatcherUiDispatcherStub(System.Windows.Threading.Dispatcher.CurrentDispatcher);

            using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
            var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);
            using var vm = new LibraryStatsViewModel(
                libraryStatsSvc,
                listeningSvc,
                libraryVm,
                audioMock.Object,
                dispatcher,
                playlistVm,
                playlistNamePrompt: _ => null,
                messageNotifier: (_, _, _) => { });
            vm.IsActiveView = true;

            using var bindingListener = new BindingErrorTraceListener();
            var sut = new LibraryStatsView { DataContext = vm };
            AttachThemeResources(sut.Resources, themeFileName);

            var hostWindow = new Window
            {
                Width = 1040,
                Height = 760,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Left = -20000,
                Top = -20000,
                Content = sut,
            };
            AttachThemeResources(hostWindow.Resources, themeFileName);

            try
            {
                // Act 1: 初期 0 件状態を描画
                hostWindow.Show();
                hostWindow.UpdateLayout();

                var emptyPanel = Assert.IsType<Border>(sut.FindName("EmptyStatePanel"));
                var dashboardPanel = Assert.IsType<StackPanel>(sut.FindName("StatsDashboardContent"));
                var playTopButton = Assert.IsType<Button>(sut.FindName("PlayTopTracksButton"));
                var createPlaylistButton = Assert.IsType<Button>(sut.FindName("CreateTopTracksPlaylistButton"));

                Assert.Equal(Visibility.Visible, emptyPanel.Visibility);
                Assert.Equal(Visibility.Collapsed, dashboardPanel.Visibility);
                Assert.False(playTopButton.IsEnabled);
                Assert.False(createPlaylistButton.IsEnabled);

                // Act 2: 再生データを蓄積して即時再描画・タブ切替
                var track = new Track
                {
                    FilePath = @"C:\music\sample.flac",
                    Title = "Sample Song",
                    Artist = "Sample Artist",
                    Album = "Sample Album",
                    Duration = TimeSpan.FromMinutes(4),
                };
                libraryVm.Tracks.Add(track);
                listeningSvc.RecordPlaybackCompleted(track);
                vm.SelectAlbumRankingCommand.Execute(null);
                vm.SelectDayOfWeekHabitCommand.Execute(null);
                hostWindow.UpdateLayout();

                // Assert
                Assert.Equal(Visibility.Collapsed, emptyPanel.Visibility);
                Assert.Equal(Visibility.Visible, dashboardPanel.Visibility);
                Assert.True(playTopButton.IsEnabled);
                Assert.True(createPlaylistButton.IsEnabled);

                var totalPlayText = Assert.IsType<TextBlock>(sut.FindName("TotalPlayCountText"));
                Assert.Equal("1 回", totalPlayText.Text);
                var totalDurationText = Assert.IsType<TextBlock>(sut.FindName("TotalListeningDurationText"));
                Assert.Equal("4分 0秒", totalDurationText.Text);
                var dailyAverageDurationText = Assert.IsType<TextBlock>(sut.FindName("DailyAverageListeningDurationText"));
                Assert.Equal("日平均 4分 0秒", dailyAverageDurationText.Text);

                // Act 3: 全期間 → 今週 → 今月 の切替で月別推移タブの可視・活性状態が連動することを検証
                var dailyTrendTab = Assert.IsType<RadioButton>(sut.FindName("DailyTrendTabButton"));
                var monthlyTrendTab = Assert.IsType<RadioButton>(sut.FindName("MonthlyTrendTabButton"));

                Assert.Equal(Visibility.Visible, monthlyTrendTab.Visibility);
                Assert.True(monthlyTrendTab.IsEnabled);

                vm.SelectPeriodFilterCommand.Execute(AudioEffector.Domain.Enums.StatsPeriodFilter.ThisWeek);
                hostWindow.UpdateLayout();
                Assert.Equal(Visibility.Collapsed, monthlyTrendTab.Visibility);
                Assert.False(monthlyTrendTab.IsEnabled);
                Assert.True(dailyTrendTab.IsChecked);

                vm.SelectPeriodFilterCommand.Execute(AudioEffector.Domain.Enums.StatsPeriodFilter.ThisMonth);
                hostWindow.UpdateLayout();
                Assert.Equal(Visibility.Visible, monthlyTrendTab.Visibility);
                Assert.True(monthlyTrendTab.IsEnabled);

                Assert.Empty(bindingListener.Errors);
            }
            finally
            {
                hostWindow.Close();
                playlistVm.Dispose();
            }
        });
    }

    /// <summary>
    /// 「よく聴く曲／アーティスト／アルバム TOP 10」の各行が再生回数ではなく累計再生時間（<see cref="LibraryStatsTrackItemViewModel.TotalListeningTimeDisplay"/> 相当）を表示し、
    /// サブテキストに曲数および再生回数が表示され、長時間楽曲でも見切れずバインディングエラー 0 件で描画されることを検証します（#1148 / #1248 / CN-STAT-005）。
    /// </summary>
    [Fact]
    public void TopRankingsItemsControl_累計再生時間が異なる楽曲描画時_曲アーティストアルバムすべてで累計再生時間とサブテキストが見切れなく表示すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var now = new DateTime(2026, 5, 13, 21, 0, 0);
            var longTrack = new Track
            {
                FilePath = @"C:\music\long_track.flac",
                Title = "とても長いタイトルの長時間再生楽曲サンプル（見切れ検証用テストトラック）",
                Artist = "Long Artist",
                Album = "Long Album",
                Duration = TimeSpan.FromMinutes(83), // 1時間 23分
            };
            var shortTrack = new Track
            {
                FilePath = @"C:\music\short_track.wav",
                Title = "Short Track",
                Artist = "Short Artist",
                Album = "Short Album",
                Duration = TimeSpan.FromSeconds(13),
            };

            var records = new List<TrackPlayRecord>
            {
                TrackPlayRecord.FromTrack(longTrack, now.AddMinutes(-120)),
                TrackPlayRecord.FromTrack(shortTrack, now.AddMinutes(-30)),
                TrackPlayRecord.FromTrack(shortTrack, now.AddMinutes(-20)),
                TrackPlayRecord.FromTrack(shortTrack, now.AddMinutes(-10)),
            };

            var repo = new InMemoryListeningStatsRepository(new ListeningStatsSnapshot(Array.Empty<TrackListeningStat>(), records));
            var audioMock = new Mock<IAudioService>();
            var (libraryVm, playlistVm) = CreateLibraryAndPlaylist(audioMock.Object);
            libraryVm.Tracks.Add(longTrack);
            libraryVm.Tracks.Add(shortTrack);
            var dispatcher = new DispatcherUiDispatcherStub(System.Windows.Threading.Dispatcher.CurrentDispatcher);

            using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
            var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);
            using var vm = new LibraryStatsViewModel(
                libraryStatsSvc,
                listeningSvc,
                libraryVm,
                audioMock.Object,
                dispatcher,
                playlistVm,
                playlistNamePrompt: _ => null,
                messageNotifier: (_, _, _) => { })
            {
                IsActiveView = true,
            };

            using var bindingListener = new BindingErrorTraceListener();
            var sut = new LibraryStatsView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");

            var hostWindow = new Window
            {
                Width = 1040,
                Height = 760,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Left = -20000,
                Top = -20000,
                Content = sut,
            };
            AttachThemeResources(hostWindow.Resources, "DarkTheme.xaml");

            try
            {
                // Act
                hostWindow.Show();
                hostWindow.UpdateLayout();

                var topTracksControl = Assert.IsType<ItemsControl>(sut.FindName("TopTracksItemsControl"));
                var topArtistsControl = Assert.IsType<ItemsControl>(sut.FindName("TopArtistsItemsControl"));

                Assert.Equal(2, topTracksControl.Items.Count);
                var trackRow0 = (FrameworkElement)topTracksControl.ItemContainerGenerator.ContainerFromIndex(0);
                var trackRow1 = (FrameworkElement)topTracksControl.ItemContainerGenerator.ContainerFromIndex(1);
                var artistRow0 = (FrameworkElement)topArtistsControl.ItemContainerGenerator.ContainerFromIndex(0);
                var artistRow1 = (FrameworkElement)topArtistsControl.ItemContainerGenerator.ContainerFromIndex(1);

                // Assert: #1 長時間再生楽曲（1時間 23分）・#2 短時間再生楽曲（39秒）
                TextBlock[] row0Texts = FindVisualChildren<TextBlock>(trackRow0);
                TextBlock[] row1Texts = FindVisualChildren<TextBlock>(trackRow1);
                TextBlock[] artistRow0Texts = FindVisualChildren<TextBlock>(artistRow0);
                TextBlock[] artistRow1Texts = FindVisualChildren<TextBlock>(artistRow1);

                TextBlock row0Duration = Assert.Single(row0Texts, tb => tb.Text == "1時間 23分");
                Assert.DoesNotContain(row0Texts, tb => tb.Text == "1 回");
                Assert.True(row0Duration.ActualWidth >= row0Duration.DesiredSize.Width - 0.5);

                TextBlock row1Duration = Assert.Single(row1Texts, tb => tb.Text == "39秒");
                Assert.DoesNotContain(row1Texts, tb => tb.Text == "3 回");
                Assert.True(row1Duration.ActualWidth >= row1Duration.DesiredSize.Width - 0.5);

                // アーティスト TOP 10: 累計再生時間メイン表示＋曲数・再生回数サブ表示（#1248）
                TextBlock artistRow0Duration = Assert.Single(artistRow0Texts, tb => tb.Text == "1時間 23分");
                Assert.DoesNotContain(artistRow0Texts, tb => tb.Text == "1 回");
                Assert.Contains(artistRow0Texts, tb => tb.Text == "1 曲・1 回再生");
                Assert.True(artistRow0Duration.ActualWidth >= artistRow0Duration.DesiredSize.Width - 0.5);

                TextBlock artistRow1Duration = Assert.Single(artistRow1Texts, tb => tb.Text == "39秒");
                Assert.DoesNotContain(artistRow1Texts, tb => tb.Text == "3 回");
                Assert.Contains(artistRow1Texts, tb => tb.Text == "1 曲・3 回再生");
                Assert.True(artistRow1Duration.ActualWidth >= artistRow1Duration.DesiredSize.Width - 0.5);

                // アルバムランキングへ切替し、同様に累計再生時間メイン表示＋アーティスト・曲数・再生回数サブ表示を検証（#1248）
                vm.SelectAlbumRankingCommand.Execute(null);
                hostWindow.UpdateLayout();

                var topAlbumsControl = Assert.IsType<ItemsControl>(sut.FindName("TopAlbumsItemsControl"));
                Assert.Equal(2, topAlbumsControl.Items.Count);
                var albumRow0 = (FrameworkElement)topAlbumsControl.ItemContainerGenerator.ContainerFromIndex(0);
                var albumRow1 = (FrameworkElement)topAlbumsControl.ItemContainerGenerator.ContainerFromIndex(1);

                TextBlock[] albumRow0Texts = FindVisualChildren<TextBlock>(albumRow0);
                TextBlock[] albumRow1Texts = FindVisualChildren<TextBlock>(albumRow1);

                TextBlock albumRow0Duration = Assert.Single(albumRow0Texts, tb => tb.Text == "1時間 23分");
                Assert.DoesNotContain(albumRow0Texts, tb => tb.Text == "1 回");
                Assert.Contains(albumRow0Texts, tb => tb.Text == "Long Artist・1 曲・1 回再生");
                Assert.True(albumRow0Duration.ActualWidth >= albumRow0Duration.DesiredSize.Width - 0.5);

                TextBlock albumRow1Duration = Assert.Single(albumRow1Texts, tb => tb.Text == "39秒");
                Assert.DoesNotContain(albumRow1Texts, tb => tb.Text == "3 回");
                Assert.Contains(albumRow1Texts, tb => tb.Text == "Short Artist・1 曲・3 回再生");
                Assert.True(albumRow1Duration.ActualWidth >= albumRow1Duration.DesiredSize.Width - 0.5);

                Assert.Empty(bindingListener.Errors);
            }
            finally
            {
                hostWindow.Close();
                playlistVm.Dispose();
            }
        });
    }

    private static T[] FindVisualChildren<T>(DependencyObject root)
        where T : DependencyObject
    {
        var results = new List<T>();
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            DependencyObject current = queue.Dequeue();
            int count = VisualTreeHelper.GetChildrenCount(current);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(current, i);
                if (child is T typed)
                {
                    results.Add(typed);
                }

                queue.Enqueue(child);
            }
        }

        return results.ToArray();
    }
}
