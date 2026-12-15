using System.ComponentModel;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.McpServer.Dtos;
using AudioEffector.McpServer.Gateways;
using AudioEffector.McpServer.Protocol;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AudioEffector.McpServer.Tools;

/// <summary>
/// スマートタグ（カスタムタグ）の参照・一括付与／削除およびタグ条件からのスマートミックス生成を提供する MCP ツール群です。
/// </summary>
[McpServerToolType]
public sealed class SmartTagTools
{
    /// <summary>
    /// <c>list_tags</c> の <c>limit</c> 下限値。
    /// </summary>
    public const int MIN_TAG_LIMIT = 1;

    /// <summary>
    /// <c>list_tags</c> の <c>limit</c> 上限値。
    /// </summary>
    public const int MAX_TAG_LIMIT = 200;

    /// <summary>
    /// <c>generate_smart_mix</c> の <c>maxTracks</c> 既定値。
    /// </summary>
    public const int DEFAULT_MAX_TRACKS = 30;

    /// <summary>
    /// <c>generate_smart_mix</c> の <c>maxTracks</c> 下限値。
    /// </summary>
    public const int MIN_MAX_TRACKS = 1;

    /// <summary>
    /// <c>generate_smart_mix</c> の <c>maxTracks</c> 上限値。
    /// </summary>
    public const int MAX_MAX_TRACKS = 200;

    /// <summary>
    /// すべての対象タグを満たす一致モード（AND）。
    /// </summary>
    public const string MATCH_MODE_ALL = "all";

    /// <summary>
    /// いずれかの対象タグを満たす一致モード（OR）。
    /// </summary>
    public const string MATCH_MODE_ANY = "any";

    private const string OPERATION_ADD_TAGS = "add_tags";
    private const string OPERATION_REMOVE_TAGS = "remove_tags";

    private static readonly string[] RequiredTrackLookupParameters = ["trackId", "filePath"];
    private static readonly string[] RequiredTrackBatchParameters = ["trackIds", "filePaths"];
    private static readonly string[] AllowedMatchModes = [MATCH_MODE_ALL, MATCH_MODE_ANY];

    private static readonly Action<ILogger, Exception?> LogWpfNotRunningOnPlaylistSyncDelegate =
        LoggerMessage.Define(
            LogLevel.Debug,
            new EventId(3201, "SmartMixPlaylistSyncWpfNotRunning"),
            "Audio Effector 本体が未起動のためスマートミックス保存後のプレイリスト画面同期通知をスキップしました。");

    private static readonly Action<ILogger, string?, Exception?> LogPlaylistSyncFailedDelegate =
        LoggerMessage.Define<string?>(
            LogLevel.Warning,
            new EventId(3202, "SmartMixPlaylistSyncFailed"),
            "スマートミックスのプレイリスト永続化後の WPF 画面同期通知に失敗しました（ErrorCode: {ErrorCode}）。永続化自体は完了しています。");

    private static readonly Action<ILogger, Exception?> LogWpfNotRunningOnSmartTagsSyncDelegate =
        LoggerMessage.Define(
            LogLevel.Debug,
            new EventId(3203, "SmartTagsSyncWpfNotRunning"),
            "Audio Effector 本体が未起動のためスマートタグ画面同期通知をスキップしました。");

    private static readonly Action<ILogger, string?, Exception?> LogSmartTagsSyncFailedDelegate =
        LoggerMessage.Define<string?>(
            LogLevel.Warning,
            new EventId(3204, "SmartTagsSyncFailed"),
            "スマートタグ永続化後の WPF 画面同期通知に失敗しました（ErrorCode: {ErrorCode}）。永続化自体は完了しています。");

    private readonly SmartTagsApplicationService _smartTagsService;
    private readonly ITrackRepository _trackRepository;
    private readonly PlaylistApplicationService _playlistService;
    private readonly ILogger<SmartTagTools> _logger;
    private readonly IPlaybackControlGateway? _playbackGateway;
    private readonly IDataDirectoryProvider? _dataDirectoryProvider;

