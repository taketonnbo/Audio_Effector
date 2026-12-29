using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 音声再生、再生制御、再生キュー操作、リピート・シャッフル、シーク、音量制御に関する
/// ユーザーユースケース（UC-PLY-01〜09, 11〜13, 19〜27 / UC-PL-04 / UC-SET-10）を統括するアプリケーションサービス
/// </summary>
public class AudioApplicationService
{
    private readonly IAudioEngine? _audioEngine;
    private readonly IAudioService? _audioService;
    private readonly ITrackRepository? _trackRepository;
    private readonly IEventBus? _eventBus;
    private readonly object _lock = new();
    private readonly List<Track> _playbackQueue = new();

    private IPlaybackOrderStrategy _playbackOrderStrategy;
    private int _currentIndex = -1;
    private Track? _currentTrack;
    private Volume _currentVolume = Volume.FromFloat(0.5f);
    private bool _isShuffleEnabled;
    private bool _isRepeatEnabled;
    private ShuffleSettings _shuffleSettings = ShuffleSettings.Default;

    /// <summary>
    /// 現在再生中のトラック
    /// </summary>
    public Track? CurrentTrack
    {
        get
        {
            if (_audioService != null)
            {
                return _audioService.CurrentTrack;
            }

            lock (_lock) return _currentTrack;
        }
    }

    /// <summary>
    /// 現在の再生状態
    /// </summary>
    public PlaybackState CurrentState
    {
        get
        {
            if (_audioService != null)
            {
                if (_audioService.IsPlaying) return PlaybackState.Playing;
                if (_audioService.IsPaused) return PlaybackState.Paused;
                return PlaybackState.Stopped;
            }

            return _audioEngine?.CurrentState ?? PlaybackState.Stopped;
        }
    }

    /// <summary>
    /// 現在の再生時間位置
    /// </summary>
    public TimeSpan CurrentPosition => _audioService != null
        ? _audioService.CurrentTime
        : (_audioEngine?.CurrentPosition ?? TimeSpan.Zero);

    /// <summary>
    /// 現在の音量設定値
    /// </summary>
    public Volume CurrentVolume
    {
        get
        {
            if (_audioService != null)
            {
                float clamped = Math.Clamp(_audioService.Volume, Volume.MIN_VOLUME, Volume.MAX_VOLUME);
                return Volume.FromFloat(clamped).WithMute(_audioService.IsMuted);
            }

            lock (_lock) return _currentVolume;
        }
    }

    /// <summary>
    /// シャッフル再生が有効かどうか
    /// </summary>
    public bool IsShuffleEnabled
    {
        get
        {
            if (_audioService != null)
            {
                return _audioService.IsShuffleEnabled;
            }

            lock (_lock) return _isShuffleEnabled;
        }
    }

    /// <summary>
    /// リピート再生が有効かどうか
    /// </summary>
    public bool IsRepeatEnabled
    {
        get
        {
            if (_audioService != null)
            {
                return _audioService.IsRepeatEnabled;
            }

            lock (_lock) return _isRepeatEnabled;
        }
    }

    /// <summary>
    /// 現在適用されているシャッフル再生のカスタマイズ設定
    /// </summary>
    public ShuffleSettings ShuffleSettings
    {
        get
        {
            if (_audioService != null)
            {
                return _audioService.ShuffleSettings;
            }

            lock (_lock) return _shuffleSettings;
        }
    }

    /// <summary>
    /// ユーザーが手動で追加した予約キュー（最大 <see cref="IAudioService.UserQueueWindowSize"/> 件のスライディングウィンドウ）
    /// </summary>
    public IReadOnlyList<Track> UserQueue => _audioService?.UserQueue ?? Array.Empty<Track>();

    /// <summary>
    /// 予約キューの実際の残り総曲数（未補充の予定曲数を含む）
    /// </summary>
    public int RemainingUserQueueCount => _audioService?.RemainingUserQueueCount ?? UserQueue.Count;

