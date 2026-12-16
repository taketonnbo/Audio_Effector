using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// <see cref="LibraryStatsApplicationService"/> の期間別集計・TOP 10 抽出・推移/傾向分析・エラーフォールバックを検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class LibraryStatsApplicationServiceTests
{
    private sealed class InMemoryListeningStatsRepository : IListeningStatsRepository
    {
        private readonly List<TrackListeningStat> _trackStats;
        private readonly List<TrackPlayRecord> _playRecords;

        public int GetAllTrackStatsCallCount { get; private set; }

        public InMemoryListeningStatsRepository(ListeningStatsSnapshot? initialData = null)
        {
            _trackStats = initialData?.TrackStats.Select(CopyStat).ToList() ?? new List<TrackListeningStat>();
            _playRecords = initialData?.PlayRecords.ToList() ?? new List<TrackPlayRecord>();
        }

        public Task<TrackListeningStat?> GetTrackStatAsync(TrackId trackId, CancellationToken cancellationToken = default)
        {
            TrackListeningStat? stat = _trackStats.FirstOrDefault(s => s.TrackId == trackId);
            return Task.FromResult(stat != null ? CopyStat(stat) : null);
        }

        public Task<IReadOnlyList<TrackListeningStat>> GetAllTrackStatsAsync(CancellationToken cancellationToken = default)
        {
            GetAllTrackStatsCallCount++;
            return Task.FromResult<IReadOnlyList<TrackListeningStat>>(_trackStats.Select(CopyStat).ToList());
        }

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

    private sealed class CountingTrackRepository : ITrackRepository
    {
        private readonly IReadOnlyList<Track> _tracks;

        public CountingTrackRepository(IReadOnlyList<Track> tracks)
        {
            _tracks = tracks;
        }

        public int GetAllCallCount { get; private set; }

        public Task<Track?> GetByIdAsync(TrackId id, CancellationToken cancellationToken = default)
            => Task.FromResult(_tracks.FirstOrDefault(t => t.Id == id));

        public Task<Track?> GetByPathAsync(AudioPath filePath, CancellationToken cancellationToken = default)
            => Task.FromResult(_tracks.FirstOrDefault(t => string.Equals(t.FilePath, filePath.Value, StringComparison.OrdinalIgnoreCase)));

        public Task<IReadOnlyList<Track>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            GetAllCallCount++;
            return Task.FromResult(_tracks);
        }

        public Task<IReadOnlyList<Track>> GetAvailableAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Track>>(_tracks.Where(t => t.IsAvailable).ToList());

        public Task<IReadOnlyList<Track>> SearchAsync(string keyword, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Track>>([]);

        public Task SaveAsync(Track track, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SaveRangeAsync(IEnumerable<Track> tracks, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task UpsertRangeAsync(IEnumerable<Track> tracks, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SyncAvailabilityAsync(IEnumerable<Track> scannedTracks, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task DeleteAsync(TrackId id, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class ThrowingListeningStatsRepository : IListeningStatsRepository
    {
        public Task<TrackListeningStat?> GetTrackStatAsync(TrackId trackId, CancellationToken cancellationToken = default)
            => throw new IOException("disk unavailable");

        public Task<IReadOnlyList<TrackListeningStat>> GetAllTrackStatsAsync(CancellationToken cancellationToken = default)
            => throw new IOException("disk unavailable");

        public Task<IReadOnlyList<TrackPlayRecord>> GetPlayRecordsAsync(
            StatsDateRange? range = null,
            CancellationToken cancellationToken = default)
            => throw new IOException("disk unavailable");

        public Task<TrackListeningStat> RecordPlaybackAsync(
            TrackId trackId,
            DateTime playedAt,
            TimeSpan playedDuration,
            CancellationToken cancellationToken = default)
            => throw new IOException("disk unavailable");

        public Task ClearAllAsync(CancellationToken cancellationToken = default)
            => throw new IOException("disk unavailable");
    }

    /// <summary>
    /// 期間フィルタ（今週／今月／今年／全期間）および任意期間指定で日時毎再生履歴が正しく絞り込み集計されることを検証します。
    /// </summary>
    [Fact]
    public void GetStats_期間フィルタおよび任意期間指定時_対象期間内のイベントのみ集計すること()
    {
        // Arrange（基準日: 2026/05/13 水曜）
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        var trackA = new Track { FilePath = @"C:\music\a.mp3", Title = "Song A", Artist = "Artist 1", Album = "Album 1", Duration = TimeSpan.FromMinutes(3) };
        var trackB = new Track { FilePath = @"C:\music\b.mp3", Title = "Song B", Artist = "Artist 2", Album = "Album 2", Duration = TimeSpan.FromMinutes(4) };
        var trackC = new Track { FilePath = @"C:\music\c.mp3", Title = "Song C", Artist = "Artist 3", Album = "Album 3", Duration = TimeSpan.FromMinutes(5) };
        var trackD = new Track { FilePath = @"C:\music\d.mp3", Title = "Song D", Artist = "Artist 4", Album = "Album 4", Duration = TimeSpan.FromMinutes(6) };
        var libraryTracks = new List<Track> { trackA, trackB, trackC, trackD };
        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                // 今週（5/11〜5/17）: 2回
                TrackPlayRecord.FromTrack(trackA, new DateTime(2026, 5, 12, 21, 10, 0)),
                TrackPlayRecord.FromTrack(trackA, new DateTime(2026, 5, 13, 21, 20, 0)),
                // 今月（5/1〜5/10）: 1回
                TrackPlayRecord.FromTrack(trackB, new DateTime(2026, 5, 2, 10, 0, 0)),
                // 今年（2月）: 1回
                TrackPlayRecord.FromTrack(trackC, new DateTime(2026, 2, 15, 8, 0, 0)),
                // 昨年（2025年）: 1回
                TrackPlayRecord.FromTrack(trackD, new DateTime(2025, 11, 20, 22, 0, 0)),
            ]);

        var repo = new InMemoryListeningStatsRepository(data);
        var sut = new LibraryStatsApplicationService(repo, () => now);

        // Act
        LibraryStatsSnapshot week = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.ThisWeek, LibraryTracks: libraryTracks));
        LibraryStatsSnapshot month = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.ThisMonth, LibraryTracks: libraryTracks));
        LibraryStatsSnapshot year = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.ThisYear, LibraryTracks: libraryTracks));
        LibraryStatsSnapshot allTime = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: libraryTracks));
        LibraryStatsSnapshot feb2026 = sut.GetStats(new LibraryStatsQuery(DateRange: StatsDateRange.ForSpecificMonth(2026, 2), LibraryTracks: libraryTracks));

        // Assert
        Assert.Equal(2, week.Summary.TotalPlayCount);
        Assert.Equal(TimeSpan.FromMinutes(6), week.Summary.TotalListeningDuration);
        Assert.Equal(1, week.Summary.UniqueTrackCount);

        Assert.Equal(3, month.Summary.TotalPlayCount);
        Assert.Equal(2, month.Summary.UniqueTrackCount);

        Assert.Equal(4, year.Summary.TotalPlayCount);
        Assert.Equal(3, year.Summary.UniqueTrackCount);

        Assert.Equal(5, allTime.Summary.TotalPlayCount);
        Assert.Equal(4, allTime.Summary.UniqueTrackCount);
        Assert.Equal(4, allTime.Summary.UniqueArtistCount);
        Assert.Equal(4, allTime.Summary.UniqueAlbumCount);
        Assert.Equal("Artist 1", allTime.Summary.TopArtistName);
        Assert.Equal(2, allTime.Summary.TopArtistPlayCount);

        Assert.Equal(1, feb2026.Summary.TotalPlayCount);
        Assert.Equal("Song C", feb2026.TopTracks[0].Title);
        Assert.Equal(0, repo.GetAllTrackStatsCallCount);
    }

    /// <summary>
    /// 12 曲以上のデータがある場合に既定で TOP 10 のみが再生回数降順および同率時の安定順序で抽出されることを検証します。
    /// </summary>
    [Fact]
    public void GetStats_12曲存在する場合_既定TOP10が再生回数降順と同率安定順序で抽出されること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 12, 0, 0);
        var playEvents = new List<TrackPlayRecord>();
        var libraryTracks = new List<Track>();
        for (int i = 1; i <= 12; i++)
        {
            int plays = i <= 2 ? 5 : (13 - i); // Track 1 と Track 2 は同率 5 回、再生時間で Track 2 が上
            TimeSpan duration = i == 2 ? TimeSpan.FromMinutes(5) : TimeSpan.FromMinutes(3);
            var track = new Track
            {
                FilePath = $@"C:\music\track_{i:00}.mp3",
                Title = $"Track {i:00}",
                Artist = $"Artist {i:00}",
                Album = $"Album {i:00}",
                Duration = duration,
            };
            libraryTracks.Add(track);
            for (int p = 0; p < plays; p++)
            {
                playEvents.Add(TrackPlayRecord.FromTrack(track, now.AddMinutes(-(i * 10) - p), duration));
            }
        }

        var data = new ListeningStatsSnapshot(Array.Empty<TrackListeningStat>(), playEvents);

        var sut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(data), () => now);

        // Act
        LibraryStatsSnapshot snapshot = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: libraryTracks));

        // Assert
        Assert.Equal(10, snapshot.TopTracks.Count);
        Assert.Equal(10, snapshot.TopArtists.Count);
        Assert.Equal(10, snapshot.TopAlbums.Count);
        Assert.Equal("Track 03", snapshot.TopTracks[0].Title);
        Assert.Equal(1, snapshot.TopTracks[0].Rank);
        Assert.Equal(10, snapshot.TopTracks[0].PlayCount);
        Assert.Equal(snapshot.TopTracks[0].TrackId, snapshot.TopArtists[0].RepresentativeTrackId);
        Assert.Equal(snapshot.TopTracks[0].TrackId, snapshot.TopAlbums[0].RepresentativeTrackId);

        // 同率 5 回同士（Track 02: 25分 vs Track 01: 15分）では累計時間が長い Track 02 が先
        int idxTrack02 = snapshot.TopTracks.ToList().FindIndex(t => t.Title == "Track 02");
        int idxTrack01 = snapshot.TopTracks.ToList().FindIndex(t => t.Title == "Track 01");
        Assert.True(idxTrack02 >= 0 && idxTrack01 > idxTrack02);
    }

    /// <summary>
    /// 日別・月別推移および時間帯別・曜日別傾向とピークインサイトが正しく集計されることを検証します。
    /// </summary>
    [Fact]
    public void GetStats_複数日時イベント存在時_日別月別推移と時間帯曜日別ピークインサイトを正しく算出すること()
    {
        // Arrange（2026/05/16 は土曜日）
        var now = new DateTime(2026, 5, 16, 23, 0, 0);
        var t1 = new Track { FilePath = @"C:\m\1.mp3", Title = "T1", Artist = "A1", Album = "Al1", Duration = TimeSpan.FromMinutes(3) };
        var t2 = new Track { FilePath = @"C:\m\2.mp3", Title = "T2", Artist = "A1", Album = "Al1", Duration = TimeSpan.FromMinutes(4) };
        var libraryTracks = new List<Track> { t1, t2 };
        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                // 土曜 21時台に 3 回
                TrackPlayRecord.FromTrack(t1, new DateTime(2026, 5, 16, 21, 5, 0)),
                TrackPlayRecord.FromTrack(t1, new DateTime(2026, 5, 16, 21, 20, 0)),
                TrackPlayRecord.FromTrack(t2, new DateTime(2026, 5, 16, 21, 45, 0)),
                // 水曜 9時台に 1 回
                TrackPlayRecord.FromTrack(t2, new DateTime(2026, 5, 13, 9, 10, 0)),
            ]);

        var sut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(data), () => now);

        // Act
        LibraryStatsSnapshot week = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.ThisWeek, LibraryTracks: libraryTracks));
        LibraryStatsSnapshot year = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.ThisYear, LibraryTracks: libraryTracks));

        // Assert
        Assert.Equal(7, week.DailyTrends.Count);
        Assert.Equal(3, week.DailyTrends.Single(d => d.BucketStart == new DateTime(2026, 5, 16)).PlayCount);
        Assert.Equal(1, week.DailyTrends.Single(d => d.BucketStart == new DateTime(2026, 5, 13)).PlayCount);

        Assert.Equal(12, year.MonthlyTrends.Count);
        Assert.Equal(4, year.MonthlyTrends.Single(m => m.BucketStart == new DateTime(2026, 5, 1)).PlayCount);

        Assert.Equal(24, week.Habits.HourlyBuckets.Count);
        Assert.Equal(7, week.Habits.DayOfWeekBuckets.Count);
        Assert.Equal(21, week.Habits.PeakHour);
        Assert.Equal(3, week.Habits.PeakHourPlayCount);
        Assert.True(week.Habits.HourlyBuckets[21].IsPeak);
        Assert.Equal(21, week.Habits.HourlyBuckets[21].Key);

        Assert.Equal(DayOfWeek.Saturday, week.Habits.PeakDayOfWeek);
        Assert.Equal(3, week.Habits.PeakDayOfWeekPlayCount);
        Assert.True(week.Habits.DayOfWeekBuckets[5].IsPeak);
        Assert.Equal(5, week.Habits.DayOfWeekBuckets[5].Key);
    }

    /// <summary>
    /// ライブラリ楽曲一覧が渡された場合にファイルパス突き合わせで最新メタデータが優先解決されることを検証します。
    /// </summary>
    [Fact]
    public void GetStats_ライブラリ実体指定時_最新メタデータへ解決して集計すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 12, 0, 0);
        var trackId = TrackId.New();
        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [new TrackPlayRecord(now.AddHours(-1), trackId, TimeSpan.FromMinutes(4))]);

        var libraryTracks = new List<Track>
        {
            new Track(
                id: trackId,
                filePath: AudioPath.Create(@"D:\Moved\song_renamed.flac"),
                title: "Updated Title",
                artist: "Updated Artist",
                album: "Updated Album",
                duration: TimeSpan.FromMinutes(4),
                year: 2026,
                trackNumber: 1,
                bitrate: 1000,
                sampleRate: 48000,
                bitsPerSample: 24,
                format: "FLAC",
                genre: "Pop",
                isFavorite: false,
                isLossless: true,
                isHiRes: true),
        };

        var sut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(data), () => now);

        // Act
        LibraryStatsSnapshot snapshot = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: libraryTracks));

        // Assert
        Assert.Single(snapshot.TopTracks);
        Assert.Equal("Updated Title", snapshot.TopTracks[0].Title);
        Assert.Equal("Updated Artist", snapshot.TopTracks[0].Artist);
        Assert.Equal("Updated Album", snapshot.TopTracks[0].Album);
        Assert.Equal("Updated Artist", snapshot.TopArtists[0].ArtistName);
        Assert.Equal("Updated Album", snapshot.TopAlbums[0].AlbumTitle);
    }

    /// <summary>
    /// 再生データ 0 件時およびリポジトリ読み込み例外時にクラッシュせず空スナップショットを返すことを検証します。
    /// </summary>
    [Fact]
    public void GetStats_データ0件およびストレージ例外時_クラッシュせず空スナップショットを返すこと()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 12, 0, 0);
        var emptySut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(), () => now);
        var errorSut = new LibraryStatsApplicationService(new ThrowingListeningStatsRepository(), () => now);

        // Act
        LibraryStatsSnapshot emptySnapshot = emptySut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime));
        LibraryStatsSnapshot errorSnapshot = errorSut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.ThisMonth));

        // Assert
        Assert.False(emptySnapshot.HasData);
        Assert.Equal(0, emptySnapshot.Summary.TotalPlayCount);
        Assert.Empty(emptySnapshot.TopTracks);
        Assert.Equal(24, emptySnapshot.Habits.HourlyBuckets.Count);
        Assert.Equal(7, emptySnapshot.Habits.DayOfWeekBuckets.Count);
        Assert.Null(emptySnapshot.Habits.PeakHour);
        Assert.Null(emptySnapshot.Habits.PeakDayOfWeek);

        Assert.False(errorSnapshot.HasData);
        Assert.Equal(0, errorSnapshot.Summary.TotalPlayCount);
        Assert.Empty(errorSnapshot.TopTracks);
    }

    /// <summary>
    /// 片側境界（上限のみ・下限のみ）の StatsDateRange および topCount == 0 指定時にも推移範囲とトップアーティストが一貫集計されることを検証します。
    /// </summary>
    [Fact]
    public void GetStatsForRange_片側境界およびtopCount0指定時_推移範囲とトップアーティストが正しく算出されること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 12, 0, 0);
        var oldTrack = new Track { FilePath = @"C:\m\old1.mp3", Title = "Old 1", Artist = "Past Artist", Album = "Past Album", Duration = TimeSpan.FromMinutes(3) };
        var newTrack = new Track { FilePath = @"C:\m\new1.mp3", Title = "New 1", Artist = "Current Artist", Album = "Current Album", Duration = TimeSpan.FromMinutes(4) };
        var libraryTracks = new List<Track> { oldTrack, newTrack };
        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                TrackPlayRecord.FromTrack(oldTrack, new DateTime(2024, 12, 20, 20, 0, 0)),
                TrackPlayRecord.FromTrack(oldTrack, new DateTime(2024, 12, 25, 21, 0, 0)),
                TrackPlayRecord.FromTrack(newTrack, new DateTime(2026, 5, 10, 10, 0, 0)),
            ]);

        var sut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(data), () => now);

        // Act
        LibraryStatsSnapshot endOnly = sut.GetStats(new LibraryStatsQuery(DateRange: new StatsDateRange(null, new DateTime(2025, 1, 1)), TopCount: 0, LibraryTracks: libraryTracks));
        LibraryStatsSnapshot startOnly = sut.GetStats(new LibraryStatsQuery(DateRange: new StatsDateRange(new DateTime(2026, 5, 1), null), LibraryTracks: libraryTracks));

        // Assert
        Assert.Equal(2, endOnly.Summary.TotalPlayCount);
        Assert.Equal("Past Artist", endOnly.Summary.TopArtistName);
        Assert.Equal(2, endOnly.Summary.TopArtistPlayCount);
        Assert.Empty(endOnly.TopArtists);
        Assert.Equal(new DateTime(2024, 12, 31), endOnly.DailyTrends[^1].BucketStart);
        Assert.Equal(2, endOnly.DailyTrends.Sum(d => d.PlayCount));
        Assert.Equal(new DateTime(2024, 12, 1), endOnly.MonthlyTrends[^1].BucketStart);
        Assert.Equal(2, endOnly.MonthlyTrends[^1].PlayCount);

        Assert.Equal(1, startOnly.Summary.TotalPlayCount);
        Assert.Equal(new DateTime(2026, 5, 1), startOnly.DailyTrends[0].BucketStart);
        Assert.Equal(1, startOnly.DailyTrends.Sum(d => d.PlayCount));
    }

    /// <summary>
    /// PlayEvents が空で TrackStats のみ存在する旧形式データ時、全期間クエリでサマリとランキングが安全に復元されること、および同名別アーティストのアルバムが分離集計されることを検証します。
    /// </summary>
    [Fact]
    public void GetStats_TrackStatsのみの旧データおよび同名別アーティストアルバム時_安全にフォールバックし別アルバムとして集計すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 12, 0, 0);
        var trackA = new Track { FilePath = @"C:\m\a.mp3", Title = "A", Artist = "Artist A", Album = "Greatest Hits", Duration = TimeSpan.FromMinutes(3) };
        var trackB = new Track { FilePath = @"C:\m\b.mp3", Title = "B", Artist = "Artist B", Album = "Greatest Hits", Duration = TimeSpan.FromMinutes(4) };
        var libraryTracks = new List<Track> { trackA, trackB };
        var legacyData = new ListeningStatsSnapshot(
            [
                new TrackListeningStat(trackA.Id, playCount: 4, totalListeningDuration: TimeSpan.FromMinutes(12), lastPlayedAt: now.AddDays(-2)),
                new TrackListeningStat(trackB.Id, playCount: 2, totalListeningDuration: TimeSpan.FromMinutes(8), lastPlayedAt: now.AddDays(-1)),
            ],
            Array.Empty<TrackPlayRecord>());

        var sut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(legacyData), () => now);

        // Act
        LibraryStatsSnapshot allTime = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: libraryTracks));
        LibraryStatsSnapshot summaryOnly = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, TopCount: 0, LibraryTracks: libraryTracks));

        // Assert
        Assert.True(allTime.HasData);
        Assert.Equal(6, allTime.Summary.TotalPlayCount);
        Assert.Equal(2, allTime.Summary.UniqueAlbumCount);
        Assert.Equal(2, allTime.TopAlbums.Count);
        Assert.Equal("Artist A", allTime.TopAlbums[0].ArtistName);
        Assert.Equal("Artist B", allTime.TopAlbums[1].ArtistName);
        Assert.Equal("Artist A", summaryOnly.Summary.TopArtistName);
        Assert.Equal(4, summaryOnly.Summary.TopArtistPlayCount);
    }

    /// <summary>
    /// libraryTracks が空または一部（オンライン曲のみ）の場合に未解決の TrackId（オフライン曲等）のみ ITrackRepository から補完され、全件解決済み時は追加 I/O が発生しないことを検証します。
    /// </summary>
    [Fact]
    public void GetStats_空または一部のみのライブラリ実体指定時_未解決曲のみITrackRepositoryから補完し全件解決済み時は追加IOを行わないこと()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 12, 0, 0);
        var onlineTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\online.flac"),
            title: "Online Latest Title",
            artist: "Online Artist",
            album: "Online Album",
            duration: TimeSpan.FromMinutes(3),
            year: 2026,
            trackNumber: 1,
            bitrate: 1000,
            sampleRate: 48000,
            bitsPerSample: 24,
            format: "FLAC",
            genre: "Rock",
            isFavorite: false,
            isLossless: true,
            isHiRes: true,
            isAvailable: true);
        var onlineRepoCopy = new Track(
            id: onlineTrack.Id,
            filePath: AudioPath.Create(@"C:\Music\online.flac"),
            title: "Online Repo Older Title",
            artist: "Online Artist",
            album: "Online Album",
            duration: TimeSpan.FromMinutes(3),
            year: 2026,
            trackNumber: 1,
            bitrate: 1000,
            sampleRate: 48000,
            bitsPerSample: 24,
            format: "FLAC",
            genre: "Rock",
            isFavorite: false,
            isLossless: true,
            isHiRes: true,
            isAvailable: true);
        var offlineTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"D:\External\offline.flac"),
            title: "Offline Song",
            artist: "Offline Artist",
            album: "Offline Album",
            duration: TimeSpan.FromMinutes(4),
            year: 2025,
            trackNumber: 2,
            bitrate: 900,
            sampleRate: 44100,
            bitsPerSample: 16,
            format: "FLAC",
            genre: "Jazz",
            isFavorite: false,
            isLossless: true,
            isHiRes: false,
            isAvailable: false);

        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                new TrackPlayRecord(now.AddHours(-2), onlineTrack.Id, TimeSpan.FromMinutes(3)),
                new TrackPlayRecord(now.AddHours(-1), offlineTrack.Id, TimeSpan.FromMinutes(4)),
                new TrackPlayRecord(now.AddMinutes(-30), offlineTrack.Id, TimeSpan.FromMinutes(4)),
            ]);

        var trackRepo = new CountingTrackRepository([onlineRepoCopy, offlineTrack]);
        var sut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(data), () => now, trackRepo);

        // Act 1: 空配列を渡した場合（未ロード状態想定）→ ITrackRepository から全件補完されること
        LibraryStatsSnapshot emptyArgSnapshot = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: Array.Empty<Track>()));

        // Act 2: オンライン曲のみ渡した場合 → 渡されたオンライン曲メタデータを優先しつつ、オフライン曲のみリポジトリから補完されること
        LibraryStatsSnapshot partialArgSnapshot = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: [onlineTrack]));

        // Act 3: 全件解決済みの配列を渡した場合 → 追加の GetAllAsync が呼ばれないこと
        int callCountBeforeFull = trackRepo.GetAllCallCount;
        LibraryStatsSnapshot fullArgSnapshot = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: [onlineTrack, offlineTrack]));

        // Assert
        Assert.Equal(2, callCountBeforeFull);
        Assert.Equal(callCountBeforeFull, trackRepo.GetAllCallCount);

        Assert.Equal(2, emptyArgSnapshot.TopTracks.Count);
        Assert.Equal("Offline Song", emptyArgSnapshot.TopTracks[0].Title);
        Assert.Equal("Offline Artist", emptyArgSnapshot.TopTracks[0].Artist);
        Assert.Equal("Offline Album", emptyArgSnapshot.TopTracks[0].Album);

        Assert.Equal(2, partialArgSnapshot.TopTracks.Count);
        Assert.Equal("Offline Song", partialArgSnapshot.TopTracks[0].Title);
        Assert.Equal("Online Latest Title", partialArgSnapshot.TopTracks[1].Title);
        Assert.DoesNotContain(partialArgSnapshot.TopArtists, a => a.ArtistName == "Unknown Artist");
        Assert.DoesNotContain(partialArgSnapshot.TopAlbums, a => a.AlbumTitle == "Unknown Album");

        Assert.Equal(2, fullArgSnapshot.TopTracks.Count);
        Assert.Equal("Offline Song", fullArgSnapshot.TopTracks[0].Title);
        Assert.Equal("Online Latest Title", fullArgSnapshot.TopTracks[1].Title);
    }

    /// <summary>
    /// PlayEvents が空で TrackStats のみ存在するフォールバック経路でも、一部未解決の TrackId が ITrackRepository から補完されることを検証します。
    /// </summary>
    [Fact]
    public void GetStats_TrackStatsフォールバック時に空または一部ライブラリ実体指定時_ITrackRepositoryから補完すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 12, 0, 0);
        var offlineTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"D:\External\legacy_offline.flac"),
            title: "Legacy Offline",
            artist: "Legacy Artist",
            album: "Legacy Album",
            duration: TimeSpan.FromMinutes(5),
            year: 2024,
            trackNumber: 1,
            bitrate: 800,
            sampleRate: 44100,
            bitsPerSample: 16,
            format: "FLAC",
            genre: "Ambient",
            isFavorite: false,
            isLossless: true,
            isHiRes: false,
            isAvailable: false);

        var legacyData = new ListeningStatsSnapshot(
            [new TrackListeningStat(offlineTrack.Id, playCount: 3, totalListeningDuration: TimeSpan.FromMinutes(15), lastPlayedAt: now.AddDays(-1))],
            Array.Empty<TrackPlayRecord>());

        var trackRepo = new CountingTrackRepository([offlineTrack]);
        var sut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(legacyData), () => now, trackRepo);

        // Act
        LibraryStatsSnapshot snapshot = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: Array.Empty<Track>()));

        // Assert
        Assert.Equal(1, trackRepo.GetAllCallCount);
        Assert.Single(snapshot.TopTracks);
        Assert.Equal("Legacy Offline", snapshot.TopTracks[0].Title);
        Assert.Equal("Legacy Artist", snapshot.TopTracks[0].Artist);
        Assert.Equal("Legacy Album", snapshot.TopTracks[0].Album);
    }

    /// <summary>
    /// 同一アルバム名・同一 AlbumArtist およびコンピレーション（Various Artists）の複数アーティスト曲が、
    /// TOP アルバムランキングおよびユニークアルバム数で 1 作品として合算され、同名・別 AlbumArtist の作品は分離されることを検証します。
    /// </summary>
    [Fact]
    public void GetStats_共通AlbumArtistおよびコンピレーション作品再生時_ライブラリ作品単位で1作品に合算し同名別AlbumArtistは分離すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        // 作品1: 共通 AlbumArtist（複数演奏者）
        var blueNote1 = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\BlueNote\01.flac"),
            title: "Moanin'",
            artist: "Clifford Brown",
            album: "Blue Note X Blue Giant",
            duration: TimeSpan.FromMinutes(4),
            trackNumber: 1,
            albumArtist: "Blue Note");
        var blueNote2 = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\BlueNote\02.flac"),
            title: "Maiden Voyage",
            artist: "Herbie Hancock",
            album: "Blue Note X Blue Giant",
            duration: TimeSpan.FromMinutes(5),
            trackNumber: 2,
            albumArtist: "Blue Note");
        // 作品2: AlbumArtist 未設定だが同一フォルダ・連番トラック番号のコンピレーション（Various Artists）
        var ost1 = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\GameOST\01.flac"),
            title: "Opening Theme",
            artist: "Composer A",
            album: "Best Selection",
            duration: TimeSpan.FromMinutes(3),
            trackNumber: 1);
        var ost2 = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\GameOST\02.flac"),
            title: "Battle Theme",
            artist: "Composer B",
            album: "Best Selection",
            duration: TimeSpan.FromMinutes(4),
            trackNumber: 2);
        // 作品3: 作品2と同名アルバムだが別 AlbumArtist
        var soloBest = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\SoloC\01.flac"),
            title: "Solo Track",
            artist: "Solo Artist C",
            album: "Best Selection",
            duration: TimeSpan.FromMinutes(3),
            trackNumber: 1,
            albumArtist: "Solo Artist C");

        var libraryTracks = new List<Track> { blueNote1, blueNote2, ost1, ost2, soloBest };
        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                TrackPlayRecord.FromTrack(blueNote1, now.AddHours(-5)),
                TrackPlayRecord.FromTrack(blueNote1, now.AddHours(-4)),
                TrackPlayRecord.FromTrack(blueNote2, now.AddHours(-3)),
                TrackPlayRecord.FromTrack(ost1, now.AddHours(-2)),
                TrackPlayRecord.FromTrack(ost2, now.AddHours(-1)),
                TrackPlayRecord.FromTrack(soloBest, now.AddMinutes(-30)),
            ]);

        var sut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(data), () => now);

        // Act
        LibraryStatsSnapshot snapshot = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: libraryTracks));

        // Assert
        Assert.Equal(6, snapshot.Summary.TotalPlayCount);
        Assert.Equal(5, snapshot.Summary.UniqueTrackCount);
        Assert.Equal(5, snapshot.Summary.UniqueArtistCount);
        Assert.Equal(3, snapshot.Summary.UniqueAlbumCount);
        Assert.Equal(3, snapshot.TopAlbums.Count);

        RankedAlbumStat top1 = snapshot.TopAlbums[0];
        Assert.Equal("Blue Note X Blue Giant", top1.AlbumTitle);
        Assert.Equal("Blue Note", top1.ArtistName);
        Assert.Equal(3, top1.PlayCount);
        Assert.Equal(TimeSpan.FromMinutes(13), top1.TotalListeningDuration);
        Assert.Equal(2, top1.UniqueTrackCount);
        Assert.Equal(blueNote1.Id, top1.RepresentativeTrackId);

        RankedAlbumStat top2 = snapshot.TopAlbums[1];
        Assert.Equal("Best Selection", top2.AlbumTitle);
        Assert.Equal(AlbumGroupingResolver.VariousArtistsName, top2.ArtistName);
        Assert.Equal(2, top2.PlayCount);
        Assert.Equal(TimeSpan.FromMinutes(7), top2.TotalListeningDuration);
        Assert.Equal(2, top2.UniqueTrackCount);

        RankedAlbumStat top3 = snapshot.TopAlbums[2];
        Assert.Equal("Best Selection", top3.AlbumTitle);
        Assert.Equal("Solo Artist C", top3.ArtistName);
        Assert.Equal(1, top3.PlayCount);
        Assert.Equal(1, top3.UniqueTrackCount);
    }

    /// <summary>
    /// PlayEvents 未記録のフォールバック集計経路でも、共通 AlbumArtist およびコンピレーション作品が 1 作品として合算され、
    /// 同名・別 AlbumArtist の作品は分離されることを検証します。
    /// </summary>
    [Fact]
    public void GetStats_TrackStatsフォールバック時にコンピレーションおよび同名別AlbumArtist存在時_作品単位で合算と分離を行うこと()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        var comp1 = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\Comp\01.flac"),
            title: "Track 1",
            artist: "Singer 1",
            album: "Anthology",
            duration: TimeSpan.FromMinutes(3),
            trackNumber: 1,
            albumArtist: "Various Artists");
        var comp2 = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\Comp\02.flac"),
            title: "Track 2",
            artist: "Singer 2",
            album: "Anthology",
            duration: TimeSpan.FromMinutes(4),
            trackNumber: 2,
            albumArtist: "Various Artists");
        var otherAlbum = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\BandX\01.flac"),
            title: "Band Song",
            artist: "Band X",
            album: "Anthology",
            duration: TimeSpan.FromMinutes(5),
            trackNumber: 1,
            albumArtist: "Band X");

        var libraryTracks = new List<Track> { comp1, comp2, otherAlbum };
        var legacyData = new ListeningStatsSnapshot(
            [
                new TrackListeningStat(comp1.Id, playCount: 3, totalListeningDuration: TimeSpan.FromMinutes(9), lastPlayedAt: now.AddDays(-2)),
                new TrackListeningStat(comp2.Id, playCount: 2, totalListeningDuration: TimeSpan.FromMinutes(8), lastPlayedAt: now.AddDays(-1)),
                new TrackListeningStat(otherAlbum.Id, playCount: 4, totalListeningDuration: TimeSpan.FromMinutes(20), lastPlayedAt: now.AddHours(-3)),
            ],
            Array.Empty<TrackPlayRecord>());

        var sut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(legacyData), () => now);

        // Act
        LibraryStatsSnapshot snapshot = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: libraryTracks));

        // Assert
        Assert.Equal(9, snapshot.Summary.TotalPlayCount);
        Assert.Equal(2, snapshot.Summary.UniqueAlbumCount);
        Assert.Equal(2, snapshot.TopAlbums.Count);

        Assert.Equal("Anthology", snapshot.TopAlbums[0].AlbumTitle);
        Assert.Equal("Band X", snapshot.TopAlbums[0].ArtistName);
        Assert.Equal(4, snapshot.TopAlbums[0].PlayCount);
        Assert.Equal(TimeSpan.FromMinutes(20), snapshot.TopAlbums[0].TotalListeningDuration);
        Assert.Equal(1, snapshot.TopAlbums[0].UniqueTrackCount);

        Assert.Equal("Anthology", snapshot.TopAlbums[1].AlbumTitle);
        Assert.Equal("Various Artists", snapshot.TopAlbums[1].ArtistName);
        Assert.Equal(5, snapshot.TopAlbums[1].PlayCount);
        Assert.Equal(TimeSpan.FromMinutes(17), snapshot.TopAlbums[1].TotalListeningDuration);
        Assert.Equal(2, snapshot.TopAlbums[1].UniqueTrackCount);
    }

    /// <summary>
    /// 今週（月またぎ含む）および 1 ヶ月未満の任意期間指定時は MonthlyTrends が空となり、
    /// 今月・今年・全期間および 1 ヶ月以上の任意期間では月別推移が算出されることを検証します（CN-STAT-INV-007）。
    /// </summary>
    [Fact]
    public void GetStats_今週および1ヶ月未満の任意期間指定時_月別推移を返却せず1ヶ月以上では算出すること()
    {
        // Arrange（基準日: 2026/04/30 木曜 → 今週は 4/27〜5/4 の月またぎ 7 日間）
        var now = new DateTime(2026, 4, 30, 20, 0, 0);
        var track = new Track
        {
            FilePath = @"C:\music\trend_inv.flac",
            Title = "Trend Song",
            Artist = "Trend Artist",
            Album = "Trend Album",
            Duration = TimeSpan.FromMinutes(3),
        };
        var libraryTracks = new List<Track> { track };
        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                TrackPlayRecord.FromTrack(track, new DateTime(2026, 4, 29, 21, 0, 0)),
                TrackPlayRecord.FromTrack(track, new DateTime(2026, 4, 30, 19, 0, 0)),
            ]);

        var sut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(data), () => now);

        // Act: 1 ヶ月未満（今週・直近 7 日間・20 日間）
        LibraryStatsSnapshot thisWeek = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.ThisWeek, LibraryTracks: libraryTracks));
        LibraryStatsSnapshot recent7d = sut.GetStats(new LibraryStatsQuery(
            DateRange: StatsDateRange.ForDateRange(now.Date.AddDays(-6), now.Date.AddDays(1)),
            LibraryTracks: libraryTracks));
        LibraryStatsSnapshot twentyDays = sut.GetStats(new LibraryStatsQuery(
            DateRange: StatsDateRange.ForDateRange(new DateTime(2026, 4, 10), new DateTime(2026, 4, 30)),
            LibraryTracks: libraryTracks));

        // Act: 1 ヶ月以上（今月・今年・全期間・1 ヶ月ちょうどの任意期間）
        LibraryStatsSnapshot thisMonth = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.ThisMonth, LibraryTracks: libraryTracks));
        LibraryStatsSnapshot thisYear = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.ThisYear, LibraryTracks: libraryTracks));
        LibraryStatsSnapshot allTime = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: libraryTracks));
        LibraryStatsSnapshot exactOneMonth = sut.GetStats(new LibraryStatsQuery(
            DateRange: StatsDateRange.ForDateRange(new DateTime(2026, 4, 1), new DateTime(2026, 5, 1)),
            LibraryTracks: libraryTracks));

        // Assert: 1 ヶ月未満は MonthlyTrends が空、DailyTrends は算出される
        Assert.Empty(thisWeek.MonthlyTrends);
        Assert.Equal(7, thisWeek.DailyTrends.Count);
        Assert.Empty(recent7d.MonthlyTrends);
        Assert.Equal(7, recent7d.DailyTrends.Count);
        Assert.Empty(twentyDays.MonthlyTrends);
        Assert.Equal(20, twentyDays.DailyTrends.Count);

        // Assert: 1 ヶ月以上は MonthlyTrends が算出される
        Assert.Single(thisMonth.MonthlyTrends);
        Assert.Equal(2, thisMonth.MonthlyTrends[0].PlayCount);
        Assert.Equal(12, thisYear.MonthlyTrends.Count);
        Assert.Equal(12, allTime.MonthlyTrends.Count);
        Assert.Single(exactOneMonth.MonthlyTrends);
    }

    /// <summary>
    /// 経過日数 1 日・複数日・0 再生・旧 TrackStats フォールバックの各パターンで、
    /// 日平均再生時間が経過日数（下限 1 日）で除算されて正確に算出されることを検証します（CN-STAT-004, CN-STAT-INV-001）。
    /// </summary>
    [Fact]
    public void GetStats_経過日数1日と複数日と0再生とフォールバック時_日平均再生時間が正確に算出されること()
    {
        // Arrange（基準日: 2026/05/13 水曜）
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        var trackA = new Track
        {
            FilePath = @"C:\music\avg_a.flac",
            Title = "Avg Song A",
            Artist = "Avg Artist",
            Album = "Avg Album",
            Duration = TimeSpan.FromMinutes(10),
        };
        var libraryTracks = new List<Track> { trackA };

        // Case 1: 当日のみの再生（経過日数 1 日）
        var singleDayData = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                TrackPlayRecord.FromTrack(trackA, new DateTime(2026, 5, 13, 10, 0, 0)),
                TrackPlayRecord.FromTrack(trackA, new DateTime(2026, 5, 13, 15, 0, 0)),
            ]);
        var singleDaySut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(singleDayData), () => now);
        LibraryStatsSnapshot singleDay = singleDaySut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: libraryTracks));

        // Case 2: 複数日期間（今週 5/11〜5/13 の 3 日間経過、累計 20 分 → 日平均 6 分 40 秒）
        LibraryStatsSnapshot thisWeek = singleDaySut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.ThisWeek, LibraryTracks: libraryTracks));

        // Case 3: 4 日間の任意期間（5/10〜5/14 半開区間 = 4 日間、累計 20 分 → 日平均 5 分）
        LibraryStatsSnapshot fourDays = singleDaySut.GetStats(new LibraryStatsQuery(
            DateRange: StatsDateRange.ForDateRange(new DateTime(2026, 5, 10), new DateTime(2026, 5, 14)),
            LibraryTracks: libraryTracks));

        // Case 4: 0 再生期間（4 月）
        LibraryStatsSnapshot emptyMonth = singleDaySut.GetStats(new LibraryStatsQuery(
            DateRange: StatsDateRange.ForSpecificMonth(2026, 4),
            LibraryTracks: libraryTracks));

        // Case 5: PlayEvents 0 件時の TrackStats フォールバック（5/10〜5/13 の 4 日間、累計 40 分 → 日平均 10 分）
        var fallbackData = new ListeningStatsSnapshot(
            [
                new TrackListeningStat(
                    trackA.Id,
                    playCount: 4,
                    totalListeningDuration: TimeSpan.FromMinutes(40),
                    lastPlayedAt: new DateTime(2026, 5, 10, 12, 0, 0)),
            ],
            Array.Empty<TrackPlayRecord>());
        var fallbackSut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(fallbackData), () => now);
        LibraryStatsSnapshot fallback = fallbackSut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: libraryTracks));

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(20), singleDay.Summary.TotalListeningDuration);
        Assert.Equal(TimeSpan.FromMinutes(20), singleDay.Summary.DailyAverageListeningDuration);

        Assert.Equal(TimeSpan.FromMinutes(20), thisWeek.Summary.TotalListeningDuration);
        Assert.Equal(TimeSpan.FromTicks(TimeSpan.FromMinutes(20).Ticks / 3), thisWeek.Summary.DailyAverageListeningDuration);

        Assert.Equal(TimeSpan.FromMinutes(5), fourDays.Summary.DailyAverageListeningDuration);

        Assert.Equal(TimeSpan.Zero, emptyMonth.Summary.TotalListeningDuration);
        Assert.Equal(TimeSpan.Zero, emptyMonth.Summary.DailyAverageListeningDuration);

        Assert.Equal(TimeSpan.FromMinutes(40), fallback.Summary.TotalListeningDuration);
        Assert.Equal(TimeSpan.FromMinutes(10), fallback.Summary.DailyAverageListeningDuration);
    }

    /// <summary>
    /// 曲・アーティスト・アルバムの期間別 TOP N ランキングが、原典要件 CN-STAT-005 のとおり
    /// 累計再生時間降順 → 再生回数降順 → 最終再生日時降順（曲のみ） → 名称昇順（大文字小文字非区別）で決定論的に整列され、
    /// 未再生曲を含まないこと（CN-STAT-INV-004）を検証します。
    /// </summary>
    [Fact]
    public void GetStats_累計再生時間優先および同値タイブレーク時_曲アーティストアルバムが原典基準で決定論的に整列されること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);

        // 1) 累計再生時間優先（10分×1回 > 1分×3回）
        var longOnce = new Track { FilePath = @"C:\m\long.flac", Title = "Long Song", Artist = "Artist Long", Album = "Album Long", Duration = TimeSpan.FromMinutes(10) };
        var shortMany = new Track { FilePath = @"C:\m\short.flac", Title = "Short Song", Artist = "Artist Short", Album = "Album Short", Duration = TimeSpan.FromMinutes(1) };

        // 2) 累計再生時間同値（6分）で再生回数降順（3分×2回 > 6分×1回）
        var tiePlaysHigh = new Track { FilePath = @"C:\m\tie_ph.flac", Title = "Tie Plays High", Artist = "Artist B", Album = "Same Album", AlbumArtist = "Artist B", Duration = TimeSpan.FromMinutes(3) };
        var tiePlaysLow = new Track { FilePath = @"C:\m\tie_pl.flac", Title = "Tie Plays Low", Artist = "Artist A", Album = "Same Album", AlbumArtist = "Artist A", Duration = TimeSpan.FromMinutes(6) };

        // 3) 累計再生時間・再生回数ともに同値（4分×1回）で最終再生日時降順 → 名称昇順
        var tieLater = new Track { FilePath = @"C:\m\tie_later.flac", Title = "Zeta", Artist = "Artist Z", Album = "Album Z", Duration = TimeSpan.FromMinutes(4) };
        var tieSameTimeAlpha = new Track { FilePath = @"C:\m\tie_alpha.flac", Title = "alpha", Artist = "artist c", Album = "album c", Duration = TimeSpan.FromMinutes(4) };
        var tieSameTimeBeta = new Track { FilePath = @"C:\m\tie_beta.flac", Title = "Beta", Artist = "Artist D", Album = "Album D", Duration = TimeSpan.FromMinutes(4) };

        // 4) 未再生曲（ランキングに含まれないこと）
        var unplayed = new Track { FilePath = @"C:\m\unplayed.flac", Title = "Unplayed", Artist = "Ghost Artist", Album = "Ghost Album", Duration = TimeSpan.FromMinutes(20) };

        var libraryTracks = new List<Track>
        {
            longOnce,
            shortMany,
            tiePlaysHigh,
            tiePlaysLow,
            tieLater,
            tieSameTimeAlpha,
            tieSameTimeBeta,
            unplayed,
        };

        DateTime sameTimestamp = new(2026, 5, 13, 12, 0, 0);
        var data = new ListeningStatsSnapshot(
            Array.Empty<TrackListeningStat>(),
            [
                // Short Song: 1分×3回 = 3分
                TrackPlayRecord.FromTrack(shortMany, now.AddHours(-6)),
                TrackPlayRecord.FromTrack(shortMany, now.AddHours(-5)),
                TrackPlayRecord.FromTrack(shortMany, now.AddHours(-4)),
                // Long Song: 10分×1回 = 10分
                TrackPlayRecord.FromTrack(longOnce, now.AddHours(-3)),
                // Tie Plays High: 3分×2回 = 6分
                TrackPlayRecord.FromTrack(tiePlaysHigh, now.AddHours(-3)),
                TrackPlayRecord.FromTrack(tiePlaysHigh, now.AddHours(-2)),
                // Tie Plays Low: 6分×1回 = 6分
                TrackPlayRecord.FromTrack(tiePlaysLow, now.AddHours(-1)),
                // Tie Later: 4分×1回（新しい日時）
                TrackPlayRecord.FromTrack(tieLater, sameTimestamp.AddMinutes(10)),
                // Tie Same Time: 4分×1回（同一日時 → タイトル昇順: alpha < Beta）
                TrackPlayRecord.FromTrack(tieSameTimeBeta, sameTimestamp),
                TrackPlayRecord.FromTrack(tieSameTimeAlpha, sameTimestamp),
            ]);

        var sut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(data), () => now);

        // Act
        LibraryStatsSnapshot snapshot = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: libraryTracks));

        // Assert: 曲ランキング（10分 > 6分[2回] > 6分[1回] > 4分[新] > 4分[alpha] > 4分[Beta] > 3分[3回]）
        Assert.Equal(
            ["Long Song", "Tie Plays High", "Tie Plays Low", "Zeta", "alpha", "Beta", "Short Song"],
            snapshot.TopTracks.Select(t => t.Title).ToArray());
        Assert.DoesNotContain(snapshot.TopTracks, t => t.TrackId == unplayed.Id);

        // Assert: アーティストランキング（10分 > 6分[2回] > 6分[1回] > 4分[名称昇順: artist c < Artist D < Artist Z] > 3分[3回]）
        Assert.Equal(
            ["Artist Long", "Artist B", "Artist A", "artist c", "Artist D", "Artist Z", "Artist Short"],
            snapshot.TopArtists.Select(a => a.ArtistName).ToArray());
        Assert.Equal("Artist Long", snapshot.Summary.TopArtistName);
        Assert.Equal(1, snapshot.Summary.TopArtistPlayCount);

        // Assert: アルバムランキング（10分 > 6分[2回] > 6分[1回] > 4分[名称昇順: album c < Album D < Album Z] > 3分[3回]）
        Assert.Equal(
            ["Album Long", "Same Album", "Same Album", "album c", "Album D", "Album Z", "Album Short"],
            snapshot.TopAlbums.Select(a => a.AlbumTitle).ToArray());
        Assert.Equal("Artist B", snapshot.TopAlbums[1].ArtistName);
        Assert.Equal("Artist A", snapshot.TopAlbums[2].ArtistName);
    }

    /// <summary>
    /// PlayEvents 未記録時の TrackStats フォールバック経路でも、曲・アーティスト・アルバムのすべてが
    /// 累計再生時間降順 → 再生回数降順 → 最終再生日時降順（曲のみ） → 名称昇順で整列され、
    /// 再生回数 0 回の項目が除外されることを検証します（CN-STAT-005, CN-STAT-INV-004）。
    /// </summary>
    [Fact]
    public void GetStats_TrackStatsフォールバック経路時_曲アーティストアルバムが累計再生時間優先で決定論的に整列され0回曲を除外すること()
    {
        // Arrange
        var now = new DateTime(2026, 5, 13, 18, 0, 0);
        var longTrack = new Track { FilePath = @"C:\m\fb_long.flac", Title = "Fallback Long", Artist = "Artist Long", Album = "Album Long", Duration = TimeSpan.FromMinutes(10) };
        var shortTrack = new Track { FilePath = @"C:\m\fb_short.flac", Title = "Fallback Short", Artist = "Artist Short", Album = "Album Short", Duration = TimeSpan.FromMinutes(1) };
        var repLong = new Track { FilePath = @"C:\m\fb_rep_long.flac", Title = "Rep Long", Artist = "Artist Multi", Album = "Album Multi", Duration = TimeSpan.FromMinutes(5) };
        var repShort = new Track { FilePath = @"C:\m\fb_rep_short.flac", Title = "Rep Short", Artist = "Artist Multi", Album = "Album Multi", Duration = TimeSpan.FromMinutes(1) };
        var zeroPlay = new Track { FilePath = @"C:\m\fb_zero.flac", Title = "Zero Play", Artist = "Artist Zero", Album = "Album Zero", Duration = TimeSpan.FromMinutes(30) };

        var libraryTracks = new List<Track> { longTrack, shortTrack, repLong, repShort, zeroPlay };
        var legacyData = new ListeningStatsSnapshot(
            [
                new TrackListeningStat(shortTrack.Id, playCount: 3, totalListeningDuration: TimeSpan.FromMinutes(3), lastPlayedAt: now.AddMinutes(-10)),
                new TrackListeningStat(longTrack.Id, playCount: 1, totalListeningDuration: TimeSpan.FromMinutes(10), lastPlayedAt: now.AddHours(-2)),
                // 同一アーティスト・アルバム内: repLong（5分×1回）vs repShort（1分×4回=4分）→ 合計9分・5回、代表曲は repLong
                new TrackListeningStat(repShort.Id, playCount: 4, totalListeningDuration: TimeSpan.FromMinutes(4), lastPlayedAt: now.AddMinutes(-5)),
                new TrackListeningStat(repLong.Id, playCount: 1, totalListeningDuration: TimeSpan.FromMinutes(5), lastPlayedAt: now.AddHours(-1)),
                // 再生回数 0 回（除外対象）
                new TrackListeningStat(zeroPlay.Id, playCount: 0, totalListeningDuration: TimeSpan.Zero, lastPlayedAt: DateTime.MinValue),
            ],
            Array.Empty<TrackPlayRecord>());

        var sut = new LibraryStatsApplicationService(new InMemoryListeningStatsRepository(legacyData), () => now);

        // Act
        LibraryStatsSnapshot snapshot = sut.GetStats(new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: libraryTracks));

        // Assert: 0 回曲は除外
        Assert.Equal(4, snapshot.TopTracks.Count);
        Assert.DoesNotContain(snapshot.TopTracks, t => t.TrackId == zeroPlay.Id);
        Assert.DoesNotContain(snapshot.TopArtists, a => a.ArtistName == "Artist Zero");
        Assert.DoesNotContain(snapshot.TopAlbums, a => a.AlbumTitle == "Album Zero");

        // Assert: 曲ランキング（10分 > 5分 > 4分 > 3分）
        Assert.Equal(
            ["Fallback Long", "Rep Long", "Rep Short", "Fallback Short"],
            snapshot.TopTracks.Select(t => t.Title).ToArray());

        // Assert: アーティスト・アルバムランキング（10分 > 9分 > 3分）および代表曲選定（repLong）
        Assert.Equal(["Artist Long", "Artist Multi", "Artist Short"], snapshot.TopArtists.Select(a => a.ArtistName).ToArray());
        Assert.Equal(repLong.Id, snapshot.TopArtists[1].RepresentativeTrackId);
        Assert.Equal(["Album Long", "Album Multi", "Album Short"], snapshot.TopAlbums.Select(a => a.AlbumTitle).ToArray());
        Assert.Equal(repLong.Id, snapshot.TopAlbums[1].RepresentativeTrackId);
        Assert.Equal("Artist Long", snapshot.Summary.TopArtistName);
    }
}
