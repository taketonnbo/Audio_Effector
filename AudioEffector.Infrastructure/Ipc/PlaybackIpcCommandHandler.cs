using System.Globalization;
using System.IO;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Infrastructure.Ipc;

/// <summary>
/// MCP サーバからの再生制御 IPC コマンド（<c>play_track</c>・<c>get_playback_state</c> 等）を解決し、
/// <see cref="IUiDispatcher"/> 経由で UI スレッド上の <see cref="IAudioService"/> へディスパッチするハンドラです。
/// </summary>
public sealed class PlaybackIpcCommandHandler : IAppIpcCommandHandler
{
    /// <summary>
    /// 再生中の状態を表す文字列。
    /// </summary>
    public const string PLAYBACK_STATE_PLAYING = "playing";

    /// <summary>
    /// 一時停止中の状態を表す文字列。
    /// </summary>
    public const string PLAYBACK_STATE_PAUSED = "paused";

    /// <summary>
    /// 停止中・未選択の状態を表す文字列。
    /// </summary>
    public const string PLAYBACK_STATE_STOPPED = "stopped";

    /// <summary>
    /// コレクション再生ソース種別（アルバム）。
    /// </summary>
    public const string SOURCE_TYPE_ALBUM = "album";

    /// <summary>
    /// コレクション再生ソース種別（プレイリスト）。
    /// </summary>
    public const string SOURCE_TYPE_PLAYLIST = "playlist";

    /// <summary>
    /// 再生キュー取得時の既定最大件数。
    /// </summary>
    public const int DEFAULT_QUEUE_LIMIT = 50;

    /// <summary>
    /// 再生キュー取得時の最小件数。
    /// </summary>
    public const int MIN_QUEUE_LIMIT = 1;

    /// <summary>
    /// 再生キュー取得時の最大件数。
    /// </summary>
    public const int MAX_QUEUE_LIMIT = 200;

    /// <summary>
    /// 再生キュー追加位置（次に再生）。
    /// </summary>
    public const string QUEUE_POSITION_NEXT = "next";

    /// <summary>
    /// 再生キュー追加位置（キュー末尾に追加）。
    /// </summary>
    public const string QUEUE_POSITION_LAST = "last";

    private readonly ITrackRepository _trackRepository;
    private readonly LibraryApplicationService _libraryService;
    private readonly PlaylistApplicationService? _playlistService;
    private readonly EqualizerApplicationService? _equalizerService;
    private readonly IAudioService _audioService;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly Func<string, bool> _fileExists;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Action<Track, bool>? _onFavoriteSynced;
    private readonly Action? _onPlaylistsSynced;
    private readonly Action? _onEqualizerPresetsSynced;
    private readonly Action? _onSmartTagsSynced;

    /// <summary>
    /// <see cref="PlaybackIpcCommandHandler"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="trackRepository">トラックリポジトリ。</param>
    /// <param name="libraryService">楽曲ライブラリアプリケーションサービス。</param>
    /// <param name="audioService">オーディオ再生サービス。</param>
    /// <param name="uiDispatcher">UI スレッドディスパッチャー。</param>
    /// <param name="playlistService">プレイリストアプリケーションサービス（<c>play_playlist</c> 対応時に指定）。</param>
    /// <param name="equalizerService">イコライザーアプリケーションサービス（イコライザー制御コマンド対応時に指定）。</param>
    /// <param name="onFavoriteSynced">お気に入り状態更新後に UI スレッド上で実行される WPF 画面同期コールバック（任意）。</param>
    /// <param name="onPlaylistsSynced">プレイリスト変更通知受領時に UI スレッド上で実行される WPF 画面同期コールバック（任意）。</param>
    /// <param name="onEqualizerPresetsSynced">イコライザープリセット変更通知受領時に UI スレッド上で実行される WPF 画面同期コールバック（任意）。</param>
    /// <param name="onSmartTagsSynced">スマートタグ変更通知受領時に UI スレッド上で実行される WPF 画面同期コールバック（任意）。</param>
    public PlaybackIpcCommandHandler(
        ITrackRepository trackRepository,
        LibraryApplicationService libraryService,
        IAudioService audioService,
        IUiDispatcher uiDispatcher,
        PlaylistApplicationService? playlistService = null,
        EqualizerApplicationService? equalizerService = null,
        Action<Track, bool>? onFavoriteSynced = null,
        Action? onPlaylistsSynced = null,
        Action? onEqualizerPresetsSynced = null,
        Action? onSmartTagsSynced = null)
        : this(trackRepository, libraryService, audioService, uiDispatcher, File.Exists, static () => DateTimeOffset.UtcNow, playlistService, equalizerService, onFavoriteSynced, onPlaylistsSynced, onEqualizerPresetsSynced, onSmartTagsSynced)
    {
    }

    /// <summary>
    /// ファイル存在確認および現在時刻取得デリゲートを差し替え可能なコンストラクタ（単体テスト用）。
    /// </summary>
    /// <param name="trackRepository">トラックリポジトリ。</param>
    /// <param name="libraryService">楽曲ライブラリアプリケーションサービス。</param>
    /// <param name="audioService">オーディオ再生サービス。</param>
    /// <param name="uiDispatcher">UI スレッドディスパッチャー。</param>
    /// <param name="fileExists">ファイル存在確認デリゲート。</param>
    /// <param name="utcNow">現在 UTC 時刻取得デリゲート（省略時は <see cref="DateTimeOffset.UtcNow"/>）。</param>
    /// <param name="playlistService">プレイリストアプリケーションサービス（任意）。</param>
    /// <param name="equalizerService">イコライザーアプリケーションサービス（任意）。</param>
    /// <param name="onFavoriteSynced">お気に入り状態更新後に UI スレッド上で実行される WPF 画面同期コールバック（任意）。</param>
    /// <param name="onPlaylistsSynced">プレイリスト変更通知受領時に UI スレッド上で実行される WPF 画面同期コールバック（任意）。</param>
    /// <param name="onEqualizerPresetsSynced">イコライザープリセット変更通知受領時に UI スレッド上で実行される WPF 画面同期コールバック（任意）。</param>
    /// <param name="onSmartTagsSynced">スマートタグ変更通知受領時に UI スレッド上で実行される WPF 画面同期コールバック（任意）。</param>
    internal PlaybackIpcCommandHandler(
        ITrackRepository trackRepository,
        LibraryApplicationService libraryService,
        IAudioService audioService,
        IUiDispatcher uiDispatcher,
        Func<string, bool> fileExists,
        Func<DateTimeOffset>? utcNow = null,
        PlaylistApplicationService? playlistService = null,
        EqualizerApplicationService? equalizerService = null,
        Action<Track, bool>? onFavoriteSynced = null,
        Action? onPlaylistsSynced = null,
        Action? onEqualizerPresetsSynced = null,
        Action? onSmartTagsSynced = null)
    {
        ArgumentNullException.ThrowIfNull(trackRepository);
        ArgumentNullException.ThrowIfNull(libraryService);
        ArgumentNullException.ThrowIfNull(audioService);
        ArgumentNullException.ThrowIfNull(uiDispatcher);
        ArgumentNullException.ThrowIfNull(fileExists);

        _trackRepository = trackRepository;
        _libraryService = libraryService;
        _playlistService = playlistService;
        _equalizerService = equalizerService;
        _audioService = audioService;
        _uiDispatcher = uiDispatcher;
        _fileExists = fileExists;
        _utcNow = utcNow ?? (static () => DateTimeOffset.UtcNow);
        _onFavoriteSynced = onFavoriteSynced;
        _onPlaylistsSynced = onPlaylistsSynced;
        _onEqualizerPresetsSynced = onEqualizerPresetsSynced;
        _onSmartTagsSynced = onSmartTagsSynced;
    }

