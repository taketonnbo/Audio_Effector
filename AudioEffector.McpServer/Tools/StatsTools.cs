using System.ComponentModel;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.McpServer.Dtos;
using AudioEffector.McpServer.Protocol;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AudioEffector.McpServer.Tools;

/// <summary>
/// リスニング統計・よく聴く曲ランキング・ライブラリ全体統計を読み取り専用で提供する MCP ツール群です。
/// </summary>
[McpServerToolType]
public sealed class StatsTools
{
    /// <summary>
    /// <c>get_top_played_tracks</c> の <c>limit</c> 既定値。
    /// </summary>
    public const int DEFAULT_TOP_LIMIT = 20;

    /// <summary>
    /// <c>get_top_played_tracks</c> の <c>limit</c> 下限値。
    /// </summary>
    public const int MIN_TOP_LIMIT = 1;

    /// <summary>
    /// <c>get_top_played_tracks</c> の <c>limit</c> 上限値。
    /// </summary>
    public const int MAX_TOP_LIMIT = 100;

    /// <summary>
    /// <c>get_library_stats</c> の全期間プリセット名。
    /// </summary>
    public const string RANGE_ALL = "all";

    /// <summary>
    /// <c>get_library_stats</c> の直近 7 日間プリセット名。
    /// </summary>
    public const string RANGE_7D = "7d";

    /// <summary>
    /// <c>get_library_stats</c> の直近 30 日間プリセット名。
    /// </summary>
    public const string RANGE_30D = "30d";

    /// <summary>
    /// <c>get_library_stats</c> の直近 90 日間プリセット名。
    /// </summary>
    public const string RANGE_90D = "90d";

    /// <summary>
    /// <c>get_library_stats</c> の直近 365 日間プリセット名。
    /// </summary>
    public const string RANGE_365D = "365d";

    /// <summary>
    /// <c>get_library_stats</c> の今週プリセット名。
    /// </summary>
    public const string RANGE_THIS_WEEK = "this_week";

    /// <summary>
    /// <c>get_library_stats</c> の今月プリセット名。
    /// </summary>
    public const string RANGE_THIS_MONTH = "this_month";

    /// <summary>
    /// <c>get_library_stats</c> の今年プリセット名。
    /// </summary>
    public const string RANGE_THIS_YEAR = "this_year";

    private const string SCOPE_OVERALL = "overall";
    private const string SCOPE_TRACK = "track";
    private const string SCOPE_ALBUM = "album";
    private const int MAX_RECENT_TRACKS_SUMMARY = 10;
    private const string UNKNOWN_GENRE = "Unknown Genre";
    private const string UNKNOWN_FORMAT = "Unknown";

    private static readonly string[] AllowedRanges =
    [
        RANGE_ALL,
        RANGE_7D,
        RANGE_30D,
        RANGE_90D,
        RANGE_365D,
        RANGE_THIS_WEEK,
        RANGE_THIS_MONTH,
        RANGE_THIS_YEAR,
    ];

    private readonly ListeningStatsApplicationService _listeningStatsService;
    private readonly LibraryStatsApplicationService _libraryStatsService;
    private readonly LibraryApplicationService _libraryService;
    private readonly ITrackRepository _trackRepository;
    private readonly ILogger<StatsTools> _logger;
    private readonly Func<DateTime> _clock;

    /// <summary>
    /// <see cref="StatsTools"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="listeningStatsService">楽曲別リスニング統計アプリケーションサービス。</param>
    /// <param name="libraryStatsService">ライブラリ全体リスニング統計アプリケーションサービス。</param>
    /// <param name="libraryService">楽曲ライブラリアプリケーションサービス。</param>
    /// <param name="trackRepository">楽曲トラックリポジトリ。</param>
    /// <param name="logger">診断ロガー。</param>
    [ActivatorUtilitiesConstructor]
    public StatsTools(
        ListeningStatsApplicationService listeningStatsService,
        LibraryStatsApplicationService libraryStatsService,
        LibraryApplicationService libraryService,
        ITrackRepository trackRepository,
        ILogger<StatsTools> logger)
        : this(listeningStatsService, libraryStatsService, libraryService, trackRepository, logger, clock: null)
    {
    }

