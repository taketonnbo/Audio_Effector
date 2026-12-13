using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using NLog;

namespace AudioEffector.Infrastructure.Ipc;

/// <summary>
/// Audio Effector（WPF 本体）側で MCP サーバからの Named Pipe IPC 接続および制御コマンドを受け付ける軽量サーバです。
/// </summary>
public sealed class AppIpcServer : IDisposable
{
    /// <summary>
    /// 疎通確認（ping）コマンド名。
    /// </summary>
    public const string COMMAND_PING = "ping";

    /// <summary>
    /// 楽曲再生開始（play_track）コマンド名。
    /// </summary>
    public const string COMMAND_PLAY_TRACK = "play_track";

    /// <summary>
    /// アルバム再生開始（play_album）コマンド名。
    /// </summary>
    public const string COMMAND_PLAY_ALBUM = "play_album";

    /// <summary>
    /// プレイリスト再生開始（play_playlist）コマンド名。
    /// </summary>
    public const string COMMAND_PLAY_PLAYLIST = "play_playlist";

    /// <summary>
    /// 再生状態取得（get_playback_state）コマンド名。
    /// </summary>
    public const string COMMAND_GET_PLAYBACK_STATE = "get_playback_state";

    /// <summary>
    /// 再生キュー取得（get_playback_queue）コマンド名。
    /// </summary>
    public const string COMMAND_GET_PLAYBACK_QUEUE = "get_playback_queue";

    /// <summary>
    /// 再生キュー追加（enqueue_tracks）コマンド名。
    /// </summary>
    public const string COMMAND_ENQUEUE_TRACKS = "enqueue_tracks";

    /// <summary>
    /// 一時停止（pause_playback）コマンド名。
    /// </summary>
    public const string COMMAND_PAUSE_PLAYBACK = "pause_playback";

    /// <summary>
    /// 再生再開（resume_playback）コマンド名。
    /// </summary>
    public const string COMMAND_RESUME_PLAYBACK = "resume_playback";

    /// <summary>
    /// 再生停止（stop_playback）コマンド名。
    /// </summary>
    public const string COMMAND_STOP_PLAYBACK = "stop_playback";

    /// <summary>
    /// 次の曲（next_track）コマンド名。
    /// </summary>
    public const string COMMAND_NEXT_TRACK = "next_track";

    /// <summary>
    /// 前の曲（previous_track）コマンド名。
    /// </summary>
    public const string COMMAND_PREVIOUS_TRACK = "previous_track";

    /// <summary>
    /// 音量変更（set_volume）コマンド名。
    /// </summary>
    public const string COMMAND_SET_VOLUME = "set_volume";

    /// <summary>
    /// ミュート切替（toggle_mute）コマンド名。
    /// </summary>
    public const string COMMAND_TOGGLE_MUTE = "toggle_mute";

    /// <summary>
    /// 再生位置シーク（seek_playback）コマンド名。
    /// </summary>
    public const string COMMAND_SEEK_PLAYBACK = "seek_playback";

    /// <summary>
    /// イコライザー現在状態取得（get_equalizer_state）コマンド名。
    /// </summary>
    public const string COMMAND_GET_EQUALIZER_STATE = "get_equalizer_state";

    /// <summary>
    /// イコライザープリセット適用（apply_equalizer_preset）コマンド名。
    /// </summary>
    public const string COMMAND_APPLY_EQUALIZER_PRESET = "apply_equalizer_preset";

    /// <summary>
    /// イコライザーバンド・パラメータ設定（set_equalizer_bands）コマンド名。
    /// </summary>
    public const string COMMAND_SET_EQUALIZER_BANDS = "set_equalizer_bands";

    /// <summary>
    /// お気に入り登録・解除（set_favorite）コマンド名。
    /// </summary>
    public const string COMMAND_SET_FAVORITE = "set_favorite";

    /// <summary>
    /// プレイリスト変更同期通知（sync_playlists）コマンド名。
    /// </summary>
    public const string COMMAND_SYNC_PLAYLISTS = "sync_playlists";

    /// <summary>
    /// イコライザープリセット変更同期通知（sync_equalizer_presets）コマンド名。
    /// </summary>
    public const string COMMAND_SYNC_EQUALIZER_PRESETS = "sync_equalizer_presets";

    /// <summary>
    /// スマートタグ変更同期通知（sync_smart_tags）コマンド名。
    /// </summary>
    public const string COMMAND_SYNC_SMART_TAGS = "sync_smart_tags";

    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly TimeSpan ClientRequestTimeout = TimeSpan.FromSeconds(5);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    private readonly string _pipeName;
    private readonly IAppIpcCommandHandler? _commandHandler;
    private readonly CancellationTokenSource _cts = new();
    private Task? _listenTask;
    private bool _started;
    private bool _disposed;

    /// <summary>
    /// 既定のユーザー専用パイプ名で <see cref="AppIpcServer"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="commandHandler">疎通確認以外の IPC コマンドを処理するハンドラ（任意）。</param>
    public AppIpcServer(IAppIpcCommandHandler? commandHandler = null)
        : this(IpcPipeNameResolver.GetDefaultPipeName(), commandHandler)
    {
    }

