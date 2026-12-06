using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using Moq;
using Xunit;
using Track = AudioEffector.Domain.Entities.Track;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="ListeningStatsView"/> の実 WPF 描画・Dark/Light テーマ適用・XAML バインディングエラー 0 件・コマンド活性連動を検証するテストクラス
/// </summary>
public sealed class ListeningStatsViewTests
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

    private sealed class InMemoryListeningStatsRepository : IListeningStatsRepository
    {
        private ListeningStatsData _data = new();

        public System.Threading.Tasks.Task<TrackListeningStat?> GetTrackStatAsync(AudioEffector.Domain.ValueObjects.TrackId trackId, System.Threading.CancellationToken cancellationToken = default)
            => System.Threading.Tasks.Task.FromResult(_data.FindTrackStat(trackId)?.Clone());

        public System.Threading.Tasks.Task<IReadOnlyList<TrackListeningStat>> GetAllTrackStatsAsync(System.Threading.CancellationToken cancellationToken = default)
            => System.Threading.Tasks.Task.FromResult<IReadOnlyList<TrackListeningStat>>(_data.TrackStats.Select(s => s.Clone()).ToList());

        public System.Threading.Tasks.Task<IReadOnlyList<TrackPlayRecord>> GetPlayEventsAsync(System.Threading.CancellationToken cancellationToken = default)
            => System.Threading.Tasks.Task.FromResult<IReadOnlyList<TrackPlayRecord>>(_data.PlayEvents.ToList());

        public System.Threading.Tasks.Task<ListeningStatsData> GetSnapshotAsync(System.Threading.CancellationToken cancellationToken = default)
            => System.Threading.Tasks.Task.FromResult(_data.Clone());

        public System.Threading.Tasks.Task<TrackListeningStat> RecordPlaybackAsync(
            AudioEffector.Domain.ValueObjects.TrackId trackId,
            DateTime playedAt,
            TimeSpan playedDuration,
            System.Threading.CancellationToken cancellationToken = default)
            => System.Threading.Tasks.Task.FromResult(_data.RecordPlayback(trackId, playedAt, playedDuration).Clone());

        public System.Threading.Tasks.Task ClearAllAsync(System.Threading.CancellationToken cancellationToken = default)
        {
            _data = new ListeningStatsData();
            return System.Threading.Tasks.Task.CompletedTask;
        }
    }

    private static void RunInStaThread(Action action)
    {
        Exception? threadEx = null;
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(
                    new System.Windows.Threading.DispatcherSynchronizationContext(
                        System.Windows.Threading.Dispatcher.CurrentDispatcher));

                if (System.Windows.Application.Current == null)
                {
                    _ = new System.Windows.Application
                    {
                        ShutdownMode = ShutdownMode.OnExplicitShutdown,
                    };
                }

                action();
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
            finally
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (threadEx != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(threadEx).Throw();
        }
    }

    private static void AttachThemeResources(ResourceDictionary target, string themeFileName)
    {
        var themeUri = new Uri($"pack://application:,,,/AudioEffector;component/Presentation/Themes/{themeFileName}", UriKind.Absolute);
        target.MergedDictionaries.Add(new ResourceDictionary { Source = themeUri });
    }

    /// <summary>
    /// Dark / Light 両テーマで ListeningStatsView を実ホスト Window 上に描画した際、
    /// バインディングエラー 0 件で KPI・TOP 5・再生中曲復帰ボタンが表示されることを検証します。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void ListeningStatsView_両テーマで実ホスト描画時_バインディングエラー0件で表示および戻すボタン活性が反映されること(string themeFileName)
    {
        // Arrange & Act & Assert
        RunInStaThread(() =>
        {
            using var listener = new BindingErrorTraceListener();
            var repository = new InMemoryListeningStatsRepository();
            var audioMock = new Mock<IAudioService>();
            var playingTrack = new Track
            {
                FilePath = @"C:\Music\Album1\Playing.flac",
                Title = "Playing Song",
                Artist = "Artist 1",
                Album = "Album 1",
                Duration = TimeSpan.FromSeconds(210),
            };
            var sameAlbumTopTrack = new Track
            {
                FilePath = @"C:\Music\Album1\TopInAlbum1.flac",
                Title = "Album 1 Hit",
                Artist = "Artist 1",
                Album = "Album 1",
                Duration = TimeSpan.FromSeconds(200),
            };
            var selectedOtherAlbumTrack = new Track
            {
                FilePath = @"C:\Music\Album2\Selected.flac",
                Title = "Selected Song",
                Artist = "Artist 2",
                Album = "Album 2",
                Duration = TimeSpan.FromSeconds(180),
            };
            var unplayedAlbumTrack = new Track
            {
                FilePath = @"C:\Music\Album3\Unplayed.flac",
                Title = "Unplayed Song",
                Artist = "Artist 3",
                Album = "Album 3",
                Duration = TimeSpan.FromSeconds(190),
            };
            audioMock.Setup(a => a.CurrentTrack).Returns(playingTrack);

            using var statsService = new ListeningStatsApplicationService(
                repository,
                audioMock.Object,
                () => new DateTime(2026, 11, 29, 16, 0, 0));
            statsService.RecordPlaybackCompleted(playingTrack);
            statsService.RecordPlaybackCompleted(sameAlbumTopTrack);
            statsService.RecordPlaybackCompleted(sameAlbumTopTrack);
            statsService.RecordPlaybackCompleted(sameAlbumTopTrack);
            for (int i = 0; i < 5; i++)
            {
                statsService.RecordPlaybackCompleted(selectedOtherAlbumTrack);
            }

            var album1 = new Album("Album 1", "Artist 1", 2026, [playingTrack, sameAlbumTopTrack]);
            var album2 = new Album("Album 2", "Artist 2", 2026, [selectedOtherAlbumTrack]);
            var album3 = new Album("Album 3", "Artist 3", 2026, [unplayedAlbumTrack]);
            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettings()).Returns(new AppSettings());
            var libraryService = new LibraryApplicationService(
                new Mock<ITrackRepository>().Object,
                new Mock<IFavoriteRepository>().Object,
                new Mock<IMetadataExtractor>().Object,
                new InMemoryEventBus());
            using var libraryViewModel = new LibraryViewModel(libraryService, audioMock.Object, settingsMock.Object);
            libraryViewModel.Albums.Add(album1);
            libraryViewModel.Albums.Add(album2);
            libraryViewModel.Albums.Add(album3);
            libraryViewModel.Tracks.Add(playingTrack);
            libraryViewModel.Tracks.Add(sameAlbumTopTrack);
            libraryViewModel.Tracks.Add(selectedOtherAlbumTrack);
            libraryViewModel.Tracks.Add(unplayedAlbumTrack);

            using var viewModel = new ListeningStatsViewModel(
                statsService,
                audioMock.Object,
                new DispatcherUiDispatcherStub(System.Windows.Threading.Dispatcher.CurrentDispatcher),
                libraryViewModel)
            {
                IsActiveView = true,
            };

            var sut = new ListeningStatsView { DataContext = viewModel };
            var host = new Window
            {
                Width = 420,
                Height = 420,
                Left = -20000,
                Top = -20000,
                ShowInTaskbar = false,
                Content = sut,
            };
            AttachThemeResources(host.Resources, themeFileName);

            try
            {
                host.Show();
                host.UpdateLayout();

                var returnButton = sut.FindName("ReturnToPlayingTrackButton") as Button;
                var playCountText = sut.FindName("TotalPlayCountText") as TextBlock;
                var sectionTitleText = sut.FindName("TopTracksSectionTitleText") as TextBlock;
                var albumNameText = sut.FindName("TopTracksAlbumNameText") as TextBlock;
                var emptyMessageText = sut.FindName("TopTracksEmptyMessageText") as TextBlock;

                Assert.NotNull(returnButton);
                Assert.NotNull(playCountText);
                Assert.NotNull(sectionTitleText);
                Assert.NotNull(albumNameText);
                Assert.NotNull(emptyMessageText);

                // Assert 0: 初期状態（Album 1 の曲再生中）では見出し・アルバム名が表示され、Album 2 (5回) は混入しないこと
                Assert.Equal("アルバム内でよく聴く曲 TOP 5", sectionTitleText!.Text);
                Assert.Equal("Album 1", albumNameText!.Text);
                Assert.Equal(Visibility.Visible, albumNameText.Visibility);
                Assert.Equal(2, viewModel.TopPlayedTracks.Count);
                Assert.Equal("Album 1 Hit", viewModel.TopPlayedTracks[0].Title);
                Assert.Equal("Playing Song", viewModel.TopPlayedTracks[1].Title);
                Assert.DoesNotContain(viewModel.TopPlayedTracks, item => item.Title == "Selected Song");
                Assert.Equal(Visibility.Collapsed, emptyMessageText!.Visibility);

                // Act 1: 別アルバムの曲を SetTargetTrack で選択すると、KPI と TOP 5・アルバム名が Album 2 へ切り替わること
                viewModel.SetTargetTrack(selectedOtherAlbumTrack);
                host.UpdateLayout();

                Assert.True(returnButton!.IsEnabled);
                Assert.Equal(Visibility.Visible, returnButton.Visibility);
                Assert.Equal("5 回", playCountText!.Text);
                Assert.Equal("Album 2", albumNameText.Text);
                Assert.Equal(Visibility.Visible, albumNameText.Visibility);
                Assert.Single(viewModel.TopPlayedTracks);
                Assert.Equal("Selected Song", viewModel.TopPlayedTracks[0].Title);
                Assert.Empty(listener.Errors);

                // Act 2: 再生中の曲に戻す → Album 1 TOP 5 の1位行クリックで同アルバム別曲へ切替 → 再度再生中の曲へ戻す一連操作
                returnButton.Command!.Execute(null);
                host.UpdateLayout();
                Assert.Equal("1 回", playCountText.Text);
                Assert.Equal("Album 1", albumNameText.Text);
                Assert.Equal(Visibility.Collapsed, returnButton.Visibility);
                Assert.Equal(2, viewModel.TopPlayedTracks.Count);

                viewModel.SelectTopTrackCommand.Execute(viewModel.TopPlayedTracks[0]);
                host.UpdateLayout();
                Assert.Equal("3 回", playCountText.Text);
                Assert.Equal("Album 1", albumNameText.Text);
                Assert.Equal(2, viewModel.TopPlayedTracks.Count);
                Assert.True(returnButton.IsEnabled);
                Assert.Equal(Visibility.Visible, returnButton.Visibility);

                // Act 3: 再生統計 0 件のアルバム曲を選択するとエンプティ状態になること
                viewModel.SetTargetTrack(unplayedAlbumTrack);
                host.UpdateLayout();
                Assert.Empty(viewModel.TopPlayedTracks);
                Assert.Equal("Album 3", albumNameText.Text);
                Assert.Equal(Visibility.Visible, emptyMessageText.Visibility);
                Assert.Contains("このアルバムの再生統計はまだ記録されていません", emptyMessageText.Text);

                // Act 4: 対象曲未選択（null）状態ではアルバム名が Collapsed となり未選択エンプティ案内が表示されること
                audioMock.Raise(a => a.TrackChanged += null, (Track)null!);
                viewModel.SetTargetTrack(null);
                host.UpdateLayout();
                Assert.Empty(viewModel.TopPlayedTracks);
                Assert.Equal(Visibility.Collapsed, albumNameText.Visibility);
                Assert.Equal(Visibility.Visible, emptyMessageText.Visibility);
                Assert.Contains("楽曲を再生または選択すると", emptyMessageText.Text);
                Assert.Empty(listener.Errors);
            }
            finally
            {
                host.Close();
            }
        });
    }
}