    /// <summary>
    /// 時刻プロバイダを差し替え可能な内部コンストラクタ（単体テスト用）。
    /// </summary>
    /// <param name="listeningStatsService">楽曲別リスニング統計アプリケーションサービス。</param>
    /// <param name="libraryStatsService">ライブラリ全体リスニング統計アプリケーションサービス。</param>
    /// <param name="libraryService">楽曲ライブラリアプリケーションサービス。</param>
    /// <param name="trackRepository">楽曲トラックリポジトリ。</param>
    /// <param name="logger">診断ロガー。</param>
    /// <param name="clock">現在時刻プロバイダ（省略時は <see cref="DateTime.Now"/>）。</param>
    internal StatsTools(
        ListeningStatsApplicationService listeningStatsService,
        LibraryStatsApplicationService libraryStatsService,
        LibraryApplicationService libraryService,
        ITrackRepository trackRepository,
        ILogger<StatsTools> logger,
        Func<DateTime>? clock)
    {
        ArgumentNullException.ThrowIfNull(listeningStatsService);
        ArgumentNullException.ThrowIfNull(libraryStatsService);
        ArgumentNullException.ThrowIfNull(libraryService);
        ArgumentNullException.ThrowIfNull(trackRepository);
        ArgumentNullException.ThrowIfNull(logger);

        _listeningStatsService = listeningStatsService;
        _libraryStatsService = libraryStatsService;
        _libraryService = libraryService;
        _trackRepository = trackRepository;
        _logger = logger;
        _clock = clock ?? (() => DateTime.Now);
    }

    /// <summary>
    /// 特定トラックまたはライブラリ全体のリスニング統計（再生回数・累計再生時間・最終再生日時等）を読み取り専用で取得します。
    /// </summary>
    /// <param name="trackId">対象楽曲のトラック ID（GUID 文字列、省略可。<paramref name="filePath"/> と併用時は <paramref name="trackId"/> 優先）。</param>
    /// <param name="filePath">対象楽曲の音声ファイル絶対パス（省略可）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>対象トラックまたは全体のリスニング統計を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "get_listening_stats")]
    [Description("特定トラック（trackId 優先、または filePath）の再生回数・累計再生時間・最終再生日時を取得します。両方を省略した場合は全体のリスニング統計サマリ（総再生回数・記録済み曲数・直近再生トラック概要）を返却します。Audio Effector 本体が未起動の状態でも利用でき、最新の統計データが反映されます。")]
    public async Task<CallToolResult> GetListeningStatsAsync(
        [Description("対象楽曲のトラック ID（GUID 文字列、省略可。filePath と両方指定時は trackId を優先）")] string? trackId = null,
        [Description("対象楽曲の音声ファイル絶対パス（省略可）")] string? filePath = null,
        CancellationToken cancellationToken = default)
    {
        bool hasTrackId = !string.IsNullOrWhiteSpace(trackId);
        bool hasFilePath = !string.IsNullOrWhiteSpace(filePath);

        if (hasTrackId)
        {
            if (!Guid.TryParse(trackId!.Trim(), out Guid parsedGuid) || parsedGuid == Guid.Empty)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "trackId には有効な GUID 文字列を指定してください。",
                    new { parameter = "trackId" });
            }

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                Track? track = await _trackRepository
                    .GetByIdAsync(TrackId.From(parsedGuid), cancellationToken)
                    .ConfigureAwait(false);

                if (track is null)
                {
                    return McpResponseFormatter.Error(
                        McpErrorCodes.NOT_FOUND,
                        "指定されたトラックがライブラリに見つかりません。",
                        new { parameter = "trackId" });
                }

