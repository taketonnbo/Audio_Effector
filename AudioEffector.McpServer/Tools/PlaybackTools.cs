using System.ComponentModel;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.McpServer.Dtos;
using AudioEffector.McpServer.Gateways;
using AudioEffector.McpServer.Protocol;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace AudioEffector.McpServer.Tools;

/// <summary>
/// 起動中の Audio Effector（WPF 本体）と連携して楽曲の再生制御を行う MCP ツール群です。
/// </summary>
[McpServerToolType]
public sealed class PlaybackTools
{
    private const int DEFAULT_QUEUE_LIMIT = 50;
    private const int MIN_QUEUE_LIMIT = 1;
    private const int MAX_QUEUE_LIMIT = 200;
    private const string QUEUE_POSITION_NEXT = "next";
    private const string QUEUE_POSITION_LAST = "last";

    private static readonly string[] RequiredTrackParameters = ["trackId", "filePath"];
    private static readonly string[] RequiredAlbumParameters = ["albumId", "albumName"];
    private static readonly string[] RequiredPlaylistParameters = ["playlistId", "playlistName"];
    private static readonly string[] RequiredEnqueueParameters = ["trackIds", "filePaths", "albumId"];
    private static readonly string[] RequiredVolumeParameters = ["volume", "delta"];
    private static readonly string[] RequiredSeekParameters = ["positionSeconds", "percentage", "offsetSeconds"];
    private static readonly string[] ValidQueuePositions = [QUEUE_POSITION_NEXT, QUEUE_POSITION_LAST];

    private readonly IPlaybackControlGateway _playbackGateway;
    private readonly ILogger<PlaybackTools> _logger;

    /// <summary>
    /// <see cref="PlaybackTools"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="playbackGateway">再生制御ゲートウェイ。</param>
    /// <param name="logger">診断ロガー。</param>
    public PlaybackTools(
        IPlaybackControlGateway playbackGateway,
        ILogger<PlaybackTools> logger)
    {
        ArgumentNullException.ThrowIfNull(playbackGateway);
        ArgumentNullException.ThrowIfNull(logger);

        _playbackGateway = playbackGateway;
        _logger = logger;
    }