    /// <inheritdoc />
    public async Task<AppIpcResponse> HandleAsync(AppIpcRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.Equals(request.Command, AppIpcServer.COMMAND_PLAY_TRACK, StringComparison.OrdinalIgnoreCase))
        {
            return await HandlePlayTrackAsync(request, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_PLAY_ALBUM, StringComparison.OrdinalIgnoreCase))
        {
            return await HandlePlayAlbumAsync(request, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_PLAY_PLAYLIST, StringComparison.OrdinalIgnoreCase))
        {
            return await HandlePlayPlaylistAsync(request, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_GET_PLAYBACK_STATE, StringComparison.OrdinalIgnoreCase))
        {
            return HandleGetPlaybackState(request, cancellationToken);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_GET_PLAYBACK_QUEUE, StringComparison.OrdinalIgnoreCase))
        {
            return HandleGetPlaybackQueue(request, cancellationToken);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_ENQUEUE_TRACKS, StringComparison.OrdinalIgnoreCase))
        {
            return await HandleEnqueueTracksAsync(request, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_PAUSE_PLAYBACK, StringComparison.OrdinalIgnoreCase))
        {
            return HandlePausePlayback(request, cancellationToken);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_RESUME_PLAYBACK, StringComparison.OrdinalIgnoreCase))
        {
            return await HandleResumePlaybackAsync(request, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_STOP_PLAYBACK, StringComparison.OrdinalIgnoreCase))
        {
            return HandleStopPlayback(request, cancellationToken);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_NEXT_TRACK, StringComparison.OrdinalIgnoreCase))
        {
            return await HandleNextTrackAsync(request, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_PREVIOUS_TRACK, StringComparison.OrdinalIgnoreCase))
        {
            return await HandlePreviousTrackAsync(request, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_SET_VOLUME, StringComparison.OrdinalIgnoreCase))
        {
            return HandleSetVolume(request, cancellationToken);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_TOGGLE_MUTE, StringComparison.OrdinalIgnoreCase))
        {
            return HandleToggleMute(request, cancellationToken);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_SEEK_PLAYBACK, StringComparison.OrdinalIgnoreCase))
        {
            return HandleSeekPlayback(request, cancellationToken);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_GET_EQUALIZER_STATE, StringComparison.OrdinalIgnoreCase))
        {
            return HandleGetEqualizerState(request, cancellationToken);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_APPLY_EQUALIZER_PRESET, StringComparison.OrdinalIgnoreCase))
        {
            return await HandleApplyEqualizerPresetAsync(request, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_SET_EQUALIZER_BANDS, StringComparison.OrdinalIgnoreCase))
        {
            return await HandleSetEqualizerBandsAsync(request, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_SET_FAVORITE, StringComparison.OrdinalIgnoreCase))
        {
            return await HandleSetFavoriteAsync(request, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_SYNC_PLAYLISTS, StringComparison.OrdinalIgnoreCase))
        {
            return HandleSyncPlaylists(request, cancellationToken);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_SYNC_EQUALIZER_PRESETS, StringComparison.OrdinalIgnoreCase))
        {
            return HandleSyncEqualizerPresets(request, cancellationToken);
        }

        if (string.Equals(request.Command, AppIpcServer.COMMAND_SYNC_SMART_TAGS, StringComparison.OrdinalIgnoreCase))
        {
            return HandleSyncSmartTags(request, cancellationToken);
        }

        return AppIpcResponse.Failure(AppIpcErrorCodes.UNSUPPORTED_COMMAND, "unsupported_command");
    }

    private AppIpcResponse HandlePausePlayback(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        AppIpcResponse? response = null;
        bool aborted = false;

        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            Track? currentTrack = _audioService.CurrentTrack;
            if (_audioService.IsPaused && currentTrack is not null)
            {
                response = AppIpcResponse.SuccessPlaybackControl(PLAYBACK_STATE_PAUSED, CreateTrackInfo(currentTrack));
                return;
            }

            if (!_audioService.IsPlaying || currentTrack is null)
            {
                response = AppIpcResponse.Failure(
                    AppIpcErrorCodes.NOT_FOUND,
                    "現在再生中または一時停止中のトラックが存在しないため一時停止できません。",
                    AppIpcErrorReasons.NO_ACTIVE_TRACK);
                return;
            }

            bool paused = _audioService.Pause();
            if (!paused)
            {
                response = AppIpcResponse.Failure(
                    AppIpcErrorCodes.NOT_FOUND,
                    "現在再生中または一時停止中のトラックが存在しないため一時停止できません。",
                    AppIpcErrorReasons.NO_ACTIVE_TRACK);
                return;
            }

            Track? trackAfterPause = _audioService.CurrentTrack ?? currentTrack;
            response = AppIpcResponse.SuccessPlaybackControl(PLAYBACK_STATE_PAUSED, CreateTrackInfo(trackAfterPause));
        });

        if (aborted || response is null)
        {
            throw new OperationCanceledException("要求期限を超過したため一時停止処理を中止しました。", cancellationToken);
        }

        return response;
    }

    private async Task<AppIpcResponse> HandleResumePlaybackAsync(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        AppIpcResponse? immediateResponse = null;
        Task<bool>? resumeTask = null;
        bool aborted = false;

        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            Track? currentTrack = _audioService.CurrentTrack;
            if (_audioService.IsPlaying && currentTrack is not null)
            {
                immediateResponse = AppIpcResponse.SuccessPlaybackControl(PLAYBACK_STATE_PLAYING, CreateTrackInfo(currentTrack));
                return;
            }

            bool hasQueueTracks = (_audioService.UserQueue?.Count ?? 0) > 0
                || (_audioService.AlbumQueue?.Count ?? 0) > 0;
            if (!_audioService.IsPaused && currentTrack is null && !hasQueueTracks)
            {
                immediateResponse = AppIpcResponse.Failure(
                    AppIpcErrorCodes.NOT_FOUND,
                    "再開対象のトラックが存在しません。",
                    AppIpcErrorReasons.NO_ACTIVE_TRACK);
                return;
            }

            resumeTask = _audioService.ResumeAsync(cancellationToken);
        });

        if (aborted)
        {
            throw new OperationCanceledException("要求期限を超過したため再生再開処理を中止しました。", cancellationToken);
        }

        if (immediateResponse is not null)
        {
            return immediateResponse;
        }

        if (resumeTask is null)
        {
            throw new OperationCanceledException("要求期限を超過したため再生再開処理を中止しました。", cancellationToken);
        }

        bool resumed = await resumeTask.ConfigureAwait(false);
        if (!resumed)
        {
            ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.NOT_FOUND,
                "再開対象のトラックが存在しないか、再生を再開できませんでした。",
                AppIpcErrorReasons.NO_ACTIVE_TRACK);
        }

        return CaptureTransportResultOnUiThread(PLAYBACK_STATE_PLAYING, request.DeadlineUtc, cancellationToken);
    }

    private AppIpcResponse HandleStopPlayback(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        AppIpcResponse? response = null;
        bool aborted = false;

        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            if (_audioService.IsPlaying || _audioService.IsPaused || _audioService.CurrentTrack is not null)
            {
                _audioService.Stop();
            }

            response = AppIpcResponse.SuccessPlaybackControl(PLAYBACK_STATE_STOPPED, track: null);
        });

        if (aborted || response is null)
        {
            throw new OperationCanceledException("要求期限を超過したため停止処理を中止しました。", cancellationToken);
        }

        return response;
    }

    private async Task<AppIpcResponse> HandleNextTrackAsync(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        Task<NextTrackResult>? nextTask = null;
        bool aborted = false;

        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            nextTask = _audioService.NextAsync(cancellationToken);
        });

        if (aborted || nextTask is null)
        {
            throw new OperationCanceledException("要求期限を超過したため次曲移動処理を中止しました。", cancellationToken);
        }

        NextTrackResult nextResult = await nextTask.ConfigureAwait(false);
        switch (nextResult)
        {
            case NextTrackResult.Started:
            case NextTrackResult.DelegatedToPlaylistEnded:
                return CaptureTransportResultOnUiThread(PLAYBACK_STATE_PLAYING, request.DeadlineUtc, cancellationToken);

            case NextTrackResult.StoppedAtEnd:
                ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);
                return AppIpcResponse.SuccessPlaybackControl(PLAYBACK_STATE_STOPPED, track: null);

            default:
                ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INTERNAL_ERROR,
                    "次の楽曲の再生開始に失敗しました。");
        }
    }

    private async Task<AppIpcResponse> HandlePreviousTrackAsync(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        AppIpcResponse? immediateResponse = null;
        Task<bool>? previousTask = null;
        bool aborted = false;

        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            if (_audioService.CurrentTrack is null)
            {
                immediateResponse = AppIpcResponse.Failure(
                    AppIpcErrorCodes.NOT_FOUND,
                    "現在再生中または一時停止中のトラックが存在しないため前の曲へ戻れません。",
                    AppIpcErrorReasons.NO_ACTIVE_TRACK);
                return;
            }

            previousTask = _audioService.PreviousAsync(cancellationToken);
        });

        if (aborted)
        {
            throw new OperationCanceledException("要求期限を超過したため前曲移動処理を中止しました。", cancellationToken);
        }

        if (immediateResponse is not null)
        {
            return immediateResponse;
        }

        if (previousTask is null)
        {
            throw new OperationCanceledException("要求期限を超過したため前曲移動処理を中止しました。", cancellationToken);
        }

        bool moved = await previousTask.ConfigureAwait(false);
        if (!moved)
        {
            ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INTERNAL_ERROR,
                "前の楽曲の再生開始に失敗しました。");
        }

        return CaptureTransportResultOnUiThread(defaultActiveState: PLAYBACK_STATE_PLAYING, request.DeadlineUtc, cancellationToken);
    }

    private AppIpcResponse CaptureTransportResultOnUiThread(
        string defaultActiveState,
        DateTimeOffset? deadlineUtc,
        CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(deadlineUtc, cancellationToken);

        AppIpcResponse? response = null;
        bool aborted = false;

        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(deadlineUtc))
            {
                aborted = true;
                return;
            }

            Track? currentTrack = _audioService.CurrentTrack;
            if (currentTrack is null)
            {
                response = AppIpcResponse.SuccessPlaybackControl(PLAYBACK_STATE_STOPPED, track: null);
                return;
            }

            string playbackState = _audioService.IsPaused && !_audioService.IsPlaying
                ? PLAYBACK_STATE_PAUSED
                : defaultActiveState;
            response = AppIpcResponse.SuccessPlaybackControl(playbackState, CreateTrackInfo(currentTrack));
        });

        if (aborted || response is null)
        {
            throw new OperationCanceledException("要求期限を超過したため操作結果の取得を中止しました。", cancellationToken);
        }

        return response;
    }

    private AppIpcResponse HandleGetPlaybackState(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        AppIpcResponse? snapshot = null;
        bool aborted = false;

        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            bool isPlaying = _audioService.IsPlaying;
            bool isPaused = _audioService.IsPaused;
            Track? currentTrack = _audioService.CurrentTrack;
            TimeSpan currentTime = _audioService.CurrentTime;
            TimeSpan totalTime = _audioService.TotalTime;
            float volume = _audioService.Volume;
            bool isMuted = _audioService.IsMuted;
            bool isShuffleEnabled = _audioService.IsShuffleEnabled;
            bool isRepeatEnabled = _audioService.IsRepeatEnabled;
            int userQueueCount = _audioService.UserQueue?.Count ?? 0;
            int albumQueueCount = _audioService.AlbumQueue?.Count ?? 0;

            string playbackState;
            AppIpcTrackInfo? trackInfo;
            TimeSpan position;
            TimeSpan duration;

            if (isPlaying && currentTrack is not null)
            {
                playbackState = PLAYBACK_STATE_PLAYING;
                trackInfo = CreateTrackInfo(currentTrack);
                duration = totalTime > TimeSpan.Zero ? totalTime : currentTrack.Duration;
                position = ClampPosition(currentTime, duration);
            }
            else if (isPaused && currentTrack is not null)
            {
                playbackState = PLAYBACK_STATE_PAUSED;
                trackInfo = CreateTrackInfo(currentTrack);
                duration = totalTime > TimeSpan.Zero ? totalTime : currentTrack.Duration;
                position = ClampPosition(currentTime, duration);
            }
            else
            {
                playbackState = PLAYBACK_STATE_STOPPED;
                trackInfo = null;
                position = TimeSpan.Zero;
                duration = TimeSpan.Zero;
            }

            double clampedVolume = Math.Round(Math.Clamp((double)volume, 0.0, 1.0), 4);

            snapshot = AppIpcResponse.SuccessPlaybackState(
                playbackState: playbackState,
                track: trackInfo,
                positionSeconds: Math.Round(position.TotalSeconds, 3),
                positionString: FormatDuration(position),
                durationSeconds: Math.Round(duration.TotalSeconds, 3),
                durationString: FormatDuration(duration),
                volume: clampedVolume,
                isShuffleEnabled: isShuffleEnabled,
                isRepeatEnabled: isRepeatEnabled,
                userQueueCount: userQueueCount,
                albumQueueCount: albumQueueCount,
                isMuted: isMuted);
        });

        if (aborted || snapshot is null)
        {
            throw new OperationCanceledException("要求期限を超過したため再生状態の取得を中止しました。", cancellationToken);
        }

        return snapshot;
    }

    private AppIpcResponse HandleSetVolume(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        bool hasVolume = request.Volume.HasValue;
        bool hasDelta = request.VolumeDelta.HasValue;

        if (!hasVolume && !hasDelta)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                "volume または volumeDelta のいずれかを指定してください。");
        }

        if (hasVolume && hasDelta)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                "volume と volumeDelta は同時に指定できません。");
        }

        if (hasVolume)
        {
            float vol = request.Volume!.Value;
            if (!float.IsFinite(vol) || vol < 0.0f || vol > 1.0f)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "volume は 0.0〜1.0 の範囲で指定してください。");
            }
        }

        if (hasDelta)
        {
            float delta = request.VolumeDelta!.Value;
            if (!float.IsFinite(delta) || delta < -1.0f || delta > 1.0f)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "volumeDelta は -1.0〜1.0 の範囲で指定してください。");
            }
        }

        AppIpcResponse? response = null;
        bool aborted = false;

        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            float previousRaw = Math.Clamp(_audioService.Volume, 0.0f, 1.0f);
            float targetVolume = hasVolume
                ? Math.Clamp(request.Volume!.Value, 0.0f, 1.0f)
                : Math.Clamp(previousRaw + request.VolumeDelta!.Value, 0.0f, 1.0f);

            _audioService.Volume = targetVolume;

            double currentVolume = Math.Round(Math.Clamp((double)_audioService.Volume, 0.0, 1.0), 4);
            double previousVolume = Math.Round((double)previousRaw, 4);
            bool isMuted = _audioService.IsMuted;

            response = AppIpcResponse.SuccessVolumeControl(
                volume: currentVolume,
                isMuted: isMuted,
                previousVolume: previousVolume);
        });

        if (aborted || response is null)
        {
            throw new OperationCanceledException("要求期限を超過したため音量変更処理を中止しました。", cancellationToken);
        }

        return response;
    }

    private AppIpcResponse HandleToggleMute(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        AppIpcResponse? response = null;
        bool aborted = false;

        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            double previousVolume = Math.Round(Math.Clamp((double)_audioService.Volume, 0.0, 1.0), 4);

            if (request.Muted.HasValue)
            {
                _audioService.SetMuted(request.Muted.Value);
            }
            else
            {
                _audioService.ToggleMute();
            }

            double currentVolume = Math.Round(Math.Clamp((double)_audioService.Volume, 0.0, 1.0), 4);
            bool isMuted = _audioService.IsMuted;

            response = AppIpcResponse.SuccessVolumeControl(
                volume: currentVolume,
                isMuted: isMuted,
                previousVolume: previousVolume);
        });

        if (aborted || response is null)
        {
            throw new OperationCanceledException("要求期限を超過したためミュート切替処理を中止しました。", cancellationToken);
        }

        return response;
    }

    private AppIpcResponse HandleSeekPlayback(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        int specifiedCount = (request.PositionSeconds.HasValue ? 1 : 0)
            + (request.Percentage.HasValue ? 1 : 0)
            + (request.OffsetSeconds.HasValue ? 1 : 0);

        if (specifiedCount != 1)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                "positionSeconds、percentage、offsetSeconds のいずれか 1 つを指定してください。");
        }

        if (request.PositionSeconds.HasValue)
        {
            double pos = request.PositionSeconds.Value;
            if (!double.IsFinite(pos) || pos < 0.0)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "positionSeconds は 0.0 以上の有限数値で指定してください。");
            }
        }

        if (request.Percentage.HasValue)
        {
            double pct = request.Percentage.Value;
            if (!double.IsFinite(pct) || pct < 0.0 || pct > 1.0)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "percentage は 0.0〜1.0 の範囲で指定してください。");
            }
        }

        if (request.OffsetSeconds.HasValue && !double.IsFinite(request.OffsetSeconds.Value))
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                "offsetSeconds は有限数値で指定してください。");
        }

        AppIpcResponse? response = null;
        bool aborted = false;

        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            bool isPlaying = _audioService.IsPlaying;
            bool isPaused = _audioService.IsPaused;
            Track? currentTrack = _audioService.CurrentTrack;
            TimeSpan totalTime = _audioService.TotalTime;
            TimeSpan duration = totalTime > TimeSpan.Zero ? totalTime : (currentTrack?.Duration ?? TimeSpan.Zero);

            if ((!isPlaying && !isPaused) || currentTrack is null || duration <= TimeSpan.Zero)
            {
                response = AppIpcResponse.Failure(
                    AppIpcErrorCodes.NOT_FOUND,
                    "現在再生中または一時停止中のトラックが存在しないためシークできません。",
                    AppIpcErrorReasons.NO_ACTIVE_TRACK);
                return;
            }

            double durationSeconds = duration.TotalSeconds;
            double targetSeconds;
            if (request.PositionSeconds.HasValue)
            {
                targetSeconds = Math.Clamp(request.PositionSeconds.Value, 0.0, durationSeconds);
            }
            else if (request.Percentage.HasValue)
            {
                targetSeconds = Math.Clamp(request.Percentage.Value, 0.0, 1.0) * durationSeconds;
            }
            else
            {
                double currentSeconds = _audioService.CurrentTime.TotalSeconds;
                targetSeconds = Math.Clamp(currentSeconds + request.OffsetSeconds!.Value, 0.0, durationSeconds);
            }

            double targetPercentage = Math.Clamp(targetSeconds / durationSeconds, 0.0, 1.0);
            _audioService.SeekTo(targetPercentage);

            TimeSpan targetTime = TimeSpan.FromSeconds(targetSeconds);
            string playbackState = isPlaying ? PLAYBACK_STATE_PLAYING : PLAYBACK_STATE_PAUSED;

            response = AppIpcResponse.SuccessSeekPlayback(
                playbackState: playbackState,
                positionSeconds: Math.Round(targetSeconds, 3),
                positionString: FormatDuration(targetTime),
                durationSeconds: Math.Round(durationSeconds, 3),
                durationString: FormatDuration(duration),
                percentage: Math.Round(targetPercentage, 4),
                track: CreateTrackInfo(currentTrack));
        });

        if (aborted || response is null)
        {
            throw new OperationCanceledException("要求期限を超過したためシーク処理を中止しました。", cancellationToken);
        }

        return response;
    }

    private AppIpcResponse HandleGetPlaybackQueue(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        int limit = request.Limit ?? DEFAULT_QUEUE_LIMIT;
        if (limit < MIN_QUEUE_LIMIT || limit > MAX_QUEUE_LIMIT)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                $"limit は {MIN_QUEUE_LIMIT}〜{MAX_QUEUE_LIMIT} の範囲で指定してください。");
        }

        AppIpcResponse? snapshot = null;
        bool aborted = false;

        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            Track? currentTrack = _audioService.CurrentTrack;
            IReadOnlyList<Track> userQueueSource = _audioService.UserQueue ?? Array.Empty<Track>();
            IReadOnlyList<Track> albumQueueSource = _audioService.AlbumQueue ?? Array.Empty<Track>();

            AppIpcTrackInfo? currentTrackInfo = currentTrack is null ? null : CreateTrackInfo(currentTrack);
            List<AppIpcTrackInfo> userQueue = userQueueSource
                .Take(limit)
                .Select(CreateTrackInfo)
                .ToList();
            List<AppIpcTrackInfo> albumQueue = albumQueueSource
                .Take(limit)
                .Select(CreateTrackInfo)
                .ToList();

            snapshot = AppIpcResponse.SuccessPlaybackQueue(
                currentTrack: currentTrackInfo,
                userQueueCount: userQueueSource.Count,
                albumQueueCount: albumQueueSource.Count,
                userQueue: userQueue,
                albumQueue: albumQueue);
        });

        if (aborted || snapshot is null)
        {
            throw new OperationCanceledException("要求期限を超過したため再生キューの取得を中止しました。", cancellationToken);
        }

        return snapshot;
    }

    private async Task<AppIpcResponse> HandleEnqueueTracksAsync(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        bool hasTrackIds = request.TrackIds is { Count: > 0 };
        bool hasFilePaths = request.FilePaths is { Count: > 0 };
        bool hasAlbumId = !string.IsNullOrWhiteSpace(request.AlbumId);

        if (!hasTrackIds && !hasFilePaths && !hasAlbumId)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                "trackIds、filePaths、albumId のいずれかを 1 件以上指定してください。");
        }

        var resolvedTracks = new List<Track>();

        if (hasTrackIds)
        {
            foreach (string rawTrackId in request.TrackIds!)
            {
                ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

                if (string.IsNullOrWhiteSpace(rawTrackId)
                    || !Guid.TryParse(rawTrackId.Trim(), out Guid parsedGuid)
                    || parsedGuid == Guid.Empty)
                {
                    return AppIpcResponse.Failure(
                        AppIpcErrorCodes.INVALID_PARAMETER,
                        "trackIds には有効な GUID 文字列を指定してください。");
                }

                Track? track = await _trackRepository
                    .GetByIdAsync(TrackId.From(parsedGuid), cancellationToken)
                    .ConfigureAwait(false);

                if (track is null)
                {
                    return AppIpcResponse.Failure(
                        AppIpcErrorCodes.NOT_FOUND,
                        "指定された trackId に一致するトラックが見つかりません。");
                }

                if (string.IsNullOrWhiteSpace(track.FilePath) || !_fileExists(track.FilePath))
                {
                    return AppIpcResponse.Failure(
                        AppIpcErrorCodes.FILE_NOT_FOUND,
                        "対象の音声ファイルが見つかりません。");
                }

                resolvedTracks.Add(track);
            }
        }

        if (hasFilePaths)
        {
            foreach (string rawFilePath in request.FilePaths!)
            {
                ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

                if (string.IsNullOrWhiteSpace(rawFilePath))
                {
                    return AppIpcResponse.Failure(
                        AppIpcErrorCodes.INVALID_PARAMETER,
                        "filePaths に空のファイルパスが含まれています。");
                }

                string trimmedPath = rawFilePath.Trim();
                if (!Path.IsPathFullyQualified(trimmedPath))
                {
                    return AppIpcResponse.Failure(
                        AppIpcErrorCodes.INVALID_PARAMETER,
                        "filePaths には絶対パスを指定してください。");
                }

                if (!_fileExists(trimmedPath))
                {
                    return AppIpcResponse.Failure(
                        AppIpcErrorCodes.FILE_NOT_FOUND,
                        "指定された音声ファイルが見つかりません。");
                }

                Track? track = await _libraryService
                    .GetTrackByPathAsync(trimmedPath, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                if (track is null)
                {
                    return AppIpcResponse.Failure(
                        AppIpcErrorCodes.INTERNAL_ERROR,
                        "指定された音声ファイルのメタデータを解決できませんでした。");
                }

                resolvedTracks.Add(track);
            }
        }

        if (hasAlbumId)
        {
            ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

            if (!Guid.TryParse(request.AlbumId!.Trim(), out Guid parsedAlbumGuid) || parsedAlbumGuid == Guid.Empty)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "albumId には有効な GUID 文字列を指定してください。");
            }

            Album? resolvedAlbum = await _libraryService
                .GetAlbumByIdAsync(AlbumId.From(parsedAlbumGuid), cancellationToken)
                .ConfigureAwait(false);

            if (resolvedAlbum is null)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.NOT_FOUND,
                    "指定された albumId に一致するアルバムが見つかりません。");
            }

            List<Track> albumTracks = resolvedAlbum.Tracks
                .OrderBy(t => t.TrackNumber)
                .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(t => t.Id.Value)
                .Where(t => !string.IsNullOrWhiteSpace(t.FilePath) && _fileExists(t.FilePath))
                .ToList();

            if (albumTracks.Count == 0)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.FILE_NOT_FOUND,
                    "アルバム内に再生可能な音声ファイルが見つかりません。");
            }

            resolvedTracks.AddRange(albumTracks);
        }

        if (resolvedTracks.Count == 0)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.NOT_FOUND,
                "キューに追加可能なトラックが見つかりません。");
        }

        bool playNext = request.PlayNext ?? false;
        string position = playNext ? QUEUE_POSITION_NEXT : QUEUE_POSITION_LAST;

        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        AppIpcResponse? response = null;
        bool aborted = false;

        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            _audioService.EnqueueTracks(resolvedTracks, playNext);

            int userQueueCount = _audioService.UserQueue?.Count ?? 0;
            int albumQueueCount = _audioService.AlbumQueue?.Count ?? 0;
            List<AppIpcTrackInfo> addedTracks = resolvedTracks
                .Select(CreateTrackInfo)
                .ToList();

            response = AppIpcResponse.SuccessEnqueueTracks(
                position: position,
                addedCount: addedTracks.Count,
                userQueueCount: userQueueCount,
                albumQueueCount: albumQueueCount,
                addedTracks: addedTracks);
        });

        if (aborted || response is null)
        {
            throw new OperationCanceledException("要求期限を超過したため再生キューの追加を中止しました。", cancellationToken);
        }

        return response;
    }

    private static TimeSpan ClampPosition(TimeSpan position, TimeSpan duration)
    {
        if (position < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        if (duration > TimeSpan.Zero && position > duration)
        {
            return duration;
        }

        return position;
    }

    private static string FormatDuration(TimeSpan duration)
    {
        TimeSpan safe = duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
        return safe.TotalHours >= 1.0
            ? safe.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : safe.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
    }

    private async Task<AppIpcResponse> HandlePlayTrackAsync(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        bool hasTrackId = !string.IsNullOrWhiteSpace(request.TrackId);
        bool hasFilePath = !string.IsNullOrWhiteSpace(request.FilePath);

        if (!hasTrackId && !hasFilePath)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                "trackId または filePath のいずれかを指定してください。");
        }

        Track? resolvedTrack;
        if (hasTrackId)
        {
            if (!Guid.TryParse(request.TrackId!.Trim(), out Guid parsedGuid) || parsedGuid == Guid.Empty)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "trackId には有効な GUID 文字列を指定してください。");
            }

            resolvedTrack = await _trackRepository
                .GetByIdAsync(TrackId.From(parsedGuid), cancellationToken)
                .ConfigureAwait(false);

            if (resolvedTrack is null)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.NOT_FOUND,
                    "指定された trackId に一致するトラックが見つかりません。");
            }

            if (string.IsNullOrWhiteSpace(resolvedTrack.FilePath) || !_fileExists(resolvedTrack.FilePath))
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.FILE_NOT_FOUND,
                    "対象の音声ファイルが見つかりません。");
            }
        }
        else
        {
            string trimmedPath = request.FilePath!.Trim();
            if (!Path.IsPathFullyQualified(trimmedPath))
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "filePath には絶対パスを指定してください。");
            }

            if (!_fileExists(trimmedPath))
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.FILE_NOT_FOUND,
                    "指定された音声ファイルが見つかりません。");
            }

            resolvedTrack = await _libraryService
                .GetTrackByPathAsync(trimmedPath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (resolvedTrack is null)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INTERNAL_ERROR,
                    "指定された音声ファイルのメタデータを解決できませんでした。");
            }
        }

        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        // ウィンドウ状態（メイン画面／ミニプレイヤー）は変更せず、UI スレッド上で直前にも期限確認したうえで再生開始を待機する
        Task<bool>? playTask = null;
        bool abortedBeforePlayback = false;
        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                abortedBeforePlayback = true;
                return;
            }

            playTask = _audioService.PlayTrackAsync(resolvedTrack, cancellationToken);
        });

        if (abortedBeforePlayback || playTask is null)
        {
            throw new OperationCanceledException("要求期限を超過したため再生開始を中止しました。", cancellationToken);
        }

        bool started = await playTask.ConfigureAwait(false);
        if (!started)
        {
            ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INTERNAL_ERROR,
                "音声ファイルの再生開始に失敗しました。");
        }

        return AppIpcResponse.SuccessPlayback(PLAYBACK_STATE_PLAYING, CreateTrackInfo(resolvedTrack));
    }

    private async Task<AppIpcResponse> HandlePlayAlbumAsync(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        if (request.TrackFilePaths is { Count: > 0 })
        {
            return await HandlePreResolvedCollectionAsync(SOURCE_TYPE_ALBUM, request, cancellationToken)
                .ConfigureAwait(false);
        }

        bool hasAlbumId = !string.IsNullOrWhiteSpace(request.AlbumId);
        bool hasAlbumName = !string.IsNullOrWhiteSpace(request.AlbumName);

        if (!hasAlbumId && !hasAlbumName)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                "albumId または albumName のいずれかを指定してください。");
        }

        AlbumId? parsedAlbumId = null;
        if (hasAlbumId)
        {
            if (!Guid.TryParse(request.AlbumId!.Trim(), out Guid parsedGuid) || parsedGuid == Guid.Empty)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "albumId には有効な GUID 文字列を指定してください。");
            }

            parsedAlbumId = AlbumId.From(parsedGuid);
        }

        if (!TryValidateStartTrackParameters(request, out TrackId? parsedStartTrackId, out AppIpcResponse? startParamError))
        {
            return startParamError!;
        }

        Album? resolvedAlbum;
        if (parsedAlbumId.HasValue)
        {
            resolvedAlbum = await _libraryService
                .GetAlbumByIdAsync(parsedAlbumId.Value, cancellationToken)
                .ConfigureAwait(false);

            if (resolvedAlbum is null)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.NOT_FOUND,
                    "指定された albumId に一致するアルバムが見つかりません。");
            }
        }
        else
        {
            string trimmedAlbumName = request.AlbumName!.Trim();
            string? trimmedArtist = string.IsNullOrWhiteSpace(request.Artist) ? null : request.Artist.Trim();

            IReadOnlyList<Album> allAlbums = await _libraryService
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
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.NOT_FOUND,
                    "指定された条件に一致するアルバムが見つかりません。");
            }

            if (matchedAlbums.Count > 1)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "同名アルバムが複数存在するため一意に特定できません。albumId または artist を指定してください。",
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
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.FILE_NOT_FOUND,
                "アルバム内に再生可能な音声ファイルが見つかりません。");
        }

        return await PlayCollectionCoreAsync(
            SOURCE_TYPE_ALBUM,
            resolvedAlbum.Id.Value,
            resolvedAlbum.Name,
            playableTracks,
            parsedStartTrackId,
            request.StartTrackIndex,
            request.Shuffle,
            request.Repeat,
            request.DeadlineUtc,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<AppIpcResponse> HandlePlayPlaylistAsync(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        if (request.TrackFilePaths is { Count: > 0 })
        {
            return await HandlePreResolvedCollectionAsync(SOURCE_TYPE_PLAYLIST, request, cancellationToken)
                .ConfigureAwait(false);
        }

        if (_playlistService is null)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INTERNAL_ERROR,
                "プレイリストサービスが構成されていません。");
        }

        bool hasPlaylistId = !string.IsNullOrWhiteSpace(request.PlaylistId);
        bool hasPlaylistName = !string.IsNullOrWhiteSpace(request.PlaylistName);

        if (!hasPlaylistId && !hasPlaylistName)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                "playlistId または playlistName のいずれかを指定してください。");
        }

        PlaylistId? parsedPlaylistId = null;
        if (hasPlaylistId)
        {
            if (!Guid.TryParse(request.PlaylistId!.Trim(), out Guid parsedGuid) || parsedGuid == Guid.Empty)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "playlistId には有効な GUID 文字列を指定してください。");
            }

            parsedPlaylistId = PlaylistId.From(parsedGuid);
        }

        if (!TryValidateStartTrackParameters(request, out TrackId? parsedStartTrackId, out AppIpcResponse? startParamError))
        {
            return startParamError!;
        }

        IReadOnlyList<UserPlaylist> allPlaylists = await _playlistService
            .GetAllPlaylistsAsync(cancellationToken)
            .ConfigureAwait(false)
            ?? Array.Empty<UserPlaylist>();

        UserPlaylist? resolvedPlaylist;
        if (parsedPlaylistId.HasValue)
        {
            resolvedPlaylist = allPlaylists.FirstOrDefault(p => p.Id == parsedPlaylistId.Value);
            if (resolvedPlaylist is null)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.NOT_FOUND,
                    "指定された playlistId に一致するプレイリストが見つかりません。");
            }
        }
        else
        {
            string trimmedPlaylistName = request.PlaylistName!.Trim();
            List<UserPlaylist> matchedPlaylists = allPlaylists
                .Where(p => string.Equals(p.Name, trimmedPlaylistName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (matchedPlaylists.Count == 0)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.NOT_FOUND,
                    "指定されたプレイリスト名に一致するプレイリストが見つかりません。");
            }

            if (matchedPlaylists.Count > 1)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "同名のプレイリストが複数存在するため一意に特定できません。playlistId を指定してください。",
                    AppIpcErrorReasons.AMBIGUOUS_PLAYLIST);
            }

            resolvedPlaylist = matchedPlaylists[0];
        }

        IReadOnlyList<Track> resolvedTracks = await _playlistService
            .GetPlaylistTracksAsync(resolvedPlaylist.Id, resolvedPlaylist, cancellationToken)
            .ConfigureAwait(false);

        if (resolvedTracks.Count == 0)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.NOT_FOUND,
                "指定されたプレイリストに再生対象の楽曲が含まれていません。");
        }

        List<Track> playableTracks = resolvedTracks
            .Where(t => !string.IsNullOrWhiteSpace(t.FilePath) && _fileExists(t.FilePath))
            .ToList();

        if (playableTracks.Count == 0)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.FILE_NOT_FOUND,
                "プレイリスト内に再生可能な音声ファイルが見つかりません。");
        }

        return await PlayCollectionCoreAsync(
            SOURCE_TYPE_PLAYLIST,
            resolvedPlaylist.Id.Value,
            resolvedPlaylist.Name,
            playableTracks,
            parsedStartTrackId,
            request.StartTrackIndex,
            request.Shuffle,
            request.Repeat,
            request.DeadlineUtc,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<AppIpcResponse> HandlePreResolvedCollectionAsync(
        string sourceType,
        AppIpcRequest request,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> rawPaths = request.TrackFilePaths!;
        if (request.StartTrackIndex.HasValue && (request.StartTrackIndex.Value < 0 || request.StartTrackIndex.Value >= rawPaths.Count))
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                $"startTrackIndex は 0〜{rawPaths.Count - 1} の範囲で指定してください。");
        }

        var playableTracks = new List<Track>(rawPaths.Count);
        int? resolvedStartIndex = null;

        for (int i = 0; i < rawPaths.Count; i++)
        {
            ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

            string rawPath = rawPaths[i];
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "trackFilePaths に空のファイルパスが含まれています。");
            }

            string trimmedPath = rawPath.Trim();
            if (!Path.IsPathFullyQualified(trimmedPath))
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "trackFilePaths には絶対パスを指定してください。");
            }

            if (!_fileExists(trimmedPath))
            {
                if (request.StartTrackIndex.HasValue && request.StartTrackIndex.Value == i)
                {
                    return AppIpcResponse.Failure(
                        AppIpcErrorCodes.FILE_NOT_FOUND,
                        "指定された開始トラックの音声ファイルが見つかりません。");
                }

                continue;
            }

            Track? track = await _libraryService
                .GetTrackByPathAsync(trimmedPath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (track is null)
            {
                if (request.StartTrackIndex.HasValue && request.StartTrackIndex.Value == i)
                {
                    return AppIpcResponse.Failure(
                        AppIpcErrorCodes.INTERNAL_ERROR,
                        "指定された開始トラックのメタデータを解決できませんでした。");
                }

                continue;
            }

            if (request.StartTrackIndex.HasValue && request.StartTrackIndex.Value == i)
            {
                resolvedStartIndex = playableTracks.Count;
            }

            playableTracks.Add(track);
        }

        if (playableTracks.Count == 0)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.FILE_NOT_FOUND,
                "コレクション内に再生可能な音声ファイルが見つかりません。");
        }

        Guid sourceId = request.SourceId ?? Guid.Empty;
        string sourceName = !string.IsNullOrWhiteSpace(request.SourceName)
            ? request.SourceName.Trim()
            : (string.Equals(sourceType, SOURCE_TYPE_ALBUM, StringComparison.Ordinal)
                ? playableTracks[0].Album
                : "Playlist");

        return await PlayCollectionCoreAsync(
            sourceType,
            sourceId,
            sourceName,
            playableTracks,
            startTrackId: null,
            startTrackIndex: resolvedStartIndex,
            request.Shuffle,
            request.Repeat,
            request.DeadlineUtc,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<AppIpcResponse> PlayCollectionCoreAsync(
        string sourceType,
        Guid sourceId,
        string sourceName,
        List<Track> playableTracks,
        TrackId? startTrackId,
        int? startTrackIndex,
        bool? shuffle,
        bool? repeat,
        DateTimeOffset? deadlineUtc,
        CancellationToken cancellationToken)
    {
        Track? startTrack = null;
        int? resolvedStartIndex = null;
        if (startTrackId.HasValue)
        {
            int foundIndex = playableTracks.FindIndex(t => t.Id == startTrackId.Value);
            if (foundIndex < 0)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.NOT_FOUND,
                    "指定された startTrackId は対象コレクション内の再生可能トラックに見つかりません。");
            }

            resolvedStartIndex = foundIndex;
            startTrack = playableTracks[foundIndex];
        }
        else if (startTrackIndex.HasValue)
        {
            if (startTrackIndex.Value < 0 || startTrackIndex.Value >= playableTracks.Count)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    $"startTrackIndex は 0〜{playableTracks.Count - 1} の範囲で指定してください。");
            }

            resolvedStartIndex = startTrackIndex.Value;
            startTrack = playableTracks[startTrackIndex.Value];
        }

        ThrowIfCancelledOrExpired(deadlineUtc, cancellationToken);

        Task<Track?>? playTask = null;
        bool abortedBeforePlayback = false;
        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(deadlineUtc))
            {
                abortedBeforePlayback = true;
                return;
            }

            playTask = _audioService.PlayPlaylistAsync(
                playableTracks,
                startTrack,
                shuffle,
                repeat,
                sourceName: sourceName,
                startTrackIndex: resolvedStartIndex,
                cancellationToken: cancellationToken);
        });

        if (abortedBeforePlayback || playTask is null)
        {
            throw new OperationCanceledException("要求期限を超過したため再生開始を中止しました。", cancellationToken);
        }

        Track? startedTrack = await playTask.ConfigureAwait(false);
        if (startedTrack is null)
        {
            ThrowIfCancelledOrExpired(deadlineUtc, cancellationToken);
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INTERNAL_ERROR,
                "コレクションの再生開始に失敗しました。");
        }

        return AppIpcResponse.SuccessCollectionPlayback(
            sourceType: sourceType,
            sourceId: sourceId,
            sourceName: sourceName,
            playbackState: PLAYBACK_STATE_PLAYING,
            totalTracks: playableTracks.Count,
            isShuffleEnabled: _audioService.IsShuffleEnabled,
            isRepeatEnabled: _audioService.IsRepeatEnabled,
            track: CreateTrackInfo(startedTrack));
    }

    private static bool TryValidateStartTrackParameters(
        AppIpcRequest request,
        out TrackId? parsedStartTrackId,
        out AppIpcResponse? errorResponse)
    {
        parsedStartTrackId = null;
        errorResponse = null;

        if (!string.IsNullOrWhiteSpace(request.StartTrackId))
        {
            if (!Guid.TryParse(request.StartTrackId.Trim(), out Guid parsedGuid) || parsedGuid == Guid.Empty)
            {
                errorResponse = AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "startTrackId には有効な GUID 文字列を指定してください。");
                return false;
            }

            parsedStartTrackId = TrackId.From(parsedGuid);
        }

        if (request.StartTrackIndex.HasValue && request.StartTrackIndex.Value < 0)
        {
            errorResponse = AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                "startTrackIndex には 0 以上の整数を指定してください。");
            return false;
        }

        return true;
    }

    private AppIpcResponse HandleGetEqualizerState(AppIpcRequest request, CancellationToken cancellationToken)
    {
        if (_equalizerService is null)
        {
            return AppIpcResponse.Failure(AppIpcErrorCodes.UNSUPPORTED_COMMAND, "unsupported_command");
        }

        return CaptureEqualizerStateOnUiThread(request.DeadlineUtc, cancellationToken);
    }

    private async Task<AppIpcResponse> HandleApplyEqualizerPresetAsync(AppIpcRequest request, CancellationToken cancellationToken)
    {
        if (_equalizerService is null)
        {
            return AppIpcResponse.Failure(AppIpcErrorCodes.UNSUPPORTED_COMMAND, "unsupported_command");
        }

        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        if (string.IsNullOrWhiteSpace(request.PresetName))
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                "presetName を指定してください。");
        }

        string targetName = request.PresetName.Trim();
        IReadOnlyList<EqualizerPreset> presets = await _equalizerService
            .GetPresetsAsync(cancellationToken)
            .ConfigureAwait(false);

        EqualizerPreset? matchedPreset = presets.FirstOrDefault(
            p => string.Equals(p.Name, targetName, StringComparison.OrdinalIgnoreCase));

        if (matchedPreset is null)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.NOT_FOUND,
                "指定されたプリセットが見つかりません。");
        }

        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        Task? applyTask = null;
        bool aborted = false;

        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            applyTask = _equalizerService.ApplyPresetAsync(matchedPreset, cancellationToken);
        });

        if (aborted || applyTask is null)
        {
            throw new OperationCanceledException("要求期限を超過したためプリセット適用を中止しました。", cancellationToken);
        }

        await applyTask.ConfigureAwait(false);
        return CaptureEqualizerStateOnUiThread(request.DeadlineUtc, cancellationToken);
    }

    private async Task<AppIpcResponse> HandleSetEqualizerBandsAsync(AppIpcRequest request, CancellationToken cancellationToken)
    {
        if (_equalizerService is null)
        {
            return AppIpcResponse.Failure(AppIpcErrorCodes.UNSUPPORTED_COMMAND, "unsupported_command");
        }

        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        bool hasBandGains = request.BandGains is not null;
        bool hasBandIndex = request.BandIndex.HasValue;
        bool hasBandGainDb = request.BandGainDb.HasValue;
        bool hasEnabled = request.IsEqualizerEnabled.HasValue;
        bool hasPreamp = request.PreampDb.HasValue;
        bool hasLimiter = request.IsLimiterEnabled.HasValue;

        if (!hasBandGains && !hasBandIndex && !hasBandGainDb && !hasEnabled && !hasPreamp && !hasLimiter)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                "bandGains、bandIndex/bandGainDb、enabled、preampDb、limiterEnabled のいずれかを指定してください。");
        }

        if (hasBandIndex != hasBandGainDb)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                "bandIndex と bandGainDb は両方同時に指定してください。");
        }

        if (hasBandGains && hasBandIndex)
        {
            return AppIpcResponse.Failure(
                AppIpcErrorCodes.INVALID_PARAMETER,
                "bandGains と bandIndex/bandGainDb は同時に指定できません。");
        }

        int expectedBandCount = EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Length;
        float[]? validatedBandGains = null;
        if (hasBandGains)
        {
            if (request.BandGains!.Count != expectedBandCount)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    $"bandGains は {expectedBandCount} 要素の配列で指定してください。");
            }

            validatedBandGains = new float[expectedBandCount];
            for (int i = 0; i < expectedBandCount; i++)
            {
                float gain = request.BandGains[i];
                if (!float.IsFinite(gain) || gain < Gain.MIN_GAIN_DB || gain > Gain.MAX_GAIN_DB)
                {
                    return AppIpcResponse.Failure(
                        AppIpcErrorCodes.INVALID_PARAMETER,
                        $"各バンドゲインは {Gain.MIN_GAIN_DB:F1}〜{Gain.MAX_GAIN_DB:F1} dB の範囲で指定してください。");
                }

                validatedBandGains[i] = gain;
            }
        }

        if (hasBandIndex)
        {
            int idx = request.BandIndex!.Value;
            float gain = request.BandGainDb!.Value;
            if (idx < 0 || idx >= expectedBandCount)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    $"bandIndex は 0〜{expectedBandCount - 1} の範囲で指定してください。");
            }

            if (!float.IsFinite(gain) || gain < Gain.MIN_GAIN_DB || gain > Gain.MAX_GAIN_DB)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    $"bandGainDb は {Gain.MIN_GAIN_DB:F1}〜{Gain.MAX_GAIN_DB:F1} dB の範囲で指定してください。");
            }
        }

        if (hasPreamp)
        {
            float preamp = request.PreampDb!.Value;
            if (!float.IsFinite(preamp) || preamp < EqualizerSettings.MinPreampDb || preamp > EqualizerSettings.MaxPreampDb)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    $"preampDb は {EqualizerSettings.MinPreampDb:F1}〜{EqualizerSettings.MaxPreampDb:F1} dB の範囲で指定してください。");
            }
        }

        if (validatedBandGains is not null || hasBandIndex)
        {
            ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);
            Task? applyBandsTask = null;
            bool aborted = false;

            _uiDispatcher.Invoke(() =>
            {
                if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
                {
                    aborted = true;
                    return;
                }

                float[] targetGains;
                if (validatedBandGains is not null)
                {
                    targetGains = validatedBandGains;
                }
                else
                {
                    IReadOnlyList<FrequencyBand> currentBands = _equalizerService.CurrentPreset.Bands;
                    targetGains = new float[expectedBandCount];
                    for (int i = 0; i < expectedBandCount; i++)
                    {
                        targetGains[i] = i < currentBands.Count ? currentBands[i].Gain.Value : 0.0f;
                    }

                    targetGains[request.BandIndex!.Value] = request.BandGainDb!.Value;
                }

                EqualizerPreset customPreset = EqualizerPreset.Create10Band("Custom", targetGains, isCustom: true);
                applyBandsTask = _equalizerService.ApplyPresetAsync(customPreset, cancellationToken);
            });

            if (aborted || applyBandsTask is null)
            {
                throw new OperationCanceledException("要求期限を超過したためバンドゲイン設定を中止しました。", cancellationToken);
            }

            await applyBandsTask.ConfigureAwait(false);
        }

        if (hasEnabled)
        {
            ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);
            Task? setEnabledTask = null;
            bool aborted = false;

            _uiDispatcher.Invoke(() =>
            {
                if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
                {
                    aborted = true;
                    return;
                }

                setEnabledTask = _equalizerService.SetEnabledAsync(request.IsEqualizerEnabled!.Value, cancellationToken);
            });

            if (aborted || setEnabledTask is null)
            {
                throw new OperationCanceledException("要求期限を超過したためイコライザー有効状態の設定を中止しました。", cancellationToken);
            }

            await setEnabledTask.ConfigureAwait(false);
        }

        if (hasPreamp)
        {
            ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);
            Task? setPreampTask = null;
            bool aborted = false;

            _uiDispatcher.Invoke(() =>
            {
                if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
                {
                    aborted = true;
                    return;
                }

                setPreampTask = _equalizerService.SetPreampAsync(request.PreampDb!.Value, cancellationToken);
            });

            if (aborted || setPreampTask is null)
            {
                throw new OperationCanceledException("要求期限を超過したためプリアンプ設定を中止しました。", cancellationToken);
            }

            await setPreampTask.ConfigureAwait(false);
        }

        if (hasLimiter)
        {
            ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);
            Task? setLimiterTask = null;
            bool aborted = false;

            _uiDispatcher.Invoke(() =>
            {
                if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
                {
                    aborted = true;
                    return;
                }

                setLimiterTask = _equalizerService.SetLimiterEnabledAsync(request.IsLimiterEnabled!.Value, cancellationToken);
            });

            if (aborted || setLimiterTask is null)
            {
                throw new OperationCanceledException("要求期限を超過したためリミッター設定を中止しました。", cancellationToken);
            }

            await setLimiterTask.ConfigureAwait(false);
        }

        return CaptureEqualizerStateOnUiThread(request.DeadlineUtc, cancellationToken);
    }

    private AppIpcResponse CaptureEqualizerStateOnUiThread(
        DateTimeOffset? deadlineUtc,
        CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(deadlineUtc, cancellationToken);

        AppIpcResponse? snapshot = null;
        bool aborted = false;

        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(deadlineUtc))
            {
                aborted = true;
                return;
            }

            EqualizerPreset preset = _equalizerService!.CurrentPreset;
            bool isEnabled = _equalizerService.IsEnabled;
            float preampDb = _equalizerService.PreampDb;
            bool isLimiterEnabled = _equalizerService.IsLimiterEnabled;
            IReadOnlyList<AppIpcEqualizerBandInfo> bands = CreateEqualizerBandInfos(preset);

            snapshot = AppIpcResponse.SuccessEqualizerState(
                presetName: preset.Name,
                isCustom: preset.IsCustom,
                isEnabled: isEnabled,
                preampDb: preampDb,
                isLimiterEnabled: isLimiterEnabled,
                bands: bands);
        });

        if (aborted || snapshot is null)
        {
            throw new OperationCanceledException("要求期限を超過したためイコライザー状態の取得を中止しました。", cancellationToken);
        }

        return snapshot;
    }

    private async Task<AppIpcResponse> HandleSetFavoriteAsync(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        bool isFavorite = request.IsFavorite ?? true;
        bool targetCurrentTrack = request.TargetCurrentTrack ?? false;
        Track? targetTrack = null;

        if (targetCurrentTrack)
        {
            AppIpcResponse? errorResponse = null;
            bool aborted = false;

            _uiDispatcher.Invoke(() =>
            {
                if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
                {
                    aborted = true;
                    return;
                }

                bool isPlaying = _audioService.IsPlaying;
                bool isPaused = _audioService.IsPaused;
                Track? currentTrack = _audioService.CurrentTrack;

                if ((!isPlaying && !isPaused) || currentTrack is null)
                {
                    errorResponse = AppIpcResponse.Failure(
                        AppIpcErrorCodes.NOT_FOUND,
                        "現在再生中または一時停止中のトラックが存在しないため、お気に入り設定を変更できません。",
                        AppIpcErrorReasons.NO_ACTIVE_TRACK);
                    return;
                }

                targetTrack = currentTrack;
            });

            if (aborted)
            {
                throw new OperationCanceledException("要求期限を超過したためお気に入り設定処理を中止しました。", cancellationToken);
            }

            if (errorResponse is not null)
            {
                return errorResponse;
            }
        }
        else
        {
            bool hasTrackId = !string.IsNullOrWhiteSpace(request.TrackId);
            bool hasFilePath = !string.IsNullOrWhiteSpace(request.FilePath);

            if (!hasTrackId && !hasFilePath)
            {
                return AppIpcResponse.Failure(
                    AppIpcErrorCodes.INVALID_PARAMETER,
                    "trackId または filePath のいずれかを指定してください。");
            }

            if (hasTrackId)
            {
                if (!Guid.TryParse(request.TrackId!.Trim(), out Guid parsedGuid) || parsedGuid == Guid.Empty)
                {
                    return AppIpcResponse.Failure(
                        AppIpcErrorCodes.INVALID_PARAMETER,
                        "trackId には有効な GUID 文字列を指定してください。");
                }

                targetTrack = await _trackRepository
                    .GetByIdAsync(TrackId.From(parsedGuid), cancellationToken)
                    .ConfigureAwait(false);

                if (targetTrack is null)
                {
                    return AppIpcResponse.Failure(
                        AppIpcErrorCodes.NOT_FOUND,
                        "指定された trackId に一致するトラックが見つかりません。");
                }
            }
            else
            {
                string trimmedPath = request.FilePath!.Trim();
                if (!Path.IsPathFullyQualified(trimmedPath))
                {
                    return AppIpcResponse.Failure(
                        AppIpcErrorCodes.INVALID_PARAMETER,
                        "filePath には絶対パスを指定してください。");
                }

                targetTrack = await _libraryService
                    .GetTrackByPathAsync(trimmedPath, includeUnregisteredFallback: false, cancellationToken)
                    .ConfigureAwait(false);

                if (targetTrack is null)
                {
                    if (!_fileExists(trimmedPath))
                    {
                        return AppIpcResponse.Failure(
                            AppIpcErrorCodes.FILE_NOT_FOUND,
                            "指定された音声ファイルが見つかりません。");
                    }

                    targetTrack = await _libraryService
                        .GetTrackByPathAsync(trimmedPath, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);

                    if (targetTrack is null)
                    {
                        return AppIpcResponse.Failure(
                            AppIpcErrorCodes.NOT_FOUND,
                            "指定された音声ファイルのメタデータを解決できませんでした。");
                    }
                }
            }
        }

        if (targetTrack is null)
        {
            throw new OperationCanceledException("要求期限を超過したためお気に入り設定処理を中止しました。", cancellationToken);
        }

        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        bool changed = await _libraryService
            .SetFavoriteStateAsync(targetTrack.Id, isFavorite, cancellationToken)
            .ConfigureAwait(false);
        targetTrack.SetFavorite(isFavorite);

        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        bool abortedDuringSync = false;
        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                abortedDuringSync = true;
                return;
            }

            SyncFavoriteStateOnUiThread(targetTrack, isFavorite);
        });

        if (abortedDuringSync)
        {
            throw new OperationCanceledException("要求期限を超過したためお気に入り表示同期を中止しました。", cancellationToken);
        }

        return AppIpcResponse.SuccessSetFavorite(CreateTrackInfo(targetTrack), isFavorite, changed);
    }

    private void SyncFavoriteStateOnUiThread(Track targetTrack, bool isFavorite)
    {
        targetTrack.SetFavorite(isFavorite);

        void SyncIfMatching(Track? candidate)
        {
            if (candidate is null || ReferenceEquals(candidate, targetTrack))
            {
                return;
            }

            if (candidate.Id == targetTrack.Id)
            {
                candidate.SetFavorite(isFavorite);
            }
        }

        SyncIfMatching(_audioService.CurrentTrack);

        if (_audioService.UserQueue is { Count: > 0 } userQueue)
        {
            foreach (Track queuedTrack in userQueue)
            {
                SyncIfMatching(queuedTrack);
            }
        }

        if (_audioService.AlbumQueue is { Count: > 0 } albumQueue)
        {
            foreach (Track queuedTrack in albumQueue)
            {
                SyncIfMatching(queuedTrack);
            }
        }

        _onFavoriteSynced?.Invoke(targetTrack, isFavorite);
    }

    private AppIpcResponse HandleSyncPlaylists(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        bool aborted = false;
        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            _onPlaylistsSynced?.Invoke();
        });

        if (aborted)
        {
            throw new OperationCanceledException("要求期限を超過したためプレイリスト同期処理を中止しました。", cancellationToken);
        }

        return AppIpcResponse.SuccessSyncPlaylists();
    }

    private AppIpcResponse HandleSyncEqualizerPresets(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        bool aborted = false;
        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            _onEqualizerPresetsSynced?.Invoke();
        });

        if (aborted)
        {
            throw new OperationCanceledException("要求期限を超過したためイコライザープリセット同期処理を中止しました。", cancellationToken);
        }

        return AppIpcResponse.SuccessSyncEqualizerPresets();
    }

    private AppIpcResponse HandleSyncSmartTags(AppIpcRequest request, CancellationToken cancellationToken)
    {
        ThrowIfCancelledOrExpired(request.DeadlineUtc, cancellationToken);

        bool aborted = false;
        _uiDispatcher.Invoke(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsExpired(request.DeadlineUtc))
            {
                aborted = true;
                return;
            }

            _onSmartTagsSynced?.Invoke();
        });

        if (aborted)
        {
            throw new OperationCanceledException("要求期限を超過したためスマートタグ同期処理を中止しました。", cancellationToken);
        }

        return AppIpcResponse.SuccessSyncSmartTags();
    }

    private static List<AppIpcEqualizerBandInfo> CreateEqualizerBandInfos(EqualizerPreset preset)
    {
        var bands = new List<AppIpcEqualizerBandInfo>(preset.Bands.Count);
        for (int i = 0; i < preset.Bands.Count; i++)
        {
            FrequencyBand band = preset.Bands[i];
            bands.Add(new AppIpcEqualizerBandInfo(
                Index: i,
                FrequencyHz: band.CenterFrequency,
                GainDb: band.Gain.Value));
        }

        return bands;
    }

    private static AppIpcTrackInfo CreateTrackInfo(Track track)
    {
        return new AppIpcTrackInfo(
            Id: track.Id.Value,
            Title: track.Title,
            Artist: track.Artist,
            Album: track.Album,
            DurationSeconds: Math.Round(track.Duration.TotalSeconds, 3),
            DurationString: FormatDuration(track.Duration),
            FilePath: track.FilePath);
    }

    private bool IsExpired(DateTimeOffset? deadlineUtc)
    {
        return deadlineUtc.HasValue && _utcNow() >= deadlineUtc.Value;
    }

    private void ThrowIfCancelledOrExpired(DateTimeOffset? deadlineUtc, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (IsExpired(deadlineUtc))
        {
            throw new OperationCanceledException("要求期限を超過したため処理を中止しました。", cancellationToken);
        }
    }
}