    /// <summary>
    /// 指定されたパイプ名で <see cref="AppIpcServer"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="pipeName">待受に使用する Named Pipe 名。</param>
    /// <param name="commandHandler">疎通確認以外の IPC コマンドを処理するハンドラ（任意）。</param>
    public AppIpcServer(string pipeName, IAppIpcCommandHandler? commandHandler = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        _pipeName = pipeName;
        _commandHandler = commandHandler;
    }

    /// <summary>
    /// 待受に使用している Named Pipe 名を取得します。
    /// </summary>
    public string PipeName => _pipeName;

    /// <summary>
    /// バックグラウンドでの Named Pipe 待受を開始します。
    /// </summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
        {
            return;
        }

        _started = true;
        _listenTask = Task.Run(() => ListenLoopAsync(_cts.Token));
        Logger.Info(CultureInfo.InvariantCulture, "Named Pipe IPC サーバの待受を開始しました（PipeName: {0}）。", _pipeName);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts.Cancel();

        if (_listenTask is not null)
        {
            try
            {
                _listenTask.Wait(TimeSpan.FromSeconds(1));
            }
            catch (AggregateException)
            {
                // キャンセル終了時の集約例外は無視する
            }
            catch (OperationCanceledException)
            {
                // キャンセル終了は無視する
            }
        }

        _cts.Dispose();
    }

    private async Task ListenLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            NamedPipeServerStream? serverStream = null;
            try
            {
#pragma warning disable CA2000 // 接続成功時は HandleClientAsync へ所有権を移譲し、例外時は catch で Dispose する
                serverStream = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
#pragma warning restore CA2000

                await serverStream.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                NamedPipeServerStream connectedStream = serverStream;
                serverStream = null;
                _ = Task.Run(() => HandleClientAsync(connectedStream, cancellationToken), CancellationToken.None);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                serverStream?.Dispose();
                break;
            }
            catch (Exception ex)
            {
                serverStream?.Dispose();
                Logger.Warn(ex, "Named Pipe IPC サーバの待受中にエラーが発生しました。");
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream stream, CancellationToken cancellationToken)
    {
        await using (stream.ConfigureAwait(false))
        {
            try
            {
                using var requestTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                requestTimeoutCts.CancelAfter(ClientRequestTimeout);

                using var reader = new StreamReader(stream, Utf8NoBom, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
                using var writer = new StreamWriter(stream, Utf8NoBom, bufferSize: 1024, leaveOpen: true) { AutoFlush = true };

                string? requestLine = await reader.ReadLineAsync(requestTimeoutCts.Token).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(requestLine))
                {
                    return;
                }

                string responseJson = await ProcessRequestLineAsync(requestLine, requestTimeoutCts.Token).ConfigureAwait(false);
                await writer.WriteLineAsync(responseJson.AsMemory(), requestTimeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // クライアントタイムアウトまたはサーバ停止時は静かに終了する
            }
            catch (IOException)
            {
                // クライアント側切断時は静かに終了する
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "Named Pipe IPC クライアント処理中に予期しないエラーが発生しました。");
            }
        }
    }

    private async Task<string> ProcessRequestLineAsync(string requestLine, CancellationToken cancellationToken)
    {
        AppIpcRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<AppIpcRequest>(requestLine, JsonOptions);
        }
        catch (JsonException)
        {
            return SerializeResponse(AppIpcResponse.Failure(AppIpcErrorCodes.INVALID_JSON, "invalid_json"));
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Command))
        {
            return SerializeResponse(AppIpcResponse.Failure(AppIpcErrorCodes.UNSUPPORTED_COMMAND, "unsupported_command"));
        }

        if (string.Equals(request.Command, COMMAND_PING, StringComparison.OrdinalIgnoreCase))
        {
            return SerializeResponse(AppIpcResponse.SuccessPing());
        }

        if (_commandHandler is null)
        {
            return SerializeResponse(AppIpcResponse.Failure(AppIpcErrorCodes.UNSUPPORTED_COMMAND, "unsupported_command"));
        }

        CancellationTokenSource? deadlineCts = null;
        CancellationToken effectiveToken = cancellationToken;
        if (request.DeadlineUtc.HasValue)
        {
            TimeSpan remaining = request.DeadlineUtc.Value - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                throw new OperationCanceledException("IPC リクエストの有効期限を超過しているため処理を中止します。");
            }

            deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadlineCts.CancelAfter(remaining);
            effectiveToken = deadlineCts.Token;
        }

        try
        {
            AppIpcResponse response = await _commandHandler.HandleAsync(request, effectiveToken).ConfigureAwait(false);
            return SerializeResponse(response);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Named Pipe IPC コマンド処理中に予期しないエラーが発生しました（Command: {0}）。", request.Command);
            return SerializeResponse(AppIpcResponse.Failure(AppIpcErrorCodes.INTERNAL_ERROR, "internal_error"));
        }
        finally
        {
            deadlineCts?.Dispose();
        }
    }

    private static string SerializeResponse(AppIpcResponse response)
    {
        return JsonSerializer.Serialize(response, JsonOptions);
    }
}
