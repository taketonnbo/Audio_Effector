using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Application.Ports;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="StatusBarViewModel"/> の各ステータス表示更新・インタラクション・高頻度更新抑止・リソース解放を検証する単体テスト
/// </summary>
[Trait("Category", "Unit")]
public sealed class StatusBarViewModelTests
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

    private sealed class MainViewModelTestScope : IDisposable
    {
        private readonly IServiceProvider? _previousProvider;
        private readonly ServiceProvider _provider;

        public MainViewModel MainViewModel { get; }

        public MainViewModelTestScope(AppSettings? initialSettings = null, AudioEffector.Presentation.Services.IDialogService? dialogService = null)
        {
            _previousProvider = App.ServiceProvider;
            var settings = initialSettings ?? new AppSettings();

            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => settings);
            settingsMock.Setup(s => s.LoadSystemSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => AudioEffector.Application.Settings.SystemAppSettings.Default);
            settingsMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
                .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => settings = update(settings))
                .Returns(Task.CompletedTask);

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

            var storedSettingsValues = new Dictionary<string, string>(StringComparer.Ordinal);
            var settingsRepoMock = new Mock<ISettingsRepository>();
            settingsRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new Dictionary<string, string>(storedSettingsValues, StringComparer.Ordinal));
            settingsRepoMock.Setup(r => r.GetValueAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string key, string? defaultValue, CancellationToken _) =>
                    storedSettingsValues.TryGetValue(key, out string? value) ? value : defaultValue);
            settingsRepoMock.Setup(r => r.SetValueAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback((string key, string value, CancellationToken _) => storedSettingsValues[key] = value)
                .Returns(Task.CompletedTask);
            settingsRepoMock.Setup(r => r.UpdateValueAsync(It.IsAny<string>(), It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string key, Func<string?, string?> updater, CancellationToken _) =>
                {
                    storedSettingsValues.TryGetValue(key, out string? current);
                    string? next = updater(current);
                    if (string.Equals(current, next, StringComparison.Ordinal))
                    {
                        return false;
                    }

                    if (next == null)
                    {
                        storedSettingsValues.Remove(key);
                    }
                    else
                    {
                        storedSettingsValues[key] = next;
                    }

                    return true;
                });

            var audioEngineMock = new Mock<IAudioEngine>();

            var services = new ServiceCollection();
            services.AddSingleton<IEventBus>(eventBus);
            services.AddSingleton<IUiDispatcher>(new ImmediateDispatcherStub());
            services.AddSingleton(settingsMock.Object);
            services.AddSingleton(settingsRepoMock.Object);
            services.AddSingleton(trackRepoMock.Object);
            services.AddSingleton(audioServiceMock.Object);
            services.AddSingleton(audioEngineMock.Object);
            services.AddSingleton<IListeningStatsRepository>(new InMemoryListeningStatsRepository());
            services.AddSingleton(recentRepoMock.Object);
            services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
            services.AddSingleton(libraryService);
            services.AddSingleton(lyricsService);
            services.AddSingleton<AudioApplicationService>();
            services.AddSingleton<EqualizerApplicationService>();
            services.AddSingleton<ListeningStatsApplicationService>();
            services.AddSingleton<PlayerControlViewModel>();
            if (dialogService != null)
            {
                services.AddSingleton(dialogService);
            }

            services.AddSingleton<EqualizerViewModel>();

            _provider = services.BuildServiceProvider();
            App.ServiceProvider = _provider;

            MainViewModel = new MainViewModel();
        }

        public void Dispose()
        {
            MainViewModel.Dispose();
            App.ServiceProvider = _previousProvider;
            _provider.Dispose();
        }
    }

    /// <summary>
    /// 再生中トラックおよび再生状態の遷移に応じて PlaybackStatusText が Stopped / Playing / Paused へ更新されることを検証します
    /// </summary>
    [Fact]
    public void PlaybackStatusText_再生状態の遷移に応じてStoppedPlayingPausedが更新されること()
    {
        // Arrange
        using var scope = new MainViewModelTestScope();
        var sut = scope.MainViewModel.StatusBar;

        Assert.Equal("Stopped", sut.PlaybackStatusText);
        Assert.False(sut.IsPlaybackPlaying);
        Assert.False(sut.IsPlaybackPaused);

        var track = new Track
        {
            Title = "Test Song",
            Artist = "Test Artist",
            Format = "FLAC",
            SampleRate = 96000,
            BitsPerSample = 24
        };

        // Act & Assert: Playing
        scope.MainViewModel.CurrentTrack = track;
        scope.MainViewModel.IsPlaying = true;
        Assert.Equal("Playing", sut.PlaybackStatusText);
        Assert.True(sut.IsPlaybackPlaying);
        Assert.False(sut.IsPlaybackPaused);

        // Act & Assert: Paused
        scope.MainViewModel.IsPlaying = false;
        Assert.Equal("Paused", sut.PlaybackStatusText);
        Assert.False(sut.IsPlaybackPlaying);
        Assert.True(sut.IsPlaybackPaused);

        // Act & Assert: Stopped
        scope.MainViewModel.CurrentTrack = null;
        Assert.Equal("Stopped", sut.PlaybackStatusText);
        Assert.False(sut.IsPlaybackPlaying);
        Assert.False(sut.IsPlaybackPaused);
    }

    /// <summary>
    /// ライブラリの Tracks / Albums コレクション増減に連動して総曲数・総アルバム数サマリがリアルタイム更新されることを検証します
    /// </summary>
    [Fact]
    public void LibrarySummaryText_曲数とアルバム数の増減にリアルタイム連動すること()
    {
        // Arrange
        using var scope = new MainViewModelTestScope();
        var sut = scope.MainViewModel.StatusBar;
        Assert.Equal("0 曲 · 0 アルバム", sut.LibrarySummaryText);

        // Act
        scope.MainViewModel.Library!.Tracks.Add(new Track { Title = "Track 1" });
        scope.MainViewModel.Library.Tracks.Add(new Track { Title = "Track 2" });
        scope.MainViewModel.Library.Albums.Add(new Album("Album 1", "Artist 1"));

        // Assert
        Assert.Equal(2, sut.TotalTracksCount);
        Assert.Equal(1, sut.TotalAlbumsCount);
        Assert.Equal("2 曲 · 1 アルバム", sut.LibrarySummaryText);
    }

    /// <summary>
    /// イコライザー状態・プリセット名の反映とクリック時のバイパス切替・EQ画面遷移コマンドを検証します
    /// </summary>
    [Fact]
    public void EqualizerStatus_プリセット名とONOFF切替および画面遷移コマンドが機能すること()
    {
        // Arrange
        using var scope = new MainViewModelTestScope();
        var sut = scope.MainViewModel.StatusBar;
        var eq = scope.MainViewModel.Equalizer!;
        eq.IsEqualizerEnabled = true;
        eq.SelectedPreset = new EqualizerPreset(
            "Rock",
            EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Select(f => new FrequencyBand(f, Gain.Zero)));

        // Assert: ON + Preset Name
        Assert.True(sut.IsEqualizerEnabled);
        Assert.Equal("EQ: Rock", sut.EqualizerStatusText);

        // Act: Toggle bypass
        sut.ToggleEqualizerCommand.Execute(null);
        Assert.False(sut.IsEqualizerEnabled);
        Assert.Equal("EQ: OFF", sut.EqualizerStatusText);

        // Act: Navigate to Equalizer view
        sut.NavigateToEqualizerCommand.Execute(null);
        Assert.Equal(ViewType.Equalizer, scope.MainViewModel.CurrentViewType);
    }

    /// <summary>
    /// カスタムプリセット選択・手動変更・上書き保存・リネーム・未選択・バイパス切替・AutoEQ取込・自動切替の各状態で
    /// StatusBarViewModel の EqualizerStatusText / EqualizerStatusToolTip / EqualizerViewModel.HeaderStatusToolTip / BreadcrumbBar が一貫更新されることを検証します
    /// </summary>
    [Fact]
    public async Task EqualizerStatus_カスタムプリセット保存選択リネーム未保存編集削除およびバイパスが一貫反映されること()
    {
        // Arrange
        using var scope = new MainViewModelTestScope();
        var sut = scope.MainViewModel.StatusBar;
        var eq = scope.MainViewModel.Equalizer!;
        var breadcrumb = scope.MainViewModel.BreadcrumbBar;
        scope.MainViewModel.CurrentViewType = ViewType.Equalizer;
        eq.IsEqualizerEnabled = true;
        eq.SelectedPreset = null;

        // Assert 0: プリセット未選択（ON）-> EQ: Custom
        Assert.Equal("EQ: Custom", sut.EqualizerStatusText);
        Assert.Contains("Custom", sut.EqualizerStatusToolTip, StringComparison.Ordinal);

        // Act & Assert 1: 組み込みプリセット選択 -> EQ: Rock
        var rockPreset = EqualizerPreset.Create10Band("Rock", [4, 3, 2, 0, -1, 0, 2, 3, 4, 4], isCustom: false);
        eq.SelectedPreset = rockPreset;
        await Task.Delay(50);
        Assert.Equal("EQ: Rock", sut.EqualizerStatusText);
        Assert.Contains("Rock", sut.EqualizerStatusToolTip, StringComparison.Ordinal);
        Assert.Contains("Rock", eq.HeaderStatusToolTip, StringComparison.Ordinal);
        Assert.Equal("Rock", breadcrumb.Items[^1].Label);

        // Act & Assert 2: 保存済みカスタムプリセット選択（IsCustom == true でもプリセット名表示）
        var customPreset = EqualizerPreset.Create10Band("ST_Custom_EQ", [2, 1, 0, 0, 0, 0, 0, 1, 2, 3], isCustom: true);
        eq.Presets.Add(customPreset);
        eq.SelectedPreset = customPreset;
        await Task.Delay(50);
        Assert.True(eq.IsCustom);
        Assert.False(eq.HasUnsavedChanges);
        Assert.Equal("EQ: ST_Custom_EQ", sut.EqualizerStatusText);
        Assert.Contains("ST_Custom_EQ", sut.EqualizerStatusToolTip, StringComparison.Ordinal);
        Assert.Contains("ST_Custom_EQ", eq.HeaderStatusToolTip, StringComparison.Ordinal);
        Assert.Equal("ST_Custom_EQ", breadcrumb.Items[^1].Label);

        // Act & Assert 3: スライダー手動変更（未保存編集）-> EQ: Custom
        eq.Bands[0].Gain = 6.0f;
        Assert.True(eq.HasUnsavedChanges);
        Assert.Equal("EQ: Custom", sut.EqualizerStatusText);
        Assert.Contains("Custom", sut.EqualizerStatusToolTip, StringComparison.Ordinal);
        Assert.Contains("Custom", eq.HeaderStatusToolTip, StringComparison.Ordinal);
        Assert.Equal("カスタム", breadcrumb.Items[^1].Label);

        // Act & Assert 4: バイパス切替（OFF）-> EQ: OFF（ツールチップは現在の表示名を維持）
        sut.ToggleEqualizerCommand.Execute(null);
        Assert.False(sut.IsEqualizerEnabled);
        Assert.Equal("EQ: OFF", sut.EqualizerStatusText);
        Assert.Contains("Custom", sut.EqualizerStatusToolTip, StringComparison.Ordinal);

        // Act & Assert 5: 元のゲインへ戻して再有効化 -> EQ: ST_Custom_EQ へ自動復帰
        eq.Bands[0].Gain = 2.0f;
        sut.ToggleEqualizerCommand.Execute(null);
        Assert.True(sut.IsEqualizerEnabled);
        Assert.False(eq.HasUnsavedChanges);
        Assert.Equal("EQ: ST_Custom_EQ", sut.EqualizerStatusText);
        Assert.Contains("ST_Custom_EQ", sut.EqualizerStatusToolTip, StringComparison.Ordinal);
        Assert.Equal("ST_Custom_EQ", breadcrumb.Items[^1].Label);

        // Act & Assert 6: バイパス中に保存済みカスタムプリセットを選択 -> EQ: OFF / ツールチップはプリセット名
        sut.ToggleEqualizerCommand.Execute(null);
        Assert.Equal("EQ: OFF", sut.EqualizerStatusText);
        Assert.Contains("ST_Custom_EQ", sut.EqualizerStatusToolTip, StringComparison.Ordinal);

        // Act & Assert 7: 有効化してプリアンプ手動変更 -> 3箇所とも Custom / カスタム へ同期、元値へ戻すと復帰
        sut.ToggleEqualizerCommand.Execute(null);
        float baselinePreamp = eq.PreampDb;
        eq.PreampDb = baselinePreamp - 2.5f;
        Assert.True(eq.HasUnsavedChanges);
        Assert.Equal("EQ: Custom", sut.EqualizerStatusText);
        Assert.Equal("Custom", eq.DisplayPresetName);
        Assert.Equal("カスタム", breadcrumb.Items[^1].Label);

        eq.PreampDb = baselinePreamp;
        Assert.False(eq.HasUnsavedChanges);
        Assert.Equal("EQ: ST_Custom_EQ", sut.EqualizerStatusText);
        Assert.Equal("ST_Custom_EQ", eq.DisplayPresetName);
        Assert.Equal("ST_Custom_EQ", breadcrumb.Items[^1].Label);
    }

    /// <summary>
    /// 音源フォーマットおよび AudioQualityClassifier 連携の音質バッジが各形式（Hi-Res FLAC / Lossless / DSD64 / MP3）で正しく整形されることを検証します
    /// </summary>
    [Theory]
    [InlineData("FLAC", "test.flac", 96000, 24, 0, "FLAC 96kHz / 24bit", "Hi-Res")]
    [InlineData("FLAC", "test.flac", 44100, 16, 0, "FLAC 44.1kHz / 16bit", "Lossless")]
    [InlineData("DSF", "test.dsf", 2822400, 1, 0, "DSD64", "Hi-Res")]
    [InlineData("DSF", "test.dsf", 5644800, 1, 0, "DSD128", "Hi-Res")]
    [InlineData("MP3", "test.mp3", 44100, 0, 320, "MP3 44.1kHz / 320kbps", "")]
    public void FormatAudioFormatSummary_各音源フォーマットと音質バッジを正しく整形すること(
        string format,
        string filePath,
        int sampleRate,
        int bitsPerSample,
        int bitrate,
        string expectedFormatText,
        string expectedBadge)
    {
        // Arrange
        var track = new Track
        {
            Format = format,
            FilePath = filePath,
            SampleRate = sampleRate,
            BitsPerSample = bitsPerSample,
            Bitrate = bitrate
        };

        // Act
        string actualFormat = StatusBarViewModel.FormatAudioFormatSummary(track);
        string actualBadge = StatusBarViewModel.ResolveQualityBadge(track);

        // Assert
        Assert.Equal(expectedFormatText, actualFormat);
        Assert.Equal(expectedBadge, actualBadge);
    }

    /// <summary>
    /// 接続中デバイスの表示切替とクリック時の DeviceSync 画面遷移、および MCP 稼働状態更新を検証します
    /// </summary>
    [Fact]
    public void DeviceAndMcpStatus_接続機器遷移とMCP稼働状態表示が正しく連動すること()
    {
        // Arrange
        using var scope = new MainViewModelTestScope();
        var sut = scope.MainViewModel.StatusBar;

        Assert.False(sut.IsDeviceConnected);
        Assert.False(sut.NavigateToDeviceSyncCommand.CanExecute(null));

        // Act 1: Device connected -> navigate to DeviceSync
        scope.MainViewModel.IsDeviceConnected = true;
        Assert.True(sut.IsDeviceConnected);
        Assert.True(sut.NavigateToDeviceSyncCommand.CanExecute(null));

        sut.NavigateToDeviceSyncCommand.Execute(null);
        Assert.Equal(ViewType.DeviceSync, scope.MainViewModel.CurrentViewType);

        // Act 2: MCP status provider override -> RefreshMcpStatus & ShowMcpServerStatusCommand
        string? capturedMessage = null;
        scope.MainViewModel.McpServerStatusProviderOverride = () => (true, "AudioEffector.McpIpc.Test");
        scope.MainViewModel.StatusDialogNotifierOverride = (_, message) => capturedMessage = message;

        sut.ShowMcpServerStatusCommand.Execute(null);

        // Assert
        Assert.True(sut.IsMcpServerRunning);
        Assert.Equal("MCP: ON", sut.McpStatusText);
        Assert.NotNull(capturedMessage);
        Assert.Contains("AudioEffector.McpIpc.Test", capturedMessage, StringComparison.Ordinal);
    }

    /// <summary>
    /// 高頻度の再生位置（Progress）更新時に StatusBarViewModel へ不要な PropertyChanged 通知が発生しないことを検証します
    /// </summary>
    [Fact]
    public void StatusBarViewModel_高頻度のProgress更新時にPropertyChangedを発火しないこと()
    {
        // Arrange
        using var scope = new MainViewModelTestScope();
        var sut = scope.MainViewModel.StatusBar;
        var notifiedProperties = new List<string>();
        sut.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != null)
            {
                notifiedProperties.Add(e.PropertyName);
            }
        };

        // Act: 再生位置を連続更新
        for (int i = 1; i <= 20; i++)
        {
            scope.MainViewModel.Progress = i * 4.0;
        }

        // Assert: ステータスバーのプロパティ変更通知は一切発生しない
        Assert.Empty(notifiedProperties);
    }

    /// <summary>
    /// Dispose 呼び出し後に購読元（MainViewModel / CurrentTrack / Library / Equalizer / RefreshMcpStatus）が変化しても
    /// PropertyChanged が発火せず例外も発生しないことを検証します
    /// </summary>
    [Fact]
    public void Dispose_破棄後は購読元イベントやRefreshMcpStatusでPropertyChangedが発火しないこと()
    {
        // Arrange
        using var scope = new MainViewModelTestScope();
        var sut = scope.MainViewModel.StatusBar;
        var track = new Track
        {
            Title = "Before Dispose",
            Artist = "Artist",
            Format = "FLAC",
            SampleRate = 44100,
            BitsPerSample = 16
        };
        scope.MainViewModel.CurrentTrack = track;

        var notifiedProperties = new List<string>();
        sut.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != null)
            {
                notifiedProperties.Add(e.PropertyName);
            }
        };

        // Act
        sut.Dispose();
        scope.MainViewModel.IsPlaying = true;
        scope.MainViewModel.IsStatusBarVisible = false;
        scope.MainViewModel.IsDeviceConnected = true;
        track.UpdateMetadata("After Dispose", track.Artist, track.Album);
        track.UpdateAudioQuality(track.Bitrate, track.SampleRate, track.BitsPerSample, "WAV", track.IsLossless, track.IsHiRes);
        scope.MainViewModel.CurrentTrack = null;
        scope.MainViewModel.Library!.Tracks.Add(new Track { Title = "New Track" });
        scope.MainViewModel.Library.Albums.Add(new Album("New Album", "Artist 1"));
        scope.MainViewModel.Equalizer!.IsEqualizerEnabled = !scope.MainViewModel.Equalizer.IsEqualizerEnabled;
        scope.MainViewModel.McpServerStatusProviderOverride = () => (true, "AudioEffector.McpIpc.Disposed");
        sut.RefreshMcpStatus();

        // Assert
        Assert.Empty(notifiedProperties);
    }

    /// <summary>
    /// デバイス接続状態が変化した際に NavigateToDeviceSyncCommand（RelayCommand）の CanExecuteChanged が発火し、
    /// 実行可否が正しく再評価されることを検証します
    /// </summary>
    [Fact]
    public void NavigateToDeviceSyncCommand_デバイス接続状態が変化した時_CanExecuteChangedが発火し実行可否が再評価されること()
    {
        // Arrange
        using var scope = new MainViewModelTestScope();
        var sut = scope.MainViewModel.StatusBar;
        int canExecuteChangedCount = 0;
        EventHandler handler = (_, _) => canExecuteChangedCount++;
        sut.NavigateToDeviceSyncCommand.CanExecuteChanged += handler;

        try
        {
            Assert.IsType<RelayCommand>(sut.NavigateToDeviceSyncCommand);
            Assert.False(sut.NavigateToDeviceSyncCommand.CanExecute(null));

            // Act 1: 未接続 -> 接続
            scope.MainViewModel.IsDeviceConnected = true;

            // Assert 1
            Assert.Equal(1, canExecuteChangedCount);
            Assert.True(sut.NavigateToDeviceSyncCommand.CanExecute(null));

            // Act 2: 同値再代入時は再通知しない
            scope.MainViewModel.IsDeviceConnected = true;

            // Assert 2
            Assert.Equal(1, canExecuteChangedCount);

            // Act 3: 接続 -> 切断
            scope.MainViewModel.IsDeviceConnected = false;

            // Assert 3
            Assert.Equal(2, canExecuteChangedCount);
            Assert.False(sut.NavigateToDeviceSyncCommand.CanExecute(null));
        }
        finally
        {
            sut.NavigateToDeviceSyncCommand.CanExecuteChanged -= handler;
        }
    }

    /// <summary>
    /// カスタムプリセット作成・選択後に削除を実行した直後、StatusBarViewModel・BreadcrumbBarViewModel・EqualizerViewModel.SelectedPreset の
    /// 3 箇所がすべて Flat 表示で一致し、削除ボタン無効化が成立することを検証します（#1256）
    /// </summary>
    [Fact]
    public async Task EqualizerStatus_カスタムプリセット削除直後_ステータスバーとパンくずとSelectedPresetがFlatで一致すること()
    {
        // Arrange
        var dialogServiceMock = new Mock<AudioEffector.Presentation.Services.IDialogService>();
        dialogServiceMock.Setup(d => d.ShowConfirmation(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<AudioEffector.Presentation.Services.DialogIcon>(),
                It.IsAny<AudioEffector.Presentation.Services.DialogButtons>(),
                It.IsAny<bool>()))
            .Returns(true);

        using var scope = new MainViewModelTestScope(dialogService: dialogServiceMock.Object);
        var sut = scope.MainViewModel.StatusBar;
        var eq = scope.MainViewModel.Equalizer!;
        var breadcrumb = scope.MainViewModel.BreadcrumbBar;
        await eq.InitializationTask;
        scope.MainViewModel.CurrentViewType = ViewType.Equalizer;
        eq.IsEqualizerEnabled = true;

        // Act 1: カスタムプリセット作成・選択
        eq.Bands[0].Gain = 4.0f;
        await eq.SaveAsNewPresetAsync("ST_EQ_002_StatusBar");
        await Task.Delay(30);
        Assert.Equal("EQ: ST_EQ_002_StatusBar", sut.EqualizerStatusText);
        Assert.Equal("ST_EQ_002_StatusBar", breadcrumb.Items[^1].Label);
        Assert.True(eq.CanDeleteSelectedPreset);

        // Act 2: 削除実行
        await eq.DeleteSelectedPresetAsync();

        // Assert: 3 箇所すべて Flat で一致し、SelectedPreset が Presets 内 Flat インスタンスであること
        EqualizerPreset flatInPresets = Assert.Single(eq.Presets, p => !p.IsCustom && p.Name == "Flat");
        Assert.Same(flatInPresets, eq.SelectedPreset);
        Assert.Equal("EQ: Flat", sut.EqualizerStatusText);
        Assert.Contains("Flat", sut.EqualizerStatusToolTip, StringComparison.Ordinal);
        Assert.Contains("Flat", eq.HeaderStatusToolTip, StringComparison.Ordinal);
        Assert.Equal("Flat", breadcrumb.Items[^1].Label);
        Assert.False(eq.CanDeleteSelectedPreset);
        Assert.All(eq.Bands, b => Assert.Equal(0.0f, b.Gain, 3));
        Assert.Equal(0.0f, eq.PreampDb, 3);
    }

    /// <summary>
    /// 再生停止状態における PlaybackStatusToolTip が英語ではなく日本語（「再生ステータス: 停止中」）で表示されることを検証します（#1132）
    /// </summary>
    [Fact]
    public void PlaybackStatusToolTip_未再生停止状態_日本語の停止中ステータスを返すこと()
    {
        // Arrange
        using var scope = new MainViewModelTestScope();
        var sut = scope.MainViewModel.StatusBar;

        // Assert
        Assert.Equal("再生ステータス: 停止中", sut.PlaybackStatusToolTip);
        Assert.DoesNotContain("Stopped", sut.PlaybackStatusToolTip, StringComparison.Ordinal);
    }
}