    /// <summary>
    /// アルバムまたはプレイリストから引き続いて再生される予定のキュー
    /// </summary>
    public IReadOnlyList<Track> AlbumQueue => _audioService?.AlbumQueue ?? Array.Empty<Track>();

    /// <summary>
    /// 現在の再生キュー
    /// </summary>
    public IReadOnlyList<Track> PlaybackQueue
    {
        get
        {
            if (_audioService != null)
            {
                var userQueue = _audioService.UserQueue;
                var albumQueue = _audioService.AlbumQueue;
                var combined = new List<Track>((userQueue?.Count ?? 0) + (albumQueue?.Count ?? 0));
                if (userQueue != null)
                {
                    combined.AddRange(userQueue);
                }

                if (albumQueue != null)
                {
                    combined.AddRange(albumQueue);
                }

                return combined.AsReadOnly();
            }

            lock (_lock) return _playbackQueue.AsReadOnly();
        }
    }

    /// <summary>
    /// AudioApplicationServiceを初期化します
    /// </summary>
    /// <param name="audioEngine">オーディオ再生エンジン</param>
    /// <param name="trackRepository">トラックリポジトリ</param>
    /// <param name="eventBus">イベントバス</param>
    /// <param name="playbackOrderStrategy">再生順序戦略（未指定時はSequentialPlaybackStrategy）</param>
    /// <param name="legacyAudioService">実オーディオ再生・DSPパイプラインおよびキューを担う低レベルオーディオサービス</param>
    public AudioApplicationService(
        IAudioEngine audioEngine,
        ITrackRepository trackRepository,
        IEventBus eventBus,
        IPlaybackOrderStrategy? playbackOrderStrategy = null,
        IAudioService? legacyAudioService = null)
    {
        _audioEngine = audioEngine ?? throw new ArgumentNullException(nameof(audioEngine));
        _trackRepository = trackRepository ?? throw new ArgumentNullException(nameof(trackRepository));
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _playbackOrderStrategy = playbackOrderStrategy ?? new SequentialPlaybackStrategy();
        _audioService = legacyAudioService;

        if (_audioService == null)
        {
            _audioEngine.PlaybackEnded += OnPlaybackEnded;
        }
    }

    /// <summary>
    /// 既存の <see cref="IAudioService"/> を委譲先として使用する <see cref="AudioApplicationService"/> を初期化します
    /// </summary>
    /// <param name="audioService">委譲先の低レベルオーディオサービス</param>
    /// <param name="eventBus">イベントバス（任意）</param>
    /// <param name="trackRepository">トラックリポジトリ（任意）</param>
    internal AudioApplicationService(
        IAudioService audioService,
        IEventBus? eventBus,
        ITrackRepository? trackRepository)
    {
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _eventBus = eventBus;
        _trackRepository = trackRepository;
        _playbackOrderStrategy = new SequentialPlaybackStrategy();
    }

