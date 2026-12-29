using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.Presentation.Helpers;
using AudioEffector.Tests.TestDoubles;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="LibraryStatsViewModel"/> の期間フィルタ切替・TOP 10 再生・プレイリスト化・画面遷移・遅延更新コアレッシング・0 件フォールバックを検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class LibraryStatsViewModelTests
{
    private sealed class ImmediateDispatcherStub : IUiDispatcher
    {
        public void Invoke(Action action) => action();
        public void BeginInvoke(Action action) => action();
    }

    private sealed class QueuedDispatcherStub : IUiDispatcher
    {
        private readonly Queue<Action> _pending = new();

        public int PendingCount => _pending.Count;

        public void Invoke(Action action) => action();

        public void BeginInvoke(Action action) => _pending.Enqueue(action);

        public void FlushAll()
        {
            while (_pending.Count > 0)
            {
                _pending.Dequeue().Invoke();
            }
        }
    }

    private static Track CreateTrack(string title, string artist, string album, string filePath, int seconds = 200)
    {
        return new Track
        {
            FilePath = filePath,
            Title = title,
            Artist = artist,
            Album = album,
            Duration = TimeSpan.FromSeconds(seconds),
        };
    }

    private static (LibraryViewModel LibraryVm, PlaylistViewModel PlaylistVm, List<UserPlaylist> SavedPlaylists) CreateLibraryAndPlaylist(
        IAudioService audioService,
        IReadOnlyList<Track> tracks,
        IReadOnlyList<Album>? albums = null)
    {
        var trackRepoMock = new Mock<ITrackRepository>();
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        var playlistRepoMock = new Mock<IPlaylistRepository>();
        var metadataMock = new Mock<IMetadataExtractor>();
        var settingsMock = new Mock<ISettingsService>();
        var eventBus = new InMemoryEventBus();

        var savedPlaylists = new List<UserPlaylist>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => savedPlaylists.ToList());
        playlistRepoMock.Setup(r => r.SaveAsync(It.IsAny<UserPlaylist>(), It.IsAny<CancellationToken>()))
            .Callback<UserPlaylist, CancellationToken>((pl, _) => savedPlaylists.Add(pl))
            .Returns(System.Threading.Tasks.Task.CompletedTask);
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());

        var libraryService = new LibraryApplicationService(trackRepoMock.Object, favoriteRepoMock.Object, metadataMock.Object, eventBus);
        var playlistService = new PlaylistApplicationService(playlistRepoMock.Object, trackRepoMock.Object, eventBus);

        var playlistVm = new PlaylistViewModel(playlistService, libraryService, audioService, eventBus);
        var libraryVm = new LibraryViewModel(libraryService, audioService, settingsMock.Object, playlistVm);
        foreach (Track track in tracks)
        {
            libraryVm.Tracks.Add(track);
        }

        if (albums != null)
        {
            foreach (Album album in albums)
            {
                libraryVm.Albums.Add(album);
            }
        }

        return (libraryVm, playlistVm, savedPlaylists);
    }

    /// <summary>
    /// 期間フィルタ切替に応じて KPI サマリ・ランキング・推移グラフ粒度および傾向インサイトが正しく再集計されることを検証します。
    /// </summary>
    [Fact]
    public void SelectedPeriodFilter_今週と全期間を切替時_KPIとグラフ粒度が連動更新されること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track t1 = CreateTrack("Song A", "Artist 1", "Album 1", @"C:\music\a.mp3", 180);
        Track t2 = CreateTrack("Song B", "Artist 2", "Album 2", @"C:\music\b.mp3", 240);

        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                TrackPlayRecord.FromTrack(t1, new DateTime(2026, 5, 12, 21, 0, 0)),
                TrackPlayRecord.FromTrack(t1, new DateTime(2026, 5, 13, 21, 30, 0)),
                TrackPlayRecord.FromTrack(t2, new DateTime(2025, 10, 5, 9, 0, 0)),
            ]);

        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [t1, t2]);
        using var _playlistDisposable = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: name => name,
            messageNotifier: (_, _, _) => { })
        {
            IsActiveView = true,
        };

        // Act
        int allTimePlays = sut.TotalPlayCount;
        bool allTimeMonthlyDefault = sut.IsMonthlyTrendSelected;
        sut.SelectPeriodFilterCommand.Execute(StatsPeriodFilter.ThisWeek);

        // Assert
        Assert.Equal(3, allTimePlays);
        Assert.True(allTimeMonthlyDefault);
        Assert.Equal(StatsPeriodFilter.ThisWeek, sut.SelectedPeriodFilter);
        Assert.Equal(2, sut.TotalPlayCount);
        Assert.True(sut.IsDailyTrendSelected);
        Assert.Single(sut.TopTracks);
        Assert.Equal("Song A", sut.TopTracks[0].Title);
        Assert.Contains("21:00 台", sut.HabitPeakInsight);
    }

    /// <summary>
    /// 曲クリック再生・TOP 10 一括再生・キュー追加・新規プレイリスト作成の各アクションが期待通り実行されることを検証します。
    /// </summary>
    [Fact]
    public void Actions_再生キュー追加およびプレイリスト化実行時_音声サービスとプレイリスト永続化が連携すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track t1 = CreateTrack("Top 1", "Artist 1", "Album 1", @"C:\music\top1.mp3");
        Track t2 = CreateTrack("Top 2", "Artist 2", "Album 2", @"C:\music\top2.mp3");

        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                TrackPlayRecord.FromTrack(t1, now.AddHours(-3)),
                TrackPlayRecord.FromTrack(t1, now.AddHours(-2)),
                TrackPlayRecord.FromTrack(t2, now.AddHours(-1)),
            ]);

        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, savedPlaylists) = CreateLibraryAndPlaylist(audioMock.Object, [t1, t2]);
        using var _playlistDisposable = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        IReadOnlyList<Track>? requestedPlaybackList = null;
        Track? requestedStartTrack = null;
        IReadOnlyList<Track>? requestedEnqueue = null;
        bool? requestedPlayNext = null;
        string? notifiedTitle = null;

        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: _ => "マイTOP10",
            messageNotifier: (_, title, _) => notifiedTitle = title)
        {
            IsActiveView = true,
        };

        sut.PlaybackRequested += (tracks, start, _, _) =>
        {
            requestedPlaybackList = tracks;
            requestedStartTrack = start;
        };
        sut.EnqueueRequested += (tracks, playNext) =>
        {
            requestedEnqueue = tracks;
            requestedPlayNext = playNext;
        };

        // Act
        sut.PlayTopTracksCommand.Execute(null);
        sut.PlayNextTrackCommand.Execute(sut.TopTracks[1]);
        UserPlaylist? created = sut.CreateTopTracksPlaylist();

        // Assert
        Assert.NotNull(requestedPlaybackList);
        Assert.Equal(2, requestedPlaybackList!.Count);
        Assert.Same(t1, requestedStartTrack);
        audioMock.Verify(a => a.PlayTrack(t1), Times.Once);

        Assert.NotNull(requestedEnqueue);
        Assert.Same(t2, requestedEnqueue![0]);
        Assert.True(requestedPlayNext);

        Assert.NotNull(created);
        Assert.Equal("マイTOP10", created!.Name);
        Assert.Single(savedPlaylists);
        Assert.Equal(2, created.TrackIds.Count);
        Assert.Equal("プレイリスト作成完了", notifiedTitle);
    }

    /// <summary>
    /// アーティストおよびアルバムランキング項目クリック時に各遷移イベントが正確な対象で発火することを検証します。
    /// </summary>
    [Fact]
    public void NavigationCommands_アーティストおよびアルバム項目実行時_該当遷移イベントが発火すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track t1 = CreateTrack("Track 1", "Aimer", "Midnight Sun", @"C:\music\ms1.flac");
        var album = new Album("Midnight Sun", "Aimer", 2014, new List<Track> { t1 });

        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [TrackPlayRecord.FromTrack(t1, now.AddHours(-1))]);

        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [t1], [album]);
        using var _playlistDisposable = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        string? navigatedArtist = null;
        Album? navigatedAlbum = null;

        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: _ => null,
            messageNotifier: (_, _, _) => { })
        {
            IsActiveView = true,
        };

        sut.ArtistNavigationRequested += name => navigatedArtist = name;
        sut.AlbumNavigationRequested += alb => navigatedAlbum = alb;

        // Act
        sut.NavigateToArtistCommand.Execute(sut.TopArtists[0]);
        sut.NavigateToAlbumCommand.Execute(sut.TopAlbums[0]);

        // Assert
        Assert.Equal("Aimer", navigatedArtist);
        Assert.Same(album, navigatedAlbum);
    }

    /// <summary>
    /// 非表示状態（IsActiveView = false）での統計更新は遅延され、表示復帰時に最新データへ再集計されることを検証します。
    /// </summary>
    [Fact]
    public void IsActiveView_非表示中の統計更新時_表示復帰まで再集計を遅延し復帰時に最新化すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track t1 = CreateTrack("Song 1", "Artist 1", "Album 1", @"C:\music\s1.mp3");
        var repo = new InMemoryListeningStatsRepository();
        var audioMock = new Mock<IAudioService>();
        var dispatcher = new QueuedDispatcherStub();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [t1]);
        using var _playlistDisposable = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            dispatcher,
            playlistVm,
            playlistNamePrompt: _ => null,
            messageNotifier: (_, _, _) => { });

        // Act
        sut.IsActiveView = false;
        listeningSvc.RecordPlaybackCompleted(t1);
        listeningSvc.RecordPlaybackCompleted(t1);
        int queuedCount = dispatcher.PendingCount;
        dispatcher.FlushAll();
        int countWhileInactive = sut.TotalPlayCount;

        sut.IsActiveView = true;

        // Assert
        Assert.Equal(1, queuedCount); // 2 回の更新が 1 回の遅延タスクへコアレッシングされる
        Assert.Equal(0, countWhileInactive);
        Assert.Equal(2, sut.TotalPlayCount);
        Assert.True(sut.HasData);
    }

    /// <summary>
    /// 再生データ 0 件時にエンプティ状態となり、TOP 10 再生・プレイリスト化コマンドが非活性であることを検証します。
    /// </summary>
    [Fact]
    public void EmptyState_再生データ0件時_エンプティ表示となりアクションコマンドが非活性であること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        var repo = new InMemoryListeningStatsRepository();
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, Array.Empty<Track>());
        using var _playlistDisposable = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        // Act
        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: _ => null,
            messageNotifier: (_, _, _) => { })
        {
            IsActiveView = true,
        };

        // Assert
        Assert.True(sut.IsEmpty);
        Assert.False(sut.HasData);
        Assert.False(sut.PlayTopTracksCommand.CanExecute(null));
        Assert.False(sut.CreateTopTracksPlaylistCommand.CanExecute(null));
        Assert.Equal("—", sut.TopArtistNameDisplay);
        Assert.Equal(24, sut.HabitBars.Count);
    }

    /// <summary>
    /// ライブラリに存在しない曲を含む TOP 10 をプレイリスト化・追加する際、架空 TrackId を永続化せずライブラリ実体曲のみを登録すること、および全件未解決時に案内通知して中断することを検証します。
    /// </summary>
    [Fact]
    public void CreateTopTracksPlaylist_未解決曲混在および全件未解決時_実ライブラリ曲のみ登録し全件未解決時は作成しないこと()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track existingTrack = CreateTrack("Existing", "Artist 1", "Album 1", @"C:\music\existing.mp3");
        Track removedTrack = CreateTrack("Removed", "Artist 2", "Album 2", @"C:\music\removed.mp3");

        var mixedData = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                TrackPlayRecord.FromTrack(existingTrack, now.AddHours(-2)),
                TrackPlayRecord.FromTrack(removedTrack, now.AddHours(-1)),
            ]);

        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, savedPlaylists) = CreateLibraryAndPlaylist(audioMock.Object, [existingTrack]);
        using var _playlistDisposable = playlistVm;
        var repo = new InMemoryListeningStatsRepository(mixedData);
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        var notifications = new List<(string Message, string Title, bool IsError)>();
        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: _ => "解決曲のみプレイリスト",
            messageNotifier: (m, t, e) => notifications.Add((m, t, e)))
        {
            IsActiveView = true,
        };

        // Act 1: 混在状態でのプレイリスト化と未解決曲の右クリック追加
        UserPlaylist? created = sut.CreateTopTracksPlaylist();
        LibraryStatsTrackItemViewModel removedItem = sut.TopTracks.Single(t => t.Stat.TrackId == removedTrack.Id);
        sut.AddTrackToPlaylistCommand.Execute(removedItem);

        // Act 2: ライブラリから全曲除外された状態でのプレイリスト化
        libraryVm.Tracks.Clear();
        UserPlaylist? failed = sut.CreateTopTracksPlaylist();

        // Assert
        Assert.NotNull(created);
        Assert.Single(created!.TrackIds);
        Assert.Equal(existingTrack.Id, created.TrackIds[0]);
        Assert.Single(savedPlaylists);
        Assert.Contains(notifications, n => n.Title == "プレイリスト作成完了" && n.Message.Contains("1 曲"));
        Assert.Contains(notifications, n => n.Title == "プレイリスト追加不可" && n.IsError);
        Assert.Null(failed);
        Assert.Contains(notifications, n => n.Title == "プレイリスト作成不可" && n.IsError);
    }

    /// <summary>
    /// 統計上のアルバムと同名・別アーティストのアルバムしかライブラリに存在しない場合、誤遷移せず案内通知することを検証します。
    /// </summary>
    [Fact]
    public void NavigateToAlbumCommand_同名別アーティストアルバムのみライブラリ存在時_誤遷移せず未検出案内すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track libraryTrack = CreateTrack("Hit A", "Artist A", "Greatest Hits", @"C:\music\a_hit.mp3");
        var libraryAlbum = new Album("Greatest Hits", "Artist A", 2020, new List<Track> { libraryTrack });
        Track deletedArtistBTrack = CreateTrack("Hit B", "Artist B", "Greatest Hits", @"C:\music\b_hit.mp3");

        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [TrackPlayRecord.FromTrack(deletedArtistBTrack, now.AddHours(-1))]);

        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [libraryTrack], [libraryAlbum]);
        using var _playlistDisposable = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        Album? navigated = null;
        string? notifyTitle = null;
        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: _ => null,
            messageNotifier: (_, title, _) => notifyTitle = title)
        {
            IsActiveView = true,
        };
        sut.AlbumNavigationRequested += alb => navigated = alb;

        // Act
        sut.NavigateToAlbumCommand.Execute(sut.TopAlbums[0]);

        // Assert
        Assert.Null(navigated);
        Assert.Equal("アルバム未検出", notifyTitle);
    }

    /// <summary>
    /// 単曲クリック再生・キュー末尾追加・31日および24時間軸ラベル間引き・Dispose後の更新イベント無害性を検証します。
    /// </summary>
    [Fact]
    public void PlaybackAndDispose_単曲再生とキュー追加とラベル間引きおよびDispose後通知時_期待通り動作すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track t1 = CreateTrack("Track 1", "Artist 1", "Album 1", @"C:\music\t1.mp3");
        Track t2 = CreateTrack("Track 2", "Artist 2", "Album 2", @"C:\music\t2.mp3");

        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                TrackPlayRecord.FromTrack(t1, new DateTime(2026, 5, 1, 21, 0, 0)),
                TrackPlayRecord.FromTrack(t2, new DateTime(2026, 5, 10, 9, 0, 0)),
            ]);

        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [t1, t2]);
        using var _playlistDisposable = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        bool? lastPlayNext = null;
        var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: _ => null,
            messageNotifier: (_, _, _) => { })
        {
            IsActiveView = true,
        };
        sut.EnqueueRequested += (_, playNext) => lastPlayNext = playNext;

        // Act
        sut.PlayTrackCommand.Execute(sut.TopTracks[1]);
        sut.EnqueueTrackCommand.Execute(sut.TopTracks[0]);
        sut.SelectPeriodFilterCommand.Execute(StatsPeriodFilter.ThisMonth);

        int monthDays = sut.TrendBars.Count;
        int visibleTrendLabels = sut.TrendBars.Count(b => !string.IsNullOrEmpty(b.Label));
        int visibleHourlyLabels = sut.HabitBars.Count(b => !string.IsNullOrEmpty(b.Label));
        bool allTooltipsPopulated = sut.TrendBars.All(b => !string.IsNullOrWhiteSpace(b.ToolTipText))
            && sut.HabitBars.All(b => !string.IsNullOrWhiteSpace(b.ToolTipText));

        sut.Dispose();
        listeningSvc.RecordPlaybackCompleted(t1);

        // Assert
        audioMock.Verify(a => a.PlayTrack(It.IsAny<Track>()), Times.Once);
        Assert.False(lastPlayNext);
        Assert.Equal(31, monthDays);
        Assert.True(visibleTrendLabels is >= 6 and <= 9);
        Assert.Equal(8, visibleHourlyLabels); // 0, 3, 6, 9, 12, 15, 18, 21
        Assert.True(allTooltipsPopulated);
        Assert.Equal(2, sut.TotalPlayCount); // Dispose 後の統計更新で変化しない
    }

    /// <summary>
    /// ListeningStatsApplicationService.ResetAllStats 実行時、非表示状態（IsActiveView = false）であっても
    /// StatsReset イベントにより即座に空状態へ同期され、Dispose 後は通知を無視することを検証します。
    /// </summary>
    [Fact]
    public void StatsResetイベント受信時_非表示中でも即座に空状態へ同期されDispose後は通知を無視すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track t1 = CreateTrack("Reset Song", "Artist 1", "Album 1", @"C:\music\reset.mp3", 180);

        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [TrackPlayRecord.FromTrack(t1, now.AddHours(-1))]);

        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [t1]);
        using var ownedLibrary = libraryVm;
        using var ownedPlaylist = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);
        var dispatcher = new QueuedDispatcherStub();

        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            dispatcher,
            playlistVm,
            playlistNamePrompt: name => name,
            messageNotifier: (_, _, _) => { })
        {
            IsActiveView = true,
        };
        Assert.Equal(1, sut.TotalPlayCount);
        Assert.True(sut.HasData);
        Assert.False(sut.IsEmpty);
        Assert.Single(sut.TopTracks);

        // 非表示状態へ切替後に全リセットを実行
        sut.IsActiveView = false;

        // Act
        bool succeeded = listeningSvc.ResetAllStats();
        dispatcher.FlushAll();

        // Assert: 非表示状態のままでも即座に空状態へ反映されていること
        Assert.True(succeeded);
        Assert.Equal(0, sut.TotalPlayCount);
        Assert.False(sut.HasData);
        Assert.True(sut.IsEmpty);
        Assert.Empty(sut.TopTracks);
        Assert.Empty(sut.TopArtists);
        Assert.Empty(sut.TopAlbums);

        // Dispose 後は StatsReset 通知が来てもディスパッチャに積まれないこと
        sut.Dispose();
        listeningSvc.ResetAllStats();
        Assert.Equal(0, dispatcher.PendingCount);
    }

    /// <summary>
    /// コンストラクタ実行時には同期集計を実行せず、初回表示遷移（IsActiveView = true）時に集計されることを検証します。
    /// </summary>
    [Fact]
    public void Constructor_コンストラクタ実行時_同期集計せず初回表示遷移時に統計が集計されること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track t1 = CreateTrack("Lazy Stat Track", "Artist 1", "Album 1", @"C:\music\lazy_stat.mp3");
        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [TrackPlayRecord.FromTrack(t1, now.AddMinutes(-10))]);
        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [t1]);
        using var _playlistDisposable = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        // Act 1: コンストラクタ直後（IsActiveView == false）は同期集計が走らないこと
        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm);
        int playCountAfterCtor = sut.TotalPlayCount;
        int topTracksAfterCtor = sut.TopTracks.Count;

        // Act 2: 初回表示遷移時に統計が集計されること
        sut.IsActiveView = true;

        // Assert
        Assert.Equal(0, playCountAfterCtor);
        Assert.Equal(0, topTracksAfterCtor);
        Assert.Equal(1, sut.TotalPlayCount);
        Assert.Single(sut.TopTracks);
    }

    /// <summary>
    /// 統計画面からプレイリスト作成完了時および未解決曲の追加失敗時に、MessageBox ではなく IToastService 経由で通知されることを検証します。
    /// </summary>
    [Fact]
    public void CreateTopTracksPlaylist_および未解決曲追加試行時_IToastService経由で成功および警告トーストが発行されること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track t1 = CreateTrack("Top Song 1", "Artist 1", "Album 1", @"C:\music\top1.mp3");
        Track missingTrack = CreateTrack("Missing Song", "Artist X", "Album X", @"C:\music\missing.mp3");
        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [TrackPlayRecord.FromTrack(t1, now.AddMinutes(-10))]);
        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [t1]);
        using var _playlistDisposable = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);
        using var toastService = new FakeToastService();

        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: _ => "統計プレイリスト",
            messageNotifier: null,
            toastService: toastService);
        sut.IsActiveView = true;

        // Act 1: TOP 10 からプレイリスト作成
        UserPlaylist? created = sut.CreateTopTracksPlaylist();

        // Act 2: ライブラリに存在しない曲のプレイリスト追加試行
        sut.AddTrackToPlaylistCommand.Execute(missingTrack);

        // Assert
        Assert.NotNull(created);
        Assert.Equal(2, toastService.Calls.Count);
        Assert.Equal(ToastType.Success, toastService.Calls[0].Type);
        Assert.Contains("統計プレイリスト", toastService.Calls[0].Message);
        Assert.Equal(ToastType.Warning, toastService.Calls[1].Type);
        Assert.Contains("見つからない", toastService.Calls[1].Message);
    }

    /// <summary>
    /// 既定プロンプト経路で CreateTopTracksPlaylist を実行した際、IDialogService.ShowInput が日本語タイトル・重複チェック付きで呼び出され、
    /// キャンセル時未作成・確定時作成が正しく動作することを検証します。
    /// </summary>
    [Fact]
    public void CreateTopTracksPlaylist_既定プロンプト経路実行時_IDialogServiceのShowInputと重複バリデーションが機能すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track t1 = CreateTrack("Top Song 1", "Artist 1", "Album 1", @"C:\music\top1.mp3");
        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [TrackPlayRecord.FromTrack(t1, now.AddMinutes(-10))]);
        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [t1]);
        using var _playlistDisposable = playlistVm;
        playlistVm.CreatePlaylistCommand.Execute("既存リスト");

        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);
        var dialogService = new FakeDialogService { InputResult = null };
        using var toastService = new FakeToastService();

        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            toastService: toastService,
            dialogService: dialogService);
        sut.IsActiveView = true;

        // Act 1: キャンセル時は作成されない
        UserPlaylist? cancelled = sut.CreateTopTracksPlaylist();

        // Act 2: 確定時は作成される
        dialogService.InputResult = "統計からの新規リスト";
        UserPlaylist? created = sut.CreateTopTracksPlaylist();

        // Assert
        Assert.Null(cancelled);
        Assert.NotNull(created);
        Assert.Equal("統計からの新規リスト", created!.Name);
        Assert.Equal(2, dialogService.InputCalls.Count);
        var call = dialogService.InputCalls[1];
        Assert.Equal("新規プレイリスト", call.Title);
        Assert.Equal("新規プレイリスト名を入力してください:", call.Message);
        Assert.Contains("よく聴く曲 TOP 1", call.DefaultText);
        Assert.NotNull(call.Validator);
        Assert.NotNull(call.Validator!("既存リスト"));
        Assert.NotNull(call.Validator!("   "));
        Assert.Null(call.Validator!("別名リスト"));
    }

    /// <summary>
    /// Presentation 層へ移管されたランキング比率・代表ファイルパス解決・推移／傾向グラフラベル・ピークインサイト文言が正しく生成されることを検証します。
    /// </summary>
    [Fact]
    public void PresentationFormatting_ランキング比率と代表パスとグラフラベルおよびインサイト文言が正しく生成されること()
    {
        // Arrange（2026/05/16 は土曜日）
        var now = new DateTime(2026, 5, 16, 23, 0, 0);
        Track t1 = CreateTrack("Song 1", "Artist A", "Album A", @"C:\music\a1.flac", 180);
        Track t2 = CreateTrack("Song 2", "Artist B", "Album B", @"C:\music\b1.flac", 240);

        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                // 土曜 21時台に 2 回
                TrackPlayRecord.FromTrack(t1, new DateTime(2026, 5, 16, 21, 5, 0)),
                TrackPlayRecord.FromTrack(t1, new DateTime(2026, 5, 16, 21, 30, 0)),
                // 水曜 9時台に 1 回
                TrackPlayRecord.FromTrack(t2, new DateTime(2026, 5, 13, 9, 10, 0)),
            ]);

        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [t1, t2]);
        using var ownedLibrary = libraryVm;
        using var ownedPlaylist = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: _ => null,
            messageNotifier: (_, _, _) => { })
        {
            IsActiveView = true,
        };

        // Act 1: 全期間（既定は月別推移・時間帯別傾向）
        double topTrack1Ratio = sut.TopTracks[0].RatioPercent;
        double topTrack2Ratio = sut.TopTracks[1].RatioPercent;
        double topArtist1Ratio = sut.TopArtists[0].RatioPercent;
        double topArtist2Ratio = sut.TopArtists[1].RatioPercent;
        string? artist1RepPath = sut.TopArtists[0].RepresentativeFilePath;
        string? album1RepPath = sut.TopAlbums[0].RepresentativeFilePath;
        string hourlyInsight = sut.HabitPeakInsight;
        LibraryStatsChartBarViewModel peakHourBar = sut.HabitBars[21];
        LibraryStatsChartBarViewModel mayTrendBar = sut.TrendBars.Single(b => b.Label == "5月");

        // Act 2: 曜日別傾向へ切替・今週（日別推移）へ切替
        sut.SelectDayOfWeekHabitCommand.Execute(null);
        string dowInsight = sut.HabitPeakInsight;
        LibraryStatsChartBarViewModel saturdayBar = sut.HabitBars[5];

        sut.SelectPeriodFilterCommand.Execute(StatsPeriodFilter.ThisWeek);
        LibraryStatsChartBarViewModel saturdayTrendBar = sut.TrendBars.Single(b => b.Label == "05/16");

        // Assert（t1: 180秒×2回=360秒、t2: 240秒×1回=240秒 → 累計再生時間比率 240/360 = 66.67%）
        Assert.Equal(100.0, topTrack1Ratio, precision: 2);
        Assert.Equal(200.0 / 3.0, topTrack2Ratio, precision: 2);
        Assert.Equal(100.0, topArtist1Ratio, precision: 2);
        Assert.Equal(200.0 / 3.0, topArtist2Ratio, precision: 2);
        Assert.Equal(@"C:\music\a1.flac", artist1RepPath);
        Assert.Equal(@"C:\music\a1.flac", album1RepPath);

        Assert.Equal("21:00 台が最もよく聴かれています（2 回）", hourlyInsight);
        Assert.Equal("21", peakHourBar.Label);
        Assert.Contains("21:00〜21:59", peakHourBar.ToolTipText);
        Assert.Equal(LibraryStatsChartBarViewModel.MaxBarHeight, peakHourBar.BarHeight);

        Assert.Contains("2026年5月", mayTrendBar.ToolTipText);
        Assert.Equal(LibraryStatsChartBarViewModel.MaxBarHeight, mayTrendBar.BarHeight);

        Assert.Equal("土曜日が最もよく聴かれています（2 回）", dowInsight);
        Assert.Equal("土", saturdayBar.Label);
        Assert.Contains("土曜日", saturdayBar.ToolTipText);
        Assert.Equal(LibraryStatsChartBarViewModel.MaxBarHeight, saturdayBar.BarHeight);

        Assert.Contains("2026/05/16", saturdayTrendBar.ToolTipText);
        Assert.Equal(LibraryStatsChartBarViewModel.MaxBarHeight, saturdayTrendBar.BarHeight);
    }

    /// <summary>
    /// コンピレーション作品（Various Artists）および共通 AlbumArtist 作品の集計結果が 1 アルバムとして集約され、
    /// アルバム詳細遷移コマンドでライブラリ内の該当 Album へ正しく遷移できることを検証します。
    /// </summary>
    [Fact]
    public void NavigateToAlbumCommand_コンピレーションおよび共通AlbumArtist作品時_1作品に集約され該当アルバムへ遷移すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        var ostTrack1 = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\music\ost\01.flac"),
            title: "Main Theme",
            artist: "Composer A",
            album: "Epic OST",
            duration: TimeSpan.FromMinutes(3),
            trackNumber: 1);
        var ostTrack2 = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\music\ost\02.flac"),
            title: "Ending Theme",
            artist: "Composer B",
            album: "Epic OST",
            duration: TimeSpan.FromMinutes(4),
            trackNumber: 2);
        var labelTrack1 = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\music\label\01.flac"),
            title: "Jazz 1",
            artist: "Player X",
            album: "Blue Note Classics",
            duration: TimeSpan.FromMinutes(5),
            trackNumber: 1,
            albumArtist: "Blue Note");
        var labelTrack2 = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\music\label\02.flac"),
            title: "Jazz 2",
            artist: "Player Y",
            album: "Blue Note Classics",
            duration: TimeSpan.FromMinutes(5),
            trackNumber: 2,
            albumArtist: "Blue Note");

        var allTracks = new List<Track> { ostTrack1, ostTrack2, labelTrack1, labelTrack2 };
        AlbumGroupingResolver.ResolveAndApply(allTracks);
        var ostAlbum = new Album("Epic OST", AlbumGroupingResolver.VariousArtistsName, 2024, new List<Track> { ostTrack1, ostTrack2 }, id: ostTrack1.AlbumId);
        var labelAlbum = new Album("Blue Note Classics", "Blue Note", 2023, new List<Track> { labelTrack1, labelTrack2 }, id: labelTrack1.AlbumId);

        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                TrackPlayRecord.FromTrack(ostTrack1, now.AddHours(-4)),
                TrackPlayRecord.FromTrack(ostTrack2, now.AddHours(-3)),
                TrackPlayRecord.FromTrack(ostTrack2, now.AddHours(-2)),
                TrackPlayRecord.FromTrack(labelTrack1, now.AddHours(-1)),
                TrackPlayRecord.FromTrack(labelTrack2, now.AddMinutes(-30)),
            ]);

        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, allTracks, [ostAlbum, labelAlbum]);
        using var ownedLibrary = libraryVm;
        using var ownedPlaylist = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        var navigatedAlbums = new List<Album>();
        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: _ => null,
            messageNotifier: (_, _, _) => { })
        {
            IsActiveView = true,
        };
        sut.AlbumNavigationRequested += alb => navigatedAlbums.Add(alb);

        // Act
        sut.NavigateToAlbumCommand.Execute(sut.TopAlbums[0]);
        sut.NavigateToAlbumCommand.Execute(sut.TopAlbums[1]);

        // Assert
        Assert.Equal(2, sut.TopAlbums.Count);
        Assert.Equal("Epic OST", sut.TopAlbums[0].AlbumTitle);
        Assert.Equal(AlbumGroupingResolver.VariousArtistsName, sut.TopAlbums[0].ArtistName);
        Assert.Equal(3, sut.TopAlbums[0].PlayCount);
        Assert.Equal("Blue Note Classics", sut.TopAlbums[1].AlbumTitle);
        Assert.Equal("Blue Note", sut.TopAlbums[1].ArtistName);
        Assert.Equal(2, sut.TopAlbums[1].PlayCount);
        Assert.Equal("4 アーティスト / 2 アルバム", sut.UniqueLibraryBreakdownDisplay);

        Assert.Equal(2, navigatedAlbums.Count);
        Assert.Same(ostAlbum, navigatedAlbums[0]);
        Assert.Same(labelAlbum, navigatedAlbums[1]);
    }

    /// <summary>
    /// 今週フィルタ選択時は月別推移が利用不可・コマンド非活性・日別固定となり、
    /// 今月・今年・全期間へ戻した際に再び月別推移へ切り替え可能となることを検証します（CN-STAT-INV-007）。
    /// </summary>
    [Fact]
    public void SelectedPeriodFilter_今週選択時_月別推移が抑止され別期間へ戻すと再び切替可能になること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track t1 = CreateTrack("Weekly Song", "Artist W", "Album W", @"C:\music\w1.mp3", 180);
        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                TrackPlayRecord.FromTrack(t1, new DateTime(2026, 5, 12, 20, 0, 0)),
                TrackPlayRecord.FromTrack(t1, new DateTime(2026, 5, 13, 17, 0, 0)),
            ]);

        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [t1]);
        using var ownedLibrary = libraryVm;
        using var ownedPlaylist = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: _ => null,
            messageNotifier: (_, _, _) => { })
        {
            IsActiveView = true,
        };

        int canExecuteChangedCount = 0;
        sut.SelectMonthlyTrendCommand.CanExecuteChanged += (_, _) => canExecuteChangedCount++;

        // Act & Assert 1: 初期状態（全期間）では月別推移が利用可能
        Assert.True(sut.IsMonthlyTrendAvailable);
        Assert.True(sut.SelectMonthlyTrendCommand.CanExecute(null));
        Assert.True(sut.IsMonthlyTrendSelected);

        // Act 2: 今週へ切り替え、直接セッターおよびコマンドで月別選択を試みる
        sut.SelectPeriodFilterCommand.Execute(StatsPeriodFilter.ThisWeek);
        bool canExecuteInThisWeek = sut.SelectMonthlyTrendCommand.CanExecute(null);
        sut.IsMonthlyTrendSelected = true;
        sut.SelectMonthlyTrendCommand.Execute(null);

        // Assert 2: 今週では月別推移が利用不可かつ日別推移へ固定される
        Assert.False(sut.IsMonthlyTrendAvailable);
        Assert.False(canExecuteInThisWeek);
        Assert.False(sut.IsMonthlyTrendSelected);
        Assert.True(sut.IsDailyTrendSelected);
        Assert.Equal("日別の再生推移", sut.TrendChartTitle);
        Assert.Equal(7, sut.TrendBars.Count);
        Assert.True(canExecuteChangedCount >= 1);

        // Act 3: 今月へ戻して月別推移へ切り替える
        sut.SelectPeriodFilterCommand.Execute(StatsPeriodFilter.ThisMonth);
        bool availableInThisMonth = sut.IsMonthlyTrendAvailable;
        bool canExecuteInThisMonth = sut.SelectMonthlyTrendCommand.CanExecute(null);
        sut.SelectMonthlyTrendCommand.Execute(null);
        bool monthlySelectedInThisMonth = sut.IsMonthlyTrendSelected;
        int monthlyBarsInThisMonth = sut.TrendBars.Count;

        // Act 4: 今年・全期間でも月別推移が利用可能
        sut.SelectPeriodFilterCommand.Execute(StatsPeriodFilter.ThisYear);
        bool availableInThisYear = sut.IsMonthlyTrendAvailable;
        bool monthlySelectedInThisYear = sut.IsMonthlyTrendSelected;

        sut.SelectPeriodFilterCommand.Execute(StatsPeriodFilter.AllTime);
        bool availableInAllTime = sut.IsMonthlyTrendAvailable;
        bool monthlySelectedInAllTime = sut.IsMonthlyTrendSelected;

        // Assert 3 & 4
        Assert.True(availableInThisMonth);
        Assert.True(canExecuteInThisMonth);
        Assert.True(monthlySelectedInThisMonth);
        Assert.Equal(1, monthlyBarsInThisMonth);
        Assert.True(availableInThisYear);
        Assert.True(monthlySelectedInThisYear);
        Assert.True(availableInAllTime);
        Assert.True(monthlySelectedInAllTime);
    }

    /// <summary>
    /// 0 再生・経過日数 1 日・複数日（今週）の各ケースで日平均再生時間表示文字列（DailyAverageListeningDurationDisplay）が
    /// 正確にフォーマットされ、プロパティ変更通知が発行されることを検証します（CN-STAT-004）。
    /// </summary>
    [Fact]
    public void DailyAverageListeningDurationDisplay_0再生と経過日数1日と複数日指定時_日平均再生時間が適切にフォーマットされること()
    {
        // Arrange（基準日: 2026/05/13 水曜 → 今週経過日数は 5/11〜5/13 の 3 日間）
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track track = CreateTrack("Daily Avg Song", "Avg Artist", "Avg Album", @"C:\music\daily_avg.flac", 360); // 6 分

        var repo = new InMemoryListeningStatsRepository();
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [track]);
        using var _playlistDisposable = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: _ => null,
            messageNotifier: (_, _, _) => { })
        {
            IsActiveView = true,
        };

        var notifiedProperties = new List<string>();
        sut.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != null)
            {
                notifiedProperties.Add(e.PropertyName);
            }
        };

        // Assert 1: 0 再生時は "日平均 0分"
        Assert.Equal("日平均 0分", sut.DailyAverageListeningDurationDisplay);

        // Act 2: 当日に 1 回（6 分）再生 → 全期間では経過 1 日なので日平均 6 分 0 秒
        listeningSvc.RecordPlaybackCompleted(track);
        string allTimeDisplay = sut.DailyAverageListeningDurationDisplay;

        // Act 3: 今週へ切替 → 5/11〜5/13 の 3 日間で累計 6 分 → 日平均 2 分 0 秒
        sut.SelectPeriodFilterCommand.Execute(StatsPeriodFilter.ThisWeek);
        string thisWeekDisplay = sut.DailyAverageListeningDurationDisplay;

        // Assert 2 & 3
        Assert.Equal("日平均 6分 0秒", allTimeDisplay);
        Assert.Equal("日平均 2分 0秒", thisWeekDisplay);
        Assert.Contains(nameof(LibraryStatsViewModel.DailyAverageListeningDurationDisplay), notifiedProperties);
    }

    /// <summary>
    /// 再生回数は少ないが累計再生時間が長い項目が 1 位となり、曲・アーティスト・アルバム各ランキングの
    /// ゲージ比率（RatioPercent）が第 1 キーの累計再生時間基準で 1 位 100%・下位単調減少となることを検証します（CN-STAT-005）。
    /// </summary>
    [Fact]
    public void TopRankings_再生回数より累計再生時間が長い項目存在時_累計再生時間降順と1位対比比率ゲージが整合すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track longTrack = CreateTrack("Long Track", "Artist Long", "Album Long", @"C:\music\long.flac", seconds: 600); // 10 分
        Track shortTrack = CreateTrack("Short Track", "Artist Short", "Album Short", @"C:\music\short.flac", seconds: 60); // 1 分

        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                // Short Track: 1分×3回 = 3分
                TrackPlayRecord.FromTrack(shortTrack, now.AddHours(-4)),
                TrackPlayRecord.FromTrack(shortTrack, now.AddHours(-3)),
                TrackPlayRecord.FromTrack(shortTrack, now.AddHours(-2)),
                // Long Track: 10分×1回 = 10分
                TrackPlayRecord.FromTrack(longTrack, now.AddHours(-1)),
            ]);

        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [longTrack, shortTrack]);
        using var _playlistDisposable = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: _ => null,
            messageNotifier: (_, _, _) => { })
        {
            IsActiveView = true,
        };

        // Assert: 曲ランキング
        Assert.Equal(2, sut.TopTracks.Count);
        Assert.Equal("Long Track", sut.TopTracks[0].Title);
        Assert.Equal(100.0, sut.TopTracks[0].RatioPercent, precision: 2);
        Assert.Equal("Short Track", sut.TopTracks[1].Title);
        Assert.Equal(30.0, sut.TopTracks[1].RatioPercent, precision: 2);

        // Assert: アーティストランキング
        Assert.Equal(2, sut.TopArtists.Count);
        Assert.Equal("Artist Long", sut.TopArtists[0].ArtistName);
        Assert.Equal(100.0, sut.TopArtists[0].RatioPercent, precision: 2);
        Assert.Equal("Artist Short", sut.TopArtists[1].ArtistName);
        Assert.Equal(30.0, sut.TopArtists[1].RatioPercent, precision: 2);

        // Assert: アルバムランキング
        Assert.Equal(2, sut.TopAlbums.Count);
        Assert.Equal("Album Long", sut.TopAlbums[0].AlbumTitle);
        Assert.Equal(100.0, sut.TopAlbums[0].RatioPercent, precision: 2);
        Assert.Equal("Album Short", sut.TopAlbums[1].AlbumTitle);
        Assert.Equal(30.0, sut.TopAlbums[1].RatioPercent, precision: 2);
    }

    /// <summary>
    /// <see cref="LibraryStatsTrackItemViewModel.TotalListeningTimeDisplay"/> が
    /// 0 秒・秒のみ・分秒・時間分・1,000 時間超の各境界値で期待通りに整形されることを検証します（CN-STAT-005）。
    /// </summary>
    [Theory]
    [InlineData(0, "0分")]
    [InlineData(13, "13秒")]
    [InlineData(56, "56秒")]
    [InlineData(75, "1分 15秒")]
    [InlineData(4980, "1時間 23分")]
    [InlineData(4442700, "1,234時間 5分")]
    public void LibraryStatsTrackItemViewModel_累計再生時間境界値指定時_TotalListeningTimeDisplayが期待通りに整形されること(
        int totalSeconds,
        string expectedDisplay)
    {
        // Arrange
        var stat = new RankedTrackStat(
            rank: 1,
            trackId: TrackId.New(),
            filePath: AudioPath.Create(@"C:\music\duration_sample.flac"),
            title: "Duration Sample",
            artist: "Sample Artist",
            album: "Sample Album",
            playCount: 1,
            totalListeningDuration: TimeSpan.FromSeconds(totalSeconds),
            lastPlayedAt: new DateTime(2026, 5, 13, 18, 0, 0));

        // Act
        var sut = new LibraryStatsTrackItemViewModel(stat, ratioPercent: 100.0);

        // Assert
        Assert.Equal(expectedDisplay, sut.TotalListeningTimeDisplay);
    }

    /// <summary>
    /// 再生回数が少なくても累計再生時間が長い楽曲が上位となり、
    /// <see cref="LibraryStatsTrackItemViewModel.TotalListeningTimeDisplay"/> と比率ゲージが順位と単調一致することを検証します（#1148 / CN-STAT-005）。
    /// </summary>
    [Fact]
    public void TopTracks_再生回数と累計再生時間の順が逆転する場合_累計再生時間表示とゲージ比率が順位と単調一致すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track longTrack = CreateTrack("Long Sine 660Hz 8s", "Artist A", "Album A", @"C:\music\long8.wav", seconds: 8);
        Track shortTrack = CreateTrack("Short Song 1s", "Artist B", "Album B", @"C:\music\short1.wav", seconds: 1);

        var records = new List<TrackPlayRecord>();
        for (int i = 0; i < 7; i++)
        {
            records.Add(TrackPlayRecord.FromTrack(longTrack, now.AddMinutes(-20 - i)));
        }

        for (int i = 0; i < 13; i++)
        {
            records.Add(TrackPlayRecord.FromTrack(shortTrack, now.AddMinutes(-1 - i)));
        }

        var data = new ListeningStatsSnapshot(Array.Empty<TrackListeningStat>(), records);
        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [longTrack, shortTrack]);
        using var _playlistDisposable = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: _ => null,
            messageNotifier: (_, _, _) => { })
        {
            IsActiveView = true,
        };

        // Assert
        Assert.Equal(2, sut.TopTracks.Count);
        Assert.Equal(1, sut.TopTracks[0].Rank);
        Assert.Equal("Long Sine 660Hz 8s", sut.TopTracks[0].Title);
        Assert.Equal(7, sut.TopTracks[0].PlayCount);
        Assert.Equal("56秒", sut.TopTracks[0].TotalListeningTimeDisplay);
        Assert.Equal(100.0, sut.TopTracks[0].RatioPercent, precision: 2);

        Assert.Equal(2, sut.TopTracks[1].Rank);
        Assert.Equal("Short Song 1s", sut.TopTracks[1].Title);
        Assert.Equal(13, sut.TopTracks[1].PlayCount);
        Assert.Equal("13秒", sut.TopTracks[1].TotalListeningTimeDisplay);
        Assert.Equal(13.0 * 100.0 / 56.0, sut.TopTracks[1].RatioPercent, precision: 2);
    }

    /// <summary>
    /// <see cref="LibraryStatsArtistItemViewModel"/> のメイン表示（<see cref="LibraryStatsArtistItemViewModel.TotalListeningTimeDisplay"/>）と
    /// サブテキスト（<see cref="LibraryStatsArtistItemViewModel.SubInfoDisplay"/>）が期待通りに整形されることを検証します（#1248 / CN-STAT-005）。
    /// </summary>
    [Theory]
    [InlineData(0, 1, 1, "0分", "1 曲・1 回再生")]
    [InlineData(27, 2, 37, "27秒", "2 曲・37 回再生")]
    [InlineData(382, 3, 34, "6分 22秒", "3 曲・34 回再生")]
    [InlineData(4980, 12, 1234, "1時間 23分", "12 曲・1,234 回再生")]
    public void LibraryStatsArtistItemViewModel_統計値指定時_時間メイン表示と曲数再生回数サブ表示が期待通りに整形されること(
        int totalSeconds,
        int uniqueTrackCount,
        int playCount,
        string expectedTimeDisplay,
        string expectedSubInfoDisplay)
    {
        // Arrange
        var stat = new RankedArtistStat(
            rank: 1,
            artistName: "System Test Artist",
            playCount: playCount,
            totalListeningDuration: TimeSpan.FromSeconds(totalSeconds),
            uniqueTrackCount: uniqueTrackCount,
            representativeTrackId: TrackId.New());

        // Act
        var sut = new LibraryStatsArtistItemViewModel(stat, ratioPercent: 100.0);

        // Assert
        Assert.Equal(expectedTimeDisplay, sut.TotalListeningTimeDisplay);
        Assert.Equal(expectedSubInfoDisplay, sut.SubInfoDisplay);
    }

    /// <summary>
    /// <see cref="LibraryStatsAlbumItemViewModel"/> のメイン表示（<see cref="LibraryStatsAlbumItemViewModel.TotalListeningTimeDisplay"/>）と
    /// サブテキスト（<see cref="LibraryStatsAlbumItemViewModel.SubInfoDisplay"/>）が期待通りに整形されることを検証します（#1248 / CN-STAT-005）。
    /// </summary>
    [Theory]
    [InlineData("Artist A", 0, 1, 1, "0分", "Artist A・1 曲・1 回再生")]
    [InlineData("Artist B", 382, 4, 34, "6分 22秒", "Artist B・4 曲・34 回再生")]
    [InlineData("Various Artists", 4980, 12, 1234, "1時間 23分", "Various Artists・12 曲・1,234 回再生")]
    public void LibraryStatsAlbumItemViewModel_統計値指定時_時間メイン表示とアーティスト曲数再生回数サブ表示が期待通りに整形されること(
        string artistName,
        int totalSeconds,
        int uniqueTrackCount,
        int playCount,
        string expectedTimeDisplay,
        string expectedSubInfoDisplay)
    {
        // Arrange
        var stat = new RankedAlbumStat(
            rank: 1,
            albumTitle: "Sample Album",
            artistName: artistName,
            playCount: playCount,
            totalListeningDuration: TimeSpan.FromSeconds(totalSeconds),
            uniqueTrackCount: uniqueTrackCount,
            representativeTrackId: TrackId.New());

        // Act
        var sut = new LibraryStatsAlbumItemViewModel(stat, ratioPercent: 100.0);

        // Assert
        Assert.Equal(expectedTimeDisplay, sut.TotalListeningTimeDisplay);
        Assert.Equal(expectedSubInfoDisplay, sut.SubInfoDisplay);
    }

    /// <summary>
    /// アーティスト・アルバム TOP 10 で再生回数順と累計再生時間順が逆転する場合、
    /// 順位・ゲージ比率・右端累計再生時間表示が単調一致し、曲数と再生回数がサブテキストで確認できることを検証します（#1248 / CN-STAT-005）。
    /// </summary>
    [Fact]
    public void TopArtistsAndAlbums_再生回数と累計再生時間の順が逆転する場合_累計再生時間表示とゲージ比率が順位と単調一致すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        Track longTrackA = CreateTrack("Long Song A", "System Test Artist", "Long Album", @"C:\music\long_a.wav", seconds: 191);
        Track shortTrackB = CreateTrack("Short Song B", "テスト演奏者", "Short Album", @"C:\music\short_b.wav", seconds: 9);

        var records = new List<TrackPlayRecord>();
        // System Test Artist / Long Album: 191秒 × 2回 = 382秒 (6分 22秒)
        for (int i = 0; i < 2; i++)
        {
            records.Add(TrackPlayRecord.FromTrack(longTrackA, now.AddMinutes(-20 - i)));
        }

        // テスト演奏者 / Short Album: 9秒 × 3回 = 27秒（再生回数は多いが累計時間は短い）
        for (int i = 0; i < 3; i++)
        {
            records.Add(TrackPlayRecord.FromTrack(shortTrackB, now.AddMinutes(-1 - i)));
        }

        var data = new ListeningStatsSnapshot(Array.Empty<TrackListeningStat>(), records);
        var repo = new InMemoryListeningStatsRepository(data);
        var audioMock = new Mock<IAudioService>();
        var (libraryVm, playlistVm, _) = CreateLibraryAndPlaylist(audioMock.Object, [longTrackA, shortTrackB]);
        using var _playlistDisposable = playlistVm;
        using var listeningSvc = new ListeningStatsApplicationService(repo, audioMock.Object, () => now);
        var libraryStatsSvc = new LibraryStatsApplicationService(repo, () => now);

        using var sut = new LibraryStatsViewModel(
            libraryStatsSvc,
            listeningSvc,
            libraryVm,
            audioMock.Object,
            new ImmediateDispatcherStub(),
            playlistVm,
            playlistNamePrompt: _ => null,
            messageNotifier: (_, _, _) => { })
        {
            IsActiveView = true,
        };

        // Assert: アーティスト TOP 10
        Assert.Equal(2, sut.TopArtists.Count);
        Assert.Equal(1, sut.TopArtists[0].Rank);
        Assert.Equal("System Test Artist", sut.TopArtists[0].ArtistName);
        Assert.Equal("6分 22秒", sut.TopArtists[0].TotalListeningTimeDisplay);
        Assert.Equal("1 曲・2 回再生", sut.TopArtists[0].SubInfoDisplay);
        Assert.Equal(100.0, sut.TopArtists[0].RatioPercent, precision: 2);

        Assert.Equal(2, sut.TopArtists[1].Rank);
        Assert.Equal("テスト演奏者", sut.TopArtists[1].ArtistName);
        Assert.Equal("27秒", sut.TopArtists[1].TotalListeningTimeDisplay);
        Assert.Equal("1 曲・3 回再生", sut.TopArtists[1].SubInfoDisplay);
        Assert.Equal(27.0 * 100.0 / 382.0, sut.TopArtists[1].RatioPercent, precision: 2);

        // Assert: アルバム TOP 10
        Assert.Equal(2, sut.TopAlbums.Count);
        Assert.Equal(1, sut.TopAlbums[0].Rank);
        Assert.Equal("Long Album", sut.TopAlbums[0].AlbumTitle);
        Assert.Equal("6分 22秒", sut.TopAlbums[0].TotalListeningTimeDisplay);
        Assert.Equal("System Test Artist・1 曲・2 回再生", sut.TopAlbums[0].SubInfoDisplay);
        Assert.Equal(100.0, sut.TopAlbums[0].RatioPercent, precision: 2);

        Assert.Equal(2, sut.TopAlbums[1].Rank);
        Assert.Equal("Short Album", sut.TopAlbums[1].AlbumTitle);
        Assert.Equal("27秒", sut.TopAlbums[1].TotalListeningTimeDisplay);
        Assert.Equal("テスト演奏者・1 曲・3 回再生", sut.TopAlbums[1].SubInfoDisplay);
        Assert.Equal(27.0 * 100.0 / 382.0, sut.TopAlbums[1].RatioPercent, precision: 2);
    }
}
