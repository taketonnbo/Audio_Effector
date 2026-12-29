using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Application.Ports;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.Presentation.Helpers;
using AudioEffector.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="MainViewModel"/> におけるイベント駆動デバイス監視（デバウンス・排他再チェック・切断自動退避・限定フォールバック・リソース破棄）を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
[Collection(AppServiceProviderTestGroup.Name)]
public sealed class MainViewModelDeviceDetectionTests
{
    private sealed class ImmediateDispatcherStub : IUiDispatcher
    {
        public void Invoke(Action action) => action();

        public void BeginInvoke(Action action) => action();
    }

    private sealed class EmptyLyricsProviderStub : ILyricsProvider
    {
        public Task<LyricsDocument?> LoadLyricsAsync(Track track, CancellationToken cancellationToken = default)
            => Task.FromResult<LyricsDocument?>(null);
    }

    private sealed class IsolatedMainViewModelScope : IDisposable
    {
        private readonly IServiceProvider? _previous;
        private readonly ServiceProvider _provider;
        private readonly string _tempDir;

        public FakeToastService ToastService { get; } = new();

        public IsolatedMainViewModelScope()
        {
            _previous = App.ServiceProvider;
            _tempDir = Path.Combine(Path.GetTempPath(), $"MainVmDeviceTests_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDir);

            var services = new ServiceCollection();
            services.AddSingleton<IToastService>(ToastService);
            var eventBus = new InMemoryEventBus();
            var dispatcher = new ImmediateDispatcherStub();

            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());

            var audioServiceMock = new Mock<IAudioService>();
            audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
            audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

            var audioEngineMock = new Mock<IAudioEngine>();
            var trackRepoMock = new Mock<ITrackRepository>();
            trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<Track>());
            var favoriteRepoMock = new Mock<IFavoriteRepository>();
            favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
            var statsRepo = new InMemoryListeningStatsRepository();
            var recentRepoMock = new Mock<IRecentTrackRepository>();
            recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<RecentTrackEntry>());
            var transcodeMock = new Mock<IAudioTranscodeService>();