    /// <summary>
    /// <see cref="SmartTagTools"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="smartTagsService">スマートタグアプリケーションサービス。</param>
    /// <param name="trackRepository">楽曲トラックリポジトリ。</param>
    /// <param name="playlistService">プレイリストアプリケーションサービス。</param>
    /// <param name="logger">診断ロガー。</param>
    /// <param name="playbackGateway">起動中 WPF 本体への IPC 通知用ゲートウェイ（任意）。</param>
    /// <param name="dataDirectoryProvider">データ保存先ディレクトリ解決プロバイダ（カスタム <c>--data-dir</c> 判定用、任意）。</param>
    public SmartTagTools(
        SmartTagsApplicationService smartTagsService,
        ITrackRepository trackRepository,
        PlaylistApplicationService playlistService,
        ILogger<SmartTagTools> logger,
        IPlaybackControlGateway? playbackGateway = null,
        IDataDirectoryProvider? dataDirectoryProvider = null)
    {
        ArgumentNullException.ThrowIfNull(smartTagsService);
        ArgumentNullException.ThrowIfNull(trackRepository);
        ArgumentNullException.ThrowIfNull(playlistService);
        ArgumentNullException.ThrowIfNull(logger);

        _smartTagsService = smartTagsService;
        _trackRepository = trackRepository;
        _playlistService = playlistService;
        _logger = logger;
        _playbackGateway = playbackGateway;
        _dataDirectoryProvider = dataDirectoryProvider;
    }

    /// <summary>
    /// ライブラリ全体を対象としたスマートタグクラウド（タグ名・紐づき曲数）を使用件数降順で取得します。
    /// </summary>
    /// <param name="limit">返却する最大タグ件数（1〜200、省略時は全件返却）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>タグクラウド集計一覧を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "list_tags")]
    [Description("ライブラリ全体を対象としたスマートタグクラウド（タグ名・紐づき曲数）を使用件数降順で取得します。Audio Effector 本体が未起動の状態でも利用できます。")]
    public async Task<CallToolResult> ListTagsAsync(
        [Description("返却する最大タグ件数（1〜200、省略時は全件返却）")] int? limit = null,
        CancellationToken cancellationToken = default)
    {
        if (limit.HasValue && (limit.Value < MIN_TAG_LIMIT || limit.Value > MAX_TAG_LIMIT))
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                $"limit は {MIN_TAG_LIMIT}〜{MAX_TAG_LIMIT} の範囲で指定してください。",
                new
                {
                    parameter = "limit",
                    min = MIN_TAG_LIMIT,
                    max = MAX_TAG_LIMIT,
                });
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<Track> allTracks = await _trackRepository
                .GetAvailableAsync(cancellationToken)
                .ConfigureAwait(false)
                ?? Array.Empty<Track>();

            IReadOnlyList<TagSummary> summaries = _smartTagsService.GetTagCloud(allTracks);
            IEnumerable<TagSummary> selected = limit.HasValue
                ? summaries.Take(limit.Value)
                : summaries;

            var tagDtos = selected
                .Select(TagSummaryDto.FromEntity)
                .ToList();

            var response = new ListTagsResponse(
                TotalTagCount: summaries.Count,
                Count: tagDtos.Count,
                Tags: tagDtos);

