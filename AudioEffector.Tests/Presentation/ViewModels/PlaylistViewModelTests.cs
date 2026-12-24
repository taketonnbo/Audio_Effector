using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Audio;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Infrastructure.Repository;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="PlaylistViewModel"/> の選択、非同期競合制御、およびコマンド処理を検証するテストクラス。
/// </summary>
public sealed class PlaylistViewModelTests
{
    private readonly Mock<ITrackRepository> _trackRepoMock = new();
    private readonly Mock<IPlaylistRepository> _playlistRepoMock = new();
    private readonly Mock<IFavoriteRepository> _favoriteRepoMock = new();
    private readonly TagLibMetadataExtractor _metadataExtractor = new();
    private readonly Mock<IAudioService> _audioServiceMock = new();
    private readonly InMemoryEventBus _eventBus = new();

    private readonly PlaylistApplicationService _playlistAppService;
    private readonly LibraryApplicationService _libraryAppService;

    public PlaylistViewModelTests()
    {
        _playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<UserPlaylist>());
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        _playlistAppService = new PlaylistApplicationService(_playlistRepoMock.Object, _trackRepoMock.Object, _eventBus);
        _libraryAppService = new LibraryApplicationService(
            _trackRepoMock.Object,
            _favoriteRepoMock.Object,
            _metadataExtractor,
            _eventBus);
    }

    /// <summary>
    /// 古いプレイリストの読み込みが遅れて完了しても、最新の選択内容が維持されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SelectPlaylistAsync_古い読み込みが後から完了する_最新プレイリストの楽曲を維持する()
    {
        // Arrange
        var firstTrack = new Track { FilePath = @"C:\Music\first.mp3", Title = "First" };
        var secondTrack = new Track { FilePath = @"C:\Music\second.mp3", Title = "Second" };

        var firstRequestStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstResult = new TaskCompletionSource<IReadOnlyList<Track>>(TaskCreationOptions.RunContinuationsAsynchronously);

        int getAllCallCount = 0;
        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                if (System.Threading.Interlocked.Increment(ref getAllCallCount) == 1)
                {
                    firstRequestStarted.TrySetResult(true);
                    return firstResult.Task;
                }

                return Task.FromResult<IReadOnlyList<Track>>([firstTrack, secondTrack]);
            });

        using var sut = new PlaylistViewModel(
            _playlistAppService,
            _libraryAppService,
            _audioServiceMock.Object,
            _eventBus);

        var firstPlaylist = new UserPlaylist(PlaylistId.New(), "First", [firstTrack.Id]);
        var secondPlaylist = new UserPlaylist(PlaylistId.New(), "Second", [secondTrack.Id]);

        // Act
        Task firstLoad = sut.SelectPlaylistAsync(firstPlaylist);
        await firstRequestStarted.Task;

        Task secondLoad = sut.SelectPlaylistAsync(secondPlaylist);
        await secondLoad;

        firstResult.TrySetResult([firstTrack, secondTrack]);
        await firstLoad;

        // Assert
        Assert.Same(secondPlaylist, sut.SelectedPlaylist);
        Assert.Equal("Second", sut.CurrentPlaylistName);
        Assert.Collection(sut.PlaylistTracks, track => Assert.Same(secondTrack, track));
    }

    /// <summary>
    /// CreatePlaylistCommandにプレイリスト名を渡して実行時、UserPlaylistsコレクションに追加されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void CreatePlaylistCommand_名前指定実行_UserPlaylistsに追加される()
    {
        // Arrange
        using var sut = new PlaylistViewModel(
            _playlistAppService,
            _libraryAppService,
            _audioServiceMock.Object,
            _eventBus);

        // Act
        sut.CreatePlaylistCommand.Execute("My New Playlist");

        // Assert
        Assert.Contains(sut.UserPlaylists, p => p.Name == "My New Playlist");
    }

    /// <summary>
    /// プレイリスト読み込み失敗時、HasLoadError と LastErrorMessage が設定され既存の表示一覧が消去されないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void LoadPlaylists_読み込み失敗時_エラー状態が設定され既存コレクションを維持する()
    {
        // Arrange
        var existing = new UserPlaylist(PlaylistId.New(), "既存");
        _playlistRepoMock.SetupSequence(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([existing])
            .ThrowsAsync(new IOException("Lock timeout"));

        using var sut = new PlaylistViewModel(
            _playlistAppService,
            _libraryAppService,
            _audioServiceMock.Object,
            _eventBus);
        sut.LoadPlaylists();

        // Act
        sut.LoadPlaylists();

        // Assert
        Assert.True(sut.HasLoadError);
        Assert.False(string.IsNullOrWhiteSpace(sut.LastErrorMessage));
        Assert.Single(sut.UserPlaylists);
        Assert.Equal(existing.Id, sut.UserPlaylists[0].Id);
    }

    /// <summary>
    /// CreatePlaylistCommand 実行時にリポジトリ保存が失敗した場合、LastErrorMessage が設定され UserPlaylists に追加されないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void CreatePlaylistCommand_保存失敗時_エラーメッセージが設定されコレクションに追加されない()
    {
        // Arrange
        _playlistRepoMock.Setup(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("Disk locked"));

        using var sut = new PlaylistViewModel(
            _playlistAppService,
            _libraryAppService,
            _audioServiceMock.Object,
            _eventBus);

        // Act
        sut.CreatePlaylistCommand.Execute("Failed Playlist");

        // Assert
        Assert.Empty(sut.UserPlaylists);
        Assert.False(string.IsNullOrWhiteSpace(sut.LastErrorMessage));
    }

    /// <summary>
    /// ID 形式のプレイリスト [A, X]（X は未登録）に対して B の追記、X の再登録、および別曲 A の削除を行った場合、WPF（SelectPlaylistAsync）と MCP（ResolvePlaylistTracksAsync）の双方で曲順が完全に一致することを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task SelectPlaylistAsync_ID形式で未登録曲を含む追記と削除と再登録_WPFとMCPの曲順が一致する()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffectorWpfMcpIdParity_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string playlistsPath = Path.Combine(tempDir, "playlists.json");
            string tracksPath = Path.Combine(tempDir, "tracks.json");
            string favoritesPath = Path.Combine(tempDir, "favorites.json");

            var trackA = new Track(TrackId.New(), AudioPath.Create(Path.Combine(tempDir, "a.flac")), title: "Track A", artist: "Artist", album: "Album", duration: TimeSpan.FromSeconds(180));
            var trackX = new Track(TrackId.New(), AudioPath.Create(Path.Combine(tempDir, "x.flac")), title: "Track X", artist: "Artist", album: "Album", duration: TimeSpan.FromSeconds(190));
            var trackB = new Track(TrackId.New(), AudioPath.Create(Path.Combine(tempDir, "b.flac")), title: "Track B", artist: "Artist", album: "Album", duration: TimeSpan.FromSeconds(200));

            // ライブラリには A, B のみ登録（X は未登録）、プレイリストは ID 形式で [A, X]
            using (var seedTrackRepo = new JsonTrackRepository(tracksPath))
            using (var seedPlaylistRepo = new JsonPlaylistRepository(playlistsPath))
            {
                await seedTrackRepo.SaveRangeAsync([trackA, trackB]);
                await seedPlaylistRepo.SaveAsync(new UserPlaylist(PlaylistId.New(), "ID形式リスト", [trackA.Id, trackX.Id]));
            }

            // Act 1: X 未登録の間に B を追記して保存
            using (var editTrackRepo = new JsonTrackRepository(tracksPath))
            using (var editPlaylistRepo = new JsonPlaylistRepository(playlistsPath))
            {
                var editService = new PlaylistApplicationService(editPlaylistRepo, editTrackRepo, new InMemoryEventBus());
                UserPlaylist loaded = Assert.Single(await editService.GetAllPlaylistsAsync());
                IReadOnlyList<Track> added = PlaylistTrackOperationHelper.AddTracksPreservingOrder(loaded, [trackB]);
                Assert.Single(added);
                await editPlaylistRepo.SaveAsync(loaded);
            }

            // Act 2: X を同じ ID で再登録し、別リポジトリから WPF と MCP の両方で曲順を確認
            using (var reregisterTrackRepo = new JsonTrackRepository(tracksPath))
            {
                await reregisterTrackRepo.SaveAsync(trackX);
            }

            using (var verifyTrackRepo = new JsonTrackRepository(tracksPath))
            using (var verifyPlaylistRepo = new JsonPlaylistRepository(playlistsPath))
            using (var verifyFavRepo = new JsonFavoriteRepository(favoritesPath))
            {
                var eventBus = new InMemoryEventBus();
                var playlistService = new PlaylistApplicationService(verifyPlaylistRepo, verifyTrackRepo, eventBus, verifyFavRepo);
                var libraryService = new LibraryApplicationService(verifyTrackRepo, verifyFavRepo, _metadataExtractor, eventBus);
                using var sut = new PlaylistViewModel(playlistService, libraryService, _audioServiceMock.Object, eventBus);

                sut.LoadPlaylists();
                UserPlaylist reloaded = Assert.Single(sut.UserPlaylists);
                await sut.SelectPlaylistAsync(reloaded);
                IReadOnlyList<Track> mcpResolved = await playlistService.GetPlaylistTracksAsync(reloaded.Id, reloaded);

                // Assert 1: WPF・MCP ともに [A, X, B] で完全一致
                Assert.Equal([trackA.Id, trackX.Id, trackB.Id], sut.PlaylistTracks.Select(t => t.Id).ToArray());
                Assert.Equal([trackA.Id, trackX.Id, trackB.Id], mcpResolved.Select(t => t.Id).ToArray());
            }

            // Act 3: 再度 X が未登録の状態を想定し、A のみ削除しても X の ID が保持されることを検証
            using (var deleteTrackRepo = new JsonTrackRepository(tracksPath))
            using (var deletePlaylistRepo = new JsonPlaylistRepository(playlistsPath))
            {
                var deleteService = new PlaylistApplicationService(deletePlaylistRepo, deleteTrackRepo, new InMemoryEventBus());
                UserPlaylist loadedForDelete = Assert.Single(await deleteService.GetAllPlaylistsAsync());
                Assert.True(PlaylistTrackOperationHelper.RemoveTrackPreservingUnresolved(loadedForDelete, trackA));
                await deletePlaylistRepo.SaveAsync(loadedForDelete);
            }

            using (var finalTrackRepo = new JsonTrackRepository(tracksPath))
            using (var finalPlaylistRepo = new JsonPlaylistRepository(playlistsPath))
            using (var finalFavRepo = new JsonFavoriteRepository(favoritesPath))
            {
                var eventBus = new InMemoryEventBus();
                var playlistService = new PlaylistApplicationService(finalPlaylistRepo, finalTrackRepo, eventBus, finalFavRepo);
                var libraryService = new LibraryApplicationService(finalTrackRepo, finalFavRepo, _metadataExtractor, eventBus);
                using var sut = new PlaylistViewModel(playlistService, libraryService, _audioServiceMock.Object, eventBus);

                sut.LoadPlaylists();
                UserPlaylist finalPlaylist = Assert.Single(sut.UserPlaylists);
                await sut.SelectPlaylistAsync(finalPlaylist);
                IReadOnlyList<Track> finalMcpResolved = await playlistService.GetPlaylistTracksAsync(finalPlaylist.Id, finalPlaylist);

                // Assert 2: 削除後も WPF・MCP ともに [X, B] で完全一致
                Assert.Equal([trackX.Id, trackB.Id], sut.PlaylistTracks.Select(t => t.Id).ToArray());
                Assert.Equal([trackX.Id, trackB.Id], finalMcpResolved.Select(t => t.Id).ToArray());
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// CreatePlaylistWithTracks が順序保持・重複除外・サムネイル更新・一覧追加を行い、空名や空トラック時は作成しないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void CreatePlaylistWithTracks_有効入力および無効入力時_順序保持作成と無効入力拒否を行うこと()
    {
        // Arrange
        var saved = new List<UserPlaylist>();
        _playlistRepoMock.Setup(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()))
            .Callback<UserPlaylist, CancellationToken>((pl, _) => saved.Add(pl))
            .Returns(Task.CompletedTask);

        using var sut = new PlaylistViewModel(
            _playlistAppService,
            _libraryAppService,
            _audioServiceMock.Object,
            _eventBus);

        var track1 = new Track { FilePath = @"C:\Music\Alb1\song1.mp3", Title = "Song 1" };
        var track2 = new Track { FilePath = @"C:\Music\Alb2\song2.mp3", Title = "Song 2" };

        // Act
        UserPlaylist? invalidName = sut.CreatePlaylistWithTracks("   ", [track1]);
        UserPlaylist? emptyTracks = sut.CreatePlaylistWithTracks("Empty", Array.Empty<Track>());
        UserPlaylist? created = sut.CreatePlaylistWithTracks("  TOP 10  ", [track1, track2, track1]);

        // Assert
        Assert.Null(invalidName);
        Assert.Null(emptyTracks);
        Assert.NotNull(created);
        Assert.Equal("TOP 10", created!.Name);
        Assert.Equal([track1.Id, track2.Id], created.TrackIds);
        Assert.Equal(2, sut.GetOrCreatePlaylistItem(created).ThumbnailTrackPaths.Count);
        Assert.Single(sut.UserPlaylists);
        Assert.Single(saved);
    }

    /// <summary>
    /// EnsurePlaylistsLoadedAsync が初回のみリポジトリから非同期読み込みを行い、
    /// 未ロード状態で CreatePlaylistWithTracks を呼んだ場合も既存プレイリストが欠損しないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task EnsurePlaylistsLoadedAsync_初回のみ非同期読込し未ロード時の新規作成でも既存一覧を保持すること()
    {
        // Arrange
        var existing = new UserPlaylist(PlaylistId.New(), "Existing Playlist");
        var stored = new List<UserPlaylist> { existing };
        var repoMock = new Mock<IPlaylistRepository>();
        repoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => stored.ToList());
        repoMock.Setup(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()))
            .Callback<UserPlaylist, CancellationToken>((pl, _) => stored.Add(pl))
            .Returns(Task.CompletedTask);

        var service = new PlaylistApplicationService(repoMock.Object, _trackRepoMock.Object, _eventBus);
        using var sut = new PlaylistViewModel(service, _libraryAppService, _audioServiceMock.Object, _eventBus);
        using var sutForCreate = new PlaylistViewModel(service, _libraryAppService, _audioServiceMock.Object, _eventBus);

        // Act 1: コンストラクタ直後は未ロードであること
        Assert.False(sut.IsPlaylistsLoaded);
        repoMock.Verify(r => r.GetAllAsync(It.IsAny<CancellationToken>()), Times.Never);

        // Act 2: 2 回呼んでも初回のみリポジトリ読込されること
        await sut.EnsurePlaylistsLoadedAsync();
        await sut.EnsurePlaylistsLoadedAsync();

        // Act 3: 未ロード状態の別インスタンスで新規プレイリストを作成しても既存一覧が欠損しないこと
        var track = new Track { FilePath = @"C:\Music\s1.mp3", Title = "S1" };
        UserPlaylist? created = sutForCreate.CreatePlaylistWithTracks("Created Later", [track]);

        // Assert
        Assert.True(sut.IsPlaylistsLoaded);
        Assert.Equal("Existing Playlist", Assert.Single(sut.UserPlaylists).Name);
        Assert.NotNull(created);
        Assert.Equal(2, sutForCreate.UserPlaylists.Count);
        Assert.Contains(sutForCreate.UserPlaylists, p => p.Name == "Existing Playlist");
        Assert.Contains(sutForCreate.UserPlaylists, p => p.Name == "Created Later");
        repoMock.Verify(r => r.GetAllAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    /// <summary>
    /// EnsurePlaylistsLoadedAsync のバックグラウンド読み込み中に CreatePlaylistWithTracks が割り込んだ場合でも、
    /// 後から完了した古い非同期結果で新規作成プレイリストが上書き消失しないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task EnsurePlaylistsLoadedAsync_非同期読込中に新規作成が割り込んだ場合_古い非同期結果で上書き消失せず両方保持すること()
    {
        // Arrange
        var existing = new UserPlaylist(PlaylistId.New(), "Existing Playlist");
        var stored = new List<UserPlaylist> { existing };
        var firstLoadStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstLoadGate = new TaskCompletionSource<IReadOnlyList<UserPlaylist>>(TaskCreationOptions.RunContinuationsAsynchronously);
        int callCount = 0;

        var repoMock = new Mock<IPlaylistRepository>();
        repoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                int current = Interlocked.Increment(ref callCount);
                if (current == 1)
                {
                    firstLoadStarted.TrySetResult(true);
                    return firstLoadGate.Task;
                }

                return Task.FromResult<IReadOnlyList<UserPlaylist>>(stored.ToList());
            });
        repoMock.Setup(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()))
            .Callback<UserPlaylist, CancellationToken>((pl, _) => stored.Add(pl))
            .Returns(Task.CompletedTask);

        var service = new PlaylistApplicationService(repoMock.Object, _trackRepoMock.Object, _eventBus);
        using var sut = new PlaylistViewModel(service, _libraryAppService, _audioServiceMock.Object, _eventBus);

        // Act
        Task asyncLoadTask = sut.EnsurePlaylistsLoadedAsync();
        await firstLoadStarted.Task;

        var track = new Track { FilePath = @"C:\Music\interrupt.mp3", Title = "Interrupt" };
        UserPlaylist? created = sut.CreatePlaylistWithTracks("Created During Load", [track]);

        firstLoadGate.TrySetResult([existing]);
        await asyncLoadTask;

        // Assert
        Assert.NotNull(created);
        Assert.True(sut.IsPlaylistsLoaded);
        Assert.Equal(2, sut.UserPlaylists.Count);
        Assert.Contains(sut.UserPlaylists, p => p.Name == "Existing Playlist");
        Assert.Contains(sut.UserPlaylists, p => p.Name == "Created During Load");
    }

    /// <summary>
    /// EnsurePlaylistsLoadedAsync の共有ロード中に先行呼び出し元のトークンがキャンセルされても、
    /// 合流した後続呼び出し元は巻き添えにならず正常に読み込み完了することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task EnsurePlaylistsLoadedAsync_先行呼び出し元がキャンセルされた場合_合流した後続呼び出し元は巻き添えにならず完了すること()
    {
        // Arrange
        var existing = new UserPlaylist(PlaylistId.New(), "Shared Playlist");
        var loadStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var loadGate = new TaskCompletionSource<IReadOnlyList<UserPlaylist>>(TaskCreationOptions.RunContinuationsAsynchronously);

        var repoMock = new Mock<IPlaylistRepository>();
        repoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                loadStarted.TrySetResult(true);
                return loadGate.Task;
            });

        var service = new PlaylistApplicationService(repoMock.Object, _trackRepoMock.Object, _eventBus);
        using var sut = new PlaylistViewModel(service, _libraryAppService, _audioServiceMock.Object, _eventBus);
        using var ctsA = new CancellationTokenSource();
        using var ctsB = new CancellationTokenSource();

        // Act
        Task taskA = sut.EnsurePlaylistsLoadedAsync(ctsA.Token);
        await loadStarted.Task;
        Task taskB = sut.EnsurePlaylistsLoadedAsync(ctsB.Token);

        ctsA.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => taskA);

        loadGate.TrySetResult([existing]);
        await taskB;

        // Assert
        Assert.True(sut.IsPlaylistsLoaded);
        Assert.Equal("Shared Playlist", Assert.Single(sut.UserPlaylists).Name);
        repoMock.Verify(r => r.GetAllAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// プレイリスト削除確認で「いいえ」または「はい」を選択した場合の分岐と日本語確認ダイアログ呼び出しを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void DeletePlaylistCommand_確認ダイアログの応答に応じて_削除実行有無が切り替わること(bool confirmed, bool expectedRemains)
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = confirmed };
        var repoMock = new Mock<IPlaylistRepository>();
        repoMock.Setup(r => r.DeleteAsync(It.IsAny<PlaylistId>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var service = new PlaylistApplicationService(repoMock.Object, _trackRepoMock.Object, _eventBus);
        using var sut = new PlaylistViewModel(service, _libraryAppService, _audioServiceMock.Object, _eventBus, dialogService);
        var playlist = new UserPlaylist(PlaylistId.New(), "Chill Mix");
        sut.UserPlaylists.Add(playlist);

        // Act
        sut.DeletePlaylistCommand.Execute(playlist);

        // Assert
        Assert.Equal(expectedRemains, sut.UserPlaylists.Contains(playlist));
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
        Assert.Equal("プレイリストの削除", call.Title);
        Assert.Contains("Chill Mix", call.Message);
        Assert.True(call.IsDestructive);
    }

    /// <summary>
    /// プレイリストからの曲除外確認で「いいえ」または「はい」を選択した場合の分岐と日本語確認ダイアログ呼び出しを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task RemoveTrackAsync_確認ダイアログの応答に応じて_曲除外有無が切り替わること(bool confirmed, bool expectedRemains)
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = confirmed };
        var track = new Track { Title = "Track X", FilePath = @"C:\Music\x.mp3" };
        var playlist = new UserPlaylist(PlaylistId.New(), "My List");
        playlist.ReplaceTracks([track.Id]);
        var repoMock = new Mock<IPlaylistRepository>();
        repoMock.Setup(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        repoMock.Setup(r => r.UpdateAsync(playlist.Id, It.IsAny<Func<UserPlaylist, bool>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PlaylistId _, Func<UserPlaylist, bool> update, CancellationToken _) =>
            {
                update(playlist);
                return playlist;
            });
        var service = new PlaylistApplicationService(repoMock.Object, _trackRepoMock.Object, _eventBus);
        using var sut = new PlaylistViewModel(service, _libraryAppService, _audioServiceMock.Object, _eventBus, dialogService);

        await sut.SelectPlaylistAsync(playlist);
        sut.PlaylistTracks.Clear();
        sut.PlaylistTracks.Add(track);

        // Act
        await sut.RemoveTrackAsync(track);

        // Assert
        Assert.Equal(expectedRemains, sut.PlaylistTracks.Contains(track));
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
        Assert.Equal("曲の除外確認", call.Title);
        Assert.Contains("Track X", call.Message);
        Assert.True(call.IsDestructive);
    }

    /// <summary>
    /// プレイリスト保存失敗時、IDialogService 経由で日本語の保存エラー警告ダイアログが表示されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void CreatePlaylistWithTracks_リポジトリ保存失敗時_IDialogServiceで日本語警告ダイアログが表示されること()
    {
        // Arrange
        var dialogService = new FakeDialogService();
        var repoMock = new Mock<IPlaylistRepository>();
        repoMock.Setup(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("disk full"));
        var service = new PlaylistApplicationService(repoMock.Object, _trackRepoMock.Object, _eventBus);
        using var sut = new PlaylistViewModel(service, _libraryAppService, _audioServiceMock.Object, _eventBus, dialogService);
        var track = new Track { Title = "Track Y", FilePath = @"C:\Music\y.mp3" };

        // Act
        UserPlaylist? created = sut.CreatePlaylistWithTracks("Failed List", [track]);

        // Assert
        Assert.Null(created);
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowMessage), call.MethodName);
        Assert.Equal("プレイリスト保存エラー", call.Title);
        Assert.Equal(DialogIcon.Warning, call.Icon);
    }

    /// <summary>
    /// プレイリスト追加結果のトースト通知が単曲・複数曲・重複の各ケースで日本語かつ適切な種別で発行されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(1, 1, ToastType.Success, "に追加しました")]
    [InlineData(1, 0, ToastType.Info, "は既に")]
    [InlineData(3, 2, ToastType.Success, "2 曲を")]
    [InlineData(3, 0, ToastType.Info, "すべて既に")]
    public void NotifyAddTracksResult_単曲および複数曲の追加結果_期待される種別と日本語トーストが発行されること(
        int requestedCount,
        int addedCount,
        ToastType expectedType,
        string expectedSubstring)
    {
        // Arrange
        using var toastService = new FakeToastService();
        var service = new PlaylistApplicationService(_playlistRepoMock.Object, _trackRepoMock.Object, _eventBus);
        using var sut = new PlaylistViewModel(service, _libraryAppService, _audioServiceMock.Object, _eventBus, toastService: toastService);
        var playlist = new UserPlaylist(PlaylistId.New(), "Favorite Mix");
        var tracks = Enumerable.Range(1, requestedCount)
            .Select(i => new Track { Title = $"Song {i}", FilePath = $@"C:\Music\s{i}.mp3" })
            .ToList();

        // Act
        sut.NotifyAddTracksResult(playlist, tracks, addedCount);

        // Assert
        var call = Assert.Single(toastService.Calls);
        Assert.Equal(expectedType, call.Type);
        Assert.Contains("Favorite Mix", call.Message);
        Assert.Contains(expectedSubstring, call.Message);
    }

    /// <summary>
    /// プレイリストの作成・名称変更・削除・曲除外の各完了時に適切なトースト通知が発行されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task プレイリスト管理操作_作成リネーム曲除外削除の完了時_各トースト通知が発行されること()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        using var toastService = new FakeToastService();
        var storedPlaylists = new List<UserPlaylist>();
        var repoMock = new Mock<IPlaylistRepository>();
        repoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedPlaylists.ToList());
        repoMock.Setup(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()))
            .Callback<UserPlaylist, CancellationToken>((pl, _) => storedPlaylists.Add(pl))
            .Returns(Task.CompletedTask);
        repoMock.Setup(r => r.UpdateAsync(It.IsAny<PlaylistId>(), It.IsAny<Func<UserPlaylist, bool>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PlaylistId id, Func<UserPlaylist, bool> update, CancellationToken _) =>
            {
                var target = storedPlaylists.FirstOrDefault(p => p.Id == id);
                if (target is not null)
                {
                    update(target);
                }

                return target;
            });
        repoMock.Setup(r => r.DeleteAndReturnAsync(It.IsAny<PlaylistId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PlaylistId id, CancellationToken _) =>
            {
                var target = storedPlaylists.FirstOrDefault(p => p.Id == id);
                if (target is not null)
                {
                    storedPlaylists.Remove(target);
                }

                return target;
            });
        var service = new PlaylistApplicationService(repoMock.Object, _trackRepoMock.Object, _eventBus);
        using var sut = new PlaylistViewModel(service, _libraryAppService, _audioServiceMock.Object, _eventBus, dialogService, toastService);

        // Act 1: 作成
        sut.CreatePlaylistCommand.Execute("Drive Mix");
        var created = Assert.Single(sut.UserPlaylists);

        // Act 2: 名称変更
        bool renamed = sut.RenamePlaylistCore(created, "Night Drive");

        // Act 3: 曲除外
        var track = new Track { Title = "Track A", FilePath = @"C:\Music\a.mp3" };
        created.ReplaceTracks([track.Id]);
        await sut.SelectPlaylistAsync(created);
        sut.PlaylistTracks.Clear();
        sut.PlaylistTracks.Add(track);
        await sut.RemoveTrackAsync(track);

        // Act 4: 削除
        sut.DeletePlaylistCommand.Execute(created);

        // Assert
        Assert.True(renamed);
        Assert.Equal(4, toastService.Calls.Count);
        Assert.Equal(ToastType.Success, toastService.Calls[0].Type);
        Assert.Contains("Drive Mix", toastService.Calls[0].Message);
        Assert.Equal(ToastType.Success, toastService.Calls[1].Type);
        Assert.Contains("Night Drive", toastService.Calls[1].Message);
        Assert.Equal(ToastType.Info, toastService.Calls[2].Type);
        Assert.Contains("Track A", toastService.Calls[2].Message);
        Assert.Equal(ToastType.Info, toastService.Calls[3].Type);
        Assert.Contains("Night Drive", toastService.Calls[3].Message);
    }

    /// <summary>
    /// プレイリスト追加系コマンドがトラック未選択時は CanExecute=false、選択または有効パラメーター指定時は CanExecute=true となることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void プレイリスト追加コマンド_トラック選択状態とパラメーター有無_CanExecuteが正しく切り替わること()
    {
        // Arrange
        var service = new PlaylistApplicationService(_playlistRepoMock.Object, _trackRepoMock.Object, _eventBus);
        using var sut = new PlaylistViewModel(service, _libraryAppService, _audioServiceMock.Object, _eventBus);
        var track = new Track { Title = "Track A", FilePath = @"C:\Music\a.mp3" };
        var emptyAlbum = new Album("Empty", "Artist", 2024, Array.Empty<Track>());
        var filledAlbum = new Album("Filled", "Artist", 2024, [track]);
        sut.PlaylistTracks.Add(track);

        // Act & Assert 1: 未選択・null パラメーター時はすべて実行不可
        Assert.False(sut.AddSelectedToPlaylistCommand.CanExecute(null));
        Assert.False(sut.AddSelectedToPlaylistCommand.CanExecute(Array.Empty<Track>()));
        Assert.False(sut.AddSelectedToPlaylistCommand.CanExecute(emptyAlbum));
        Assert.False(sut.ShowAddToPlaylistDialogCommand.CanExecute(null));
        Assert.False(sut.ShowAddAlbumToPlaylistDialogCommand.CanExecute(null));
        Assert.False(sut.ShowAddAlbumToPlaylistDialogCommand.CanExecute(emptyAlbum));

        // Act & Assert 2: 選択後および有効パラメーター指定時は実行可能
        sut.DisplayPlaylistTracks[0].Track.IsSelected = true;
        Assert.True(sut.AddSelectedToPlaylistCommand.CanExecute(null));
        Assert.True(sut.AddSelectedToPlaylistCommand.CanExecute(track));
        Assert.True(sut.AddSelectedToPlaylistCommand.CanExecute(filledAlbum));
        Assert.True(sut.AddSelectedToPlaylistCommand.CanExecute(new[] { track }));
        Assert.True(sut.ShowAddToPlaylistDialogCommand.CanExecute(track));
        Assert.True(sut.ShowAddAlbumToPlaylistDialogCommand.CanExecute(filledAlbum));
    }

    /// <summary>
    /// CreatePlaylistCommand および RenamePlaylistCommand が IDialogService.ShowInput を日本語タイトル・プロンプトで呼び出し、
    /// 空文字・文字数上限・重複名バリデーションおよびキャンセル時未変更が正しく機能することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void プレイリスト作成とリネーム_IDialogServiceのShowInput経由実行時_日本語UIと重複バリデーションが機能すること()
    {
        // Arrange
        var dialogService = new FakeDialogService();
        var storedPlaylists = new List<UserPlaylist>();
        var repoMock = new Mock<IPlaylistRepository>();
        repoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => storedPlaylists.ToList());
        repoMock.Setup(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()))
            .Callback<UserPlaylist, CancellationToken>((pl, _) => storedPlaylists.Add(pl))
            .Returns(Task.CompletedTask);
        repoMock.Setup(r => r.UpdateAsync(It.IsAny<PlaylistId>(), It.IsAny<Func<UserPlaylist, bool>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PlaylistId id, Func<UserPlaylist, bool> update, CancellationToken _) =>
            {
                var target = storedPlaylists.FirstOrDefault(p => p.Id == id);
                if (target is not null)
                {
                    update(target);
                }

                return target;
            });
        var service = new PlaylistApplicationService(repoMock.Object, _trackRepoMock.Object, _eventBus);
        using var sut = new PlaylistViewModel(service, _libraryAppService, _audioServiceMock.Object, _eventBus, dialogService);
        sut.CreatePlaylistCommand.Execute("Existing Mix");
        var existing = Assert.Single(sut.UserPlaylists);

        // Act 1: キャンセル時は追加されない
        dialogService.InputResult = null;
        sut.CreatePlaylistCommand.Execute(null);
        Assert.Single(sut.UserPlaylists);

        // Act 2: 確定時は新規追加され、日本語タイトル・プロンプトおよび重複バリデーションが渡される
        dialogService.InputResult = "New Drive";
        sut.CreatePlaylistCommand.Execute(null);
        var createCall = dialogService.InputCalls[1];

        // Act 3: リネーム時は初期値に既存名が渡され、自身は許可・他プレイリスト重複は拒否される
        dialogService.InputResult = "Renamed Mix";
        sut.RenamePlaylistCommand.Execute(existing);
        var renameCall = dialogService.InputCalls[2];

        // Assert
        Assert.Equal(2, sut.UserPlaylists.Count);
        Assert.Equal("新規プレイリスト", createCall.Title);
        Assert.Equal("プレイリスト名を入力してください:", createCall.Message);
        Assert.NotNull(createCall.Validator);
        Assert.NotNull(createCall.Validator!("   "));
        Assert.NotNull(createCall.Validator!(new string('a', PlaylistViewModel.PlaylistNameMaxLength + 1)));
        Assert.NotNull(createCall.Validator!("new drive"));
        Assert.Null(createCall.Validator!("Unique List"));

        Assert.Equal("プレイリスト名の変更", renameCall.Title);
        Assert.Equal("新しいプレイリスト名を入力してください:", renameCall.Message);
        Assert.Equal("Existing Mix", renameCall.DefaultText);
        Assert.NotNull(renameCall.Validator);
        Assert.Null(renameCall.Validator!("Renamed Mix"));
        Assert.NotNull(renameCall.Validator!("NEW DRIVE"));
        Assert.Equal("Renamed Mix", existing.Name);
    }

    /// <summary>
    /// 左ペインのプレイリスト検索・ソート（名前順・曲数順・昇降順）・検索クリアおよび Empty State 出し分けを検証します（#736）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void TwoPane_プレイリスト検索とソートおよびEmptyState_正しく動作すること()
    {
        // Arrange
        var plA = new UserPlaylist(PlaylistId.New(), "Beta Mix", [TrackId.New(), TrackId.New()]);
        var plB = new UserPlaylist(PlaylistId.New(), "Alpha Chill", [TrackId.New()]);
        using var sut = new PlaylistViewModel(_playlistAppService, _libraryAppService, _audioServiceMock.Object, _eventBus);
        sut.UserPlaylists.Add(plA);
        sut.UserPlaylists.Add(plB);

        // Act & Assert: 名前順昇順
        sut.SelectedPlaylistSortOption = "Name";
        sut.IsPlaylistSortAscending = true;
        Assert.Equal("Alpha Chill", sut.FilteredPlaylists[0].Name);
        Assert.Equal("Beta Mix", sut.FilteredPlaylists[1].Name);
        Assert.Equal("全 2 件のプレイリスト", sut.PlaylistCountSummaryText);

        // Act & Assert: 曲数順降順
        sut.SelectedPlaylistSortOption = "TrackCount";
        sut.IsPlaylistSortAscending = false;
        Assert.Equal("Beta Mix", sut.FilteredPlaylists[0].Name);

        // Act & Assert: 検索フィルタ＆0件 Empty State
        sut.PlaylistSearchKeyword = "Alpha";
        Assert.Single(sut.FilteredPlaylists);
        Assert.False(sut.IsPlaylistListEmpty);

        sut.PlaylistSearchKeyword = "NotFound";
        Assert.True(sut.IsPlaylistListEmpty);
        Assert.False(sut.HasNoPlaylists);
        Assert.Equal("該当するプレイリストがありません", sut.PlaylistListEmptyTitle);

        sut.ClearPlaylistSearchCommand.Execute(null);
        Assert.Equal(2, sut.FilteredPlaylists.Count);
    }

    /// <summary>
    /// 右ペインの楽曲内検索・連番付与・サマリー表示・初期自動選択が正しく動作することを検証します（#736）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task TwoPane_楽曲検索と初期選択およびサマリー_正しく反映されること()
    {
        // Arrange
        var t1 = new Track { Title = "Midnight City", Artist = "M83", Album = "Hurry", Genre = "Synth", Duration = TimeSpan.FromSeconds(180), FilePath = @"C:\t1.flac" };
        var t2 = new Track { Title = "Get Lucky", Artist = "Daft Punk", Album = "RAM", Genre = "Funk", Duration = TimeSpan.FromSeconds(240), FilePath = @"C:\t2.flac" };
        var pl = new UserPlaylist(PlaylistId.New(), "Drive", [t1.Id, t2.Id]);
        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([t1, t2]);
        _playlistRepoMock.Setup(r => r.UpdateAsync(pl.Id, It.IsAny<Func<UserPlaylist, bool>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PlaylistId _, Func<UserPlaylist, bool> update, CancellationToken _) =>
            {
                update(pl);
                return pl;
            });

        using var sut = new PlaylistViewModel(_playlistAppService, _libraryAppService, _audioServiceMock.Object, _eventBus);
        sut.UserPlaylists.Add(pl);

        // Act: 初期選択およびトラック読み込み
        sut.EnsureInitialPlaylistSelected();
        await sut.SelectPlaylistAsync(pl);

        // Assert
        Assert.True(sut.HasSelectedPlaylist);
        Assert.Equal(2, sut.DisplayPlaylistTracks.Count);
        Assert.Equal(1, sut.DisplayPlaylistTracks[0].DisplayNumber);
        Assert.Equal(2, sut.DisplayPlaylistTracks[1].DisplayNumber);
        Assert.Contains("2 曲", sut.SelectedPlaylistSummaryText);
        Assert.Contains("7 分", sut.SelectedPlaylistSummaryText);

        // Act: 楽曲内検索
        sut.TrackSearchKeyword = "Daft";
        Assert.Single(sut.DisplayPlaylistTracks);
        Assert.Same(t2, sut.DisplayPlaylistTracks[0].Model);

        sut.TrackSearchKeyword = "Missing";
        Assert.True(sut.IsTrackListEmpty);
        Assert.Equal("条件に一致する楽曲がありません", sut.TrackListEmptyTitle);

        sut.ClearTrackSearchCommand.Execute(null);
        Assert.Equal(2, sut.DisplayPlaylistTracks.Count);
    }

    /// <summary>
    /// 初回表示時に非同期ロード完了前でも EnsureInitialPlaylistSelected() を予約しておけば、
    /// EnsurePlaylistsLoadedAsync() 完了後に先頭プレイリストが自動選択されることを検証します（#736）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task EnsureInitialPlaylistSelected_非同期ロード前呼び出し_ロード完了後に先頭プレイリストが自動選択されること()
    {
        // Arrange
        var pl1 = new UserPlaylist(PlaylistId.New(), "First Mix", updatedAt: DateTime.UtcNow);
        var pl2 = new UserPlaylist(PlaylistId.New(), "Second Mix", updatedAt: DateTime.UtcNow.AddMinutes(-10));
        _playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([pl1, pl2]);
        using var sut = new PlaylistViewModel(_playlistAppService, _libraryAppService, _audioServiceMock.Object, _eventBus);

        // Act: ロード前に初回選択を要求し、その後非同期ロードを実行
        sut.EnsureInitialPlaylistSelected();
        Assert.Null(sut.SelectedPlaylist);
        await sut.EnsurePlaylistsLoadedAsync();

        // Assert
        Assert.NotNull(sut.SelectedPlaylist);
        Assert.Equal("First Mix", sut.SelectedPlaylist.Name);
        Assert.True(sut.HasSelectedPlaylist);
    }

    /// <summary>
    /// 実 PlaylistSelectorView に楽曲を含む選択済み PlaylistViewModel をバインドした際に、
    /// 右ペイン Hero ヘッダーおよび楽曲行テンプレートまで含めて XAML バインディングエラーが 0 件であることを検証します（#736）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void PlaylistSelectorView_実ビューへのバインド_バインディングエラーが0件であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var converterScope = WpfStaTestHelper.EnsureAppConverterResources();

            var track = new Track
            {
                Title = "Bind Track",
                Artist = "Bind Artist",
                Album = "Bind Album",
                Genre = "Rock",
                Format = "FLAC",
                Duration = TimeSpan.FromSeconds(185),
                FilePath = string.Empty,
            };
            var pl = new UserPlaylist(PlaylistId.New(), "Bind Test");
            using var sut = new PlaylistViewModel(_playlistAppService, _libraryAppService, _audioServiceMock.Object, _eventBus);
            sut.UserPlaylists.Add(pl);
            sut.SelectPlaylistAsync(pl).GetAwaiter().GetResult();
            sut.PlaylistTracks.Add(track);

            using var listener = new AudioEffector.Tests.Presentation.Diagnostics.BindingErrorTraceListener();
            var view = new AudioEffector.Presentation.Views.PlaylistSelectorView();
            view.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml"),
            });
            view.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/ScrollBarResources.xaml"),
            });
            view.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/CommonControlStyles.xaml"),
            });
            view.DataContext = sut;

            var hostWindow = new System.Windows.Window
            {
                DataContext = new
                {
                    IsSelectionMode = false,
                    DeviceBrowser = new { IsTransferring = false },
                    Playlist = sut,
                    ToggleFavoriteCommand = new RelayCommand(_ => { }),
                },
                Content = view,
            };

            // Act
            hostWindow.Measure(new System.Windows.Size(960, 600));
            hostWindow.Arrange(new System.Windows.Rect(0, 0, 960, 600));
            hostWindow.UpdateLayout();

            // Assert
            Assert.False(listener.HasErrors, $"PlaylistSelectorView でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            Assert.Empty(listener.Errors);
        });
    }

    /// <summary>
    /// ReorderTrackAsync の正常並び替え時、表示順・連番・TrackIds・TrackPaths・サムネイルが更新され永続化されることを検証します（#737）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ReorderTrackAsync_正常並び替え_順序と行番号とサムネイルが更新され永続化されること()
    {
        // Arrange
        var t1 = new Track { Title = "Track 1", FilePath = @"C:\Music\AlbumA\01.flac" };
        var t2 = new Track { Title = "Track 2", FilePath = @"C:\Music\AlbumB\02.flac" };
        var t3 = new Track { Title = "Track 3", FilePath = @"C:\Music\AlbumC\03.flac" };
        var pl = new UserPlaylist(PlaylistId.New(), "Reorder Mix");
        pl.ReplaceTracks([t1.Id, t2.Id, t3.Id]);

        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([t1, t2, t3]);
        _playlistRepoMock.Setup(r => r.UpdateAsync(pl.Id, It.IsAny<Func<UserPlaylist, bool>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PlaylistId _, Func<UserPlaylist, bool> update, CancellationToken _) =>
            {
                update(pl);
                return pl;
            });

        using var sut = new PlaylistViewModel(_playlistAppService, _libraryAppService, _audioServiceMock.Object, _eventBus);
        sut.UserPlaylists.Add(pl);
        await sut.SelectPlaylistAsync(pl);

        // Act: 先頭(0)を末尾(2)へ移動
        bool moved = await sut.ReorderTrackAsync(0, 2);

        // Assert
        Assert.True(moved);
        Assert.True(sut.CanReorderTracks);
        Assert.Equal([t2.Title, t3.Title, t1.Title], sut.DisplayPlaylistTracks.Select(r => r.Track.Title).ToArray());
        Assert.Equal([1, 2, 3], sut.DisplayPlaylistTracks.Select(r => r.DisplayNumber).ToArray());
        Assert.Equal([t2.Id, t3.Id, t1.Id], pl.TrackIds.ToArray());
        Assert.Equal(t2.FilePath, sut.GetOrCreatePlaylistItem(pl).Thumbnail1);
        _playlistRepoMock.Verify(r => r.UpdateAsync(pl.Id, It.IsAny<Func<UserPlaylist, bool>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// 境界外・同一インデックス・検索フィルタ適用中は並び替えが無効化され順序が変化しないことを検証します（#737）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ReorderTrackAsync_境界外または検索フィルタ中_Falseを返し順序を変更しないこと()
    {
        // Arrange
        var t1 = new Track { Title = "Alpha", FilePath = @"C:\Music\1.flac" };
        var t2 = new Track { Title = "Beta", FilePath = @"C:\Music\2.flac" };
        var pl = new UserPlaylist(PlaylistId.New(), "Guard Mix");
        pl.ReplaceTracks([t1.Id, t2.Id]);
        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([t1, t2]);
        _playlistRepoMock.Setup(r => r.UpdateAsync(pl.Id, It.IsAny<Func<UserPlaylist, bool>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PlaylistId _, Func<UserPlaylist, bool> update, CancellationToken _) =>
            {
                update(pl);
                return pl;
            });

        using var sut = new PlaylistViewModel(_playlistAppService, _libraryAppService, _audioServiceMock.Object, _eventBus);
        sut.UserPlaylists.Add(pl);
        await sut.SelectPlaylistAsync(pl);

        // Act & Assert: 境界外・同一インデックス
        Assert.False(await sut.ReorderTrackAsync(-1, 1));
        Assert.False(await sut.ReorderTrackAsync(0, 5));
        Assert.False(await sut.ReorderTrackAsync(1, 1));

        // Act & Assert: 検索フィルタ適用中
        sut.TrackSearchKeyword = "Alpha";
        Assert.False(sut.CanReorderTracks);
        Assert.False(await sut.ReorderTrackAsync(0, 1));
        Assert.Equal([t1.Id, t2.Id], pl.TrackIds.ToArray());
        _playlistRepoMock.Verify(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// 並び替え永続化に失敗した場合、変更前の順序へロールバックされエラーメッセージが記録されることを検証します（#737）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ReorderTrackAsync_永続化失敗時_変更前順序へロールバックされエラーが記録されること()
    {
        // Arrange
        var t1 = new Track { Title = "First", FilePath = @"C:\Music\1.flac" };
        var t2 = new Track { Title = "Second", FilePath = @"C:\Music\2.flac" };
        var pl = new UserPlaylist(PlaylistId.New(), "Rollback Mix");
        pl.ReplaceTracks([t1.Id, t2.Id]);
        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([t1, t2]);
        _playlistRepoMock.Setup(r => r.UpdateAsync(pl.Id, It.IsAny<Func<UserPlaylist, bool>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PlaylistId _, Func<UserPlaylist, bool> update, CancellationToken _) =>
            {
                update(pl);
                return pl;
            });

        var failingRepoMock = new Mock<IPlaylistRepository>();
        failingRepoMock.Setup(r => r.UpdateAsync(It.IsAny<PlaylistId>(), It.IsAny<Func<UserPlaylist, bool>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("Disk full"));
        var failingService = new PlaylistApplicationService(failingRepoMock.Object, _trackRepoMock.Object, _eventBus);
        var dialogService = new FakeDialogService();

        using var sut = new PlaylistViewModel(failingService, _libraryAppService, _audioServiceMock.Object, _eventBus, dialogService);
        sut.UserPlaylists.Add(pl);
        await sut.SelectPlaylistAsync(pl);

        // Act
        bool moved = await sut.ReorderTrackAsync(0, 1);

        // Assert
        Assert.False(moved);
        Assert.Equal([t1.Id, t2.Id], pl.TrackIds.ToArray());
        Assert.Equal(["First", "Second"], sut.DisplayPlaylistTracks.Select(r => r.Track.Title).ToArray());
        Assert.False(string.IsNullOrWhiteSpace(sut.LastErrorMessage));
    }

    /// <summary>
    /// 未解決トラック参照を含むプレイリストで並び替えを行った場合、未解決エントリを保持したまま解決済みトラックが並び替わることを検証します（#737）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ReorderTrackAsync_未解決トラック参照を含むプレイリスト_未解決エントリを消失させず並び替えできること()
    {
        // Arrange
        var t1 = new Track { Title = "Track 1", FilePath = @"C:\Music\1.flac" };
        var missingId = TrackId.New();
        var t2 = new Track { Title = "Track 2", FilePath = @"C:\Music\2.flac" };
        var pl = new UserPlaylist(PlaylistId.New(), "Partial Mix");
        pl.ReplaceTracks([t1.Id, missingId, t2.Id]);

        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([t1, t2]);
        _playlistRepoMock.Setup(r => r.UpdateAsync(pl.Id, It.IsAny<Func<UserPlaylist, bool>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PlaylistId _, Func<UserPlaylist, bool> update, CancellationToken _) =>
            {
                update(pl);
                return pl;
            });

        using var sut = new PlaylistViewModel(_playlistAppService, _libraryAppService, _audioServiceMock.Object, _eventBus);
        sut.UserPlaylists.Add(pl);
        await sut.SelectPlaylistAsync(pl);
        Assert.Equal(2, sut.PlaylistTracks.Count);

        // Act: 解決済みインデックス 0 (t1) を 1 (t2) へ移動
        bool moved = await sut.ReorderTrackAsync(0, 1);

        // Assert: 未解決 ID が保持されたまま t1 と t2 が並び替わる
        Assert.True(moved);
        Assert.Contains(missingId, pl.TrackIds);
        Assert.Equal(3, pl.TrackIds.Count);
        Assert.Equal([missingId, t2.Id, t1.Id], pl.TrackIds.ToArray());
        Assert.Equal(["Track 2", "Track 1"], sut.DisplayPlaylistTracks.Select(r => r.Track.Title).ToArray());
    }

    /// <summary>
    /// プレイリスト再読み込みおよび Dispose 時に _playlistItemsById レジストリから不要エントリが剪定・クリアされることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SharedPlaylistItemRegistry_再読み込みおよびDispose時_不要エントリが剪定クリアされること()
    {
        // Arrange
        var plKeep = new UserPlaylist(PlaylistId.New(), "Keep");
        var plDrop = new UserPlaylist(PlaylistId.New(), "Drop");
        _playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([plKeep, plDrop]);
        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());

        using var sut = new PlaylistViewModel(_playlistAppService, _libraryAppService, _audioServiceMock.Object, _eventBus);
        sut.LoadPlaylists();
        var keepItemBefore = sut.GetOrCreatePlaylistItem(plKeep);
        var dropItemBefore = sut.GetOrCreatePlaylistItem(plDrop);

        // Act 1: plDrop が含まれない一覧を再読み込み
        _playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([plKeep]);
        sut.LoadPlaylists();

        // Assert 1: plKeep は同一インスタンスが維持され、plDrop は剪定されている（再取得すると新インスタンス）
        Assert.Same(keepItemBefore, sut.GetOrCreatePlaylistItem(plKeep));
        Assert.NotSame(dropItemBefore, sut.GetOrCreatePlaylistItem(plDrop));

        // Act 2: Dispose でレジストリが全クリアされる
        sut.Dispose();
        Assert.NotSame(keepItemBefore, sut.GetOrCreatePlaylistItem(plKeep));
    }

    /// <summary>
    /// 実 WPF Dispatcher 環境で選択中プレイリストを削除した際、PlaylistUpdatedEvent 再入によるデッドロックや
    /// 削除済みインスタンスの残留を起こさず、次プレイリストへ切り替わり一覧画面へ遷移することを検証します（#837）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task DeletePlaylistAsync_実WPFDispatcherで選択中プレイリスト削除時_デッドロックせず次プレイリスト選択と一覧遷移が完了すること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffectorPlaylistDeleteSta_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string playlistsPath = Path.Combine(tempDir, "playlists.json");
            string tracksPath = Path.Combine(tempDir, "tracks.json");
            string favoritesPath = Path.Combine(tempDir, "favorites.json");

            var track1 = new Track(TrackId.New(), AudioPath.Create(Path.Combine(tempDir, "t1.flac")), title: "Track 1", artist: "Artist", album: "Album", duration: TimeSpan.FromSeconds(180));
            var track2 = new Track(TrackId.New(), AudioPath.Create(Path.Combine(tempDir, "t2.flac")), title: "Track 2", artist: "Artist", album: "Album", duration: TimeSpan.FromSeconds(200));
            var pl1 = new UserPlaylist(PlaylistId.New(), "First Playlist", [track1.Id]);
            var pl2 = new UserPlaylist(PlaylistId.New(), "Second Playlist", [track2.Id]);

            using (var seedTrackRepo = new JsonTrackRepository(tracksPath))
            using (var seedPlaylistRepo = new JsonPlaylistRepository(playlistsPath))
            {
                await seedTrackRepo.SaveRangeAsync([track1, track2]);
                await seedPlaylistRepo.SaveAsync(pl1);
                await seedPlaylistRepo.SaveAsync(pl2);
            }

            WpfStaTestHelper.RunInStaThread(() =>
            {
                using var trackRepo = new JsonTrackRepository(tracksPath);
                using var playlistRepo = new JsonPlaylistRepository(playlistsPath);
                using var favRepo = new JsonFavoriteRepository(favoritesPath);
                var eventBus = new InMemoryEventBus();
                var playlistService = new PlaylistApplicationService(playlistRepo, trackRepo, eventBus, favRepo);
                var libraryService = new LibraryApplicationService(trackRepo, favRepo, _metadataExtractor, eventBus);
                var dialogService = new FakeDialogService { ConfirmationResult = true };
                using var toastService = new FakeToastService();
                using var sut = new PlaylistViewModel(playlistService, libraryService, _audioServiceMock.Object, eventBus, dialogService, toastService);

                var requestedViews = new List<ViewType>();
                sut.ViewRequested += viewType => requestedViews.Add(viewType);

                sut.LoadPlaylists();
                UserPlaylist target = Assert.Single(sut.UserPlaylists, p => p.Id == pl1.Id);
                WpfStaTestHelper.WaitForTaskWithDispatcherPump(
                    sut.SelectPlaylistAsync(target),
                    TimeSpan.FromSeconds(5),
                    "選択中プレイリストの初期ロードがタイムアウトしました。");

                // Act: 選択中プレイリストを削除（UI スレッドをブロックせず完了すること）
                Task deleteTask = sut.DeletePlaylistAsync(target);
                WpfStaTestHelper.WaitForTaskWithDispatcherPump(
                    deleteTask,
                    TimeSpan.FromSeconds(5),
                    "選択中プレイリストの削除がデッドロックまたはタイムアウトしました。");
                WpfStaTestHelper.FlushDispatcher();

                // Assert: 削除済み参照が残留せず、次プレイリストへ切り替わり一覧遷移イベントが発火する
                Assert.DoesNotContain(sut.UserPlaylists, p => p.Id == pl1.Id);
                Assert.NotNull(sut.SelectedPlaylist);
                Assert.Equal(pl2.Id, sut.SelectedPlaylist!.Id);
                Assert.Contains(ViewType.Playlists, requestedViews);
                Assert.Contains(toastService.Calls, c => c.Type == ToastType.Info && c.Message.Contains("First Playlist"));
            });

            using var verifyRepo = new JsonPlaylistRepository(playlistsPath);
            IReadOnlyList<UserPlaylist> remaining = await verifyRepo.GetAllAsync();
            Assert.Equal(pl2.Id, Assert.Single(remaining).Id);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// 実 WPF Dispatcher 環境で選択中プレイリストをリネームした際、PlaylistUpdatedEvent 再入による UI スレッドの
    /// 相互デッドロックや SelectedPlaylist 参照・収録曲一覧の食い違いを起こさず完了することを検証します（#893）。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task RenamePlaylistCore_実WPFDispatcherで選択中プレイリストリネーム時_デッドロックせず名称と選択状態が更新されること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffectorPlaylistRenameSta_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string playlistsPath = Path.Combine(tempDir, "playlists.json");
            string tracksPath = Path.Combine(tempDir, "tracks.json");
            string favoritesPath = Path.Combine(tempDir, "favorites.json");

            var track1 = new Track(TrackId.New(), AudioPath.Create(Path.Combine(tempDir, "t1.flac")), title: "Track 1", artist: "Artist", album: "Album", duration: TimeSpan.FromSeconds(180));
            var pl1 = new UserPlaylist(PlaylistId.New(), "Original Playlist", [track1.Id]);

            using (var seedTrackRepo = new JsonTrackRepository(tracksPath))
            using (var seedPlaylistRepo = new JsonPlaylistRepository(playlistsPath))
            {
                await seedTrackRepo.SaveRangeAsync([track1]);
                await seedPlaylistRepo.SaveAsync(pl1);
            }

            WpfStaTestHelper.RunInStaThread(() =>
            {
                using var trackRepo = new JsonTrackRepository(tracksPath);
                using var playlistRepo = new JsonPlaylistRepository(playlistsPath);
                using var favRepo = new JsonFavoriteRepository(favoritesPath);
                var eventBus = new InMemoryEventBus();
                var playlistService = new PlaylistApplicationService(playlistRepo, trackRepo, eventBus, favRepo);
                var libraryService = new LibraryApplicationService(trackRepo, favRepo, _metadataExtractor, eventBus);
                var dialogService = new FakeDialogService();
                using var toastService = new FakeToastService();
                using var sut = new PlaylistViewModel(playlistService, libraryService, _audioServiceMock.Object, eventBus, dialogService, toastService);

                sut.LoadPlaylists();
                UserPlaylist target = Assert.Single(sut.UserPlaylists, p => p.Id == pl1.Id);
                WpfStaTestHelper.WaitForTaskWithDispatcherPump(
                    sut.SelectPlaylistAsync(target),
                    TimeSpan.FromSeconds(5),
                    "選択中プレイリストの初期ロードがタイムアウトしました。");
                Assert.Single(sut.PlaylistTracks);

                // Act: 選択中プレイリストを UI スレッド上でリネーム（相互デッドロックしないこと）
                bool renamed = sut.RenamePlaylistCore(target, "Renamed Playlist");
                WpfStaTestHelper.FlushDispatcher();

                // Assert: 選択参照・表示名・収録曲・トーストが整合維持されること
                Assert.True(renamed);
                Assert.Same(target, sut.SelectedPlaylist);
                Assert.Equal("Renamed Playlist", target.Name);
                Assert.Equal("Renamed Playlist", sut.CurrentPlaylistName);
                Assert.Equal([track1.Id], sut.PlaylistTracks.Select(t => t.Id).ToArray());
                Assert.Contains(toastService.Calls, c => c.Type == ToastType.Success && c.Message.Contains("Renamed Playlist"));
            });

            using var verifyRepo = new JsonPlaylistRepository(playlistsPath);
            IReadOnlyList<UserPlaylist> stored = await verifyRepo.GetAllAsync();
            Assert.Equal("Renamed Playlist", Assert.Single(stored).Name);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// 初回ロード済み状態であっても ReloadPlaylistsFromRepositoryAsync がリポジトリから最新のプレイリスト一覧を強制再読み込みすることを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ReloadPlaylistsFromRepositoryAsync_外部更新後に強制再読込した場合_既存ロード済みでも最新一覧が反映されること()
    {
        // Arrange
        var initialPlaylist = new UserPlaylist(PlaylistId.New(), "Initial Playlist", []);
        var externalPlaylist = new UserPlaylist(PlaylistId.New(), "MCP Added Playlist", []);
        var renamedInitial = new UserPlaylist(initialPlaylist.Id, "Initial Playlist (Updated)", []);

        IReadOnlyList<UserPlaylist> currentRepoState = [initialPlaylist];
        _playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => currentRepoState);

        using var sut = new PlaylistViewModel(
            _playlistAppService,
            _libraryAppService,
            _audioServiceMock.Object,
            _eventBus);

        await sut.EnsurePlaylistsLoadedAsync();
        Assert.Single(sut.UserPlaylists);

        // 外部要因（MCP サーバ等）でプレイリストが更新された状態を模擬
        currentRepoState = [renamedInitial, externalPlaylist];

        // Act
        await sut.ReloadPlaylistsFromRepositoryAsync();

        // Assert
        Assert.False(sut.HasLoadError);
        Assert.Equal(2, sut.UserPlaylists.Count);
        Assert.Contains(sut.UserPlaylists, p => p.Id == initialPlaylist.Id && p.Name == "Initial Playlist (Updated)");
        Assert.Contains(sut.UserPlaylists, p => p.Id == externalPlaylist.Id && p.Name == "MCP Added Playlist");
        Assert.Equal(2, sut.FilteredPlaylists.Count);
    }

    /// <summary>
    /// ReloadSelectedPlaylistPreservingSearchAsync が選択中プレイリストの楽曲検索キーワードを維持したまま最新の楽曲一覧とプレイリスト名を同期することを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ReloadSelectedPlaylistPreservingSearchAsync_検索キーワード設定中に再読込した場合_検索条件を維持したまま最新トラックが反映されること()
    {
        // Arrange
        var track1 = new Track { FilePath = @"C:\Music\jazz_1.mp3", Title = "Midnight Jazz" };
        var track2 = new Track { FilePath = @"C:\Music\rock_1.mp3", Title = "Electric Rock" };
        var track3 = new Track { FilePath = @"C:\Music\jazz_2.mp3", Title = "Blue Jazz" };
        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([track1, track2, track3]);

        var initialPlaylist = new UserPlaylist(PlaylistId.New(), "My List", [track1.Id, track2.Id]);
        var updatedPlaylist = new UserPlaylist(initialPlaylist.Id, "My List v2", [track1.Id, track2.Id, track3.Id]);

        using var sut = new PlaylistViewModel(
            _playlistAppService,
            _libraryAppService,
            _audioServiceMock.Object,
            _eventBus);

        await sut.SelectPlaylistAsync(initialPlaylist);
        sut.TrackSearchKeyword = "Jazz";
        Assert.Single(sut.DisplayPlaylistTracks);

        // Act
        await sut.ReloadSelectedPlaylistPreservingSearchAsync(updatedPlaylist);

        // Assert
        Assert.Equal("Jazz", sut.TrackSearchKeyword);
        Assert.Equal("My List v2", sut.CurrentPlaylistName);
        Assert.Equal(3, sut.PlaylistTracks.Count);
        Assert.Equal(2, sut.DisplayPlaylistTracks.Count);
        Assert.All(sut.DisplayPlaylistTracks, row => Assert.Contains("Jazz", row.Track.Title));
    }

    /// <summary>
    /// ReloadPlaylistsFromRepositoryAsync の読み込み失敗時、表示中のプレイリスト一覧を破壊せずエラー状態を記録することを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ReloadPlaylistsFromRepositoryAsync_読み込み失敗時_既存一覧を破壊せずエラー状態を記録すること()
    {
        // Arrange
        var existingPlaylist = new UserPlaylist(PlaylistId.New(), "Existing", []);
        bool shouldThrow = false;
        _playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .Returns(() => shouldThrow
                ? Task.FromException<IReadOnlyList<UserPlaylist>>(new IOException("file locked"))
                : Task.FromResult<IReadOnlyList<UserPlaylist>>([existingPlaylist]));

        using var sut = new PlaylistViewModel(
            _playlistAppService,
            _libraryAppService,
            _audioServiceMock.Object,
            _eventBus);

        await sut.EnsurePlaylistsLoadedAsync();
        Assert.Single(sut.UserPlaylists);

        shouldThrow = true;

        // Act
        await sut.ReloadPlaylistsFromRepositoryAsync();

        // Assert
        Assert.True(sut.HasLoadError);
        Assert.NotNull(sut.LastErrorMessage);
        Assert.Single(sut.UserPlaylists);
        Assert.Equal("Existing", sut.UserPlaylists[0].Name);
    }

    /// <summary>
    /// SyncPlaylistsFromRepositoryAsync が外部更新を反映し、左ペイン検索・ソート条件と右ペイン選択中プレイリスト詳細（楽曲検索キーワード含む）を最新化することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SyncPlaylistsFromRepositoryAsync_外部更新時に一覧と選択中プレイリストを最新化し検索条件を維持すること()
    {
        // Arrange
        var track1 = new Track { FilePath = @"C:\Music\jazz_a.mp3", Title = "Midnight Jazz" };
        var track2 = new Track { FilePath = @"C:\Music\pop_b.mp3", Title = "Sunny Pop" };
        var track3 = new Track { FilePath = @"C:\Music\jazz_c.mp3", Title = "Smooth Jazz" };
        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([track1, track2, track3]);

        var playlistId = PlaylistId.New();
        var initialPlaylist = new UserPlaylist(playlistId, "Chill Beats", [track1.Id, track2.Id]);
        var updatedPlaylist = new UserPlaylist(playlistId, "Chill Beats Updated", [track1.Id, track2.Id, track3.Id]);
        var addedPlaylist = new UserPlaylist(PlaylistId.New(), "Chill Night", [track3.Id]);

        List<UserPlaylist> currentRepoState = [initialPlaylist];
        _playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => currentRepoState.ToList());

        using var sut = new PlaylistViewModel(
            _playlistAppService,
            _libraryAppService,
            _audioServiceMock.Object,
            _eventBus);

        await sut.EnsurePlaylistsLoadedAsync();
        sut.PlaylistSearchKeyword = "Chill";
        await sut.SelectPlaylistAsync(initialPlaylist);
        sut.TrackSearchKeyword = "Jazz";
        Assert.Single(sut.DisplayPlaylistTracks);

        currentRepoState = [updatedPlaylist, addedPlaylist];

        // Act
        await sut.SyncPlaylistsFromRepositoryAsync();

        // Assert
        Assert.Equal("Chill", sut.PlaylistSearchKeyword);
        Assert.Equal("Jazz", sut.TrackSearchKeyword);
        Assert.Equal(2, sut.UserPlaylists.Count);
        Assert.Equal(2, sut.FilteredPlaylists.Count);
        Assert.NotNull(sut.SelectedPlaylist);
        Assert.Equal(playlistId, sut.SelectedPlaylist!.Id);
        Assert.Equal("Chill Beats Updated", sut.CurrentPlaylistName);
        Assert.Equal(playlistId, sut.SelectedPlaylistItem!.Model.Id);
        Assert.Equal(3, sut.PlaylistTracks.Count);
        Assert.Equal(2, sut.DisplayPlaylistTracks.Count);
    }

    /// <summary>
    /// SyncPlaylistsFromRepositoryAsync 実行時に選択中プレイリストが外部削除されていた場合、クラッシュせず選択解除されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SyncPlaylistsFromRepositoryAsync_選択中プレイリストが外部削除された場合_選択解除されること()
    {
        // Arrange
        var track1 = new Track { FilePath = @"C:\Music\song_1.mp3", Title = "Song 1" };
        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([track1]);

        var targetPlaylist = new UserPlaylist(PlaylistId.New(), "To Be Deleted", [track1.Id]);
        var remainingPlaylist = new UserPlaylist(PlaylistId.New(), "Remaining", []);

        List<UserPlaylist> currentRepoState = [targetPlaylist, remainingPlaylist];
        _playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => currentRepoState.ToList());

        using var sut = new PlaylistViewModel(
            _playlistAppService,
            _libraryAppService,
            _audioServiceMock.Object,
            _eventBus);

        await sut.EnsurePlaylistsLoadedAsync();
        await sut.SelectPlaylistAsync(targetPlaylist);
        Assert.NotNull(sut.SelectedPlaylist);

        currentRepoState = [remainingPlaylist];

        // Act
        await sut.SyncPlaylistsFromRepositoryAsync();

        // Assert
        Assert.Single(sut.UserPlaylists);
        Assert.Equal(remainingPlaylist.Id, sut.UserPlaylists[0].Id);
        Assert.Null(sut.SelectedPlaylist);
        Assert.Null(sut.SelectedPlaylistItem);
        Assert.Empty(sut.PlaylistTracks);
        Assert.Empty(sut.DisplayPlaylistTracks);
    }

    /// <summary>
    /// プレイリスト読み込みおよび保存時に生の英語例外メッセージが発生しても、LastErrorMessage に生英語が露出せず日本語メッセージが設定されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task PersistenceFailure_英語生例外発生時_LastErrorMessageに生英語を露出せず日本語メッセージを設定すること()
    {
        // Arrange
        _playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("The process cannot access the file 'playlists.json'.", unchecked((int)0x80070020)));

        using var sut = new PlaylistViewModel(
            _playlistAppService,
            _libraryAppService,
            _audioServiceMock.Object,
            _eventBus);

        // Act
        await sut.ReloadPlaylistsFromRepositoryAsync();

        // Assert
        Assert.True(sut.HasLoadError);
        Assert.NotNull(sut.LastErrorMessage);
        Assert.Contains("プレイリストの読み込みに失敗しました。", sut.LastErrorMessage);
        Assert.Contains("別のアプリケーションまたはプロセスで使用中", sut.LastErrorMessage);
        Assert.DoesNotContain("The process cannot access", sut.LastErrorMessage);

        // Arrange (保存失敗)
        _playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _playlistRepoMock.Setup(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UnauthorizedAccessException("Access to the path 'C:\\data\\playlists.json' is denied."));

        // Act
        var created = sut.CreatePlaylistWithTracks("テスト", [new Track { FilePath = @"C:\Music\a.mp3", Title = "A" }]);

        // Assert
        Assert.Null(created);
        Assert.NotNull(sut.LastErrorMessage);
        Assert.Contains("プレイリストの保存に失敗しました。", sut.LastErrorMessage);
        Assert.Contains("アクセス権限", sut.LastErrorMessage);
        Assert.DoesNotContain("Access to the path", sut.LastErrorMessage);
    }

    /// <summary>
    /// プレイリスト内にオフライン楽曲が含まれる場合、一覧表示および除外操作は維持しつつ、
    /// オフライン楽曲の単曲再生を抑止し、一括再生／シャッフル再生時は利用可能楽曲のみ対象とすることを検証します（CN-LIB-INV-004）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task OfflinePlaylistTracks_再生ガードと一括再生フィルタおよびプレイリスト除外_CN_LIB_INV_004を満たすこと()
    {
        // Arrange
        var availableTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\online.flac"),
            title: "Online Track",
            artist: "Artist A",
            album: "Album A",
            duration: TimeSpan.FromSeconds(180),
            isAvailable: true);
        var offlineTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"D:\Offline\offline.flac"),
            title: "Offline Track",
            artist: "Artist B",
            album: "Album B",
            duration: TimeSpan.FromSeconds(200),
            isAvailable: false);

        var playlist = new UserPlaylist(
            PlaylistId.New(),
            "Mixed Playlist",
            [availableTrack.Id, offlineTrack.Id]);

        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([availableTrack, offlineTrack]);
        _playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([playlist]);
        _playlistRepoMock.Setup(r => r.GetByIdAsync(playlist.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(playlist);
        _playlistRepoMock.Setup(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _playlistRepoMock.Setup(r => r.UpdateAsync(playlist.Id, It.IsAny<Func<UserPlaylist, bool>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PlaylistId _, Func<UserPlaylist, bool> update, CancellationToken _) =>
            {
                update(playlist);
                return playlist;
            });

        var dialogService = new FakeDialogService { ConfirmationResult = true };

        using var sut = new PlaylistViewModel(
            _playlistAppService,
            _libraryAppService,
            _audioServiceMock.Object,
            _eventBus,
            dialogService: dialogService);

        var playbackCalls = new List<IReadOnlyList<Track>>();
        sut.PlaybackRequested += (tracks, _, _) => playbackCalls.Add(tracks);

        await sut.SelectPlaylistAsync(playlist);

        // Assert 1: オフライン楽曲がプレイリスト一覧に含まれること
        Assert.Equal(2, sut.PlaylistTracks.Count);
        Assert.Equal([availableTrack.Id, offlineTrack.Id], sut.PlaylistTracks.Select(t => t.Id).ToArray());

        // Assert & Act 2: オフライン楽曲の単曲再生は CanExecute=false かつ実行しても再生されないこと
        Assert.False(sut.PlayTrackFromPlaylistCommand.CanExecute(offlineTrack));
        Assert.True(sut.PlayTrackFromPlaylistCommand.CanExecute(availableTrack));
        sut.PlayTrackFromPlaylistCommand.Execute(offlineTrack);
        Assert.Empty(playbackCalls);

        // Act & Assert 3: プレイリスト一括再生・シャッフル再生は利用可能曲のみ対象となること
        sut.PlayPlaylistCommand.Execute(playlist);
        sut.ShufflePlayPlaylistCommand.Execute(playlist);
        Assert.Equal(2, playbackCalls.Count);
        Assert.All(playbackCalls, tracks =>
        {
            var onlyTrack = Assert.Single(tracks);
            Assert.Equal(availableTrack.Id, onlyTrack.Id);
        });

        // Act & Assert 4: オフライン曲のみのプレイリストでは一括再生しても再生されないこと
        var offlineOnlyPlaylist = new UserPlaylist(
            PlaylistId.New(),
            "Offline Only",
            [offlineTrack.Id]);
        sut.PlayPlaylistCommand.Execute(offlineOnlyPlaylist);
        sut.ShufflePlayPlaylistCommand.Execute(offlineOnlyPlaylist);
        Assert.Equal(2, playbackCalls.Count);

        // Act & Assert 5: オフライン楽曲のプレイリスト除外は引き続き実行可能であること
        await sut.RemoveTrackAsync(offlineTrack);
        var remaining = Assert.Single(sut.PlaylistTracks);
        Assert.Equal(availableTrack.Id, remaining.Id);
    }

    /// <summary>
    /// 選択中プレイリストの合計再生時間の境界値（0 秒・1 分未満・1 分以上・1 時間以上）に応じたサマリー文字列が生成されることを検証します（#1201）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(0, "0 分")]
    [InlineData(1, "1分未満")]
    [InlineData(11, "1分未満")]
    [InlineData(59, "1分未満")]
    [InlineData(60, "1 分")]
    [InlineData(3600, "1.0 時間")]
    [InlineData(5400, "1.5 時間")]
    public async Task SelectedPlaylistSummaryText_合計再生時間の境界値_期待どおりの表記を含むこと(int seconds, string expectedDuration)
    {
        // Arrange
        var track = new Track
        {
            Title = "Boundary Track",
            Artist = "Artist",
            Album = "Album",
            Duration = TimeSpan.FromSeconds(seconds),
            FilePath = @"C:\Music\pl_boundary.flac",
        };
        var playlist = new UserPlaylist(PlaylistId.New(), "Boundary PL", [track.Id]);
        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([track]);
        _playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([playlist]);
        _playlistRepoMock.Setup(r => r.GetByIdAsync(playlist.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(playlist);

        using var sut = new PlaylistViewModel(_playlistAppService, _libraryAppService, _audioServiceMock.Object, _eventBus);

        // Act
        await sut.SelectPlaylistAsync(playlist);

        // Assert
        Assert.Contains($"1 曲 • {expectedDuration} • 更新:", sut.SelectedPlaylistSummaryText);
    }
}