    /// <summary>
    /// 再生順序戦略（通常、シャッフル、リピート等）を設定します
    /// </summary>
    /// <param name="strategy">再生順序戦略</param>
    internal void SetPlaybackOrderStrategy(IPlaybackOrderStrategy strategy)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        lock (_lock)
        {
            _playbackOrderStrategy = strategy;
        }
    }

    private async Task SetQueueAndPlayInternalAsync(IReadOnlyList<Track> trackList, int startIndex, CancellationToken cancellationToken)
    {
        Track? targetTrack = null;
        lock (_lock)
        {
            _playbackQueue.Clear();
            _playbackQueue.AddRange(trackList);

            if (_playbackQueue.Count > 0)
            {
                _currentIndex = Math.Clamp(startIndex, 0, _playbackQueue.Count - 1);
                targetTrack = _playbackQueue[_currentIndex];
                _currentTrack = targetTrack;
            }
            else
            {
                _currentIndex = -1;
                _currentTrack = null;
            }
        }

        if (targetTrack != null)
        {
            await PlayTrackInternalAsync(targetTrack, cancellationToken);
        }
    }

    /// <summary>
    /// アルバム・プレイリスト等のコレクション再生を非同期で開始し、再生準備完了まで待機します（UC-PLY-02, UC-PL-04）
    /// </summary>
    /// <param name="tracks">再生対象のトラックコレクション</param>
    /// <param name="startTrack">最初に再生開始するトラック（省略可）</param>
    /// <param name="shuffle">シャッフル再生の有効／無効（省略時は現在設定を維持）</param>
    /// <param name="repeat">リピート再生の有効／無効（省略時は現在設定を維持）</param>
    /// <param name="sourceName">キュー生成元のリスト名（省略可）</param>
    /// <param name="startTrackIndex">コレクション内における開始曲の 0 始まりインデックス（省略可）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>再生開始したトラックを含む結果</returns>
    public async Task<Result<Track>> PlayCollectionAsync(
        IReadOnlyList<Track> tracks,
        Track? startTrack = null,
        bool? shuffle = null,
        bool? repeat = null,
        string? sourceName = null,
        int? startTrackIndex = null,
        CancellationToken cancellationToken = default)
    {
        if (tracks == null || tracks.Count == 0)
        {
            return Result.Failure<Track>("再生対象のトラックがありません。");
        }

        if (_audioService != null)
        {
            Track? started = await _audioService.PlayPlaylistAsync(
                tracks,
                startTrack,
                shuffle,
                repeat,
                sourceName,
                startTrackIndex,
                cancellationToken);
            if (started == null)
            {
                return Result.Failure<Track>("コレクションの再生開始に失敗しました。");
            }

            await PublishTrackStartedEventsAsync(started, cancellationToken);
            return Result.Success(started);
        }

        if (shuffle.HasValue)
        {
            SetShuffleEnabled(shuffle.Value);
        }

        if (repeat.HasValue)
        {
            SetRepeatEnabled(repeat.Value);
        }

        int resolvedIndex = startTrackIndex ?? (startTrack != null ? IndexOfTrack(tracks, startTrack) : 0);
        if (resolvedIndex < 0)
        {
            resolvedIndex = 0;
        }

        await SetQueueAndPlayInternalAsync(tracks, resolvedIndex, cancellationToken);
        Track? current = CurrentTrack;
        return current != null
            ? Result.Success(current)
            : Result.Failure<Track>("コレクションの再生開始に失敗しました。");
    }

    /// <summary>
    /// 指定されたトラック（実体またはトラック ID）を非同期でロードして再生を開始します（UC-PLY-01）
    /// </summary>
    /// <param name="request">再生対象のトラックまたはトラック ID および挿入位置を指定する要求モデル</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>処理結果</returns>
    public async Task<Result> PlayTrackAsync(PlayTrackRequest request, CancellationToken cancellationToken = default)
    {
        if (request == null)
        {
            return Result.Failure("再生対象のトラックが指定されていません。");
        }

        Track? track = request.Track;
        if (track == null && request.TrackId is { } trackId)
        {
            if (_trackRepository == null)
            {
                return Result.Failure("トラックリポジトリが初期化されていません。");
            }

            track = await _trackRepository.GetByIdAsync(trackId, cancellationToken);
            if (track == null)
            {
                return Result.Failure($"トラックが見つかりません: ID {trackId.Value}");
            }
        }

        if (track == null)
        {
            return Result.Failure("再生対象のトラックが指定されていません。");
        }

        if (_audioService != null)
        {
            bool started = await _audioService.PlayTrackAsync(track, cancellationToken);
            if (!started)
            {
                return Result.Failure($"トラックの再生開始に失敗しました: {track.Title}");
            }

            await PublishTrackStartedEventsAsync(track, cancellationToken);
            return Result.Success();
        }

        lock (_lock)
        {
            _currentTrack = track;
            int foundIndex = _playbackQueue.FindIndex(t => t.Id == track.Id);
            if (foundIndex >= 0)
            {
                _currentIndex = foundIndex;
            }
            else if (request.InsertAtBeginning)
            {
                _playbackQueue.Insert(0, track);
                _currentIndex = 0;
            }
            else
            {
                _playbackQueue.Clear();
                _playbackQueue.Add(track);
                _currentIndex = 0;
            }
        }

        await PlayTrackInternalAsync(track, cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// 再生と一時停止を非同期でトグルします（UC-PLY-03）
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>処理結果</returns>
    public async Task<Result> TogglePlayPauseAsync(CancellationToken cancellationToken = default)
    {
        if (_audioService != null)
        {
            if (_audioService.IsPlaying)
            {
                bool paused = _audioService.Pause();
                if (paused)
                {
                    await PublishEventAsync(new PlaybackStateChangedEvent(PlaybackState.Paused), cancellationToken);
                    return Result.Success();
                }

                return Result.Failure("一時停止できませんでした。");
            }

            bool resumed = await _audioService.ResumeAsync(cancellationToken);
            if (resumed)
            {
                await PublishEventAsync(new PlaybackStateChangedEvent(PlaybackState.Playing), cancellationToken);
                return Result.Success();
            }

            return Result.Failure("再生を再開できませんでした。");
        }

        if (_audioEngine == null)
        {
            return Result.Failure("オーディオエンジンが初期化されていません。");
        }

        if (_audioEngine.CurrentState == PlaybackState.Playing)
        {
            await PauseAsync(cancellationToken);
        }
        else
        {
            await ResumeAsync(cancellationToken);
        }

        return Result.Success();
    }

    /// <summary>
    /// 音声の再生を一時停止します（UC-PLY-19）
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task PauseAsync(CancellationToken cancellationToken = default)
    {
        if (_audioService != null)
        {
            _audioService.Pause();
            await PublishEventAsync(new PlaybackStateChangedEvent(PlaybackState.Paused), cancellationToken);
            return;
        }

        if (_audioEngine != null)
        {
            await _audioEngine.PauseAsync(cancellationToken);
        }

        await PublishEventAsync(new PlaybackStateChangedEvent(PlaybackState.Paused), cancellationToken);
    }

    /// <summary>
    /// 一時停止中の音声を再開します（UC-PLY-20）
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task ResumeAsync(CancellationToken cancellationToken = default)
    {
        if (_audioService != null)
        {
            await _audioService.ResumeAsync(cancellationToken);
            await PublishEventAsync(new PlaybackStateChangedEvent(PlaybackState.Playing), cancellationToken);
            return;
        }

        if (_audioEngine != null)
        {
            await _audioEngine.PlayAsync(cancellationToken);
        }

        await PublishEventAsync(new PlaybackStateChangedEvent(PlaybackState.Playing), cancellationToken);
    }

    /// <summary>
    /// 音声の再生を停止します（UC-PLY-04）
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_audioService != null)
        {
            _audioService.Stop(false);
            await PublishEventAsync(new PlaybackStateChangedEvent(PlaybackState.Stopped), cancellationToken);
            return;
        }

        if (_audioEngine != null)
        {
            await _audioEngine.StopAsync(cancellationToken);
        }

        await PublishEventAsync(new PlaybackStateChangedEvent(PlaybackState.Stopped), cancellationToken);
    }

    /// <summary>
    /// 指定された時間位置または割合（0.0〜1.0）へシークします（UC-PLY-06）
    /// </summary>
    /// <param name="request">シーク先の時間位置または割合を指定する要求モデル</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>処理結果</returns>
    public async Task<Result> SeekAsync(SeekRequest request, CancellationToken cancellationToken = default)
    {
        if (request == null)
        {
            return Result.Failure("シーク位置が指定されていません。");
        }

        if (request.Ratio is { } ratio)
        {
            if (!double.IsFinite(ratio))
            {
                return Result.Failure("シーク位置が不正です。");
            }

            double clamped = Math.Clamp(ratio, 0.0, 1.0);
            if (_audioService != null)
            {
                _audioService.SeekTo(clamped);
                return Result.Success();
            }

            if (_audioEngine != null && _audioEngine.TotalDuration > TimeSpan.Zero)
            {
                TimeSpan target = TimeSpan.FromSeconds(_audioEngine.TotalDuration.TotalSeconds * clamped);
                await _audioEngine.SeekAsync(target, cancellationToken);
            }

            return Result.Success();
        }

        if (request.Position is { } position)
        {
            if (_audioService != null)
            {
                TimeSpan total = _audioService.TotalTime;
                if (total > TimeSpan.Zero)
                {
                    double resolvedRatio = Math.Clamp(position.TotalSeconds / total.TotalSeconds, 0.0, 1.0);
                    _audioService.SeekTo(resolvedRatio);
                }

                return Result.Success();
            }

            if (_audioEngine != null)
            {
                await _audioEngine.SeekAsync(position, cancellationToken);
            }

            return Result.Success();
        }

        return Result.Failure("シーク位置が指定されていません。");
    }

    /// <summary>
    /// 音量を設定します（UC-PLY-07）
    /// </summary>
    /// <param name="volume">設定する音量値</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task SetVolumeAsync(Volume volume, CancellationToken cancellationToken = default)
    {
        if (_audioService != null)
        {
            _audioService.Volume = volume.EffectiveVolume;
            bool actualMuted = volume.EffectiveVolume > 0.0001f ? false : (volume.IsMuted || _audioService.IsMuted);
            Volume synced = Volume.FromFloat(volume.Value).WithMute(actualMuted);
            lock (_lock)
            {
                _currentVolume = synced;
            }

            await PublishEventAsync(new VolumeChangedEvent(synced.EffectiveVolume, synced.IsMuted), cancellationToken);
            return;
        }

        lock (_lock)
        {
            _currentVolume = volume;
        }

        if (_audioEngine != null)
        {
            await _audioEngine.SetVolumeAsync(volume.EffectiveVolume, cancellationToken);
        }

        await PublishEventAsync(new VolumeChangedEvent(volume.EffectiveVolume, volume.IsMuted), cancellationToken);
    }

    /// <summary>
    /// ミュート状態を切り替えます（UC-PLY-22）
    /// </summary>
    /// <param name="isMuted">ミュート状態</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task SetMuteAsync(bool isMuted, CancellationToken cancellationToken = default)
    {
        if (_audioService != null)
        {
            _audioService.SetMuted(isMuted);
            Volume synced = SyncVolumeStateAfterMuteChange(isMuted);
            await PublishEventAsync(new VolumeChangedEvent(synced.EffectiveVolume, synced.IsMuted), cancellationToken);
            return;
        }

        Volume newVolume;
        lock (_lock)
        {
            newVolume = _currentVolume.WithMute(isMuted);
            _currentVolume = newVolume;
        }

        if (_audioEngine != null)
        {
            await _audioEngine.SetVolumeAsync(newVolume.EffectiveVolume, cancellationToken);
        }

        await PublishEventAsync(new VolumeChangedEvent(newVolume.EffectiveVolume, newVolume.IsMuted), cancellationToken);
    }

    private Volume SyncVolumeStateAfterMuteChange(bool isMuted)
    {
        float serviceVolume = Math.Clamp(_audioService!.Volume, Volume.MIN_VOLUME, Volume.MAX_VOLUME);
        lock (_lock)
        {
            if (isMuted)
            {
                _currentVolume = _currentVolume.WithMute(true);
                return _currentVolume;
            }

            float restoredVolume = serviceVolume > 0.0001f ? serviceVolume : _currentVolume.Value;
            _currentVolume = Volume.FromFloat(restoredVolume).WithMute(false);
            return _currentVolume;
        }
    }

    private bool IsProbabilisticShuffleActive()
    {
        if (_audioService != null)
        {
            return _audioService.IsShuffleEnabled
                && (_audioService.ShuffleSettings ?? ShuffleSettings.Default).Mode == ShuffleMode.Probabilistic;
        }

        lock (_lock)
        {
            return _isShuffleEnabled && _shuffleSettings.Mode == ShuffleMode.Probabilistic;
        }
    }

    /// <summary>
    /// リピートモードの有効／無効を設定します（UC-PLY-08）
    /// </summary>
    /// <param name="enabled">リピートを有効にする場合は <see langword="true"/></param>
    /// <returns>設定後のリピート状態を含む結果</returns>
    public Result<bool> SetRepeatEnabled(bool enabled)
    {
        bool effectiveEnabled = (!enabled && IsProbabilisticShuffleActive()) ? true : enabled;
        lock (_lock)
        {
            _isRepeatEnabled = effectiveEnabled;
        }

        if (_audioService != null)
        {
            _audioService.IsRepeatEnabled = effectiveEnabled;
        }

        return Result.Success(effectiveEnabled);
    }

    /// <summary>
    /// シャッフルモードの有効／無効を設定します（UC-PLY-09）
    /// </summary>
    /// <param name="enabled">シャッフルを有効にする場合は <see langword="true"/></param>
    /// <returns>設定後のシャッフル状態を含む結果</returns>
    public Result<bool> SetShuffleEnabled(bool enabled)
    {
        lock (_lock)
        {
            _isShuffleEnabled = enabled;
            if (_audioService == null && enabled && _shuffleSettings.Mode == ShuffleMode.Probabilistic)
            {
                _isRepeatEnabled = true;
            }
        }

        if (_audioService != null)
        {
            _audioService.IsShuffleEnabled = enabled;
            if (enabled && (_audioService.ShuffleSettings ?? ShuffleSettings.Default).Mode == ShuffleMode.Probabilistic)
            {
                lock (_lock)
                {
                    _isRepeatEnabled = true;
                }
            }
        }

        return Result.Success(enabled);
    }

    /// <summary>
    /// シャッフル再生のカスタマイズ設定を適用します（UC-PLY-23, UC-SET-10）
    /// </summary>
    /// <param name="settings">適用するシャッフル設定（<see langword="null"/> の場合は既定値を適用）</param>
    /// <returns>処理結果</returns>
    public Result ApplyShuffleSettings(ShuffleSettings? settings)
    {
        ShuffleSettings normalized = settings ?? ShuffleSettings.Default;
        lock (_lock)
        {
            _shuffleSettings = normalized;
            if (_audioService == null && _isShuffleEnabled && normalized.Mode == ShuffleMode.Probabilistic)
            {
                _isRepeatEnabled = true;
            }
        }

        if (_audioService != null)
        {
            _audioService.ApplyShuffleSettings(normalized);
            if (_audioService.IsShuffleEnabled && normalized.Mode == ShuffleMode.Probabilistic)
            {
                lock (_lock)
                {
                    _isRepeatEnabled = true;
                }
            }
        }

        return Result.Success();
    }

    /// <summary>
    /// 指定されたトラックコレクションを予約キューへ追加します（UC-PLY-11）
    /// </summary>
    /// <param name="tracks">追加対象のトラックコレクション</param>
    /// <param name="playNext"><see langword="true"/> の場合は次に再生（先頭追加）、<see langword="false"/> の場合は末尾追加</param>
    /// <returns>処理結果</returns>
    public Result EnqueueTracks(IReadOnlyList<Track> tracks, bool playNext)
    {
        if (tracks == null || tracks.Count == 0)
        {
            return Result.Failure("キューに追加するトラックがありません。");
        }

        if (_audioService != null)
        {
            _audioService.EnqueueTracks(tracks, playNext);
            return Result.Success();
        }

        lock (_lock)
        {
            if (playNext)
            {
                int insertIndex = Math.Clamp(_currentIndex + 1, 0, _playbackQueue.Count);
                _playbackQueue.InsertRange(insertIndex, tracks);
            }
            else
            {
                _playbackQueue.AddRange(tracks);
            }
        }

        return Result.Success();
    }

    /// <summary>
    /// 指定されたトラックを再生キューから削除します（UC-PLY-13）
    /// </summary>
    /// <param name="track">削除対象のトラック</param>
    /// <returns>処理結果</returns>
    public Result RemoveFromQueue(Track track)
    {
        if (track == null)
        {
            return Result.Failure("削除対象のトラックが指定されていません。");
        }

        if (_audioService != null)
        {
            _audioService.RemoveTrack(track);
            return Result.Success();
        }

        lock (_lock)
        {
            int idx = _playbackQueue.FindIndex(t => t.Id == track.Id);
            if (idx >= 0)
            {
                _playbackQueue.RemoveAt(idx);
                if (_playbackQueue.Count == 0)
                {
                    _currentIndex = -1;
                    _currentTrack = null;
                }
                else if (idx < _currentIndex)
                {
                    _currentIndex--;
                }
                else if (idx == _currentIndex)
                {
                    _currentIndex = Math.Clamp(_currentIndex, 0, _playbackQueue.Count - 1);
                    _currentTrack = _playbackQueue[_currentIndex];
                }
            }
        }

        return Result.Success();
    }

    /// <summary>
    /// 現在再生中の楽曲および再生状態を維持したまま、再生キュー全体をクリアします（UC-PLY-27）
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>処理結果</returns>
    public Task<Result> ClearQueueAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_audioService != null)
        {
            _audioService.ClearQueue();
            return Task.FromResult(Result.Success());
        }

        lock (_lock)
        {
            _playbackQueue.Clear();
            _currentIndex = -1;
        }

        return Task.FromResult(Result.Success());
    }

    /// <summary>
    /// 予約キューのみを全クリアします（UC-PLY-26）
    /// </summary>
    /// <returns>処理結果</returns>
    public Result ClearUserQueue()
    {
        _audioService?.ClearUserQueue();
        return Result.Success();
    }

    /// <summary>
    /// 予約キュー内の指定インデックスにあるトラックを別の位置へ移動します（UC-PLY-12）
    /// </summary>
    /// <param name="fromIndex">移動元のインデックス（0始まり）</param>
    /// <param name="toIndex">移動先のインデックス（0始まり）</param>
    /// <returns>処理結果</returns>
    public Result MoveUserQueueItem(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || toIndex < 0)
        {
            return Result.Failure("移動インデックスは 0 以上で指定してください。");
        }

        _audioService?.MoveUserQueueItem(fromIndex, toIndex);
        return Result.Success();
    }

    /// <summary>
    /// アルバム残り曲キュー内の指定インデックスにあるトラックを別の位置へ移動します（UC-PLY-24）
    /// </summary>
    /// <param name="fromIndex">移動元のインデックス（0始まり）</param>
    /// <param name="toIndex">移動先のインデックス（0始まり）</param>
    /// <returns>処理結果</returns>
    public Result MoveAlbumQueueItem(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || toIndex < 0)
        {
            return Result.Failure("移動インデックスは 0 以上で指定してください。");
        }

        _audioService?.MoveAlbumQueueItem(fromIndex, toIndex);
        return Result.Success();
    }

    /// <summary>
    /// アルバム残り曲キューの指定トラックを予約キューの指定位置へ昇格移動します（UC-PLY-25）
    /// </summary>
    /// <param name="fromAlbumIndex">移動元のアルバムキューインデックス（0始まり）</param>
    /// <param name="toUserIndex">移動先の予約キュー挿入インデックス（0始まり）</param>
    /// <returns>処理結果</returns>
    public Result MoveAlbumQueueItemToUserQueue(int fromAlbumIndex, int toUserIndex)
    {
        if (fromAlbumIndex < 0 || toUserIndex < 0)
        {
            return Result.Failure("移動インデックスは 0 以上で指定してください。");
        }

        _audioService?.MoveAlbumQueueItemToUserQueue(fromAlbumIndex, toUserIndex);
        return Result.Success();
    }

    /// <summary>
    /// 再生戦略に従って次のトラックへ遷移し再生します（UC-PLY-05）
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>次曲へ遷移できた場合は <see langword="true"/></returns>
    public async Task<bool> NextTrackAsync(CancellationToken cancellationToken = default)
    {
        if (_audioService != null)
        {
            NextTrackResult nextResult = await _audioService.NextAsync(cancellationToken);
            if (nextResult is NextTrackResult.Started or NextTrackResult.DelegatedToPlaylistEnded)
            {
                if (_audioService.CurrentTrack is { } current)
                {
                    await PublishTrackStartedEventsAsync(current, cancellationToken);
                }

                return true;
            }

            await PublishEventAsync(new PlaybackStateChangedEvent(PlaybackState.Stopped), cancellationToken);
            return false;
        }

        Track? nextTrack = null;
        lock (_lock)
        {
            int? nextIndex = _playbackOrderStrategy.GetNextIndex(_currentIndex, _playbackQueue.Count);
            if (nextIndex.HasValue && nextIndex.Value >= 0 && nextIndex.Value < _playbackQueue.Count)
            {
                _currentIndex = nextIndex.Value;
                nextTrack = _playbackQueue[_currentIndex];
                _currentTrack = nextTrack;
            }
        }

        if (nextTrack != null)
        {
            await PlayTrackInternalAsync(nextTrack, cancellationToken);
            return true;
        }

        await StopAsync(cancellationToken);
        return false;
    }

    /// <summary>
    /// 再生戦略に従って前のトラックへ遷移し再生します（UC-PLY-21）
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>前曲へ遷移または先頭復帰できた場合は <see langword="true"/></returns>
    public async Task<bool> PreviousTrackAsync(CancellationToken cancellationToken = default)
    {
        if (_audioService != null)
        {
            bool moved = await _audioService.PreviousAsync(cancellationToken);
            if (moved && _audioService.CurrentTrack is { } current)
            {
                await PublishTrackStartedEventsAsync(current, cancellationToken);
                return true;
            }

            return false;
        }

        Track? prevTrack = null;
        lock (_lock)
        {
            int? prevIndex = _playbackOrderStrategy.GetPreviousIndex(_currentIndex, _playbackQueue.Count);
            if (prevIndex.HasValue && prevIndex.Value >= 0 && prevIndex.Value < _playbackQueue.Count)
            {
                _currentIndex = prevIndex.Value;
                prevTrack = _playbackQueue[_currentIndex];
                _currentTrack = prevTrack;
            }
        }

        if (prevTrack != null)
        {
            await PlayTrackInternalAsync(prevTrack, cancellationToken);
            return true;
        }

        await StopAsync(cancellationToken);
        return false;
    }

    private async Task PlayTrackInternalAsync(Track track, CancellationToken cancellationToken)
    {
        if (_audioEngine != null)
        {
            await _audioEngine.LoadTrackAsync(track, cancellationToken);
            await _audioEngine.PlayAsync(cancellationToken);
        }

        await PublishTrackStartedEventsAsync(track, cancellationToken);
    }

    private async Task PublishTrackStartedEventsAsync(Track track, CancellationToken cancellationToken)
    {
        await PublishEventAsync(new TrackChangedEvent(track, track.Duration), cancellationToken);
        await PublishEventAsync(new PlaybackStateChangedEvent(PlaybackState.Playing), cancellationToken);
    }

    private Task PublishEventAsync<TEvent>(TEvent applicationEvent, CancellationToken cancellationToken)
        where TEvent : IApplicationEvent
    {
        return _eventBus != null
            ? _eventBus.PublishAsync(applicationEvent, cancellationToken)
            : Task.CompletedTask;
    }

    private static int IndexOfTrack(IReadOnlyList<Track> tracks, Track target)
    {
        for (int i = 0; i < tracks.Count; i++)
        {
            if (tracks[i].Id == target.Id)
            {
                return i;
            }
        }

        return -1;
    }

    private async void OnPlaybackEnded(object? sender, EventArgs e)
    {
        await NextTrackAsync();
    }
}
