using System.ComponentModel;
using System.Text.Json;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.McpServer.Dtos;
using AudioEffector.McpServer.Gateways;
using AudioEffector.McpServer.Protocol;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AudioEffector.McpServer.Resources;

/// <summary>
/// Audio Effector の現在の再生状態・ライブラリ概要・スマートタグクラウド・プレイリスト一覧を読み取り専用 JSON コンテキストとして公開する MCP リソース群です。
/// </summary>
[McpServerResourceType]
public sealed class AudioEffectorResources
{
    /// <summary>
    /// 現在再生中スナップショットリソースの URI。
    /// </summary>
    public const string URI_PLAYBACK_NOW_PLAYING = "audioeffector://playback/now-playing";

    /// <summary>
    /// ライブラリ概要リソースの URI。
    /// </summary>
    public const string URI_LIBRARY_SUMMARY = "audioeffector://library/summary";

    /// <summary>
    /// スマートタグクラウドリソースの URI。
    /// </summary>
    public const string URI_TAGS_CLOUD = "audioeffector://tags/cloud";

    /// <summary>
    /// ユーザー作成プレイリスト一覧リソースの URI。
    /// </summary>
    public const string URI_PLAYLISTS_LIST = "audioeffector://playlists/list";

    /// <summary>
    /// 全リソースで共通使用する JSON MIME タイプ。
    /// </summary>
    public const string JSON_MIME_TYPE = "application/json";

    private const int MAX_TOP_GENRES = 10;
    private const string UNKNOWN_ARTIST = "Unknown Artist";
    private const string UNKNOWN_GENRE = "Unknown Genre";

    private static readonly Action<ILogger, string?, string?, Exception?> LogNowPlayingGatewayFailure =
        LoggerMessage.Define<string?, string?>(
            LogLevel.Warning,
            new EventId(1, nameof(GetNowPlayingAsync)),
            "now-playing リソース取得時にゲートウェイ応答が失敗したため安全な停止スナップショットへフォールバックしました。Code={ErrorCode}, Message={ErrorMessage}");

