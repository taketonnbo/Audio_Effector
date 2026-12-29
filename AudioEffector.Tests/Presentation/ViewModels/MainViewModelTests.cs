using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Application.Ports;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Helpers;
using AudioEffector.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="MainViewModel"/> における右側タブの歌詞表示トグル・最大化モード連動・右側タブ開閉連動を検証するテストクラス
/// </summary>
public sealed class MainViewModelTests
{
    private sealed class ImmediateDispatcherStub : IUiDispatcher
    {
        public void Invoke(Action action) => action();

        public void BeginInvoke(Action action) => action();
    }

    private sealed class CurrentDispatcherStub(System.Windows.Threading.Dispatcher dispatcher) : IUiDispatcher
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

    private sealed class EmptyLyricsProviderStub : ILyricsProvider
    {
        public System.Threading.Tasks.Task<LyricsDocument?> LoadLyricsAsync(
            Track track,
            System.Threading.CancellationToken cancellationToken = default)
        {
            return System.Threading.Tasks.Task.FromResult<LyricsDocument?>(null);
        }
    }

    private sealed class ServiceProviderScope : IDisposable
    {
        private readonly IServiceProvider? _previous;
        private readonly ServiceProvider _provider;
        private readonly string _tempDataDir;

        public ServiceProviderScope(
            Func<LyricsApplicationService, IAudioService, IUiDispatcher, LrcGeneratorViewModel>? lrcGeneratorFactory = null)
        {
            _previous = App.ServiceProvider;
            _tempDataDir = Path.Combine(Path.GetTempPath(), $"MainVmTests_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDataDir);

            var services = new ServiceCollection();
            var eventBus = new InMemoryEventBus();
            var dispatcher = new ImmediateDispatcherStub();

            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());

            var audioServiceMock = new Mock<IAudioService>();
            audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
            audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

            var audioEngineMock = new Mock<IAudioEngine>();
            var trackRepoMock = new Mock<ITrackRepository>();
            trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<System.Threading.CancellationToken>()))
                .ReturnsAsync(Array.Empty<Track>());
            var favoriteRepoMock = new Mock<IFavoriteRepository>();
            favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<System.Threading.CancellationToken>()))
                .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
            var statsRepo = new InMemoryListeningStatsRepository();
            var recentRepoMock = new Mock<IRecentTrackRepository>();
            recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());
            var transcodeMock = new Mock<IAudioTranscodeService>();

            var libraryService = new LibraryApplicationService(
                trackRepoMock.Object,
                favoriteRepoMock.Object,
                new TagLibMetadataExtractor(),
                eventBus);
            var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);

            services.AddSingleton<IEventBus>(eventBus);
            services.AddSingleton<IUiDispatcher>(dispatcher);
            services.AddSingleton<IDataDirectoryProvider>(new DataDirectoryProvider(_tempDataDir));
            services.AddSingleton(settingsMock.Object);
            services.AddSingleton<IUiSettingsService>(new InMemoryUiSettingsService());
            services.AddSingleton(audioServiceMock.Object);
            services.AddSingleton(audioEngineMock.Object);
            services.AddSingleton<IListeningStatsRepository>(statsRepo);
            services.AddSingleton(recentRepoMock.Object);
            services.AddSingleton(transcodeMock.Object);
            services.AddSingleton(libraryService);
            services.AddSingleton(lyricsService);
            services.AddSingleton<ListeningStatsApplicationService>();
            services.AddSingleton<LibraryStatsApplicationService>();

            services.AddSingleton<PlayerControlViewModel>();
            services.AddSingleton<LibraryViewModel>();
            services.AddSingleton<AlbumDetailViewModel>();
            services.AddSingleton<AllSongsViewModel>();
            services.AddSingleton<ArtistsViewModel>();
            services.AddSingleton<RecentViewModel>();
            services.AddSingleton<LyricsViewModel>();
            services.AddSingleton<ListeningStatsViewModel>();

            if (lrcGeneratorFactory != null)
            {
                services.AddSingleton(lrcGeneratorFactory(lyricsService, audioServiceMock.Object, dispatcher));
            }

            _provider = services.BuildServiceProvider();
            App.ServiceProvider = _provider;
        }

        public void Dispose()
        {
            App.ServiceProvider = _previous;
            _provider.Dispose();
            try
            {
                if (Directory.Exists(_tempDataDir))
                {
                    Directory.Delete(_tempDataDir, recursive: true);
                }
            }
            catch
            {
                // 一時ディレクトリ削除失敗は無視
            }
        }
    }

    /// <summary>
    /// 楽曲未再生時は右上の拡大／縮小コマンドおよび3タブ切替がガードされ、右側拡張領域を開けないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ToggleAlbumViewSizeModeCommand_楽曲未再生時の場合_コンパクト拡張領域を開けないこと()
    {
        // Arrange
        using var scope = new ServiceProviderScope();
        using var sut = new MainViewModel();
        sut.IsRightPanelOpen = true;

        // Act
        Assert.False(sut.HasCurrentTrack);
        Assert.False(sut.CanToggleAlbumViewSizeMode);
        Assert.False(sut.ToggleAlbumViewSizeModeCommand.CanExecute(null));
        sut.ToggleAlbumViewSizeModeCommand.Execute(null);
        sut.SelectRightExtensionTabCommand.Execute(RightExtensionPanelType.Dashboard);

        // Assert
        Assert.True(sut.IsAlbumViewMaximized);
        Assert.False(sut.IsRightExtensionAreaVisible);
        Assert.Equal(RightExtensionPanelType.None, sut.ActiveRightExtensionPanel);
    }

    /// <summary>
    /// 楽曲再生中に右上の拡大／縮小ボタンでコンパクト表示へ切り替えると既定で歌詞タブが開き、
    /// 3タブ（歌詞・ダッシュボード・タグ）を排他的に切り替えられることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SelectRightExtensionTabCommand_楽曲再生中にコンパクト表示へ切替時_3タブが排他的に切り替わりIsActiveViewが連動すること()
    {
        // Arrange
        using var scope = new ServiceProviderScope();
        using var sut = new MainViewModel();
        sut.IsRightPanelOpen = true;
        sut.CurrentTrack = new Track { FilePath = @"C:\Music\Playing.flac", Title = "Playing" };

        // Act 1: 縮小ボタンでコンパクト表示へ切替 → 既定の歌詞タブ表示
        Assert.True(sut.ToggleAlbumViewSizeModeCommand.CanExecute(null));
        sut.ToggleAlbumViewSizeModeCommand.Execute(null);

        // Assert 1
        Assert.False(sut.IsAlbumViewMaximized);
        Assert.True(sut.IsRightExtensionAreaVisible);
        Assert.Equal(RightExtensionPanelType.Lyrics, sut.ActiveRightExtensionPanel);
        Assert.True(sut.IsLyricsTabSelected);
        Assert.True(sut.IsLyricsViewVisible);
        Assert.True(sut.Lyrics!.IsActiveView);
        Assert.False(sut.IsDashboardViewVisible);
        Assert.False(sut.ListeningStats!.IsActiveView);

        // Act 2: ダッシュボードタブへ切替
        sut.SelectRightExtensionTabCommand.Execute(RightExtensionPanelType.Dashboard);

        // Assert 2
        Assert.Equal(RightExtensionPanelType.Dashboard, sut.ActiveRightExtensionPanel);
        Assert.True(sut.IsDashboardTabSelected);
        Assert.True(sut.IsDashboardViewVisible);
        Assert.True(sut.ListeningStats.IsActiveView);
        Assert.False(sut.IsLyricsViewVisible);
        Assert.False(sut.Lyrics.IsActiveView);

        // Act 3: タグタブへ切替
        sut.SelectRightExtensionTabCommand.Execute(RightExtensionPanelType.Tags);

        // Assert 3
        Assert.Equal(RightExtensionPanelType.Tags, sut.ActiveRightExtensionPanel);
        Assert.True(sut.IsTagsTabSelected);
        Assert.True(sut.IsTagsViewVisible);
        Assert.False(sut.IsDashboardViewVisible);
        Assert.False(sut.ListeningStats.IsActiveView);

        // Act 4: 拡大ボタンで最大化へ戻す
        sut.ToggleAlbumViewSizeModeCommand.Execute(null);

        // Assert 4
        Assert.True(sut.IsAlbumViewMaximized);
        Assert.False(sut.IsRightExtensionAreaVisible);
        Assert.False(sut.IsTagsViewVisible);
    }

    /// <summary>
    /// 右側プレイリストの右クリックメニューから、再生中以外の曲を対象にダッシュボード・タグ・LRCエディタへ直接遷移できることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void プレイリスト右クリック導線_再生中以外の曲を指定した場合_ダッシュボードおよびタグとLRCエディタへ対象曲付きで遷移できること()
    {
        // Arrange
        using var scope = new ServiceProviderScope();
        using var sut = new MainViewModel();
        var playingTrack = new Track { FilePath = @"C:\Music\Playing.flac", Title = "Playing Song", Artist = "Artist 1" };
        var selectedTrack = new Track { FilePath = @"C:\Music\Other.flac", Title = "Other Song", Artist = "Artist 2" };
        sut.CurrentTrack = playingTrack;
        sut.IsRightPanelOpen = false;
        Assert.True(sut.IsAlbumViewMaximized);

        // Act 1: ダッシュボードを表示
        sut.OpenTrackDashboardCommand.Execute(selectedTrack);

        // Assert 1
        Assert.True(sut.IsRightPanelOpen);
        Assert.False(sut.IsAlbumViewMaximized);
        Assert.Equal(RightExtensionPanelType.Dashboard, sut.ActiveRightExtensionPanel);
        Assert.True(sut.IsDashboardViewVisible);
        Assert.Same(selectedTrack, sut.ListeningStats!.TargetTrack);
        Assert.True(sut.ListeningStats.IsShowingNonPlayingTrack);

        // Act 2: タグを表示
        sut.OpenTrackTagsCommand.Execute(selectedTrack);

        // Assert 2
        Assert.Equal(RightExtensionPanelType.Tags, sut.ActiveRightExtensionPanel);
        Assert.True(sut.IsTagsViewVisible);
        Assert.Same(selectedTrack, sut.TagsTargetTrack);
        Assert.True(sut.IsTagsShowingNonPlayingTrack);
        Assert.True(sut.CanReturnTagsToPlayingTrack);

        // Act 2b: タグタブで再生中の曲へ戻す
        sut.ReturnTagsToPlayingTrackCommand.Execute(null);
        Assert.Same(playingTrack, sut.TagsTargetTrack);
        Assert.False(sut.IsTagsShowingNonPlayingTrack);

        // Act 3: 歌詞を編集（LRCエディタ）
        sut.OpenLrcGeneratorCommand.Execute(selectedTrack);

        // Assert 3
        Assert.Equal(RightExtensionPanelType.LrcGenerator, sut.ActiveRightExtensionPanel);
        Assert.True(sut.IsLrcGeneratorViewVisible);
        Assert.True(sut.IsLyricsTabSelected);
        Assert.Same(selectedTrack, sut.LrcGenerator!.TargetTrack);
    }

    /// <summary>
    /// タグタブでピン留め中の楽曲自身が再生開始された場合、ピン留めが自動解除され後続の別楽曲遷移へ自然に追従することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void OpenTrackTags_ピン留め中の楽曲が再生開始され次曲へ遷移した場合_ピン留めが自動解除され次曲へ追従すること()
    {
        // Arrange
        using var scope = new ServiceProviderScope();
        using var sut = new MainViewModel();
        var trackA = new Track { FilePath = @"C:\Music\TrackA.flac", Title = "Track A", Artist = "Artist A" };
        var trackB = new Track { FilePath = @"C:\Music\TrackB.flac", Title = "Track B", Artist = "Artist B" };
        var trackC = new Track { FilePath = @"C:\Music\TrackC.flac", Title = "Track C", Artist = "Artist C" };
        sut.CurrentTrack = trackA;

        // Act 1: 曲 A 再生中に曲 B をタグタブへピン留め
        sut.OpenTrackTagsCommand.Execute(trackB);
        Assert.Same(trackB, sut.TagsTargetTrack);
        Assert.True(sut.IsTagsShowingNonPlayingTrack);

        // Act 2: ピン留めしていた曲 B 自身の再生を開始 → ピン留め自動解除
        sut.CurrentTrack = trackB;
        Assert.Same(trackB, sut.TagsTargetTrack);
        Assert.False(sut.IsTagsShowingNonPlayingTrack);

        // Act 3: 続いて曲 C へ遷移 → 曲 B へ戻らず曲 C へ追従すること
        sut.CurrentTrack = trackC;

        // Assert
        Assert.Same(trackC, sut.TagsTargetTrack);
        Assert.False(sut.IsTagsShowingNonPlayingTrack);
    }

    /// <summary>
    /// SmartTagsView 内の ReturnToPlayingTrackCommand を直接実行した場合でも、MainViewModel 側の TagsTargetTrack 状態が同期されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SmartTagsReturnToPlayingTrackCommand_直接実行時_MainViewModelのタグ対象状態も同期解除されること()
    {
        // Arrange
        using var scope = new ServiceProviderScope();
        using var sut = new MainViewModel();
        var playingTrack = new Track { FilePath = @"C:\Music\Playing.flac", Title = "Playing", Artist = "Artist A" };
        var selectedTrack = new Track { FilePath = @"C:\Music\Selected.flac", Title = "Selected", Artist = "Artist B" };
        sut.CurrentTrack = playingTrack;
        sut.OpenTrackTagsCommand.Execute(selectedTrack);
        Assert.True(sut.IsTagsShowingNonPlayingTrack);

        // Act: SmartTagsView 内のボタンと同様に SmartTags.ReturnToPlayingTrackCommand を直接実行
        sut.SmartTags!.ReturnToPlayingTrackCommand.Execute(null);

        // Assert
        Assert.Same(playingTrack, sut.TagsTargetTrack);
        Assert.False(sut.IsTagsShowingNonPlayingTrack);
        Assert.False(sut.CanReturnTagsToPlayingTrack);
    }

    /// <summary>
    /// 右側タブ閉鎖時は選択タブを保持したまま Lyrics.IsActiveView / ListeningStats.IsActiveView が false になり、再展開時に復帰することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void IsRightPanelOpen_拡張パネル表示中に右側タブを閉鎖および再展開した場合_選択タブ維持のままIsActiveViewが連動すること()
    {
        // Arrange
        using var scope = new ServiceProviderScope();
        using var sut = new MainViewModel();
        sut.IsRightPanelOpen = true;
        sut.CurrentTrack = new Track { FilePath = @"C:\Music\PanelToggle.flac", Title = "PanelToggle" };
        sut.ToggleAlbumViewSizeModeCommand.Execute(null);
        Assert.True(sut.IsLyricsViewVisible);
        Assert.True(sut.Lyrics!.IsActiveView);

        // Act 1: 右側タブ閉鎖
        sut.IsRightPanelOpen = false;

        // Assert 1
        Assert.Equal(RightExtensionPanelType.Lyrics, sut.ActiveRightExtensionPanel);
        Assert.False(sut.IsLyricsViewVisible);
        Assert.False(sut.Lyrics.IsActiveView);

        // Act 2: 右側タブ再展開
        sut.IsRightPanelOpen = true;

        // Assert 2
        Assert.True(sut.IsLyricsViewVisible);
        Assert.True(sut.Lyrics.IsActiveView);
    }

    /// <summary>
    /// 最大化モードかつ右側タブ閉鎖状態から OpenLrcGenerator を呼ぶと右側タブ展開・LRC 生成表示され、
    /// 戻る操作で歌詞タブ、閉じる操作で最大化表示へ戻ることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void OpenLrcGenerator_最大化状態から展開し歌詞へ戻るおよび閉鎖_期待通り排他切替と最大化復帰すること()
    {
        // Arrange
        using var scope = new ServiceProviderScope();
        using var sut = new MainViewModel();
        var track = new Track { FilePath = @"C:\Music\GeneratorTarget.flac", Title = "GeneratorTarget" };
        sut.IsRightPanelOpen = false;
        Assert.True(sut.IsAlbumViewMaximized);

        // Act 1: LRC 生成パネル展開
        sut.OpenLrcGenerator(track);

        // Assert 1
        Assert.True(sut.IsRightPanelOpen);
        Assert.False(sut.IsAlbumViewMaximized);
        Assert.Equal(RightExtensionPanelType.LrcGenerator, sut.ActiveRightExtensionPanel);
        Assert.True(sut.IsLrcGeneratorViewVisible);
        Assert.False(sut.IsLyricsViewVisible);
        Assert.False(sut.Lyrics!.IsActiveView);
        Assert.Same(track, sut.LrcGenerator!.TargetTrack);

        // Act 2: [← 歌詞へ戻る] で歌詞タブへ切替
        sut.LrcGenerator.BackToLyricsCommand.Execute(null);
        Assert.True(sut.IsLyricsViewVisible);
        Assert.True(sut.Lyrics.IsActiveView);

        // Act 3: 歌詞パネルを閉じる → 最大化へ復帰
        sut.Lyrics.ClosePanelCommand.Execute(null);

        // Assert 3
        Assert.Equal(RightExtensionPanelType.None, sut.ActiveRightExtensionPanel);
        Assert.False(sut.IsLyricsViewVisible);
        Assert.True(sut.IsAlbumViewMaximized);
    }

    private sealed class StubAlignmentEngineForMain : IAudioAlignmentEngine
    {
        public string EngineName => "StubMainEngine";
        public LrcGenerationMode? LastMode { get; private set; }

        public Task<AlignmentResult> GenerateAsync(
            AlignmentRequest request,
            IProgress<AlignmentProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            LastMode = request.Mode;
            var doc = new LyricsDocument(
                [new LyricLine(0, TimeSpan.FromSeconds(4), "再作成テスト歌詞")],
                isSynced: true,
                title: request.Title);
            return Task.FromResult(new AlignmentResult(
                doc,
                "[00:04.00]再作成テスト歌詞",
                Array.Empty<AlignmentSegment>(),
                request.Mode,
                EngineName));
        }
    }

    private sealed class StubTextEncodingServiceForMain : ITextEncodingService
    {
        public Task<TextEncodingInspectionResult> InspectAsync(string textFilePath, CancellationToken cancellationToken = default)
            => Task.FromResult(new TextEncodingInspectionResult(textFilePath, true, false, "UTF-8", 2, 2));

        public Task<string> ReadAsUtf8TextAsync(string textFilePath, bool allowEncodingConversion, CancellationToken cancellationToken = default)
            => Task.FromResult("歌詞1\n歌詞2");

        public Task SaveLrcFileAsync(string destinationPath, string lrcContent, bool overwrite, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class StubModelManagerForMain : ILocalSpeechModelManager
    {
        public LocalSpeechModelInfo GetActiveModelInfo()
            => new("base", "Whisper (base)", "ggml-base.bin", @"C:\models\ggml-base.bin", true, 140_000_000);

        public IReadOnlyList<LocalSpeechModelInfo> GetSupportedModels() => [GetActiveModelInfo()];

        public void SelectModel(string modelId) { }

        public void SetCustomModelPath(string? modelFilePath) { }

        public Task<LocalSpeechModelInfo> DownloadModelAsync(
            string? modelId = null,
            IProgress<double>? progress = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(GetActiveModelInfo());
    }

    private sealed class StubLrcParserForMain : ILrcParser
    {
        public Func<string, LyricsDocument>? ParseHandler { get; set; }

        public LyricsDocument Parse(string content) => ParseHandler is not null ? ParseHandler(content) : LyricsDocument.Empty;

        public string Format(LyricsDocument document) => "[00:04.00]再作成テスト歌詞";

        public LrcOriginType ClassifyOrigin(string lrcContent) => LrcOriginType.ManualOrExternal;
    }

    /// <summary>
    /// 同一楽曲で自動文字起こし→保存→歌詞表示へ戻る→Lyrics.RequestGenerateLrcCommand で再起動した際に、
    /// LrcGenerator.IsInputState が true となりテキスト生成と自動文字起こしの双方を再開できることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task OpenLrcGenerator_自動文字起こし保存後に歌詞パネルのLRC生成コマンドで再起動_入力状態へ復帰しテキスト生成と自動文字起こしを再開できること()
    {
        // Arrange
        var engine = new StubAlignmentEngineForMain();
        var track = new Track { FilePath = @"C:\Music\MainRecreate.flac", Title = "MainRecreate", Artist = "Artist" };
        using var scope = new ServiceProviderScope((lyricsSvc, audioSvc, dispatcher) =>
        {
            var genSvc = new LrcGenerationApplicationService(
                engine,
                new StubTextEncodingServiceForMain(),
                new StubModelManagerForMain(),
                new StubLrcParserForMain(),
                lyricsSvc);
            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(AppSettings.Default.WithLrcGeneration(lrc => lrc.WithHasAcceptedCopyrightGuideline(true)));
            return new LrcGeneratorViewModel(
                genSvc,
                audioSvc,
                dispatcher,
                selectTextFileFunc: null,
                selectModelFileFunc: null,
                openFolderAction: _ => { },
                fileExistsFunc: _ => true,
                settingsService: settingsMock.Object);
        });
        using var sut = new MainViewModel();
        sut.IsRightPanelOpen = true;
        await sut.Lyrics!.HandleAsync(new TrackChangedEvent(track, TimeSpan.Zero));

        // 初回: LRC 自動生成を起動 → 自動文字起こし実行 → 保存 → 歌詞表示へ戻る
        sut.OpenLrcGenerator(track);
        Assert.True(sut.IsLrcGeneratorViewVisible);
        await sut.LrcGenerator!.TranscribeFromAudioAsync();
        Assert.True(sut.LrcGenerator.IsPreviewState);
        await sut.LrcGenerator.ExecuteSaveAsync(overwrite: true);
        Assert.True(sut.LrcGenerator.HasSavedFile);

        sut.LrcGenerator.BackToLyricsCommand.Execute(null);
        Assert.True(sut.IsLyricsViewVisible);

        // Act 1: 歌詞パネルヘッダーの「LRC を自動生成・再生成」（RequestGenerateLrcCommand → OpenLrcGenerator）で再起動
        Assert.True(sut.Lyrics.RequestGenerateLrcCommand.CanExecute(null));
        sut.Lyrics.RequestGenerateLrcCommand.Execute(null);

        // Assert 1: 入力・待機状態へ復帰し、自動文字起こしが即座に実行可能
        Assert.True(sut.IsLrcGeneratorViewVisible);
        Assert.True(sut.LrcGenerator.IsInputState);
        Assert.False(sut.LrcGenerator.HasSavedFile);
        Assert.True(sut.LrcGenerator.TranscribeAudioCommand.CanExecute(null));

        // Act 2: テキストファイルを選択してテキストからの LRC 生成を実行
        await sut.LrcGenerator.InspectAndSelectTextFileAsync(@"C:\Lyrics\MainRecreate.txt");
        Assert.True(sut.LrcGenerator.GenerateLrcCommand.CanExecute(null));
        await sut.LrcGenerator.GenerateFromTextAsync();

        // Assert 2: テキスト生成が TextAlignment モードで完了
        Assert.True(sut.LrcGenerator.IsPreviewState);
        Assert.Equal(LrcGenerationMode.TextAlignment, engine.LastMode);
    }

    /// <summary>
    /// 既存 .lrc ファイルが存在する楽曲に対して歌詞パネルの RequestGenerateLrcCommand から開いた場合、
    /// LRC 編集画面（IsPreviewState == true）がメイン表示され、「↺ 再生成」操作時のみ入力画面へ遷移してテキスト生成・自動文字起こしを再開できることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task OpenLrcGenerator_既存Lrcが存在する楽曲を歌詞パネルから再起動_編集画面をメイン表示し再生成押下時のみ入力画面へ遷移すること()
    {
        // Arrange
        string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ae_main_lrc_edit_{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(tempDir);
        string audioPath = System.IO.Path.Combine(tempDir, "ExistingMain.flac");
        string lrcPath = System.IO.Path.Combine(tempDir, "ExistingMain.lrc");
        System.IO.File.WriteAllText(audioPath, "dummy");
        System.IO.File.WriteAllText(lrcPath, "[00:08.00]既存保存済み歌詞");

        try
        {
            var engine = new StubAlignmentEngineForMain();
            var parser = new StubLrcParserForMain
            {
                ParseHandler = _ => new LyricsDocument(
                    [new LyricLine(0, TimeSpan.FromSeconds(8), "既存保存済み歌詞")],
                    isSynced: true,
                    title: "ExistingMain"),
            };
            var track = new Track { FilePath = audioPath, Title = "ExistingMain", Artist = "Artist" };

            using var scope = new ServiceProviderScope((lyricsSvc, audioSvc, dispatcher) =>
            {
                var genSvc = new LrcGenerationApplicationService(
                    engine,
                    new StubTextEncodingServiceForMain(),
                    new StubModelManagerForMain(),
                    parser,
                    lyricsSvc);
                var settingsMock = new Mock<ISettingsService>();
                settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
                    .ReturnsAsync(AppSettings.Default.WithLrcGeneration(lrc => lrc.WithHasAcceptedCopyrightGuideline(true)));
                return new LrcGeneratorViewModel(
                    genSvc,
                    audioSvc,
                    dispatcher,
                    selectTextFileFunc: null,
                    selectModelFileFunc: null,
                    openFolderAction: _ => { },
                    fileExistsFunc: System.IO.File.Exists,
                    settingsService: settingsMock.Object);
            });
            using var sut = new MainViewModel();
            sut.IsRightPanelOpen = true;
            await sut.Lyrics!.HandleAsync(new TrackChangedEvent(track, TimeSpan.Zero));

            // Act 1: 歌詞パネルヘッダーの「LRC 自動生成・再生成」から既存 .lrc 付き楽曲を開く（OpenLrcGenerator 単体経路を検証）
            sut.Lyrics.RequestGenerateLrcCommand.Execute(null);

            // Assert 1: 既存 .lrc の手動編集画面がメイン表示される
            Assert.True(sut.IsLrcGeneratorViewVisible);
            Assert.True(sut.LrcGenerator!.IsPreviewState);
            Assert.Single(sut.LrcGenerator.PreviewLines);
            Assert.Equal("既存保存済み歌詞", sut.LrcGenerator.PreviewLines[0].Text);

            // Act 2: 「↺ 再生成」クリック時のみ入力・待機画面へ遷移し、テキスト生成・自動文字起こしを再開可能
            sut.LrcGenerator.RegenerateCommand.Execute(null);
            Assert.True(sut.LrcGenerator.IsInputState);
            Assert.True(sut.LrcGenerator.TranscribeAudioCommand.CanExecute(null));

            await sut.LrcGenerator.InspectAndSelectTextFileAsync(@"C:\Lyrics\ExistingMain.txt");
            Assert.True(sut.LrcGenerator.GenerateLrcCommand.CanExecute(null));
            await sut.LrcGenerator.GenerateFromTextAsync();
            Assert.True(sut.LrcGenerator.IsPreviewState);
            Assert.Equal(LrcGenerationMode.TextAlignment, engine.LastMode);
        }
        finally
        {
            if (System.IO.Directory.Exists(tempDir))
            {
                System.IO.Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// プレイリスト詳細表示中にデータ保存先変更で ReloadDataAfterDirectoryChange が実行された際、
    /// 新ディレクトリに存在しない旧プレイリストがクリアされプレイリスト一覧画面へ安全遷移することを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async System.Threading.Tasks.Task ReloadDataAfterDirectoryChange_プレイリスト詳細表示中に新フォルダへ切替時_不在プレイリストをクリアして一覧へ戻ること()
    {
        // Arrange
        var previousProvider = App.ServiceProvider;
        var services = new ServiceCollection();
        var eventBus = new InMemoryEventBus();
        var dispatcher = new ImmediateDispatcherStub();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var statsRepo = new InMemoryListeningStatsRepository();
        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());

        var oldPlaylist = new UserPlaylist(AudioEffector.Domain.ValueObjects.PlaylistId.From(Guid.NewGuid()), "OldList");
        IReadOnlyList<UserPlaylist> currentPlaylists = [oldPlaylist];
        var playlistRepoMock = new Mock<IPlaylistRepository>();
        playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(() => currentPlaylists);

        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            new TagLibMetadataExtractor(),
            eventBus);
        var playlistService = new PlaylistApplicationService(
            playlistRepoMock.Object,
            trackRepoMock.Object,
            eventBus,
            favoriteRepoMock.Object);
        var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);

        services.AddSingleton<IEventBus>(eventBus);
        services.AddSingleton<IUiDispatcher>(dispatcher);
        services.AddSingleton(settingsMock.Object);
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(Mock.Of<IAudioEngine>());
        services.AddSingleton<IListeningStatsRepository>(statsRepo);
        services.AddSingleton(recentRepoMock.Object);
        services.AddSingleton(Mock.Of<IAudioTranscodeService>());
        services.AddSingleton(libraryService);
        services.AddSingleton(playlistService);
        services.AddSingleton(lyricsService);
        services.AddSingleton<ListeningStatsApplicationService>();
        services.AddSingleton<PlayerControlViewModel>();
        services.AddSingleton<PlaylistViewModel>();
        services.AddSingleton<LibraryViewModel>();
        services.AddSingleton<AlbumDetailViewModel>();
        services.AddSingleton<AllSongsViewModel>();
        services.AddSingleton<ArtistsViewModel>();
        services.AddSingleton<RecentViewModel>();
        services.AddSingleton<LyricsViewModel>();
        services.AddSingleton<ListeningStatsViewModel>();

        using var provider = services.BuildServiceProvider();
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel();
            Assert.NotNull(sut.Playlist);
            await sut.Playlist!.EnsurePlaylistsLoadedAsync();
            Assert.Single(sut.Playlist.UserPlaylists);

            sut.CurrentViewType = ViewType.PlaylistTracks;
            await sut.Playlist.SelectPlaylistAsync(oldPlaylist);
            Assert.Equal("OldList", sut.Playlist.CurrentPlaylistName);

            // Act: 新ディレクトリは空のプレイリスト一覧へ切替
            currentPlaylists = [];
            sut.ReloadDataAfterDirectoryChange();

            // Assert
            Assert.Empty(sut.Playlist.UserPlaylists);
            Assert.Null(sut.Playlist.SelectedPlaylist);
            Assert.Equal(string.Empty, sut.Playlist.CurrentPlaylistName);
            Assert.Equal(ViewType.Playlists, sut.CurrentViewType);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// CurrentViewType を ListeningStats へ切り替えた際に LibraryStats.IsActiveView が連動し、
    /// 存在しないアーティストへの遷移要求時は Artists 画面へ誤遷移せず存在アーティスト時のみ遷移することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void LibraryStats統合_ビュー切替およびアーティスト遷移時_IsActiveView連動と未存在アーティスト遷移ガードが機能すること()
    {
        // Arrange
        using var scope = new ServiceProviderScope();
        using var sut = new MainViewModel();
        var track = new Track
        {
            FilePath = @"C:\Music\Aimer\song.flac",
            Title = "Song",
            Artist = "Aimer",
            Album = "Album",
        };
        sut.Library!.Tracks.Add(track);
        sut.Artists.RefreshArtists();

        // Act 1: リスニング統計画面へ切替
        sut.CurrentViewType = ViewType.ListeningStats;
        bool activeWhileOnStats = sut.LibraryStats.IsActiveView;

        // Act 2: 未存在アーティスト遷移要求（遷移せず ListeningStats に留まる）
        sut.LibraryStats.NavigateToArtistCommand.Execute("Deleted Artist");
        ViewType viewAfterMissingArtist = sut.CurrentViewType;

        // Act 3: 存在するアーティスト遷移要求（Artists 画面へ遷移し該当アーティストが選択される）
        sut.LibraryStats.NavigateToArtistCommand.Execute("Aimer");

        // Assert
        Assert.True(activeWhileOnStats);
        Assert.Equal(ViewType.ListeningStats, viewAfterMissingArtist);
        Assert.Equal(ViewType.Artists, sut.CurrentViewType);
        Assert.Equal("Aimer", sut.Artists.SelectedArtist?.Name);
        Assert.False(sut.LibraryStats.IsActiveView);
    }

    /// <summary>
    /// DI 構成で ListeningStatsApplicationService.ResetAllStats() を実行した際、
    /// StatsReset イベント単一経路により最近再生した曲・右側リスニング統計・左側ライブラリ統計の 3 画面すべてが即座に空状態へ同期されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void StatsReset同期_DI構成でResetAllStats実行時_最近再生した曲および左右統計ビューが即座に空状態へ同期されること()
    {
        // Arrange
        var previousProvider = App.ServiceProvider;
        var services = new ServiceCollection();
        var eventBus = new InMemoryEventBus();
        var dispatcher = new ImmediateDispatcherStub();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var track = new Track
        {
            FilePath = @"C:\Music\ResetSync\track01.flac",
            Title = "Sync Target",
            Artist = "Artist X",
            Album = "Album X",
            Duration = TimeSpan.FromMinutes(3),
        };
        audioServiceMock.Setup(a => a.CurrentTrack).Returns(track);

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(new[] { track });
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var playlistRepoMock = new Mock<IPlaylistRepository>();
        playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(Array.Empty<UserPlaylist>());

        var statsRepo = new InMemoryListeningStatsRepository();
        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            new TagLibMetadataExtractor(),
            eventBus);
        var playlistService = new PlaylistApplicationService(
            playlistRepoMock.Object,
            trackRepoMock.Object,
            eventBus,
            favoriteRepoMock.Object);
        var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);

        services.AddSingleton<IEventBus>(eventBus);
        services.AddSingleton<IUiDispatcher>(dispatcher);
        services.AddSingleton(settingsMock.Object);
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(Mock.Of<IAudioEngine>());
        services.AddSingleton<IListeningStatsRepository>(statsRepo);
        services.AddSingleton<IRecentTrackRepository>(statsRepo);
        services.AddSingleton(Mock.Of<IAudioTranscodeService>());
        services.AddSingleton(libraryService);
        services.AddSingleton(playlistService);
        services.AddSingleton(lyricsService);
        services.AddSingleton<ListeningStatsApplicationService>();
        services.AddSingleton<LibraryStatsApplicationService>();
        services.AddSingleton<PlayerControlViewModel>();
        services.AddSingleton<PlaylistViewModel>();
        services.AddSingleton<LibraryViewModel>();
        services.AddSingleton<AlbumDetailViewModel>();
        services.AddSingleton<AllSongsViewModel>();
        services.AddSingleton<ArtistsViewModel>();
        services.AddSingleton<RecentViewModel>();
        services.AddSingleton<LyricsViewModel>();
        services.AddSingleton<ListeningStatsViewModel>();
        services.AddSingleton<LibraryStatsViewModel>();

        using var provider = services.BuildServiceProvider();
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel();
            var statsService = provider.GetRequiredService<ListeningStatsApplicationService>();
            Assert.Same(statsService, sut.ListeningStatsService);

            sut.Recent.RecordTrack(track);
            statsService.RecordPlaybackCompleted(track);
            sut.ListeningStats!.Refresh();
            sut.LibraryStats.Refresh();

            Assert.Single(sut.Recent.FilteredEntries);
            Assert.Equal(1, sut.ListeningStats.TotalPlayCount);
            Assert.Equal(1, sut.LibraryStats.TotalPlayCount);

            // Act: StatsReset 単一経路による全リセット
            bool succeeded = statsService.ResetAllStats();

            // Assert: 3 画面すべてが空状態へ即時同期されること
            Assert.True(succeeded);
            Assert.Empty(sut.Recent.FilteredEntries);
            Assert.Equal(0, sut.ListeningStats.TotalPlayCount);
            Assert.Empty(sut.ListeningStats.TopPlayedTracks);
            Assert.Equal(0, sut.LibraryStats.TotalPlayCount);
            Assert.Empty(sut.LibraryStats.TopTracks);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// 統計関連サービスおよび ViewModel が DI 未登録のフォールバック生成経路でも、
    /// Recent・ListeningStats・LibraryStats が単一のリポジトリおよび ListeningStatsApplicationService を共有し、
    /// ResetAllStats 実行時に 3 画面すべてが即座に空状態へ同期されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void StatsReset同期_フォールバック生成経路でResetAllStats実行時_共有インスタンス経由で3画面すべてが空状態へ同期されること()
    {
        // Arrange
        var previousProvider = App.ServiceProvider;
        string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AudioEffector_FallbackReset_{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(tempDir);

        var services = new ServiceCollection();
        var dataDirectoryProvider = new DataDirectoryProvider(tempDir);
        var dispatcher = new ImmediateDispatcherStub();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var track = new Track
        {
            FilePath = @"C:\Music\FallbackSync\track01.flac",
            Title = "Fallback Target",
            Artist = "Artist Y",
            Album = "Album Y",
            Duration = TimeSpan.FromMinutes(3),
        };
        audioServiceMock.Setup(a => a.CurrentTrack).Returns(track);

        // 統計リポジトリ・統計サービス・各統計/履歴 ViewModel は意図的に未登録とし、フォールバック生成経路を検証する
        services.AddSingleton<IDataDirectoryProvider>(dataDirectoryProvider);
        services.AddSingleton<IUiDispatcher>(dispatcher);
        services.AddSingleton(settingsMock.Object);
        services.AddSingleton(audioServiceMock.Object);

        using var provider = services.BuildServiceProvider();
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel();
            Assert.NotNull(sut.ListeningStatsService);

            sut.Recent.RecordTrack(track);
            sut.ListeningStatsService!.RecordPlaybackCompleted(track);
            sut.ListeningStats!.Refresh();
            sut.LibraryStats.Refresh();

            Assert.Single(sut.Recent.FilteredEntries);
            Assert.Equal(1, sut.ListeningStats.TotalPlayCount);
            Assert.Equal(1, sut.LibraryStats.TotalPlayCount);

            // Act: フォールバック生成された共有サービスから全リセット
            bool succeeded = sut.ListeningStatsService!.ResetAllStats();

            // Assert: リポジトリとサービスが共有され 3 画面すべてが空状態へ即時同期されること
            Assert.True(succeeded);
            Assert.Empty(sut.Recent.FilteredEntries);
            Assert.Equal(0, sut.ListeningStats.TotalPlayCount);
            Assert.Empty(sut.ListeningStats.TopPlayedTracks);
            Assert.Equal(0, sut.LibraryStats.TotalPlayCount);
            Assert.Empty(sut.LibraryStats.TopTracks);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
            if (System.IO.Directory.Exists(tempDir))
            {
                System.IO.Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// AutoPlayNextAlbum が有効（既定 true）かつリピート OFF の状態でアルバム再生が終了した際、
    /// 次のアルバムが再生キューへ設定され再生開始されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void PlaylistEnded_AutoPlayNextAlbumが有効の場合_次のアルバムが再生キューに追加され再生開始されること()
    {
        // Arrange
        var previousProvider = App.ServiceProvider;
        var services = new ServiceCollection();
        var eventBus = new InMemoryEventBus();
        var dispatcher = new ImmediateDispatcherStub();

        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default.WithPlayback(p => p.WithAutoPlayNextAlbum(true)));

        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());
        var transcodeMock = new Mock<IAudioTranscodeService>();
        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            new TagLibMetadataExtractor(),
            eventBus);
        var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);

        services.AddSingleton<IEventBus>(eventBus);
        services.AddSingleton<IUiDispatcher>(dispatcher);
        services.AddSingleton(settingsMock.Object);
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(new Mock<IAudioEngine>().Object);
        services.AddSingleton<IListeningStatsRepository>(new InMemoryListeningStatsRepository());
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

        using var provider = services.BuildServiceProvider();
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel();
            var album1Track = new Track { FilePath = @"C:\Music\Album1\01.flac", Title = "Track 1", Album = "Album 1", Artist = "Artist 1" };
            var album2Track = new Track { FilePath = @"C:\Music\Album2\01.flac", Title = "Track 2", Album = "Album 2", Artist = "Artist 2" };
            var album1 = new Album("Album 1", "Artist 1");
            album1.AddTrack(album1Track);
            var album2 = new Album("Album 2", "Artist 2");
            album2.AddTrack(album2Track);

            sut.Albums.Add(album1);
            sut.Albums.Add(album2);
            sut.CurrentAlbum = album1;
            sut.CurrentTrack = album1Track;
            sut.IsAlbumRepeat = false;

            // Act
            audioServiceMock.Raise(a => a.PlaylistEnded += null, audioServiceMock.Object, EventArgs.Empty);

            // Assert
            Assert.True(sut.AutoPlayNextAlbum);
            audioServiceMock.Verify(
                a => a.PlayPlaylistAsync(
                    It.Is<IReadOnlyList<Track>>(tracks => System.Linq.Enumerable.SequenceEqual(tracks, new[] { album2Track })),
                    album2Track,
                    null,
                    null,
                    "Album 2",
                    0,
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// AutoPlayNextAlbum が無効（false）の状態でアルバム再生が終了した際、
    /// 次のアルバムへ移行せず再生キュー追加・再生開始が行われないこと、および設定再同期により挙動が切り替わることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void PlaylistEnded_AutoPlayNextAlbumが無効および設定切替時_無効時は停止を維持し有効化後に次アルバムへ移行すること()
    {
        // Arrange
        var previousProvider = App.ServiceProvider;
        var services = new ServiceCollection();
        var eventBus = new InMemoryEventBus();
        var dispatcher = new ImmediateDispatcherStub();

        var currentSettings = AppSettings.Default.WithPlayback(p => p.WithAutoPlayNextAlbum(false));
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => currentSettings);

        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());
        var transcodeMock = new Mock<IAudioTranscodeService>();
        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            new TagLibMetadataExtractor(),
            eventBus);
        var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);

        services.AddSingleton<IEventBus>(eventBus);
        services.AddSingleton<IUiDispatcher>(dispatcher);
        services.AddSingleton(settingsMock.Object);
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(new Mock<IAudioEngine>().Object);
        services.AddSingleton<IListeningStatsRepository>(new InMemoryListeningStatsRepository());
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

        using var provider = services.BuildServiceProvider();
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel();
            var album1Track = new Track { FilePath = @"C:\Music\Album1\01.flac", Title = "Track 1", Album = "Album 1", Artist = "Artist 1" };
            var album2Track = new Track { FilePath = @"C:\Music\Album2\01.flac", Title = "Track 2", Album = "Album 2", Artist = "Artist 2" };
            var album1 = new Album("Album 1", "Artist 1");
            album1.AddTrack(album1Track);
            var album2 = new Album("Album 2", "Artist 2");
            album2.AddTrack(album2Track);

            sut.Albums.Add(album1);
            sut.Albums.Add(album2);
            sut.CurrentAlbum = album1;
            sut.CurrentTrack = album1Track;
            sut.IsAlbumRepeat = false;

            // Act 1: 初期設定が false の状態で再生終了
            audioServiceMock.Raise(a => a.PlaylistEnded += null, audioServiceMock.Object, EventArgs.Empty);

            // Assert 1: 次アルバムへの自動移行・再生は行われないこと
            Assert.False(sut.AutoPlayNextAlbum);
            audioServiceMock.Verify(
                a => a.PlayPlaylistAsync(
                    It.IsAny<IReadOnlyList<Track>>(),
                    It.IsAny<Track?>(),
                    It.IsAny<bool?>(),
                    It.IsAny<bool?>(),
                    It.IsAny<string?>(),
                    It.IsAny<int?>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);

            // Act 2: 設定を true へ変更して再同期した後に再生終了
            currentSettings = currentSettings.WithPlayback(p => p.WithAutoPlayNextAlbum(true));
            sut.ReloadAutoPlayNextAlbumSetting();
            audioServiceMock.Raise(a => a.PlaylistEnded += null, audioServiceMock.Object, EventArgs.Empty);

            // Assert 2: 次のアルバムへ自動移行・再生されること
            Assert.True(sut.AutoPlayNextAlbum);
            audioServiceMock.Verify(
                a => a.PlayPlaylistAsync(
                    It.Is<IReadOnlyList<Track>>(tracks => System.Linq.Enumerable.SequenceEqual(tracks, new[] { album2Track })),
                    album2Track,
                    null,
                    null,
                    "Album 2",
                    0,
                    It.IsAny<CancellationToken>()),
                Times.Once);

            // Act 3: リアルタイム反映で false に戻した後に再度再生終了
            sut.ApplyAutoPlayNextAlbum(false);
            audioServiceMock.Raise(a => a.PlaylistEnded += null, audioServiceMock.Object, EventArgs.Empty);

            // Assert 3: 追加の再生呼び出しは増えないこと
            Assert.False(sut.AutoPlayNextAlbum);
            audioServiceMock.Verify(
                a => a.PlayPlaylistAsync(
                    It.Is<IReadOnlyList<Track>>(tracks => System.Linq.Enumerable.SequenceEqual(tracks, new[] { album2Track })),
                    album2Track,
                    null,
                    null,
                    "Album 2",
                    0,
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// タブ背景設定がタブ切替（共通設定・個別設定・AlbumDetail からの親タブ継承）・カスタム画像読み込み（Freeze 済み＆破損/不存在フォールバック）・
    /// アルバムアート追従・リアルタイム反映に対して正しく動作することを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task タブ背景設定_タブ切替カスタム画像およびアルバムアート追従時_有効背景が正しく解決および安全フォールバックされること()
    {
        // Arrange
        var previousProvider = App.ServiceProvider;
        string validPngPath = Path.Combine(Path.GetTempPath(), $"ae_main_bg_{Guid.NewGuid():N}.png");
        string brokenPngPath = Path.Combine(Path.GetTempPath(), $"ae_main_bg_broken_{Guid.NewGuid():N}.png");
        string missingPngPath = Path.Combine(Path.GetTempPath(), $"ae_main_bg_missing_{Guid.NewGuid():N}.png");

        byte[] pngBytes = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        File.WriteAllBytes(validPngPath, pngBytes);
        File.WriteAllText(brokenPngPath, "not a valid png file");

        try
        {
            var services = new ServiceCollection();
            var eventBus = new InMemoryEventBus();
            var dispatcher = new ImmediateDispatcherStub();
            var currentUiSettings = new UiSettings
            {
                DefaultTabBackground = new TabBackgroundConfig
                {
                    BackgroundType = TabBackgroundType.Default
                },
                TabBackgrounds = new Dictionary<string, TabBackgroundConfig>
                {
                    [nameof(ViewType.Albums)] = new TabBackgroundConfig
                    {
                        BackgroundType = TabBackgroundType.CustomImage,
                        ImagePath = validPngPath,
                        Opacity = 0.6,
                        BlurRadius = 15.0
                    },
                    [nameof(ViewType.AllSongs)] = new TabBackgroundConfig
                    {
                        BackgroundType = TabBackgroundType.AlbumArt,
                        Opacity = 0.4,
                        BlurRadius = 0.0
                    },
                    [nameof(ViewType.Artists)] = new TabBackgroundConfig
                    {
                        BackgroundType = TabBackgroundType.CustomImage,
                        ImagePath = brokenPngPath,
                        Opacity = 0.5,
                        BlurRadius = 10.0
                    },
                    [nameof(ViewType.Folders)] = new TabBackgroundConfig
                    {
                        BackgroundType = TabBackgroundType.CustomImage,
                        ImagePath = missingPngPath,
                        Opacity = 0.5,
                        BlurRadius = 10.0
                    }
                }
            };

            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
            var uiSettingsMock = new Mock<IUiSettingsService>();
            uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => currentUiSettings);

            var audioServiceMock = new Mock<IAudioService>();
            audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
            audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

            var trackRepoMock = new Mock<ITrackRepository>();
            trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
            var favoriteRepoMock = new Mock<IFavoriteRepository>();
            favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
            var recentRepoMock = new Mock<IRecentTrackRepository>();
            recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());
            var transcodeMock = new Mock<IAudioTranscodeService>();
            var libraryService = new LibraryApplicationService(
                trackRepoMock.Object,
                favoriteRepoMock.Object,
                new TagLibMetadataExtractor(),
                eventBus);
            var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);

            services.AddSingleton<IEventBus>(eventBus);
            services.AddSingleton<IUiDispatcher>(dispatcher);
            services.AddSingleton(settingsMock.Object);
            services.AddSingleton(uiSettingsMock.Object);
            services.AddSingleton(audioServiceMock.Object);
            services.AddSingleton(new Mock<IAudioEngine>().Object);
            services.AddSingleton<IListeningStatsRepository>(new InMemoryListeningStatsRepository());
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

            using var provider = services.BuildServiceProvider();
            App.ServiceProvider = provider;

            using var sut = new MainViewModel();
            await sut.WaitForPendingTabBackgroundLoadAsync();

            // Assert 1: 初期ビュー（Albums）はカスタム画像が Freeze 済みで表示されること
            Assert.Equal(ViewType.Albums, sut.CurrentViewType);
            Assert.True(sut.IsTabBackgroundVisible);
            Assert.True(sut.HasTabBackgroundBlur);
            Assert.NotNull(sut.CurrentTabBackgroundImageSource);
            Assert.True(sut.CurrentTabBackgroundImageSource!.IsFrozen);
            Assert.Equal(0.6, sut.CurrentTabBackgroundOpacity);
            Assert.Equal(15.0, sut.CurrentTabBackgroundBlurRadius);

            // Act & Assert 2: AlbumDetail は親タブ Albums の背景設定を継承すること
            sut.CurrentViewType = ViewType.AlbumDetail;
            await sut.WaitForPendingTabBackgroundLoadAsync();
            Assert.True(sut.IsTabBackgroundVisible);
            Assert.Equal(0.6, sut.CurrentTabBackgroundOpacity);

            // Act & Assert 3: 破損画像・不存在パスは安全に非表示へフォールバックすること
            sut.CurrentViewType = ViewType.Artists;
            await sut.WaitForPendingTabBackgroundLoadAsync();
            Assert.False(sut.IsTabBackgroundVisible);
            Assert.Null(sut.CurrentTabBackgroundImageSource);

            sut.CurrentViewType = ViewType.Folders;
            await sut.WaitForPendingTabBackgroundLoadAsync();
            Assert.False(sut.IsTabBackgroundVisible);
            Assert.Null(sut.CurrentTabBackgroundImageSource);

            // Act & Assert 4: Default 設定タブ（Recent）は完全に非表示・ぼかし無しであること
            sut.CurrentViewType = ViewType.Recent;
            await sut.WaitForPendingTabBackgroundLoadAsync();
            Assert.False(sut.IsTabBackgroundVisible);
            Assert.False(sut.HasTabBackgroundBlur);

            // Act & Assert 5: AlbumArt 設定タブ（AllSongs）は未再生時は非表示、NowPlayingImage 設定で自動追従すること
            sut.CurrentViewType = ViewType.AllSongs;
            await sut.WaitForPendingTabBackgroundLoadAsync();
            Assert.False(sut.IsTabBackgroundVisible);

            using var ms = new MemoryStream(pngBytes);
            var albumArt = new BitmapImage();
            albumArt.BeginInit();
            albumArt.CacheOption = BitmapCacheOption.OnLoad;
            albumArt.StreamSource = ms;
            albumArt.EndInit();
            albumArt.Freeze();

            sut.NowPlayingImage = albumArt;
            await sut.WaitForPendingTabBackgroundLoadAsync();
            Assert.True(sut.IsTabBackgroundVisible);
            Assert.Same(albumArt, sut.CurrentTabBackgroundImageSource);
            Assert.Equal(0.4, sut.CurrentTabBackgroundOpacity);
            Assert.False(sut.HasTabBackgroundBlur); // BlurRadius = 0 のため事前ブラー非適用

            // Act & Assert 6: リアルタイム反映で Default に戻すと即時非表示になること
            sut.ApplyTabBackgroundSettings(
                new TabBackgroundConfig { BackgroundType = TabBackgroundType.Default },
                new Dictionary<string, TabBackgroundConfig>());
            await sut.WaitForPendingTabBackgroundLoadAsync();
            Assert.False(sut.IsTabBackgroundVisible);
            Assert.Null(sut.CurrentTabBackgroundImageSource);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
            if (File.Exists(validPngPath))
            {
                File.Delete(validPngPath);
            }

            if (File.Exists(brokenPngPath))
            {
                File.Delete(brokenPngPath);
            }
        }
    }

    /// <summary>
    /// 連続したタブ切替や設定変更によって古い非同期背景読み込みが後から完了した場合でも、
    /// 世代番号ガードにより最新タブの背景状態が上書きされないことを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task タブ背景設定_連続タブ切替で古い非同期読み込みが遅延完了する場合_世代番号ガードで最新状態を維持すること()
    {
        // Arrange
        var previousProvider = App.ServiceProvider;
        byte[] pngBytes = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

        static BitmapImage CreateFrozenImage(byte[] bytes)
        {
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }

        var staleImage = CreateFrozenImage(pngBytes);
        var latestImage = CreateFrozenImage(pngBytes);
        var firstLoadTcs = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondLoadTcs = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            var services = new ServiceCollection();
            var eventBus = new InMemoryEventBus();
            var dispatcher = new ImmediateDispatcherStub();
            var currentUiSettings = new UiSettings
            {
                DefaultTabBackground = new TabBackgroundConfig
                {
                    BackgroundType = TabBackgroundType.Default
                }
            };

            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
            var uiSettingsMock = new Mock<IUiSettingsService>();
            uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => currentUiSettings);

            var audioServiceMock = new Mock<IAudioService>();
            audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
            audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

            var trackRepoMock = new Mock<ITrackRepository>();
            trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
            var favoriteRepoMock = new Mock<IFavoriteRepository>();
            favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
            var recentRepoMock = new Mock<IRecentTrackRepository>();
            recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());
            var transcodeMock = new Mock<IAudioTranscodeService>();
            var libraryService = new LibraryApplicationService(
                trackRepoMock.Object,
                favoriteRepoMock.Object,
                new TagLibMetadataExtractor(),
                eventBus);
            var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);

            services.AddSingleton<IEventBus>(eventBus);
            services.AddSingleton<IUiDispatcher>(dispatcher);
            services.AddSingleton(settingsMock.Object);
            services.AddSingleton(uiSettingsMock.Object);
            services.AddSingleton(audioServiceMock.Object);
            services.AddSingleton(new Mock<IAudioEngine>().Object);
            services.AddSingleton<IListeningStatsRepository>(new InMemoryListeningStatsRepository());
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

            using var provider = services.BuildServiceProvider();
            App.ServiceProvider = provider;

            using var sut = new MainViewModel();
            sut.TabBackgroundCustomImageLoaderOverride = (path, _, _, _) =>
                string.Equals(path, "stale.png", StringComparison.Ordinal)
                    ? firstLoadTcs.Task
                    : secondLoadTcs.Task;

            // Act 1: 遅延読み込みとなるタブ A（Albums）と最新タブ B（Artists）を連続適用
            sut.ApplyTabBackgroundSettings(
                new TabBackgroundConfig { BackgroundType = TabBackgroundType.Default },
                new Dictionary<string, TabBackgroundConfig>
                {
                    [nameof(ViewType.Albums)] = new TabBackgroundConfig
                    {
                        BackgroundType = TabBackgroundType.CustomImage,
                        ImagePath = "stale.png",
                        Opacity = 0.3,
                        BlurRadius = 10.0
                    },
                    [nameof(ViewType.Artists)] = new TabBackgroundConfig
                    {
                        BackgroundType = TabBackgroundType.CustomImage,
                        ImagePath = "latest.png",
                        Opacity = 0.8,
                        BlurRadius = 25.0
                    }
                });
            Task staleLoadTask = sut.WaitForPendingTabBackgroundLoadAsync();

            sut.CurrentViewType = ViewType.Artists;
            Task latestLoadTask = sut.WaitForPendingTabBackgroundLoadAsync();

            // Act 2: 最新タブの読み込みが先に完了し、その後に古いタブの読み込みが完了する
            secondLoadTcs.SetResult(latestImage);
            await latestLoadTask;

            firstLoadTcs.SetResult(staleImage);
            await staleLoadTask;

            // Assert: 古い読み込み結果で最新タブの背景状態が上書きされないこと
            Assert.True(sut.IsTabBackgroundVisible);
            Assert.Same(latestImage, sut.CurrentTabBackgroundImageSource);
            Assert.Equal(0.8, sut.CurrentTabBackgroundOpacity);
            Assert.Equal(25.0, sut.CurrentTabBackgroundBlurRadius);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// RunOnUiThreadAsync にシャットダウン済みの Dispatcher が渡された場合、
    /// ワーカースレッド等からアクションを実行せず安全にスキップすることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task RunOnUiThreadAsync_シャットダウン済みDispatcher指定時_アクションを実行せず安全にスキップすること()
    {
        // Arrange
        System.Windows.Threading.Dispatcher? shutdownDispatcher = null;
        WpfStaTestHelper.RunInStaThread(() =>
        {
            shutdownDispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        });

        Assert.NotNull(shutdownDispatcher);
        Assert.True(shutdownDispatcher!.HasShutdownFinished);
        bool executed = false;

        // Act
        await MainViewModel.RunOnUiThreadAsync(() => executed = true, shutdownDispatcher);

        // Assert
        Assert.False(executed);
    }

    /// <summary>
    /// MainViewModel 起動直後は非表示サブ ViewModel の IsActiveView および Playlist 初回ロードが未実行であり、
    /// CurrentViewType 切替に連動して各画面の IsActiveView と Playlist 遅延読み込みが動作することを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async System.Threading.Tasks.Task CurrentViewType_ビュー切替時_AllSongsとArtistsとRecentのIsActiveViewとPlaylist遅延ロードが連動すること()
    {
        // Arrange
        var previousProvider = App.ServiceProvider;
        var services = new ServiceCollection();
        var eventBus = new InMemoryEventBus();
        var dispatcher = new ImmediateDispatcherStub();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var playlist = new UserPlaylist(AudioEffector.Domain.ValueObjects.PlaylistId.From(Guid.NewGuid()), "LazyList");
        var playlistRepoMock = new Mock<IPlaylistRepository>();
        playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync([playlist]);
        var statsRepo = new InMemoryListeningStatsRepository();

        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            new TagLibMetadataExtractor(),
            eventBus);
        var playlistService = new PlaylistApplicationService(
            playlistRepoMock.Object,
            trackRepoMock.Object,
            eventBus,
            favoriteRepoMock.Object);
        var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);

        services.AddSingleton<IEventBus>(eventBus);
        services.AddSingleton<IUiDispatcher>(dispatcher);
        services.AddSingleton(settingsMock.Object);
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(Mock.Of<IAudioEngine>());
        services.AddSingleton<IListeningStatsRepository>(statsRepo);
        services.AddSingleton<IRecentTrackRepository>(statsRepo);
        services.AddSingleton(Mock.Of<IAudioTranscodeService>());
        services.AddSingleton(libraryService);
        services.AddSingleton(playlistService);
        services.AddSingleton(lyricsService);
        services.AddSingleton<ListeningStatsApplicationService>();
        services.AddSingleton<PlayerControlViewModel>();
        services.AddSingleton<PlaylistViewModel>();
        services.AddSingleton<LibraryViewModel>();
        services.AddSingleton<AlbumDetailViewModel>();
        services.AddSingleton<AllSongsViewModel>();
        services.AddSingleton<ArtistsViewModel>();
        services.AddSingleton<RecentViewModel>();
        services.AddSingleton<LyricsViewModel>();
        services.AddSingleton<ListeningStatsViewModel>();

        using var provider = services.BuildServiceProvider();
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel();

            // Assert 1: 起動直後は非表示 ViewModel の IsActiveView および Playlist / お気に入り同期ロードが走らないこと
            Assert.False(sut.AllSongs.IsActiveView);
            Assert.False(sut.Artists.IsActiveView);
            Assert.False(sut.Recent.IsActiveView);
            Assert.False(sut.Recent.IsLoaded);
            Assert.False(sut.Playlist!.IsPlaylistsLoaded);
            Assert.False(sut.Library!.IsFavoritesLoaded);
            playlistRepoMock.Verify(r => r.GetAllAsync(It.IsAny<System.Threading.CancellationToken>()), Times.Never);
            favoriteRepoMock.Verify(r => r.GetAllAsync(It.IsAny<System.Threading.CancellationToken>()), Times.Never);

            // Act & Assert 2: ビュー切替連動
            sut.CurrentViewType = ViewType.AllSongs;
            Assert.True(sut.AllSongs.IsActiveView);
            Assert.False(sut.Artists.IsActiveView);
            Assert.False(sut.Recent.IsActiveView);

            sut.CurrentViewType = ViewType.Artists;
            Assert.False(sut.AllSongs.IsActiveView);
            Assert.True(sut.Artists.IsActiveView);
            Assert.False(sut.Recent.IsActiveView);

            sut.CurrentViewType = ViewType.Recent;
            Assert.False(sut.Artists.IsActiveView);
            Assert.True(sut.Recent.IsActiveView);
            Assert.True(sut.Recent.IsLoaded);

            sut.CurrentViewType = ViewType.Playlists;
            await sut.Playlist.EnsurePlaylistsLoadedAsync();
            Assert.True(sut.Playlist.IsPlaylistsLoaded);
            Assert.Equal("LazyList", Assert.Single(sut.Playlist.UserPlaylists).Name);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// お気に入りタブ（ViewType.Favorites）およびプレイリスト内楽曲（ViewType.PlaylistTracks）切替時に、
    /// 個別設定 → すべてのタブ共通設定の優先順で CurrentTabBackgroundImageSource / IsTabBackgroundVisible が反映されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task タブ背景設定_お気に入りおよびプレイリスト内楽曲タブ切替時_個別設定から全体共通設定の優先順で反映されること()
    {
        // Arrange
        var previousProvider = App.ServiceProvider;
        string commonPngPath = Path.Combine(Path.GetTempPath(), $"ae_fav_common_{Guid.NewGuid():N}.png");
        string favPngPath = Path.Combine(Path.GetTempPath(), $"ae_fav_custom_{Guid.NewGuid():N}.png");

        byte[] pngBytes = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        File.WriteAllBytes(commonPngPath, pngBytes);
        File.WriteAllBytes(favPngPath, pngBytes);

        try
        {
            var services = new ServiceCollection();
            var eventBus = new InMemoryEventBus();
            var dispatcher = new ImmediateDispatcherStub();
            var currentUiSettings = new UiSettings
            {
                DefaultTabBackground = new TabBackgroundConfig
                {
                    BackgroundType = TabBackgroundType.CustomImage,
                    ImagePath = commonPngPath,
                    Opacity = 0.5,
                    BlurRadius = 0.0
                },
                TabBackgrounds = new Dictionary<string, TabBackgroundConfig>
                {
                    [nameof(ViewType.Favorites)] = new TabBackgroundConfig
                    {
                        BackgroundType = TabBackgroundType.CustomImage,
                        ImagePath = favPngPath,
                        Opacity = 0.8,
                        BlurRadius = 0.0
                    },
                    [nameof(ViewType.Playlists)] = new TabBackgroundConfig
                    {
                        BackgroundType = TabBackgroundType.AlbumArt,
                        Opacity = 0.4,
                        BlurRadius = 0.0
                    }
                }
            };

            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
            var uiSettingsMock = new Mock<IUiSettingsService>();
            uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => currentUiSettings);

            var audioServiceMock = new Mock<IAudioService>();
            audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
            audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

            var trackRepoMock = new Mock<ITrackRepository>();
            trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
            var favoriteRepoMock = new Mock<IFavoriteRepository>();
            favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
            var recentRepoMock = new Mock<IRecentTrackRepository>();
            recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());
            var transcodeMock = new Mock<IAudioTranscodeService>();
            var libraryService = new LibraryApplicationService(
                trackRepoMock.Object,
                favoriteRepoMock.Object,
                new TagLibMetadataExtractor(),
                eventBus);
            var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);

            services.AddSingleton<IEventBus>(eventBus);
            services.AddSingleton<IUiDispatcher>(dispatcher);
            services.AddSingleton(settingsMock.Object);
            services.AddSingleton(uiSettingsMock.Object);
            services.AddSingleton(audioServiceMock.Object);
            services.AddSingleton(new Mock<IAudioEngine>().Object);
            services.AddSingleton<IListeningStatsRepository>(new InMemoryListeningStatsRepository());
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

            using var provider = services.BuildServiceProvider();
            App.ServiceProvider = provider;

            using var sut = new MainViewModel();
            await sut.WaitForPendingTabBackgroundLoadAsync();

            // Act & Assert 1: Favorites 個別設定が全体共通設定より優先されること
            sut.CurrentViewType = ViewType.Favorites;
            await sut.WaitForPendingTabBackgroundLoadAsync();
            Assert.True(sut.IsTabBackgroundVisible);
            Assert.NotNull(sut.CurrentTabBackgroundImageSource);
            Assert.Equal(0.8, sut.CurrentTabBackgroundOpacity);

            // Act & Assert 2: Favorites 個別設定を外すと全体共通設定へフォールバックすること
            sut.ApplyTabBackgroundSettings(
                currentUiSettings.DefaultTabBackground,
                new Dictionary<string, TabBackgroundConfig>
                {
                    [nameof(ViewType.Playlists)] = currentUiSettings.TabBackgrounds[nameof(ViewType.Playlists)]
                });
            await sut.WaitForPendingTabBackgroundLoadAsync();
            Assert.True(sut.IsTabBackgroundVisible);
            Assert.NotNull(sut.CurrentTabBackgroundImageSource);
            Assert.Equal(0.5, sut.CurrentTabBackgroundOpacity);

            // Act & Assert 3: 全体共通設定を Default にすると Favorites でも非表示になること
            sut.ApplyTabBackgroundSettings(
                new TabBackgroundConfig { BackgroundType = TabBackgroundType.Default },
                new Dictionary<string, TabBackgroundConfig>
                {
                    [nameof(ViewType.Playlists)] = currentUiSettings.TabBackgrounds[nameof(ViewType.Playlists)]
                });
            await sut.WaitForPendingTabBackgroundLoadAsync();
            Assert.False(sut.IsTabBackgroundVisible);
            Assert.Null(sut.CurrentTabBackgroundImageSource);

            // Act & Assert 4: PlaylistTracks は親タブ Playlists の AlbumArt 設定を継承すること
            using var ms = new MemoryStream(pngBytes);
            var albumArt = new BitmapImage();
            albumArt.BeginInit();
            albumArt.CacheOption = BitmapCacheOption.OnLoad;
            albumArt.StreamSource = ms;
            albumArt.EndInit();
            albumArt.Freeze();

            sut.NowPlayingImage = albumArt;
            sut.CurrentViewType = ViewType.PlaylistTracks;
            await sut.WaitForPendingTabBackgroundLoadAsync();
            Assert.True(sut.IsTabBackgroundVisible);
            Assert.Same(albumArt, sut.CurrentTabBackgroundImageSource);
            Assert.Equal(0.4, sut.CurrentTabBackgroundOpacity);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
            if (File.Exists(commonPngPath))
            {
                File.Delete(commonPngPath);
            }

            if (File.Exists(favPngPath))
            {
                File.Delete(favPngPath);
            }
        }
    }

    /// <summary>
    /// ToggleSidebarPinCommand 実行時に IsSidebarPinned が切り替わり設定へ永続化され、
    /// 次回 MainViewModel 初期化時に永続化済み状態が復元されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void ToggleSidebarPinCommand_実行および再初期化時_IsSidebarPinnedが永続化および復元されること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedUiSettings = new UiSettings { IsSidebarPinned = false };
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var uiSettingsMock = new Mock<IUiSettingsService>();
        uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
        uiSettingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(update => update(storedUiSettings));

        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());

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
        services.AddSingleton(uiSettingsMock.Object);
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(new Mock<IAudioEngine>().Object);
        services.AddSingleton<IListeningStatsRepository>(new InMemoryListeningStatsRepository());
        services.AddSingleton(recentRepoMock.Object);
        services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
        services.AddSingleton(libraryService);
        services.AddSingleton(lyricsService);
        services.AddSingleton<ListeningStatsApplicationService>();
        services.AddSingleton<PlayerControlViewModel>();

        try
        {
            using var provider = services.BuildServiceProvider();
            App.ServiceProvider = provider;

            using var sut = new MainViewModel();
            Assert.False(sut.IsSidebarPinned);

            // Act 1: サイドバー固定を ON へ切替
            sut.ToggleSidebarPinCommand.Execute(null);

            // Assert 1: ViewModel と永続化設定が true になること
            Assert.True(sut.IsSidebarPinned);
            Assert.True(storedUiSettings.IsSidebarPinned);

            // Act 2: 再起動相当で別インスタンスを初期化
            using var restored = new MainViewModel();

            // Assert 2: 永続化されていた true (PinnedExpanded) が初期状態として復元されること
            Assert.True(restored.IsSidebarPinned);
            Assert.Equal(SidebarDisplayMode.PinnedExpanded, restored.SidebarMode);

            // Act 3: 再度トグルで常時閉（PinnedCollapsed）へ遷移し永続化されること
            restored.ToggleSidebarPinCommand.Execute(null);
            Assert.False(restored.IsSidebarPinned);
            Assert.True(restored.IsSidebarCollapsedPinned);
            Assert.Equal(SidebarDisplayMode.PinnedCollapsed, restored.SidebarMode);
            Assert.False(storedUiSettings.IsSidebarPinned);
            Assert.Equal(SidebarDisplayMode.PinnedCollapsed, storedUiSettings.GetEffectiveSidebarMode());

            // Act 4: 再起動相当で PinnedCollapsed が復元され、さらにトグルで AutoExpand へ戻ること
            using var restoredCollapsed = new MainViewModel();
            Assert.Equal(SidebarDisplayMode.PinnedCollapsed, restoredCollapsed.SidebarMode);
            Assert.True(restoredCollapsed.IsSidebarCollapsedPinned);
            Assert.False(restoredCollapsed.IsSidebarPinned);

            restoredCollapsed.ToggleSidebarPinCommand.Execute(null);
            Assert.Equal(SidebarDisplayMode.AutoExpand, restoredCollapsed.SidebarMode);
            Assert.True(restoredCollapsed.IsSidebarAutoExpand);
            Assert.Equal(SidebarDisplayMode.AutoExpand, storedUiSettings.GetEffectiveSidebarMode());
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// SetSidebarModeCommand による直接切替、常時閉（PinnedCollapsed）状態での Zen Mode 退避・復元、
    /// および ResetLayout による AutoExpand への永続リセットを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void SetSidebarModeCommand_ZenModeおよびResetLayout_常時閉モードの直接切替と退避復元およびリセットが正しく動作すること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedUiSettings = new UiSettings();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var uiSettingsMock = new Mock<IUiSettingsService>();
        uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
        uiSettingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(update => update(storedUiSettings));

        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());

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
        services.AddSingleton(uiSettingsMock.Object);
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(new Mock<IAudioEngine>().Object);
        services.AddSingleton<IListeningStatsRepository>(new InMemoryListeningStatsRepository());
        services.AddSingleton(recentRepoMock.Object);
        services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
        services.AddSingleton(libraryService);
        services.AddSingleton(lyricsService);
        services.AddSingleton<ListeningStatsApplicationService>();
        services.AddSingleton<PlayerControlViewModel>();

        try
        {
            using var provider = services.BuildServiceProvider();
            App.ServiceProvider = provider;

            using var sut = new MainViewModel();

            // Act 1: SetSidebarModeCommand で常時閉へ直接切替
            sut.SetSidebarModeCommand.Execute(SidebarDisplayMode.PinnedCollapsed);

            // Assert 1
            Assert.Equal(SidebarDisplayMode.PinnedCollapsed, sut.SidebarMode);
            Assert.True(sut.IsSidebarCollapsedPinned);
            Assert.True(sut.IsSidebarPinActive);
            Assert.False(sut.IsSidebarPinned);
            Assert.Equal(SidebarDisplayMode.PinnedCollapsed, storedUiSettings.GetEffectiveSidebarMode());

            // Act 2: Zen Mode 突入・解除で常時閉が維持・復元されること
            sut.EnterZenMode();
            Assert.Equal(SidebarDisplayMode.PinnedCollapsed, sut.SidebarMode);
            Assert.Equal(SidebarDisplayMode.PinnedCollapsed, storedUiSettings.GetEffectiveSidebarMode());

            sut.ExitZenMode();
            Assert.Equal(SidebarDisplayMode.PinnedCollapsed, sut.SidebarMode);

            // Act 3: Zen Mode 中の ResetLayout で AutoExpand へ永続リセットされること
            sut.EnterZenMode();
            sut.ResetLayout();

            // Assert 3
            Assert.Equal(SidebarDisplayMode.AutoExpand, sut.SidebarMode);
            Assert.True(sut.IsSidebarAutoExpand);
            Assert.False(sut.IsSidebarPinActive);
            Assert.Equal(SidebarDisplayMode.AutoExpand, storedUiSettings.GetEffectiveSidebarMode());
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// ヘッダー右上のクイックレイアウトトグルが使用する各コマンド（サイドバー固定・スペクトラム・右パネル・再生キュー）を実行した際、
    /// 対応状態プロパティが正しく反転し、右パネル開閉連動（IsRightExtensionAreaVisible）も維持されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void クイックレイアウトトグルコマンド_各ペイン切替実行時_状態プロパティと右パネル連動が正しく動作すること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedUiSettings = new UiSettings();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var uiSettingsMock = new Mock<IUiSettingsService>();
        uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
        uiSettingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(update => update(storedUiSettings));

        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());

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
        services.AddSingleton(uiSettingsMock.Object);
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(new Mock<IAudioEngine>().Object);
        services.AddSingleton<IListeningStatsRepository>(new InMemoryListeningStatsRepository());
        services.AddSingleton(recentRepoMock.Object);
        services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
        services.AddSingleton(libraryService);
        services.AddSingleton(lyricsService);
        services.AddSingleton<ListeningStatsApplicationService>();
        services.AddSingleton<PlayerControlViewModel>();

        try
        {
            using var provider = services.BuildServiceProvider();
            App.ServiceProvider = provider;

            using var sut = new MainViewModel();
            Assert.NotNull(sut.PlayerControl);

            bool initialSpectrum = sut.SpectrumAnalyzer!.IsSpectrumVisible;
            bool initialRightPanel = sut.IsRightPanelOpen;
            bool initialQueue = sut.IsPlayQueuePanelOpen;

            // Act
            sut.ToggleSidebarPinCommand.Execute(null);
            sut.SpectrumAnalyzer.ToggleSpectrumCommand.Execute(null);
            sut.ToggleRightPanelCommand.Execute(null);
            sut.TogglePlayQueuePanelCommand.Execute(null);

            // Assert
            Assert.True(sut.IsSidebarPinned);
            Assert.Equal(!initialSpectrum, sut.SpectrumAnalyzer.IsSpectrumVisible);
            Assert.Equal(!initialRightPanel, sut.IsRightPanelOpen);
            Assert.Equal(!initialQueue, sut.IsPlayQueuePanelOpen);
            Assert.Equal(sut.IsRightPanelOpen && !sut.IsAlbumViewMaximized, sut.IsRightExtensionAreaVisible);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// ToggleAlwaysOnTopCommand 実行時に IsAlwaysOnTop が反転し AppSettings へ永続化されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void ToggleAlwaysOnTopCommand_実行時_最前面表示フラグが反転しAppSettingsへ保存されること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedUiSettings = new UiSettings { IsAlwaysOnTop = false };
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var uiSettingsMock = new Mock<IUiSettingsService>();
        uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
        uiSettingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(update => update(storedUiSettings));

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object, uiSettingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var sut = new MainViewModel();
            Assert.False(sut.IsAlwaysOnTop);

            // Act
            sut.ToggleAlwaysOnTopCommand.Execute(null);

            // Assert
            Assert.True(sut.IsAlwaysOnTop);
            Assert.True(storedUiSettings.IsAlwaysOnTop);

            // Act 2: 再実行で解除
            sut.ToggleAlwaysOnTopCommand.Execute(null);

            // Assert 2
            Assert.False(sut.IsAlwaysOnTop);
            Assert.False(storedUiSettings.IsAlwaysOnTop);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// ResetLayoutCommand 実行時に各ペイン開閉状態・幅・スペクトラム表示・パンくず表示が初期値へリセットされ、
    /// LayoutResetRequested イベントが発火することを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void ResetLayoutCommand_ペイン展開後に実行時_初期状態へ戻りLayoutResetRequestedが発火すること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedSettings = new AppSettings();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
        settingsMock
            .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => storedSettings = update(storedSettings))
            .Returns(Task.CompletedTask);

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var sut = new MainViewModel();
            sut.IsSidebarPinned = true;
            sut.IsRightPanelOpen = true;
            sut.IsPlayQueuePanelOpen = true;
            sut.IsBreadcrumbVisible = false;
            sut.LeftColumnWidth = new System.Windows.GridLength(420);
            sut.SpectrumAnalyzer!.IsSpectrumVisible = false;

            int resetEventCount = 0;
            sut.LayoutResetRequested += (_, _) => resetEventCount++;

            // Act
            sut.ResetLayoutCommand.Execute(null);

            // Assert
            Assert.False(sut.IsSidebarPinned);
            Assert.False(sut.IsRightPanelOpen);
            Assert.False(sut.IsPlayQueuePanelOpen);
            Assert.True(sut.IsAlbumViewMaximized);
            Assert.True(sut.IsBreadcrumbVisible);
            Assert.Equal(300.0, sut.LeftColumnWidth.Value);
            Assert.True(sut.SpectrumAnalyzer.IsSpectrumVisible);
            Assert.Equal(1, resetEventCount);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// ToggleThemeCommand 実行時に Dark と Light が交互に切り替わり、AppSettings への保存とテーマ適用フックが呼ばれることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void ToggleThemeCommand_実行時_DarkとLightが切り替わり設定保存とテーマ適用が行われること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedUiSettings = new UiSettings { Theme = ThemeType.Dark };
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var uiSettingsMock = new Mock<IUiSettingsService>();
        uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
        uiSettingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(update => update(storedUiSettings));

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object, uiSettingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var sut = new MainViewModel();
            var appliedThemes = new List<ThemeType>();
            sut.ThemeApplierOverride = theme => appliedThemes.Add(theme);

            Assert.True(sut.IsDarkTheme);

            // Act 1: Dark -> Light
            sut.ToggleThemeCommand.Execute(null);

            // Assert 1
            Assert.False(sut.IsDarkTheme);
            Assert.Equal(ThemeType.Light, storedUiSettings.Theme);
            Assert.Equal(new[] { ThemeType.Light }, appliedThemes);

            // Act 2: Light -> Dark
            sut.ToggleThemeCommand.Execute(null);

            // Assert 2
            Assert.True(sut.IsDarkTheme);
            Assert.Equal(ThemeType.Dark, storedUiSettings.Theme);
            Assert.Equal(new[] { ThemeType.Light, ThemeType.Dark }, appliedThemes);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// メニューコマンド（コマンドパレット・ミニプレイヤー・終了・パンくず切替・データ保存先フォルダ・MCP状態表示）が
    /// 各フックおよび状態プロパティと正しく連動することを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void 上部メニューコマンド_各アクション実行時_フックイベントと状態更新が正しく動作すること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedSettings = AppSettings.Default;
        var storedSystemSettings = SystemAppSettings.Default.WithDataDirectoryPath(@"C:\TestDataDir");
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
        settingsMock.Setup(s => s.LoadSystemSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSystemSettings);
        settingsMock
            .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => storedSettings = update(storedSettings))
            .Returns(Task.CompletedTask);

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var sut = new MainViewModel();

            int paletteCount = 0;
            int miniPlayerCount = 0;
            int exitCount = 0;
            string? openedFolder = null;
            string? notifiedTitle = null;
            string? notifiedMessage = null;

            sut.OpenCommandPaletteRequested += (_, _) => paletteCount++;
            sut.SwitchToMiniPlayerRequested += (_, _) => miniPlayerCount++;
            sut.ExitApplicationRequested += (_, _) => exitCount++;
            sut.FolderOpenerOverride = path => openedFolder = path;
            sut.McpServerStatusProviderOverride = () => (true, "AudioEffector.Mcp.TestPipe");
            sut.StatusDialogNotifierOverride = (title, message) =>
            {
                notifiedTitle = title;
                notifiedMessage = message;
            };

            // Act
            sut.OpenCommandPaletteCommand.Execute(null);
            sut.ToggleBreadcrumbVisibilityCommand.Execute(null);
            sut.SwitchToMiniPlayerCommand.Execute(null);
            sut.ExitApplicationCommand.Execute(null);
            sut.OpenDataDirectoryCommand.Execute(null);
            sut.ShowMcpServerStatusCommand.Execute(null);

            // Assert
            Assert.Equal(1, paletteCount);
            Assert.False(sut.IsBreadcrumbVisible);
            Assert.Equal(1, miniPlayerCount);
            Assert.Equal(1, exitCount);
            Assert.Equal(@"C:\TestDataDir", openedFolder);
            Assert.Equal("MCP サーバー状態", notifiedTitle);
            Assert.Contains("稼働中", notifiedMessage ?? string.Empty, StringComparison.Ordinal);
            Assert.Contains("AudioEffector.Mcp.TestPipe", notifiedMessage ?? string.Empty, StringComparison.Ordinal);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// ShowMcpServerStatusCommand 実行時に McpServerStatusDialog 用スナップショット（稼働状態・IPC パイプ名・
    /// 既定起動モード・データ保存先）が構築され、更新コールバック実行で最新状態と StatusBar 表示が同期されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void ShowMcpServerStatusCommand_専用ダイアログ表示と更新コールバック実行時_スナップショット構築とステータスバー同期が行われること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedSystemSettings = SystemAppSettings.Default
            .WithMcpDefaultLaunchMode(McpLaunchMode.Normal)
            .WithDataDirectoryPath(@"C:\CustomMcpDataDir");
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default);
        settingsMock.Setup(s => s.LoadSystemSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSystemSettings);

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var sut = new MainViewModel();

            bool isRunning = false;
            string? pipeName = null;
            McpServerStatusSnapshot? capturedInitial = null;
            Func<McpServerStatusSnapshot>? capturedRefresher = null;

            sut.McpServerStatusProviderOverride = () => (isRunning, pipeName);
            sut.McpServerStatusDialogOpenerOverride = (snapshot, refresher) =>
            {
                capturedInitial = snapshot;
                capturedRefresher = refresher;
            };

            // Act 1: 停止中状態でダイアログ起動
            sut.ShowMcpServerStatusCommand.Execute(null);

            // Assert 1
            Assert.NotNull(capturedInitial);
            Assert.False(capturedInitial!.IsRunning);
            Assert.Null(capturedInitial.PipeName);
            Assert.Equal(McpLaunchMode.Normal, capturedInitial.DefaultLaunchMode);
            Assert.Equal(@"C:\CustomMcpDataDir", capturedInitial.DataDirectoryPath);
            Assert.False(sut.StatusBar.IsMcpServerRunning);
            Assert.Equal("MCP: OFF", sut.StatusBar.McpStatusText);
            Assert.NotNull(capturedRefresher);

            // Act 2: 稼働中へ状態変化後にリフレッシュコールバック実行
            isRunning = true;
            pipeName = "AudioEffector.McpIpc.Live";
            storedSystemSettings = storedSystemSettings.WithMcpDefaultLaunchMode(McpLaunchMode.MiniPlayer);
            McpServerStatusSnapshot refreshed = capturedRefresher!();

            // Assert 2
            Assert.True(refreshed.IsRunning);
            Assert.Equal("AudioEffector.McpIpc.Live", refreshed.PipeName);
            Assert.Equal(McpLaunchMode.MiniPlayer, refreshed.DefaultLaunchMode);
            Assert.Equal(@"C:\CustomMcpDataDir", refreshed.DataDirectoryPath);
            Assert.True(sut.StatusBar.IsMcpServerRunning);
            Assert.Equal("MCP: ON", sut.StatusBar.McpStatusText);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// IsBreadcrumbVisible の初期値が AppSettings.IsBreadcrumbBarVisible から復元され、トグル切替時に設定へ永続化されて BreadcrumbBar へ連動することを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void IsBreadcrumbVisible_設定読み込みとトグル切替時_AppSettingsへ永続化されBreadcrumbBarへ連動すること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedUiSettings = new UiSettings { IsBreadcrumbBarVisible = false };
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var uiSettingsMock = new Mock<IUiSettingsService>();
        uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
        uiSettingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(update => update(storedUiSettings));

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object, uiSettingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var sut = new MainViewModel();

            // Assert: 初期設定復元
            Assert.False(sut.IsBreadcrumbVisible);
            Assert.False(sut.BreadcrumbBar.IsVisible);

            // Act: トグルコマンド実行
            sut.ToggleBreadcrumbVisibilityCommand.Execute(null);

            // Assert: 永続化と BreadcrumbBar 連動
            Assert.True(sut.IsBreadcrumbVisible);
            Assert.True(storedUiSettings.IsBreadcrumbBarVisible);
            Assert.True(sut.BreadcrumbBar.IsVisible);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// MainViewModel 経由でアルバム詳細へ遷移した際に BreadcrumbBar が 3 階層へ追従し、親階層クリックでアルバム一覧へ戻れることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void BreadcrumbBar_MainViewModelのアルバム詳細遷移時_階層追従と親クリック戻りが連動すること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedSettings = new AppSettings();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
        settingsMock
            .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => storedSettings = update(storedSettings))
            .Returns(Task.CompletedTask);

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var sut = new MainViewModel();
            var album = new Album("Test Symphony", "Test Orchestra");
            sut.Albums.Add(album);

            // Act 1: アルバム詳細へ遷移
            sut.NavigateToAlbumDetail(album);

            // Assert 1
            Assert.Equal(ViewType.AlbumDetail, sut.CurrentViewType);
            Assert.Equal(3, sut.BreadcrumbBar.Items.Count);
            Assert.Equal("Test Symphony", sut.BreadcrumbBar.Items[2].Label);
            Assert.True(sut.BreadcrumbBar.Items[2].HasSiblings);

            // Act 2: 親階層「アルバム」クリックで戻る
            sut.BreadcrumbBar.Items[1].NavigateCommand!.Execute(null);

            // Assert 2
            Assert.Equal(ViewType.Albums, sut.CurrentViewType);
            Assert.Equal(2, sut.BreadcrumbBar.Items.Count);
            Assert.Equal("アルバム", sut.BreadcrumbBar.Items[1].Label);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// Zen Mode の開始から終了までを往復した際、開始前の全ペイン状態（サイドバー固定・右パネル・最大化/拡張タブ・再生キュー・スペクトラム・パンくず）が
    /// 完全に復元され、ユーザーの永続サイドバー固定設定およびパンくず表示設定も破壊されないことを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void ToggleZenModeCommand_開始と終了を往復した場合_退避した全ペイン状態が完全に復元されること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedUiSettings = new UiSettings { IsSidebarPinned = true, IsBreadcrumbBarVisible = true };
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var uiSettingsMock = new Mock<IUiSettingsService>();
        uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
        uiSettingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(update => update(storedUiSettings));

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object, uiSettingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var sut = new MainViewModel();
            var sampleTrack = new Track
            {
                Title = "Zen Test Track",
                Artist = "Test Artist",
                Album = "Test Album",
                FilePath = @"C:\music\zen_test.flac"
            };
            sut.CurrentTrack = sampleTrack;
            sut.IsSidebarPinned = true;
            sut.IsRightPanelOpen = true;
            sut.ActiveRightExtensionPanel = RightExtensionPanelType.Tags;
            sut.IsAlbumViewMaximized = false;
            sut.IsPlayQueuePanelOpen = true;
            sut.SpectrumAnalyzer!.IsSpectrumVisible = true;
            sut.IsBreadcrumbVisible = true;

            // Act 1: Zen Mode 開始
            sut.ToggleZenModeCommand.Execute(null);

            // Assert 1: 周辺ペインが格納され、退避スナップショットが保持され、永続ピン設定・パンくず設定は維持されること
            Assert.True(sut.IsZenMode);
            Assert.NotNull(sut.ZenModeSavedLayout);
            Assert.False(sut.IsSidebarPinned);
            Assert.False(sut.IsPlayQueuePanelOpen);
            Assert.False(sut.SpectrumAnalyzer.IsSpectrumVisible);
            Assert.False(sut.IsBreadcrumbVisible);
            Assert.True(sut.IsRightPanelOpen);
            Assert.False(sut.IsAlbumViewMaximized);
            Assert.True(storedUiSettings.IsSidebarPinned);
            Assert.True(storedUiSettings.IsBreadcrumbBarVisible);

            // Act 2: Zen Mode 終了（ExitZenModeCommand 経由）
            sut.ExitZenModeCommand.Execute(null);

            // Assert 2: 退避していた全ペイン状態が完全復元されること
            Assert.False(sut.IsZenMode);
            Assert.Null(sut.ZenModeSavedLayout);
            Assert.True(sut.IsSidebarPinned);
            Assert.True(sut.IsRightPanelOpen);
            Assert.False(sut.IsAlbumViewMaximized);
            Assert.Equal(RightExtensionPanelType.Tags, sut.ActiveRightExtensionPanel);
            Assert.True(sut.IsPlayQueuePanelOpen);
            Assert.True(sut.SpectrumAnalyzer.IsSpectrumVisible);
            Assert.True(sut.IsBreadcrumbVisible);
            Assert.True(storedUiSettings.IsBreadcrumbBarVisible);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// すでに Zen Mode 有効中に EnterZenMode を再呼び出ししても初回退避スナップショットが上書きされず、
    /// 終了時に初回開始前のペイン状態へ復帰できることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void EnterZenMode_すでにZenMode有効時に再呼び出しした場合_初回退避スナップショットが上書きされないこと()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedUiSettings = new UiSettings { IsSidebarPinned = true };
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var uiSettingsMock = new Mock<IUiSettingsService>();
        uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
        uiSettingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(update => update(storedUiSettings));

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object, uiSettingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var sut = new MainViewModel();
            sut.IsSidebarPinned = true;
            sut.IsPlayQueuePanelOpen = true;
            sut.SpectrumAnalyzer!.IsSpectrumVisible = true;
            sut.IsBreadcrumbVisible = true;

            // Act
            sut.EnterZenMode();
            sut.EnterZenMode();
            sut.ExitZenMode();

            // Assert
            Assert.False(sut.IsZenMode);
            Assert.True(sut.IsSidebarPinned);
            Assert.True(sut.IsPlayQueuePanelOpen);
            Assert.True(sut.SpectrumAnalyzer.IsSpectrumVisible);
            Assert.True(sut.IsBreadcrumbVisible);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// ApplyLayoutPresetCommand に鑑賞モード・歌詞/タグ編集モード・初期レイアウトを適用した際、
    /// それぞれの仕様通りのペイン構成へ一括切替され、Zen Mode 中であれば解除されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void ApplyLayoutPresetCommand_各レイアウトプリセット適用時_仕様通りのペイン構成へ一括切替されること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedSettings = new AppSettings();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
        settingsMock
            .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => storedSettings = update(storedSettings))
            .Returns(Task.CompletedTask);

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var sut = new MainViewModel();
            sut.CurrentTrack = new Track
            {
                Title = "Preset Test Track",
                Artist = "Test Artist",
                Album = "Test Album",
                FilePath = @"C:\music\preset_test.flac"
            };
            int resetCount = 0;
            sut.LayoutResetRequested += (_, _) => resetCount++;

            // Act 1: Zen Mode 中から鑑賞モード（文字列パラメータ）を適用
            sut.EnterZenMode();
            sut.IsPlayQueuePanelOpen = true;
            sut.ApplyLayoutPresetCommand.Execute("Listening");

            // Assert 1: 鑑賞モード（左サイドバー格納・右パネル開最大化・スペクトラム開・再生キュー閉・ZenMode解除）
            Assert.False(sut.IsZenMode);
            Assert.False(sut.IsSidebarPinned);
            Assert.True(sut.IsRightPanelOpen);
            Assert.True(sut.IsAlbumViewMaximized);
            Assert.True(sut.SpectrumAnalyzer!.IsSpectrumVisible);
            Assert.False(sut.IsPlayQueuePanelOpen);

            // Act 2: 歌詞・タグ編集モード（Enum パラメータ）を適用
            sut.ApplyLayoutPresetCommand.Execute(WorkspaceLayoutPreset.Editing);

            // Assert 2: 編集モード（左サイドバー固定・右パネル開コンパクト＋拡張タブ表示・スペクトラム閉・再生キュー閉）
            Assert.False(sut.IsZenMode);
            Assert.True(sut.IsSidebarPinned);
            Assert.True(sut.IsRightPanelOpen);
            Assert.False(sut.IsAlbumViewMaximized);
            Assert.True(sut.IsRightExtensionAreaVisible);
            Assert.NotEqual(RightExtensionPanelType.None, sut.ActiveRightExtensionPanel);
            Assert.False(sut.SpectrumAnalyzer.IsSpectrumVisible);
            Assert.False(sut.IsPlayQueuePanelOpen);

            // Act 3: 初期レイアウトを適用
            sut.ApplyLayoutPresetCommand.Execute(WorkspaceLayoutPreset.Default);

            // Assert 3: 規定の初期状態へリセットされ LayoutResetRequested が発火すること
            Assert.False(sut.IsZenMode);
            Assert.False(sut.IsSidebarPinned);
            Assert.False(sut.IsRightPanelOpen);
            Assert.True(sut.IsAlbumViewMaximized);
            Assert.False(sut.IsPlayQueuePanelOpen);
            Assert.True(sut.SpectrumAnalyzer.IsSpectrumVisible);
            Assert.True(sut.IsBreadcrumbVisible);
            Assert.Equal(1, resetCount);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// 楽曲未再生時に Editing プリセットを適用しても例外を発生させず、
    /// 既存の拡張領域未再生ガードを尊重しつつサイドバー固定・右パネル開・スペクトラム閉が適用されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void ApplyLayoutPreset_楽曲未再生時にEditing適用時_ガードを尊重しつつペイン構成が適用されること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedSettings = new AppSettings();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
        settingsMock
            .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => storedSettings = update(storedSettings))
            .Returns(Task.CompletedTask);

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var sut = new MainViewModel();
            sut.SpectrumAnalyzer!.IsSpectrumVisible = true;

            // Act
            sut.ApplyLayoutPreset(WorkspaceLayoutPreset.Editing);

            // Assert
            Assert.True(sut.IsSidebarPinned);
            Assert.True(sut.IsRightPanelOpen);
            Assert.True(sut.IsAlbumViewMaximized);
            Assert.False(sut.SpectrumAnalyzer.IsSpectrumVisible);
            Assert.False(sut.IsPlayQueuePanelOpen);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// コマンドパレットのコマンドモード（&gt;）から Zen Mode 切替および各レイアウトプリセット（Listening / Editing / Default）が
    /// 検索・実行できることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void CommandPalette_コマンドモード実行時_ZenModeとレイアウトプリセット3種が検索および実行できること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedSettings = new AppSettings();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
        settingsMock
            .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => storedSettings = update(storedSettings))
            .Returns(Task.CompletedTask);

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var sut = new MainViewModel();

            // Act 1: コマンドパレットをコマンドモードで開き Zen Mode コマンドを実行
            sut.CommandPalette.Open(CommandPaletteMode.Command);
            var zenItem = sut.CommandPalette.Results.Single(i => i.Id == "cmd:toggle-zen-mode");
            var listeningItem = sut.CommandPalette.Results.Single(i => i.Id == "cmd:preset-listening");
            var editingItem = sut.CommandPalette.Results.Single(i => i.Id == "cmd:preset-editing");
            var defaultItem = sut.CommandPalette.Results.Single(i => i.Id == "cmd:preset-default");

            Assert.True(sut.CommandPalette.ExecuteItem(zenItem));
            Assert.True(sut.IsZenMode);

            // Act 2: 鑑賞モードプリセットをコマンドパレットから実行
            Assert.True(sut.CommandPalette.ExecuteItem(listeningItem));
            Assert.False(sut.IsZenMode);
            Assert.True(sut.IsRightPanelOpen);
            Assert.True(sut.IsAlbumViewMaximized);

            // Act 3: 編集モード・初期レイアウトも実行可能であること
            Assert.True(sut.CommandPalette.ExecuteItem(editingItem));
            Assert.True(sut.IsSidebarPinned);
            Assert.True(sut.CommandPalette.ExecuteItem(defaultItem));
            Assert.False(sut.IsSidebarPinned);
            Assert.False(sut.IsRightPanelOpen);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// Zen Mode 中から Listening / Editing プリセットを直接適用した場合、Zen Mode による一時非表示の副作用を受けていた
    /// IsBreadcrumbVisible が退避前の状態へ復元され、開始前から非表示だった場合は非表示を維持することを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void ApplyLayoutPreset_ZenMode中からListeningおよびEditing適用時_パンくず表示が退避前の状態へ復元されること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedSettings = new AppSettings();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
        settingsMock
            .Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => storedSettings = update(storedSettings))
            .Returns(Task.CompletedTask);

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var sut = new MainViewModel();

            // Act & Assert 1: IsBreadcrumbVisible=true → Zen Mode → Listening 適用で true へ復帰
            sut.IsBreadcrumbVisible = true;
            sut.EnterZenMode();
            Assert.False(sut.IsBreadcrumbVisible);

            sut.ApplyLayoutPreset(WorkspaceLayoutPreset.Listening);
            Assert.False(sut.IsZenMode);
            Assert.True(sut.IsBreadcrumbVisible);

            // Act & Assert 2: IsBreadcrumbVisible=true → Zen Mode → Editing 適用で true へ復帰
            sut.EnterZenMode();
            Assert.False(sut.IsBreadcrumbVisible);

            sut.ApplyLayoutPreset(WorkspaceLayoutPreset.Editing);
            Assert.False(sut.IsZenMode);
            Assert.True(sut.IsBreadcrumbVisible);

            // Act & Assert 3: 開始前から手動で IsBreadcrumbVisible=false → Zen Mode → Listening 適用で false を維持
            sut.IsBreadcrumbVisible = false;
            sut.EnterZenMode();
            sut.ApplyLayoutPreset(WorkspaceLayoutPreset.Listening);
            Assert.False(sut.IsZenMode);
            Assert.False(sut.IsBreadcrumbVisible);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// サイドバー固定（IsSidebarPinned=true）の状態で Zen Mode へ移行した後、Zen Mode 中のまま ResetLayout または
    /// ApplyLayoutPreset(Listening) を実行した場合に、AppSettings.IsSidebarPinned も確実に false へ永続同期されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void ZenMode中からのResetLayoutおよびListening適用_サイドバー固定の永続設定がFalseへ同期されること()
    {
        // Arrange
        IServiceProvider? previousProvider = App.ServiceProvider;
        var storedUiSettings = new UiSettings { IsSidebarPinned = true };
        int updateCount = 0;
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var uiSettingsMock = new Mock<IUiSettingsService>();
        uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
        uiSettingsMock
            .Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(update =>
            {
                updateCount++;
                update(storedUiSettings);
            });

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object, uiSettingsMock.Object);
        try
        {
            App.ServiceProvider = provider;
            using var sut = new MainViewModel();
            Assert.True(sut.IsSidebarPinned);
            Assert.True(storedUiSettings.IsSidebarPinned);

            // Act 1: Zen Mode 開始（永続設定は書き換えない）→ ResetLayout() で永続設定も false へ同期
            sut.EnterZenMode();
            Assert.False(sut.IsSidebarPinned);
            Assert.True(storedUiSettings.IsSidebarPinned);

            sut.ResetLayout();
            Assert.False(sut.IsZenMode);
            Assert.False(sut.IsSidebarPinned);
            Assert.False(storedUiSettings.IsSidebarPinned);

            // Act 2: 通常時の同値代入では不要なディスク書き込みが発生しないこと
            int countBeforeNoOp = updateCount;
            sut.IsSidebarPinned = false;
            Assert.Equal(countBeforeNoOp, updateCount);

            // Act 3: 再度サイドバー固定 → Zen Mode → Listening 適用で永続設定も false へ同期
            sut.IsSidebarPinned = true;
            Assert.True(storedUiSettings.IsSidebarPinned);
            sut.EnterZenMode();
            Assert.True(storedUiSettings.IsSidebarPinned);

            sut.ApplyLayoutPreset(WorkspaceLayoutPreset.Listening);
            Assert.False(sut.IsZenMode);
            Assert.False(sut.IsSidebarPinned);
            Assert.False(storedUiSettings.IsSidebarPinned);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// 下部ステータスバーの表示 ON/OFF が設定から復元・切替・永続化され、Zen Mode や ResetLayout とも連動することを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void IsStatusBarVisible_トグルとZenModeおよびResetLayoutで期待どおりに永続化および復元されること()
    {
        // Arrange
        var storedUiSettings = new UiSettings { IsStatusBarVisible = false };
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        var uiSettingsMock = new Mock<IUiSettingsService>();
        uiSettingsMock.Setup(s => s.LoadSettings()).Returns(() => storedUiSettings);
        uiSettingsMock.Setup(s => s.UpdateSettings(It.IsAny<Action<UiSettings>>()))
            .Callback<Action<UiSettings>>(update => update(storedUiSettings));

        IServiceProvider? previousProvider = App.ServiceProvider;
        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object, uiSettingsMock.Object);
        App.ServiceProvider = provider;

        try
        {
            using var sut = new MainViewModel();

            // Assert (初期値復元)
            Assert.False(sut.IsStatusBarVisible);
            Assert.False(sut.StatusBar.IsVisible);

            // Act 1: ToggleStatusBarCommand で ON 切替・永続化
            sut.ToggleStatusBarCommand.Execute(null);
            Assert.True(sut.IsStatusBarVisible);
            Assert.True(sut.StatusBar.IsVisible);
            Assert.True(storedUiSettings.IsStatusBarVisible);

            // Act 2: Zen Mode 開始で一時非表示（永続設定は変更しない）→ 終了で復元
            sut.EnterZenMode();
            Assert.False(sut.IsStatusBarVisible);
            Assert.False(sut.StatusBar.IsVisible);
            Assert.True(storedUiSettings.IsStatusBarVisible);

            sut.ExitZenMode();
            Assert.True(sut.IsStatusBarVisible);
            Assert.True(sut.StatusBar.IsVisible);

            // Act 3: コマンドパレットから非表示切替 → ResetLayout で初期値 true へ復元
            sut.CommandPalette.Open(CommandPaletteMode.Command);
            CommandPaletteItem statusBarCommand = Assert.Single(
                sut.CommandPalette.Results,
                item => item.Id == "cmd:toggle-status-bar");
            sut.CommandPalette.ExecuteSelectedCommand.Execute(statusBarCommand);

            Assert.False(sut.IsStatusBarVisible);
            Assert.False(storedUiSettings.IsStatusBarVisible);

            sut.ResetLayout();
            Assert.True(sut.IsStatusBarVisible);
            Assert.True(storedUiSettings.IsStatusBarVisible);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// DI 登録経路で MainViewModel を構築した場合、共有 IToastService が接続され
    /// ToastNotifications と DismissToastCommand が機能し、MainViewModel 破棄後も共有 IToastService が維持されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void トースト連携_DI登録経路でMainViewModel構築時_共有IToastServiceへ接続されDismissToastCommandが機能すること()
    {
        // Arrange
        var previousProvider = App.ServiceProvider;
        var storedSettings = new AppSettings();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
        settingsMock.Setup(s => s.SaveSettingsAsync(It.IsAny<AppSettings>(), It.IsAny<CancellationToken>())).Callback<AppSettings, CancellationToken>((s, _) => storedSettings = s).Returns(Task.CompletedTask);

        using var sharedToast = new ToastService(() => null, defaultDuration: TimeSpan.FromSeconds(10), debounceWindow: TimeSpan.Zero, fadeOutDuration: TimeSpan.Zero);
        using var provider = CreateMinimalMenuTestServiceProviderWithToast(settingsMock.Object, sharedToast);
        App.ServiceProvider = provider;

        try
        {
            // Act
            Guid notificationId;
            using (var sut = new MainViewModel())
            {
                Assert.Same(sharedToast, sut.ToastService);
                Assert.Same(sharedToast.Notifications, sut.ToastNotifications);

                notificationId = sharedToast.ShowSuccess("保存しました");
                Assert.Single(sut.ToastNotifications);

                sut.DismissToastCommand.Execute(notificationId);
                Assert.Empty(sut.ToastNotifications);
            }

            // MainViewModel 破棄後も DI 共有 IToastService は使用可能であること
            Guid afterDisposeId = sharedToast.ShowInfo("共有インスタンス継続");

            // Assert
            Assert.NotEqual(Guid.Empty, notificationId);
            Assert.NotEqual(Guid.Empty, afterDisposeId);
            Assert.Single(sharedToast.Notifications);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// 非 DI フォールバック経路（IToastService 未登録）で MainViewModel を構築した場合、
    /// 独自の ToastService が生成・接続され、MainViewModel.Dispose 時に破棄されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void トースト連携_非DIフォールバック経路でMainViewModel構築時_独自ToastServiceが生成されDisposeで解放されること()
    {
        // Arrange
        var previousProvider = App.ServiceProvider;
        var storedSettings = new AppSettings();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);
        settingsMock.Setup(s => s.SaveSettingsAsync(It.IsAny<AppSettings>(), It.IsAny<CancellationToken>())).Callback<AppSettings, CancellationToken>((s, _) => storedSettings = s).Returns(Task.CompletedTask);

        using var provider = CreateMinimalMenuTestServiceProvider(settingsMock.Object);
        App.ServiceProvider = provider;

        try
        {
            // Act
            IToastService fallbackToast;
            using (var sut = new MainViewModel())
            {
                fallbackToast = sut.ToastService;
                Guid id = fallbackToast.ShowInfo("フォールバック通知", TimeSpan.FromSeconds(10));
                Assert.NotEqual(Guid.Empty, id);
                Assert.Single(sut.ToastNotifications);
            }

            // MainViewModel.Dispose でフォールバック所有 ToastService も破棄済みとなること
            Guid afterDisposeId = fallbackToast.ShowInfo("破棄後");

            // Assert
            Assert.Equal(Guid.Empty, afterDisposeId);
            Assert.Empty(fallbackToast.Notifications);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// DI 登録経路で MainViewModel を構築した場合、DeviceBrowser に DI 共有の DataTransferApplicationService および IDeviceStorageGateway が注入され、RefreshDrives がゲートウェイ経由でデバイスを検出することを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void 機器転送連携_DI登録経路でMainViewModel構築時_共有DataTransferApplicationServiceがDeviceBrowserへ注入されること()
    {
        // Arrange
        var previousProvider = App.ServiceProvider;
        var storedSettings = new AppSettings();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);

        var expectedDevice = new ConnectedDeviceDescriptor(
            "FS:TEST|Z:\\",
            "TEST (Z:\\)",
            ConnectedDeviceKind.FileSystem,
            @"Z:\");
        var gatewayMock = new Mock<IDeviceStorageGateway>();
        gatewayMock.Setup(g => g.GetConnectedDevices()).Returns(new[] { expectedDevice });

        var sharedDataTransferService = new DataTransferApplicationService(
            new Mock<IDeviceTransferGateway>().Object,
            settingsService: settingsMock.Object,
            deviceStorageGateway: gatewayMock.Object);

        using var baseProvider = CreateMinimalMenuTestServiceProvider(settingsMock.Object);
        var services = new ServiceCollection();
        services.AddSingleton(baseProvider.GetRequiredService<IEventBus>());
        services.AddSingleton(baseProvider.GetRequiredService<IUiDispatcher>());
        services.AddSingleton(settingsMock.Object);
        services.AddSingleton(baseProvider.GetRequiredService<IUiSettingsService>());
        services.AddSingleton(baseProvider.GetRequiredService<IAudioService>());
        services.AddSingleton(baseProvider.GetRequiredService<IAudioEngine>());
        services.AddSingleton(baseProvider.GetRequiredService<IListeningStatsRepository>());
        services.AddSingleton(baseProvider.GetRequiredService<IRecentTrackRepository>());
        services.AddSingleton(baseProvider.GetRequiredService<IAudioTranscodeService>());
        services.AddSingleton(baseProvider.GetRequiredService<LibraryApplicationService>());
        services.AddSingleton(baseProvider.GetRequiredService<LyricsApplicationService>());
        services.AddSingleton(baseProvider.GetRequiredService<ListeningStatsApplicationService>());
        services.AddSingleton(baseProvider.GetRequiredService<PlayerControlViewModel>());
        services.AddSingleton<IDeviceStorageGateway>(gatewayMock.Object);
        services.AddSingleton(sharedDataTransferService);
        using var provider = services.BuildServiceProvider();
        App.ServiceProvider = provider;

        try
        {
            // Act
            using var sut = new MainViewModel();
            sut.DeviceBrowser.RefreshDrives();

            // Assert
            Assert.Same(sharedDataTransferService, sut.DeviceBrowser.DataTransferService);
            Assert.True(sut.DeviceBrowser.DataTransferService.HasDeviceStorageGateway);
            Assert.Single(sut.DeviceBrowser.RemovableDrives);
            Assert.Equal("FS:TEST|Z:\\", sut.DeviceBrowser.RemovableDrives[0].DeviceKey);
            Assert.Same(expectedDevice, sut.DeviceBrowser.RemovableDrives[0].Descriptor);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// 非 DI フォールバック経路（DataTransferApplicationService 未登録）で MainViewModel を構築した場合でも、
    /// フォールバックコンテナ経由で IDeviceStorageGateway 注入済みの DataTransferApplicationService が DeviceBrowser へ設定されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void 機器転送連携_非DIフォールバック経路でMainViewModel構築時_IDeviceStorageGateway注入済みサービスが設定されること()
    {
        // Arrange
        var previousProvider = App.ServiceProvider;
        string tempDataDir = Path.Combine(Path.GetTempPath(), $"AE_MainVmDeviceFallback_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDataDir);

        var storedSettings = new AppSettings();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedSettings);

        using var baseProvider = CreateMinimalMenuTestServiceProvider(settingsMock.Object);
        var services = new ServiceCollection();
        services.AddSingleton<IDataDirectoryProvider>(new DataDirectoryProvider(tempDataDir));
        services.AddSingleton(baseProvider.GetRequiredService<IEventBus>());
        services.AddSingleton(baseProvider.GetRequiredService<IUiDispatcher>());
        services.AddSingleton(settingsMock.Object);
        services.AddSingleton(baseProvider.GetRequiredService<IUiSettingsService>());
        services.AddSingleton(baseProvider.GetRequiredService<IAudioService>());
        services.AddSingleton(baseProvider.GetRequiredService<IAudioEngine>());
        services.AddSingleton(baseProvider.GetRequiredService<IListeningStatsRepository>());
        services.AddSingleton(baseProvider.GetRequiredService<IRecentTrackRepository>());
        services.AddSingleton(baseProvider.GetRequiredService<IAudioTranscodeService>());
        services.AddSingleton(baseProvider.GetRequiredService<LibraryApplicationService>());
        services.AddSingleton(baseProvider.GetRequiredService<LyricsApplicationService>());
        services.AddSingleton(baseProvider.GetRequiredService<ListeningStatsApplicationService>());
        services.AddSingleton(baseProvider.GetRequiredService<PlayerControlViewModel>());
        using var provider = services.BuildServiceProvider();
        App.ServiceProvider = provider;

        try
        {
            // Act
            using var sut = new MainViewModel();

            // Assert
            Assert.NotNull(sut.DeviceBrowser.DataTransferService);
            Assert.True(sut.DeviceBrowser.DataTransferService.HasDeviceStorageGateway);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
            if (Directory.Exists(tempDataDir))
            {
                try { Directory.Delete(tempDataDir, recursive: true); } catch { }
            }
        }
    }

    private static ServiceProvider CreateMinimalMenuTestServiceProviderWithToast(ISettingsService settingsService, IToastService toastService)
    {
        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());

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
        services.AddSingleton(settingsService);
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(new Mock<IAudioEngine>().Object);
        services.AddSingleton<IListeningStatsRepository>(new InMemoryListeningStatsRepository());
        services.AddSingleton(recentRepoMock.Object);
        services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
        services.AddSingleton(libraryService);
        services.AddSingleton(lyricsService);
        services.AddSingleton<ListeningStatsApplicationService>();
        services.AddSingleton<PlayerControlViewModel>();
        services.AddSingleton(toastService);

        return services.BuildServiceProvider();
    }
    private static ServiceProvider CreateMinimalMenuTestServiceProvider(
        ISettingsService settingsService,
        IUiSettingsService? uiSettingsService = null)
    {
        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());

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
        services.AddSingleton(settingsService);
        services.AddSingleton<IUiSettingsService>(uiSettingsService ?? new InMemoryUiSettingsService());
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(new Mock<IAudioEngine>().Object);
        services.AddSingleton<IListeningStatsRepository>(new InMemoryListeningStatsRepository());
        services.AddSingleton(recentRepoMock.Object);
        services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
        services.AddSingleton(libraryService);
        services.AddSingleton(lyricsService);
        services.AddSingleton<ListeningStatsApplicationService>();
        services.AddSingleton<PlayerControlViewModel>();

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// 非 DI フォールバック経路の MainViewModel において、Library・AllSongs からの EnqueueRequested が共有 AudioApplicationService を経由して IAudioService へ委譲されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void EnqueueRequested連携_非DIフォールバック経路のMainViewModel_共有AudioApplicationService経由でキュー追加されること()
    {
        // Arrange
        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());

        var eventBus = new InMemoryEventBus();
        var sharedAudioAppService = AudioApplicationServiceFactory.CreateForAudioService(audioServiceMock.Object, eventBus);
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
        services.AddSingleton(sharedAudioAppService);
        services.AddSingleton(new Mock<IAudioEngine>().Object);
        services.AddSingleton<IListeningStatsRepository>(new InMemoryListeningStatsRepository());
        services.AddSingleton(recentRepoMock.Object);
        services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
        services.AddSingleton(libraryService);
        services.AddSingleton(lyricsService);
        services.AddSingleton<ListeningStatsApplicationService>();

        var prevProvider = App.ServiceProvider;
        using var provider = services.BuildServiceProvider();
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel();
            var track1 = new Track { FilePath = @"C:\Music\lib_enq.mp3", Title = "Lib Track" };
            var track2 = new Track { FilePath = @"C:\Music\all_enq.mp3", Title = "All Track" };

            // Act
            sut.Library!.PlayNextCommand.Execute(track1);
            sut.AllSongs.EnqueueTrackCommand.Execute(track2);

            // Assert
            audioServiceMock.Verify(a => a.EnqueueTracks(It.Is<IReadOnlyList<Track>>(l => l.Count == 1 && l[0] == track1), true), Times.Once);
            audioServiceMock.Verify(a => a.EnqueueTracks(It.Is<IReadOnlyList<Track>>(l => l.Count == 1 && l[0] == track2), false), Times.Once);
        }
        finally
        {
            App.ServiceProvider = prevProvider;
        }
    }

    /// <summary>
    /// RefreshWorkspaceAsync 実行時にお気に入り・プレイリスト・スマートタグ・EQプリセット一覧・再生履歴・統計が再同期され、
    /// 再生状態と適用中 EQ ゲインを維持したまま完了トーストが通知されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task RefreshWorkspaceAsync_実行時_各画面の永続化データが最新化され再生状態とEQゲインを維持して完了トーストが表示されること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_RefreshFull_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        IServiceProvider? prevProvider = App.ServiceProvider;

        var track1 = new Track { FilePath = @"C:\Music\refresh_1.mp3", Title = "Refresh Track 1", Artist = "Artist A" };
        var track2 = new Track { FilePath = @"C:\Music\refresh_2.mp3", Title = "Refresh Track 2", Artist = "Artist B" };
        var initialPlaylist = new UserPlaylist(PlaylistId.New(), "My Playlist", [track1.Id]);
        var updatedPlaylist = new UserPlaylist(initialPlaylist.Id, "My Playlist (Synced)", [track1.Id, track2.Id]);
        var externalPlaylist = new UserPlaylist(PlaylistId.New(), "MCP Playlist", [track2.Id]);

        IReadOnlyList<FavoriteTrackEntry> currentFavorites = [];
        IReadOnlyList<UserPlaylist> currentPlaylists = [initialPlaylist];
        IReadOnlyList<RecentTrackEntry> currentRecents = [];
        var currentTags = new Dictionary<TrackId, IReadOnlyList<TagName>>();

        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.IsPlaying).Returns(true);
        audioServiceMock.Setup(a => a.CurrentTrack).Returns(track1);

        var audioEngineMock = new Mock<IAudioEngine>();
        audioEngineMock.Setup(e => e.SetEqualizerBandGainAsync(It.IsAny<int>(), It.IsAny<float>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        audioEngineMock.Setup(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        audioEngineMock.Setup(e => e.SetVolumeAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        settingsMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var dataDirMock = new Mock<IDataDirectoryProvider>();
        dataDirMock.Setup(d => d.DataDirectory).Returns(tempDir);
        dataDirMock.Setup(d => d.DefaultDataDirectory).Returns(tempDir);
        dataDirMock.Setup(d => d.GetFilePath(It.IsAny<string>())).Returns<string>(name => Path.Combine(tempDir, name));

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([track1, track2]);

        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => currentFavorites);

        var playlistRepoMock = new Mock<IPlaylistRepository>();
        playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => currentPlaylists);

        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => currentRecents);

        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetAllTagAssignmentsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => (IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>>)currentTags);
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((TrackId id, CancellationToken _) => currentTags.TryGetValue(id, out var tags) ? tags : Array.Empty<TagName>());

        int statsQueryCount = 0;
        var statsRepoMock = new Mock<IListeningStatsRepository>();
        statsRepoMock.Setup(r => r.GetAllTrackStatsAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Interlocked.Increment(ref statsQueryCount);
                return Task.FromResult<IReadOnlyList<TrackListeningStat>>(Array.Empty<TrackListeningStat>());
            });
        statsRepoMock.Setup(r => r.GetPlayRecordsAsync(It.IsAny<StatsDateRange?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<TrackPlayRecord>());

        var eventBus = new InMemoryEventBus();
        var libraryService = new LibraryApplicationService(trackRepoMock.Object, favoriteRepoMock.Object, new TagLibMetadataExtractor(), eventBus);
        var playlistService = new PlaylistApplicationService(playlistRepoMock.Object, trackRepoMock.Object, eventBus, favoriteRepoMock.Object);
        var smartTagsService = new SmartTagsApplicationService(tagRepoMock.Object);
        var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);
        using var settingsRepo = new AudioEffector.Infrastructure.Repository.JsonSettingsRepository(Path.Combine(tempDir, "settings.json"));
        var equalizerService = new EqualizerApplicationService(audioEngineMock.Object, settingsRepo, eventBus, audioServiceMock.Object, dataDirMock.Object);
        var audioAppService = AudioApplicationServiceFactory.CreateForAudioService(audioServiceMock.Object, eventBus);
        var uiSettingsService = new InMemoryUiSettingsService();
        using var toastService = new AudioEffector.Tests.Presentation.Helpers.FakeToastService();
        using var playlistViewModel = new PlaylistViewModel(playlistService, libraryService, audioServiceMock.Object, eventBus, new AudioEffector.Tests.Presentation.Helpers.FakeDialogService(), toastService);
        using var libraryViewModel = new LibraryViewModel(libraryService, audioServiceMock.Object, settingsMock.Object, playlistViewModel, new AudioEffector.Tests.Presentation.Helpers.FakeDialogService(), toastService, uiSettingsService: uiSettingsService, audioApplicationService: audioAppService);
        using var equalizerViewModel = new EqualizerViewModel(equalizerService, audioAppService, eventBus, settingsMock.Object, audioServiceMock.Object, uiSettingsService: uiSettingsService, dialogService: new AudioEffector.Tests.Presentation.Helpers.FakeDialogService(), toastService: toastService);

        var services = new ServiceCollection();
        services.AddSingleton<IEventBus>(eventBus);
        services.AddSingleton<IUiDispatcher>(new ImmediateDispatcherStub());
        services.AddSingleton(dataDirMock.Object);
        services.AddSingleton<IToastService>(toastService);
        services.AddSingleton(settingsMock.Object);
        services.AddSingleton<IUiSettingsService>(uiSettingsService);
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(audioAppService);
        services.AddSingleton(audioEngineMock.Object);
        services.AddSingleton(statsRepoMock.Object);
        services.AddSingleton(recentRepoMock.Object);
        services.AddSingleton(playlistRepoMock.Object);
        services.AddSingleton(tagRepoMock.Object);
        services.AddSingleton(libraryService);
        services.AddSingleton(playlistService);
        services.AddSingleton(smartTagsService);
        services.AddSingleton(equalizerService);
        services.AddSingleton(lyricsService);
        services.AddSingleton(libraryViewModel);
        services.AddSingleton(playlistViewModel);
        services.AddSingleton(equalizerViewModel);
        services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
        services.AddSingleton<ListeningStatsApplicationService>();
        services.AddSingleton<LibraryStatsApplicationService>();

        using var provider = services.BuildServiceProvider();
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel(dataDirMock.Object, dataDirectoryMigrationService: null);
            sut.Library!.Tracks.Add(track1);
            sut.Library.Tracks.Add(track2);
            await sut.Playlist!.EnsurePlaylistsLoadedAsync();
            await sut.Playlist.SelectPlaylistAsync(sut.Playlist.UserPlaylists[0]);
            sut.Playlist.TrackSearchKeyword = "Refresh";
            sut.SmartTags!.SetTargetTrack(track1);
            await sut.Equalizer!.InitializationTask;

            // 現在の EQ バンドゲインを手動調整
            sut.Equalizer.Bands[1].Gain = 5.0f;
            sut.Equalizer.Bands[4].Gain = -2.5f;
            float[] expectedEqGains = sut.Equalizer.Bands.Select(b => b.Gain).ToArray();

            // 外部更新（MCP サーバ等による JSON 更新）を模擬
            currentFavorites = [new FavoriteTrackEntry(track1.Id, DateTime.UtcNow)];
            currentPlaylists = [updatedPlaylist, externalPlaylist];
            currentRecents = [new RecentTrackEntry(track2.Id, DateTime.UtcNow)];
            currentTags[track1.Id] = [TagName.From("night")];
            await equalizerService.SaveCustomPresetAsync(
                EqualizerPreset.Create10Band("MCP Custom EQ", [3f, 2f, 1f, 0f, 0f, 0f, 0f, 1f, 2f, 3f], isCustom: true));

            audioServiceMock.Invocations.Clear();
            audioEngineMock.Invocations.Clear();
            int statsCountBefore = Volatile.Read(ref statsQueryCount);

            // Act
            await sut.RefreshWorkspaceAsync();

            // Assert: お気に入り・プレイリスト・検索条件維持・スマートタグ・EQプリセット・再生履歴・統計が最新化されること
            Assert.True(track1.IsFavorite);
            Assert.Equal(2, sut.Playlist.UserPlaylists.Count);
            Assert.Equal("My Playlist (Synced)", sut.Playlist.CurrentPlaylistName);
            Assert.Equal("Refresh", sut.Playlist.TrackSearchKeyword);
            Assert.Equal(2, sut.Playlist.PlaylistTracks.Count);
            Assert.Contains("night", sut.SmartTags.TargetTrackTags);
            Assert.Contains(sut.Equalizer.Presets, p => p.IsCustom && p.Name == "MCP Custom EQ");
            Assert.Single(sut.Recent.RecentTracks);
            Assert.True(Volatile.Read(ref statsQueryCount) > statsCountBefore);

            // Assert: 再生は停止・中断されず、適用中 EQ ゲインも維持されること
            audioServiceMock.Verify(a => a.Stop(), Times.Never);
            audioServiceMock.Verify(a => a.Pause(), Times.Never);
            Assert.Equal(expectedEqGains, sut.Equalizer.Bands.Select(b => b.Gain).ToArray());
            audioEngineMock.Verify(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()), Times.Never);

            // Assert: 非ブロッキング完了トースト通知が表示され、IsRefreshing が false に戻ること
            Assert.False(sut.IsRefreshing);
            Assert.True(sut.RefreshWorkspaceCommand.CanExecute(null));
            Assert.Contains(toastService.Calls, c => c.Type == ToastType.Success && c.Message.Contains("最新の状態に更新"));
        }
        finally
        {
            App.ServiceProvider = prevProvider;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// プレイリスト詳細画面（ViewType.PlaylistTracks）表示中に対象プレイリストが外部から削除された状態で RefreshWorkspaceAsync を実行したとき、
    /// 選択を解除してプレイリスト一覧画面（ViewType.Playlists）へ安全にフォールバックすることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task RefreshWorkspaceAsync_選択中プレイリストが外部削除された場合_PlaylistTracks画面からPlaylists画面へフォールバックすること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_RefreshDelPl_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        IServiceProvider? prevProvider = App.ServiceProvider;

        var playlist = new UserPlaylist(PlaylistId.New(), "Temporary Playlist", []);
        IReadOnlyList<UserPlaylist> currentPlaylists = [playlist];

        var playlistRepoMock = new Mock<IPlaylistRepository>();
        playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => currentPlaylists);

        using var toastService = new AudioEffector.Tests.Presentation.Helpers.FakeToastService();
        using var provider = CreateWorkspaceRefreshTestServiceProvider(tempDir, playlistRepoMock.Object, toastService, out _);
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel(provider.GetRequiredService<IDataDirectoryProvider>(), dataDirectoryMigrationService: null);
            await sut.Playlist!.EnsurePlaylistsLoadedAsync();
            await sut.Playlist.SelectPlaylistAsync(sut.Playlist.UserPlaylists[0]);
            sut.CurrentViewType = ViewType.PlaylistTracks;

            // 外部から対象プレイリストを削除
            currentPlaylists = [];

            // Act
            await sut.RefreshWorkspaceAsync();

            // Assert
            Assert.Null(sut.Playlist.SelectedPlaylist);
            Assert.Empty(sut.Playlist.UserPlaylists);
            Assert.Equal(ViewType.Playlists, sut.CurrentViewType);
            Assert.Contains(toastService.Calls, c => c.Type == ToastType.Success);
        }
        finally
        {
            App.ServiceProvider = prevProvider;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// RefreshWorkspaceAsync 実行時、機器同期画面（ViewType.DeviceSync）表示中のみ接続ドライブ一覧の再読込が呼ばれることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task RefreshWorkspaceAsync_機器同期画面表示中と非表示中_表示中のみ接続ドライブ一覧が再読込されること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_RefreshDev_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        IServiceProvider? prevProvider = App.ServiceProvider;

        var playlistRepoMock = new Mock<IPlaylistRepository>();
        playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<UserPlaylist>());

        using var toastService = new AudioEffector.Tests.Presentation.Helpers.FakeToastService();
        using var provider = CreateWorkspaceRefreshTestServiceProvider(tempDir, playlistRepoMock.Object, toastService, out var deviceGatewayMock);
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel(provider.GetRequiredService<IDataDirectoryProvider>(), dataDirectoryMigrationService: null);
            sut.CurrentViewType = ViewType.Albums;
            deviceGatewayMock.Invocations.Clear();

            // Act 1: 機器同期以外の画面でリフレッシュ → デバイス探索は呼ばれない
            await sut.RefreshWorkspaceAsync();
            deviceGatewayMock.Verify(g => g.GetConnectedDevices(), Times.Never);

            // Act 2: 機器同期画面へ遷移後、カウンタをリセットしてリフレッシュ → デバイス探索が 1 回呼ばれる
            sut.CurrentViewType = ViewType.DeviceSync;
            deviceGatewayMock.Invocations.Clear();
            await sut.RefreshWorkspaceAsync();

            // Assert
            deviceGatewayMock.Verify(g => g.GetConnectedDevices(), Times.Once);
        }
        finally
        {
            App.ServiceProvider = prevProvider;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// RefreshWorkspaceAsync の実行中（IsRefreshing == true）に再入呼び出しやコマンド連打が行われても多重実行が抑止され、
    /// 完了後に再実行可能へ復帰することを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task RefreshWorkspaceAsync_実行中の多重呼び出し時_IsRefreshingがTrueとなり再入が抑止されること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_RefreshReentry_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        IServiceProvider? prevProvider = App.ServiceProvider;

        int getAllCount = 0;
        var startedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseTcs = new TaskCompletionSource<IReadOnlyList<UserPlaylist>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var playlistRepoMock = new Mock<IPlaylistRepository>();
        playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Interlocked.Increment(ref getAllCount);
                startedTcs.TrySetResult(true);
                return releaseTcs.Task;
            });

        using var toastService = new AudioEffector.Tests.Presentation.Helpers.FakeToastService();
        using var provider = CreateWorkspaceRefreshTestServiceProvider(tempDir, playlistRepoMock.Object, toastService, out _);
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel(provider.GetRequiredService<IDataDirectoryProvider>(), dataDirectoryMigrationService: null);
            int canExecuteChangedCount = 0;
            sut.RefreshWorkspaceCommand.CanExecuteChanged += (_, _) => canExecuteChangedCount++;

            // Act 1: 1 回目のリフレッシュを開始して途中待機させる
            Task firstRun = sut.RefreshWorkspaceAsync();
            await startedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Assert 1: 実行中フラグ・CanExecute=false となり、2 回目の呼び出しは即スキップされること
            Assert.True(sut.IsRefreshing);
            Assert.False(sut.RefreshWorkspaceCommand.CanExecute(null));
            await sut.RefreshWorkspaceAsync();
            sut.RefreshWorkspaceCommand.Execute(null);
            Assert.Equal(1, Volatile.Read(ref getAllCount));

            // Act 2: 1 回目を完了させる
            releaseTcs.TrySetResult(Array.Empty<UserPlaylist>());
            await firstRun.WaitAsync(TimeSpan.FromSeconds(5));

            // Assert 2: 完了後は IsRefreshing=false・CanExecute=true に復帰し、トーストは 1 回のみ通知されること
            Assert.False(sut.IsRefreshing);
            Assert.True(sut.RefreshWorkspaceCommand.CanExecute(null));
            Assert.True(canExecuteChangedCount >= 2);
            Assert.Single(toastService.Calls);
        }
        finally
        {
            App.ServiceProvider = prevProvider;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// リフレッシュ処理中に一部リポジトリの読み込み例外が発生した場合でも例外でクラッシュせず画面状態を破壊せず、
    /// エラートーストを通知して IsRefreshing が false へ復帰することを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task RefreshWorkspaceAsync_一部読み込み失敗時_画面を破壊せずエラートーストを通知しIsRefreshingがFalseへ戻ること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_RefreshErr_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        IServiceProvider? prevProvider = App.ServiceProvider;

        var existingPlaylist = new UserPlaylist(PlaylistId.New(), "Safe Playlist", []);
        bool shouldFail = false;
        var playlistRepoMock = new Mock<IPlaylistRepository>();
        playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .Returns(() => shouldFail
                ? Task.FromException<IReadOnlyList<UserPlaylist>>(new IOException("disk error"))
                : Task.FromResult<IReadOnlyList<UserPlaylist>>([existingPlaylist]));

        using var toastService = new AudioEffector.Tests.Presentation.Helpers.FakeToastService();
        using var provider = CreateWorkspaceRefreshTestServiceProvider(tempDir, playlistRepoMock.Object, toastService, out _);
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel(provider.GetRequiredService<IDataDirectoryProvider>(), dataDirectoryMigrationService: null);
            await sut.Playlist!.EnsurePlaylistsLoadedAsync();
            await sut.Playlist.SelectPlaylistAsync(sut.Playlist.UserPlaylists[0]);
            sut.CurrentViewType = ViewType.PlaylistTracks;

            shouldFail = true;

            // Act
            await sut.RefreshWorkspaceAsync();

            // Assert: 既存のプレイリスト選択・一覧・画面遷移が破壊されず、エラートーストが通知されること
            Assert.False(sut.IsRefreshing);
            Assert.True(sut.RefreshWorkspaceCommand.CanExecute(null));
            Assert.Single(sut.Playlist.UserPlaylists);
            Assert.NotNull(sut.Playlist.SelectedPlaylist);
            Assert.Equal(ViewType.PlaylistTracks, sut.CurrentViewType);
            Assert.Contains(toastService.Calls, c => c.Type == ToastType.Error);
        }
        finally
        {
            App.ServiceProvider = prevProvider;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// コマンドパレットのコマンドモードに「表示を最新の状態に更新（リフレッシュ）」項目（ShortcutHint="F5"）が登録され、
    /// refresh / リフレッシュ / 更新 キーワードで検索および実行できることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task CommandPalette_コマンドモード実行時_画面リフレッシュコマンドが検索および実行できること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_RefreshPalette_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        IServiceProvider? prevProvider = App.ServiceProvider;

        int reloadCount = 0;
        var reloadCompletedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var playlistRepoMock = new Mock<IPlaylistRepository>();
        playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Interlocked.Increment(ref reloadCount);
                reloadCompletedTcs.TrySetResult(true);
                return Task.FromResult<IReadOnlyList<UserPlaylist>>(Array.Empty<UserPlaylist>());
            });

        using var toastService = new AudioEffector.Tests.Presentation.Helpers.FakeToastService();
        using var provider = CreateWorkspaceRefreshTestServiceProvider(tempDir, playlistRepoMock.Object, toastService, out _);
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel(provider.GetRequiredService<IDataDirectoryProvider>(), dataDirectoryMigrationService: null);

            // Act 1: 英語キーワード検索
            sut.CommandPalette.Open(CommandPaletteMode.Command);
            sut.CommandPalette.QueryText = ">refresh";
            var refreshItem = Assert.Single(sut.CommandPalette.Results, i => i.Id == "cmd:refresh-workspace");
            Assert.Equal("F5", refreshItem.ShortcutHint);

            // Act 2: 日本語キーワード検索
            sut.CommandPalette.QueryText = ">リフレッシュ";
            Assert.Contains(sut.CommandPalette.Results, i => i.Id == "cmd:refresh-workspace");

            // Act 3: コマンド実行
            bool executed = sut.CommandPalette.ExecuteItem(refreshItem);
            await reloadCompletedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Assert
            Assert.True(executed);
            Assert.Equal(1, Volatile.Read(ref reloadCount));
        }
        finally
        {
            App.ServiceProvider = prevProvider;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static ServiceProvider CreateWorkspaceRefreshTestServiceProvider(
        string tempDir,
        IPlaylistRepository playlistRepository,
        AudioEffector.Tests.Presentation.Helpers.FakeToastService toastService,
        out Mock<IDeviceStorageGateway> deviceGatewayMock)
    {
        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        settingsMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var dataDirMock = new Mock<IDataDirectoryProvider>();
        dataDirMock.Setup(d => d.DataDirectory).Returns(tempDir);
        dataDirMock.Setup(d => d.DefaultDataDirectory).Returns(tempDir);
        dataDirMock.Setup(d => d.GetFilePath(It.IsAny<string>())).Returns<string>(name => Path.Combine(tempDir, name));

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());
        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetAllTagAssignmentsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<TrackId, IReadOnlyList<TagName>>());
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<TagName>());
        var statsRepoMock = new Mock<IListeningStatsRepository>();
        statsRepoMock.Setup(r => r.GetAllTrackStatsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<TrackListeningStat>());
        statsRepoMock.Setup(r => r.GetPlayRecordsAsync(It.IsAny<StatsDateRange?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<TrackPlayRecord>());

        deviceGatewayMock = new Mock<IDeviceStorageGateway>();
        deviceGatewayMock.Setup(g => g.GetConnectedDevices()).Returns(Array.Empty<ConnectedDeviceDescriptor>());

        var eventBus = new InMemoryEventBus();
        var libraryService = new LibraryApplicationService(trackRepoMock.Object, favoriteRepoMock.Object, new TagLibMetadataExtractor(), eventBus);
        var playlistService = new PlaylistApplicationService(playlistRepository, trackRepoMock.Object, eventBus, favoriteRepoMock.Object);
        var smartTagsService = new SmartTagsApplicationService(tagRepoMock.Object);
        var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);
        var dataTransferService = new DataTransferApplicationService(
            new Mock<IDeviceTransferGateway>().Object,
            deviceStorageGateway: deviceGatewayMock.Object);
        var audioAppService = AudioApplicationServiceFactory.CreateForAudioService(audioServiceMock.Object, eventBus);

        var services = new ServiceCollection();
        services.AddSingleton<IEventBus>(eventBus);
        services.AddSingleton<IUiDispatcher>(new ImmediateDispatcherStub());
        services.AddSingleton(dataDirMock.Object);
        services.AddSingleton<IToastService>(toastService);
        services.AddSingleton(settingsMock.Object);
        services.AddSingleton<IUiSettingsService>(new InMemoryUiSettingsService());
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(audioAppService);
        services.AddSingleton(new Mock<IAudioEngine>().Object);
        services.AddSingleton(statsRepoMock.Object);
        services.AddSingleton(recentRepoMock.Object);
        services.AddSingleton(playlistRepository);
        services.AddSingleton(tagRepoMock.Object);
        services.AddSingleton(libraryService);
        services.AddSingleton(playlistService);
        services.AddSingleton(smartTagsService);
        services.AddSingleton(lyricsService);
        services.AddSingleton(dataTransferService);
        services.AddSingleton<PlaylistViewModel>(sp => new PlaylistViewModel(
            playlistService,
            libraryService,
            audioServiceMock.Object,
            eventBus,
            new AudioEffector.Tests.Presentation.Helpers.FakeDialogService(),
            toastService));
        services.AddSingleton<LibraryViewModel>(sp => new LibraryViewModel(
            libraryService,
            audioServiceMock.Object,
            settingsMock.Object,
            sp.GetRequiredService<PlaylistViewModel>(),
            new AudioEffector.Tests.Presentation.Helpers.FakeDialogService(),
            toastService,
            uiSettingsService: sp.GetRequiredService<IUiSettingsService>(),
            audioApplicationService: audioAppService));
        services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
        services.AddSingleton<ListeningStatsApplicationService>();
        services.AddSingleton<LibraryStatsApplicationService>();

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// お気に入りリポジトリの読み込みが I/O 例外で失敗した場合、既存トラックのお気に入り表示状態が破壊されず、
    /// エラートーストが通知されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task RefreshWorkspaceAsync_お気に入り読み込み失敗時_既存お気に入り状態を破壊せずエラートーストが通知されること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_RefreshFavErr_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        IServiceProvider? prevProvider = App.ServiceProvider;

        var track = new Track { FilePath = @"C:\Music\fav_keep.mp3", Title = "Keep Favorite" };
        bool shouldFailFavorites = false;

        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .Returns(() => shouldFailFavorites
                ? Task.FromException<IReadOnlyList<FavoriteTrackEntry>>(new IOException("favorites locked"))
                : Task.FromResult<IReadOnlyList<FavoriteTrackEntry>>([new FavoriteTrackEntry(track.Id, DateTime.UtcNow)]));

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([track]);

        var playlistRepoMock = new Mock<IPlaylistRepository>();
        playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<UserPlaylist>());

        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());

        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetAllTagAssignmentsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new Dictionary<TrackId, IReadOnlyList<TagName>>());
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<TagName>());

        var statsRepoMock = new Mock<IListeningStatsRepository>();
        statsRepoMock.Setup(r => r.GetAllTrackStatsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<TrackListeningStat>());
        statsRepoMock.Setup(r => r.GetPlayRecordsAsync(It.IsAny<StatsDateRange?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<TrackPlayRecord>());

        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());

        var dataDirMock = new Mock<IDataDirectoryProvider>();
        dataDirMock.Setup(d => d.DataDirectory).Returns(tempDir);
        dataDirMock.Setup(d => d.DefaultDataDirectory).Returns(tempDir);
        dataDirMock.Setup(d => d.GetFilePath(It.IsAny<string>())).Returns<string>(name => Path.Combine(tempDir, name));

        var eventBus = new InMemoryEventBus();
        var libraryService = new LibraryApplicationService(trackRepoMock.Object, favoriteRepoMock.Object, new TagLibMetadataExtractor(), eventBus);
        var playlistService = new PlaylistApplicationService(playlistRepoMock.Object, trackRepoMock.Object, eventBus, favoriteRepoMock.Object);
        var smartTagsService = new SmartTagsApplicationService(tagRepoMock.Object);
        var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);
        var audioAppService = AudioApplicationServiceFactory.CreateForAudioService(audioServiceMock.Object, eventBus);
        using var toastService = new AudioEffector.Tests.Presentation.Helpers.FakeToastService();

        var services = new ServiceCollection();
        services.AddSingleton<IEventBus>(eventBus);
        services.AddSingleton<IUiDispatcher>(new ImmediateDispatcherStub());
        services.AddSingleton(dataDirMock.Object);
        services.AddSingleton<IToastService>(toastService);
        services.AddSingleton(settingsMock.Object);
        services.AddSingleton<IUiSettingsService>(new InMemoryUiSettingsService());
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(audioAppService);
        services.AddSingleton(new Mock<IAudioEngine>().Object);
        services.AddSingleton(statsRepoMock.Object);
        services.AddSingleton(recentRepoMock.Object);
        services.AddSingleton(playlistRepoMock.Object);
        services.AddSingleton(tagRepoMock.Object);
        services.AddSingleton(libraryService);
        services.AddSingleton(playlistService);
        services.AddSingleton(smartTagsService);
        services.AddSingleton(lyricsService);
        services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
        services.AddSingleton<ListeningStatsApplicationService>();
        services.AddSingleton<LibraryStatsApplicationService>();
        services.AddSingleton<PlaylistViewModel>(sp => new PlaylistViewModel(
            playlistService,
            libraryService,
            audioServiceMock.Object,
            eventBus,
            new AudioEffector.Tests.Presentation.Helpers.FakeDialogService(),
            toastService));
        services.AddSingleton<LibraryViewModel>(sp => new LibraryViewModel(
            libraryService,
            audioServiceMock.Object,
            settingsMock.Object,
            sp.GetRequiredService<PlaylistViewModel>(),
            new AudioEffector.Tests.Presentation.Helpers.FakeDialogService(),
            toastService,
            uiSettingsService: sp.GetRequiredService<IUiSettingsService>(),
            audioApplicationService: audioAppService));

        using var provider = services.BuildServiceProvider();
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel(dataDirMock.Object, dataDirectoryMigrationService: null);
            sut.Library!.Tracks.Add(track);
            await sut.Library.ReloadFavoritesFromRepositoryAsync();
            Assert.True(track.IsFavorite);

            shouldFailFavorites = true;

            // Act
            await sut.RefreshWorkspaceAsync();

            // Assert: 既存のお気に入り状態が破壊されず、エラートーストが通知されること
            Assert.True(track.IsFavorite);
            Assert.True(sut.Library.IsTrackFavorite(track));
            Assert.False(sut.IsRefreshing);
            Assert.Contains(toastService.Calls, c => c.Type == ToastType.Error);
            Assert.DoesNotContain(toastService.Calls, c => c.Type == ToastType.Success);
        }
        finally
        {
            App.ServiceProvider = prevProvider;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// 実 WPF の PlaylistSelectorView（PlaylistsListBox.SelectedItem の TwoWay バインディング接続状態）上で
    /// RefreshWorkspaceAsync を実行した際、外部更新時は検索キーワード維持かつトラック二重読込が発生せず、
    /// 外部削除時は ViewType.PlaylistTracks から ViewType.Playlists へ確実にフォールバックすることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void RefreshWorkspaceAsync_実PlaylistSelectorView結合時_TwoWayバインディング下で検索語維持と削除済みフォールバックが機能すること()
    {
        AudioEffector.Tests.Presentation.Helpers.WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_RefreshPlaylistView_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            IServiceProvider? prevProvider = App.ServiceProvider;

            var track1 = new Track { FilePath = @"C:\Music\pl_view_1.mp3", Title = "Alpha Jazz" };
            var track2 = new Track { FilePath = @"C:\Music\pl_view_2.mp3", Title = "Beta Rock" };
            var track3 = new Track { FilePath = @"C:\Music\pl_view_3.mp3", Title = "Gamma Jazz" };
            var initialPlaylist = new UserPlaylist(PlaylistId.New(), "Drive Mix", [track1.Id, track2.Id]);
            var updatedPlaylist = new UserPlaylist(initialPlaylist.Id, "Drive Mix v2", [track1.Id, track2.Id, track3.Id]);

            IReadOnlyList<UserPlaylist> currentPlaylists = [initialPlaylist];
            int trackRepoQueryCount = 0;

            var trackRepoMock = new Mock<ITrackRepository>();
            trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    Interlocked.Increment(ref trackRepoQueryCount);
                    return Task.FromResult<IReadOnlyList<Track>>([track1, track2, track3]);
                });

            var playlistRepoMock = new Mock<IPlaylistRepository>();
            playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => currentPlaylists);

            var favoriteRepoMock = new Mock<IFavoriteRepository>();
            favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
            var recentRepoMock = new Mock<IRecentTrackRepository>();
            recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());
            var tagRepoMock = new Mock<ITagRepository>();
            tagRepoMock.Setup(r => r.GetAllTagAssignmentsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new Dictionary<TrackId, IReadOnlyList<TagName>>());
            tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<TagName>());
            var statsRepoMock = new Mock<IListeningStatsRepository>();
            statsRepoMock.Setup(r => r.GetAllTrackStatsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<TrackListeningStat>());
            statsRepoMock.Setup(r => r.GetPlayRecordsAsync(It.IsAny<StatsDateRange?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<TrackPlayRecord>());

            var audioServiceMock = new Mock<IAudioService>();
            audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
            audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());
            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());

            var dataDirMock = new Mock<IDataDirectoryProvider>();
            dataDirMock.Setup(d => d.DataDirectory).Returns(tempDir);
            dataDirMock.Setup(d => d.DefaultDataDirectory).Returns(tempDir);
            dataDirMock.Setup(d => d.GetFilePath(It.IsAny<string>())).Returns<string>(name => Path.Combine(tempDir, name));

            var eventBus = new InMemoryEventBus();
            var libraryService = new LibraryApplicationService(trackRepoMock.Object, favoriteRepoMock.Object, new TagLibMetadataExtractor(), eventBus);
            var playlistService = new PlaylistApplicationService(playlistRepoMock.Object, trackRepoMock.Object, eventBus, favoriteRepoMock.Object);
            var smartTagsService = new SmartTagsApplicationService(tagRepoMock.Object);
            var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);
            var audioAppService = AudioApplicationServiceFactory.CreateForAudioService(audioServiceMock.Object, eventBus);
            using var toastService = new AudioEffector.Tests.Presentation.Helpers.FakeToastService();

            var currentDispatcherStub = new CurrentDispatcherStub(System.Windows.Threading.Dispatcher.CurrentDispatcher);
            var services = new ServiceCollection();
            services.AddSingleton<IEventBus>(eventBus);
            services.AddSingleton<IUiDispatcher>(currentDispatcherStub);
            services.AddSingleton(dataDirMock.Object);
            services.AddSingleton<IToastService>(toastService);
            services.AddSingleton(settingsMock.Object);
            services.AddSingleton<IUiSettingsService>(new InMemoryUiSettingsService());
            services.AddSingleton(audioServiceMock.Object);
            services.AddSingleton(audioAppService);
            services.AddSingleton(new Mock<IAudioEngine>().Object);
            services.AddSingleton(statsRepoMock.Object);
            services.AddSingleton(recentRepoMock.Object);
            services.AddSingleton(playlistRepoMock.Object);
            services.AddSingleton(tagRepoMock.Object);
            services.AddSingleton(libraryService);
            services.AddSingleton(playlistService);
            services.AddSingleton(smartTagsService);
            services.AddSingleton(lyricsService);
            services.AddSingleton(new Mock<IAudioTranscodeService>().Object);
            services.AddSingleton<ListeningStatsApplicationService>();
            services.AddSingleton<LibraryStatsApplicationService>();
            services.AddSingleton<PlaylistViewModel>(sp => new PlaylistViewModel(
                playlistService,
                libraryService,
                audioServiceMock.Object,
                eventBus,
                new AudioEffector.Tests.Presentation.Helpers.FakeDialogService(),
                toastService,
                audioAppService,
                currentDispatcherStub));
            services.AddSingleton<LibraryViewModel>(sp => new LibraryViewModel(
                libraryService,
                audioServiceMock.Object,
                settingsMock.Object,
                sp.GetRequiredService<PlaylistViewModel>(),
                new AudioEffector.Tests.Presentation.Helpers.FakeDialogService(),
                toastService,
                uiSettingsService: sp.GetRequiredService<IUiSettingsService>(),
                audioApplicationService: audioAppService));

            using var converterScope = AudioEffector.Tests.Presentation.Helpers.WpfStaTestHelper.EnsureAppConverterResources();
            using var provider = services.BuildServiceProvider();
            App.ServiceProvider = provider;

            System.Windows.Window? hostWindow = null;
            try
            {
                using var sut = new MainViewModel(dataDirMock.Object, dataDirectoryMigrationService: null);
                var view = new PlaylistSelectorView { DataContext = sut.Playlist };
                hostWindow = new System.Windows.Window
                {
                    Width = 960,
                    Height = 600,
                    ShowInTaskbar = false,
                    WindowStyle = System.Windows.WindowStyle.None,
                    Left = -20000,
                    Top = -20000,
                    Content = view
                };
                hostWindow.Resources.MergedDictionaries.Add(AudioEffector.Tests.Presentation.Helpers.WpfStaTestHelper.CreateThemeDictionary("DarkTheme.xaml"));
                hostWindow.Resources.MergedDictionaries.Add(AudioEffector.Tests.Presentation.Helpers.WpfStaTestHelper.CreateThemeDictionary("CommonControlStyles.xaml"));
                hostWindow.Show();
                hostWindow.UpdateLayout();

                AudioEffector.Tests.Presentation.Helpers.WpfStaTestHelper.WaitForTaskWithDispatcherPump(
                    sut.Playlist!.EnsurePlaylistsLoadedAsync(),
                    TimeSpan.FromSeconds(5));
                AudioEffector.Tests.Presentation.Helpers.WpfStaTestHelper.WaitForTaskWithDispatcherPump(
                    sut.Playlist.SelectPlaylistAsync(sut.Playlist.UserPlaylists[0]),
                    TimeSpan.FromSeconds(5));
                sut.Playlist.TrackSearchKeyword = "Jazz";
                sut.CurrentViewType = ViewType.PlaylistTracks;
                hostWindow.UpdateLayout();
                Assert.Single(sut.Playlist.DisplayPlaylistTracks);

                // Act 1: 外部更新（リネーム＋曲追加）後にリフレッシュ → 検索語維持・二重読込なし
                currentPlaylists = [updatedPlaylist];
                Interlocked.Exchange(ref trackRepoQueryCount, 0);
                AudioEffector.Tests.Presentation.Helpers.WpfStaTestHelper.WaitForTaskWithDispatcherPump(
                    sut.RefreshWorkspaceAsync(),
                    TimeSpan.FromSeconds(5));
                AudioEffector.Tests.Presentation.Helpers.WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                // Assert 1
                Assert.Equal("Drive Mix v2", sut.Playlist.CurrentPlaylistName);
                Assert.Equal("Jazz", sut.Playlist.TrackSearchKeyword);
                Assert.Equal(2, sut.Playlist.DisplayPlaylistTracks.Count);
                Assert.Equal(ViewType.PlaylistTracks, sut.CurrentViewType);
                // サムネイル構築 1 回 + 選択プレイリスト楽曲読込 1 回の最大 2 回以内（TwoWay 暴発による追加読込がないこと）
                Assert.True(Volatile.Read(ref trackRepoQueryCount) <= 2, $"トラックリポジトリ読込回数が多すぎます: {trackRepoQueryCount}");

                // Act 2: 外部削除後にリフレッシュ → TwoWay バインディング経由でも ViewType.Playlists へフォールバックすること
                currentPlaylists = [];
                AudioEffector.Tests.Presentation.Helpers.WpfStaTestHelper.WaitForTaskWithDispatcherPump(
                    sut.RefreshWorkspaceAsync(),
                    TimeSpan.FromSeconds(5));
                AudioEffector.Tests.Presentation.Helpers.WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                // Assert 2
                Assert.Null(sut.Playlist.SelectedPlaylist);
                Assert.Empty(sut.Playlist.UserPlaylists);
                Assert.Equal(ViewType.Playlists, sut.CurrentViewType);
            }
            finally
            {
                hostWindow?.Close();
                App.ServiceProvider = prevProvider;
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        });
    }

    /// <summary>
    /// 非 DI フォールバック経路（App.ServiceProvider が未登録で一時 DataDirectoryProvider のみを注入）においても
    /// RefreshWorkspaceAsync が例外なく完走し完了トーストが通知されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task RefreshWorkspaceAsync_非DIフォールバック経路_一時データディレクトリ隔離下で例外なく完走すること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_RefreshNonDi_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        IServiceProvider? prevProvider = App.ServiceProvider;

        var dataDirMock = new Mock<IDataDirectoryProvider>();
        dataDirMock.Setup(d => d.DataDirectory).Returns(tempDir);
        dataDirMock.Setup(d => d.DefaultDataDirectory).Returns(tempDir);
        dataDirMock.Setup(d => d.GetFilePath(It.IsAny<string>())).Returns<string>(name => Path.Combine(tempDir, name));

        // 最小限の基盤スタブのみを登録（Playlist/Library/Equalizer/Toast 等は非 DI フォールバック生成させる）
        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());

        var services = new ServiceCollection();
        services.AddSingleton<IUiDispatcher>(new ImmediateDispatcherStub());
        services.AddSingleton(dataDirMock.Object);
        services.AddSingleton(settingsMock.Object);
        services.AddSingleton<IUiSettingsService>(new InMemoryUiSettingsService());
        services.AddSingleton(audioServiceMock.Object);
        services.AddSingleton(new Mock<IAudioEngine>().Object);

        using var provider = services.BuildServiceProvider();
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel(dataDirMock.Object, dataDirectoryMigrationService: null);

            // Act
            await sut.RefreshWorkspaceAsync();

            // Assert
            Assert.False(sut.IsRefreshing);
            Assert.True(sut.RefreshWorkspaceCommand.CanExecute(null));
            Assert.Contains(sut.ToastNotifications, n => n.Type == ToastType.Success && n.Message.Contains("最新の状態に更新"));
        }
        finally
        {
            App.ServiceProvider = prevProvider;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// 実 AudioService 連携でリピート OFF かつ次アルバム自動移行が無効（または次アルバム不在）のまま末尾終了した際、
    /// MainViewModel / PlayerControlViewModel の再生状態が停止・キューが空となりつつ CurrentTrack が最後の楽曲のまま維持されることを検証します（CN-PQ-012）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task PlaylistEnded_実AudioService連携で自動移行無効または次アルバム不在時_停止かつキュー空でCurrentTrackが最後の楽曲のまま維持されること()
    {
        // Arrange
        var previousProvider = App.ServiceProvider;
        var services = new ServiceCollection();
        var eventBus = new InMemoryEventBus();
        var dispatcher = new ImmediateDispatcherStub();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(AppSettings.Default.WithPlayback(p => p.WithAutoPlayNextAlbum(false)));

        using var realAudioService = new AudioEffector.Infrastructure.Audio.AudioService();
        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());
        var transcodeMock = new Mock<IAudioTranscodeService>();
        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            new TagLibMetadataExtractor(),
            eventBus);
        var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);

        services.AddSingleton<IEventBus>(eventBus);
        services.AddSingleton<IUiDispatcher>(dispatcher);
        services.AddSingleton(settingsMock.Object);
        services.AddSingleton<IAudioService>(realAudioService);
        services.AddSingleton(new Mock<IAudioEngine>().Object);
        services.AddSingleton<IListeningStatsRepository>(new InMemoryListeningStatsRepository());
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

        using var provider = services.BuildServiceProvider();
        App.ServiceProvider = provider;
        try
        {
            using var sut = new MainViewModel();
            var t1 = new Track { FilePath = @"C:\Music\AlbumOnly\01.flac", Title = "Track 1", Album = "Album Only", Artist = "Artist 1" };
            var t2 = new Track { FilePath = @"C:\Music\AlbumOnly\02.flac", Title = "Track 2", Album = "Album Only", Artist = "Artist 1" };
            var album = new Album("Album Only", "Artist 1");
            album.AddTrack(t1);
            album.AddTrack(t2);

            sut.Albums.Add(album);
            sut.CurrentAlbum = album;
            sut.IsAlbumRepeat = false;

            realAudioService.IsRepeatEnabled = false;
            realAudioService.SetPlaylist([t1, t2], t2); // 最終曲

            // Act: 最終曲から末尾終了停止させる
            var result = await realAudioService.NextAsync();

            // Assert
            Assert.Equal(NextTrackResult.StoppedAtEnd, result);
            Assert.False(sut.IsPlaying);
            Assert.NotNull(sut.PlayerControl);
            Assert.Empty(sut.PlayerControl!.PlayQueue);
            Assert.Empty(sut.PlayerControl.UserQueue);
            Assert.Empty(sut.PlayerControl.AlbumQueue);
            Assert.NotNull(sut.CurrentTrack);
            Assert.Equal(t2.FilePath, sut.CurrentTrack!.FilePath);
            Assert.Equal(t2.FilePath, sut.PlayerControl.CurrentTrack?.FilePath);
        }
        finally
        {
            App.ServiceProvider = previousProvider;
        }
    }

    /// <summary>
    /// コマンドパレットのコマンドモードにバージョン情報・ライセンス表示およびキーボードショートカット一覧表示が登録されており、
    /// ShowAboutDialogCommand / ShowShortcutListCommand およびパレット実行からそれぞれダイアログ起動フックが呼ばれることを検証します。
    /// </summary>
    [Fact]
    [Trait("Category", "Unit")]
    public void CommandPalette_ヘルプ関連コマンド実行時_バージョン情報とショートカット一覧の起動フックが呼ばれること()
    {
        // Arrange
        using var scope = new ServiceProviderScope();
        using var sut = new MainViewModel();
        int aboutCount = 0;
        int shortcutsCount = 0;
        sut.AboutDialogOpenerOverride = () => aboutCount++;
        sut.ShortcutListDialogOpenerOverride = () => shortcutsCount++;

        // Act: コマンド直接実行
        sut.ShowAboutDialogCommand.Execute(null);
        sut.ShowShortcutListCommand.Execute(null);

        // Act: コマンドパレット検索・実行
        sut.CommandPalette.Open(CommandPaletteMode.Command);
        sut.CommandPalette.QueryText = ">ライセンス";
        CommandPaletteItem aboutItem = Assert.Single(sut.CommandPalette.Results, i => i.Id == "cmd:show-about");
        bool aboutExecuted = sut.CommandPalette.ExecuteItem(aboutItem);

        sut.CommandPalette.Open(CommandPaletteMode.Command);
        sut.CommandPalette.QueryText = ">ショートカット";
        CommandPaletteItem shortcutsItem = Assert.Single(sut.CommandPalette.Results, i => i.Id == "cmd:show-shortcuts");
        bool shortcutsExecuted = sut.CommandPalette.ExecuteItem(shortcutsItem);

        // Assert
        Assert.True(aboutExecuted);
        Assert.True(shortcutsExecuted);
        Assert.Equal(2, aboutCount);
        Assert.Equal(2, shortcutsCount);
    }

    /// <summary>
    /// 未再生時および MiniPlayerAlbumArtImage に null が設定された際、
    /// 凍結済みの既定アートワーク（DefaultNowPlayingImage）が再利用され、
    /// 明示的な実アート設定時は実アートが優先返却され、再度 null 設定で既定アートワークへ戻ることを検証します。
    /// </summary>
    [Fact]
    [Trait("Category", "Unit")]
    public void MiniPlayerAlbumArtImage_未設定およびnull代入時_凍結済み既定アートワークを返すこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            _ = WpfStaTestHelper.EnsureApplication();
            using var scope = new ServiceProviderScope();
            using var sut = new MainViewModel();
            var defaultArt = sut.DefaultNowPlayingImage;
            var changedProperties = new List<string?>();
            sut.PropertyChanged += (_, e) => changedProperties.Add(e.PropertyName);

            // Assert 1: 初期状態で凍結済み既定アートワークを共有していること
            Assert.NotNull(defaultArt);
            Assert.True(defaultArt!.IsFrozen);
            Assert.Same(defaultArt, sut.NowPlayingImage);
            Assert.Same(defaultArt, sut.MiniPlayerAlbumArtImage);

            // Act 2: 実アートワークを設定
            var customArt = new BitmapImage();
            using (var ms = new MemoryStream(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==")))
            {
                customArt.BeginInit();
                customArt.CacheOption = BitmapCacheOption.OnLoad;
                customArt.StreamSource = ms;
                customArt.EndInit();
                customArt.Freeze();
            }

            sut.MiniPlayerAlbumArtImage = customArt;

            // Assert 2: 実アートが優先されること
            Assert.Same(customArt, sut.MiniPlayerAlbumArtImage);
            Assert.Contains(nameof(MainViewModel.MiniPlayerAlbumArtImage), changedProperties);

            // Act 3: null を再代入
            changedProperties.Clear();
            sut.MiniPlayerAlbumArtImage = null;

            // Assert 3: 凍結済み既定アートワークへ戻り変更通知も発火すること
            Assert.Same(defaultArt, sut.MiniPlayerAlbumArtImage);
            Assert.Contains(nameof(MainViewModel.MiniPlayerAlbumArtImage), changedProperties);
        });
    }
}
