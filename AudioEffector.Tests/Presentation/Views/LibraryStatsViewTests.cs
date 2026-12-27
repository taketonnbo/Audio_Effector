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
            var sut = new LibraryStatsView
            {
                DataContext = vm,
                Width = 1040,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");

            var hostWindow = new Window
            {
                Width = 1200,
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

    /// <summary>
    /// ビュー幅に応じて KPI サマリカード列数・ランキング／グラフ配置・カード見出し段組みが切り替わり、
    /// 狭幅（520px）・境界幅（780px / 779px）・極狭幅（360px）のいずれでも見出しと補助文・タブが衝突せず、
    /// 520px 狭幅時の KPI 主要値が省略されずバインディングエラー 0 件で描画されることを検証します（#1249）。
    /// </summary>
    [Fact]
    public void LibraryStatsView_狭幅および通常幅切替時_KPI列数とランキンググラフ配置およびヘッダー非衝突が維持されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var now = new DateTime(2026, 5, 13, 21, 0, 0);
            var track = new Track
            {
                FilePath = @"C:\music\chop_suey.flac",
                Title = "Chop Suey!",
                Artist = "System of a Down",
                Album = "Toxicity",
                Duration = TimeSpan.FromSeconds(416), // 6分 56秒
            };
            var records = new List<TrackPlayRecord>
            {
                TrackPlayRecord.FromTrack(track, now.AddMinutes(-15)),
            };

            var repo = new InMemoryListeningStatsRepository(new ListeningStatsSnapshot(Array.Empty<TrackListeningStat>(), records));
            var audioMock = new Mock<IAudioService>();
            var (libraryVm, playlistVm) = CreateLibraryAndPlaylist(audioMock.Object);
            libraryVm.Tracks.Add(track);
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
            var sut = new LibraryStatsView
            {
                DataContext = vm,
                Width = 1040,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");

            var hostWindow = new Window
            {
                Width = 1200,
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
                hostWindow.Show();
                hostWindow.UpdateLayout();

                var kpiGrid = Assert.IsType<System.Windows.Controls.Primitives.UniformGrid>(sut.FindName("KpiSummaryGrid"));
                var topTracksCard = Assert.IsType<Border>(sut.FindName("TopTracksCard"));
                var topArtistsAlbumsCard = Assert.IsType<Border>(sut.FindName("TopArtistsAlbumsCard"));
                var trendChartCard = Assert.IsType<Border>(sut.FindName("TrendChartCard"));
                var habitChartCard = Assert.IsType<Border>(sut.FindName("HabitChartCard"));

                var topTracksHeaderGrid = Assert.IsType<Grid>(sut.FindName("TopTracksHeaderGrid"));
                var topTracksTitle = Assert.IsType<TextBlock>(sut.FindName("TopTracksTitleText"));
                var topTracksHint = Assert.IsType<TextBlock>(sut.FindName("TopTracksHintText"));
                var topRightHeaderGrid = Assert.IsType<Grid>(sut.FindName("TopRightRankingHeaderGrid"));
                var topRightTitle = Assert.IsType<TextBlock>(sut.FindName("TopRightRankingTitleText"));
                var topRightTabs = Assert.IsType<StackPanel>(sut.FindName("TopRightRankingTabPanel"));
                var trendHeaderGrid = Assert.IsType<Grid>(sut.FindName("TrendChartHeaderGrid"));
                var trendTitle = Assert.IsType<TextBlock>(sut.FindName("TrendChartTitleText"));
                var trendTabs = Assert.IsType<StackPanel>(sut.FindName("TrendChartTabPanel"));
                var habitHeaderGrid = Assert.IsType<Grid>(sut.FindName("HabitChartHeaderGrid"));
                var habitTitle = Assert.IsType<TextBlock>(sut.FindName("HabitChartTitleText"));
                var habitTabs = Assert.IsType<StackPanel>(sut.FindName("HabitChartTabPanel"));

                // Assert 1: 通常幅 (1040px) — KPI 4 列・ランキング 2 列・グラフ 2 列・ヘッダー 1 段・非衝突
                Assert.False(sut.IsNarrowLayout);
                Assert.Equal(4, kpiGrid.Columns);
                Assert.Equal(0, Grid.GetRow(topTracksCard));
                Assert.Equal(0, Grid.GetColumn(topTracksCard));
                Assert.Equal(0, Grid.GetRow(topArtistsAlbumsCard));
                Assert.Equal(2, Grid.GetColumn(topArtistsAlbumsCard));
                Assert.Equal(0, Grid.GetRow(trendChartCard));
                Assert.Equal(0, Grid.GetColumn(trendChartCard));
                Assert.Equal(0, Grid.GetRow(habitChartCard));
                Assert.Equal(2, Grid.GetColumn(habitChartCard));
                Assert.Equal(0, Grid.GetRow(topTracksHint));
                Assert.Equal(0, Grid.GetRow(topRightTabs));
                AssertHeaderNoOverlap(topTracksHeaderGrid, topTracksTitle, topTracksHint);
                AssertHeaderNoOverlap(topRightHeaderGrid, topRightTitle, topRightTabs);
                AssertHeaderNoOverlap(trendHeaderGrid, trendTitle, trendTabs);
                AssertHeaderNoOverlap(habitHeaderGrid, habitTitle, habitTabs);

                // Act 2: 狭幅 (520px, 1280x820 + 右パネル展開相当)
                sut.Width = 520;
                hostWindow.UpdateLayout();

                // Assert 2: KPI 2×2・ランキング 1 列縦積み・グラフ 1 列縦積み・非衝突・KPI 主要値非省略
                Assert.True(sut.IsNarrowLayout);
                Assert.Equal(2, kpiGrid.Columns);
                Assert.Equal(0, Grid.GetRow(topTracksCard));
                Assert.Equal(0, Grid.GetColumn(topTracksCard));
                Assert.Equal(2, Grid.GetRow(topArtistsAlbumsCard));
                Assert.Equal(0, Grid.GetColumn(topArtistsAlbumsCard));
                Assert.Equal(0, Grid.GetRow(trendChartCard));
                Assert.Equal(0, Grid.GetColumn(trendChartCard));
                Assert.Equal(2, Grid.GetRow(habitChartCard));
                Assert.Equal(0, Grid.GetColumn(habitChartCard));
                AssertHeaderNoOverlap(topTracksHeaderGrid, topTracksTitle, topTracksHint);
                AssertHeaderNoOverlap(topRightHeaderGrid, topRightTitle, topRightTabs);
                AssertHeaderNoOverlap(trendHeaderGrid, trendTitle, trendTabs);
                AssertHeaderNoOverlap(habitHeaderGrid, habitTitle, habitTabs);

                var totalDurationText = Assert.IsType<TextBlock>(sut.FindName("TotalListeningDurationText"));
                var topArtistNameText = Assert.IsType<TextBlock>(sut.FindName("TopArtistNameText"));
                Assert.Equal("6分 56秒", totalDurationText.Text);
                Assert.Equal("System of a Down", topArtistNameText.Text);
                Assert.True(totalDurationText.ActualWidth >= totalDurationText.DesiredSize.Width - 0.5);
                Assert.True(topArtistNameText.ActualWidth >= topArtistNameText.DesiredSize.Width - 0.5);

                // Act 3: 境界幅 (780px = 通常幅下限) — ランキングヘッダーは 2 段構成となり非衝突
                sut.Width = LibraryStatsView.NarrowLayoutWidthThreshold;
                hostWindow.UpdateLayout();
                Assert.False(sut.IsNarrowLayout);
                Assert.Equal(4, kpiGrid.Columns);
                Assert.Equal(1, Grid.GetRow(topTracksHint));
                Assert.Equal(1, Grid.GetRow(topRightTabs));
                AssertHeaderNoOverlap(topTracksHeaderGrid, topTracksTitle, topTracksHint);
                AssertHeaderNoOverlap(topRightHeaderGrid, topRightTitle, topRightTabs);

                // Act 4: 境界直下 (779px = 狭幅上限)
                sut.Width = LibraryStatsView.NarrowLayoutWidthThreshold - 1;
                hostWindow.UpdateLayout();
                Assert.True(sut.IsNarrowLayout);
                Assert.Equal(2, kpiGrid.Columns);
                Assert.Equal(2, Grid.GetRow(topArtistsAlbumsCard));
                Assert.Equal(2, Grid.GetRow(habitChartCard));
                AssertHeaderNoOverlap(topTracksHeaderGrid, topTracksTitle, topTracksHint);
                AssertHeaderNoOverlap(topRightHeaderGrid, topRightTitle, topRightTabs);

                // Act 5: 極狭幅 (360px) — ランキング／グラフ全 4 カードのヘッダーが 2 段構成となり非衝突
                sut.Width = 360;
                hostWindow.UpdateLayout();
                Assert.True(sut.IsNarrowLayout);
                Assert.Equal(1, Grid.GetRow(topTracksHint));
                Assert.Equal(1, Grid.GetRow(topRightTabs));
                Assert.Equal(1, Grid.GetRow(trendTabs));
                Assert.Equal(1, Grid.GetRow(habitTabs));
                AssertHeaderNoOverlap(topTracksHeaderGrid, topTracksTitle, topTracksHint);
                AssertHeaderNoOverlap(topRightHeaderGrid, topRightTitle, topRightTabs);
                AssertHeaderNoOverlap(trendHeaderGrid, trendTitle, trendTabs);
                AssertHeaderNoOverlap(habitHeaderGrid, habitTitle, habitTabs);

                // Act 6: 通常幅 (1040px) へ復帰
                sut.Width = 1040;
                hostWindow.UpdateLayout();
                Assert.False(sut.IsNarrowLayout);
                Assert.Equal(4, kpiGrid.Columns);
                Assert.Equal(0, Grid.GetRow(topArtistsAlbumsCard));
                Assert.Equal(2, Grid.GetColumn(topArtistsAlbumsCard));
                Assert.Equal(0, Grid.GetRow(habitChartCard));
                Assert.Equal(2, Grid.GetColumn(habitChartCard));
                Assert.Equal(0, Grid.GetRow(topTracksHint));
                Assert.Equal(0, Grid.GetRow(topRightTabs));
                Assert.Equal(0, Grid.GetRow(trendTabs));
                Assert.Equal(0, Grid.GetRow(habitTabs));

                Assert.Empty(bindingListener.Errors);
            }
            finally
            {
                hostWindow.Close();
                playlistVm.Dispose();
            }
        });
    }

    private static void AssertHeaderNoOverlap(Grid headerGrid, FrameworkElement titleElement, FrameworkElement trailingElement)
    {
        Point titleOrigin = titleElement.TranslatePoint(new Point(0, 0), headerGrid);
        Point trailingOrigin = trailingElement.TranslatePoint(new Point(0, 0), headerGrid);

        var titleRect = new Rect(titleOrigin, new Size(titleElement.ActualWidth, titleElement.ActualHeight));
        var trailingRect = new Rect(trailingOrigin, new Size(trailingElement.ActualWidth, trailingElement.ActualHeight));

        bool horizontallySeparated = titleRect.Right <= trailingRect.Left + 0.5 || trailingRect.Right <= titleRect.Left + 0.5;
        bool verticallySeparated = titleRect.Bottom <= trailingRect.Top + 0.5 || trailingRect.Bottom <= titleRect.Top + 0.5;

        Assert.True(
            horizontallySeparated || verticallySeparated,
            $"ヘッダー要素が重なっています: {headerGrid.Name} title={titleRect}, trailing={trailingRect}");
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
