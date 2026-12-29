using System.ComponentModel;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.McpServer.Dtos;
using AudioEffector.McpServer.Gateways;
using AudioEffector.McpServer.Protocol;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AudioEffector.McpServer.Tools;

/// <summary>
/// 楽曲ライブラリの参照・検索およびお気に入り管理機能を提供する MCP ツール群です。
/// </summary>
[McpServerToolType]
public sealed class LibraryTools
{
    private static readonly string[] RequiredFavoriteTargetParameters = ["trackId", "filePath"];

    private readonly LibraryApplicationService _libraryService;
    private readonly ILogger<LibraryTools> _logger;
    private readonly IPlaybackControlGateway? _playbackGateway;
    private readonly IDataDirectoryProvider? _dataDirectoryProvider;
    private readonly Func<string, bool> _fileExists;

    /// <summary>
    /// <see cref="LibraryTools"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="libraryService">楽曲ライブラリアプリケーションサービス。</param>
    /// <param name="logger">診断ロガー。</param>
    /// <param name="playbackGateway">起動中 WPF 本体とのリアルタイム同期用再生制御ゲートウェイ（任意）。</param>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ（カスタム <c>--data-dir</c> 判定用、任意）。</param>
    public LibraryTools(
        LibraryApplicationService libraryService,
        ILogger<LibraryTools> logger,
        IPlaybackControlGateway? playbackGateway = null,
        IDataDirectoryProvider? dataDirectoryProvider = null)
        : this(libraryService, logger, playbackGateway, dataDirectoryProvider, File.Exists)
    {
    }

    /// <summary>
    /// ファイル存在確認デリゲートを差し替え可能なコンストラクタ（単体テスト用）。
    /// </summary>
    /// <param name="libraryService">楽曲ライブラリアプリケーションサービス。</param>
    /// <param name="logger">診断ロガー。</param>
    /// <param name="playbackGateway">起動中 WPF 本体とのリアルタイム同期用再生制御ゲートウェイ（任意）。</param>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ（任意）。</param>
    /// <param name="fileExists">ファイル存在確認デリゲート。</param>
    internal LibraryTools(
        LibraryApplicationService libraryService,
        ILogger<LibraryTools> logger,
        IPlaybackControlGateway? playbackGateway,
        IDataDirectoryProvider? dataDirectoryProvider,
        Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(libraryService);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(fileExists);

        _libraryService = libraryService;
        _logger = logger;
        _playbackGateway = playbackGateway;
        _dataDirectoryProvider = dataDirectoryProvider;
        _fileExists = fileExists;
    }