                return BuildSingleTrackStatsResponse(track);
            }
            catch (Exception ex)
            {
                return McpResponseFormatter.FromException(ex, _logger);
            }
        }

        if (hasFilePath)
        {
            string trimmedPath = filePath!.Trim();
            if (!Path.IsPathFullyQualified(trimmedPath))
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "filePath には絶対パスを指定してください。",
                    new { parameter = "filePath" });
            }

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                Track? track = await _trackRepository
                    .GetByPathAsync(AudioPath.Create(trimmedPath), cancellationToken)
                    .ConfigureAwait(false);

                if (track is null)
                {
                    return McpResponseFormatter.Error(
                        McpErrorCodes.NOT_FOUND,
                        "指定されたファイルパスのトラックがライブラリに見つかりません。",
                        new { parameter = "filePath" });
                }

                return BuildSingleTrackStatsResponse(track);
            }
            catch (Exception ex)
            {
                return McpResponseFormatter.FromException(ex, _logger);
            }
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            ListeningStatsSnapshot snapshot = _listeningStatsService.GetAllStatsSnapshot();
            IReadOnlyList<Track> allTracks = await _trackRepository
                .GetAllAsync(cancellationToken)
                .ConfigureAwait(false)
                ?? Array.Empty<Track>();

            Dictionary<TrackId, Track> trackById = BuildTrackByIdMap(allTracks);

            List<TrackListeningStat> positiveStats = snapshot.TrackStats
                .Where(stat => stat.PlayCount > 0)
                .ToList();

            int totalPlayCount = positiveStats.Sum(stat => stat.PlayCount);
            TimeSpan totalListeningDuration = SumDurations(positiveStats.Select(stat => stat.TotalListeningDuration));
            DateTime? latestPlayedAt = positiveStats
                .Where(stat => stat.LastPlayedAt != DateTime.MinValue)
                .Select(stat => (DateTime?)stat.LastPlayedAt)
                .OrderByDescending(dt => dt)
                .FirstOrDefault();

            List<TrackListeningStatDto> recentTracks = positiveStats
                .Where(stat => stat.LastPlayedAt != DateTime.MinValue)
                .OrderByDescending(stat => stat.LastPlayedAt)
                .ThenByDescending(stat => stat.PlayCount)
                .ThenBy(stat => trackById.TryGetValue(stat.TrackId, out Track? t) ? t.Title : string.Empty, StringComparer.OrdinalIgnoreCase)
                .Take(MAX_RECENT_TRACKS_SUMMARY)
                .Select(stat => ToTrackListeningStatDto(stat, trackById))
                .ToList();

            var summary = new OverallListeningStatsSummaryDto(
                TotalPlayCount: totalPlayCount,
                TotalListeningSeconds: Math.Round(totalListeningDuration.TotalSeconds, 3),
                TotalListeningDurationString: StatsDtoFormatting.FormatDuration(totalListeningDuration),
                RecordedTrackCount: positiveStats.Count,
                PlayEventCount: snapshot.PlayRecords.Count,
                LastPlayedAt: latestPlayedAt,
                RecentTracks: recentTracks);

            var response = new GetListeningStatsResponse(
                Scope: SCOPE_OVERALL,
                Summary: summary);

            return McpResponseFormatter.Success(response);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 累計再生回数降順でよく聴く曲ランキングを取得します。任意でアルバム ID による絞り込みが可能です。
    /// </summary>
    /// <param name="limit">取得件数上限（1〜100、既定値: 20）。</param>
    /// <param name="albumId">絞り込み対象アルバムの ID（GUID 文字列、省略時はライブラリ全体を対象）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>各曲の <c>trackId</c>・メタデータ・再生回数を含むランキング統一 JSON 応答。</returns>
    [McpServerTool(Name = "get_top_played_tracks")]
    [Description("累計再生回数降順でよく聴く曲ランキングを取得します。albumId を指定すると該当アルバム内のランキングへ絞り込めます。各アイテムに trackId を含み、play_track / enqueue_tracks / create_playlist へそのまま連携できます。Audio Effector 本体が未起動の状態でも利用できます。")]
    public async Task<CallToolResult> GetTopPlayedTracksAsync(
        [Description("取得件数上限（1〜100、既定値: 20）")] int limit = DEFAULT_TOP_LIMIT,
        [Description("絞り込み対象アルバムの ID（GUID 文字列、省略時はライブラリ全体を対象）")] string? albumId = null,
        CancellationToken cancellationToken = default)
    {
        if (limit < MIN_TOP_LIMIT || limit > MAX_TOP_LIMIT)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                $"limit は {MIN_TOP_LIMIT}〜{MAX_TOP_LIMIT} の範囲で指定してください。",
                new
                {
                    parameter = "limit",
                    min = MIN_TOP_LIMIT,
                    max = MAX_TOP_LIMIT,
                });
        }

        AlbumId? parsedAlbumId = null;
        if (!string.IsNullOrWhiteSpace(albumId))
        {
            if (!Guid.TryParse(albumId.Trim(), out Guid parsedGuid) || parsedGuid == Guid.Empty)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "albumId には有効な GUID 文字列を指定してください。",
                    new { parameter = "albumId" });
            }

            parsedAlbumId = AlbumId.From(parsedGuid);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<TrackListeningStat> rankedStats;
            Dictionary<TrackId, Track> trackById;
            string scope;
            Guid? responseAlbumId = null;
            string? responseAlbumName = null;

            if (parsedAlbumId.HasValue)
            {
                Album? album = await _libraryService
                    .GetAlbumByIdAsync(parsedAlbumId.Value, cancellationToken)
                    .ConfigureAwait(false);

                if (album is null)
                {
                    return McpResponseFormatter.Error(
                        McpErrorCodes.NOT_FOUND,
                        "指定されたアルバムがライブラリに見つかりません。",
                        new { parameter = "albumId" });
                }

                List<TrackId> albumTrackIds = album.Tracks
                    .Select(t => t.Id)
                    .ToList();

                rankedStats = _listeningStatsService.GetTopPlayedTracksForAlbum(
                    albumTrackIds,
                    limit);

                trackById = BuildTrackByIdMap(album.Tracks);
                scope = SCOPE_ALBUM;
                responseAlbumId = album.Id.Value;
                responseAlbumName = album.Name;
            }
            else
            {
                rankedStats = _listeningStatsService.GetTopPlayedTracks(limit);
                IReadOnlyList<Track> allTracks = await _trackRepository
                    .GetAllAsync(cancellationToken)
                    .ConfigureAwait(false)
                    ?? Array.Empty<Track>();

                trackById = BuildTrackByIdMap(allTracks);
                scope = SCOPE_OVERALL;
            }

            var topDtos = rankedStats
                .Select((stat, index) =>
                {
                    trackById.TryGetValue(stat.TrackId, out Track? libraryTrack);
                    return new TopPlayedTrackDto(
                        Rank: index + 1,
                        TrackId: stat.TrackId.Value,
                        Title: ResolveMetadata(libraryTrack?.Title, "Unknown Track"),
                        Artist: ResolveMetadata(libraryTrack?.Artist, "Unknown Artist"),
                        Album: ResolveMetadata(libraryTrack?.Album, "Unknown Album"),
                        FilePath: libraryTrack?.FilePath.Value ?? string.Empty,
                        PlayCount: stat.PlayCount,
                        TotalListeningSeconds: Math.Round(stat.TotalListeningDuration.TotalSeconds, 3),
                        TotalListeningDurationString: StatsDtoFormatting.FormatDuration(stat.TotalListeningDuration),
                        LastPlayedAt: StatsDtoFormatting.NormalizeTimestamp(stat.LastPlayedAt));
                })
                .ToList();

            var response = new GetTopPlayedTracksResponse(
                Scope: scope,
                AlbumId: responseAlbumId,
                AlbumName: responseAlbumName,
                Limit: limit,
                Count: topDtos.Count,
                Tracks: topDtos);

            return McpResponseFormatter.Success(response);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// ライブラリ全体の構成（総曲数・総アルバム数・総アーティスト数・ジャンル分布・音質分布）と指定期間のリスニング統計を取得します。
    /// </summary>
    /// <param name="range">集計期間プリセット（<c>all</c> / <c>7d</c> / <c>30d</c> / <c>90d</c> / <c>365d</c> / <c>this_week</c> / <c>this_month</c> / <c>this_year</c>、既定値: <c>all</c>）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>ライブラリ構成および期間別リスニング統計を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "get_library_stats")]
    [Description("ライブラリ全体の構成（総曲数・総アルバム数・総アーティスト数・総再生時間・ジャンル分布・ハイレゾ/ロスレス比率・フォーマット分布）と、指定期間（all / 7d / 30d / 90d / 365d / this_week / this_month / this_year）のリスニング統計サマリ・ランキング・聴取傾向を取得します。Audio Effector 本体が未起動の状態でも利用できます。")]
    public async Task<CallToolResult> GetLibraryStatsAsync(
        [Description("集計期間プリセット（all / 7d / 30d / 90d / 365d / this_week / this_month / this_year、既定値: all）")] string range = RANGE_ALL,
        CancellationToken cancellationToken = default)
    {
        DateTime now = _clock();
        if (!TryParseRange(range, now, out string canonicalRange, out StatsPeriodFilter? periodFilter, out StatsDateRange dateRange, out CallToolResult? rangeError))
        {
            return rangeError!;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<Track> allTracks = await _trackRepository
                .GetAvailableAsync(cancellationToken)
                .ConfigureAwait(false)
                ?? Array.Empty<Track>();

            if (allTracks.Count > 0)
            {
                IReadOnlyList<FavoriteTrackEntry> favoriteEntries = (await _libraryService
                    .GetFavoritesAsync(includeTracks: false, cancellationToken)
                    .ConfigureAwait(false)).Entries;
                LibraryTrackStateHelper.ApplyFavorites(favoriteEntries, allTracks);
                AlbumGroupingResolver.ResolveAndApply(allTracks);
            }

            LibraryStatsSnapshot snapshot = _libraryStatsService.GetStats(
                new LibraryStatsQuery(
                    PeriodFilter: periodFilter,
                    DateRange: dateRange,
                    TopCount: LibraryStatsApplicationService.DefaultTopCount,
                    LibraryTracks: allTracks));

            Dictionary<TrackId, Track> trackById = BuildTrackByIdMap(allTracks);
            LibraryCompositionDto libraryComposition = BuildLibraryComposition(allTracks);
            PeriodListeningStatsDto periodListening = BuildPeriodListeningStats(snapshot, trackById);

            var response = new GetLibraryStatsResponse(
                Range: canonicalRange,
                StartInclusive: snapshot.DateRange.StartInclusive,
                EndExclusive: snapshot.DateRange.EndExclusive,
                Library: libraryComposition,
                Listening: periodListening);

            return McpResponseFormatter.Success(response);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    private CallToolResult BuildSingleTrackStatsResponse(Track track)
    {
        TrackListeningStat? stat = _listeningStatsService.GetTrackStat(track.Id);
        TimeSpan totalListening = stat?.TotalListeningDuration ?? TimeSpan.Zero;
        var trackDto = new TrackListeningStatDto(
            TrackId: track.Id.Value,
            Title: track.Title,
            Artist: track.Artist,
            Album: track.Album,
            FilePath: track.FilePath,
            PlayCount: stat?.PlayCount ?? 0,
            TotalListeningSeconds: Math.Round(totalListening.TotalSeconds, 3),
            TotalListeningDurationString: StatsDtoFormatting.FormatDuration(totalListening),
            LastPlayedAt: stat is not null ? StatsDtoFormatting.NormalizeTimestamp(stat.LastPlayedAt) : null);

        var response = new GetListeningStatsResponse(
            Scope: SCOPE_TRACK,
            Track: trackDto);

        return McpResponseFormatter.Success(response);
    }

    private static bool TryParseRange(
        string? rawRange,
        DateTime now,
        out string canonicalRange,
        out StatsPeriodFilter? periodFilter,
        out StatsDateRange dateRange,
        out CallToolResult? errorResult)
    {
        canonicalRange = RANGE_ALL;
        periodFilter = null;
        dateRange = StatsDateRange.AllTime;
        errorResult = null;

        if (string.IsNullOrWhiteSpace(rawRange))
        {
            errorResult = McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "range には有効な期間プリセット（all / 7d / 30d / 90d / 365d / this_week / this_month / this_year）を指定してください。",
                new { parameter = "range", allowed = AllowedRanges });
            return false;
        }

        string normalized = rawRange.Trim().ToLowerInvariant();
        DateTime today = now.Date;
        DateTime tomorrow = today.AddDays(1);

        switch (normalized)
        {
            case RANGE_ALL:
                canonicalRange = RANGE_ALL;
                periodFilter = StatsPeriodFilter.AllTime;
                dateRange = StatsDateRange.AllTime;
                return true;
            case RANGE_7D:
                canonicalRange = RANGE_7D;
                dateRange = StatsDateRange.ForDateRange(today.AddDays(-6), tomorrow);
                return true;
            case RANGE_30D:
                canonicalRange = RANGE_30D;
                dateRange = StatsDateRange.ForDateRange(today.AddDays(-29), tomorrow);
                return true;
            case RANGE_90D:
                canonicalRange = RANGE_90D;
                dateRange = StatsDateRange.ForDateRange(today.AddDays(-89), tomorrow);
                return true;
            case RANGE_365D:
                canonicalRange = RANGE_365D;
                dateRange = StatsDateRange.ForDateRange(today.AddDays(-364), tomorrow);
                return true;
            case RANGE_THIS_WEEK:
                canonicalRange = RANGE_THIS_WEEK;
                periodFilter = StatsPeriodFilter.ThisWeek;
                dateRange = StatsDateRange.FromPeriodFilter(StatsPeriodFilter.ThisWeek, now);
                return true;
            case RANGE_THIS_MONTH:
                canonicalRange = RANGE_THIS_MONTH;
                periodFilter = StatsPeriodFilter.ThisMonth;
                dateRange = StatsDateRange.FromPeriodFilter(StatsPeriodFilter.ThisMonth, now);
                return true;
            case RANGE_THIS_YEAR:
                canonicalRange = RANGE_THIS_YEAR;
                periodFilter = StatsPeriodFilter.ThisYear;
                dateRange = StatsDateRange.FromPeriodFilter(StatsPeriodFilter.ThisYear, now);
                return true;
            default:
                errorResult = McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    $"range '{rawRange.Trim()}' は無効です。all / 7d / 30d / 90d / 365d / this_week / this_month / this_year のいずれかを指定してください。",
                    new { parameter = "range", allowed = AllowedRanges });
                return false;
        }
    }

    private static LibraryCompositionDto BuildLibraryComposition(IReadOnlyList<Track> allTracks)
    {
        int totalTrackCount = allTracks.Count;
        if (totalTrackCount == 0)
        {
            return new LibraryCompositionDto(
                TotalTrackCount: 0,
                TotalAlbumCount: 0,
                TotalArtistCount: 0,
                FavoriteTrackCount: 0,
                TotalDurationSeconds: 0,
                TotalDurationString: "00:00",
                QualityDistribution: new AudioQualityDistributionDto(0, 0, 0, 0.0, 0.0),
                GenreDistribution: Array.Empty<GenreDistributionItemDto>(),
                FormatDistribution: Array.Empty<FormatDistributionItemDto>());
        }

        int totalAlbumCount = allTracks.Select(t => t.AlbumId).Distinct().Count();
        int totalArtistCount = allTracks
            .Select(t => string.IsNullOrWhiteSpace(t.Artist) ? "Unknown Artist" : t.Artist.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        int favoriteTrackCount = allTracks.Count(t => t.IsFavorite);
        TimeSpan totalDuration = SumDurations(allTracks.Select(t => t.Duration));

        int hiResCount = allTracks.Count(t => t.IsHiRes);
        int losslessOnlyCount = allTracks.Count(t => !t.IsHiRes && t.IsLossless);
        int standardCount = totalTrackCount - hiResCount - losslessOnlyCount;
        double hiResRatio = CalculatePercent(hiResCount, totalTrackCount);
        double losslessOrHigherRatio = CalculatePercent(hiResCount + losslessOnlyCount, totalTrackCount);

        var qualityDistribution = new AudioQualityDistributionDto(
            HiResTrackCount: hiResCount,
            LosslessTrackCount: losslessOnlyCount,
            StandardTrackCount: standardCount,
            HiResRatioPercent: hiResRatio,
            LosslessOrHigherRatioPercent: losslessOrHigherRatio);

        var genreDistribution = allTracks
            .GroupBy(
                t => string.IsNullOrWhiteSpace(t.Genre) ? UNKNOWN_GENRE : t.Genre.Trim(),
                StringComparer.OrdinalIgnoreCase)
            .Select(g => new GenreDistributionItemDto(
                Genre: g.First().Genre is { Length: > 0 } firstGenre && !string.IsNullOrWhiteSpace(firstGenre)
                    ? firstGenre.Trim()
                    : UNKNOWN_GENRE,
                TrackCount: g.Count(),
                RatioPercent: CalculatePercent(g.Count(), totalTrackCount)))
            .OrderByDescending(item => item.TrackCount)
            .ThenBy(item => item.Genre, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var formatDistribution = allTracks
            .GroupBy(
                t => string.IsNullOrWhiteSpace(t.Format) ? UNKNOWN_FORMAT : t.Format.Trim().ToUpperInvariant(),
                StringComparer.OrdinalIgnoreCase)
            .Select(g => new FormatDistributionItemDto(
                Format: g.Key,
                TrackCount: g.Count(),
                RatioPercent: CalculatePercent(g.Count(), totalTrackCount)))
            .OrderByDescending(item => item.TrackCount)
            .ThenBy(item => item.Format, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new LibraryCompositionDto(
            TotalTrackCount: totalTrackCount,
            TotalAlbumCount: totalAlbumCount,
            TotalArtistCount: totalArtistCount,
            FavoriteTrackCount: favoriteTrackCount,
            TotalDurationSeconds: Math.Round(totalDuration.TotalSeconds, 3),
            TotalDurationString: StatsDtoFormatting.FormatDuration(totalDuration),
            QualityDistribution: qualityDistribution,
            GenreDistribution: genreDistribution,
            FormatDistribution: formatDistribution);
    }

    private static PeriodListeningStatsDto BuildPeriodListeningStats(
        LibraryStatsSnapshot snapshot,
        Dictionary<TrackId, Track> trackById)
    {
        LibraryStatsSummary summary = snapshot.Summary;
        ListeningHabitDistribution habits = snapshot.Habits;

        long maxTrackDurationTicks = snapshot.TopTracks.Count > 0 ? snapshot.TopTracks.Max(item => item.TotalListeningDuration.Ticks) : 0L;
        int maxTrackPlays = snapshot.TopTracks.Count > 0 ? snapshot.TopTracks.Max(item => item.PlayCount) : 0;
        var topTracks = snapshot.TopTracks
            .Select(item =>
            {
                trackById.TryGetValue(item.TrackId, out Track? libraryTrack);
                return new RankedTrackStatDto(
                    Rank: item.Rank,
                    TrackId: item.TrackId.Value,
                    Title: item.Title,
                    Artist: item.Artist,
                    Album: item.Album,
                    FilePath: libraryTrack?.FilePath.Value ?? item.FilePath.Value,
                    PlayCount: item.PlayCount,
                    TotalListeningSeconds: Math.Round(item.TotalListeningDuration.TotalSeconds, 3),
                    TotalListeningDurationString: StatsDtoFormatting.FormatDuration(item.TotalListeningDuration),
                    LastPlayedAt: StatsDtoFormatting.NormalizeTimestamp(item.LastPlayedAt),
                    RatioPercent: CalculateRankingRatioPercent(item.TotalListeningDuration, maxTrackDurationTicks, item.PlayCount, maxTrackPlays));
            })
            .ToList();

        long maxArtistDurationTicks = snapshot.TopArtists.Count > 0 ? snapshot.TopArtists.Max(item => item.TotalListeningDuration.Ticks) : 0L;
        int maxArtistPlays = snapshot.TopArtists.Count > 0 ? snapshot.TopArtists.Max(item => item.PlayCount) : 0;
        var topArtists = snapshot.TopArtists
            .Select(item => new RankedArtistStatDto(
                Rank: item.Rank,
                ArtistName: item.ArtistName,
                PlayCount: item.PlayCount,
                TotalListeningSeconds: Math.Round(item.TotalListeningDuration.TotalSeconds, 3),
                TotalListeningDurationString: StatsDtoFormatting.FormatDuration(item.TotalListeningDuration),
                UniqueTrackCount: item.UniqueTrackCount,
                RatioPercent: CalculateRankingRatioPercent(item.TotalListeningDuration, maxArtistDurationTicks, item.PlayCount, maxArtistPlays)))
            .ToList();

        long maxAlbumDurationTicks = snapshot.TopAlbums.Count > 0 ? snapshot.TopAlbums.Max(item => item.TotalListeningDuration.Ticks) : 0L;
        int maxAlbumPlays = snapshot.TopAlbums.Count > 0 ? snapshot.TopAlbums.Max(item => item.PlayCount) : 0;
        var topAlbums = snapshot.TopAlbums
            .Select(item => new RankedAlbumStatDto(
                Rank: item.Rank,
                AlbumTitle: item.AlbumTitle,
                ArtistName: item.ArtistName,
                PlayCount: item.PlayCount,
                TotalListeningSeconds: Math.Round(item.TotalListeningDuration.TotalSeconds, 3),
                TotalListeningDurationString: StatsDtoFormatting.FormatDuration(item.TotalListeningDuration),
                UniqueTrackCount: item.UniqueTrackCount,
                RatioPercent: CalculateRankingRatioPercent(item.TotalListeningDuration, maxAlbumDurationTicks, item.PlayCount, maxAlbumPlays)))
            .ToList();

        return new PeriodListeningStatsDto(
            HasData: snapshot.HasData,
            TotalPlayCount: summary.TotalPlayCount,
            DailyAverageListeningSeconds: Math.Round(summary.DailyAverageListeningDuration.TotalSeconds, 3),
            DailyAverageListeningDurationString: StatsDtoFormatting.FormatDuration(summary.DailyAverageListeningDuration),
            TotalListeningSeconds: Math.Round(summary.TotalListeningDuration.TotalSeconds, 3),
            TotalListeningDurationString: StatsDtoFormatting.FormatDuration(summary.TotalListeningDuration),
            UniqueTrackCount: summary.UniqueTrackCount,
            UniqueArtistCount: summary.UniqueArtistCount,
            UniqueAlbumCount: summary.UniqueAlbumCount,
            TopArtistName: summary.TopArtistName,
            TopArtistPlayCount: summary.TopArtistPlayCount,
            PeakHour: habits.PeakHour,
            PeakHourPlayCount: habits.PeakHourPlayCount,
            PeakDayOfWeek: habits.PeakDayOfWeek?.ToString(),
            PeakDayOfWeekPlayCount: habits.PeakDayOfWeekPlayCount,
            TopTracks: topTracks,
            TopArtists: topArtists,
            TopAlbums: topAlbums);
    }

    private static TrackListeningStatDto ToTrackListeningStatDto(
        TrackListeningStat stat,
        Dictionary<TrackId, Track> trackById)
    {
        trackById.TryGetValue(stat.TrackId, out Track? libraryTrack);
        return new TrackListeningStatDto(
            TrackId: stat.TrackId.Value,
            Title: ResolveMetadata(libraryTrack?.Title, "Unknown Track"),
            Artist: ResolveMetadata(libraryTrack?.Artist, "Unknown Artist"),
            Album: ResolveMetadata(libraryTrack?.Album, "Unknown Album"),
            FilePath: libraryTrack?.FilePath.Value ?? string.Empty,
            PlayCount: stat.PlayCount,
            TotalListeningSeconds: Math.Round(stat.TotalListeningDuration.TotalSeconds, 3),
            TotalListeningDurationString: StatsDtoFormatting.FormatDuration(stat.TotalListeningDuration),
            LastPlayedAt: StatsDtoFormatting.NormalizeTimestamp(stat.LastPlayedAt));
    }

    private static Dictionary<TrackId, Track> BuildTrackByIdMap(IReadOnlyList<Track> tracks)
    {
        var map = new Dictionary<TrackId, Track>(tracks.Count);
        foreach (Track track in tracks)
        {
            if (track is not null && track.Id.Value != Guid.Empty)
            {
                map.TryAdd(track.Id, track);
            }
        }

        return map;
    }

    private static string ResolveMetadata(string? preferred, string fallback) =>
        !string.IsNullOrWhiteSpace(preferred) ? preferred : fallback;

    private static TimeSpan SumDurations(IEnumerable<TimeSpan> durations)
    {
        long totalTicks = 0;
        foreach (TimeSpan duration in durations)
        {
            if (duration > TimeSpan.Zero)
            {
                totalTicks += duration.Ticks;
            }
        }

        return TimeSpan.FromTicks(totalTicks);
    }

    private static double CalculateRankingRatioPercent(
        TimeSpan duration,
        long maxDurationTicks,
        int playCount,
        int maxPlayCount)
    {
        if (maxDurationTicks > 0)
        {
            return duration.Ticks > 0
                ? Math.Round((double)duration.Ticks / maxDurationTicks * 100.0, 2)
                : 0.0;
        }

        return CalculatePercent(playCount, maxPlayCount);
    }

    private static double CalculatePercent(int count, int total)
    {
        if (total <= 0 || count <= 0)
        {
            return 0.0;
        }

        return Math.Round((double)count / total * 100.0, 2);
    }
}
