using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Application.Ports;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Helpers;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="StatusBarView"/> の Dark / Light 両テーマ描画・高さ 24px・バインディングエラー 0 件・表示切替を検証する単体テスト
/// </summary>
public sealed class StatusBarViewTests
{
    private sealed class ImmediateDispatcherStub : IUiDispatcher
    {
        public void Invoke(Action action) => action();

        public void BeginInvoke(Action action) => action();
    }

    private sealed class EmptyLyricsProviderStub : ILyricsProvider
    {
        public System.Threading.Tasks.Task<LyricsDocument?> LoadLyricsAsync(
            Track track,
            CancellationToken cancellationToken = default)
        {
            return System.Threading.Tasks.Task.FromResult<LyricsDocument?>(null);
        }
    }

    private sealed class InMemoryListeningStatsRepositoryStub : IListeningStatsRepository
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

    private sealed class BindingErrorCaptureListener : TraceListener
    {
        private readonly List<string> _errors;

        public BindingErrorCaptureListener(List<string> errors)
        {
            _errors = errors;
        }

        public override void Write(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                _errors.Add(message);
            }
        }

        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                _errors.Add(message);
            }
        }
    }

    /// <summary>
    /// Dark / Light 両テーマで StatusBarView を実 WPF 描画した際にバインディングエラーが発生せず高さ 24px で描画されることを検証します
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void StatusBarView_DarkおよびLightテーマ描画時_バインディングエラー0件かつ高さ24pxで表示されること(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var converterScope = WpfStaTestHelper.EnsureAppConverterResources();
            var bindingErrors = new List<string>();
            var listener = new BindingErrorCaptureListener(bindingErrors);
            PresentationTraceSources.DataBindingSource.Listeners.Add(listener);

            IServiceProvider? previousProvider = App.ServiceProvider;
            using var provider = CreateServiceProvider();
            App.ServiceProvider = provider;

            Window? hostWindow = null;
            using var mainVm = new MainViewModel();
            try
            {
                mainVm.CurrentTrack = new Track
                {
                    Title = "Hi-Res Track",
                    Artist = "Artist",
                    Format = "FLAC",
                    SampleRate = 96000,
                    BitsPerSample = 24
                };
                mainVm.IsPlaying = true;
                mainVm.DeviceConnectionProbeOverride = () => true;
                mainVm.IsDeviceConnected = true;
                mainVm.McpServerStatusProviderOverride = () => (true, "AudioEffector.McpIpc.Test");
                mainVm.StatusBar.RefreshMcpStatus();

                var sut = new StatusBarView { DataContext = mainVm.StatusBar };
                hostWindow = new Window
                {
                    Width = 1000,
                    Height = 120,
                    WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false,
                    Left = -10000,
                    Top = -10000,
                    Content = sut
                };
                hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary(themeFileName));

                // Act
                hostWindow.Show();
                hostWindow.UpdateLayout();

                var rootBorder = Assert.IsType<Border>(sut.FindName("StatusBarRootBorder"));
                var playbackText = Assert.IsType<TextBlock>(sut.FindName("PlaybackStatusTextBlock"));
                var formatText = Assert.IsType<TextBlock>(sut.FindName("AudioFormatTextBlock"));
                var mcpText = Assert.IsType<TextBlock>(sut.FindName("McpStatusTextBlock"));

                // Assert
                Assert.Empty(bindingErrors);
                Assert.Equal(Visibility.Visible, sut.Visibility);
                Assert.Equal(24.0, rootBorder.ActualHeight, 1);
                Assert.Equal("Playing", playbackText.Text);
                Assert.Equal("FLAC 96kHz / 24bit", formatText.Text);
                Assert.Equal("MCP: ON", mcpText.Text);
            }
            finally
            {
                hostWindow?.Close();
                App.ServiceProvider = previousProvider;
                PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
            }
        });
    }

    /// <summary>
    /// IsStatusBarVisible が false に切り替わった際に StatusBarView が Visibility.Collapsed となることを検証します
    /// </summary>
    [Fact]
    public void StatusBarView_IsStatusBarVisibleがFalseの時_VisibilityCollapsedになること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var converterScope = WpfStaTestHelper.EnsureAppConverterResources();
            IServiceProvider? previousProvider = App.ServiceProvider;
            using var provider = CreateServiceProvider();
            App.ServiceProvider = provider;

            Window? hostWindow = null;
            using var mainVm = new MainViewModel();
            try
            {
                var sut = new StatusBarView { DataContext = mainVm.StatusBar };
                hostWindow = new Window
                {
                    Width = 900,
                    Height = 120,
                    WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false,
                    Left = -10000,
                    Top = -10000,
                    Content = sut
                };
                hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("DarkTheme.xaml"));
                hostWindow.Show();
                hostWindow.UpdateLayout();
                Assert.Equal(Visibility.Visible, sut.Visibility);

                // Act
                mainVm.IsStatusBarVisible = false;
                hostWindow.UpdateLayout();

                // Assert
                Assert.Equal(Visibility.Collapsed, sut.Visibility);
            }
            finally
            {
                hostWindow?.Close();
                App.ServiceProvider = previousProvider;
            }
        });
    }

    /// <summary>
    /// 初期未接続（IsDeviceConnected=false）で実 WPF 描画した後に外部デバイスが後付け接続された際、
    /// ConnectedDeviceButton.IsEnabled が即座に true へ切り替わり、切断時に false へ戻ることを検証します
    /// </summary>
    [Fact]
    public void StatusBarView_外部デバイス後付け接続時_ConnectedDeviceButtonが即座に有効化されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var converterScope = WpfStaTestHelper.EnsureAppConverterResources();
            IServiceProvider? previousProvider = App.ServiceProvider;
            using var provider = CreateServiceProvider();
            App.ServiceProvider = provider;

            Window? hostWindow = null;
            using var mainVm = new MainViewModel();
            try
            {
                mainVm.DeviceConnectionProbeOverride = () => false;
                mainVm.IsDeviceConnected = false;

                var sut = new StatusBarView { DataContext = mainVm.StatusBar };
                hostWindow = new Window
                {
                    Width = 900,
                    Height = 120,
                    WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false,
                    Left = -10000,
                    Top = -10000,
                    Content = sut
                };
                hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("DarkTheme.xaml"));
                hostWindow.Show();
                hostWindow.UpdateLayout();

                var deviceButton = Assert.IsType<Button>(sut.FindName("ConnectedDeviceButton"));
                Assert.False(deviceButton.IsEnabled);

                // Act 1: 外部デバイス後付け接続
                mainVm.DeviceConnectionProbeOverride = () => true;
                mainVm.IsDeviceConnected = true;
                hostWindow.UpdateLayout();

                // Assert 1
                Assert.True(mainVm.StatusBar.IsDeviceConnected);
                Assert.True(mainVm.StatusBar.NavigateToDeviceSyncCommand.CanExecute(null));
                Assert.True(deviceButton.IsEnabled);

                // Act 2: 外部デバイス切断
                mainVm.DeviceConnectionProbeOverride = () => false;
                mainVm.IsDeviceConnected = false;
                hostWindow.UpdateLayout();

                // Assert 2
                Assert.False(deviceButton.IsEnabled);
            }
            finally
            {
                hostWindow?.Close();
                App.ServiceProvider = previousProvider;
            }
        });
    }

    private static ServiceProvider CreateServiceProvider()
    {
        var settings = new AppSettings();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettings()).Returns(settings);
        settingsMock.Setup(s => s.UpdateSettings(It.IsAny<Action<AppSettings>>()))
            .Callback<Action<AppSettings>>(update => update(settings));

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

        var eventBus = new InMemoryEventBus();
        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            new TagLibMetadataExtractor(),
            eventBus);
        var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);

        var services = new ServiceCollection();
        services.AddSingleton<IEventBus>(eventBus);
        services.AddSingleton<IUiDispatcher>(new ImmediateDispatcherStub());
        services.AddSingleton(settingsMock.Object);
        services.AddSingleton<IUiSettingsService>(new InMemoryUiSettingsService());
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(new Mock<IAudioEngine>().Object);
        services.AddSingleton<IListeningStatsRepository>(new InMemoryListeningStatsRepositoryStub());
        services.AddSingleton(recentRepoMock.Object);
        services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
        services.AddSingleton(libraryService);
        services.AddSingleton(lyricsService);
        services.AddSingleton<ListeningStatsApplicationService>();
        services.AddSingleton<PlayerControlViewModel>();

        return services.BuildServiceProvider();
    }
}
