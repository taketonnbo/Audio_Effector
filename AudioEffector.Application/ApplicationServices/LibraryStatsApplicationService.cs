using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// ライブラリ全体のリスニング統計（KPI サマリ・曲/アーティスト/アルバム TOP 10・日別/月別推移・時間帯/曜日別傾向）を集計するアプリケーションサービス
/// </summary>
public sealed class LibraryStatsApplicationService
{
    /// <summary>
    /// 各ランキングの既定表示件数（TOP 10）
    /// </summary>
    public const int DefaultTopCount = 10;

    private const int MaxDailyTrendBuckets = 31;
    private const int DefaultRecentDailyDays = 14;
    private const int DefaultRecentMonthlyMonths = 12;
    private const int MaxMonthlyTrendBuckets = 24;
    private const string UnknownTitleName = "Unknown Track";
    private const string UnknownArtistName = "Unknown Artist";
    private const string UnknownAlbumName = "Unknown Album";

    private static readonly DayOfWeek[] OrderedDaysOfWeek =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
        DayOfWeek.Saturday,
        DayOfWeek.Sunday,
    ];

    private readonly IListeningStatsRepository _repository;
    private readonly ITrackRepository? _trackRepository;
    private readonly Func<DateTime> _clock;

    /// <summary>
    /// <see cref="LibraryStatsApplicationService"/> を初期化します
    /// </summary>
    /// <param name="repository">リスニング統計リポジトリ</param>
    /// <param name="clock">現在時刻プロバイダ（省略時は <see cref="DateTime.Now"/>）</param>
    /// <param name="trackRepository">楽曲メタデータ解決用のトラックリポジトリ（任意）</param>
    public LibraryStatsApplicationService(
        IListeningStatsRepository repository,
        Func<DateTime>? clock = null,
        ITrackRepository? trackRepository = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _clock = clock ?? (() => DateTime.Now);
        _trackRepository = trackRepository;
    }

    /// <summary>
    /// 指定された集計条件（期間プリセットまたは任意期間範囲・上限件数・ライブラリ楽曲一覧）に対するライブラリ全体のリスニング統計を集計します
    /// </summary>
    /// <param name="query">集計条件クエリ（省略時は全期間・既定件数で集計）</param>
    /// <returns>集計結果スナップショット</returns>
    public LibraryStatsSnapshot GetStats(LibraryStatsQuery? query = null)
    {
        LibraryStatsQuery effectiveQuery = query ?? new LibraryStatsQuery();
        DateTime now = _clock();
        StatsDateRange dateRange = effectiveQuery.DateRange
            ?? StatsDateRange.FromPeriodFilter(effectiveQuery.PeriodFilter ?? StatsPeriodFilter.AllTime, now);
        return GetStatsForRangeCore(dateRange, effectiveQuery.TopCount, effectiveQuery.LibraryTracks, now);
    }

    private LibraryStatsSnapshot GetStatsForRangeCore(
        StatsDateRange dateRange,
        int topCount,
        IReadOnlyCollection<Track>? libraryTracks,
        DateTime now)
    {
        int effectiveTopCount = Math.Max(0, topCount);
        IReadOnlyList<TrackPlayRecord> playRecords = LoadPlayRecordsSafe(dateRange);
        Dictionary<TrackId, Track> libraryTrackMap = BuildLibraryTrackMap(libraryTracks);

        List<TrackPlayRecord> filteredEvents = playRecords
            .Where(ev => dateRange.Contains(ev.PlayedAt))
            .ToList();

        if (filteredEvents.Count > 0)
        {
            if (filteredEvents.Any(ev => !libraryTrackMap.ContainsKey(ev.TrackId)))
            {
                SupplementTrackMapFromRepository(libraryTrackMap);
            }
        }

        IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity> resolvedAlbumIdentities = filteredEvents.Count > 0
            ? ResolveAlbumIdentities(libraryTrackMap)
            : new Dictionary<TrackId, ResolvedAlbumIdentity>();

        List<NormalizedPlayRecord> records = filteredEvents
            .Select(ev => NormalizePlayEvent(ev, libraryTrackMap, resolvedAlbumIdentities))
            .ToList();

        // 全期間かつ再生記録が未記録の旧データのみ存在する場合の安全なフォールバック
        if (records.Count == 0 && dateRange.IsUnbounded)
        {
            IReadOnlyList<TrackListeningStat> trackStats = LoadTrackStatsSafe();
            List<TrackListeningStat> positiveStats = trackStats
                .Where(stat => stat.PlayCount > 0)
                .ToList();
            if (positiveStats.Count > 0)
            {
                if (positiveStats.Any(stat => !libraryTrackMap.ContainsKey(stat.TrackId)))
                {
                    SupplementTrackMapFromRepository(libraryTrackMap);
                }

                IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity> fallbackAlbumIdentities = ResolveAlbumIdentities(libraryTrackMap);
                return BuildFallbackSnapshotFromTrackStats(dateRange, positiveStats, libraryTrackMap, fallbackAlbumIdentities, effectiveTopCount, now);
            }
        }

        List<RankedTrackStat> topTracks = BuildTopTracks(records, effectiveTopCount);
        List<RankedArtistStat> rankedArtistsForSummary = BuildTopArtists(records, Math.Max(1, effectiveTopCount));
        List<RankedArtistStat> topArtists = effectiveTopCount > 0
            ? rankedArtistsForSummary.Take(effectiveTopCount).ToList()
            : new List<RankedArtistStat>();
        List<RankedAlbumStat> topAlbums = BuildTopAlbums(records, effectiveTopCount);
        LibraryStatsSummary summary = BuildSummary(records, dateRange, now, rankedArtistsForSummary);
        List<ListeningTrendPoint> dailyTrends = BuildDailyTrends(records, dateRange, now);
        List<ListeningTrendPoint> monthlyTrends = BuildMonthlyTrends(records, dateRange, now);
        ListeningHabitDistribution habits = BuildHabits(records);

        return new LibraryStatsSnapshot(
            dateRange,
            summary,
            topTracks,
            topArtists,
            topAlbums,
            dailyTrends,
            monthlyTrends,
            habits);
    }

    private IReadOnlyList<TrackPlayRecord> LoadPlayRecordsSafe(StatsDateRange dateRange)
    {
        try
        {
            return _repository.GetPlayRecordsAsync(dateRange).GetAwaiter().GetResult()
                ?? Array.Empty<TrackPlayRecord>();
        }
        catch (Exception ex) when (IsStorageUnavailable(ex))
        {
            Trace.TraceWarning($"ライブラリ全体リスニング統計の再生履歴読み込みに失敗しました: {ex.Message}");
            return Array.Empty<TrackPlayRecord>();
        }
    }

    private IReadOnlyList<TrackListeningStat> LoadTrackStatsSafe()
    {
        try
        {
            return _repository.GetAllTrackStatsAsync().GetAwaiter().GetResult()
                ?? Array.Empty<TrackListeningStat>();
        }
        catch (Exception ex) when (IsStorageUnavailable(ex))
        {
            Trace.TraceWarning($"ライブラリ全体リスニング統計の楽曲統計読み込みに失敗しました: {ex.Message}");
            return Array.Empty<TrackListeningStat>();
        }
    }

    private IReadOnlyCollection<Track>? LoadTracksFromRepositorySafe()
    {
        if (_trackRepository == null)
        {
            return null;
        }

        try
        {
            return _trackRepository.GetAllAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex) when (IsStorageUnavailable(ex))
        {
            Trace.TraceWarning($"統計用トラックメタデータの読み込みに失敗しました: {ex.Message}");
            return null;
        }
    }

    private void SupplementTrackMapFromRepository(Dictionary<TrackId, Track> libraryTrackMap)
    {
        IReadOnlyCollection<Track>? repositoryTracks = LoadTracksFromRepositorySafe();
        if (repositoryTracks == null)
        {
            return;
        }

        foreach (Track track in repositoryTracks)
        {
            if (track != null && track.Id.Value != Guid.Empty)
            {
                libraryTrackMap.TryAdd(track.Id, track);
            }
        }
    }

    private static Dictionary<TrackId, Track> BuildLibraryTrackMap(IReadOnlyCollection<Track>? libraryTracks)
    {
        var map = new Dictionary<TrackId, Track>();
        if (libraryTracks == null)
        {
            return map;
        }

        foreach (Track track in libraryTracks)
        {
            if (track != null && track.Id.Value != Guid.Empty)
            {
                map.TryAdd(track.Id, track);
            }
        }

        return map;
    }

    private static IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity> ResolveAlbumIdentities(
        Dictionary<TrackId, Track> libraryTrackMap)
    {
        if (libraryTrackMap.Count == 0)
        {
            return new Dictionary<TrackId, ResolvedAlbumIdentity>();
        }

        return AlbumGroupingResolver.Resolve(libraryTrackMap.Values.ToList());
    }

    private static (string AlbumArtist, AlbumGroupKey AlbumKey) ResolveAlbumGrouping(
        TrackId trackId,
        Track? libraryTrack,
        string album,
        string artist,
        IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity> resolvedAlbumIdentities)
    {
        if (resolvedAlbumIdentities.TryGetValue(trackId, out ResolvedAlbumIdentity identity))
        {
            string albumArtist = ChooseNonEmpty(identity.AlbumArtist, libraryTrack?.AlbumArtist, artist);
            return (albumArtist, AlbumGroupKey.FromResolved(identity.AlbumId, album, albumArtist));
        }

        string fallbackAlbumArtist = ChooseNonEmpty(libraryTrack?.AlbumArtist, artist, UnknownArtistName);
        return (fallbackAlbumArtist, AlbumGroupKey.FromFallback(album, fallbackAlbumArtist));
    }

    private static NormalizedPlayRecord NormalizePlayEvent(
        TrackPlayRecord ev,
        Dictionary<TrackId, Track> libraryTrackMap,
        IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity> resolvedAlbumIdentities)
    {
        libraryTrackMap.TryGetValue(ev.TrackId, out Track? libraryTrack);

        AudioPath filePath = libraryTrack?.FilePath ?? AudioPath.Empty;
        string title = ChooseNonEmpty(libraryTrack?.Title, null, UnknownTitleName);
        string artist = ChooseNonEmpty(libraryTrack?.Artist, null, UnknownArtistName);
        string album = ChooseNonEmpty(libraryTrack?.Album, null, UnknownAlbumName);
        (string albumArtist, AlbumGroupKey albumKey) = ResolveAlbumGrouping(
            ev.TrackId,
            libraryTrack,
            album,
            artist,
            resolvedAlbumIdentities);
        TimeSpan duration = ev.PlayedDuration > TimeSpan.Zero
            ? ev.PlayedDuration
            : (libraryTrack != null && libraryTrack.Duration > TimeSpan.Zero ? libraryTrack.Duration : TimeSpan.Zero);

        return new NormalizedPlayRecord(ev.PlayedAt, ev.TrackId, filePath, title, artist, album, albumArtist, albumKey, duration);
    }

    private static LibraryStatsSnapshot BuildFallbackSnapshotFromTrackStats(
        StatsDateRange dateRange,
        List<TrackListeningStat> positiveStats,
        Dictionary<TrackId, Track> libraryTrackMap,
        IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity> resolvedAlbumIdentities,
        int topCount,
        DateTime now)
    {
        var normalizedStats = positiveStats.Select(stat =>
        {
            libraryTrackMap.TryGetValue(stat.TrackId, out Track? libraryTrack);
            AudioPath filePath = libraryTrack?.FilePath ?? AudioPath.Empty;
            string title = ChooseNonEmpty(libraryTrack?.Title, null, UnknownTitleName);
            string artist = ChooseNonEmpty(libraryTrack?.Artist, null, UnknownArtistName);
            string album = ChooseNonEmpty(libraryTrack?.Album, null, UnknownAlbumName);
            (string albumArtist, AlbumGroupKey albumKey) = ResolveAlbumGrouping(
                stat.TrackId,
                libraryTrack,
                album,
                artist,
                resolvedAlbumIdentities);
            return (stat.TrackId, FilePath: filePath, Title: title, Artist: artist, Album: album, AlbumArtist: albumArtist, AlbumKey: albumKey, stat.PlayCount, stat.TotalListeningDuration, stat.LastPlayedAt);
        }).ToList();

        var orderedTracks = normalizedStats
            .OrderByDescending(x => x.TotalListeningDuration)
            .ThenByDescending(x => x.PlayCount)
            .ThenByDescending(x => x.LastPlayedAt)
            .ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.TrackId.Value)
            .Take(topCount)
            .ToList();

        var topTracks = orderedTracks
            .Select((item, idx) => new RankedTrackStat(
                idx + 1,
                item.TrackId,
                item.FilePath,
                item.Title,
                item.Artist,
                item.Album,
                item.PlayCount,
                item.TotalListeningDuration,
                item.LastPlayedAt))
            .ToList();

        var artistGroups = normalizedStats
            .GroupBy(x => x.Artist, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var bestTrack = g
                    .OrderByDescending(x => x.TotalListeningDuration)
                    .ThenByDescending(x => x.PlayCount)
                    .ThenByDescending(x => x.LastPlayedAt)
                    .ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(x => x.TrackId.Value)
                    .First();
                return new
                {
                    ArtistName = bestTrack.Artist,
                    PlayCount = g.Sum(x => x.PlayCount),
                    TotalDuration = SumDurations(g.Select(x => x.TotalListeningDuration)),
                    UniqueTrackCount = g.Count(),
                    RepresentativeTrackId = bestTrack.TrackId,
                };
            })
            .OrderByDescending(x => x.TotalDuration)
            .ThenByDescending(x => x.PlayCount)
            .ThenBy(x => x.ArtistName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var topArtists = artistGroups
            .Take(topCount)
            .Select((item, idx) => new RankedArtistStat(
                idx + 1,
                item.ArtistName,
                item.PlayCount,
                item.TotalDuration,
                item.UniqueTrackCount,
                item.RepresentativeTrackId))
            .ToList();

        var albumGroups = normalizedStats
            .GroupBy(x => x.AlbumKey)
            .Select(g =>
            {
                var bestTrack = g
                    .OrderByDescending(x => x.TotalListeningDuration)
                    .ThenByDescending(x => x.PlayCount)
                    .ThenByDescending(x => x.LastPlayedAt)
                    .ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(x => x.TrackId.Value)
                    .First();
                return new
                {
                    AlbumTitle = bestTrack.Album,
                    ArtistName = bestTrack.AlbumArtist,
                    PlayCount = g.Sum(x => x.PlayCount),
                    TotalDuration = SumDurations(g.Select(x => x.TotalListeningDuration)),
                    UniqueTrackCount = g.Count(),
                    RepresentativeTrackId = bestTrack.TrackId,
                };
            })
            .OrderByDescending(x => x.TotalDuration)
            .ThenByDescending(x => x.PlayCount)
            .ThenBy(x => x.AlbumTitle, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.ArtistName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var topAlbums = albumGroups
            .Take(topCount)
            .Select((item, idx) => new RankedAlbumStat(
                idx + 1,
                item.AlbumTitle,
                item.ArtistName,
                item.PlayCount,
                item.TotalDuration,
                item.UniqueTrackCount,
                item.RepresentativeTrackId))
            .ToList();

        int totalPlays = normalizedStats.Sum(x => x.PlayCount);
        TimeSpan totalDuration = SumDurations(normalizedStats.Select(x => x.TotalListeningDuration));
        var validDates = normalizedStats
            .Where(x => x.LastPlayedAt != DateTime.MinValue)
            .Select(x => x.LastPlayedAt.Date)
            .ToList();
        int elapsedDays = validDates.Count > 0
            ? Math.Max(1, (MaxDate(now.Date, validDates.Max()) - validDates.Min()).Days + 1)
            : 1;

        TimeSpan dailyAverageListeningDuration = totalDuration > TimeSpan.Zero
            ? TimeSpan.FromTicks(totalDuration.Ticks / elapsedDays)
            : TimeSpan.Zero;

        var summary = new LibraryStatsSummary(
            totalPlays,
            dailyAverageListeningDuration,
            totalDuration,
            normalizedStats.Count,
            artistGroups.Count,
            albumGroups.Count,
            artistGroups.Count > 0 ? artistGroups[0].ArtistName : string.Empty,
            artistGroups.Count > 0 ? artistGroups[0].PlayCount : 0);

        return new LibraryStatsSnapshot(
            dateRange,
            summary,
            topTracks,
            topArtists,
            topAlbums,
            BuildDailyTrends(Array.Empty<NormalizedPlayRecord>(), dateRange, now),
            BuildMonthlyTrends(Array.Empty<NormalizedPlayRecord>(), dateRange, now),
            BuildHabits(Array.Empty<NormalizedPlayRecord>()));
    }

    private static List<RankedTrackStat> BuildTopTracks(
        IReadOnlyList<NormalizedPlayRecord> records,
        int topCount)
    {
        if (records.Count == 0 || topCount <= 0)
        {
            return new List<RankedTrackStat>();
        }

        var grouped = records
            .GroupBy(r => r.TrackId)
            .Select(g =>
            {
                NormalizedPlayRecord latest = g.OrderByDescending(r => r.PlayedAt).First();
                return new
                {
                    latest.TrackId,
                    latest.FilePath,
                    latest.Title,
                    latest.Artist,
                    latest.Album,
                    PlayCount = g.Count(),
                    TotalDuration = SumDurations(g.Select(r => r.Duration)),
                    LastPlayedAt = latest.PlayedAt,
                };
            })
            .OrderByDescending(x => x.TotalDuration)
            .ThenByDescending(x => x.PlayCount)
            .ThenByDescending(x => x.LastPlayedAt)
            .ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.TrackId.Value)
            .Take(topCount)
            .ToList();

        return grouped
            .Select((item, idx) => new RankedTrackStat(
                idx + 1,
                item.TrackId,
                item.FilePath,
                item.Title,
                item.Artist,
                item.Album,
                item.PlayCount,
                item.TotalDuration,
                item.LastPlayedAt))
            .ToList();
    }

    private static List<RankedArtistStat> BuildTopArtists(
        IReadOnlyList<NormalizedPlayRecord> records,
        int topCount)
    {
        if (records.Count == 0 || topCount <= 0)
        {
            return new List<RankedArtistStat>();
        }

        var grouped = records
            .GroupBy(r => r.Artist, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var repTrack = g
                    .GroupBy(r => r.TrackId)
                    .Select(tg => new
                    {
                        TrackId = tg.Key,
                        TotalDuration = SumDurations(tg.Select(r => r.Duration)),
                        Count = tg.Count(),
                        Latest = tg.Max(r => r.PlayedAt),
                    })
                    .OrderByDescending(x => x.TotalDuration)
                    .ThenByDescending(x => x.Count)
                    .ThenByDescending(x => x.Latest)
                    .ThenBy(x => x.TrackId.Value)
                    .First();

                string displayArtist = g.OrderByDescending(r => r.PlayedAt).First().Artist;
                return new
                {
                    ArtistName = displayArtist,
                    PlayCount = g.Count(),
                    TotalDuration = SumDurations(g.Select(r => r.Duration)),
                    UniqueTrackCount = g.Select(r => r.TrackId).Distinct().Count(),
                    RepresentativeTrackId = repTrack.TrackId,
                };
            })
            .OrderByDescending(x => x.TotalDuration)
            .ThenByDescending(x => x.PlayCount)
            .ThenBy(x => x.ArtistName, StringComparer.OrdinalIgnoreCase)
            .Take(topCount)
            .ToList();

        return grouped
            .Select((item, idx) => new RankedArtistStat(
                idx + 1,
                item.ArtistName,
                item.PlayCount,
                item.TotalDuration,
                item.UniqueTrackCount,
                item.RepresentativeTrackId))
            .ToList();
    }

    private static List<RankedAlbumStat> BuildTopAlbums(
        IReadOnlyList<NormalizedPlayRecord> records,
        int topCount)
    {
        if (records.Count == 0 || topCount <= 0)
        {
            return new List<RankedAlbumStat>();
        }

        var grouped = records
            .GroupBy(r => r.AlbumKey)
            .Select(g =>
            {
                var repTrack = g
                    .GroupBy(r => r.TrackId)
                    .Select(tg => new
                    {
                        TrackId = tg.Key,
                        TotalDuration = SumDurations(tg.Select(r => r.Duration)),
                        Count = tg.Count(),
                        Latest = tg.Max(r => r.PlayedAt),
                    })
                    .OrderByDescending(x => x.TotalDuration)
                    .ThenByDescending(x => x.Count)
                    .ThenByDescending(x => x.Latest)
                    .ThenBy(x => x.TrackId.Value)
                    .First();

                NormalizedPlayRecord latest = g.OrderByDescending(r => r.PlayedAt).First();
                return new
                {
                    AlbumTitle = latest.Album,
                    ArtistName = latest.AlbumArtist,
                    PlayCount = g.Count(),
                    TotalDuration = SumDurations(g.Select(r => r.Duration)),
                    UniqueTrackCount = g.Select(r => r.TrackId).Distinct().Count(),
                    RepresentativeTrackId = repTrack.TrackId,
                };
            })
            .OrderByDescending(x => x.TotalDuration)
            .ThenByDescending(x => x.PlayCount)
            .ThenBy(x => x.AlbumTitle, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.ArtistName, StringComparer.OrdinalIgnoreCase)
            .Take(topCount)
            .ToList();

        return grouped
            .Select((item, idx) => new RankedAlbumStat(
                idx + 1,
                item.AlbumTitle,
                item.ArtistName,
                item.PlayCount,
                item.TotalDuration,
                item.UniqueTrackCount,
                item.RepresentativeTrackId))
            .ToList();
    }

    private static LibraryStatsSummary BuildSummary(
        IReadOnlyList<NormalizedPlayRecord> records,
        StatsDateRange dateRange,
        DateTime now,
        List<RankedArtistStat> topArtists)
    {
        if (records.Count == 0)
        {
            return LibraryStatsSummary.Empty;
        }

        int totalPlays = records.Count;
        TimeSpan totalDuration = SumDurations(records.Select(r => r.Duration));
        int uniqueTracks = records.Select(r => r.TrackId).Distinct().Count();
        int uniqueArtists = records.Select(r => r.Artist).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        int uniqueAlbums = records.Select(r => r.AlbumKey).Distinct().Count();

        int elapsedDays = CalculateElapsedDays(records, dateRange, now);
        TimeSpan dailyAverageListeningDuration = totalDuration > TimeSpan.Zero
            ? TimeSpan.FromTicks(totalDuration.Ticks / elapsedDays)
            : TimeSpan.Zero;

        string topArtistName = topArtists.Count > 0 ? topArtists[0].ArtistName : string.Empty;
        int topArtistPlayCount = topArtists.Count > 0 ? topArtists[0].PlayCount : 0;

        return new LibraryStatsSummary(
            totalPlays,
            dailyAverageListeningDuration,
            totalDuration,
            uniqueTracks,
            uniqueArtists,
            uniqueAlbums,
            topArtistName,
            topArtistPlayCount);
    }

    private static int CalculateElapsedDays(
        IReadOnlyList<NormalizedPlayRecord> records,
        StatsDateRange dateRange,
        DateTime now)
    {
        DateTime todayEndExclusive = now.Date.AddDays(1);

        if (dateRange.StartInclusive.HasValue && dateRange.EndExclusive.HasValue)
        {
            DateTime effectiveEnd = dateRange.EndExclusive.Value < todayEndExclusive
                ? dateRange.EndExclusive.Value
                : todayEndExclusive;

            if (effectiveEnd <= dateRange.StartInclusive.Value)
            {
                return 1;
            }

            return Math.Max(1, (int)Math.Ceiling((effectiveEnd - dateRange.StartInclusive.Value).TotalDays));
        }

        DateTime earliestDate = dateRange.StartInclusive?.Date ?? records.Min(r => r.PlayedAt.Date);
        DateTime latestRecordDate = records.Max(r => r.PlayedAt.Date);
        DateTime latestDate = dateRange.EndExclusive.HasValue
            ? dateRange.EndExclusive.Value.AddTicks(-1).Date
            : MaxDate(now.Date, latestRecordDate);

        if (latestDate < earliestDate)
        {
            return 1;
        }

        return Math.Max(1, (latestDate - earliestDate).Days + 1);
    }

    private static List<ListeningTrendPoint> BuildDailyTrends(
        IReadOnlyList<NormalizedPlayRecord> records,
        StatsDateRange dateRange,
        DateTime now)
    {
        DateTime endDateInclusive;
        DateTime startDateInclusive;

        if (dateRange.StartInclusive.HasValue && dateRange.EndExclusive.HasValue)
        {
            DateTime rangeStart = dateRange.StartInclusive.Value.Date;
            DateTime rangeEnd = dateRange.EndExclusive.Value.AddTicks(-1).Date;
            int totalRangeDays = (rangeEnd - rangeStart).Days + 1;

            if (totalRangeDays <= MaxDailyTrendBuckets)
            {
                startDateInclusive = rangeStart;
                endDateInclusive = rangeEnd;
            }
            else
            {
                DateTime anchorEnd = now.Date < rangeEnd ? MaxDate(rangeStart, now.Date) : rangeEnd;
                endDateInclusive = anchorEnd;
                startDateInclusive = MaxDate(rangeStart, anchorEnd.AddDays(-(DefaultRecentDailyDays - 1)));
            }
        }
        else if (dateRange.EndExclusive.HasValue)
        {
            DateTime rangeEnd = dateRange.EndExclusive.Value.AddTicks(-1).Date;
            endDateInclusive = rangeEnd;
            if (records.Count > 0)
            {
                DateTime earliestRecordDate = records.Min(r => r.PlayedAt.Date);
                DateTime windowStart = endDateInclusive.AddDays(-(DefaultRecentDailyDays - 1));
                startDateInclusive = earliestRecordDate > windowStart ? earliestRecordDate : windowStart;
            }
            else
            {
                startDateInclusive = endDateInclusive.AddDays(-(DefaultRecentDailyDays - 1));
            }
        }
        else if (dateRange.StartInclusive.HasValue)
        {
            DateTime rangeStart = dateRange.StartInclusive.Value.Date;
            DateTime latestCandidate = records.Count > 0
                ? MaxDate(now.Date, records.Max(r => r.PlayedAt.Date))
                : now.Date;
            endDateInclusive = MaxDate(rangeStart, latestCandidate);
            int totalRangeDays = (endDateInclusive - rangeStart).Days + 1;
            startDateInclusive = totalRangeDays <= MaxDailyTrendBuckets
                ? rangeStart
                : MaxDate(rangeStart, endDateInclusive.AddDays(-(DefaultRecentDailyDays - 1)));
        }
        else if (records.Count > 0)
        {
            DateTime latestRecordDate = records.Max(r => r.PlayedAt.Date);
            endDateInclusive = MaxDate(now.Date, latestRecordDate);
            DateTime earliestRecordDate = records.Min(r => r.PlayedAt.Date);
            DateTime windowStart = endDateInclusive.AddDays(-(DefaultRecentDailyDays - 1));
            startDateInclusive = earliestRecordDate > windowStart ? earliestRecordDate : windowStart;
        }
        else
        {
            endDateInclusive = now.Date;
            startDateInclusive = endDateInclusive.AddDays(-(DefaultRecentDailyDays - 1));
        }

        var bucketMap = records
            .GroupBy(r => r.PlayedAt.Date)
            .ToDictionary(
                g => g.Key,
                g => (Count: g.Count(), Duration: SumDurations(g.Select(r => r.Duration))));

        var rawBuckets = new List<(DateTime Date, int Count, TimeSpan Duration)>();
        for (DateTime day = startDateInclusive; day <= endDateInclusive; day = day.AddDays(1))
        {
            bucketMap.TryGetValue(day, out var metrics);
            rawBuckets.Add((day, metrics.Count, metrics.Duration));
        }

        return rawBuckets
            .Select(b => new ListeningTrendPoint(
                b.Date,
                b.Count,
                b.Duration))
            .ToList();
    }

    private static List<ListeningTrendPoint> BuildMonthlyTrends(
        IReadOnlyList<NormalizedPlayRecord> records,
        StatsDateRange dateRange,
        DateTime now)
    {
        if (!dateRange.SupportsMonthlyTrend)
        {
            return new List<ListeningTrendPoint>();
        }

        DateTime startMonth;
        DateTime endMonth;

        if (dateRange.StartInclusive.HasValue && dateRange.EndExclusive.HasValue)
        {
            startMonth = new DateTime(dateRange.StartInclusive.Value.Year, dateRange.StartInclusive.Value.Month, 1);
            DateTime rangeEnd = dateRange.EndExclusive.Value.AddTicks(-1);
            endMonth = new DateTime(rangeEnd.Year, rangeEnd.Month, 1);

            int monthsSpan = ((endMonth.Year - startMonth.Year) * 12) + (endMonth.Month - startMonth.Month) + 1;
            if (monthsSpan > MaxMonthlyTrendBuckets)
            {
                startMonth = endMonth.AddMonths(-(MaxMonthlyTrendBuckets - 1));
            }
        }
        else if (dateRange.EndExclusive.HasValue)
        {
            DateTime rangeEnd = dateRange.EndExclusive.Value.AddTicks(-1);
            endMonth = new DateTime(rangeEnd.Year, rangeEnd.Month, 1);
            startMonth = endMonth.AddMonths(-(DefaultRecentMonthlyMonths - 1));
        }
        else if (dateRange.StartInclusive.HasValue)
        {
            startMonth = new DateTime(dateRange.StartInclusive.Value.Year, dateRange.StartInclusive.Value.Month, 1);
            DateTime latest = records.Count > 0
                ? MaxDate(now.Date, records.Max(r => r.PlayedAt.Date))
                : now.Date;
            DateTime candidateEnd = new DateTime(latest.Year, latest.Month, 1);
            endMonth = candidateEnd >= startMonth ? candidateEnd : startMonth;

            int monthsSpan = ((endMonth.Year - startMonth.Year) * 12) + (endMonth.Month - startMonth.Month) + 1;
            if (monthsSpan > MaxMonthlyTrendBuckets)
            {
                startMonth = endMonth.AddMonths(-(MaxMonthlyTrendBuckets - 1));
            }
        }
        else if (records.Count > 0)
        {
            DateTime latest = MaxDate(now.Date, records.Max(r => r.PlayedAt.Date));
            endMonth = new DateTime(latest.Year, latest.Month, 1);
            startMonth = endMonth.AddMonths(-(DefaultRecentMonthlyMonths - 1));
        }
        else
        {
            endMonth = new DateTime(now.Year, now.Month, 1);
            startMonth = endMonth.AddMonths(-(DefaultRecentMonthlyMonths - 1));
        }

        var bucketMap = records
            .GroupBy(r => new DateTime(r.PlayedAt.Year, r.PlayedAt.Month, 1))
            .ToDictionary(
                g => g.Key,
                g => (Count: g.Count(), Duration: SumDurations(g.Select(r => r.Duration))));

        var rawBuckets = new List<(DateTime MonthStart, int Count, TimeSpan Duration)>();
        for (DateTime m = startMonth; m <= endMonth; m = m.AddMonths(1))
        {
            bucketMap.TryGetValue(m, out var metrics);
            rawBuckets.Add((m, metrics.Count, metrics.Duration));
        }

        return rawBuckets
            .Select(b => new ListeningTrendPoint(
                b.MonthStart,
                b.Count,
                b.Duration))
            .ToList();
    }

    private static ListeningHabitDistribution BuildHabits(IReadOnlyList<NormalizedPlayRecord> records)
    {
        var hourlyCounts = new int[24];
        var hourlyDurations = new TimeSpan[24];
        var dowCounts = new int[7];
        var dowDurations = new TimeSpan[7];

        foreach (NormalizedPlayRecord record in records)
        {
            int hour = record.PlayedAt.Hour;
            hourlyCounts[hour]++;
            hourlyDurations[hour] += record.Duration;

            int dowIdx = ((int)record.PlayedAt.DayOfWeek + 6) % 7;
            dowCounts[dowIdx]++;
            dowDurations[dowIdx] += record.Duration;
        }

        int maxHourly = hourlyCounts.Max();
        int? peakHour = maxHourly > 0 ? Array.IndexOf(hourlyCounts, maxHourly) : null;
        var hourlyBuckets = new List<ListeningHabitBucket>(24);
        for (int hour = 0; hour < 24; hour++)
        {
            hourlyBuckets.Add(new ListeningHabitBucket(
                hour,
                hourlyCounts[hour],
                hourlyDurations[hour],
                peakHour.HasValue && peakHour.Value == hour));
        }

        int maxDow = dowCounts.Max();
        int peakDowIdx = maxDow > 0 ? Array.IndexOf(dowCounts, maxDow) : -1;
        DayOfWeek? peakDayOfWeek = peakDowIdx >= 0 ? OrderedDaysOfWeek[peakDowIdx] : null;
        var dowBuckets = new List<ListeningHabitBucket>(7);
        for (int i = 0; i < OrderedDaysOfWeek.Length; i++)
        {
            dowBuckets.Add(new ListeningHabitBucket(
                i,
                dowCounts[i],
                dowDurations[i],
                peakDowIdx == i));
        }

        return new ListeningHabitDistribution(
            hourlyBuckets,
            dowBuckets,
            peakHour,
            maxHourly,
            peakDayOfWeek,
            maxDow);
    }

    private static TimeSpan SumDurations(IEnumerable<TimeSpan> durations)
    {
        long ticks = 0;
        foreach (TimeSpan d in durations)
        {
            if (d > TimeSpan.Zero)
            {
                ticks += d.Ticks;
            }
        }

        return TimeSpan.FromTicks(ticks);
    }

    private static DateTime MaxDate(DateTime left, DateTime right) => left >= right ? left : right;

    private static string ChooseNonEmpty(string? preferred, string? secondary, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            return preferred.Trim();
        }

        if (!string.IsNullOrWhiteSpace(secondary))
        {
            return secondary.Trim();
        }

        return fallback;
    }

    private static bool IsStorageUnavailable(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or TimeoutException or JsonException or OverflowException;

    private readonly record struct NormalizedPlayRecord(
        DateTime PlayedAt,
        TrackId TrackId,
        AudioPath FilePath,
        string Title,
        string Artist,
        string Album,
        string AlbumArtist,
        AlbumGroupKey AlbumKey,
        TimeSpan Duration);

    private readonly struct AlbumGroupKey : IEquatable<AlbumGroupKey>
    {
        public AlbumId? AlbumId { get; }

        public string Album { get; }

        public string Artist { get; }

        private AlbumGroupKey(AlbumId? albumId, string album, string artist)
        {
            AlbumId = albumId;
            Album = album ?? UnknownAlbumName;
            Artist = artist ?? UnknownArtistName;
        }

        public static AlbumGroupKey FromResolved(AlbumId albumId, string album, string albumArtist)
            => new(albumId, album, albumArtist);

        public static AlbumGroupKey FromFallback(string album, string artist)
            => new(null, album, artist);

        public bool Equals(AlbumGroupKey other)
        {
            if (AlbumId.HasValue || other.AlbumId.HasValue)
            {
                return AlbumId.HasValue && other.AlbumId.HasValue && AlbumId.Value == other.AlbumId.Value;
            }

            return string.Equals(Album, other.Album, StringComparison.OrdinalIgnoreCase)
                && string.Equals(Artist, other.Artist, StringComparison.OrdinalIgnoreCase);
        }

        public override bool Equals(object? obj) => obj is AlbumGroupKey other && Equals(other);

        public override int GetHashCode()
        {
            if (AlbumId.HasValue)
            {
                return HashCode.Combine(true, AlbumId.Value);
            }

            var hash = default(HashCode);
            hash.Add(false);
            hash.Add(Album, StringComparer.OrdinalIgnoreCase);
            hash.Add(Artist, StringComparer.OrdinalIgnoreCase);
            return hash.ToHashCode();
        }
    }
}