            var libraryService = new LibraryApplicationService(
                trackRepoMock.Object,
                favoriteRepoMock.Object,
                new TagLibMetadataExtractor(),
                eventBus);
            var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);

            services.AddSingleton<IDataDirectoryProvider>(new DataDirectoryProvider(_tempDir));
            services.AddSingleton<IEventBus>(eventBus);
            services.AddSingleton<IUiDispatcher>(dispatcher);
            services.AddSingleton(settingsMock.Object);
            services.AddSingleton(audioServiceMock.Object);
            services.AddSingleton(audioEngineMock.Object);
            services.AddSingleton<IListeningStatsRepository>(statsRepo);
            services.AddSingleton(recentRepoMock.Object);
            services.AddSingleton(transcodeMock.Object);
            services.AddSingleton(libraryService);
            services.AddSingleton(lyricsService);
            services.AddSingleton<ListeningStatsApplicationService>();

            services.AddSingleton<PlayerControlViewModel>();
            services.AddSingleton<LibraryViewModel>();
            services.AddSingleton<AlbumDetailViewModel>();
            services.AddSingleton<AllSongsViewModel>();
            services.AddSingleton<ArtistsViewModel>();
            services.AddSingleton<RecentViewModel>();
            services.AddSingleton<LyricsViewModel>();
            services.AddSingleton<ListeningStatsViewModel>();

            _provider = services.BuildServiceProvider();
            App.ServiceProvider = _provider;
        }

        public void Dispose()
        {
            App.ServiceProvider = _previous;
            _provider.Dispose();
            try
            {
                if (Directory.Exists(_tempDir))
                {
                    Directory.Delete(_tempDir, recursive: true);
                }
            }
            catch
            {
                // 一時ディレクトリ削除失敗は無視
            }
        }
    }

    /// <summary>
    /// NotifyDeviceChangeが短時間に連続発火した場合、デバウンスによりデバイス接続プローブが1回のみ実行されることを検証します。
    /// </summary>
    [Fact]
    public async Task NotifyDeviceChange_短時間に連続発火時_デバウンスにより1回のみデバイスチェックが実行されること()
    {
        // Arrange
        using var scope = new IsolatedMainViewModelScope();
        using var sut = new MainViewModel
        {
            DeviceChangeDebounceDelayMs = 180
        };

        int probeCount = 0;
        sut.DeviceConnectionProbeOverride = () =>
        {
            Interlocked.Increment(ref probeCount);
            return true;
        };

        // Act: 5 回連続で着脱イベントを通知
        for (int i = 0; i < 5; i++)
        {
            sut.NotifyDeviceChange();
            await Task.Delay(10);
        }

        bool observed = await WaitUntilAsync(() => Volatile.Read(ref probeCount) >= 1 && sut.IsDeviceConnected, timeoutMs: 3000);
        // 安定化のため少し待って追加発火がないことを確認
        await Task.Delay(220);

        // Assert
        Assert.True(observed);
        Assert.Equal(1, Volatile.Read(ref probeCount));
        Assert.True(sut.IsDeviceConnected);
    }

    /// <summary>
    /// CheckConnectedDevicesAsync実行中に再度チェック要求が到着した場合、並列実行せず完了直後に1回だけ再チェックされて最新状態が反映されることを検証します。
    /// </summary>
    [Fact]
    public async Task CheckConnectedDevicesAsync_実行中に再通知が割り込んだ場合_完了直後に1回再チェックされ最新状態が反映されること()
    {
        // Arrange
        using var scope = new IsolatedMainViewModelScope();
        using var sut = new MainViewModel();

        int probeCount = 0;
        int currentConcurrency = 0;
        int peakConcurrency = 0;
        using var firstEntered = new ManualResetEventSlim(false);
        using var releaseFirst = new ManualResetEventSlim(false);

        sut.DeviceConnectionProbeOverride = () =>
        {
            int active = Interlocked.Increment(ref currentConcurrency);
            while (true)
            {
                int observed = Volatile.Read(ref peakConcurrency);
                if (active <= observed || Interlocked.CompareExchange(ref peakConcurrency, active, observed) == observed)
                {
                    break;
                }
            }

            try
            {
                int callIndex = Interlocked.Increment(ref probeCount);
                if (callIndex == 1)
                {
                    firstEntered.Set();
                    releaseFirst.Wait(TimeSpan.FromSeconds(5));
                    return true;
                }

                // 2 回目は切断状態へ遷移
                return false;
            }
            finally
            {
                Interlocked.Decrement(ref currentConcurrency);
            }
        };

        // Act
        Task firstCheck = sut.CheckConnectedDevicesAsync();
        Assert.True(firstEntered.Wait(TimeSpan.FromSeconds(5)));

        // 実行中に 2 回連続で追加要求を投入（1 回の再チェックへ統合されること）
        await sut.CheckConnectedDevicesAsync();
        await sut.CheckConnectedDevicesAsync();

        releaseFirst.Set();
        await firstCheck;

        // Assert
        Assert.Equal(1, peakConcurrency);
        Assert.Equal(2, Volatile.Read(ref probeCount));
        Assert.False(sut.IsDeviceConnected);
    }

    /// <summary>
    /// 機器転送画面（ViewType.DeviceSync）表示中にデバイス切断が検知された場合、アルバム一覧画面（ViewType.Albums）へ自動退避することを検証します。
    /// </summary>
    [Fact]
    public async Task CheckConnectedDevicesAsync_機器転送画面表示中に切断検知時_アルバム一覧画面へ自動退避すること()
    {
        // Arrange
        using var scope = new IsolatedMainViewModelScope();
        using var sut = new MainViewModel();

        bool connected = true;
        sut.DeviceConnectionProbeOverride = () => connected;

        await sut.CheckConnectedDevicesAsync();
        Assert.True(sut.IsDeviceConnected);

        sut.CurrentViewType = ViewType.DeviceSync;
        Assert.Equal(ViewType.DeviceSync, sut.CurrentViewType);

        // Act: 切断を検知
        connected = false;
        await sut.CheckConnectedDevicesAsync();

        // Assert
        Assert.False(sut.IsDeviceConnected);
        Assert.Equal(ViewType.Albums, sut.CurrentViewType);
        Assert.False(sut.IsDeviceSyncFallbackTimerRunning);
    }

    /// <summary>
    /// 低頻度フォールバックタイマーは通常画面表示中には停止しており、機器転送画面アクティブ時のみ稼働して別画面離脱時に即座に停止することを検証します。
    /// </summary>
    [Fact]
    public void CurrentViewType_機器転送画面との往復遷移時_アクティブ時のみフォールバックタイマーが稼働すること()
    {
        // Arrange
        using var scope = new IsolatedMainViewModelScope();
        using var sut = new MainViewModel();
        sut.DeviceConnectionProbeOverride = () => true;

        // Assert (初期状態: Albums)
        Assert.Equal(ViewType.Albums, sut.CurrentViewType);
        Assert.False(sut.IsDeviceSyncFallbackTimerRunning);

        // Act 1: DeviceSync へ遷移
        sut.CurrentViewType = ViewType.DeviceSync;
        bool runningOnDeviceSync = sut.IsDeviceSyncFallbackTimerRunning;

        // Act 2: Albums へ離脱
        sut.CurrentViewType = ViewType.Albums;
        bool runningAfterLeave = sut.IsDeviceSyncFallbackTimerRunning;

        // Assert
        Assert.True(runningOnDeviceSync);
        Assert.False(runningAfterLeave);
    }

    /// <summary>
    /// Dispose後はフォールバックタイマーが停止し、NotifyDeviceChangeやCheckConnectedDevicesAsyncを呼んでもプローブ実行・例外送出が起きないことを検証します。
    /// </summary>
    [Fact]
    public async Task Dispose_破棄後にNotifyDeviceChangeおよびCheckConnectedDevicesAsync呼び出し時_安全に無視されタイマーも停止すること()
    {
        // Arrange
        using var scope = new IsolatedMainViewModelScope();
        var sut = new MainViewModel
        {
            DeviceChangeDebounceDelayMs = 20
        };

        int probeCount = 0;
        sut.DeviceConnectionProbeOverride = () =>
        {
            Interlocked.Increment(ref probeCount);
            return true;
        };

        // 起動時初回チェックと競合しないよう事前チェックを完了させてからカウンタをリセット
        await sut.CheckConnectedDevicesAsync();
        Interlocked.Exchange(ref probeCount, 0);

        sut.CurrentViewType = ViewType.DeviceSync;
        Assert.True(sut.IsDeviceSyncFallbackTimerRunning);

        // Act
        sut.Dispose();
        sut.NotifyDeviceChange();
        await sut.CheckConnectedDevicesAsync();
        await Task.Delay(80);

        // Assert
        Assert.False(sut.IsDeviceSyncFallbackTimerRunning);
        Assert.Equal(0, Volatile.Read(ref probeCount));
    }

    /// <summary>
    /// 機器転送画面表示中にデバイス構成スナップショットが変化しないフォールバックチェックが走っても、RefreshDrivesによる選択中機器・開いているフォルダのリセットが発生しないことを検証します。
    /// </summary>
    [Fact]
    public async Task CheckConnectedDevicesAsync_機器転送画面表示中にデバイス構成が不変の場合_RefreshDrivesによる選択リセットが走らないこと()
    {
        // Arrange
        using var scope = new IsolatedMainViewModelScope();
        using var sut = new MainViewModel();

        string currentSignature = @"fs:E:\";
        sut.DeviceConnectionProbeOverride = () => true;
        sut.DeviceSignatureProbeOverride = () => currentSignature;

        await sut.CheckConnectedDevicesAsync();
        sut.CurrentViewType = ViewType.DeviceSync;

        var selectedDevice = new MainViewModel.DeviceViewModel
        {
            Name = "MockUSB",
            DeviceKey = @"fs:E:\",
            Type = MainViewModel.DeviceType.FileSystem
        };
        sut.DeviceBrowser.RemovableDrives.Add(selectedDevice);
        sut.DeviceBrowser.SelectedDevice = selectedDevice;
        await sut.DeviceBrowser.CheckDeviceAlbumsAsync();
        sut.DeviceBrowser.CurrentDevicePath = @"E:\Music\Rock";

        int resetCount = 0;
        sut.DeviceBrowser.RemovableDrives.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                Interlocked.Increment(ref resetCount);
            }
        };

        // Act: 構成不変のままフォールバック相当の再チェックを実行
        await sut.CheckConnectedDevicesAsync();

        // Assert
        Assert.Equal(0, Volatile.Read(ref resetCount));
        Assert.Same(selectedDevice, sut.DeviceBrowser.SelectedDevice);
        Assert.Equal(@"E:\Music\Rock", sut.DeviceBrowser.CurrentDevicePath);
    }

    /// <summary>
    /// 機器転送画面表示中、接続状態がtrueのまま2台目のデバイス追加などで構成スナップショットが変化した場合はRefreshDrivesが実行されることを検証します。
    /// </summary>
    [Fact]
    public async Task CheckConnectedDevicesAsync_機器転送画面表示中に2台目のデバイスが追加された場合_RefreshDrivesが実行されること()
    {
        // Arrange
        using var scope = new IsolatedMainViewModelScope();
        using var sut = new MainViewModel();

        string currentSignature = @"fs:E:\";
        sut.DeviceConnectionProbeOverride = () => true;
        sut.DeviceSignatureProbeOverride = () => currentSignature;

        await sut.CheckConnectedDevicesAsync();
        sut.CurrentViewType = ViewType.DeviceSync;

        int resetCount = 0;
        sut.DeviceBrowser.RemovableDrives.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                Interlocked.Increment(ref resetCount);
            }
        };

        // Act: 1 台接続中に 2 台目が追加されたシナリオ
        currentSignature = @"fs:E:\|fs:F:\";
        await sut.CheckConnectedDevicesAsync();

        // Assert
        Assert.Equal(1, Volatile.Read(ref resetCount));
        Assert.True(sut.IsDeviceConnected);
    }

    /// <summary>
    /// 外部機器の検出時、機器転送画面表示中の切断による自動退避時、および他画面表示中の切断時に
    /// それぞれ期待される種別のトースト通知が発行されることを検証します。
    /// </summary>
    [Fact]
    public async Task CheckConnectedDevicesAsync_機器検出および切断自動退避時_期待されるトースト通知が発行されること()
    {
        // Arrange
        using var scope = new IsolatedMainViewModelScope();
        using var sut = new MainViewModel();
        bool isConnected = false;
        string signature = string.Empty;
        sut.DeviceConnectionProbeOverride = () => isConnected;
        sut.DeviceSignatureProbeOverride = () => signature;

        // Act 1: 機器検出
        isConnected = true;
        signature = @"fs:E:\";
        await sut.CheckConnectedDevicesAsync();

        // Act 2: 機器転送画面へ移動してから切断 → 自動退避
        sut.CurrentViewType = ViewType.DeviceSync;
        isConnected = false;
        signature = string.Empty;
        await sut.CheckConnectedDevicesAsync();

        // Act 3: 再接続してから Albums 画面のまま切断
        isConnected = true;
        signature = @"fs:E:\";
        await sut.CheckConnectedDevicesAsync();
        isConnected = false;
        signature = string.Empty;
        await sut.CheckConnectedDevicesAsync();

        // Assert
        Assert.Equal(ViewType.Albums, sut.CurrentViewType);
        Assert.Equal(4, scope.ToastService.Calls.Count);
        Assert.Equal(ToastType.Info, scope.ToastService.Calls[0].Type);
        Assert.Contains("外部機器を検出しました", scope.ToastService.Calls[0].Message);
        Assert.Equal(ToastType.Warning, scope.ToastService.Calls[1].Type);
        Assert.Contains("ライブラリ画面へ戻りました", scope.ToastService.Calls[1].Message);
        Assert.Equal(ToastType.Info, scope.ToastService.Calls[2].Type);
        Assert.Contains("外部機器を検出しました", scope.ToastService.Calls[2].Message);
        Assert.Equal(ToastType.Info, scope.ToastService.Calls[3].Type);
        Assert.Contains("接続が解除されました", scope.ToastService.Calls[3].Message);
    }

    /// <summary>
    /// 機器接続状態（IsDeviceConnected）の変化に応じて SwitchToDeviceSyncCommand・SwitchViewCommand・コマンドパレット候補が
    /// 即時連動し、未接続時は誤遷移を防ぎ、切断時は自動退避安全機構が維持されることを検証します。
    /// </summary>
    [Fact]
    public async Task SwitchToDeviceSyncCommand_機器接続状態変化時_CanExecuteとCanExecuteChangedおよびSwitchViewCommandが連動すること()
    {
        // Arrange
        using var scope = new IsolatedMainViewModelScope();
        using var sut = new MainViewModel();
        bool isConnected = false;
        string signature = string.Empty;
        sut.DeviceConnectionProbeOverride = () => isConnected;
        sut.DeviceSignatureProbeOverride = () => signature;

        int switchToDeviceSyncChangedCount = 0;
        int switchViewChangedCount = 0;
        sut.SwitchToDeviceSyncCommand.CanExecuteChanged += (_, _) => switchToDeviceSyncChangedCount++;
        sut.SwitchViewCommand.CanExecuteChanged += (_, _) => switchViewChangedCount++;

        // Assert: 未接続初期状態
        Assert.False(sut.IsDeviceConnected);
        Assert.False(sut.SwitchToDeviceSyncCommand.CanExecute(null));
        Assert.False(sut.SwitchViewCommand.CanExecute(ViewType.DeviceSync));
        Assert.True(sut.SwitchViewCommand.CanExecute(ViewType.Albums));

        sut.CommandPalette.Open(CommandPaletteMode.Command);
        Assert.DoesNotContain(sut.CommandPalette.Results, item => item.Id == "cmd:nav-device-sync");

        // Act: 未接続時に SwitchViewCommand で DeviceSync 遷移を試みても無視されること
        sut.SwitchViewCommand.Execute(ViewType.DeviceSync);
        Assert.Equal(ViewType.Albums, sut.CurrentViewType);

        // Act 1: 機器接続検知
        isConnected = true;
        signature = @"fs:E:\";
        await sut.CheckConnectedDevicesAsync();

        // Assert 1: 活性化・イベント発火・コマンドパレット出現・遷移可能
        Assert.True(sut.IsDeviceConnected);
        Assert.Equal(1, switchToDeviceSyncChangedCount);
        Assert.Equal(1, switchViewChangedCount);
        Assert.True(sut.SwitchToDeviceSyncCommand.CanExecute(null));
        Assert.True(sut.SwitchViewCommand.CanExecute(ViewType.DeviceSync));

        sut.CommandPalette.RefreshImmediate();
        Assert.Contains(sut.CommandPalette.Results, item => item.Id == "cmd:nav-device-sync");

        sut.SwitchToDeviceSyncCommand.Execute(null);
        Assert.Equal(ViewType.DeviceSync, sut.CurrentViewType);

        // Act 2: 機器切断検知
        isConnected = false;
        signature = string.Empty;
        await sut.CheckConnectedDevicesAsync();

        // Assert 2: 非活性化復帰・イベント発火・コマンドパレット非表示・自動退避維持
        Assert.False(sut.IsDeviceConnected);
        Assert.Equal(2, switchToDeviceSyncChangedCount);
        Assert.Equal(2, switchViewChangedCount);
        Assert.False(sut.SwitchToDeviceSyncCommand.CanExecute(null));
        Assert.False(sut.SwitchViewCommand.CanExecute(ViewType.DeviceSync));
        Assert.Equal(ViewType.Albums, sut.CurrentViewType);

        sut.CommandPalette.RefreshImmediate();
        Assert.DoesNotContain(sut.CommandPalette.Results, item => item.Id == "cmd:nav-device-sync");
        Assert.Contains(scope.ToastService.Calls, c => c.Type == ToastType.Warning && c.Message.Contains("ライブラリ画面へ戻りました"));
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
        {
            await Task.Delay(15);
        }

        return condition();
    }
}