    private static readonly Action<ILogger, Exception?> LogNowPlayingUnexpectedException =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(2, nameof(GetNowPlayingAsync)),
            "now-playing リソース取得中に予期しない例外が発生したため安全な停止スナップショットへフォールバックしました。");

    private readonly IPlaybackControlGateway _playbackGateway;
    private readonly LibraryApplicationService _libraryService;
    private readonly LibraryStatsApplicationService _libraryStatsService;
    private readonly SmartTagsApplicationService _smartTagsService;
    private readonly PlaylistApplicationService _playlistService;
    private readonly ITrackRepository _trackRepository;
    private readonly ILogger<AudioEffectorResources> _logger;

    /// <summary>
    /// <see cref="AudioEffectorResources"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="playbackGateway">再生制御ゲートウェイ。</param>
    /// <param name="libraryService">楽曲ライブラリアプリケーションサービス。</param>
    /// <param name="libraryStatsService">ライブラリ全体リスニング統計アプリケーションサービス。</param>
    /// <param name="smartTagsService">スマートタグアプリケーションサービス。</param>
    /// <param name="playlistService">プレイリストアプリケーションサービス。</param>
    /// <param name="trackRepository">楽曲トラックリポジトリ。</param>
    /// <param name="logger">診断ロガー。</param>
    public AudioEffectorResources(
        IPlaybackControlGateway playbackGateway,
        LibraryApplicationService libraryService,
        LibraryStatsApplicationService libraryStatsService,
        SmartTagsApplicationService smartTagsService,
        PlaylistApplicationService playlistService,
        ITrackRepository trackRepository,
        ILogger<AudioEffectorResources> logger)
    {
        ArgumentNullException.ThrowIfNull(playbackGateway);
        ArgumentNullException.ThrowIfNull(libraryService);
        ArgumentNullException.ThrowIfNull(libraryStatsService);
        ArgumentNullException.ThrowIfNull(smartTagsService);
        ArgumentNullException.ThrowIfNull(playlistService);
        ArgumentNullException.ThrowIfNull(trackRepository);
        ArgumentNullException.ThrowIfNull(logger);

        _playbackGateway = playbackGateway;
        _libraryService = libraryService;
        _libraryStatsService = libraryStatsService;
        _smartTagsService = smartTagsService;
        _playlistService = playlistService;
        _trackRepository = trackRepository;
        _logger = logger;
    }

    /// <summary>
    /// 起動中の Audio Effector の現在の再生状態・再生中トラック・再生位置・音量・キュー件数を読み取り専用 JSON として返却します。
    /// WPF 本体が未起動の場合はエラー終了させず安全な停止スナップショットを返却します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>現在の再生状態スナップショットを含む JSON リソースコンテンツ。</returns>
    [McpServerResource(
        UriTemplate = URI_PLAYBACK_NOW_PLAYING,
        Name = "now_playing",
        Title = "現在の再生状態",
        MimeType = JSON_MIME_TYPE)]
    [Description("起動中の Audio Effector の現在の再生状態・再生中トラック・再生位置・音量・ミュート状態・キュー件数を JSON で返します。Audio Effector 本体が未起動の場合は appRunning: false の安全なスナップショットを返却します。")]
    public async Task<ResourceContents> GetNowPlayingAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            PlaybackControlResult<PlaybackStateResponse> result = await _playbackGateway
                .GetPlaybackStateAsync(cancellationToken)
                .ConfigureAwait(false);

            NowPlayingResourceDto payload = result.IsSuccess && result.Value is not null
                ? NowPlayingResourceDto.FromPlaybackState(result.Value)
                : NowPlayingResourceDto.AppNotRunning();

            if (!result.IsSuccess && !string.Equals(result.ErrorCode, McpErrorCodes.WPF_APP_NOT_RUNNING, StringComparison.Ordinal))
            {
                LogNowPlayingGatewayFailure(_logger, result.ErrorCode, result.ErrorMessage, null);
            }

            return CreateJsonResource(URI_PLAYBACK_NOW_PLAYING, payload);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogNowPlayingUnexpectedException(_logger, ex);
            return CreateJsonResource(URI_PLAYBACK_NOW_PLAYING, NowPlayingResourceDto.AppNotRunning());
        }
    }

    /// <summary>
    /// 楽曲ライブラリの概要（総曲数・総アルバム数・総アーティスト数・お気に入り件数・音質構成・主要ジャンル・累計再生概要）を読み取り専用 JSON として返却します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>ライブラリ概要を含む JSON リソースコンテンツ。</returns>
    [McpServerResource(
        UriTemplate = URI_LIBRARY_SUMMARY,
        Name = "library_summary",
        Title = "ライブラリ概要",
        MimeType = JSON_MIME_TYPE)]
    [Description("Audio Effector の楽曲ライブラリ概要（総曲数・総アルバム数・アーティスト数・お気に入り件数・主要ジャンル一覧・ハイレゾ/ロスレス曲数・累計再生概要）を JSON で返します。Audio Effector 本体未起動でも利用できます。")]
    public async Task<ResourceContents> GetLibrarySummaryAsync(CancellationToken cancellationToken = default)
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

        LibraryStatsSnapshot statsSnapshot = _libraryStatsService.GetStats(
            new LibraryStatsQuery(
                PeriodFilter: StatsPeriodFilter.AllTime,
                TopCount: LibraryStatsApplicationService.DefaultTopCount,
                LibraryTracks: allTracks));

        LibrarySummaryResourceDto payload = BuildLibrarySummary(allTracks, statsSnapshot);
        return CreateJsonResource(URI_LIBRARY_SUMMARY, payload);
    }

    /// <summary>
    /// ライブラリ全体を対象とした現在のスマートタグ一覧と使用件数を読み取り専用 JSON として返却します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>スマートタグクラウドを含む JSON リソースコンテンツ。</returns>
    [McpServerResource(
        UriTemplate = URI_TAGS_CLOUD,
        Name = "tags_cloud",
        Title = "スマートタグクラウド",
        MimeType = JSON_MIME_TYPE)]
    [Description("ライブラリ全体に登録されているスマートタグ一覧と使用件数（使用件数降順）を JSON で返します。Audio Effector 本体未起動でも利用できます。")]
    public async Task<ResourceContents> GetTagsCloudAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<Track> allTracks = await _trackRepository
            .GetAvailableAsync(cancellationToken)
            .ConfigureAwait(false)
            ?? Array.Empty<Track>();

        IReadOnlyList<TagSummary> summaries = _smartTagsService.GetTagCloud(allTracks);
        List<TagSummaryDto> tagDtos = summaries
            .Select(TagSummaryDto.FromEntity)
            .ToList();

        var payload = new TagCloudResourceDto(
            TotalTagCount: tagDtos.Count,
            Tags: tagDtos);

        return CreateJsonResource(URI_TAGS_CLOUD, payload);
    }

    /// <summary>
    /// ユーザー作成プレイリスト一覧（ID・名称・曲数・作成日時・更新日時）を読み取り専用 JSON として返却します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>ユーザー作成プレイリスト一覧を含む JSON リソースコンテンツ。</returns>
    [McpServerResource(
        UriTemplate = URI_PLAYLISTS_LIST,
        Name = "playlists_list",
        Title = "プレイリスト一覧",
        MimeType = JSON_MIME_TYPE)]
    [Description("ユーザー作成プレイリスト一覧（ID・名称・収録曲数・作成日時・更新日時）を JSON で返します。Audio Effector 本体未起動でも利用できます。")]
    public async Task<ResourceContents> GetPlaylistsListAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<UserPlaylist> allPlaylists = await _playlistService
            .GetAllPlaylistsAsync(cancellationToken)
            .ConfigureAwait(false)
            ?? Array.Empty<UserPlaylist>();

        List<PlaylistSummaryDto> playlistDtos = allPlaylists
            .OrderByDescending(p => p.UpdatedAt)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p => PlaylistSummaryDto.FromEntity(p))
            .ToList();

        var payload = new PlaylistListResourceDto(
            TotalCount: playlistDtos.Count,
            Playlists: playlistDtos);

        return CreateJsonResource(URI_PLAYLISTS_LIST, payload);
    }

    private static TextResourceContents CreateJsonResource<T>(string uri, T payload)
    {
        string json = JsonSerializer.Serialize(payload, McpJsonOptions.Default);
        return new TextResourceContents
        {
            Uri = uri,
            MimeType = JSON_MIME_TYPE,
            Text = json,
        };
    }

    private static LibrarySummaryResourceDto BuildLibrarySummary(
        IReadOnlyList<Track> allTracks,
        LibraryStatsSnapshot statsSnapshot)
    {
        int totalTrackCount = allTracks.Count;
        LibraryStatsSummary listeningSummary = statsSnapshot.Summary;

        if (totalTrackCount == 0)
        {
            return new LibrarySummaryResourceDto(
                TotalTrackCount: 0,
                TotalAlbumCount: 0,
                TotalArtistCount: 0,
                FavoriteTrackCount: 0,
                TotalDurationSeconds: 0.0,
                TotalDurationString: "00:00",
                HiResTrackCount: 0,
                LosslessTrackCount: 0,
                TotalPlayCount: listeningSummary.TotalPlayCount,
                TotalListeningSeconds: Math.Round(listeningSummary.TotalListeningDuration.TotalSeconds, 3),
                TotalListeningDurationString: StatsDtoFormatting.FormatDuration(listeningSummary.TotalListeningDuration),
                TopGenres: Array.Empty<GenreDistributionItemDto>());
        }

        int totalAlbumCount = allTracks.Select(t => t.AlbumId).Distinct().Count();
        int totalArtistCount = allTracks
            .Select(t => string.IsNullOrWhiteSpace(t.Artist) ? UNKNOWN_ARTIST : t.Artist.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        int favoriteTrackCount = allTracks.Count(t => t.IsFavorite);
        TimeSpan totalDuration = SumDurations(allTracks.Select(t => t.Duration));
        int hiResTrackCount = allTracks.Count(t => t.IsHiRes);
        int losslessTrackCount = allTracks.Count(t => !t.IsHiRes && t.IsLossless);

        List<GenreDistributionItemDto> topGenres = allTracks
            .GroupBy(
                t => string.IsNullOrWhiteSpace(t.Genre) ? UNKNOWN_GENRE : t.Genre.Trim(),
                StringComparer.OrdinalIgnoreCase)
            .Select(g => new GenreDistributionItemDto(
                Genre: g.First().Genre is { Length: > 0 } firstGenre && !string.IsNullOrWhiteSpace(firstGenre)
                    ? firstGenre.Trim()
                    : UNKNOWN_GENRE,
                TrackCount: g.Count(),
                RatioPercent: Math.Round((double)g.Count() / totalTrackCount * 100.0, 2)))
            .OrderByDescending(item => item.TrackCount)
            .ThenBy(item => item.Genre, StringComparer.OrdinalIgnoreCase)
            .Take(MAX_TOP_GENRES)
            .ToList();

        return new LibrarySummaryResourceDto(
            TotalTrackCount: totalTrackCount,
            TotalAlbumCount: totalAlbumCount,
            TotalArtistCount: totalArtistCount,
            FavoriteTrackCount: favoriteTrackCount,
            TotalDurationSeconds: Math.Round(totalDuration.TotalSeconds, 3),
            TotalDurationString: StatsDtoFormatting.FormatDuration(totalDuration),
            HiResTrackCount: hiResTrackCount,
            LosslessTrackCount: losslessTrackCount,
            TotalPlayCount: listeningSummary.TotalPlayCount,
            TotalListeningSeconds: Math.Round(listeningSummary.TotalListeningDuration.TotalSeconds, 3),
            TotalListeningDurationString: StatsDtoFormatting.FormatDuration(listeningSummary.TotalListeningDuration),
            TopGenres: topGenres);
    }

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
}
