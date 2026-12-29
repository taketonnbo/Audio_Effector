using System;
using System.Collections.Generic;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using Moq;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// <see cref="ListeningStatsApplicationService"/> の再生完了カウント記録・日時毎再生履歴永続化・TOP N 集計・購読解除を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class ListeningStatsApplicationServiceTests
{
    private sealed class InMemoryListeningStatsRepository : IListeningStatsRepository
    {
        private readonly List<TrackListeningStat> _trackStats = new();
        private readonly List<TrackPlayRecord> _playRecords = new();

        public void SeedRecentOnly(TrackId trackId, DateTime playedAt)
        {
            TrackListeningStat? existing = _trackStats.FirstOrDefault(s => s.TrackId == trackId);
            if (existing == null)
            {
                _trackStats.Add(new TrackListeningStat(trackId, recentPlayedAt: playedAt));
            }
            else
            {
                existing.RecordRecentPlayed(playedAt);
            }
        }

        public ListeningStatsSnapshot CurrentSnapshot => new(_trackStats.Select(CopyStat), _playRecords);

        public Task<TrackListeningStat?> GetTrackStatAsync(TrackId trackId, CancellationToken cancellationToken = default)
        {
            TrackListeningStat? stat = _trackStats.FirstOrDefault(s => s.TrackId == trackId);
            return Task.FromResult(stat != null ? CopyStat(stat) : null);
        }

        public Task<IReadOnlyList<TrackListeningStat>> GetAllTrackStatsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<TrackListeningStat>>(_trackStats.Select(CopyStat).ToList());

        public Task<IReadOnlyList<TrackPlayRecord>> GetPlayRecordsAsync(
            StatsDateRange? range = null,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<TrackPlayRecord> result = range == null || range.IsUnbounded
                ? _playRecords.ToList()
                : _playRecords.Where(r => range.Contains(r.PlayedAt)).ToList();
            return Task.FromResult(result);
        }

        public Task<TrackListeningStat> RecordPlaybackAsync(
            TrackId trackId,
            DateTime playedAt,
            TimeSpan playedDuration,
            CancellationToken cancellationToken = default)
        {
            TimeSpan effectiveDuration = playedDuration > TimeSpan.Zero ? playedDuration : TimeSpan.Zero;
            TrackListeningStat? existing = _trackStats.FirstOrDefault(s => s.TrackId == trackId);
            if (existing == null)
            {
                existing = new TrackListeningStat(trackId);
                _trackStats.Add(existing);
            }

            existing.RecordPlaybackCompleted(playedAt, effectiveDuration);
            _playRecords.Add(new TrackPlayRecord(playedAt, trackId, effectiveDuration));
            return Task.FromResult(CopyStat(existing));
        }

        public Task ClearAllAsync(CancellationToken cancellationToken = default)
        {
            _trackStats.Clear();
            _playRecords.Clear();
            return Task.CompletedTask;
        }

        private static TrackListeningStat CopyStat(TrackListeningStat stat) =>
            new(stat.TrackId, stat.PlayCount, stat.TotalListeningDuration, stat.LastPlayedAt, stat.RecentPlayedAt);
    }

    private static Track CreateTrack(
        string title,
        int durationSeconds = 200,
        string artist = "Artist A",
        string album = "Album A",
        string? filePath = null)
    {
        return new Track
        {
            FilePath = filePath ?? $@"C:\Music\{album}\{artist}\{title}.flac",
            Title = title,
            Artist = artist,
            Album = album,
            Duration = TimeSpan.FromSeconds(durationSeconds),
        };
    }

    /// <summary>
    /// IAudioService.TrackPlaybackEnded 発火時に累計再生回数・累計再生時間・LastPlayedAt および日時毎再生イベントが記録・永続化されることを検証します。
    /// </summary>
    [Fact]
    public void TrackPlaybackEnded_再生完了イベント発火時_累計統計と日時毎再生履歴が記録され通知されること()
    {
        // Arrange
        var repository = new InMemoryListeningStatsRepository();
        var audioMock = new Mock<IAudioService>();
        var timestamps = new Queue<DateTime>([
            new DateTime(2026, 11, 29, 10, 0, 0),
            new DateTime(2026, 11, 29, 10, 10, 0),
        ]);
        using var sut = new ListeningStatsApplicationService(repository, audioMock.Object, () => timestamps.Dequeue());
        var track = CreateTrack("Hero Song", 180);
        int updatedNotifications = 0;
        sut.StatsUpdated += _ => updatedNotifications++;

        // Act
        audioMock.Raise(a => a.TrackPlaybackEnded += null, track);
        audioMock.Raise(a => a.TrackPlaybackEnded += null, track);

        // Assert
        TrackListeningStat? stat = sut.GetTrackStat(track.Id);
        Assert.NotNull(stat);
        Assert.Equal(2, stat!.PlayCount);
        Assert.Equal(TimeSpan.FromSeconds(360), stat.TotalListeningDuration);
        Assert.Equal(new DateTime(2026, 11, 29, 10, 10, 0), stat.LastPlayedAt);
        Assert.Equal(2, updatedNotifications);

        ListeningStatsSnapshot snapshot = sut.GetAllStatsSnapshot();
        Assert.Equal(2, snapshot.PlayRecords.Count);
        Assert.Equal(new DateTime(2026, 11, 29, 10, 0, 0), snapshot.PlayRecords[0].PlayedAt);
        Assert.Equal(new DateTime(2026, 11, 29, 10, 10, 0), snapshot.PlayRecords[1].PlayedAt);
    }

    /// <summary>
    /// GetTopPlayedTracks が再生回数降順・同率時は累計再生時間降順で指定件数 TOP N を返し、再生回数 0 曲を含めないことを検証します。
    /// </summary>
    [Fact]
    public void GetTopPlayedTracks_複数曲記録済みの場合_再生回数降順で上位N件が安定ソートされること()
    {
        // Arrange
        var repository = new InMemoryListeningStatsRepository();
        var audioMock = new Mock<IAudioService>();
        var now = new DateTime(2026, 11, 29, 12, 0, 0);
        using var sut = new ListeningStatsApplicationService(repository, audioMock.Object, () => now);

        var trackA = CreateTrack("Alpha", 180);
        var trackB = CreateTrack("Beta", 240);
        var trackC = CreateTrack("Gamma", 300);
        var zeroPlayTrack = CreateTrack("Zero", 200);

        repository.SeedRecentOnly(zeroPlayTrack.Id, now);
        sut.RecordPlaybackCompleted(trackA);
        sut.RecordPlaybackCompleted(trackB);
        sut.RecordPlaybackCompleted(trackB);
        sut.RecordPlaybackCompleted(trackC);
        sut.RecordPlaybackCompleted(trackC);
        sut.RecordPlaybackCompleted(trackC);

        // Act
        IReadOnlyList<TrackListeningStat> top2 = sut.GetTopPlayedTracks(2);
        IReadOnlyList<TrackListeningStat> top5 = sut.GetTopPlayedTracks(5);

        // Assert
        Assert.Equal(2, top2.Count);
        Assert.Equal(trackC.Id, top2[0].TrackId);
        Assert.Equal(trackB.Id, top2[1].TrackId);
        Assert.Equal(3, top5.Count);
        Assert.DoesNotContain(top5, s => s.TrackId == zeroPlayTrack.Id);
    }

    /// <summary>
    /// GetTopPlayedTracksForAlbum がファイルパス集合指定時に、対象アルバム内の曲のみ（別アーティストのコンピレーション曲含む）を
    /// 再生回数降順で最大5件抽出し、他アルバムの最多再生曲や再生回数0の曲を除外することを検証します。
    /// </summary>
    [Fact]
    public void GetTopPlayedTracksForAlbum_アルバム内ファイルパス集合指定時_対象アルバム内の上位5件のみ抽出され他アルバム曲が除外されること()
    {
        // Arrange
        var repository = new InMemoryListeningStatsRepository();
        var audioMock = new Mock<IAudioService>();
        var now = new DateTime(2026, 11, 29, 13, 0, 0);
        using var sut = new ListeningStatsApplicationService(repository, audioMock.Object, () => now);

        var albumTrack1 = CreateTrack("Track 1", 180, "Artist A", "Greatest Hits", @"C:\Music\AlbumA\01.flac");
        var albumTrack2 = CreateTrack("Track 2", 240, "Guest Artist", "Greatest Hits", @"C:\Music\AlbumA\02.flac");
        var albumTrack3 = CreateTrack("Track 3", 200, "Artist A", "Greatest Hits", @"C:\Music\AlbumA\03.flac");
        var albumTrack4 = CreateTrack("Track 4", 190, "Artist A", "Greatest Hits", @"C:\Music\AlbumA\04.flac");
        var albumTrack5 = CreateTrack("Track 5", 170, "Artist A", "Greatest Hits", @"C:\Music\AlbumA\05.flac");
        var albumTrack6 = CreateTrack("Track 6", 160, "Artist A", "Greatest Hits", @"C:\Music\AlbumA\06.flac");
        var zeroPlayAlbumTrack = CreateTrack("Track 0", 150, "Artist A", "Greatest Hits", @"C:\Music\AlbumA\00.flac");
        var otherSameNameAlbumTrack = CreateTrack("Other Top Hit", 300, "Artist B", "Greatest Hits", @"C:\Music\AlbumB\01.flac");

        repository.SeedRecentOnly(zeroPlayAlbumTrack.Id, now);

        for (int i = 0; i < 10; i++) sut.RecordPlaybackCompleted(otherSameNameAlbumTrack);
        for (int i = 0; i < 4; i++) sut.RecordPlaybackCompleted(albumTrack2);
        for (int i = 0; i < 3; i++) sut.RecordPlaybackCompleted(albumTrack3);
        for (int i = 0; i < 2; i++) sut.RecordPlaybackCompleted(albumTrack1);
        for (int i = 0; i < 2; i++) sut.RecordPlaybackCompleted(albumTrack4);
        sut.RecordPlaybackCompleted(albumTrack5);
        sut.RecordPlaybackCompleted(albumTrack6);

        var targetAlbumTrackIds = new[]
        {
            albumTrack1.Id,
            albumTrack2.Id,
            albumTrack3.Id,
            albumTrack4.Id,
            albumTrack5.Id,
            albumTrack6.Id,
            zeroPlayAlbumTrack.Id,
        };

        // Act
        IReadOnlyList<TrackListeningStat> result = sut.GetTopPlayedTracksForAlbum(
            targetAlbumTrackIds,
            count: 5);

        // Assert
        Assert.Equal(5, result.Count);
        Assert.Equal(albumTrack2.Id, result[0].TrackId); // コンピレーションの別アーティスト曲も TrackId 集合指定により含まれる
        Assert.Equal(albumTrack3.Id, result[1].TrackId);
        Assert.Equal(albumTrack4.Id, result[2].TrackId); // 同率2回では累計再生時間(380s > 360s)が大きい順
        Assert.Equal(albumTrack1.Id, result[3].TrackId);
        Assert.Equal(albumTrack5.Id, result[4].TrackId); // 同率1回では累計再生時間(170s > 160s)が大きい順
        Assert.DoesNotContain(result, s => s.TrackId == otherSameNameAlbumTrack.Id);
        Assert.DoesNotContain(result, s => s.TrackId == zeroPlayAlbumTrack.Id);
    }

    /// <summary>
    /// GetTopPlayedTracksForAlbum が null または空の TrackId 集合を指定された場合に空一覧を返すことを検証します。
    /// </summary>
    [Fact]
    public void GetTopPlayedTracksForAlbum_nullまたは空のTrackId集合指定時_空一覧を返すこと()
    {
        // Arrange
        var repository = new InMemoryListeningStatsRepository();
        var audioMock = new Mock<IAudioService>();
        using var sut = new ListeningStatsApplicationService(repository, audioMock.Object);
        sut.RecordPlaybackCompleted(CreateTrack("Song A", 200, "Artist A", "Greatest Hits", @"C:\Music\A\song.flac"));

        // Act
        IReadOnlyList<TrackListeningStat> resultNull = sut.GetTopPlayedTracksForAlbum(albumTrackIds: null, count: 5);
        IReadOnlyList<TrackListeningStat> resultEmpty = sut.GetTopPlayedTracksForAlbum(albumTrackIds: Array.Empty<TrackId>(), count: 5);

        // Assert
        Assert.Empty(resultNull);
        Assert.Empty(resultEmpty);
    }

    /// <summary>
    /// 楽曲ファイルを別フォルダへ移動・リネームしても、同一 TrackId を保持していれば累計再生回数および再生履歴が継続合算されることを検証します。
    /// </summary>
    [Fact]
    public void RecordPlaybackCompleted_ファイル移動後に同一TrackIdで再生完了時_累計再生回数と履歴が維持合算されること()
    {
        // Arrange
        var repository = new InMemoryListeningStatsRepository();
        var audioMock = new Mock<IAudioService>();
        var now = new DateTime(2026, 11, 29, 14, 0, 0);
        using var sut = new ListeningStatsApplicationService(repository, audioMock.Object, () => now);
        var originalTrack = CreateTrack("Moved Song", 200, filePath: @"C:\Music\OldFolder\song.flac");
        var movedTrack = new Track(
            id: originalTrack.Id,
            filePath: AudioPath.Create(@"D:\Archive\Renamed\song_moved.flac"),
            title: "Moved Song",
            artist: "Artist A",
            album: "Album A",
            duration: TimeSpan.FromSeconds(200),
            year: 2026,
            trackNumber: 1,
            bitrate: 1000,
            sampleRate: 48000,
            bitsPerSample: 24,
            format: "FLAC",
            genre: "Pop",
            isFavorite: false,
            isLossless: true,
            isHiRes: true);

        // Act
        sut.RecordPlaybackCompleted(originalTrack);
        sut.RecordPlaybackCompleted(movedTrack);

        // Assert
        TrackListeningStat? stat = sut.GetTrackStat(originalTrack.Id);
        Assert.NotNull(stat);
        Assert.Equal(2, stat!.PlayCount);
        Assert.Equal(TimeSpan.FromSeconds(400), stat.TotalListeningDuration);
        Assert.Equal(2, sut.GetAllStatsSnapshot().PlayRecords.Count);
    }

    /// <summary>
    /// Dispose 呼び出し後は TrackPlaybackEnded イベントの購読が解除され、統計が加算されないことを検証します。
    /// </summary>
    [Fact]
    public void Dispose_破棄後にTrackPlaybackEnded発火時_イベント購読解除により統計が更新されないこと()
    {
        // Arrange
        var repository = new InMemoryListeningStatsRepository();
        var audioMock = new Mock<IAudioService>();
        var sut = new ListeningStatsApplicationService(repository, audioMock.Object);
        var track = CreateTrack("AfterDispose");

        // Act
        sut.Dispose();
        audioMock.Raise(a => a.TrackPlaybackEnded += null, track);

        // Assert
        Assert.Empty(repository.CurrentSnapshot.TrackStats);
        Assert.Empty(repository.CurrentSnapshot.PlayRecords);
    }

    /// <summary>
    /// ResetAllStats 実行時にすべての曲別統計・日時毎再生履歴が初期化され StatsReset イベントが発火すること、およびストレージ障害時・Dispose 後は false を返すことを検証します。
    /// </summary>
    [Fact]
    public void ResetAllStats_データ存在時およびストレージ障害とDispose後_全初期化通知と安全フォールバックを行うこと()
    {
        // Arrange
        var repository = new InMemoryListeningStatsRepository();
        var audioMock = new Mock<IAudioService>();
        using var sut = new ListeningStatsApplicationService(repository, audioMock.Object);
        var track = CreateTrack("ResetTarget");
        sut.RecordPlaybackCompleted(track);
        Assert.Single(repository.CurrentSnapshot.TrackStats);
        Assert.Single(repository.CurrentSnapshot.PlayRecords);

        int resetEventCount = 0;
        sut.StatsReset += () => resetEventCount++;

        var throwingRepoMock = new Mock<IListeningStatsRepository>();
        throwingRepoMock.Setup(r => r.ClearAllAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new System.IO.IOException("locked"));
        using var failingSut = new ListeningStatsApplicationService(throwingRepoMock.Object, audioMock.Object);

        // Act
        bool succeeded = sut.ResetAllStats();
        bool failedOnIo = failingSut.ResetAllStats();
        sut.Dispose();
        bool afterDispose = sut.ResetAllStats();

        // Assert
        Assert.True(succeeded);
        Assert.Equal(1, resetEventCount);
        Assert.Empty(repository.CurrentSnapshot.TrackStats);
        Assert.Empty(repository.CurrentSnapshot.PlayRecords);
        Assert.False(failedOnIo);
        Assert.False(afterDispose);
    }

    /// <summary>
    /// 最近再生した曲の記録・取得・個別削除・全クリアが IRecentTrackRepository 経由で実行され、リポジトリ未構成時も安全に空結果を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task 最近再生した曲ユースケース_記録取得個別削除全クリア_リポジトリ経由で正しく動作すること()
    {
        // Arrange
        var statsRepo = new InMemoryListeningStatsRepository();
        var recentEntries = new List<RecentTrackEntry>();
        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.RecordPlayedAsync(It.IsAny<TrackId>(), It.IsAny<DateTime>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((TrackId id, DateTime playedAt, int? maxCount, CancellationToken _) =>
            {
                recentEntries.RemoveAll(e => e.TrackId == id);
                recentEntries.Insert(0, new RecentTrackEntry(id, playedAt));
                if (maxCount.HasValue && recentEntries.Count > maxCount.Value)
                {
                    recentEntries.RemoveRange(maxCount.Value, recentEntries.Count - maxCount.Value);
                }
                return recentEntries.ToList();
            });
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int? maxCount, CancellationToken _) =>
                maxCount.HasValue ? recentEntries.Take(maxCount.Value).ToList() : recentEntries.ToList());
        recentRepoMock.Setup(r => r.RemoveAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((TrackId id, CancellationToken _) =>
            {
                recentEntries.RemoveAll(e => e.TrackId == id);
                return recentEntries.ToList();
            });
        recentRepoMock.Setup(r => r.ClearAsync(It.IsAny<CancellationToken>()))
            .Callback(() => recentEntries.Clear())
            .Returns(Task.CompletedTask);

        var audioMock = new Mock<IAudioService>();
        using var sut = new ListeningStatsApplicationService(statsRepo, audioMock.Object, recentTrackRepository: recentRepoMock.Object);
        using var withoutRecentSut = new ListeningStatsApplicationService(statsRepo, audioMock.Object);
        var t1 = TrackId.New();
        var t2 = TrackId.New();
        var t1Time = new DateTime(2026, 12, 1, 10, 0, 0);
        var t2Time = new DateTime(2026, 12, 1, 10, 5, 0);

        // Act
        await sut.RecordRecentTrackAsync(t1, t1Time);
        IReadOnlyList<RecentTrackEntry> afterRecord = await sut.RecordRecentTrackAsync(t2, t2Time);
        IReadOnlyList<RecentTrackEntry> fetched = await sut.GetRecentTracksAsync(10);
        IReadOnlyList<RecentTrackEntry> afterRemove = await sut.RemoveRecentTrackAsync(t2);
        await sut.ClearRecentTracksAsync();
        IReadOnlyList<RecentTrackEntry> afterClear = await sut.GetRecentTracksAsync();
        IReadOnlyList<RecentTrackEntry> fallbackEmpty = await withoutRecentSut.GetRecentTracksAsync();

        // Assert
        Assert.Equal([t2, t1], afterRecord.Select(e => e.TrackId).ToArray());
        Assert.Equal([t2, t1], fetched.Select(e => e.TrackId).ToArray());
        Assert.Equal([t1], afterRemove.Select(e => e.TrackId).ToArray());
        Assert.Empty(afterClear);
        Assert.Empty(fallbackEmpty);
    }

    /// <summary>
    /// 1 分未満楽曲の完奏による TrackPlaybackEnded 発火で累計統計・日時別イベントが正しく記録され、
    /// 再生開始時の最近再生履歴記録（CN-STAT-002）とは独立して整合することを検証します。
    /// </summary>
    [Fact]
    public async Task TrackPlaybackEnded_1分未満楽曲完奏と最近再生履歴記録_統計計上と最近再生履歴が独立して整合すること()
    {
        // Arrange
        var statsRepo = new InMemoryListeningStatsRepository();
        var recentEntries = new List<RecentTrackEntry>();
        var recentRepoMock = new Mock<IRecentTrackRepository>();
        recentRepoMock.Setup(r => r.RecordPlayedAsync(It.IsAny<TrackId>(), It.IsAny<DateTime>(), It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((TrackId id, DateTime playedAt, int? _, CancellationToken _) =>
            {
                recentEntries.RemoveAll(e => e.TrackId == id);
                recentEntries.Insert(0, new RecentTrackEntry(id, playedAt));
                return recentEntries.ToList();
            });
        recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => recentEntries.ToList());

        var audioMock = new Mock<IAudioService>();
        var startedAt = new DateTime(2026, 12, 15, 9, 0, 0);
        var completedAt = new DateTime(2026, 12, 15, 9, 0, 45);
        using var sut = new ListeningStatsApplicationService(
            statsRepo,
            audioMock.Object,
            clock: () => completedAt,
            recentTrackRepository: recentRepoMock.Object);

        var shortTrack = CreateTrack("Short Interlude", durationSeconds: 45);
        var skippedLongTrack = CreateTrack("Skipped Long Song", durationSeconds: 240);

        // Act: 両曲とも再生開始時に最近再生履歴へ記録されるが、TrackPlaybackEnded は完奏した shortTrack のみ発火
        await sut.RecordRecentTrackAsync(shortTrack.Id, startedAt);
        await sut.RecordRecentTrackAsync(skippedLongTrack.Id, startedAt.AddSeconds(10));
        audioMock.Raise(a => a.TrackPlaybackEnded += null, shortTrack);

        // Assert
        TrackListeningStat? shortStat = sut.GetTrackStat(shortTrack.Id);
        TrackListeningStat? skippedStat = sut.GetTrackStat(skippedLongTrack.Id);
        IReadOnlyList<RecentTrackEntry> recent = await sut.GetRecentTracksAsync();

        Assert.NotNull(shortStat);
        Assert.Equal(1, shortStat!.PlayCount);
        Assert.Equal(TimeSpan.FromSeconds(45), shortStat.TotalListeningDuration);
        Assert.Equal(completedAt, shortStat.LastPlayedAt);
        Assert.Null(skippedStat);
        Assert.Single(sut.GetAllStatsSnapshot().PlayRecords);
        Assert.Equal([skippedLongTrack.Id, shortTrack.Id], recent.Select(e => e.TrackId).ToArray());
    }
}