            return McpResponseFormatter.Success(response);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 指定された楽曲（トラック ID またはファイルパス）に付与されているスマートタグ一覧を取得します。
    /// </summary>
    /// <param name="trackId">対象楽曲のトラック ID（GUID 文字列。<paramref name="filePath"/> 未指定時は必須。両方指定時は <paramref name="trackId"/> 優先）。</param>
    /// <param name="filePath">対象楽曲の音声ファイル絶対パス（<paramref name="trackId"/> 未指定時は必須）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>対象楽曲に付与されているタグ一覧を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "get_track_tags")]
    [Description("指定した楽曲（trackId 優先、または filePath）に付与されているスマートタグ一覧を取得します。Audio Effector 本体が未起動の状態でも利用できます。")]
    public async Task<CallToolResult> GetTrackTagsAsync(
        [Description("対象楽曲のトラック ID（GUID 文字列。filePath 未指定時は必須。両方指定時は trackId 優先）")] string? trackId = null,
        [Description("対象楽曲の音声ファイル絶対パス（trackId 未指定時は必須）")] string? filePath = null,
        CancellationToken cancellationToken = default)
    {
        bool hasTrackId = !string.IsNullOrWhiteSpace(trackId);
        bool hasFilePath = !string.IsNullOrWhiteSpace(filePath);

        if (!hasTrackId && !hasFilePath)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "trackId または filePath のいずれかを指定してください。",
                new { parameters = RequiredTrackLookupParameters });
        }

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

                return BuildGetTrackTagsResponse(track);
            }
            catch (Exception ex)
            {
                return McpResponseFormatter.FromException(ex, _logger);
            }
        }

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

            return BuildGetTrackTagsResponse(track);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 複数楽曲（<paramref name="trackIds"/> または <paramref name="filePaths"/>）に対して複数スマートタグを一括付与します。
    /// </summary>
    /// <param name="tags">付与するスマートタグ名の一覧（必須、1 件以上、前後空白および先頭 <c>#</c>/<c>＃</c> は自動正規化）。</param>
    /// <param name="trackIds">対象楽曲のトラック ID（GUID 文字列）一覧（<paramref name="filePaths"/> 未指定時は必須）。</param>
    /// <param name="filePaths">対象楽曲の音声ファイル絶対パス一覧（<paramref name="trackIds"/> 未指定時は必須）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>追加件数・スキップ件数・正規化後タグ名を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "add_tags_to_tracks")]
    [Description("複数の楽曲（trackIds または filePaths）に対して複数のスマートタグを一括付与して永続化します。既に付与済みのタグは重複登録せず skippedCount として集計します。Audio Effector 本体が未起動の状態でも利用できます。")]
    public async Task<CallToolResult> AddTagsToTracksAsync(
        [Description("付与するスマートタグ名の一覧（必須、1 件以上。先頭の # や前後空白は自動で正規化されます）")] string[] tags,
        [Description("対象楽曲のトラック ID（GUID 文字列）一覧（filePaths 未指定時は必須）")] string[]? trackIds = null,
        [Description("対象楽曲の音声ファイル絶対パス一覧（trackIds 未指定時は必須）")] string[]? filePaths = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryNormalizeTagList(tags, "tags", required: true, out List<string> normalizedTags, out CallToolResult? tagsError))
        {
            return tagsError!;
        }

        if (!TryValidateTrackBatchInputs(trackIds, filePaths, out List<TrackId>? parsedTrackIds, out List<string>? normalizedFilePaths, out CallToolResult? targetError))
        {
            return targetError!;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            (List<Track>? resolvedTracks, CallToolResult? lookupError) = await ResolveTargetTracksAsync(
                parsedTrackIds,
                normalizedFilePaths,
                cancellationToken).ConfigureAwait(false);

            if (lookupError is not null)
            {
                return lookupError;
            }

            List<TrackId> targetTrackIds = resolvedTracks!
                .Select(t => t.Id)
                .Distinct()
                .ToList();

            int addedCount = 0;
            foreach (string tag in normalizedTags)
            {
                cancellationToken.ThrowIfCancellationRequested();
                addedCount += _smartTagsService.AddTagToTracks(targetTrackIds, tag);
            }

            if (addedCount > 0)
            {
                await NotifySmartTagsChangedBestEffortAsync(cancellationToken).ConfigureAwait(false);
            }

            // 既存タグとの大文字・小文字統一（ResolveCanonicalTagName）を反映した正規タグ名一覧を返す
            IReadOnlyList<string> sampleTrackTags = targetTrackIds.Count > 0
                ? _smartTagsService.GetTagsForTrack(targetTrackIds[0])
                : Array.Empty<string>();
            var canonicalTags = normalizedTags
                .Select(tag => sampleTrackTags.FirstOrDefault(
                    existing => string.Equals(existing, tag, StringComparison.OrdinalIgnoreCase)) ?? tag)
                .ToList();

            int totalPairs = targetTrackIds.Count * normalizedTags.Count;
            int skippedCount = Math.Max(0, totalPairs - addedCount);

            var response = new UpdateTrackTagsResponse(
                Operation: OPERATION_ADD_TAGS,
                TargetTrackCount: targetTrackIds.Count,
                NormalizedTags: canonicalTags,
                ChangedCount: addedCount,
                SkippedCount: skippedCount);

            return McpResponseFormatter.Success(response);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 複数楽曲（<paramref name="trackIds"/> または <paramref name="filePaths"/>）から指定されたスマートタグを一括削除します。
    /// </summary>
    /// <param name="tags">削除するスマートタグ名の一覧（必須、1 件以上、前後空白および先頭 <c>#</c>/<c>＃</c> は自動正規化）。</param>
    /// <param name="trackIds">対象楽曲のトラック ID（GUID 文字列）一覧（<paramref name="filePaths"/> 未指定時は必須）。</param>
    /// <param name="filePaths">対象楽曲の音声ファイル絶対パス一覧（<paramref name="trackIds"/> 未指定時は必須）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>削除件数・スキップ件数・正規化後タグ名を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "remove_tags_from_tracks")]
    [Description("複数の楽曲（trackIds または filePaths）から指定されたスマートタグを一括削除して永続化します。未付与のタグはエラーとせず skippedCount として集計します。Audio Effector 本体が未起動の状態でも利用できます。")]
    public async Task<CallToolResult> RemoveTagsFromTracksAsync(
        [Description("削除するスマートタグ名の一覧（必須、1 件以上。先頭の # や前後空白は自動で正規化されます）")] string[] tags,
        [Description("対象楽曲のトラック ID（GUID 文字列）一覧（filePaths 未指定時は必須）")] string[]? trackIds = null,
        [Description("対象楽曲の音声ファイル絶対パス一覧（trackIds 未指定時は必須）")] string[]? filePaths = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryNormalizeTagList(tags, "tags", required: true, out List<string> normalizedTags, out CallToolResult? tagsError))
        {
            return tagsError!;
        }

        if (!TryValidateTrackBatchInputs(trackIds, filePaths, out List<TrackId>? parsedTrackIds, out List<string>? normalizedFilePaths, out CallToolResult? targetError))
        {
            return targetError!;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            (List<Track>? resolvedTracks, CallToolResult? lookupError) = await ResolveTargetTracksAsync(
                parsedTrackIds,
                normalizedFilePaths,
                cancellationToken).ConfigureAwait(false);

            if (lookupError is not null)
            {
                return lookupError;
            }

            List<TrackId> targetTrackIds = resolvedTracks!
                .Select(t => t.Id)
                .Distinct()
                .ToList();

            int removedCount = 0;
            foreach (string tag in normalizedTags)
            {
                cancellationToken.ThrowIfCancellationRequested();
                removedCount += _smartTagsService.RemoveTagFromTracks(targetTrackIds, tag);
            }

            if (removedCount > 0)
            {
                await NotifySmartTagsChangedBestEffortAsync(cancellationToken).ConfigureAwait(false);
            }

            int totalPairs = targetTrackIds.Count * normalizedTags.Count;
            int skippedCount = Math.Max(0, totalPairs - removedCount);

            var response = new UpdateTrackTagsResponse(
                Operation: OPERATION_REMOVE_TAGS,
                TargetTrackCount: targetTrackIds.Count,
                NormalizedTags: normalizedTags,
                ChangedCount: removedCount,
                SkippedCount: skippedCount);

            return McpResponseFormatter.Success(response);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 指定されたタグ条件（含めるタグ・除外タグ・AND/OR 一致モード）に該当するライブラリ楽曲をシャッフル抽出し、任意でプレイリストとして保存します。
    /// </summary>
    /// <param name="includeTags">抽出対象とするスマートタグ名の一覧（必須、1 件以上）。</param>
    /// <param name="excludeTags">結果から除外するスマートタグ名の一覧（任意）。</param>
    /// <param name="matchMode">複数 <paramref name="includeTags"/> の一致モード（<c>all</c> = AND / <c>any</c> = OR、既定値: <c>all</c>）。</param>
    /// <param name="maxTracks">返却・保存する最大楽曲数（1〜200、既定値: 30）。</param>
    /// <param name="saveAsPlaylist"><see langword="true"/> の場合、抽出された楽曲一覧をユーザープレイリストとして永続化します（一致 0 件時は未保存、既定値: <see langword="false"/>）。</param>
    /// <param name="playlistName"><paramref name="saveAsPlaylist"/> が <see langword="true"/> のときの保存プレイリスト名（省略時は <see cref="SmartTagsMixHelper.BuildSmartMixPlaylistName"/> で自動生成、1〜100 文字）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>生成されたスマートミックス楽曲一覧・提案プレイリスト名・保存プレイリスト情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "generate_smart_mix")]
    [Description("スマートタグ条件（includeTags / excludeTags / matchMode）に一致する楽曲をシャッフル抽出したスマートミックスを生成します。saveAsPlaylist: true を指定するとそのままユーザープレイリストとして保存でき、返却される track.id や savedPlaylistId は play_playlist / enqueue_tracks へそのまま渡せます。Audio Effector 本体が未起動の状態でも利用できます。")]
    public async Task<CallToolResult> GenerateSmartMixAsync(
        [Description("抽出対象とするスマートタグ名の一覧（必須、1 件以上）")] string[] includeTags,
        [Description("抽出結果から除外するスマートタグ名の一覧（省略可、いずれか 1 つでも付与されている楽曲を除外）")] string[]? excludeTags = null,
        [Description("includeTags の一致モード（all: 全タグ一致 / any: いずれかのタグ一致、既定値: all）")] string matchMode = MATCH_MODE_ALL,
        [Description("返却・保存する最大楽曲数（1〜200、既定値: 30）")] int maxTracks = DEFAULT_MAX_TRACKS,
        [Description("true の場合、生成したスマートミックスをユーザープレイリストとして永続化します（一致 0 件時は保存しません、既定値: false）")] bool saveAsPlaylist = false,
        [Description("saveAsPlaylist: true のときの保存プレイリスト名（省略時はタグ条件から自動生成、1〜100 文字）")] string? playlistName = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryNormalizeTagList(includeTags, "includeTags", required: true, out List<string> normalizedIncludeTags, out CallToolResult? includeError))
        {
            return includeError!;
        }

        if (!TryNormalizeTagList(excludeTags, "excludeTags", required: false, out List<string> normalizedExcludeTags, out CallToolResult? excludeError))
        {
            return excludeError!;
        }

        if (!TryParseMatchMode(matchMode, out TagMatchMode parsedMatchMode, out string canonicalMatchMode, out CallToolResult? modeError))
        {
            return modeError!;
        }

        if (maxTracks < MIN_MAX_TRACKS || maxTracks > MAX_MAX_TRACKS)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                $"maxTracks は {MIN_MAX_TRACKS}〜{MAX_MAX_TRACKS} の範囲で指定してください。",
                new
                {
                    parameter = "maxTracks",
                    min = MIN_MAX_TRACKS,
                    max = MAX_MAX_TRACKS,
                });
        }

        string? normalizedPlaylistName = null;
        if (playlistName is not null)
        {
            if (string.IsNullOrWhiteSpace(playlistName))
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "playlistName に空または空白のみの文字列は指定できません（自動生成する場合は省略してください）。",
                    new { parameter = "playlistName" });
            }

            normalizedPlaylistName = playlistName.Trim();
            if (normalizedPlaylistName.Length > PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    $"playlistName は {PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH} 文字以内で指定してください。",
                    new
                    {
                        parameter = "playlistName",
                        maxLength = PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH,
                    });
            }
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            IReadOnlyList<Track> allTracks = await _trackRepository
                .GetAvailableAsync(cancellationToken)
                .ConfigureAwait(false)
                ?? Array.Empty<Track>();

            IReadOnlyList<Track> candidates = _smartTagsService.GenerateShuffledMix(
                allTracks,
                normalizedIncludeTags,
                parsedMatchMode);

            IReadOnlyList<Track> filteredCandidates = candidates;
            if (normalizedExcludeTags.Count > 0 && candidates.Count > 0)
            {
                IReadOnlyList<Track> excludedTracks = _smartTagsService.FilterTracks(
                    candidates,
                    normalizedExcludeTags,
                    TagMatchMode.Or);

                if (excludedTracks.Count > 0)
                {
                    var excludedTrackIds = new HashSet<TrackId>(excludedTracks.Select(t => t.Id));
                    filteredCandidates = candidates
                        .Where(t => !excludedTrackIds.Contains(t.Id))
                        .ToList();
                }
            }

            int totalMatchedCount = filteredCandidates.Count;
            List<Track> selectedTracks = filteredCandidates.Take(maxTracks).ToList();
            string suggestedPlaylistName = SmartTagsMixHelper.BuildSmartMixPlaylistName(
                normalizedIncludeTags,
                parsedMatchMode);

            bool savedAsPlaylist = false;
            Guid? savedPlaylistId = null;
            string? savedPlaylistName = null;

            if (saveAsPlaylist && selectedTracks.Count > 0)
            {
                string effectiveName = normalizedPlaylistName ?? suggestedPlaylistName;
                if (effectiveName.Length > PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH)
                {
                    effectiveName = effectiveName[..PlaylistApplicationService.MAX_PLAYLIST_NAME_LENGTH].TrimEnd();
                }

                List<TrackId> selectedTrackIds = selectedTracks.Select(t => t.Id).ToList();
                PlaylistCreationResult created = await _playlistService
                    .CreatePlaylistAsync(
                        effectiveName,
                        selectedTrackIds,
                        initialFilePaths: null,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                savedAsPlaylist = true;
                savedPlaylistId = created.Playlist.Id.Value;
                savedPlaylistName = created.Playlist.Name;

                await NotifyPlaylistsChangedBestEffortAsync(cancellationToken).ConfigureAwait(false);
            }

            var trackDtos = selectedTracks
                .Select(TrackSummaryDto.FromEntity)
                .ToList();

            var response = new GenerateSmartMixResponse(
                MatchMode: canonicalMatchMode,
                IncludeTags: normalizedIncludeTags,
                ExcludeTags: normalizedExcludeTags,
                TotalMatchedCount: totalMatchedCount,
                Count: trackDtos.Count,
                SuggestedPlaylistName: suggestedPlaylistName,
                SavedAsPlaylist: savedAsPlaylist,
                SavedPlaylistId: savedPlaylistId,
                SavedPlaylistName: savedPlaylistName,
                Tracks: trackDtos);

            return McpResponseFormatter.Success(response);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    private async Task NotifyPlaylistsChangedBestEffortAsync(CancellationToken cancellationToken)
    {
        if (_playbackGateway is null || _dataDirectoryProvider is { IsCustomDirectory: true })
        {
            return;
        }

        try
        {
            PlaybackControlResult<bool> result = await _playbackGateway
                .NotifyPlaylistsChangedAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                if (string.Equals(result.ErrorCode, McpErrorCodes.WPF_APP_NOT_RUNNING, StringComparison.Ordinal))
                {
                    LogWpfNotRunningOnPlaylistSyncDelegate(_logger, null);
                }
                else
                {
                    LogPlaylistSyncFailedDelegate(_logger, result.ErrorCode, null);
                }
            }
        }
        catch (Exception ex)
        {
            LogPlaylistSyncFailedDelegate(_logger, McpErrorCodes.IPC_CONNECTION_FAILED, ex);
        }
    }

    private async Task NotifySmartTagsChangedBestEffortAsync(CancellationToken cancellationToken)
    {
        if (_playbackGateway is null || _dataDirectoryProvider is { IsCustomDirectory: true })
        {
            return;
        }

        try
        {
            PlaybackControlResult<bool> result = await _playbackGateway
                .NotifySmartTagsChangedAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                if (string.Equals(result.ErrorCode, McpErrorCodes.WPF_APP_NOT_RUNNING, StringComparison.Ordinal))
                {
                    LogWpfNotRunningOnSmartTagsSyncDelegate(_logger, null);
                }
                else
                {
                    LogSmartTagsSyncFailedDelegate(_logger, result.ErrorCode, null);
                }
            }
        }
        catch (Exception ex)
        {
            LogSmartTagsSyncFailedDelegate(_logger, McpErrorCodes.IPC_CONNECTION_FAILED, ex);
        }
    }

    private CallToolResult BuildGetTrackTagsResponse(Track track)
    {
        IReadOnlyList<string> tags = _smartTagsService.GetTagsForTrack(track.Id);
        var response = new GetTrackTagsResponse(
            TrackId: track.Id.Value,
            Title: track.Title,
            Artist: track.Artist,
            FilePath: track.FilePath,
            TagCount: tags.Count,
            Tags: tags);

        return McpResponseFormatter.Success(response);
    }

    private bool TryNormalizeTagList(
        string[]? rawTags,
        string parameterName,
        bool required,
        out List<string> normalizedTags,
        out CallToolResult? errorResult)
    {
        normalizedTags = new List<string>();
        errorResult = null;

        if (rawTags is null || rawTags.Length == 0)
        {
            if (required)
            {
                errorResult = McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    $"{parameterName} を 1 件以上指定してください。",
                    new { parameter = parameterName });
                return false;
            }

            return true;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string rawTag in rawTags)
        {
            string normalized = TagName.Normalize(rawTag);
            if (string.IsNullOrEmpty(normalized))
            {
                normalizedTags.Clear();
                errorResult = McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    $"{parameterName} に無効なタグ（空文字・空白のみ・# のみ）が含まれています。",
                    new { parameter = parameterName });
                return false;
            }

            if (seen.Add(normalized))
            {
                normalizedTags.Add(normalized);
            }
        }

        return true;
    }

    private static bool TryParseMatchMode(
        string? rawMatchMode,
        out TagMatchMode parsedMode,
        out string canonicalMode,
        out CallToolResult? errorResult)
    {
        if (string.IsNullOrWhiteSpace(rawMatchMode))
        {
            parsedMode = TagMatchMode.And;
            canonicalMode = MATCH_MODE_ALL;
            errorResult = McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "matchMode には \"all\" または \"any\" を指定してください。",
                new { parameter = "matchMode", allowed = AllowedMatchModes });
            return false;
        }

        string trimmed = rawMatchMode.Trim();
        if (string.Equals(trimmed, MATCH_MODE_ALL, StringComparison.OrdinalIgnoreCase))
        {
            parsedMode = TagMatchMode.And;
            canonicalMode = MATCH_MODE_ALL;
            errorResult = null;
            return true;
        }

        if (string.Equals(trimmed, MATCH_MODE_ANY, StringComparison.OrdinalIgnoreCase))
        {
            parsedMode = TagMatchMode.Or;
            canonicalMode = MATCH_MODE_ANY;
            errorResult = null;
            return true;
        }

        parsedMode = TagMatchMode.And;
        canonicalMode = MATCH_MODE_ALL;
        errorResult = McpResponseFormatter.Error(
            McpErrorCodes.INVALID_PARAMETER,
            "matchMode には \"all\" または \"any\" を指定してください。",
            new { parameter = "matchMode", allowed = AllowedMatchModes });
        return false;
    }

    private static bool TryValidateTrackBatchInputs(
        string[]? trackIds,
        string[]? filePaths,
        out List<TrackId>? parsedTrackIds,
        out List<string>? normalizedFilePaths,
        out CallToolResult? errorResult)
    {
        parsedTrackIds = null;
        normalizedFilePaths = null;
        errorResult = null;

        bool hasTrackIds = trackIds is { Length: > 0 };
        bool hasFilePaths = filePaths is { Length: > 0 };
        if (!hasTrackIds && !hasFilePaths)
        {
            errorResult = McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "trackIds または filePaths のいずれかを 1 件以上指定してください。",
                new { parameters = RequiredTrackBatchParameters });
            return false;
        }

        if (hasTrackIds)
        {
            parsedTrackIds = new List<TrackId>(trackIds!.Length);
            foreach (string rawTrackId in trackIds)
            {
                if (string.IsNullOrWhiteSpace(rawTrackId)
                    || !Guid.TryParse(rawTrackId.Trim(), out Guid parsedGuid)
                    || parsedGuid == Guid.Empty)
                {
                    parsedTrackIds = null;
                    errorResult = McpResponseFormatter.Error(
                        McpErrorCodes.INVALID_PARAMETER,
                        "trackIds には有効な GUID 文字列を指定してください。",
                        new { parameter = "trackIds" });
                    return false;
                }

                parsedTrackIds.Add(TrackId.From(parsedGuid));
            }
        }

        if (hasFilePaths)
        {
            normalizedFilePaths = new List<string>(filePaths!.Length);
            foreach (string rawFilePath in filePaths)
            {
                if (string.IsNullOrWhiteSpace(rawFilePath))
                {
                    normalizedFilePaths = null;
                    errorResult = McpResponseFormatter.Error(
                        McpErrorCodes.INVALID_PARAMETER,
                        "filePaths に空のファイルパスは指定できません。",
                        new { parameter = "filePaths" });
                    return false;
                }

                string trimmedPath = rawFilePath.Trim();
                if (!Path.IsPathFullyQualified(trimmedPath))
                {
                    normalizedFilePaths = null;
                    errorResult = McpResponseFormatter.Error(
                        McpErrorCodes.INVALID_PARAMETER,
                        "filePaths には絶対パスを指定してください。",
                        new { parameter = "filePaths" });
                    return false;
                }

                normalizedFilePaths.Add(trimmedPath);
            }
        }

        return true;
    }

    private async Task<(List<Track>? Tracks, CallToolResult? Error)> ResolveTargetTracksAsync(
        List<TrackId>? trackIds,
        List<string>? filePaths,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Track> allTracks = await _trackRepository
            .GetAllAsync(cancellationToken)
            .ConfigureAwait(false)
            ?? Array.Empty<Track>();

        var tracksById = new Dictionary<TrackId, Track>(allTracks.Count);
        var tracksByPath = new Dictionary<string, Track>(allTracks.Count, StringComparer.OrdinalIgnoreCase);
        foreach (Track track in allTracks)
        {
            tracksById.TryAdd(track.Id, track);
            if (!string.IsNullOrWhiteSpace(track.FilePath))
            {
                tracksByPath.TryAdd(track.FilePath, track);
            }
        }

        var resolved = new List<Track>();
        var seenTrackIds = new HashSet<TrackId>();

        if (trackIds is { Count: > 0 })
        {
            foreach (TrackId trackId in trackIds)
            {
                if (!tracksById.TryGetValue(trackId, out Track? track))
                {
                    return (null, McpResponseFormatter.Error(
                        McpErrorCodes.NOT_FOUND,
                        $"指定されたトラック ID '{trackId}' はライブラリに存在しません。",
                        new { parameter = "trackIds" }));
                }

                if (seenTrackIds.Add(track.Id))
                {
                    resolved.Add(track);
                }
            }
        }

        if (filePaths is { Count: > 0 })
        {
            foreach (string filePath in filePaths)
            {
                if (!tracksByPath.TryGetValue(filePath, out Track? track))
                {
                    return (null, McpResponseFormatter.Error(
                        McpErrorCodes.NOT_FOUND,
                        $"指定されたファイルパス '{filePath}' に一致するトラックはライブラリに存在しません。",
                        new { parameter = "filePaths" }));
                }

                if (seenTrackIds.Add(track.Id))
                {
                    resolved.Add(track);
                }
            }
        }

        return (resolved, null);
    }
}
