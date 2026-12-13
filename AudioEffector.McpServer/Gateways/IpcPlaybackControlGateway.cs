using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Ipc;
using AudioEffector.McpServer.Dtos;
using AudioEffector.McpServer.Protocol;
using Microsoft.Extensions.Logging;

namespace AudioEffector.McpServer.Gateways;

/// <summary>
/// Named Pipe IPC 経由で起動中の Audio Effector（WPF 本体）へ再生制御コマンドを送信するゲートウェイ実装です。
/// </summary>
public sealed class IpcPlaybackControlGateway : IPlaybackControlGateway
{
    /// <summary>
    /// IPC コマンド送受信に適用する既定のタイムアウト時間（3000ms）。
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMilliseconds(3000);

    /// <summary>
    /// Named Pipe 接続確立に適用する既定のタイムアウト時間（500ms）。
    /// </summary>
    public static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromMilliseconds(500);

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions IpcJsonOptions = new(McpJsonOptions.Default)
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly Action<ILogger, string, Exception?> LogWpfNotRunningDelegate =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(2001, "IpcWpfAppNotRunning"),
            "Named Pipe への接続が確立できなかったため、Audio Effector 本体が未起動と判定しました（PipeName: {PipeName}）。");

    private static readonly Action<ILogger, string, Exception?> LogIpcCommunicationFailedDelegate =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(2002, "IpcCommunicationFailed"),
            "Audio Effector 本体との IPC 通信に失敗またはタイムアウトしました（PipeName: {PipeName}）。");

    private static readonly Action<ILogger, string, string, Exception?> LogIpcErrorResponseDelegate =
        LoggerMessage.Define<string, string>(
            LogLevel.Warning,
            new EventId(2003, "IpcErrorResponse"),
            "Audio Effector 本体からエラー応答を受信しました（Code: {ErrorCode}, Detail: {Detail}）。");

    private static readonly string[] AmbiguousAlbumParameters = ["albumId", "artist"];
    private static readonly string[] AmbiguousPlaylistParameters = ["playlistId"];

    private readonly string _pipeName;
    private readonly TimeSpan _commandTimeout;
    private readonly TimeSpan _connectTimeout;
    private readonly IDataDirectoryProvider? _dataDirectoryProvider;
    private readonly ITrackRepository? _trackRepository;
    private readonly LibraryApplicationService? _libraryService;
    private readonly PlaylistApplicationService? _playlistService;
    private readonly Func<string, bool> _fileExists;
    private readonly ILogger<IpcPlaybackControlGateway> _logger;

    /// <summary>
    /// 既定のユーザー専用パイプ名およびタイムアウト（3000ms）で <see cref="IpcPlaybackControlGateway"/> を初期化します。
    /// </summary>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ（カスタム <c>--data-dir</c> 判定用）。</param>
    /// <param name="trackRepository">MCP 側トラックリポジトリ（カスタム <c>--data-dir</c> 使用時の ID 解決用）。</param>
    /// <param name="libraryService">MCP 側ライブラリサービス（カスタム <c>--data-dir</c> 使用時のアルバム解決用）。</param>
    /// <param name="playlistService">MCP 側プレイリストサービス（カスタム <c>--data-dir</c> 使用時のプレイリスト解決用）。</param>
    /// <param name="logger">診断ロガー。</param>
    public IpcPlaybackControlGateway(
        IDataDirectoryProvider dataDirectoryProvider,
        ITrackRepository trackRepository,
        LibraryApplicationService libraryService,
        PlaylistApplicationService playlistService,
        ILogger<IpcPlaybackControlGateway> logger)
        : this(
            IpcPipeNameResolver.GetDefaultPipeName(),
            DefaultTimeout,
            DefaultConnectTimeout,
            logger,
            dataDirectoryProvider,
            trackRepository,
            libraryService,
            playlistService,
            File.Exists)
    {
        ArgumentNullException.ThrowIfNull(dataDirectoryProvider);
        ArgumentNullException.ThrowIfNull(trackRepository);
        ArgumentNullException.ThrowIfNull(libraryService);
        ArgumentNullException.ThrowIfNull(playlistService);
    }

    /// <summary>
    /// パイプ名およびタイムアウトを指定して <see cref="IpcPlaybackControlGateway"/> を初期化します。
    /// </summary>
    /// <param name="pipeName">接続先の Named Pipe 名。</param>
    /// <param name="commandTimeout">コマンド送受信全体のタイムアウト時間（既定 3000ms）。</param>
    /// <param name="connectTimeout">パイプ接続確立のタイムアウト時間（既定 500ms）。</param>
    /// <param name="logger">診断ロガー。</param>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ（任意）。</param>
    /// <param name="trackRepository">MCP 側トラックリポジトリ（任意）。</param>
    /// <param name="libraryService">MCP 側ライブラリサービス（任意）。</param>
    /// <param name="playlistService">MCP 側プレイリストサービス（任意）。</param>
    /// <param name="fileExists">ファイル存在確認デリゲート（単体テスト差し替え用、任意）。</param>
    internal IpcPlaybackControlGateway(
        string pipeName,
        TimeSpan? commandTimeout,
        TimeSpan? connectTimeout,
        ILogger<IpcPlaybackControlGateway> logger,
        IDataDirectoryProvider? dataDirectoryProvider = null,
        ITrackRepository? trackRepository = null,
        LibraryApplicationService? libraryService = null,
        PlaylistApplicationService? playlistService = null,
        Func<string, bool>? fileExists = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentNullException.ThrowIfNull(logger);

        _pipeName = pipeName;
        _commandTimeout = commandTimeout ?? DefaultTimeout;
        TimeSpan requestedConnectTimeout = connectTimeout ?? DefaultConnectTimeout;
        _connectTimeout = requestedConnectTimeout <= _commandTimeout ? requestedConnectTimeout : _commandTimeout;
        _dataDirectoryProvider = dataDirectoryProvider;
        _trackRepository = trackRepository;
        _libraryService = libraryService;
        _playlistService = playlistService;
        _fileExists = fileExists ?? File.Exists;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<PlaybackStateResponse>> GetPlaybackStateAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_GET_PLAYBACK_STATE,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout);

        return await SendCommandAsync(
            request,
            MapPlaybackStateSuccessResponse,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<PlaybackQueueResponse>> GetPlaybackQueueAsync(
        int limit = PlaybackIpcCommandHandler.DEFAULT_QUEUE_LIMIT,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_GET_PLAYBACK_QUEUE,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout,
            Limit: limit);

        return await SendCommandAsync(
            request,
            response => MapPlaybackQueueSuccessResponse(limit, response),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<EnqueueTracksResponse>> EnqueueTracksAsync(
        IReadOnlyList<TrackId>? trackIds,
        IReadOnlyList<string>? filePaths,
        AlbumId? albumId,
        bool playNext,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // --data-dir によるカスタムディレクトリ使用時は MCP 側ライブラリと WPF 側既定ライブラリが異なるため、
        // MCP 側で trackIds / albumId をファイルパス一覧へ解決してから WPF 側へ送信する
        if (_dataDirectoryProvider is { IsCustomDirectory: true }
            && ((trackIds is { Count: > 0 } && _trackRepository is not null)
                || (albumId.HasValue && _libraryService is not null)))
        {
            return await EnqueueCustomDirectoryTracksAsync(
                trackIds,
                filePaths,
                albumId,
                playNext,
                cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<string>? requestTrackIds = trackIds is { Count: > 0 }
            ? trackIds.Select(id => id.Value.ToString("D")).ToList()
            : null;
        IReadOnlyList<string>? requestFilePaths = filePaths is { Count: > 0 }
            ? filePaths.Select(p => p.Trim()).ToList()
            : null;

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_ENQUEUE_TRACKS,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout,
            AlbumId: albumId?.Value.ToString("D"),
            TrackIds: requestTrackIds,
            FilePaths: requestFilePaths,
            PlayNext: playNext);

        return await SendCommandAsync(
            request,
            response => MapEnqueueTracksSuccessResponse(response, localTracks: null),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<PlaybackControlResult<EnqueueTracksResponse>> EnqueueCustomDirectoryTracksAsync(
        IReadOnlyList<TrackId>? trackIds,
        IReadOnlyList<string>? filePaths,
        AlbumId? albumId,
        bool playNext,
        CancellationToken cancellationToken)
    {
        var resolvedFilePaths = new List<string>();
        var localTracks = new List<Track>();

        if (trackIds is { Count: > 0 } && _trackRepository is not null)
        {
            foreach (TrackId trackId in trackIds)
            {
                Track? localTrack = await _trackRepository
                    .GetByIdAsync(trackId, cancellationToken)
                    .ConfigureAwait(false);

                if (localTrack is null)
                {
                    return PlaybackControlResult<EnqueueTracksResponse>.Failure(
                        McpErrorCodes.NOT_FOUND,
                        McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND));
                }

                if (string.IsNullOrWhiteSpace(localTrack.FilePath) || !_fileExists(localTrack.FilePath))
                {
                    return PlaybackControlResult<EnqueueTracksResponse>.Failure(
                        McpErrorCodes.FILE_NOT_FOUND,
                        McpErrorMapper.GetPublicMessage(McpErrorCodes.FILE_NOT_FOUND));
                }

                resolvedFilePaths.Add(localTrack.FilePath);
                localTracks.Add(localTrack);
            }
        }

        if (filePaths is { Count: > 0 })
        {
            foreach (string path in filePaths)
            {
                resolvedFilePaths.Add(path.Trim());
            }
        }

        if (albumId.HasValue && _libraryService is not null)
        {
            Album? resolvedAlbum = await _libraryService
                .GetAlbumByIdAsync(albumId.Value, cancellationToken)
                .ConfigureAwait(false);

            if (resolvedAlbum is null)
            {
                return PlaybackControlResult<EnqueueTracksResponse>.Failure(
                    McpErrorCodes.NOT_FOUND,
                    McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND));
            }

            List<Track> playableTracks = resolvedAlbum.Tracks
                .OrderBy(t => t.TrackNumber)
                .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(t => t.Id.Value)
                .Where(t => !string.IsNullOrWhiteSpace(t.FilePath) && _fileExists(t.FilePath))
                .ToList();

            if (playableTracks.Count == 0)
            {
                return PlaybackControlResult<EnqueueTracksResponse>.Failure(
                    McpErrorCodes.FILE_NOT_FOUND,
                    McpErrorMapper.GetPublicMessage(McpErrorCodes.FILE_NOT_FOUND));
            }

            foreach (Track track in playableTracks)
            {
                resolvedFilePaths.Add(track.FilePath);
                localTracks.Add(track);
            }
        }

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_ENQUEUE_TRACKS,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout,
            FilePaths: resolvedFilePaths,
            PlayNext: playNext);

        return await SendCommandAsync(
            request,
            response => MapEnqueueTracksSuccessResponse(response, localTracks),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<PlaybackControlResult<PlaybackActionResponse>> PausePlaybackAsync(
        CancellationToken cancellationToken = default)
    {
        return SendPlaybackActionAsync(AppIpcServer.COMMAND_PAUSE_PLAYBACK, cancellationToken);
    }

    /// <inheritdoc />
    public Task<PlaybackControlResult<PlaybackActionResponse>> ResumePlaybackAsync(
        CancellationToken cancellationToken = default)
    {
        return SendPlaybackActionAsync(AppIpcServer.COMMAND_RESUME_PLAYBACK, cancellationToken);
    }

    /// <inheritdoc />
    public Task<PlaybackControlResult<PlaybackActionResponse>> StopPlaybackAsync(
        CancellationToken cancellationToken = default)
    {
        return SendPlaybackActionAsync(AppIpcServer.COMMAND_STOP_PLAYBACK, cancellationToken);
    }

    /// <inheritdoc />
    public Task<PlaybackControlResult<PlaybackActionResponse>> NextTrackAsync(
        CancellationToken cancellationToken = default)
    {
        return SendPlaybackActionAsync(AppIpcServer.COMMAND_NEXT_TRACK, cancellationToken);
    }

    /// <inheritdoc />
    public Task<PlaybackControlResult<PlaybackActionResponse>> PreviousTrackAsync(
        CancellationToken cancellationToken = default)
    {
        return SendPlaybackActionAsync(AppIpcServer.COMMAND_PREVIOUS_TRACK, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<VolumeActionResponse>> SetVolumeAsync(
        float? volume,
        float? delta,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SET_VOLUME,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout,
            Volume: volume,
            VolumeDelta: delta);

        return await SendCommandAsync(
            request,
            response => MapVolumeActionSuccessResponse(AppIpcServer.COMMAND_SET_VOLUME, response),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<VolumeActionResponse>> ToggleMuteAsync(
        bool? muted,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_TOGGLE_MUTE,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout,
            Muted: muted);

        return await SendCommandAsync(
            request,
            response => MapVolumeActionSuccessResponse(AppIpcServer.COMMAND_TOGGLE_MUTE, response),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<SeekPlaybackResponse>> SeekPlaybackAsync(
        double? positionSeconds,
        double? percentage,
        double? offsetSeconds,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SEEK_PLAYBACK,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout,
            PositionSeconds: positionSeconds,
            Percentage: percentage,
            OffsetSeconds: offsetSeconds);

        return await SendCommandAsync(
            request,
            MapSeekPlaybackSuccessResponse,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<PlaybackControlResult<PlaybackActionResponse>> SendPlaybackActionAsync(
        string command,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var request = new AppIpcRequest(
            Command: command,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout);

        return await SendCommandAsync(
            request,
            response => MapPlaybackActionSuccessResponse(command, response),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<PlayTrackResponse>> PlayTrackAsync(
        TrackId? trackId,
        string? filePath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string? requestTrackId = trackId?.Value.ToString("D");
        string? requestFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath.Trim();
        Guid? resolvedLocalTrackId = null;

        // --data-dir によるカスタムディレクトリ使用時は MCP 側ライブラリと WPF 側既定ライブラリが異なるため、
        // MCP 側リポジトリで trackId から filePath を解決してから WPF 側へ送信する
        if (trackId.HasValue && _dataDirectoryProvider is { IsCustomDirectory: true } && _trackRepository is not null)
        {
            Track? localTrack = await _trackRepository
                .GetByIdAsync(trackId.Value, cancellationToken)
                .ConfigureAwait(false);

            if (localTrack is null)
            {
                return PlaybackControlResult<PlayTrackResponse>.Failure(
                    McpErrorCodes.NOT_FOUND,
                    McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND));
            }

            if (string.IsNullOrWhiteSpace(localTrack.FilePath))
            {
                return PlaybackControlResult<PlayTrackResponse>.Failure(
                    McpErrorCodes.FILE_NOT_FOUND,
                    McpErrorMapper.GetPublicMessage(McpErrorCodes.FILE_NOT_FOUND));
            }

            resolvedLocalTrackId = trackId.Value.Value;
            requestTrackId = null;
            requestFilePath = localTrack.FilePath;
        }

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_PLAY_TRACK,
            TrackId: requestTrackId,
            FilePath: requestFilePath,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout);

        return await SendCommandAsync(
            request,
            response =>
            {
                if (string.IsNullOrWhiteSpace(response.PlaybackState) || response.Track is null)
                {
                    LogIpcCommunicationFailedDelegate(_logger, _pipeName, null);
                    return PlaybackControlResult<PlayTrackResponse>.Failure(
                        McpErrorCodes.IPC_CONNECTION_FAILED,
                        McpErrorMapper.GetPublicMessage(McpErrorCodes.IPC_CONNECTION_FAILED));
                }

                PlayedTrackDto trackDto = PlayedTrackDto.FromIpcTrackInfo(response.Track);
                if (resolvedLocalTrackId.HasValue)
                {
                    trackDto = trackDto with { Id = resolvedLocalTrackId.Value };
                }

                var dto = new PlayTrackResponse(
                    PlaybackState: response.PlaybackState,
                    Track: trackDto);

                return PlaybackControlResult<PlayTrackResponse>.Success(dto);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<PlayCollectionResponse>> PlayAlbumAsync(
        AlbumId? albumId,
        string? albumName,
        string? artist,
        TrackId? startTrackId,
        int? startTrackIndex,
        bool? shuffle,
        bool? repeat,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // --data-dir によるカスタムディレクトリ使用時は MCP 側ライブラリで対象アルバム・曲順・開始位置を解決してから WPF 側へ送信する
        if (_dataDirectoryProvider is { IsCustomDirectory: true } && _libraryService is not null)
        {
            return await PlayCustomDirectoryAlbumAsync(
                albumId,
                albumName,
                artist,
                startTrackId,
                startTrackIndex,
                shuffle,
                repeat,
                cancellationToken).ConfigureAwait(false);
        }

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_PLAY_ALBUM,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout,
            AlbumId: albumId?.Value.ToString("D"),
            AlbumName: string.IsNullOrWhiteSpace(albumName) ? null : albumName.Trim(),
            Artist: string.IsNullOrWhiteSpace(artist) ? null : artist.Trim(),
            StartTrackId: startTrackId?.Value.ToString("D"),
            StartTrackIndex: startTrackIndex,
            Shuffle: shuffle,
            Repeat: repeat);

        return await SendCommandAsync(
            request,
            response => MapCollectionSuccessResponse(response, localTracks: null),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<PlayCollectionResponse>> PlayPlaylistAsync(
        PlaylistId? playlistId,
        string? playlistName,
        TrackId? startTrackId,
        int? startTrackIndex,
        bool? shuffle,
        bool? repeat,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // --data-dir によるカスタムディレクトリ使用時は MCP 側プレイリストから対象・曲順・開始位置を解決してから WPF 側へ送信する
        if (_dataDirectoryProvider is { IsCustomDirectory: true } && _playlistService is not null)
        {
            return await PlayCustomDirectoryPlaylistAsync(
                playlistId,
                playlistName,
                startTrackId,
                startTrackIndex,
                shuffle,
                repeat,
                cancellationToken).ConfigureAwait(false);
        }

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_PLAY_PLAYLIST,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout,
            PlaylistId: playlistId?.Value.ToString("D"),
            PlaylistName: string.IsNullOrWhiteSpace(playlistName) ? null : playlistName.Trim(),
            StartTrackId: startTrackId?.Value.ToString("D"),
            StartTrackIndex: startTrackIndex,
            Shuffle: shuffle,
            Repeat: repeat);

        return await SendCommandAsync(
            request,
            response => MapCollectionSuccessResponse(response, localTracks: null),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<EqualizerStateResponse>> GetEqualizerStateAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_GET_EQUALIZER_STATE,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout);

        return await SendCommandAsync(
            request,
            MapEqualizerStateSuccessResponse,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<EqualizerStateResponse>> ApplyEqualizerPresetAsync(
        string presetName,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(presetName);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_APPLY_EQUALIZER_PRESET,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout,
            PresetName: presetName.Trim());

        return await SendCommandAsync(
            request,
            MapEqualizerStateSuccessResponse,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<EqualizerStateResponse>> SetEqualizerBandsAsync(
        IReadOnlyList<float>? bandGains,
        int? bandIndex,
        float? bandGainDb,
        bool? isEnabled,
        float? preampDb,
        bool? isLimiterEnabled,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SET_EQUALIZER_BANDS,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout,
            BandGains: bandGains,
            BandIndex: bandIndex,
            BandGainDb: bandGainDb,
            IsEqualizerEnabled: isEnabled,
            PreampDb: preampDb,
            IsLimiterEnabled: isLimiterEnabled);

        return await SendCommandAsync(
            request,
            MapEqualizerStateSuccessResponse,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<FavoriteTrackResponse>> SetCurrentTrackFavoriteAsync(
        bool isFavorite,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SET_FAVORITE,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout,
            IsFavorite: isFavorite,
            TargetCurrentTrack: true);

        return await SendCommandAsync(
            request,
            MapFavoriteTrackSuccessResponse,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<FavoriteTrackResponse>> SetTrackFavoriteAsync(
        TrackId? trackId,
        string? filePath,
        bool isFavorite,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SET_FAVORITE,
            TrackId: trackId?.Value.ToString("D"),
            FilePath: string.IsNullOrWhiteSpace(filePath) ? null : filePath.Trim(),
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout,
            IsFavorite: isFavorite,
            TargetCurrentTrack: false);

        return await SendCommandAsync(
            request,
            MapFavoriteTrackSuccessResponse,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<bool>> NotifyPlaylistsChangedAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SYNC_PLAYLISTS,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout);

        return await SendCommandAsync(
            request,
            static _ => PlaybackControlResult<bool>.Success(true),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<bool>> NotifyEqualizerPresetsChangedAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SYNC_EQUALIZER_PRESETS,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout);

        return await SendCommandAsync(
            request,
            static _ => PlaybackControlResult<bool>.Success(true),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<PlaybackControlResult<bool>> NotifySmartTagsChangedAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SYNC_SMART_TAGS,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout);

        return await SendCommandAsync(
            request,
            static _ => PlaybackControlResult<bool>.Success(true),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<PlaybackControlResult<PlayCollectionResponse>> PlayCustomDirectoryAlbumAsync(
        AlbumId? albumId,
        string? albumName,
        string? artist,
        TrackId? startTrackId,
        int? startTrackIndex,
        bool? shuffle,
        bool? repeat,
        CancellationToken cancellationToken)
    {
        Album? resolvedAlbum;
        if (albumId.HasValue)
        {
            resolvedAlbum = await _libraryService!
                .GetAlbumByIdAsync(albumId.Value, cancellationToken)
                .ConfigureAwait(false);

            if (resolvedAlbum is null)
            {
                return PlaybackControlResult<PlayCollectionResponse>.Failure(
                    McpErrorCodes.NOT_FOUND,
                    McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND));
            }
        }
        else
        {
            string trimmedAlbumName = albumName?.Trim() ?? string.Empty;
            string? trimmedArtist = string.IsNullOrWhiteSpace(artist) ? null : artist.Trim();

            IReadOnlyList<Album> allAlbums = await _libraryService!
                .GetAllAlbumsAsync(cancellationToken)
                .ConfigureAwait(false);

            List<Album> matchedAlbums = allAlbums
                .Where(a => string.Equals(a.Name, trimmedAlbumName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (trimmedArtist is not null)
            {
                matchedAlbums = matchedAlbums
                    .Where(a => string.Equals(a.Artist, trimmedArtist, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }

            if (matchedAlbums.Count == 0)
            {
                return PlaybackControlResult<PlayCollectionResponse>.Failure(
                    McpErrorCodes.NOT_FOUND,
                    McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND));
            }

            if (matchedAlbums.Count > 1)
            {
                return CreateReasonFailure<PlayCollectionResponse>(
                    McpErrorCodes.INVALID_PARAMETER,
                    AppIpcErrorReasons.AMBIGUOUS_ALBUM);
            }

            resolvedAlbum = matchedAlbums[0];
        }

        List<Track> playableTracks = resolvedAlbum.Tracks
            .OrderBy(t => t.TrackNumber)
            .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.Id.Value)
            .Where(t => !string.IsNullOrWhiteSpace(t.FilePath) && _fileExists(t.FilePath))
            .ToList();

        if (playableTracks.Count == 0)
        {
            return PlaybackControlResult<PlayCollectionResponse>.Failure(
                McpErrorCodes.FILE_NOT_FOUND,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.FILE_NOT_FOUND));
        }

        if (!TryResolveStartTrackIndex(playableTracks, startTrackId, startTrackIndex, out int? resolvedStartIndex, out PlaybackControlResult<PlayCollectionResponse>? startError))
        {
            return startError!;
        }

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_PLAY_ALBUM,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout,
            StartTrackIndex: resolvedStartIndex,
            Shuffle: shuffle,
            Repeat: repeat,
            TrackFilePaths: playableTracks.Select(t => t.FilePath.Value).ToList(),
            SourceId: resolvedAlbum.Id.Value,
            SourceName: resolvedAlbum.Name);

        return await SendCommandAsync(
            request,
            response => MapCollectionSuccessResponse(response, playableTracks),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<PlaybackControlResult<PlayCollectionResponse>> PlayCustomDirectoryPlaylistAsync(
        PlaylistId? playlistId,
        string? playlistName,
        TrackId? startTrackId,
        int? startTrackIndex,
        bool? shuffle,
        bool? repeat,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<UserPlaylist> allPlaylists = await _playlistService!
            .GetAllPlaylistsAsync(cancellationToken)
            .ConfigureAwait(false)
            ?? Array.Empty<UserPlaylist>();

        UserPlaylist? resolvedPlaylist;
        if (playlistId.HasValue)
        {
            resolvedPlaylist = allPlaylists.FirstOrDefault(p => p.Id == playlistId.Value);
            if (resolvedPlaylist is null)
            {
                return PlaybackControlResult<PlayCollectionResponse>.Failure(
                    McpErrorCodes.NOT_FOUND,
                    McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND));
            }
        }
        else
        {
            string trimmedPlaylistName = playlistName?.Trim() ?? string.Empty;
            List<UserPlaylist> matchedPlaylists = allPlaylists
                .Where(p => string.Equals(p.Name, trimmedPlaylistName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (matchedPlaylists.Count == 0)
            {
                return PlaybackControlResult<PlayCollectionResponse>.Failure(
                    McpErrorCodes.NOT_FOUND,
                    McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND));
            }

            if (matchedPlaylists.Count > 1)
            {
                return CreateReasonFailure<PlayCollectionResponse>(
                    McpErrorCodes.INVALID_PARAMETER,
                    AppIpcErrorReasons.AMBIGUOUS_PLAYLIST);
            }

            resolvedPlaylist = matchedPlaylists[0];
        }

        IReadOnlyList<Track> resolvedTracks = await _playlistService!
            .GetPlaylistTracksAsync(resolvedPlaylist.Id, resolvedPlaylist, cancellationToken)
            .ConfigureAwait(false);

        if (resolvedTracks.Count == 0)
        {
            return PlaybackControlResult<PlayCollectionResponse>.Failure(
                McpErrorCodes.NOT_FOUND,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND));
        }

        List<Track> playableTracks = resolvedTracks
            .Where(t => !string.IsNullOrWhiteSpace(t.FilePath) && _fileExists(t.FilePath))
            .ToList();

        if (playableTracks.Count == 0)
        {
            return PlaybackControlResult<PlayCollectionResponse>.Failure(
                McpErrorCodes.FILE_NOT_FOUND,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.FILE_NOT_FOUND));
        }

        if (!TryResolveStartTrackIndex(playableTracks, startTrackId, startTrackIndex, out int? resolvedStartIndex, out PlaybackControlResult<PlayCollectionResponse>? startError))
        {
            return startError!;
        }

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_PLAY_PLAYLIST,
            DeadlineUtc: DateTimeOffset.UtcNow + _commandTimeout,
            StartTrackIndex: resolvedStartIndex,
            Shuffle: shuffle,
            Repeat: repeat,
            TrackFilePaths: playableTracks.Select(t => t.FilePath.Value).ToList(),
            SourceId: resolvedPlaylist.Id.Value,
            SourceName: resolvedPlaylist.Name);

        return await SendCommandAsync(
            request,
            response => MapCollectionSuccessResponse(response, playableTracks),
            cancellationToken).ConfigureAwait(false);
    }

    private static bool TryResolveStartTrackIndex(
        List<Track> playableTracks,
        TrackId? startTrackId,
        int? startTrackIndex,
        out int? resolvedStartIndex,
        out PlaybackControlResult<PlayCollectionResponse>? errorResult)
    {
        resolvedStartIndex = null;
        errorResult = null;

        if (startTrackId.HasValue)
        {
            int foundIndex = playableTracks.FindIndex(t => t.Id == startTrackId.Value);
            if (foundIndex < 0)
            {
                errorResult = PlaybackControlResult<PlayCollectionResponse>.Failure(
                    McpErrorCodes.NOT_FOUND,
                    McpErrorMapper.GetPublicMessage(McpErrorCodes.NOT_FOUND));
                return false;
            }

            resolvedStartIndex = foundIndex;
            return true;
        }

        if (startTrackIndex.HasValue)
        {
            if (startTrackIndex.Value < 0 || startTrackIndex.Value >= playableTracks.Count)
            {
                errorResult = PlaybackControlResult<PlayCollectionResponse>.Failure(
                    McpErrorCodes.INVALID_PARAMETER,
                    McpErrorMapper.GetPublicMessage(McpErrorCodes.INVALID_PARAMETER),
                    new { parameter = "startTrackIndex", min = 0, max = playableTracks.Count - 1 });
                return false;
            }

            resolvedStartIndex = startTrackIndex.Value;
        }

        return true;
    }

    private PlaybackControlResult<PlaybackStateResponse> MapPlaybackStateSuccessResponse(AppIpcResponse response)
    {
        bool isKnownState = string.Equals(response.PlaybackState, PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, StringComparison.Ordinal)
            || string.Equals(response.PlaybackState, PlaybackIpcCommandHandler.PLAYBACK_STATE_PAUSED, StringComparison.Ordinal)
            || string.Equals(response.PlaybackState, PlaybackIpcCommandHandler.PLAYBACK_STATE_STOPPED, StringComparison.Ordinal);

        bool requiresTrack = string.Equals(response.PlaybackState, PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, StringComparison.Ordinal)
            || string.Equals(response.PlaybackState, PlaybackIpcCommandHandler.PLAYBACK_STATE_PAUSED, StringComparison.Ordinal);

        if (!isKnownState
            || (requiresTrack && response.Track is null)
            || !response.PositionSeconds.HasValue
            || string.IsNullOrWhiteSpace(response.PositionString)
            || !response.DurationSeconds.HasValue
            || string.IsNullOrWhiteSpace(response.DurationString)
            || !response.Volume.HasValue
            || !response.IsShuffleEnabled.HasValue
            || !response.IsRepeatEnabled.HasValue
            || !response.UserQueueCount.HasValue
            || !response.AlbumQueueCount.HasValue)
        {
            LogIpcCommunicationFailedDelegate(_logger, _pipeName, null);
            return PlaybackControlResult<PlaybackStateResponse>.Failure(
                McpErrorCodes.IPC_CONNECTION_FAILED,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.IPC_CONNECTION_FAILED));
        }

        PlayedTrackDto? trackDto = response.Track is null
            ? null
            : PlayedTrackDto.FromIpcTrackInfo(response.Track);

        var dto = new PlaybackStateResponse(
            PlaybackState: response.PlaybackState!,
            Track: trackDto,
            PositionSeconds: response.PositionSeconds.Value,
            PositionString: response.PositionString,
            DurationSeconds: response.DurationSeconds.Value,
            DurationString: response.DurationString,
            Volume: response.Volume.Value,
            IsShuffleEnabled: response.IsShuffleEnabled.Value,
            IsRepeatEnabled: response.IsRepeatEnabled.Value,
            UserQueueCount: response.UserQueueCount.Value,
            AlbumQueueCount: response.AlbumQueueCount.Value,
            IsMuted: response.IsMuted ?? false);

        return PlaybackControlResult<PlaybackStateResponse>.Success(dto);
    }

    private PlaybackControlResult<VolumeActionResponse> MapVolumeActionSuccessResponse(
        string action,
        AppIpcResponse response)
    {
        if (!response.Volume.HasValue
            || !response.IsMuted.HasValue
            || !response.PreviousVolume.HasValue)
        {
            LogIpcCommunicationFailedDelegate(_logger, _pipeName, null);
            return PlaybackControlResult<VolumeActionResponse>.Failure(
                McpErrorCodes.IPC_CONNECTION_FAILED,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.IPC_CONNECTION_FAILED));
        }

        var dto = new VolumeActionResponse(
            Action: action,
            Volume: response.Volume.Value,
            IsMuted: response.IsMuted.Value,
            PreviousVolume: response.PreviousVolume.Value);

        return PlaybackControlResult<VolumeActionResponse>.Success(dto);
    }

    private PlaybackControlResult<SeekPlaybackResponse> MapSeekPlaybackSuccessResponse(AppIpcResponse response)
    {
        bool isActiveState = string.Equals(response.PlaybackState, PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, StringComparison.Ordinal)
            || string.Equals(response.PlaybackState, PlaybackIpcCommandHandler.PLAYBACK_STATE_PAUSED, StringComparison.Ordinal);

        if (!isActiveState
            || response.Track is null
            || !response.PositionSeconds.HasValue
            || string.IsNullOrWhiteSpace(response.PositionString)
            || !response.DurationSeconds.HasValue
            || string.IsNullOrWhiteSpace(response.DurationString)
            || !response.Percentage.HasValue)
        {
            LogIpcCommunicationFailedDelegate(_logger, _pipeName, null);
            return PlaybackControlResult<SeekPlaybackResponse>.Failure(
                McpErrorCodes.IPC_CONNECTION_FAILED,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.IPC_CONNECTION_FAILED));
        }

        var dto = new SeekPlaybackResponse(
            PositionSeconds: response.PositionSeconds.Value,
            PositionString: response.PositionString,
            DurationSeconds: response.DurationSeconds.Value,
            DurationString: response.DurationString,
            Percentage: response.Percentage.Value,
            PlaybackState: response.PlaybackState!,
            Track: PlayedTrackDto.FromIpcTrackInfo(response.Track));

        return PlaybackControlResult<SeekPlaybackResponse>.Success(dto);
    }

    private PlaybackControlResult<PlaybackQueueResponse> MapPlaybackQueueSuccessResponse(
        int limit,
        AppIpcResponse response)
    {
        if (!response.UserQueueCount.HasValue
            || !response.AlbumQueueCount.HasValue
            || response.UserQueueCount.Value < 0
            || response.AlbumQueueCount.Value < 0
            || response.UserQueue is null
            || response.AlbumQueue is null)
        {
            LogIpcCommunicationFailedDelegate(_logger, _pipeName, null);
            return PlaybackControlResult<PlaybackQueueResponse>.Failure(
                McpErrorCodes.IPC_CONNECTION_FAILED,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.IPC_CONNECTION_FAILED));
        }

        PlayedTrackDto? currentTrackDto = response.Track is null
            ? null
            : PlayedTrackDto.FromIpcTrackInfo(response.Track);
        List<PlayedTrackDto> userQueue = response.UserQueue
            .Select(PlayedTrackDto.FromIpcTrackInfo)
            .ToList();
        List<PlayedTrackDto> albumQueue = response.AlbumQueue
            .Select(PlayedTrackDto.FromIpcTrackInfo)
            .ToList();

        var dto = new PlaybackQueueResponse(
            CurrentTrack: currentTrackDto,
            Limit: limit,
            UserQueueCount: response.UserQueueCount.Value,
            AlbumQueueCount: response.AlbumQueueCount.Value,
            UserQueue: userQueue,
            AlbumQueue: albumQueue);

        return PlaybackControlResult<PlaybackQueueResponse>.Success(dto);
    }

    private PlaybackControlResult<EnqueueTracksResponse> MapEnqueueTracksSuccessResponse(
        AppIpcResponse response,
        List<Track>? localTracks)
    {
        bool isKnownPosition = string.Equals(response.Position, PlaybackIpcCommandHandler.QUEUE_POSITION_NEXT, StringComparison.Ordinal)
            || string.Equals(response.Position, PlaybackIpcCommandHandler.QUEUE_POSITION_LAST, StringComparison.Ordinal);

        if (!isKnownPosition
            || !response.AddedCount.HasValue
            || response.AddedCount.Value <= 0
            || !response.UserQueueCount.HasValue
            || response.UserQueueCount.Value < 0
            || !response.AlbumQueueCount.HasValue
            || response.AlbumQueueCount.Value < 0
            || response.AddedTracks is null
            || response.AddedTracks.Count == 0)
        {
            LogIpcCommunicationFailedDelegate(_logger, _pipeName, null);
            return PlaybackControlResult<EnqueueTracksResponse>.Failure(
                McpErrorCodes.IPC_CONNECTION_FAILED,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.IPC_CONNECTION_FAILED));
        }

        List<PlayedTrackDto> addedTracks = response.AddedTracks
            .Select(trackInfo =>
            {
                PlayedTrackDto trackDto = PlayedTrackDto.FromIpcTrackInfo(trackInfo);
                if (localTracks is not null)
                {
                    Track? matchedLocal = localTracks.FirstOrDefault(t =>
                        string.Equals(t.FilePath, trackInfo.FilePath, StringComparison.OrdinalIgnoreCase));
                    if (matchedLocal is not null)
                    {
                        trackDto = trackDto with { Id = matchedLocal.Id.Value };
                    }
                }

                return trackDto;
            })
            .ToList();

        var dto = new EnqueueTracksResponse(
            Position: response.Position!,
            AddedCount: response.AddedCount.Value,
            UserQueueCount: response.UserQueueCount.Value,
            AlbumQueueCount: response.AlbumQueueCount.Value,
            AddedTracks: addedTracks);

        return PlaybackControlResult<EnqueueTracksResponse>.Success(dto);
    }

    private PlaybackControlResult<PlaybackActionResponse> MapPlaybackActionSuccessResponse(
        string action,
        AppIpcResponse response)
    {
        bool isKnownState = string.Equals(response.PlaybackState, PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, StringComparison.Ordinal)
            || string.Equals(response.PlaybackState, PlaybackIpcCommandHandler.PLAYBACK_STATE_PAUSED, StringComparison.Ordinal)
            || string.Equals(response.PlaybackState, PlaybackIpcCommandHandler.PLAYBACK_STATE_STOPPED, StringComparison.Ordinal);

        bool requiresTrack = string.Equals(response.PlaybackState, PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, StringComparison.Ordinal)
            || string.Equals(response.PlaybackState, PlaybackIpcCommandHandler.PLAYBACK_STATE_PAUSED, StringComparison.Ordinal);

        if (!isKnownState || (requiresTrack && response.Track is null))
        {
            LogIpcCommunicationFailedDelegate(_logger, _pipeName, null);
            return PlaybackControlResult<PlaybackActionResponse>.Failure(
                McpErrorCodes.IPC_CONNECTION_FAILED,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.IPC_CONNECTION_FAILED));
        }

        PlayedTrackDto? trackDto = response.Track is null
            ? null
            : PlayedTrackDto.FromIpcTrackInfo(response.Track);

        var dto = new PlaybackActionResponse(
            Action: action,
            PlaybackState: response.PlaybackState!,
            Track: trackDto);

        return PlaybackControlResult<PlaybackActionResponse>.Success(dto);
    }

    private PlaybackControlResult<PlayCollectionResponse> MapCollectionSuccessResponse(
        AppIpcResponse response,
        List<Track>? localTracks)
    {
        if (string.IsNullOrWhiteSpace(response.PlaybackState)
            || response.Track is null
            || string.IsNullOrWhiteSpace(response.SourceType)
            || !response.SourceId.HasValue
            || string.IsNullOrWhiteSpace(response.SourceName)
            || !response.TotalTracks.HasValue
            || !response.IsShuffleEnabled.HasValue
            || !response.IsRepeatEnabled.HasValue)
        {
            LogIpcCommunicationFailedDelegate(_logger, _pipeName, null);
            return PlaybackControlResult<PlayCollectionResponse>.Failure(
                McpErrorCodes.IPC_CONNECTION_FAILED,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.IPC_CONNECTION_FAILED));
        }

        PlayedTrackDto trackDto = PlayedTrackDto.FromIpcTrackInfo(response.Track);
        if (localTracks is not null)
        {
            Track? matchedLocal = localTracks.FirstOrDefault(t =>
                string.Equals(t.FilePath, response.Track.FilePath, StringComparison.OrdinalIgnoreCase));
            if (matchedLocal is not null)
            {
                trackDto = trackDto with { Id = matchedLocal.Id.Value };
            }
        }

        var dto = new PlayCollectionResponse(
            SourceType: response.SourceType,
            SourceId: response.SourceId.Value,
            SourceName: response.SourceName,
            PlaybackState: response.PlaybackState,
            TotalTracks: response.TotalTracks.Value,
            IsShuffleEnabled: response.IsShuffleEnabled.Value,
            IsRepeatEnabled: response.IsRepeatEnabled.Value,
            Track: trackDto);

        return PlaybackControlResult<PlayCollectionResponse>.Success(dto);
    }

    private PlaybackControlResult<EqualizerStateResponse> MapEqualizerStateSuccessResponse(AppIpcResponse response)
    {
        if (string.IsNullOrWhiteSpace(response.EqualizerPresetName)
            || !response.IsEqualizerCustom.HasValue
            || !response.IsEqualizerEnabled.HasValue
            || !response.EqualizerPreampDb.HasValue
            || !response.IsEqualizerLimiterEnabled.HasValue
            || response.EqualizerBands is null
            || response.EqualizerBands.Count == 0)
        {
            LogIpcCommunicationFailedDelegate(_logger, _pipeName, null);
            return PlaybackControlResult<EqualizerStateResponse>.Failure(
                McpErrorCodes.IPC_CONNECTION_FAILED,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.IPC_CONNECTION_FAILED));
        }

        List<EqualizerBandDto> bands = response.EqualizerBands
            .Select(EqualizerBandDto.FromIpcBandInfo)
            .ToList();

        var dto = new EqualizerStateResponse(
            PresetName: response.EqualizerPresetName,
            IsCustom: response.IsEqualizerCustom.Value,
            IsEnabled: response.IsEqualizerEnabled.Value,
            PreampDb: response.EqualizerPreampDb.Value,
            IsLimiterEnabled: response.IsEqualizerLimiterEnabled.Value,
            Bands: bands);

        return PlaybackControlResult<EqualizerStateResponse>.Success(dto);
    }

    private PlaybackControlResult<FavoriteTrackResponse> MapFavoriteTrackSuccessResponse(AppIpcResponse response)
    {
        if (response.Track is null
            || !response.IsFavorite.HasValue
            || !response.Changed.HasValue)
        {
            LogIpcCommunicationFailedDelegate(_logger, _pipeName, null);
            return PlaybackControlResult<FavoriteTrackResponse>.Failure(
                McpErrorCodes.IPC_CONNECTION_FAILED,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.IPC_CONNECTION_FAILED));
        }

        var dto = new FavoriteTrackResponse(
            Track: PlayedTrackDto.FromIpcTrackInfo(response.Track),
            IsFavorite: response.IsFavorite.Value,
            Changed: response.Changed.Value);

        return PlaybackControlResult<FavoriteTrackResponse>.Success(dto);
    }

    private async Task<PlaybackControlResult<T>> SendCommandAsync<T>(
        AppIpcRequest request,
        Func<AppIpcResponse, PlaybackControlResult<T>> onSuccess,
        CancellationToken cancellationToken)
    {
        await using var client = new NamedPipeClientStream(
            ".",
            _pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        // 1. Named Pipe 接続確立（パイプ未存在・接続タイムアウトは WPF 本体未起動として扱う）
        try
        {
            using var connectTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectTimeoutCts.CancelAfter(_connectTimeout);
            await client.ConnectAsync(connectTimeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or FileNotFoundException)
        {
            LogWpfNotRunningDelegate(_logger, _pipeName, ex);
            return PlaybackControlResult<T>.Failure(
                McpErrorCodes.WPF_APP_NOT_RUNNING,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.WPF_APP_NOT_RUNNING));
        }
        catch (IOException ex)
        {
            LogIpcCommunicationFailedDelegate(_logger, _pipeName, ex);
            return PlaybackControlResult<T>.Failure(
                McpErrorCodes.IPC_CONNECTION_FAILED,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.IPC_CONNECTION_FAILED));
        }

        // 2. コマンド送信および応答受信（接続完了後の最新時刻で有効期限を再算出する）
        AppIpcRequest timedRequest = request with { DeadlineUtc = DateTimeOffset.UtcNow + _commandTimeout };
        AppIpcResponse? response;
        try
        {
            using var ioTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            ioTimeoutCts.CancelAfter(_commandTimeout);

            using var writer = new StreamWriter(client, Utf8NoBom, bufferSize: 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, Utf8NoBom, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);

            string requestJson = JsonSerializer.Serialize(timedRequest, IpcJsonOptions);
            await writer.WriteLineAsync(requestJson.AsMemory(), ioTimeoutCts.Token).ConfigureAwait(false);

            string? responseLine = await reader.ReadLineAsync(ioTimeoutCts.Token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(responseLine))
            {
                LogIpcCommunicationFailedDelegate(_logger, _pipeName, null);
                return PlaybackControlResult<T>.Failure(
                    McpErrorCodes.IPC_CONNECTION_FAILED,
                    McpErrorMapper.GetPublicMessage(McpErrorCodes.IPC_CONNECTION_FAILED));
            }

            response = JsonSerializer.Deserialize<AppIpcResponse>(responseLine, IpcJsonOptions);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or IOException or JsonException)
        {
            LogIpcCommunicationFailedDelegate(_logger, _pipeName, ex);
            return PlaybackControlResult<T>.Failure(
                McpErrorCodes.IPC_CONNECTION_FAILED,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.IPC_CONNECTION_FAILED));
        }

        if (response is null)
        {
            LogIpcCommunicationFailedDelegate(_logger, _pipeName, null);
            return PlaybackControlResult<T>.Failure(
                McpErrorCodes.IPC_CONNECTION_FAILED,
                McpErrorMapper.GetPublicMessage(McpErrorCodes.IPC_CONNECTION_FAILED));
        }

        if (response.Ok)
        {
            return onSuccess(response);
        }

        string mappedErrorCode = MapIpcErrorCode(response.ErrorCode);
        string diagnostic = string.IsNullOrWhiteSpace(response.Error) ? "(詳細なし)" : response.Error;
        LogIpcErrorResponseDelegate(_logger, mappedErrorCode, diagnostic, null);

        return CreateReasonFailure<T>(mappedErrorCode, response.ErrorReason);
    }

    private static PlaybackControlResult<T> CreateReasonFailure<T>(string mappedErrorCode, string? errorReason)
    {
        if (string.Equals(errorReason, AppIpcErrorReasons.AMBIGUOUS_ALBUM, StringComparison.OrdinalIgnoreCase))
        {
            return PlaybackControlResult<T>.Failure(
                mappedErrorCode,
                "同名のアルバムが複数存在するため一意に特定できません。albumId または artist を指定して再試行してください。",
                new { reason = AppIpcErrorReasons.AMBIGUOUS_ALBUM, parameters = AmbiguousAlbumParameters });
        }

        if (string.Equals(errorReason, AppIpcErrorReasons.AMBIGUOUS_PLAYLIST, StringComparison.OrdinalIgnoreCase))
        {
            return PlaybackControlResult<T>.Failure(
                mappedErrorCode,
                "同名のプレイリストが複数存在するため一意に特定できません。playlistId を指定して再試行してください。",
                new { reason = AppIpcErrorReasons.AMBIGUOUS_PLAYLIST, parameters = AmbiguousPlaylistParameters });
        }

        if (string.Equals(errorReason, AppIpcErrorReasons.NO_ACTIVE_TRACK, StringComparison.OrdinalIgnoreCase))
        {
            return PlaybackControlResult<T>.Failure(
                mappedErrorCode,
                "現在再生中または一時停止中のトラックが存在しないため、操作を実行できません。先に play_track / play_album / play_playlist で再生を開始してから再試行してください。",
                new { reason = AppIpcErrorReasons.NO_ACTIVE_TRACK });
        }

        return PlaybackControlResult<T>.Failure(
            mappedErrorCode,
            McpErrorMapper.GetPublicMessage(mappedErrorCode));
    }

    private static string MapIpcErrorCode(string? ipcErrorCode)
    {
        if (string.IsNullOrWhiteSpace(ipcErrorCode))
        {
            return McpErrorCodes.INTERNAL_ERROR;
        }

        return ipcErrorCode.ToUpperInvariant() switch
        {
            AppIpcErrorCodes.INVALID_PARAMETER => McpErrorCodes.INVALID_PARAMETER,
            AppIpcErrorCodes.NOT_FOUND => McpErrorCodes.NOT_FOUND,
            AppIpcErrorCodes.FILE_NOT_FOUND => McpErrorCodes.FILE_NOT_FOUND,
            McpErrorCodes.WPF_APP_NOT_RUNNING => McpErrorCodes.WPF_APP_NOT_RUNNING,
            McpErrorCodes.IPC_CONNECTION_FAILED => McpErrorCodes.IPC_CONNECTION_FAILED,
            _ => McpErrorCodes.INTERNAL_ERROR,
        };
    }
}