    /// <summary>
    /// 起動中の Audio Effector の現在の再生状態・再生中トラック・再生位置・音量・再生モード・キュー件数を取得します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>現在の再生状態スナップショットを含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "get_playback_state")]
    [Description("起動中の Audio Effector の現在の再生状態（playing / paused / stopped）、再生中または一時停止中のトラック情報、現在再生位置、総再生時間、音量、ミュート状態、シャッフル・リピート状態、再生キュー件数を取得します（読み取り専用・副作用なし）。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> GetPlaybackStateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            PlaybackControlResult<PlaybackStateResponse> result = await _playbackGateway
                .GetPlaybackStateAsync(cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector の現在の再生キュー（現在トラック・予約キュー・アルバム残り曲キュー）を取得します。
    /// </summary>
    /// <param name="limit">予約キュー・アルバム残り曲キューそれぞれで返却する最大トラック件数（1〜200、既定値: 50）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>現在の再生キュー情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "get_playback_queue")]
    [Description("起動中の Audio Effector の現在の再生キューを取得します（読み取り専用・副作用なし）。現在再生中のトラック（currentTrack）、ユーザーが追加した予約キュー（userQueue）、アルバム／プレイリスト残り曲キュー（albumQueue）を区別し、それぞれの総件数と楽曲一覧を順序通りに返却します。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> GetPlaybackQueueAsync(
        [Description("userQueue / albumQueue それぞれで返却する最大トラック件数（1〜200、既定値: 50。総件数は常に全件数を返却）")] int limit = DEFAULT_QUEUE_LIMIT,
        CancellationToken cancellationToken = default)
    {
        if (limit < MIN_QUEUE_LIMIT || limit > MAX_QUEUE_LIMIT)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                $"limit は {MIN_QUEUE_LIMIT}〜{MAX_QUEUE_LIMIT} の範囲で指定してください。",
                new { parameter = "limit", min = MIN_QUEUE_LIMIT, max = MAX_QUEUE_LIMIT });
        }

        try
        {
            PlaybackControlResult<PlaybackQueueResponse> result = await _playbackGateway
                .GetPlaybackQueueAsync(limit, cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector の再生キューへ、指定した楽曲（単曲・複数曲）またはアルバムを追加します。
    /// </summary>
    /// <param name="trackIds">キューへ追加するトラック ID（GUID 文字列）の一覧（任意）。</param>
    /// <param name="filePaths">キューへ追加する音声ファイルの絶対パス一覧（任意）。</param>
    /// <param name="albumId">アルバム単位でキューへ追加する場合のアルバム ID（GUID 文字列、任意）。</param>
    /// <param name="position">キューへの追加位置（<c>next</c>: 次に再生 / <c>last</c>: キュー末尾に追加、既定値: <c>last</c>）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>キュー追加結果および追加されたトラック一覧を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "enqueue_tracks")]
    [Description("起動中の Audio Effector の再生キューへ、指定した楽曲（trackIds / filePaths）またはアルバム（albumId）を追加します。現在再生中の楽曲やウィンドウ状態（通常メイン画面／ミニプレイヤー）を中断・変更せずに、position: \"next\"（次に再生）または \"last\"（キュー末尾に追加）で予約できます。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> EnqueueTracksAsync(
        [Description("キューへ追加するトラック ID（GUID 文字列）の一覧（filePaths / albumId 未指定時は必須）")] string[]? trackIds = null,
        [Description("キューへ追加する音声ファイルの絶対パス一覧（trackIds / albumId 未指定時は必須）")] string[]? filePaths = null,
        [Description("アルバム単位でキューへ追加する場合の AlbumId（GUID 文字列、trackIds / filePaths 未指定時は必須）")] string? albumId = null,
        [Description("キューへの追加位置（\"next\": 次に再生 / \"last\": キュー末尾に追加、既定値: \"last\"）")] string? position = QUEUE_POSITION_LAST,
        CancellationToken cancellationToken = default)
    {
        bool hasTrackIds = trackIds is { Length: > 0 };
        bool hasFilePaths = filePaths is { Length: > 0 };
        bool hasAlbumId = !string.IsNullOrWhiteSpace(albumId);

        if (!hasTrackIds && !hasFilePaths && !hasAlbumId)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "trackIds、filePaths、albumId のいずれかを 1 件以上指定してください。",
                new { parameters = RequiredEnqueueParameters });
        }

        string normalizedPosition = position is null
            ? QUEUE_POSITION_LAST
            : position.Trim().ToLowerInvariant();

        bool playNext;
        if (string.Equals(normalizedPosition, QUEUE_POSITION_NEXT, StringComparison.Ordinal))
        {
            playNext = true;
        }
        else if (string.Equals(normalizedPosition, QUEUE_POSITION_LAST, StringComparison.Ordinal))
        {
            playNext = false;
        }
        else
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "position には \"next\" または \"last\" を指定してください。",
                new { parameter = "position", allowed = ValidQueuePositions });
        }

        List<TrackId>? parsedTrackIds = null;
        if (hasTrackIds)
        {
            parsedTrackIds = new List<TrackId>(trackIds!.Length);
            foreach (string rawTrackId in trackIds)
            {
                if (string.IsNullOrWhiteSpace(rawTrackId)
                    || !Guid.TryParse(rawTrackId.Trim(), out Guid parsedGuid)
                    || parsedGuid == Guid.Empty)
                {
                    return McpResponseFormatter.Error(
                        McpErrorCodes.INVALID_PARAMETER,
                        "trackIds には有効な GUID 文字列を指定してください。",
                        new { parameter = "trackIds" });
                }

                parsedTrackIds.Add(TrackId.From(parsedGuid));
            }
        }

        List<string>? normalizedFilePaths = null;
        if (hasFilePaths)
        {
            normalizedFilePaths = new List<string>(filePaths!.Length);
            foreach (string rawFilePath in filePaths)
            {
                if (string.IsNullOrWhiteSpace(rawFilePath))
                {
                    return McpResponseFormatter.Error(
                        McpErrorCodes.INVALID_PARAMETER,
                        "filePaths に空のファイルパスは指定できません。",
                        new { parameter = "filePaths" });
                }

                string trimmedPath = rawFilePath.Trim();
                if (!Path.IsPathFullyQualified(trimmedPath))
                {
                    return McpResponseFormatter.Error(
                        McpErrorCodes.INVALID_PARAMETER,
                        "filePaths には絶対パスを指定してください。",
                        new { parameter = "filePaths" });
                }

                normalizedFilePaths.Add(trimmedPath);
            }
        }

        AlbumId? parsedAlbumId = null;
        if (hasAlbumId)
        {
            if (!Guid.TryParse(albumId!.Trim(), out Guid parsedAlbumGuid) || parsedAlbumGuid == Guid.Empty)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "albumId には有効な GUID 文字列を指定してください。",
                    new { parameter = "albumId" });
            }

            parsedAlbumId = AlbumId.From(parsedAlbumGuid);
        }

        try
        {
            PlaybackControlResult<EnqueueTracksResponse> result = await _playbackGateway
                .EnqueueTracksAsync(
                    parsedTrackIds,
                    normalizedFilePaths,
                    parsedAlbumId,
                    playNext,
                    cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector の再生を一時停止します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>一時停止後の再生状態およびトラック情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "pause_playback")]
    [Description("起動中の Audio Effector の再生を一時停止します（すでに一時停止中の場合は状態を維持して paused を返します）。ウィンドウ状態は変更しません。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> PausePlaybackAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            PlaybackControlResult<PlaybackActionResponse> result = await _playbackGateway
                .PausePlaybackAsync(cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector の一時停止中の再生を再開します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>再開後の再生状態およびトラック情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "resume_playback")]
    [Description("起動中の Audio Effector の一時停止中の再生を再開します（すでに再生中の場合は状態を維持して playing を返します）。ウィンドウ状態は変更しません。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> ResumePlaybackAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            PlaybackControlResult<PlaybackActionResponse> result = await _playbackGateway
                .ResumePlaybackAsync(cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector の再生を停止します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>停止後の再生状態を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "stop_playback")]
    [Description("起動中の Audio Effector の再生を停止します（すでに停止中の場合は状態を維持して stopped を返します）。ウィンドウ状態は変更しません。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> StopPlaybackAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            PlaybackControlResult<PlaybackActionResponse> result = await _playbackGateway
                .StopPlaybackAsync(cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector で次の楽曲へ移動します。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>移動後の再生状態およびトラック情報（次曲なし時は stopped / track: null）を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "next_track")]
    [Description("起動中の Audio Effector で再生キューの次の曲へ移動します（次曲がない場合は停止状態 stopped / track: null を返します）。ウィンドウ状態は変更しません。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> NextTrackAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            PlaybackControlResult<PlaybackActionResponse> result = await _playbackGateway
                .NextTrackAsync(cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector で前の楽曲（または現在曲の先頭）へ戻ります。
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>移動後の再生状態およびトラック情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "previous_track")]
    [Description("起動中の Audio Effector で前の曲（再生位置が 3 秒超の場合は現在曲の先頭、先頭曲かつリピート有効時は末尾曲）へ戻ります。ウィンドウ状態は変更しません。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> PreviousTrackAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            PlaybackControlResult<PlaybackActionResponse> result = await _playbackGateway
                .PreviousTrackAsync(cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector の音量を絶対値または相対増減値で変更します。
    /// </summary>
    /// <param name="volume">設定する音量値（0.0〜1.0、絶対指定。<paramref name="delta"/> と排他）。</param>
    /// <param name="delta">現在音量からの相対増減値（-1.0〜+1.0、結果は 0.0〜1.0 にクランプ。<paramref name="volume"/> と排他）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>変更後の音量・ミュート状態を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "set_volume")]
    [Description("起動中の Audio Effector の音量を絶対値（volume: 0.0〜1.0）または相対増減値（delta: -1.0〜+1.0、結果は 0.0〜1.0 にクランプ）で変更します。ミュート中に 0 より大きい音量を設定した場合はミュートを自動解除し、WPF 本体の音量スライダー・音声出力へリアルタイム同期します。ウィンドウ状態は変更しません。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> SetVolumeAsync(
        [Description("設定する音量値（0.0〜1.0、絶対指定。delta と同時指定不可）")] float? volume = null,
        [Description("現在音量からの相対増減値（-1.0〜+1.0、結果は 0.0〜1.0 にクランプ。volume と同時指定不可）")] float? delta = null,
        CancellationToken cancellationToken = default)
    {
        bool hasVolume = volume.HasValue;
        bool hasDelta = delta.HasValue;

        if (!hasVolume && !hasDelta)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "volume または delta のいずれかを指定してください。",
                new { parameters = RequiredVolumeParameters });
        }

        if (hasVolume && hasDelta)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "volume と delta は同時に指定できません。いずれか一方のみを指定してください。",
                new { parameters = RequiredVolumeParameters });
        }

        if (hasVolume)
        {
            float vol = volume!.Value;
            if (!float.IsFinite(vol) || vol < 0.0f || vol > 1.0f)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "volume は 0.0〜1.0 の範囲で指定してください。",
                    new { parameter = "volume", min = 0.0f, max = 1.0f });
            }
        }

        if (hasDelta)
        {
            float d = delta!.Value;
            if (!float.IsFinite(d) || d < -1.0f || d > 1.0f)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "delta は -1.0〜1.0 の範囲で指定してください。",
                    new { parameter = "delta", min = -1.0f, max = 1.0f });
            }
        }

        try
        {
            PlaybackControlResult<VolumeActionResponse> result = await _playbackGateway
                .SetVolumeAsync(volume, delta, cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector のミュート状態を設定または反転します。
    /// </summary>
    /// <param name="muted">設定するミュート状態（<see langword="true"/>: ミュート / <see langword="false"/>: 解除 / 省略時: 現在の状態を反転）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>変更後の音量・ミュート状態を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "toggle_mute")]
    [Description("起動中の Audio Effector のミュート状態を切り替えます。muted を指定した場合はその状態へ冪等に設定し、省略した場合は現在のミュート状態を反転します。ミュート解除時はミュート前の音量を復元し、WPF 本体のミュートボタン・音量スライダーへリアルタイム同期します。ウィンドウ状態は変更しません。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> ToggleMuteAsync(
        [Description("設定するミュート状態（true: ミュート / false: ミュート解除 / 省略時: トグル）")] bool? muted = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            PlaybackControlResult<VolumeActionResponse> result = await _playbackGateway
                .ToggleMuteAsync(muted, cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector の再生位置を秒数・割合・相対オフセットのいずれかでシークします。
    /// </summary>
    /// <param name="positionSeconds">シーク先の再生位置（秒、0 以上。他 2 パラメータと排他）。</param>
    /// <param name="percentage">シーク先の再生位置割合（0.0〜1.0。他 2 パラメータと排他）。</param>
    /// <param name="offsetSeconds">現在再生位置からの相対シーク秒数（正負可。他 2 パラメータと排他）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>シーク後の再生位置・トラック情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "seek_playback")]
    [Description("起動中の Audio Effector の再生位置をシークします。positionSeconds（秒数指定・0 以上）、percentage（割合指定・0.0〜1.0）、offsetSeconds（現在位置からの相対秒数・正負可）のいずれか 1 つのみを指定してください（曲の範囲外は 0〜総再生時間へクランプ）。再生バー・再生位置表示へリアルタイム同期し、ウィンドウ状態は変更しません。停止中（アクティブトラックなし）の場合はエラーを返します。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> SeekPlaybackAsync(
        [Description("シーク先の再生位置（秒、0 以上。percentage / offsetSeconds と同時指定不可）")] double? positionSeconds = null,
        [Description("シーク先の再生位置割合（0.0〜1.0。positionSeconds / offsetSeconds と同時指定不可）")] double? percentage = null,
        [Description("現在位置からの相対シーク秒数（正負可、例: 30 / -15。positionSeconds / percentage と同時指定不可）")] double? offsetSeconds = null,
        CancellationToken cancellationToken = default)
    {
        int specifiedCount = (positionSeconds.HasValue ? 1 : 0)
            + (percentage.HasValue ? 1 : 0)
            + (offsetSeconds.HasValue ? 1 : 0);

        if (specifiedCount == 0)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "positionSeconds、percentage、offsetSeconds のいずれか 1 つを指定してください。",
                new { parameters = RequiredSeekParameters });
        }

        if (specifiedCount > 1)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "positionSeconds、percentage、offsetSeconds は同時に指定できません。いずれか 1 つのみを指定してください。",
                new { parameters = RequiredSeekParameters });
        }

        if (positionSeconds.HasValue)
        {
            double pos = positionSeconds.Value;
            if (!double.IsFinite(pos) || pos < 0.0)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "positionSeconds は 0.0 以上の有限数値で指定してください。",
                    new { parameter = "positionSeconds", min = 0.0 });
            }
        }

        if (percentage.HasValue)
        {
            double pct = percentage.Value;
            if (!double.IsFinite(pct) || pct < 0.0 || pct > 1.0)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "percentage は 0.0〜1.0 の範囲で指定してください。",
                    new { parameter = "percentage", min = 0.0, max = 1.0 });
            }
        }

        if (offsetSeconds.HasValue && !double.IsFinite(offsetSeconds.Value))
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "offsetSeconds は有限数値で指定してください。",
                new { parameter = "offsetSeconds" });
        }

        try
        {
            PlaybackControlResult<SeekPlaybackResponse> result = await _playbackGateway
                .SeekPlaybackAsync(positionSeconds, percentage, offsetSeconds, cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector で指定されたトラック ID または音声ファイルパスの楽曲再生を開始します。
    /// </summary>
    /// <param name="trackId">再生対象トラックの ID（GUID 文字列。<paramref name="filePath"/> 未指定時は必須）。</param>
    /// <param name="filePath">再生対象音声ファイルの絶対パス（<paramref name="trackId"/> 未指定時は必須）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>再生開始結果およびトラック情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "play_track")]
    [Description("起動中の Audio Effector で指定した楽曲（trackId または filePath）の再生を開始し、画面表示をリアルタイム同期します。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> PlayTrackAsync(
        [Description("再生対象トラックの TrackId（GUID 文字列。filePath 未指定時は必須）")] string? trackId = null,
        [Description("再生対象音声ファイルの絶対パス（trackId 未指定時は必須）")] string? filePath = null,
        CancellationToken cancellationToken = default)
    {
        bool hasTrackId = !string.IsNullOrWhiteSpace(trackId);
        bool hasFilePath = !string.IsNullOrWhiteSpace(filePath);

        if (!hasTrackId && !hasFilePath)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "trackId または filePath のいずれかを指定してください。",
                new { parameters = RequiredTrackParameters });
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
            PlaybackControlResult<PlayTrackResponse> result = await _playbackGateway
                .PlayTrackAsync(parsedTrackId, normalizedFilePath, cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector で指定されたアルバム全体の再生を開始し、残りの収録曲を再生キューへ展開します。
    /// </summary>
    /// <param name="albumId">再生対象アルバムの ID（GUID 文字列。<paramref name="albumName"/> 未指定時は必須。両方指定時は優先）。</param>
    /// <param name="albumName">再生対象のアルバム名（<paramref name="albumId"/> 未指定時は必須）。</param>
    /// <param name="artist"><paramref name="albumName"/> 指定時の同名アルバム絞り込み用アーティスト名（任意）。</param>
    /// <param name="startTrackId">途中曲から再生する場合の開始トラック ID（GUID 文字列、任意）。</param>
    /// <param name="startTrackIndex">途中曲から再生する場合の 0 始まりインデックス（<paramref name="startTrackId"/> 優先、任意）。</param>
    /// <param name="shuffle">シャッフル再生の有効／無効（省略時は現在の本体設定を維持）。</param>
    /// <param name="repeat">リピート再生の有効／無効（省略時は現在の本体設定を維持）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>アルバム再生開始結果および開始トラック情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "play_album")]
    [Description("起動中の Audio Effector で指定したアルバム（albumId または albumName）全体の再生を開始し、残りの収録曲をキューへ展開します。シャッフル・リピート・途中曲開始に対応します。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> PlayAlbumAsync(
        [Description("再生対象アルバムの AlbumId（GUID 文字列。albumName 未指定時は必須、両方指定時は albumId 優先）")] string? albumId = null,
        [Description("再生対象のアルバム名（albumId 未指定時は必須）")] string? albumName = null,
        [Description("albumName 指定時の同名アルバム絞り込み用アーティスト名（任意）")] string? artist = null,
        [Description("途中曲から再生する場合の開始トラック ID（GUID 文字列、任意）")] string? startTrackId = null,
        [Description("途中曲から再生する場合の 0 始まりインデックス（startTrackId 優先、0 以上、任意）")] int? startTrackIndex = null,
        [Description("シャッフル再生の有効／無効（省略時は現在設定を維持）")] bool? shuffle = null,
        [Description("リピート再生の有効／無効（省略時は現在設定を維持）")] bool? repeat = null,
        CancellationToken cancellationToken = default)
    {
        bool hasAlbumId = !string.IsNullOrWhiteSpace(albumId);
        bool hasAlbumName = !string.IsNullOrWhiteSpace(albumName);

        if (!hasAlbumId && !hasAlbumName)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "albumId または albumName のいずれかを指定してください。",
                new { parameters = RequiredAlbumParameters });
        }

        AlbumId? parsedAlbumId = null;
        if (hasAlbumId)
        {
            if (!Guid.TryParse(albumId!.Trim(), out Guid parsedGuid) || parsedGuid == Guid.Empty)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "albumId には有効な GUID 文字列を指定してください。",
                    new { parameter = "albumId" });
            }

            parsedAlbumId = AlbumId.From(parsedGuid);
        }

        if (!TryValidateStartTrackParameters(startTrackId, startTrackIndex, out TrackId? parsedStartTrackId, out CallToolResult? startParamError))
        {
            return startParamError!;
        }

        string? normalizedAlbumName = hasAlbumName ? albumName!.Trim() : null;
        string? normalizedArtist = string.IsNullOrWhiteSpace(artist) ? null : artist.Trim();

        try
        {
            PlaybackControlResult<PlayCollectionResponse> result = await _playbackGateway
                .PlayAlbumAsync(
                    parsedAlbumId,
                    normalizedAlbumName,
                    normalizedArtist,
                    parsedStartTrackId,
                    startTrackIndex,
                    shuffle,
                    repeat,
                    cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector で指定されたユーザー作成プレイリストの再生を開始し、残りの収録曲を再生キューへ展開します。
    /// </summary>
    /// <param name="playlistId">再生対象プレイリストの ID（GUID 文字列。<paramref name="playlistName"/> 未指定時は必須。両方指定時は優先）。</param>
    /// <param name="playlistName">再生対象のプレイリスト名（<paramref name="playlistId"/> 未指定時は必須）。</param>
    /// <param name="startTrackId">途中曲から再生する場合の開始トラック ID（GUID 文字列、任意）。</param>
    /// <param name="startTrackIndex">途中曲から再生する場合の 0 始まりインデックス（<paramref name="startTrackId"/> 優先、任意）。</param>
    /// <param name="shuffle">シャッフル再生の有効／無効（省略時は現在の本体設定を維持）。</param>
    /// <param name="repeat">リピート再生の有効／無効（省略時は現在の本体設定を維持）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>プレイリスト再生開始結果および開始トラック情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "play_playlist")]
    [Description("起動中の Audio Effector で指定したユーザー作成プレイリスト（playlistId または playlistName）の再生を開始し、残りの収録曲をキューへ展開します。シャッフル・リピート・途中曲開始に対応します。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> PlayPlaylistAsync(
        [Description("再生対象プレイリストの PlaylistId（GUID 文字列。playlistName 未指定時は必須、両方指定時は playlistId 優先）")] string? playlistId = null,
        [Description("再生対象のプレイリスト名（playlistId 未指定時は必須）")] string? playlistName = null,
        [Description("途中曲から再生する場合の開始トラック ID（GUID 文字列、任意）")] string? startTrackId = null,
        [Description("途中曲から再生する場合の 0 始まりインデックス（startTrackId 優先、0 以上、任意）")] int? startTrackIndex = null,
        [Description("シャッフル再生の有効／無効（省略時は現在設定を維持）")] bool? shuffle = null,
        [Description("リピート再生の有効／無効（省略時は現在設定を維持）")] bool? repeat = null,
        CancellationToken cancellationToken = default)
    {
        bool hasPlaylistId = !string.IsNullOrWhiteSpace(playlistId);
        bool hasPlaylistName = !string.IsNullOrWhiteSpace(playlistName);

        if (!hasPlaylistId && !hasPlaylistName)
        {
            return McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "playlistId または playlistName のいずれかを指定してください。",
                new { parameters = RequiredPlaylistParameters });
        }

        PlaylistId? parsedPlaylistId = null;
        if (hasPlaylistId)
        {
            if (!Guid.TryParse(playlistId!.Trim(), out Guid parsedGuid) || parsedGuid == Guid.Empty)
            {
                return McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "playlistId には有効な GUID 文字列を指定してください。",
                    new { parameter = "playlistId" });
            }

            parsedPlaylistId = PlaylistId.From(parsedGuid);
        }

        if (!TryValidateStartTrackParameters(startTrackId, startTrackIndex, out TrackId? parsedStartTrackId, out CallToolResult? startParamError))
        {
            return startParamError!;
        }

        string? normalizedPlaylistName = hasPlaylistName ? playlistName!.Trim() : null;

        try
        {
            PlaybackControlResult<PlayCollectionResponse> result = await _playbackGateway
                .PlayPlaylistAsync(
                    parsedPlaylistId,
                    normalizedPlaylistName,
                    parsedStartTrackId,
                    startTrackIndex,
                    shuffle,
                    repeat,
                    cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    /// <summary>
    /// 起動中の Audio Effector で現在再生中または一時停止中の楽曲をお気に入り登録または解除します。
    /// </summary>
    /// <param name="isFavorite">設定するお気に入り状態（<see langword="true"/>: お気に入り登録 / <see langword="false"/>: お気に入り解除、既定値: <see langword="true"/>）。</param>
    /// <param name="cancellationToken">キャンセル要求トークン。</param>
    /// <returns>お気に入り設定結果および対象楽曲情報を含む統一 JSON 応答。</returns>
    [McpServerTool(Name = "favorite_current_track")]
    [Description("起動中の Audio Effector で現在再生中または一時停止中の楽曲をお気に入り登録（isFavorite: true）または解除（isFavorite: false）します。すでに期待する状態の場合は反転させず冪等に成功応答（changed: false）を返します。WPF 本体の再生バー・ミニプレイヤー・お気に入り一覧・全曲一覧へリアルタイム同期し、ウィンドウ状態や再生状態は変更しません。完全停止中（アクティブトラックなし）の場合はエラーを返します。Audio Effector 本体が未起動の場合は、先に launch_app（例: mode: \"mini_player\"）で起動してから再実行してください。")]
    public async Task<CallToolResult> FavoriteCurrentTrackAsync(
        [Description("設定するお気に入り状態（true: お気に入り登録 / false: お気に入り解除、既定値: true）")] bool isFavorite = true,
        CancellationToken cancellationToken = default)
    {
        try
        {
            PlaybackControlResult<FavoriteTrackResponse> result = await _playbackGateway
                .SetCurrentTrackFavoriteAsync(isFavorite, cancellationToken)
                .ConfigureAwait(false);

            return FormatGatewayResult(result);
        }
        catch (Exception ex)
        {
            return McpResponseFormatter.FromException(ex, _logger);
        }
    }

    private static bool TryValidateStartTrackParameters(
        string? startTrackId,
        int? startTrackIndex,
        out TrackId? parsedStartTrackId,
        out CallToolResult? errorResult)
    {
        parsedStartTrackId = null;
        errorResult = null;

        if (!string.IsNullOrWhiteSpace(startTrackId))
        {
            if (!Guid.TryParse(startTrackId.Trim(), out Guid parsedGuid) || parsedGuid == Guid.Empty)
            {
                errorResult = McpResponseFormatter.Error(
                    McpErrorCodes.INVALID_PARAMETER,
                    "startTrackId には有効な GUID 文字列を指定してください。",
                    new { parameter = "startTrackId" });
                return false;
            }

            parsedStartTrackId = TrackId.From(parsedGuid);
        }

        if (startTrackIndex.HasValue && startTrackIndex.Value < 0)
        {
            errorResult = McpResponseFormatter.Error(
                McpErrorCodes.INVALID_PARAMETER,
                "startTrackIndex には 0 以上の整数を指定してください。",
                new { parameter = "startTrackIndex", min = 0 });
            return false;
        }

        return true;
    }

    private static CallToolResult FormatGatewayResult<T>(PlaybackControlResult<T> result)
    {
        if (result.IsSuccess && result.Value is not null)
        {
            return McpResponseFormatter.Success(result.Value);
        }

        string errorCode = string.IsNullOrWhiteSpace(result.ErrorCode)
            ? McpErrorCodes.INTERNAL_ERROR
            : result.ErrorCode;
        string errorMessage = string.IsNullOrWhiteSpace(result.ErrorMessage)
            ? McpErrorMapper.GetPublicMessage(errorCode)
            : result.ErrorMessage;

        return McpResponseFormatter.Error(errorCode, errorMessage, result.Details);
    }
}