    /// <summary>
    /// 楽曲ライブラリをキーワード・各種メタデータフィルタ・お気に入り条件およびページネーションで検索します。
    /// </summary>
    /// <param name="keyword">タイトル・アーティスト・アルバムを対象とした部分一致キーワード（大文字・小文字を区別しない、省略可）。</param>
    /// <param name="artist">アーティスト名での部分一致絞り込みフィルタ（大文字・小文字を区別しない、省略可）。</param>
    /// <param name="album">アルバム名での部分一致絞り込みフィルタ（大文字・小文字を区別しない、省略可）。</param>
    /// <param name="genre">ジャンル名での部分一致絞り込みフィルタ（大文字・小文字を区別しない、省略可）。</param>
    /// <param name="isFavoriteOnly"><see langword="true"/> の場合、お気に入り登録済みの楽曲のみに絞り込みます（既定値: <see langword="false"/>）。</param>
    /// <param name="limit">返却する最大件数（1〜200、既定値: 50）。</param>
    /// <param name="offset">ページネーション用の取得開始位置（0 以上、既定値: 0）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>一致した楽曲一覧およびページネーション情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "search_tracks")]
    [Description("楽曲ライブラリをキーワードやアーティスト・アルバム・ジャンル・お気に入り条件で検索し、一致した楽曲一覧を取得します。")]
    public async Task<CallToolResult> SearchTracksAsync(
        [Description("タイトル・アーティスト・アルバムを対象とした部分一致キーワード（大文字・小文字を区別しない、省略可）")] string? keyword = null,
        [Description("アーティスト名での部分一致絞り込みフィルタ（大文字・小文字を区別しない、省略可）")] string? artist = null,
        [Description("アルバム名での部分一致絞り込みフィルタ（大文字・小文字を区別しない、省略可）")] string? album = null,
        [Description("ジャンル名での部分一致絞り込みフィルタ（大文字・小文字を区別しない、省略可）")] string? genre = null,
        [Description("true の場合、お気に入り登録済みの楽曲のみに絞り込みます（既定値: false）")] bool isFavoriteOnly = false,
        [Description("返却する最大件数（1〜200、既定値: 50）")] int limit = TrackSearchQuery.DEFAULT_LIMIT,
        [Description("ページネーション用の取得開始位置（0 以上、既定値: 0）")] int offset = TrackSearchQuery.DEFAULT_OFFSET,
        CancellationToken cancellationToken = default)
    {
        if (limit < TrackSearchQuery.MIN_LIMIT || limit > TrackSearchQuery.MAX_LIMIT)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                $"limit は {TrackSearchQuery.MIN_LIMIT}〜{TrackSearchQuery.MAX_LIMIT} の範囲で指定してください。",
                new
                {
                    parameter = "limit",
                    min = TrackSearchQuery.MIN_LIMIT,
                    max = TrackSearchQuery.MAX_LIMIT,
                });
        }

        if (offset < TrackSearchQuery.DEFAULT_OFFSET)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                $"offset は {TrackSearchQuery.DEFAULT_OFFSET} 以上で指定してください。",
                new
                {
                    parameter = "offset",
                    min = TrackSearchQuery.DEFAULT_OFFSET,
                });
        }

        try
        {
            var query = new TrackSearchQuery(
                Keyword: keyword,
                Artist: artist,
                Album: album,
                Genre: genre,
                IsFavoriteOnly: isFavoriteOnly,
                Limit: limit,
                Offset: offset);

            TrackSearchResult searchResult = await _libraryService
                .SearchTracksAsync(query, cancellationToken)
                .ConfigureAwait(false);

            var trackDtos = searchResult.Tracks
                .Select(TrackSummaryDto.FromEntity)
                .ToList();

            var response = new SearchTracksResponse(
                TotalCount: searchResult.TotalCount,
                Count: trackDtos.Count,
                Offset: searchResult.Offset,
                Limit: searchResult.Limit,
                Tracks: trackDtos);

            return McpResponseFormatter.Success(response);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 楽曲ライブラリからキーワード・アーティスト・ジャンル・リリース年およびページネーション条件でアルバム一覧を検索します。
    /// </summary>
    /// <param name="keyword">アルバム名またはアーティスト名を対象とした部分一致キーワード（大文字・小文字を区別しない、省略可）。</param>
    /// <param name="artist">アーティスト名での部分一致絞り込みフィルタ（大文字・小文字を区別しない、省略可）。</param>
    /// <param name="genre">収録楽曲のジャンル名での部分一致絞り込みフィルタ（大文字・小文字を区別しない、省略可）。</param>
    /// <param name="year">リリース年での絞り込み条件（0 以上、省略可）。</param>
    /// <param name="includeTracks"><see langword="true"/> の場合、各アルバムの収録トラック一覧を含めます（既定値: <see langword="false"/>）。</param>
    /// <param name="limit">返却する最大件数（1〜200、既定値: 50）。</param>
    /// <param name="offset">ページネーション用の取得開始位置（0 以上、既定値: 0）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>一致したアルバム一覧およびページネーション情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "search_albums")]
    [Description("楽曲ライブラリをキーワード・アーティスト・ジャンル・リリース年で検索し、一致したアルバム一覧（任意で収録トラック一覧付き）を取得します。")]
    public async Task<CallToolResult> SearchAlbumsAsync(
        [Description("アルバム名またはアーティスト名を対象とした部分一致キーワード（大文字・小文字を区別しない、省略可）")] string? keyword = null,
        [Description("アーティスト名での部分一致絞り込みフィルタ（大文字・小文字を区別しない、省略可）")] string? artist = null,
        [Description("収録楽曲のジャンル名での部分一致絞り込みフィルタ（大文字・小文字を区別しない、省略可）")] string? genre = null,
        [Description("リリース年での絞り込み条件（0 以上、省略可）")] int? year = null,
        [Description("true の場合、各アルバムの収録トラック一覧を含めます（既定値: false）")] bool includeTracks = false,
        [Description("返却する最大件数（1〜200、既定値: 50）")] int limit = AlbumSearchQuery.DEFAULT_LIMIT,
        [Description("ページネーション用の取得開始位置（0 以上、既定値: 0）")] int offset = AlbumSearchQuery.DEFAULT_OFFSET,
        CancellationToken cancellationToken = default)
    {
        if (limit < AlbumSearchQuery.MIN_LIMIT || limit > AlbumSearchQuery.MAX_LIMIT)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                $"limit は {AlbumSearchQuery.MIN_LIMIT}〜{AlbumSearchQuery.MAX_LIMIT} の範囲で指定してください。",
                new
                {
                    parameter = "limit",
                    min = AlbumSearchQuery.MIN_LIMIT,
                    max = AlbumSearchQuery.MAX_LIMIT,
                });
        }

        if (offset < AlbumSearchQuery.DEFAULT_OFFSET)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                $"offset は {AlbumSearchQuery.DEFAULT_OFFSET} 以上で指定してください。",
                new
                {
                    parameter = "offset",
                    min = AlbumSearchQuery.DEFAULT_OFFSET,
                });
        }

        if (year.HasValue && year.Value < AlbumSearchQuery.MIN_YEAR)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                $"year は {AlbumSearchQuery.MIN_YEAR} 以上で指定してください。",
                new
                {
                    parameter = "year",
                    min = AlbumSearchQuery.MIN_YEAR,
                });
        }

        try
        {
            var query = new AlbumSearchQuery(
                Keyword: keyword,
                Artist: artist,
                Genre: genre,
                Year: year,
                IncludeTracks: includeTracks,
                Limit: limit,
                Offset: offset);

            AlbumSearchResult searchResult = await _libraryService
                .SearchAlbumsAsync(query, cancellationToken)
                .ConfigureAwait(false);

            var albumDtos = searchResult.Albums
                .Select(album => AlbumSummaryDto.FromEntity(album, includeTracks))
                .ToList();

            var response = new SearchAlbumsResponse(
                TotalCount: searchResult.TotalCount,
                Count: albumDtos.Count,
                Offset: searchResult.Offset,
                Limit: searchResult.Limit,
                Albums: albumDtos);

            return McpResponseFormatter.Success(response);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 指定された楽曲（トラック ID または音声ファイルパス）をお気に入り登録または解除します。
    /// Audio Effector 本体が起動中（既定データディレクトリ使用時）は IPC 経由で WPF 画面へリアルタイム同期し、
    /// 未起動時またはカスタムデータディレクトリ使用時もプロセス間ファイルロック付きで <c>favorites.json</c> へ安全に永続化します。
    /// </summary>
    /// <param name="trackId">対象トラックの ID（GUID 文字列。<paramref name="filePath"/> 未指定時は必須、両方指定時は優先）。</param>
    /// <param name="filePath">対象音声ファイルの絶対パス（<paramref name="trackId"/> 未指定時は必須）。</param>
    /// <param name="isFavorite">設定するお気に入り状態（<see langword="true"/>: お気に入り登録 / <see langword="false"/>: お気に入り解除、既定値: <see langword="true"/>）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>お気に入り設定結果および対象楽曲情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "set_track_favorite")]
    [Description("指定した楽曲（trackId または filePath）をお気に入り登録（isFavorite: true）または解除（isFavorite: false）します。すでに期待する状態の場合は反転させず冪等に成功応答（changed: false）を返します。Audio Effector 本体が起動中（既定データディレクトリ使用時）は IPC 経由で WPF 画面へリアルタイム同期し、未起動時もプロセス間ファイルロック付きで favorites.json へ安全に永続化します。")]
    public async Task<CallToolResult> SetTrackFavoriteAsync(
        [Description("対象トラックの TrackId（GUID 文字列。filePath 未指定時は必須、両方指定時は trackId 優先）")] string? trackId = null,
        [Description("対象音声ファイルの絶対パス（trackId 未指定時は必須）")] string? filePath = null,
        [Description("設定するお気に入り状態（true: お気に入り登録 / false: お気に入り解除、既定値: true）")] bool isFavorite = true,
        CancellationToken cancellationToken = default)
    {
        bool hasTrackId = !string.IsNullOrWhiteSpace(trackId);
        bool hasFilePath = !string.IsNullOrWhiteSpace(filePath);

        if (!hasTrackId && !hasFilePath)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "trackId または filePath のいずれかを指定してください。",
                new { parameters = RequiredFavoriteTargetParameters });
        }

        TrackId? parsedTrackId = null;
        if (hasTrackId)
        {
            if (!Guid.TryParse(trackId!.Trim(), out Guid parsedGuid) || parsedGuid == Guid.Empty)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "trackId には有効な GUID 文字列を指定してください。",
                    new { parameter = "trackId" });
            }

            parsedTrackId = TrackId.From(parsedGuid);
        }

        string? normalizedFilePath = hasFilePath ? filePath!.Trim() : null;
        if (!hasTrackId && normalizedFilePath is not null && !Path.IsPathFullyQualified(normalizedFilePath))
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "filePath には絶対パスを指定してください。",
                new { parameter = "filePath" });
        }

        try
        {
            // 既定データディレクトリ使用かつ IPC ゲートウェイ利用可能時は、起動中 WPF 本体経由で永続化および UI 同期を試みる
            if (_playbackGateway is not null && _dataDirectoryProvider is not { IsCustomDirectory: true })
            {
                PlaybackControlResult<FavoriteTrackResponse> ipcResult = await _playbackGateway
                    .SetTrackFavoriteAsync(parsedTrackId, normalizedFilePath, isFavorite, cancellationToken)
                    .ConfigureAwait(false);

                if (ipcResult.IsSuccess && ipcResult.Value is not null)
                {
                    return McpResponseFormatter.Success(ipcResult.Value);
                }

                if (!string.Equals(ipcResult.ErrorCode, McpErrorCodes.WPF_APP_NOT_RUNNING, StringComparison.Ordinal))
                {
                    string errorCode = string.IsNullOrWhiteSpace(ipcResult.ErrorCode)
                        ? McpErrorCodes.INTERNAL_ERROR
                        : ipcResult.ErrorCode;
                    string errorMessage = string.IsNullOrWhiteSpace(ipcResult.ErrorMessage)
                        ? McpErrorMapper.GetPublicMessage(errorCode)
                        : ipcResult.ErrorMessage;
                    return McpResponseFormatter.Error(errorCode, errorMessage, ipcResult.Details);
                }
            }

            // WPF 未起動時またはカスタム --data-dir 使用時は MCP 側から直接 favorites.json をプロセス間ロック付きで更新する
            Track? resolvedTrack;
            if (parsedTrackId.HasValue)
            {
                resolvedTrack = await _libraryService
                    .GetTrackByIdAsync(parsedTrackId.Value, cancellationToken)
                    .ConfigureAwait(false);

                if (resolvedTrack is null)
                {
                    return McpResponseFormatter.Error(
                        McpErrorCodes.NOT_FOUND,
                        McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND));
                }
            }
            else
            {
                resolvedTrack = await _libraryService
                    .GetTrackByPathAsync(normalizedFilePath!, includeUnregisteredFallback: false, cancellationToken)
                    .ConfigureAwait(false);

                if (resolvedTrack is null)
                {
                    if (!_fileExists(normalizedFilePath!))
                    {
                        return McpResponseFormatter.Error(
                            McpErrorCodes.FILE_NOT_FOUND,
                            McpErrorMapper.GetPublicMessage(McpErrorCodes.FILE_NOT_FOUND));
                    }

                    resolvedTrack = await _libraryService
                        .GetTrackByPathAsync(normalizedFilePath!, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);

                    if (resolvedTrack is null)
                    {
                        return McpResponseFormatter.Error(
                            McpErrorCodes.NOT_FOUND,
                            McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND));
                    }
                }
            }

            bool changed = await _libraryService
                .SetFavoriteStateAsync(resolvedTrack.Id, isFavorite, cancellationToken)
                .ConfigureAwait(false);
            resolvedTrack.SetFavorite(isFavorite);

            var favoriteResponse = new FavoriteTrackResponse(
                Track: PlayedTrackDto.FromEntity(resolvedTrack),
                IsFavorite: isFavorite,
                Changed: changed);

            return McpResponseFormatter.Success(favoriteResponse);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }
}
