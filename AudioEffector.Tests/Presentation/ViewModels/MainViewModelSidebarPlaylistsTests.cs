using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Application.Ports;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="MainViewModel"/> における左サイドバーのプレイリスト展開・ピン留め・永続化・削除保護連携を検証する単体テストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class MainViewModelSidebarPlaylistsTests
{
    private sealed class ImmediateDispatcherStub : IUiDispatcher
    {
        public void Invoke(Action action) => action();

        public void BeginInvoke(Action action) => action();
    }

    private sealed class EmptyLyricsProviderStub : ILyricsProvider
    {
        public Task<LyricsDocument?> LoadLyricsAsync(Track track, CancellationToken cancellationToken = default) =>
            Task.FromResult<LyricsDocument?>(null);
    }

    private sealed class TestScope : IDisposable
    {
        private readonly IServiceProvider? _previous;
        private readonly ServiceProvider _provider;
        private readonly string _tempDataDir;

        public InMemoryUiSettingsService UiSettingsService { get; }
        public Mock<IPlaylistRepository> PlaylistRepoMock { get; }
        public PlaylistViewModel PlaylistViewModel { get; }
        public int GetAllCallCount { get; private set; }
        public List<UserPlaylist> StoredPlaylists { get; set; } = [];

        public TestScope(UiSettings? initialUiSettings = null)
        {
            _previous = App.ServiceProvider;
            _tempDataDir = Path.Combine(Path.GetTempPath(), $"MainVmSidebarTests_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDataDir);

            var dialogServiceMock = new Mock<IDialogService>();
            dialogServiceMock
                .Setup(d => d.ShowConfirmation(
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<DialogIcon>(),
                    It.IsAny<DialogButtons>(),
                    It.IsAny<bool>()))
                .Returns(true);

            UiSettingsService = new InMemoryUiSettingsService(initialUiSettings);
            var eventBus = new InMemoryEventBus();
            var dispatcher = new ImmediateDispatcherStub();

            var settingsMock = new Mock<ISettingsService>();
            settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());

            var audioServiceMock = new Mock<IAudioService>();
            audioServiceMock.Setup(a => a.UserQueue).Returns(Array.Empty<Track>());
            audioServiceMock.Setup(a => a.AlbumQueue).Returns(Array.Empty<Track>());

            var audioEngineMock = new Mock<IAudioEngine>();
            var trackRepoMock = new Mock<ITrackRepository>();
            trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<Track>());
            var favoriteRepoMock = new Mock<IFavoriteRepository>();
            favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
            var statsRepo = new InMemoryListeningStatsRepository();
            var recentRepoMock = new Mock<IRecentTrackRepository>();
            recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<RecentTrackEntry>());
            var transcodeMock = new Mock<IAudioTranscodeService>();

            PlaylistRepoMock = new Mock<IPlaylistRepository>();
            PlaylistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() =>
                {
                    GetAllCallCount++;
                    return (IReadOnlyList<UserPlaylist>)StoredPlaylists.ToList();
                });
            PlaylistRepoMock.Setup(r => r.DeleteAsync(It.IsAny<PlaylistId>(), It.IsAny<CancellationToken>()))
                .Returns((PlaylistId id, CancellationToken _) =>
                {
                    StoredPlaylists.RemoveAll(p => p.Id == id);
                    return Task.CompletedTask;
                });

            var libraryService = new LibraryApplicationService(
                trackRepoMock.Object,
                favoriteRepoMock.Object,
                new TagLibMetadataExtractor(),
                eventBus);
            var playlistService = new PlaylistApplicationService(
                PlaylistRepoMock.Object,
                trackRepoMock.Object,
                eventBus);
            var audioAppService = AudioApplicationServiceFactory.CreateForAudioService(audioServiceMock.Object, eventBus);
            var lyricsService = new LyricsApplicationService(new EmptyLyricsProviderStub(), eventBus);

            PlaylistViewModel = new PlaylistViewModel(
                playlistService,
                libraryService,
                audioServiceMock.Object,
                eventBus,
                dialogService: dialogServiceMock.Object,
                audioApplicationService: audioAppService,
                uiDispatcher: dispatcher);

            var services = new ServiceCollection();
            services.AddSingleton<IEventBus>(eventBus);
            services.AddSingleton<IUiDispatcher>(dispatcher);
            services.AddSingleton<IDataDirectoryProvider>(new DataDirectoryProvider(_tempDataDir));
            services.AddSingleton(settingsMock.Object);
            services.AddSingleton<IUiSettingsService>(UiSettingsService);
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
            services.AddSingleton(PlaylistViewModel);

            _provider = services.BuildServiceProvider();
            App.ServiceProvider = _provider;
        }

        public void Dispose()
        {
            PlaylistViewModel.Dispose();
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

    private static UserPlaylist CreatePlaylist(string name, DateTime updatedAt) =>
        new(PlaylistId.New(), name, [], updatedAt.AddDays(-1), updatedAt);

    /// <summary>
    /// IsSidebarPlaylistsExpanded を true に切り替えると設定へ永続化され、
    /// 未読込時に EnsurePlaylistsLoadedAsync が実行されることを検証します
    /// </summary>
    [Fact]
    public async Task IsSidebarPlaylistsExpanded_展開切替時_設定へ永続化され初期読込が開始されること()
    {
        // Arrange
        var now = new DateTime(2027, 1, 2, 10, 0, 0, DateTimeKind.Utc);
        using var scope = new TestScope(new UiSettings { IsSidebarPlaylistsExpanded = false });
        scope.StoredPlaylists = [CreatePlaylist("Work", now)];
        using var sut = new MainViewModel();

        // Act
        sut.IsSidebarPlaylistsExpanded = true;
        await scope.PlaylistViewModel.EnsurePlaylistsLoadedAsync();

        // Assert
        Assert.True(sut.IsSidebarPlaylistsExpanded);
        Assert.True(scope.UiSettingsService.LoadSettings().IsSidebarPlaylistsExpanded);
        Assert.True(scope.GetAllCallCount >= 1);
        Assert.Single(sut.SidebarPlaylists);
        Assert.Equal("Work", sut.SidebarPlaylists[0].Name);
    }

    /// <summary>
    /// TogglePinPlaylistCommand によるピン留め追加・解除で登録順維持・UiSettings 永続化・
    /// PlaylistItemViewModel.IsPinned 同期が正しく行われることを検証します
    /// </summary>
    [Fact]
    public void TogglePinPlaylistCommand_追加と解除時_順序維持して永続化され一覧VMとも同期すること()
    {
        // Arrange
        var now = new DateTime(2027, 1, 2, 10, 0, 0, DateTimeKind.Utc);
        var p1 = CreatePlaylist("Old", now.AddMinutes(1));
        var p2 = CreatePlaylist("New", now.AddMinutes(10));
        using var scope = new TestScope();
        scope.StoredPlaylists = [p1, p2];
        scope.PlaylistViewModel.LoadPlaylists();
        using var sut = new MainViewModel();

        // Act 1: p1 をピン留め → 更新日時が新しくない p1 が先頭に来る
        sut.TogglePinPlaylistCommand.Execute(p1);

        // Assert 1
        Assert.Equal([p1.Id.ToString()], sut.PinnedPlaylistIds);
        Assert.Equal([p1.Id.ToString()], scope.UiSettingsService.LoadSettings().PinnedPlaylistIds);
        Assert.Equal([p1.Id, p2.Id], sut.SidebarPlaylists.Select(x => x.Id));
        Assert.True(scope.PlaylistViewModel.GetOrCreatePlaylistItem(p1).IsPinned);
        Assert.False(scope.PlaylistViewModel.GetOrCreatePlaylistItem(p2).IsPinned);

        // Act 2: p1 をピン留め解除
        sut.TogglePinPlaylistCommand.Execute(p1);

        // Assert 2
        Assert.Empty(sut.PinnedPlaylistIds);
        Assert.Empty(scope.UiSettingsService.LoadSettings().PinnedPlaylistIds);
        Assert.Equal([p2.Id, p1.Id], sut.SidebarPlaylists.Select(x => x.Id));
        Assert.False(scope.PlaylistViewModel.GetOrCreatePlaylistItem(p1).IsPinned);
    }

    /// <summary>
    /// OpenPlaylistFromSidebarCommand 実行時に ViewType.Playlists へ遷移し対象プレイリストが選択され、
    /// IsSidebarPlaylistChildSelected が画面種別と選択状態に追従することを検証します
    /// </summary>
    [Fact]
    public void OpenPlaylistFromSidebarCommand_実行時_プレイリスト画面へ遷移し選択状態が連動すること()
    {
        // Arrange
        var now = new DateTime(2027, 1, 2, 10, 0, 0, DateTimeKind.Utc);
        var p1 = CreatePlaylist("Focus", now);
        using var scope = new TestScope();
        scope.StoredPlaylists = [p1];
        scope.PlaylistViewModel.LoadPlaylists();
        using var sut = new MainViewModel();

        // Act
        sut.OpenPlaylistFromSidebarCommand.Execute(p1);

        // Assert 1: プレイリスト画面へ遷移し、子項目と親補助インジケータが選択状態
        Assert.Equal(ViewType.Playlists, sut.CurrentViewType);
        Assert.Equal(p1.Id, scope.PlaylistViewModel.SelectedPlaylist?.Id);
        Assert.True(sut.IsSidebarPlaylistChildSelected);
        Assert.True(sut.SidebarPlaylists[0].IsSelected);

        // Act 2: 別画面へ遷移
        sut.CurrentViewType = ViewType.Albums;

        // Assert 2: 非プレイリスト画面では子選択中フラグが解除される
        Assert.False(sut.IsSidebarPlaylistChildSelected);
        Assert.False(sut.SidebarPlaylists[0].IsSelected);
    }

    /// <summary>
    /// 空ディレクトリへの保存先切替や JSON 破損フォールバック等で空一覧が読み込まれても、
    /// 既存の PinnedPlaylistIds が自動消去されず保持されることを検証します
    /// </summary>
    [Fact]
    public void RefreshSidebarPlaylists_空一覧読込および未読込時_既存PinnedPlaylistIdsが誤消去されないこと()
    {
        // Arrange
        var pinnedId = PlaylistId.New().ToString();
        using var scope = new TestScope(new UiSettings { PinnedPlaylistIds = [pinnedId] });
        scope.StoredPlaylists = [];
        using var sut = new MainViewModel();

        // Act 1: 未読込状態で再評価
        sut.RefreshSidebarPlaylists();

        // Assert 1: 保持される
        Assert.Equal([pinnedId], sut.PinnedPlaylistIds);
        Assert.Equal([pinnedId], scope.UiSettingsService.LoadSettings().PinnedPlaylistIds);

        // Act 2: 空保存先から読込完了（IsPlaylistsLoaded == true かつ 0 件）
        scope.PlaylistViewModel.LoadPlaylists();

        // Assert 2: 空ディレクトリ切替・破損フォールバック想定でも全件消去されないこと
        Assert.True(scope.PlaylistViewModel.IsPlaylistsLoaded);
        Assert.Empty(sut.SidebarPlaylists);
        Assert.Equal([pinnedId], sut.PinnedPlaylistIds);
        Assert.Equal([pinnedId], scope.UiSettingsService.LoadSettings().PinnedPlaylistIds);
    }

    /// <summary>
    /// 明示的なプレイリスト削除（DeletePlaylistAsync）が成功したときのみ、
    /// 削除対象のプレイリスト ID が PinnedPlaylistIds から除去・永続化されることを検証します
    /// </summary>
    [Fact]
    public async Task DeletePlaylistAsync_ピン留め済みプレイリストを明示削除時_対象IDのみが設定から除去されること()
    {
        // Arrange
        var now = new DateTime(2027, 1, 2, 10, 0, 0, DateTimeKind.Utc);
        var p1 = CreatePlaylist("DeleteTarget", now);
        var p2 = CreatePlaylist("KeepTarget", now.AddMinutes(1));
        using var scope = new TestScope(new UiSettings { PinnedPlaylistIds = [p1.Id.ToString(), p2.Id.ToString()] });
        scope.StoredPlaylists = [p1, p2];
        scope.PlaylistViewModel.LoadPlaylists();
        using var sut = new MainViewModel();

        // Act
        await scope.PlaylistViewModel.DeletePlaylistAsync(p1);

        // Assert
        Assert.Equal([p2.Id.ToString()], sut.PinnedPlaylistIds);
        Assert.Equal([p2.Id.ToString()], scope.UiSettingsService.LoadSettings().PinnedPlaylistIds);
        Assert.Equal([p2.Id], sut.SidebarPlaylists.Select(x => x.Id));
    }

    /// <summary>
    /// MainViewModel の Dispose 後は PlaylistViewModel の変更通知や削除通知に反応しないことを検証します
    /// </summary>
    [Fact]
    public void Dispose_破棄後にプレイリスト変更が発生した場合_サイドバー一覧が更新されないこと()
    {
        // Arrange
        var now = new DateTime(2027, 1, 2, 10, 0, 0, DateTimeKind.Utc);
        var p1 = CreatePlaylist("BeforeDispose", now);
        var p2 = CreatePlaylist("AfterDispose", now.AddMinutes(5));
        using var scope = new TestScope();
        scope.StoredPlaylists = [p1];
        scope.PlaylistViewModel.LoadPlaylists();
        var sut = new MainViewModel();
        Assert.Single(sut.SidebarPlaylists);

        // Act
        sut.Dispose();
        scope.StoredPlaylists.Add(p2);
        scope.PlaylistViewModel.LoadPlaylists();

        // Assert
        Assert.Single(sut.SidebarPlaylists);
        Assert.Equal(p1.Id, sut.SidebarPlaylists[0].Id);
    }
}
