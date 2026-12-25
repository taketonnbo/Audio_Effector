using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using NAudio.Dsp;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NLog;

namespace AudioEffector.Infrastructure.Audio;

/// <summary>
/// オーディオ再生、プレイリスト管理、イコライザー処理を統括するコアサービス具象クラス
/// NAudioを使用しています
/// </summary>
public class AudioService : IAudioService
{
    /// <summary>
    /// 予約キュー（<see cref="UserQueue"/>）の公開スライディングウィンドウ上限件数
    /// </summary>
    public const int UserQueueWindowSize = IAudioService.UserQueueWindowSize;

    /// <summary>
    /// アルバム残り曲キュー（<see cref="AlbumQueue"/>）の公開スライディングウィンドウ上限件数
    /// </summary>
    public const int AlbumQueueWindowSize = IAudioService.AlbumQueueWindowSize;

    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private readonly object _lock = new();
    private readonly object _outputTransitionLock = new();
    private readonly HashSet<string> _playedTrackPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PreviousTrackEntry> _previousTrackHistory = new();
    private const int MaxPreviousTrackHistorySize = 200;
    private const double PreviousSeekThresholdSeconds = 3.0;
    private const int ProbabilisticLookaheadSize = 20;

    private readonly record struct PreviousTrackEntry(Track Track, bool WasFromUserQueue);
    private const int RecentShuffleHistoryCapacity = 5;

    private readonly IUiDispatcher _uiDispatcher;
    private readonly ISettingsService? _settingsService;
    private readonly IAudioOutputFactory _outputFactory;
    private readonly IShuffleOrderGenerator _shuffleOrderGenerator;
    private readonly IListeningStatsRepository? _listeningStatsRepository;
    private readonly TimeProvider _timeProvider;
    private readonly float[] _equalizerBandGains = new float[10];
    private readonly List<Track> _recentShuffledTracks = new();
    private ShuffleSettings _shuffleSettings = ShuffleSettings.Default;
    private bool _hasExplicitShuffleSettings;
    private bool _hasLoadedShuffleSettings;
    private bool _isProbabilisticAlbumQueue;

    /// <summary>
    /// AudioServiceの新しいインスタンスを初期化します
    /// </summary>
    /// <param name="uiDispatcher">UIスレッドへのディスパッチャー（未指定時はヘッドレス用既定実装を使用）</param>
    /// <param name="settingsService">設定サービス（未指定時は既定のJSONリポジトリから読み込み）</param>
    /// <param name="outputFactory">出力デバイス生成ファクトリ（未指定時は WASAPI 共有モード優先＋WaveOut フォールバックの既定実装を使用）</param>
    /// <param name="shuffleOrderGenerator">シャッフル順序生成器（未指定時は既定実装を使用）</param>
    /// <param name="listeningStatsRepository">楽曲別再生回数取得用のリスニング統計リポジトリ（未指定時は再生回数なしとして動作）</param>
    /// <param name="timeProvider">実再生時間計測に使用する時間プロバイダ（未指定時は <see cref="TimeProvider.System"/>）</param>
    public AudioService(
        IUiDispatcher? uiDispatcher = null,
        ISettingsService? settingsService = null,
        IAudioOutputFactory? outputFactory = null,
        IShuffleOrderGenerator? shuffleOrderGenerator = null,
        IListeningStatsRepository? listeningStatsRepository = null,
        TimeProvider? timeProvider = null)
    {
        _uiDispatcher = uiDispatcher ?? ImmediateUiDispatcher.Instance;
        _settingsService = settingsService;
        _outputFactory = outputFactory ?? AudioOutputFactory.Instance;
        _shuffleOrderGenerator = shuffleOrderGenerator ?? new WeightedShuffleOrderGenerator();
        _listeningStatsRepository = listeningStatsRepository;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    private IWavePlayer? _outputDevice;
    private AudioSampleStream? _audioFile;
    private DsdDoPWaveProvider? _dopProvider;
    private BufferedAsyncSampleProvider? _readAheadBuffer;
    private EqualizerDsp? _equalizer;
    private bool _equalizerEnabled = true;
    private float _equalizerPreampDb;
    private bool _equalizerLimiterEnabled;
    private List<Track> _userQueue = new();
    private List<Track> _pendingUserTracks = new();
    private int _pendingUserIndex;
    private List<Track> _albumQueue = new();
    private List<Track> _pendingAlbumTracks = new();
    private int _pendingAlbumIndex;
    private List<Track> _originalAlbumTracks = new();
    private List<Track> _playlist = new();
    private IReadOnlyDictionary<TrackId, int>? _cachedPlayCountSnapshot;
    private int _playCountSnapshotRefreshInFlight;
    private Track? _currentlyPlayingTrack;
    private bool _isCurrentlyPlayingFromUserQueue;
    private bool _isShuffleEnabled;
    private bool _isRepeatEnabled;
    private bool _wasPlayingBeforeSeek;
    private Guid _currentPlaybackId;
    private Guid _pendingPlaybackRequestId;
    private Guid? _activeLoadingPlaybackId;
    private bool _isPlaybackLoading;
    private bool _hasUnnotifiedOutputRelease;

    private int _sampleRate = 44100;
    private int _bufferSizeMs = 100;
    private AudioOutputMode _outputMode = AudioOutputMode.WasapiShared;
    private bool _followSourceSampleRate;
    private DsdOutputMode _dsdOutputMode = DsdOutputMode.PcmConversion;
    private bool _hasExplicitOutputSettings;
    private string? _outputDeviceId;
    private bool _hasExplicitOutputDevice;
    private bool _isOutputDeviceReinitializing;
    private Track? _reinitializingTrack;
    private bool _reinitializingWasPlaying;
    private TimeSpan _reinitializingResumePosition;
    private volatile bool _isDoPActive;
    private string _activeOutputStatusText = string.Empty;
    private AudioSignalPathInfo _baseSignalPathInfo = AudioSignalPathInfo.Empty;
    private WdlResamplingSampleProvider? _resampler;
    private VolumeSampleProvider? _masterVolumeProvider;
    private SampleAggregator? _sampleAggregator;
    private PositionTrackingSampleProvider? _positionTracker;
    private long _totalTimeTicks;

    /// <summary>
    /// 現在 DoP (DSD over PCM) ネイティブ出力がアクティブかどうかを取得します
    /// </summary>
    public bool IsDoPActive => _isDoPActive;

    /// <summary>
    /// 現在の出力方式またはフォールバック状態を表すステータス文字列を取得します
    /// </summary>
    public string ActiveOutputStatusText => Volatile.Read(ref _activeOutputStatusText);

    /// <summary>
    /// 出力方式の確定（DoP バイパス開始や排他モードからのフォールバック等）時に発生するイベント
    /// </summary>
    public event Action<string>? OutputStatusChanged;

    /// <summary>
    /// 排他モードや DoP 出力の初期化失敗等により段階的自動フォールバックが発生した際に発生するイベント（通知用メッセージ）
    /// </summary>
    public event Action<string>? OutputFallbackOccurred;

    /// <summary>
    /// アプリ側で設定された音声出力デバイス識別子が変更された際に発生するイベント（システム既定時は <see langword="null"/>）
    /// </summary>
    public event Action<string?>? OutputDeviceChanged;

    /// <summary>
    /// ユーザーが手動で追加した予約キュー（最大 <see cref="UserQueueWindowSize"/> 件のスライディングウィンドウ）
    /// </summary>
    public IReadOnlyList<Track> UserQueue
    {
        get { lock (_lock) { return new List<Track>(_userQueue); } }
    }

    /// <summary>
    /// 予約キューの実際の残り総曲数（<see cref="UserQueue"/> の表示分と未補充の予定曲数の合算）
    /// </summary>
    public int RemainingUserQueueCount
    {
        get { lock (_lock) { return _userQueue.Count + PendingUserRemainingCountLocked; } }
    }

    /// <summary>
    /// アルバムから引き続いて再生される予定のキュー（最大 <see cref="AlbumQueueWindowSize"/> 件のスライディングウィンドウ）
    /// </summary>
    public IReadOnlyList<Track> AlbumQueue
    {
        get { lock (_lock) { return new List<Track>(_albumQueue); } }
    }

    /// <summary>
    /// アルバム残り曲キューの実際の残り総曲数（<see cref="AlbumQueue"/> の表示分と未補充の予定曲数の合算）
    /// </summary>
    public int RemainingAlbumQueueCount
    {
        get { lock (_lock) { return _albumQueue.Count + PendingAlbumRemainingCountLocked; } }
    }

    /// <summary>
    /// 現在再生中の楽曲および再生状態を維持したまま、予約キューおよびアルバム残り曲キューをすべてクリアします
    /// </summary>
    public void ClearQueue()
    {
        List<Track>? changedPlaylist = null;
        lock (_lock)
        {
            bool hadItems = _userQueue.Count > 0
                || PendingUserRemainingCountLocked > 0
                || _albumQueue.Count > 0
                || PendingAlbumRemainingCountLocked > 0
                || _originalAlbumTracks.Count > 0
                || _playlist.Count > 0
                || _isProbabilisticAlbumQueue;

            if (hadItems)
            {
                _userQueue.Clear();
                ClearPendingUserTracksLocked();
                _albumQueue.Clear();
                ClearPendingAlbumTracksLocked();
                _originalAlbumTracks.Clear();
                _isProbabilisticAlbumQueue = false;
                changedPlaylist = new List<Track>();
                _playlist = changedPlaylist;
                UpdateFinalTrackMarkerLocked();
            }
        }

        if (changedPlaylist != null)
        {
            PlaylistChanged?.Invoke(changedPlaylist);
        }
    }

    /// <summary>
    /// 予約キューのみを全クリアします
    /// </summary>
    public void ClearUserQueue()
    {
        List<Track>? changedPlaylist = null;
        lock (_lock)
        {
            if (_userQueue.Count > 0 || PendingUserRemainingCountLocked > 0)
            {
                _userQueue.Clear();
                ClearPendingUserTracksLocked();
                changedPlaylist = BuildPlaylistSnapshotLocked();
                UpdateFinalTrackMarkerLocked();
            }
        }

        if (changedPlaylist != null)
        {
            PlaylistChanged?.Invoke(changedPlaylist);
        }
    }

    /// <summary>
    /// 予約キュー内の指定インデックスにあるトラックを別の位置へ移動します
    /// </summary>
    /// <param name="fromIndex">移動元のインデックス（0始まり）</param>
    /// <param name="toIndex">移動先のインデックス（0始まり）</param>
    public void MoveUserQueueItem(int fromIndex, int toIndex)
    {
        List<Track>? changedPlaylist = null;
        lock (_lock)
        {
            if (fromIndex < 0 || fromIndex >= _userQueue.Count ||
                toIndex < 0 || toIndex >= _userQueue.Count ||
                fromIndex == toIndex)
            {
                return;
            }

            var item = _userQueue[fromIndex];
            _userQueue.RemoveAt(fromIndex);
            _userQueue.Insert(toIndex, item);

            changedPlaylist = BuildPlaylistSnapshotLocked();
            UpdateFinalTrackMarkerLocked();
        }

        PlaylistChanged?.Invoke(changedPlaylist);
    }

    /// <summary>
    /// アルバム残り曲キュー内の指定インデックスにあるトラックを別の位置へ移動します
    /// </summary>
    /// <param name="fromIndex">移動元のインデックス（0始まり）</param>
    /// <param name="toIndex">移動先のインデックス（0始まり）</param>
    public void MoveAlbumQueueItem(int fromIndex, int toIndex)
    {
        List<Track>? changedPlaylist = null;
        lock (_lock)
        {
            if (fromIndex < 0 || fromIndex >= _albumQueue.Count ||
                toIndex < 0 || toIndex >= _albumQueue.Count ||
                fromIndex == toIndex)
            {
                return;
            }

            var item = _albumQueue[fromIndex];
            _albumQueue.RemoveAt(fromIndex);
            _albumQueue.Insert(toIndex, item);

            changedPlaylist = BuildPlaylistSnapshotLocked();
            UpdateFinalTrackMarkerLocked();
        }

        PlaylistChanged?.Invoke(changedPlaylist);
    }

    /// <summary>
    /// アルバム残り曲キューの指定トラックを予約キューの指定位置へ昇格移動します
    /// </summary>
    /// <param name="fromAlbumIndex">移動元のアルバムキューインデックス（0始まり）</param>
    /// <param name="toUserIndex">移動先の予約キュー挿入インデックス（0始まり、末尾追加時は件数と一致）</param>
    public void MoveAlbumQueueItemToUserQueue(int fromAlbumIndex, int toUserIndex)
    {
        List<Track>? changedPlaylist = null;
        lock (_lock)
        {
            if (fromAlbumIndex < 0 || fromAlbumIndex >= _albumQueue.Count)
            {
                return;
            }

            int clampedToIndex = Math.Clamp(toUserIndex, 0, _userQueue.Count);
            var item = _albumQueue[fromAlbumIndex];
            _albumQueue.RemoveAt(fromAlbumIndex);
            _userQueue.Insert(clampedToIndex, item);
            TrimUserQueueOverflowToBacklogLocked();

            ReplenishAlbumQueueLocked();
            changedPlaylist = BuildPlaylistSnapshotLocked();
            UpdateFinalTrackMarkerLocked();
        }

        PlaylistChanged?.Invoke(changedPlaylist);
    }

    /// <summary>
    /// 再生統計の計上基準となる最小実再生時間（1分）。
    /// 楽曲長が 1 分以上の場合は 1 分以上の実再生、1 分未満の楽曲は完奏（すべて再生）で計上します。
    /// </summary>
    public static readonly TimeSpan MinPlaybackDurationForStats = TimeSpan.FromMinutes(1);

    /// <summary>
    /// 再生履歴・統計に追加するための最小実再生時間（秒）
    /// </summary>
    public const double MinPlaybackSecondsForHistory = 60.0;

    private Track? _lastPlayingTrack;
    private Track? _finalTrackOfQueue;
    private bool _isCurrentlyPlayingFinalTrack;
    private bool _stopRequested;
    private bool _currentTrackReportedAsEnded;
    private TimeSpan _accumulatedPlaybackDuration;
    private long? _playbackSegmentStartTimestamp;
    private bool _hasSeekedCurrentTrack;

    /// <summary>
    /// トラックが変更された際に発生するイベント（未選択・キュー空時は null）
    /// </summary>
    public event Action<Track?>? TrackChanged;

    /// <summary>
    /// 再生状態（再生中/停止）が変更された際に発生するイベント
    /// </summary>
    public event Action<bool>? PlaybackStateChanged;

    /// <summary>
    /// 再生準備中（楽曲ロード・出力デバイス初期化中）状態が変更された際に発生するイベント
    /// </summary>
    public event Action<bool>? PlaybackLoadingStateChanged;

    /// <summary>
    /// 再生が停止した際に発生するイベント
    /// </summary>
    public event Action? PlaybackStopped;

    /// <summary>
    /// プレイリストの最後（リピートなし）に到達した際に発生するイベント
    /// </summary>
    public event EventHandler? PlaylistEnded;

    /// <summary>
    /// 楽曲の再生が終了（完奏または一定時間以上の再生後の遷移・停止）した際に発生するイベント
    /// </summary>
    public event Action<Track>? TrackPlaybackEnded;

    /// <summary>
    /// FFT計算結果が利用可能になった際に発生するイベント（旧互換：現在はオーディオスレッド分離のため <see cref="TryGetLatestFftMagnitudes"/> によるプル取得を使用）
    /// </summary>
    public event EventHandler<FftEventArgs>? FftCalculated
    {
        add { }
        remove { }
    }

    /// <summary>
    /// プレイリスト（再生キュー）の順序や内容が変更された際に発生するイベント
    /// </summary>
    public event Action<List<Track>>? PlaylistChanged;

    /// <summary>
    /// 音量が変更された際に発生するイベント
    /// </summary>
    public event Action<float>? VolumeChanged;

    /// <summary>
    /// ミュート状態が変更された際に発生するイベント
    /// </summary>
    public event Action<bool>? MutedChanged;

    /// <summary>
    /// シーク操作により再生位置が明示的に変更された際に発生するイベント
    /// </summary>
    public event Action<TimeSpan>? PositionChanged;

    /// <summary>
    /// シャッフル再生の有効状態が変更された際に発生するイベント
    /// </summary>
    public event Action<bool>? ShuffleChanged;

    /// <summary>
    /// リピート再生の有効状態が変更された際に発生するイベント
    /// </summary>
    public event Action<bool>? RepeatChanged;

    /// <summary>
    /// コレクション再生によりキュー生成元リスト名（アルバム名・プレイリスト名）が変更された際に発生するイベント
    /// </summary>
    public event Action<string>? QueueSourceNameChanged;

    /// <summary>
    /// イコライザーの周波数帯域定義（10バンド）
    /// </summary>
    public float[] Frequencies { get; } = [.. EqualizerPreset.STANDARD_10_BAND_FREQUENCIES];

    /// <summary>
    /// 現在ロード・再生対象のトラックを取得します（未選択・完全停止時は null）
    /// </summary>
    public Track? CurrentTrack
    {
        get
        {
            lock (_lock)
            {
                return _currentlyPlayingTrack;
            }
        }
    }

    /// <summary>
    /// 現在再生中かどうかを取得します
    /// </summary>
    public bool IsPlaying
    {
        get
        {
            lock (_lock)
            {
                return _outputDevice?.PlaybackState == NAudio.Wave.PlaybackState.Playing;
            }
        }
    }

    /// <summary>
    /// 現在一時停止中かどうかを取得します
    /// </summary>
    public bool IsPaused
    {
        get
        {
            lock (_lock)
            {
                return _outputDevice?.PlaybackState == NAudio.Wave.PlaybackState.Paused;
            }
        }
    }

    /// <summary>
    /// 現在再生準備中（楽曲ロード・出力デバイス初期化中）かどうかを取得します
    /// </summary>
    public bool IsPlaybackLoading => Volatile.Read(ref _isPlaybackLoading);

    /// <summary>
    /// シャッフル再生が有効かどうかを取得または設定します
    /// </summary>
    public bool IsShuffleEnabled
    {
        get => _isShuffleEnabled;
        set
        {
            IReadOnlyDictionary<TrackId, int>? playCounts = null;
            if (value)
            {
                EnsureShuffleSettingsLoaded();
                playCounts = TryLoadPlayCountSnapshot();
            }

            List<Track>? changedPlaylist = null;
            bool changed = false;
            bool forcedRepeatChanged = false;
            lock (_lock)
            {
                if (_isShuffleEnabled != value)
                {
                    _isShuffleEnabled = value;
                    changed = true;
                    if (_isShuffleEnabled)
                    {
                        if (IsProbabilisticShuffleActiveLocked && !_isRepeatEnabled)
                        {
                            _isRepeatEnabled = true;
                            forcedRepeatChanged = true;
                        }

                        ShufflePlaylist(playCounts);
                    }
                    else
                    {
                        RestorePlaylist();
                    }
                    changedPlaylist = _playlist;
                }
            }

            if (changed)
            {
                ShuffleChanged?.Invoke(value);
            }

            if (forcedRepeatChanged)
            {
                RepeatChanged?.Invoke(true);
            }

            if (changedPlaylist != null)
            {
                PlaylistChanged?.Invoke(changedPlaylist);
            }
        }
    }

    /// <summary>
    /// 現在適用されているシャッフル再生のカスタマイズ設定を取得します
    /// </summary>
    public ShuffleSettings ShuffleSettings
    {
        get
        {
            EnsureShuffleSettingsLoaded();
            lock (_lock)
            {
                return _shuffleSettings;
            }
        }
    }

    /// <summary>
    /// シャッフル再生のカスタマイズ設定を適用します
    /// </summary>
    /// <param name="settings">適用するシャッフル設定（<see langword="null"/> の場合は既定値を適用）</param>
    public void ApplyShuffleSettings(ShuffleSettings? settings)
    {
        ShuffleSettings normalized = settings ?? ShuffleSettings.Default;
        IReadOnlyDictionary<TrackId, int>? playCounts = normalized.PlayCountBalance != 0.0
            ? LoadPlayCountSnapshotDirect()
            : null;

        List<Track>? changedPlaylist = null;
        bool forcedRepeatChanged = false;
        lock (_lock)
        {
            _shuffleSettings = normalized;
            _hasExplicitShuffleSettings = true;
            _hasLoadedShuffleSettings = true;
            if (IsProbabilisticShuffleActiveLocked && !_isRepeatEnabled)
            {
                _isRepeatEnabled = true;
                forcedRepeatChanged = true;
            }

            if (_isShuffleEnabled && (_albumQueue.Count > 0 || PendingAlbumRemainingCountLocked > 0 || (_shuffleSettings.Mode == ShuffleMode.Probabilistic && _originalAlbumTracks.Count > 0)))
            {
                ShufflePlaylist(playCounts);
                changedPlaylist = _playlist;
            }
        }

        if (forcedRepeatChanged)
        {
            RepeatChanged?.Invoke(true);
        }

        if (changedPlaylist != null)
        {
            PlaylistChanged?.Invoke(changedPlaylist);
        }
    }

    private Dictionary<TrackId, int>? TryLoadPlayCountSnapshot()
    {
        if (_listeningStatsRepository == null)
        {
            return null;
        }

        double balance;
        lock (_lock)
        {
            balance = _shuffleSettings.PlayCountBalance;
        }

        return balance != 0.0 ? LoadPlayCountSnapshotDirect() : null;
    }

    private IReadOnlyDictionary<TrackId, int>? GetCachedPlayCountSnapshotOrRefresh()
    {
        if (_listeningStatsRepository == null)
        {
            return null;
        }

        double balance;
        lock (_lock)
        {
            balance = _shuffleSettings.PlayCountBalance;
        }

        if (balance == 0.0)
        {
            return null;
        }

        IReadOnlyDictionary<TrackId, int>? cached = Volatile.Read(ref _cachedPlayCountSnapshot);
        if (cached != null)
        {
            return cached.Count > 0 ? cached : null;
        }

        if (Interlocked.CompareExchange(ref _playCountSnapshotRefreshInFlight, 1, 0) == 0)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    IReadOnlyList<TrackListeningStat> trackStats = await _listeningStatsRepository
                        .GetAllTrackStatsAsync()
                        .ConfigureAwait(false);
                    Dictionary<TrackId, int>? map = BuildPlayCountMap(trackStats);
                    Volatile.Write(ref _cachedPlayCountSnapshot, map ?? (IReadOnlyDictionary<TrackId, int>)new Dictionary<TrackId, int>());
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, "シャッフル用再生回数スナップショットのバックグラウンド読み込みに失敗したため再生回数なしで継続します。");
                }
                finally
                {
                    Volatile.Write(ref _playCountSnapshotRefreshInFlight, 0);
                }
            });
        }

        return null;
    }

    private Dictionary<TrackId, int>? LoadPlayCountSnapshotDirect()
    {
        if (_listeningStatsRepository == null)
        {
            return null;
        }

        try
        {
            IReadOnlyList<TrackListeningStat> trackStats = _listeningStatsRepository.GetAllTrackStatsAsync().GetAwaiter().GetResult();
            Dictionary<TrackId, int>? map = BuildPlayCountMap(trackStats);
            Volatile.Write(ref _cachedPlayCountSnapshot, map ?? (IReadOnlyDictionary<TrackId, int>)new Dictionary<TrackId, int>());
            return map;
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "シャッフル用再生回数スナップショットの読み込みに失敗したため再生回数なしで継続します。");
            return null;
        }
    }

    private static Dictionary<TrackId, int>? BuildPlayCountMap(IReadOnlyList<TrackListeningStat>? trackStats)
    {
        if (trackStats == null || trackStats.Count == 0)
        {
            return null;
        }

        var map = new Dictionary<TrackId, int>(trackStats.Count);
        foreach (TrackListeningStat stat in trackStats)
        {
            if (stat.TrackId.Value != Guid.Empty && stat.PlayCount > 0)
            {
                map[stat.TrackId] = stat.PlayCount;
            }
        }

        return map;
    }

    private void EnsureShuffleSettingsLoaded()
    {
        if (_settingsService == null)
        {
            return;
        }

        lock (_lock)
        {
            if (_hasExplicitShuffleSettings || _hasLoadedShuffleSettings)
            {
                return;
            }
        }

        ShuffleSettings? loadedShuffleSettings = null;
        try
        {
            var loaded = LoadSettingsSync(_settingsService);
            loadedShuffleSettings = loaded?.Playback.ShuffleSettings;
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "初期シャッフル設定の読み込みに失敗したため既定値を使用します。");
        }

        lock (_lock)
        {
            if (!_hasExplicitShuffleSettings && !_hasLoadedShuffleSettings)
            {
                if (loadedShuffleSettings != null)
                {
                    _shuffleSettings = loadedShuffleSettings;
                }

                _hasLoadedShuffleSettings = true;
            }
        }
    }

    private bool IsProbabilisticShuffleActiveLocked =>
        _isShuffleEnabled && _shuffleSettings.Mode == ShuffleMode.Probabilistic;

    /// <summary>
    /// リピート再生が有効かどうかを取得または設定します
    /// </summary>
    public bool IsRepeatEnabled
    {
        get => _isRepeatEnabled;
        set
        {
            bool effectiveValue = value;
            bool changed = false;
            lock (_lock)
            {
                if (!effectiveValue && IsProbabilisticShuffleActiveLocked)
                {
                    effectiveValue = true;
                }

                if (_isRepeatEnabled != effectiveValue)
                {
                    _isRepeatEnabled = effectiveValue;
                    changed = true;
                }
            }

            if (changed)
            {
                RepeatChanged?.Invoke(effectiveValue);
            }
        }
    }

    /// <summary>
    /// プレイリストを設定します
    /// </summary>
    /// <param name="tracks">トラックリスト</param>
    /// <param name="startTrack">最初に再生対象とするトラック（省略可）</param>
    public void SetPlaylist(List<Track> tracks, Track? startTrack = null)
    {
        bool isEmpty = (tracks == null || tracks.Count == 0);
        Track? endedTrack = null;
        bool forcedRepeatChanged = false;
        IReadOnlyDictionary<TrackId, int>? playCounts = null;
        if (!isEmpty && _isShuffleEnabled)
        {
            EnsureShuffleSettingsLoaded();
            playCounts = TryLoadPlayCountSnapshot();
        }

        lock (_lock)
        {
            endedTrack = CheckAndPreparePlaybackEnded(forceEnded: false);
            _playedTrackPaths.Clear();
            _previousTrackHistory.Clear();
            _recentShuffledTracks.Clear();
            _lastPlayingTrack = null;
            _currentTrackReportedAsEnded = false;
            ResetPlaybackDurationTrackingLocked();
            _userQueue.Clear();
            ClearPendingUserTracksLocked();
            _isCurrentlyPlayingFromUserQueue = false;

            if (isEmpty)
            {
                _originalAlbumTracks.Clear();
                _albumQueue.Clear();
                ClearPendingAlbumTracksLocked();
                _playlist = new List<Track>();
                _currentlyPlayingTrack = null;
                _finalTrackOfQueue = null;
                _isCurrentlyPlayingFinalTrack = false;
                _isProbabilisticAlbumQueue = false;
            }
            else
            {
                _originalAlbumTracks = new List<Track>(tracks!);
                var currentTrack = startTrack ?? tracks![0];
                _currentlyPlayingTrack = currentTrack;
                RecordRecentShuffleTrackLocked(currentTrack);

                if (_isShuffleEnabled)
                {
                    if (IsProbabilisticShuffleActiveLocked && !_isRepeatEnabled)
                    {
                        _isRepeatEnabled = true;
                        forcedRepeatChanged = true;
                    }

                    var remaining = tracks!.Where(t => !string.Equals(t.FilePath, currentTrack.FilePath, StringComparison.OrdinalIgnoreCase)).ToList();
                    ApplyShuffledAlbumQueueLocked(remaining, currentTrack, playCounts);
                }
                else
                {
                    _isProbabilisticAlbumQueue = false;
                    int startIdx = tracks!.FindIndex(t => string.Equals(t.FilePath, currentTrack.FilePath, StringComparison.OrdinalIgnoreCase));
                    List<Track> upcoming = startIdx >= 0
                        ? tracks!.Skip(startIdx + 1).ToList()
                        : tracks!.Where(t => !string.Equals(t.FilePath, currentTrack.FilePath, StringComparison.OrdinalIgnoreCase)).ToList();
                    SetAlbumQueueFromSequenceLocked(upcoming);
                }

                _playlist = new List<Track>(_albumQueue);
                UpdateFinalTrackMarkerLocked();
            }
        }

        if (endedTrack != null)
        {
            TrackPlaybackEnded?.Invoke(endedTrack);
        }

        if (forcedRepeatChanged)
        {
            RepeatChanged?.Invoke(true);
        }

        if (isEmpty)
        {
            Stop();
            TrackChanged?.Invoke(null);
            PlaylistChanged?.Invoke(new List<Track>());
            return;
        }

        List<Track> playlistSnapshot;
        lock (_lock)
        {
            playlistSnapshot = _playlist;
        }

        PlaylistChanged?.Invoke(playlistSnapshot);
        if (_currentlyPlayingTrack != null)
        {
            TrackChanged?.Invoke(_currentlyPlayingTrack);
        }
    }

    /// <summary>
    /// トラックコレクションをキューに追加します（単曲またはアルバム）
    /// </summary>
    /// <param name="tracks">追加するトラックコレクション</param>
    /// <param name="playNext">trueの場合、現在再生中の楽曲の直後に追加（次に再生）。falseの場合、キュー末尾に追加（最後に再生）。</param>
    public void EnqueueTracks(IReadOnlyList<Track> tracks, bool playNext)
    {
        if (tracks == null || tracks.Count == 0) return;
        IReadOnlyDictionary<TrackId, int>? playCounts = null;
        if (_isShuffleEnabled && tracks.Count > 1)
        {
            EnsureShuffleSettingsLoaded();
            playCounts = GetCachedPlayCountSnapshotOrRefresh();
        }

        List<Track> changedPlaylist;
        lock (_lock)
        {
            if (playNext)
            {
                // 仕様: 「次に再生」は予約キューの先頭に追加
                IReadOnlyList<Track> tracksToAdd = tracks;
                if (_isShuffleEnabled && tracks.Count > 1)
                {
                    // シャッフル中かつ複数曲追加の場合、追加群内のみをシャッフルして追加
                    var shuffledTracks = new List<Track>(tracks);
                    ShuffleTracksLocked(shuffledTracks, _currentlyPlayingTrack, playCounts);
                    tracksToAdd = shuffledTracks;
                }

                PrependTracksToUserQueueLocked(tracksToAdd);
            }
            else
            {
                // 仕様: 「最後に再生」を行うと、予約キューとアルバムの残りを統合し、まとめて予約キューとする
                AppendToUserQueueLocked(_albumQueue);
                AppendPendingAlbumTracksToUserQueueLocked();
                _albumQueue.Clear();
                ClearPendingAlbumTracksLocked();
                _originalAlbumTracks.Clear();
                _isProbabilisticAlbumQueue = false;

                if (_isShuffleEnabled && tracks.Count > 1)
                {
                    // 複数曲追加の場合、追加群内のみをシャッフルして末尾追加
                    Track? tailReference = GetUserQueueTailLocked() ?? _currentlyPlayingTrack;
                    var shuffledTracks = new List<Track>(tracks);
                    ShuffleTracksLocked(shuffledTracks, tailReference, playCounts);
                    AppendToUserQueueLocked(shuffledTracks);
                }
                else
                {
                    AppendToUserQueueLocked(tracks);
                }
            }

            changedPlaylist = BuildPlaylistSnapshotLocked();
            UpdateFinalTrackMarkerLocked();
        }

        PlaylistChanged?.Invoke(changedPlaylist);
    }

    /// <summary>
    /// 指定されたトラックをキューから削除します
    /// </summary>
    /// <param name="track">削除対象のトラック</param>
    public void RemoveTrack(Track track)
    {
        if (track == null) return;

        List<Track> changedPlaylist;
        lock (_lock)
        {
            _userQueue.RemoveAll(t => string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
            RemoveFromPendingUserTracksLocked(track.FilePath);
            _albumQueue.RemoveAll(t => string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
            RemoveFromPendingAlbumTracksLocked(track.FilePath);
            _originalAlbumTracks.RemoveAll(t => string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));

            ReplenishUserQueueLocked();
            ReplenishAlbumQueueLocked();
            changedPlaylist = BuildPlaylistSnapshotLocked();
            UpdateFinalTrackMarkerLocked();
        }

        PlaylistChanged?.Invoke(changedPlaylist);
    }

    private int PendingUserRemainingCountLocked => Math.Max(0, _pendingUserTracks.Count - _pendingUserIndex);

    private void ClearPendingUserTracksLocked()
    {
        _pendingUserTracks.Clear();
        _pendingUserIndex = 0;
    }

    private void CompactPendingUserTracksLocked()
    {
        if (_pendingUserIndex > 0)
        {
            _pendingUserTracks.RemoveRange(0, _pendingUserIndex);
            _pendingUserIndex = 0;
        }
    }

    private Track? GetUserQueueTailLocked()
    {
        if (PendingUserRemainingCountLocked > 0)
        {
            return _pendingUserTracks[^1];
        }

        return _userQueue.Count > 0 ? _userQueue[^1] : null;
    }

    private bool IsTrackInUserQueueLocked(string filePath)
    {
        for (int i = 0; i < _userQueue.Count; i++)
        {
            if (string.Equals(_userQueue[i].FilePath, filePath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        for (int i = _pendingUserIndex; i < _pendingUserTracks.Count; i++)
        {
            if (string.Equals(_pendingUserTracks[i].FilePath, filePath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void TrimUserQueueOverflowToBacklogLocked()
    {
        int overflowCount = _userQueue.Count - UserQueueWindowSize;
        if (overflowCount <= 0)
        {
            return;
        }

        if (overflowCount == 1 && _pendingUserIndex > 0)
        {
            _pendingUserIndex--;
            _pendingUserTracks[_pendingUserIndex] = _userQueue[UserQueueWindowSize];
            _userQueue.RemoveAt(UserQueueWindowSize);
            return;
        }

        List<Track> overflow = _userQueue.GetRange(UserQueueWindowSize, overflowCount);
        _userQueue.RemoveRange(UserQueueWindowSize, overflowCount);
        if (PendingUserRemainingCountLocked == 0)
        {
            ClearPendingUserTracksLocked();
            _pendingUserTracks.AddRange(overflow);
        }
        else
        {
            CompactPendingUserTracksLocked();
            _pendingUserTracks.InsertRange(0, overflow);
        }
    }

    private void PrependTracksToUserQueueLocked(IReadOnlyList<Track> tracksToAdd)
    {
        int addCount = tracksToAdd.Count;
        if (addCount == 0)
        {
            return;
        }

        if (addCount < UserQueueWindowSize)
        {
            _userQueue.InsertRange(0, tracksToAdd);
            TrimUserQueueOverflowToBacklogLocked();
            return;
        }

        int oldPendingCount = PendingUserRemainingCountLocked;
        int newPendingCount = (addCount - UserQueueWindowSize) + _userQueue.Count + oldPendingCount;
        var newPending = new List<Track>(newPendingCount);
        for (int i = UserQueueWindowSize; i < addCount; i++)
        {
            newPending.Add(tracksToAdd[i]);
        }

        newPending.AddRange(_userQueue);
        for (int i = _pendingUserIndex; i < _pendingUserTracks.Count; i++)
        {
            newPending.Add(_pendingUserTracks[i]);
        }

        var newWindow = new List<Track>(UserQueueWindowSize);
        for (int i = 0; i < UserQueueWindowSize; i++)
        {
            newWindow.Add(tracksToAdd[i]);
        }

        _userQueue = newWindow;
        _pendingUserTracks = newPending;
        _pendingUserIndex = 0;
    }

    private void AppendToUserQueueLocked(IReadOnlyList<Track> tracksToAdd)
    {
        int addCount = tracksToAdd.Count;
        if (addCount == 0)
        {
            return;
        }

        if (PendingUserRemainingCountLocked > 0)
        {
            _pendingUserTracks.AddRange(tracksToAdd);
            return;
        }

        int availableWindow = Math.Max(0, UserQueueWindowSize - _userQueue.Count);
        int windowFillCount = Math.Min(availableWindow, addCount);
        for (int i = 0; i < windowFillCount; i++)
        {
            _userQueue.Add(tracksToAdd[i]);
        }

        if (windowFillCount < addCount)
        {
            ClearPendingUserTracksLocked();
            for (int i = windowFillCount; i < addCount; i++)
            {
                _pendingUserTracks.Add(tracksToAdd[i]);
            }
        }
    }

    private void AppendPendingAlbumTracksToUserQueueLocked()
    {
        int pendingCount = PendingAlbumRemainingCountLocked;
        if (pendingCount == 0)
        {
            return;
        }

        if (PendingUserRemainingCountLocked > 0)
        {
            for (int i = _pendingAlbumIndex; i < _pendingAlbumTracks.Count; i++)
            {
                _pendingUserTracks.Add(_pendingAlbumTracks[i]);
            }

            return;
        }

        int availableWindow = Math.Max(0, UserQueueWindowSize - _userQueue.Count);
        int cursor = _pendingAlbumIndex;
        while (availableWindow > 0 && cursor < _pendingAlbumTracks.Count)
        {
            _userQueue.Add(_pendingAlbumTracks[cursor]);
            cursor++;
            availableWindow--;
        }

        if (cursor < _pendingAlbumTracks.Count)
        {
            ClearPendingUserTracksLocked();
            for (int i = cursor; i < _pendingAlbumTracks.Count; i++)
            {
                _pendingUserTracks.Add(_pendingAlbumTracks[i]);
            }
        }
    }

    private void RemoveFromPendingUserTracksLocked(string filePath)
    {
        if (PendingUserRemainingCountLocked == 0)
        {
            ClearPendingUserTracksLocked();
            return;
        }

        CompactPendingUserTracksLocked();
        _pendingUserTracks.RemoveAll(t => string.Equals(t.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
        if (_pendingUserTracks.Count == 0)
        {
            _pendingUserIndex = 0;
        }
    }

    private void ReplenishUserQueueLocked()
    {
        while (_userQueue.Count < UserQueueWindowSize && _pendingUserIndex < _pendingUserTracks.Count)
        {
            _userQueue.Add(_pendingUserTracks[_pendingUserIndex]);
            _pendingUserIndex++;
        }

        if (_pendingUserIndex >= _pendingUserTracks.Count)
        {
            ClearPendingUserTracksLocked();
        }
    }

    private List<Track> BuildPlaylistSnapshotLocked()
    {
        var snapshot = new List<Track>(_userQueue.Count + _albumQueue.Count);
        snapshot.AddRange(_userQueue);
        snapshot.AddRange(_albumQueue);
        _playlist = snapshot;
        return snapshot;
    }

    private int PendingAlbumRemainingCountLocked => Math.Max(0, _pendingAlbumTracks.Count - _pendingAlbumIndex);

    private void ClearPendingAlbumTracksLocked()
    {
        _pendingAlbumTracks.Clear();
        _pendingAlbumIndex = 0;
    }

    private void SetAlbumQueueFromSequenceLocked(List<Track> allUpcomingTracks)
    {
        ClearPendingAlbumTracksLocked();
        if (allUpcomingTracks.Count <= AlbumQueueWindowSize)
        {
            _albumQueue = allUpcomingTracks;
            return;
        }

        _albumQueue = allUpcomingTracks.GetRange(0, AlbumQueueWindowSize);
        _pendingAlbumTracks = allUpcomingTracks.GetRange(AlbumQueueWindowSize, allUpcomingTracks.Count - AlbumQueueWindowSize);
        _pendingAlbumIndex = 0;
    }

    private List<Track> CollectAllRemainingAlbumTracksLocked()
    {
        int pendingCount = PendingAlbumRemainingCountLocked;
        var combined = new List<Track>(_albumQueue.Count + pendingCount);
        combined.AddRange(_albumQueue);
        for (int i = _pendingAlbumIndex; i < _pendingAlbumTracks.Count; i++)
        {
            combined.Add(_pendingAlbumTracks[i]);
        }

        return combined;
    }

    private void RemoveFromPendingAlbumTracksLocked(string filePath)
    {
        if (PendingAlbumRemainingCountLocked == 0)
        {
            ClearPendingAlbumTracksLocked();
            return;
        }

        if (_pendingAlbumIndex > 0)
        {
            _pendingAlbumTracks.RemoveRange(0, _pendingAlbumIndex);
            _pendingAlbumIndex = 0;
        }

        _pendingAlbumTracks.RemoveAll(t => string.Equals(t.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
        if (_pendingAlbumTracks.Count == 0)
        {
            _pendingAlbumIndex = 0;
        }
    }

    private void ReplenishAlbumQueueLocked(
        Track? fallbackReference = null,
        IReadOnlyDictionary<TrackId, int>? playCounts = null,
        bool replenishProbabilistic = false)
    {
        if (_isProbabilisticAlbumQueue)
        {
            if (replenishProbabilistic
                && _isShuffleEnabled
                && _shuffleSettings.Mode == ShuffleMode.Probabilistic
                && IsRepeatEnabled
                && _originalAlbumTracks.Count > 0)
            {
                int targetLookahead = Math.Min(_originalAlbumTracks.Count, ProbabilisticLookaheadSize);
                int missingCount = targetLookahead - _albumQueue.Count;
                if (missingCount > 0)
                {
                    Track? tailReference = _albumQueue.Count > 0 ? _albumQueue[^1] : fallbackReference;
                    List<Track> replenished = BuildProbabilisticQueueLocked(_originalAlbumTracks, tailReference, missingCount, playCounts);
                    _albumQueue.AddRange(replenished);
                }
            }

            return;
        }

        while (_albumQueue.Count < AlbumQueueWindowSize && _pendingAlbumIndex < _pendingAlbumTracks.Count)
        {
            _albumQueue.Add(_pendingAlbumTracks[_pendingAlbumIndex]);
            _pendingAlbumIndex++;
        }

        if (_pendingAlbumIndex >= _pendingAlbumTracks.Count)
        {
            ClearPendingAlbumTracksLocked();
        }
    }

    private void UpdateFinalTrackMarkerLocked(Track? activeTrack = null)
    {
        Track? current = activeTrack ?? _currentlyPlayingTrack;
        if (PendingAlbumRemainingCountLocked > 0)
        {
            _finalTrackOfQueue = _pendingAlbumTracks[^1];
            _isCurrentlyPlayingFinalTrack = false;
        }
        else if (_albumQueue.Count > 0)
        {
            _finalTrackOfQueue = _albumQueue[^1];
            _isCurrentlyPlayingFinalTrack = false;
        }
        else if (PendingUserRemainingCountLocked > 0)
        {
            _finalTrackOfQueue = _pendingUserTracks[^1];
            _isCurrentlyPlayingFinalTrack = false;
        }
        else if (_userQueue.Count > 0)
        {
            _finalTrackOfQueue = _userQueue[^1];
            _isCurrentlyPlayingFinalTrack = false;
        }
        else
        {
            _finalTrackOfQueue = current;
            _isCurrentlyPlayingFinalTrack = current != null;
        }
    }

    private void ShufflePlaylist(IReadOnlyDictionary<TrackId, int>? playCounts = null)
    {
        // 仕様: シャッフルの適用範囲を「AlbumQueue」に限定（UserQueue 非干渉）
        if (_shuffleSettings.Mode == ShuffleMode.Probabilistic)
        {
            List<Track> population = _originalAlbumTracks.Count > 0
                ? _originalAlbumTracks
                : CollectAllRemainingAlbumTracksLocked();
            ClearPendingAlbumTracksLocked();
            if (population.Count > 0)
            {
                int lookahead = Math.Min(population.Count, ProbabilisticLookaheadSize);
                _albumQueue = BuildProbabilisticQueueLocked(population, _currentlyPlayingTrack, lookahead, playCounts);
                _isProbabilisticAlbumQueue = true;
            }
        }
        else if (_isProbabilisticAlbumQueue && _originalAlbumTracks.Count > 0)
        {
            // Probabilistic → FullCycle 切替時は既再生曲と現在曲を除外して重複のない未再生一巡キューを再構成する
            var remaining = _originalAlbumTracks
                .Where(t =>
                    (_currentlyPlayingTrack == null || !string.Equals(t.FilePath, _currentlyPlayingTrack.FilePath, StringComparison.OrdinalIgnoreCase))
                    && !_playedTrackPaths.Contains(t.FilePath))
                .ToList();
            if (remaining.Count == 0 && _originalAlbumTracks.Count > 1)
            {
                // 全曲再生済みの場合は現在曲以外を次サイクル候補として構成
                remaining = _currentlyPlayingTrack != null
                    ? _originalAlbumTracks.Where(t => !string.Equals(t.FilePath, _currentlyPlayingTrack.FilePath, StringComparison.OrdinalIgnoreCase)).ToList()
                    : new List<Track>(_originalAlbumTracks);
            }

            if (remaining.Count > 1)
            {
                ShuffleTracksLocked(remaining, _currentlyPlayingTrack, playCounts);
            }

            SetAlbumQueueFromSequenceLocked(remaining);
            _isProbabilisticAlbumQueue = false;
        }
        else if (_albumQueue.Count + PendingAlbumRemainingCountLocked > 1)
        {
            // FullCycle 維持時は未再生のウィンドウ＋未補充バックログ全体を再シャッフルし、既再生曲を復活させない
            List<Track> allRemaining = CollectAllRemainingAlbumTracksLocked();
            ShuffleTracksLocked(allRemaining, _currentlyPlayingTrack, playCounts);
            SetAlbumQueueFromSequenceLocked(allRemaining);
            _isProbabilisticAlbumQueue = false;
        }
        else
        {
            _isProbabilisticAlbumQueue = false;
        }

        BuildPlaylistSnapshotLocked();
        UpdateFinalTrackMarkerLocked();
    }

    private void ApplyShuffledAlbumQueueLocked(
        List<Track> remainingForFullCycle,
        Track? referenceTrack,
        IReadOnlyDictionary<TrackId, int>? playCounts)
    {
        if (_shuffleSettings.Mode == ShuffleMode.Probabilistic && _originalAlbumTracks.Count > 0)
        {
            int lookahead = Math.Min(_originalAlbumTracks.Count, ProbabilisticLookaheadSize);
            ClearPendingAlbumTracksLocked();
            _isProbabilisticAlbumQueue = true;
            _albumQueue = BuildProbabilisticQueueLocked(_originalAlbumTracks, referenceTrack, lookahead, playCounts);
            return;
        }

        _isProbabilisticAlbumQueue = false;
        var result = new List<Track>(remainingForFullCycle);
        ShuffleTracksLocked(result, referenceTrack, playCounts);
        SetAlbumQueueFromSequenceLocked(result);
    }

    private List<Track> BuildProbabilisticQueueLocked(
        List<Track> population,
        Track? referenceTrack,
        int targetCount,
        IReadOnlyDictionary<TrackId, int>? playCounts)
    {
        var result = new List<Track>(targetCount);
        if (population.Count == 0 || targetCount <= 0)
        {
            return result;
        }

        var simulatedHistory = new List<Track>(_recentShuffledTracks);
        Track? currentRef = referenceTrack;
        if (currentRef != null && (simulatedHistory.Count == 0 || !string.Equals(simulatedHistory[^1].FilePath, currentRef.FilePath, StringComparison.OrdinalIgnoreCase)))
        {
            AppendToHistoryWindow(simulatedHistory, currentRef);
        }

        for (int i = 0; i < targetCount; i++)
        {
            var context = new ShuffleContext(
                candidates: population,
                settings: _shuffleSettings,
                currentTrack: currentRef,
                recentHistory: simulatedHistory,
                playCounts: playCounts);
            Track? picked = _shuffleOrderGenerator.SelectNextTrack(context);
            if (picked == null)
            {
                break;
            }

            result.Add(picked);
            currentRef = picked;
            AppendToHistoryWindow(simulatedHistory, picked);
        }

        return result;
    }

    private void RecordRecentShuffleTrackLocked(Track? track)
    {
        if (track == null)
        {
            return;
        }

        AppendToHistoryWindow(_recentShuffledTracks, track);
    }

    private static void AppendToHistoryWindow(List<Track> window, Track track)
    {
        if (window.Count >= RecentShuffleHistoryCapacity)
        {
            window.RemoveAt(0);
        }

        window.Add(track);
    }

    private void ShuffleTracksLocked(
        List<Track> list,
        Track? referenceTrack,
        IReadOnlyDictionary<TrackId, int>? playCounts = null)
    {
        if (list.Count <= 1)
        {
            return;
        }

        var context = new ShuffleContext(
            candidates: list,
            settings: _shuffleSettings,
            currentTrack: referenceTrack,
            recentHistory: _recentShuffledTracks,
            playCounts: playCounts);
        IReadOnlyList<Track> shuffled = _shuffleOrderGenerator.GenerateOrder(context);
        list.Clear();
        list.AddRange(shuffled);
    }

    private void RestorePlaylist()
    {
        // 仕様: 予約キューはそのまま保持し、アルバム残り曲のみを元のアルバムトラック順序に復元
        if (_isProbabilisticAlbumQueue && _originalAlbumTracks.Count > 0)
        {
            // 確率抽選の先読みキューには重複が含まれ得るため、元のアルバム順序から現在曲以降を重複なく復元する
            int currentIdx = _currentlyPlayingTrack != null
                ? _originalAlbumTracks.FindIndex(o => string.Equals(o.FilePath, _currentlyPlayingTrack.FilePath, StringComparison.OrdinalIgnoreCase))
                : -1;
            List<Track> restored = currentIdx >= 0
                ? _originalAlbumTracks.Skip(currentIdx + 1).ToList()
                : _originalAlbumTracks
                    .Where(o => _currentlyPlayingTrack == null || !string.Equals(o.FilePath, _currentlyPlayingTrack.FilePath, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            SetAlbumQueueFromSequenceLocked(restored);
            _isProbabilisticAlbumQueue = false;
        }
        else if (_albumQueue.Count + PendingAlbumRemainingCountLocked > 1 && _originalAlbumTracks.Count > 0)
        {
            var originalOrderMap = new Dictionary<string, int>(_originalAlbumTracks.Count, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _originalAlbumTracks.Count; i++)
            {
                originalOrderMap.TryAdd(_originalAlbumTracks[i].FilePath, i);
            }

            List<Track> restored = CollectAllRemainingAlbumTracksLocked()
                .OrderBy(t => t.TrackNumber > 0 ? (int)t.TrackNumber : int.MaxValue)
                .ThenBy(t => originalOrderMap.TryGetValue(t.FilePath, out int idx) ? idx : int.MaxValue)
                .ToList();
            SetAlbumQueueFromSequenceLocked(restored);
            _isProbabilisticAlbumQueue = false;
        }
        else
        {
            _isProbabilisticAlbumQueue = false;
        }

        BuildPlaylistSnapshotLocked();
        UpdateFinalTrackMarkerLocked();
    }

    /// <summary>
    /// 指定された楽曲を再生します
    /// </summary>
    /// <param name="track">再生対象のトラック</param>
    public void PlayTrack(Track track)
    {
        PlayTrack(track, false);
    }

    /// <summary>
    /// 指定された楽曲を再生します
    /// </summary>
    /// <param name="track">再生対象のトラック</param>
    /// <param name="insertAtBeginning">再生キューの先頭に挿入して再生するかどうか</param>
    public void PlayTrack(Track track, bool insertAtBeginning)
    {
        PrepareTrackForPlayback(track);
        PlayTrackInternal(track);
    }

    /// <summary>
    /// 指定された楽曲を再生し、デコードおよび出力デバイスの初期化・再生開始完了まで非同期で待機します
    /// </summary>
    /// <param name="track">再生対象のトラック</param>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>対象トラックの再生が正常に開始された場合は <see langword="true"/>、失敗または中断された場合は <see langword="false"/></returns>
    public Task<bool> PlayTrackAsync(Track track, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(track);
        cancellationToken.ThrowIfCancellationRequested();

        return PlayTrackTransactionalAsync(
            track,
            playlistTracks: null,
            shuffle: null,
            repeat: null,
            sourceName: null,
            startTrackIndex: null,
            cancellationToken);
    }

    /// <summary>
    /// トラックコレクションのキュー設定・シャッフル／リピート適用・開始曲の再生開始完了待機までを一貫して非同期実行します
    /// </summary>
    /// <param name="tracks">再生対象のトラックコレクション</param>
    /// <param name="startTrack">最初に再生開始するトラック（省略時は通常順なら先頭曲、シャッフル有効時はランダム選出）</param>
    /// <param name="shuffle">シャッフル再生の有効／無効（省略時は現在設定を維持）</param>
    /// <param name="repeat">リピート再生の有効／無効（省略時は現在設定を維持）</param>
    /// <param name="sourceName">キュー生成元のリスト名（アルバム名またはプレイリスト名、省略可）</param>
    /// <param name="startTrackIndex">コレクション内における開始曲の 0 始まり出現位置（同一トラック重複時の位置保持用、省略可）</param>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>再生が正常に開始された場合は開始トラック、トラック空または再生開始に失敗・中断された場合は <see langword="null"/></returns>
    public async Task<Track?> PlayPlaylistAsync(
        IReadOnlyList<Track> tracks,
        Track? startTrack = null,
        bool? shuffle = null,
        bool? repeat = null,
        string? sourceName = null,
        int? startTrackIndex = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        cancellationToken.ThrowIfCancellationRequested();

        var trackList = tracks.Where(t => t != null).ToList();
        if (trackList.Count == 0)
        {
            return null;
        }

        bool effectiveShuffle;
        lock (_lock)
        {
            effectiveShuffle = shuffle ?? _isShuffleEnabled;
        }

        Track resolvedStartTrack;
        int? resolvedStartIndex = null;
        if (startTrackIndex.HasValue && startTrackIndex.Value >= 0 && startTrackIndex.Value < trackList.Count)
        {
            resolvedStartIndex = startTrackIndex.Value;
            resolvedStartTrack = startTrack ?? trackList[resolvedStartIndex.Value];
        }
        else if (startTrack != null)
        {
            resolvedStartTrack = startTrack;
        }
        else if (effectiveShuffle)
        {
            resolvedStartIndex = Random.Shared.Next(trackList.Count);
            resolvedStartTrack = trackList[resolvedStartIndex.Value];
        }
        else
        {
            resolvedStartIndex = 0;
            resolvedStartTrack = trackList[0];
        }

        bool started = await PlayTrackTransactionalAsync(
            resolvedStartTrack,
            playlistTracks: trackList,
            shuffle: shuffle,
            repeat: repeat,
            sourceName: sourceName,
            startTrackIndex: resolvedStartIndex,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return started ? resolvedStartTrack : null;
    }

    private void PrepareTrackForPlayback(Track track)
    {
        List<Track> changedPlaylist;
        lock (_lock)
        {
            bool selectedFinalTrack = _finalTrackOfQueue != null &&
                string.Equals(track.FilePath, _finalTrackOfQueue.FilePath, StringComparison.OrdinalIgnoreCase);

            if (_currentlyPlayingTrack != null &&
                !string.Equals(_currentlyPlayingTrack.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                PushPreviousTrackHistoryLocked(_currentlyPlayingTrack, _isCurrentlyPlayingFromUserQueue);
            }

            bool wasInUserQueue = IsTrackInUserQueueLocked(track.FilePath);
            _currentlyPlayingTrack = track;
            _isCurrentlyPlayingFromUserQueue = wasInUserQueue;
            _userQueue.RemoveAll(t => string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
            RemoveFromPendingUserTracksLocked(track.FilePath);
            _albumQueue.RemoveAll(t => string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
            RemoveFromPendingAlbumTracksLocked(track.FilePath);
            ReplenishUserQueueLocked();
            ReplenishAlbumQueueLocked();
            changedPlaylist = BuildPlaylistSnapshotLocked();
            if (!selectedFinalTrack)
            {
                UpdateFinalTrackMarkerLocked();
            }
            else
            {
                _isCurrentlyPlayingFinalTrack = true;
            }
        }

        PlaylistChanged?.Invoke(changedPlaylist);
    }

    private Track? CheckAndPreparePlaybackEnded(bool forceEnded = false)
    {
        if (_currentTrackReportedAsEnded) return null;
        if (_lastPlayingTrack == null) return null;

        TimeSpan actualPlayed = GetCurrentActualPlayedDurationLocked();
        TimeSpan trackDuration = ResolveTrackDurationLocked(_lastPlayingTrack);

        if (!MeetsPlaybackCompletionCriteria(trackDuration, actualPlayed, forceEnded, _hasSeekedCurrentTrack))
        {
            return null;
        }

        _currentTrackReportedAsEnded = true;
        return _lastPlayingTrack;
    }

    private TimeSpan ResolveTrackDurationLocked(Track track)
    {
        if (track.Duration > TimeSpan.Zero)
        {
            return track.Duration;
        }

        TimeSpan totalTime = TotalTime;
        return totalTime > TimeSpan.Zero ? totalTime : TimeSpan.Zero;
    }

    /// <summary>
    /// 楽曲長・実再生時間・自然完奏フラグ・シーク有無からリスニング統計の再生完了基準を満たすかを判定します
    /// </summary>
    /// <param name="trackDuration">楽曲の総再生時間</param>
    /// <param name="actualPlayedDuration">一時停止・シークジャンプを除外した実再生時間</param>
    /// <param name="isNaturalCompletion">楽曲末尾までの自然完奏による終了かどうか</param>
    /// <param name="hasSeeked">当該楽曲の再生中にシーク操作が行われたかどうか</param>
    /// <returns>再生完了基準を満たす場合は <see langword="true"/>、それ以外は <see langword="false"/></returns>
    internal static bool MeetsPlaybackCompletionCriteria(
        TimeSpan trackDuration,
        TimeSpan actualPlayedDuration,
        bool isNaturalCompletion,
        bool hasSeeked)
    {
        if (trackDuration >= MinPlaybackDurationForStats)
        {
            if (actualPlayedDuration >= MinPlaybackDurationForStats)
            {
                return true;
            }

            return isNaturalCompletion && !hasSeeked;
        }

        if (trackDuration > TimeSpan.Zero)
        {
            if (!isNaturalCompletion)
            {
                return false;
            }

            return !hasSeeked || actualPlayedDuration >= trackDuration;
        }

        return actualPlayedDuration >= MinPlaybackDurationForStats
            || (isNaturalCompletion && !hasSeeked);
    }

    private void ResetPlaybackDurationTrackingLocked()
    {
        _accumulatedPlaybackDuration = TimeSpan.Zero;
        _playbackSegmentStartTimestamp = null;
        _hasSeekedCurrentTrack = false;
    }

    private void StartPlaybackDurationSegmentLocked()
    {
        if (!_playbackSegmentStartTimestamp.HasValue)
        {
            _playbackSegmentStartTimestamp = _timeProvider.GetTimestamp();
        }
    }

    private void PausePlaybackDurationSegmentLocked()
    {
        if (_playbackSegmentStartTimestamp.HasValue)
        {
            TimeSpan elapsed = _timeProvider.GetElapsedTime(_playbackSegmentStartTimestamp.Value);
            if (elapsed > TimeSpan.Zero)
            {
                _accumulatedPlaybackDuration += elapsed;
            }

            _playbackSegmentStartTimestamp = null;
        }
    }

    private TimeSpan GetCurrentActualPlayedDurationLocked()
    {
        TimeSpan total = _accumulatedPlaybackDuration;
        if (_playbackSegmentStartTimestamp.HasValue)
        {
            TimeSpan elapsed = _timeProvider.GetElapsedTime(_playbackSegmentStartTimestamp.Value);
            if (elapsed > TimeSpan.Zero)
            {
                total += elapsed;
            }
        }

        return total;
    }

    private void RemoveTrackFromQueueInternal(Track track)
    {
        _userQueue.RemoveAll(t => string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
        RemoveFromPendingUserTracksLocked(track.FilePath);
        _albumQueue.RemoveAll(t => string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
        RemoveFromPendingAlbumTracksLocked(track.FilePath);
        _originalAlbumTracks.RemoveAll(t => string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
        ReplenishUserQueueLocked();
        ReplenishAlbumQueueLocked();
        BuildPlaylistSnapshotLocked();
        UpdateFinalTrackMarkerLocked();
    }

    private void PlayCurrent()
    {
        Track? trackToPlay = null;
        bool? nextFromUserQueue = null;
        List<Track>? changedPlaylist = null;
        lock (_lock)
        {
            if (_currentlyPlayingTrack != null)
            {
                trackToPlay = _currentlyPlayingTrack;
            }
            else if (_userQueue.Count > 0)
            {
                trackToPlay = _userQueue[0];
                _userQueue.RemoveAt(0);
                ReplenishUserQueueLocked();
                nextFromUserQueue = true;
            }
            else if (_albumQueue.Count > 0)
            {
                trackToPlay = _albumQueue[0];
                _albumQueue.RemoveAt(0);
                ReplenishAlbumQueueLocked(trackToPlay);
                nextFromUserQueue = false;
            }

            changedPlaylist = BuildPlaylistSnapshotLocked();
            UpdateFinalTrackMarkerLocked(trackToPlay);
        }

        if (trackToPlay != null)
        {
            PlaylistChanged?.Invoke(changedPlaylist);
            PlayTrackInternal(trackToPlay, recordPreviousHistory: true, isFromUserQueue: nextFromUserQueue);
        }
    }

    private async void PlayTrackInternal(
        Track trackToPlay,
        bool recordPreviousHistory = true,
        bool? isFromUserQueue = null)
    {
        await PlayTrackCoreAsync(trackToPlay, CancellationToken.None, recordPreviousHistory, isFromUserQueue).ConfigureAwait(false);
    }

    private async Task<bool> PlayTrackCoreAsync(
        Track trackToPlay,
        CancellationToken cancellationToken,
        bool recordPreviousHistory = true,
        bool? isFromUserQueue = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Guid thisPlaybackId = Guid.NewGuid();
        Track? endedTrack = null;
        bool notifyLoadingStarted;
        lock (_lock)
        {
            _pendingPlaybackRequestId = thisPlaybackId;
            _currentPlaybackId = thisPlaybackId;
            notifyLoadingStarted = BeginPlaybackLoadingLocked(thisPlaybackId);
            _isOutputDeviceReinitializing = false;
            _reinitializingTrack = null;
            if (_currentlyPlayingTrack != null && !string.Equals(_currentlyPlayingTrack.FilePath, trackToPlay.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                endedTrack = CheckAndPreparePlaybackEnded(forceEnded: false);
                _playedTrackPaths.Add(_currentlyPlayingTrack.FilePath);
                if (recordPreviousHistory)
                {
                    PushPreviousTrackHistoryLocked(_currentlyPlayingTrack, _isCurrentlyPlayingFromUserQueue);
                }
            }
            _currentlyPlayingTrack = trackToPlay;
            if (isFromUserQueue.HasValue)
            {
                _isCurrentlyPlayingFromUserQueue = isFromUserQueue.Value;
            }
            _lastPlayingTrack = trackToPlay;
            _currentTrackReportedAsEnded = false;
            ResetPlaybackDurationTrackingLocked();
        }

        bool started;
        try
        {
            if (notifyLoadingStarted)
            {
                NotifyPlaybackLoadingChanged(true);
            }

            if (endedTrack != null)
            {
                TrackPlaybackEnded?.Invoke(endedTrack);
            }

            TrackChanged?.Invoke(trackToPlay);

            int targetSampleRate;
            int targetBufferSizeMs;
            lock (_lock)
            {
                targetSampleRate = _sampleRate;
                targetBufferSizeMs = _bufferSizeMs;
            }

            started = await Task.Run(() =>
        {
            PreparedPlaybackPipeline? prepared = null;
            IWavePlayer? preparedOutputDevice = null;
            try
            {
                prepared = TryPreparePlaybackPipeline(
                    trackToPlay.FilePath,
                    thisPlaybackId,
                    targetSampleRate,
                    () => IsCurrentPlaybackInvalidatedOrCancelled(thisPlaybackId, cancellationToken),
                    cancellationToken);
                if (prepared == null)
                {
                    return false;
                }

                if (IsCurrentPlaybackInvalidatedOrCancelled(thisPlaybackId, cancellationToken))
                {
                    return false;
                }

                // WASAPI 排他占有の自己競合（AUDCLNT_E_DEVICE_IN_USE: 0x8889000A）を防止するため、
                // 旧出力デバイスの先行解放・新規初期化・確定（または失敗時破棄）までを遷移ロックで直列化する
                lock (_outputTransitionLock)
                {
                    try
                    {
                        lock (_lock)
                        {
                            if (_currentPlaybackId != thisPlaybackId || cancellationToken.IsCancellationRequested)
                            {
                                return false;
                            }

                            // 依然として最新要求であることを確認したうえで旧出力デバイスを先行停止・破棄する
                            if (_outputDevice != null || _readAheadBuffer != null || _audioFile != null || _dopProvider != null)
                            {
                                StopInternal();
                                _hasUnnotifiedOutputRelease = true;
                            }
                        }

                        if (IsCurrentPlaybackInvalidatedOrCancelled(thisPlaybackId, cancellationToken))
                        {
                            return false;
                        }

                        // デバイス初期化および DoP→PCM フォールバック再構築（ファイル I/O・Prime 含む）は _lock 外で実行する
                        AudioOutputCreationResult outputResult = InitializeOutputForPreparedPipeline(
                            prepared,
                            targetBufferSizeMs,
                            trackToPlay.FilePath,
                            thisPlaybackId,
                            targetSampleRate,
                            () => IsCurrentPlaybackInvalidatedOrCancelled(thisPlaybackId, cancellationToken),
                            cancellationToken,
                            out PreparedPlaybackPipeline activePrepared);
                        prepared = activePrepared;
                        preparedOutputDevice = outputResult.OutputDevice;
                        preparedOutputDevice.PlaybackStopped += OnPlaybackStopped;

                        lock (_lock)
                        {
                            if (_currentPlaybackId != thisPlaybackId || cancellationToken.IsCancellationRequested)
                            {
                                return false;
                            }

                            if (activePrepared.VolumeProvider != null)
                            {
                                activePrepared.VolumeProvider.Volume = GetEffectiveLinearGainLocked();
                            }

                            StopInternal();
                            CommitPreparedPipelineLocked(activePrepared, preparedOutputDevice, outputResult);
                            prepared = null;
                            preparedOutputDevice = null;

                            try
                            {
                                _outputDevice!.Play();
                            }
                            catch
                            {
                                StopInternal();
                                throw;
                            }

                            if (_currentPlaybackId != thisPlaybackId || _outputDevice.PlaybackState != NAudio.Wave.PlaybackState.Playing)
                            {
                                StopInternal();
                                return false;
                            }

                            _hasUnnotifiedOutputRelease = false;
                            _isOutputDeviceReinitializing = false;
                            _reinitializingTrack = null;
                            StartPlaybackDurationSegmentLocked();
                            return true;
                        }
                    }
                    finally
                    {
                        // 追い越し・キャンセル・初期化失敗時に確保済みデバイスを遷移ロック解放前に確実に破棄する
                        DisposePreparedResources(preparedOutputDevice, prepared?.ReadAheadBuffer, prepared?.AudioFile, prepared?.DoPProvider);
                        preparedOutputDevice = null;
                        prepared = null;
                    }
                }
            }
            catch
            {
                lock (_lock)
                {
                    if (_currentPlaybackId == thisPlaybackId)
                    {
                        StopInternal();
                    }
                }

                return false;
            }
            finally
            {
                DisposePreparedResources(preparedOutputDevice, prepared?.ReadAheadBuffer, prepared?.AudioFile, prepared?.DoPProvider);
            }
            }).ConfigureAwait(false);
        }
        finally
        {
            EndPlaybackLoadingAndNotify(thisPlaybackId);
        }

        bool isCurrentPlayback;
        bool isCurrentAndPlaying;
        lock (_lock)
        {
            isCurrentPlayback = _currentPlaybackId == thisPlaybackId;
            isCurrentAndPlaying = started
                && isCurrentPlayback
                && _outputDevice?.PlaybackState == NAudio.Wave.PlaybackState.Playing;
        }

        if (isCurrentAndPlaying)
        {
            PlaybackStateChanged?.Invoke(true);
            return true;
        }

        if (isCurrentPlayback)
        {
            lock (_lock)
            {
                if (_currentPlaybackId == thisPlaybackId && _outputDevice == null)
                {
                    _hasUnnotifiedOutputRelease = false;
                }
            }

            PlaybackStateChanged?.Invoke(false);
        }

        if (!started && cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        return false;
    }

    private async Task<bool> PlayTrackTransactionalAsync(
        Track trackToPlay,
        IReadOnlyList<Track>? playlistTracks,
        bool? shuffle,
        bool? repeat,
        string? sourceName,
        int? startTrackIndex,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Guid thisPlaybackId = Guid.NewGuid();
        int targetSampleRate;
        int targetBufferSizeMs;
        bool notifyLoadingStarted;
        lock (_lock)
        {
            // 準備中の最新要求 ID のみを更新し、実際に再生中の _currentPlaybackId は切り替え確定まで維持する
            _pendingPlaybackRequestId = thisPlaybackId;
            notifyLoadingStarted = BeginPlaybackLoadingLocked(thisPlaybackId);
            targetSampleRate = _sampleRate;
            targetBufferSizeMs = _bufferSizeMs;
        }

        Track? endedTrack = null;
        List<Track>? changedPlaylist = null;
        bool? changedShuffle = null;
        bool? changedRepeat = null;

        bool committed;
        try
        {
            if (notifyLoadingStarted)
            {
                NotifyPlaybackLoadingChanged(true);
            }

            committed = await Task.Run(() =>
        {
            PreparedPlaybackPipeline? prepared = null;
            IWavePlayer? preparedOutputDevice = null;
            bool ownershipTransferred = false;
            try
            {
                prepared = TryPreparePlaybackPipeline(
                    trackToPlay.FilePath,
                    thisPlaybackId,
                    targetSampleRate,
                    () => IsPlaybackSupersededOrCancelled(thisPlaybackId, cancellationToken),
                    cancellationToken);
                if (prepared == null)
                {
                    return false;
                }

                IReadOnlyDictionary<TrackId, int>? playCounts = null;
                if (playlistTracks != null && (shuffle ?? _isShuffleEnabled))
                {
                    EnsureShuffleSettingsLoaded();
                    playCounts = TryLoadPlayCountSnapshot();
                }

                if (IsPlaybackSupersededOrCancelled(thisPlaybackId, cancellationToken))
                {
                    return false;
                }

                // WASAPI 排他占有の自己競合（AUDCLNT_E_DEVICE_IN_USE: 0x8889000A）を防止するため、
                // 旧出力デバイスの先行解放・新規初期化・確定（または失敗時破棄）までを遷移ロックで直列化する
                lock (_outputTransitionLock)
                {
                    try
                    {
                        lock (_lock)
                        {
                            if (_pendingPlaybackRequestId != thisPlaybackId || cancellationToken.IsCancellationRequested)
                            {
                                return false;
                            }

                            if (_outputDevice != null || _readAheadBuffer != null || _audioFile != null || _dopProvider != null)
                            {
                                // 旧出力を先行解放する時点で旧再生の EOF 遅延通知を無効化し、排他占有を確実に解放する
                                _currentPlaybackId = Guid.Empty;
                                StopInternal();
                                _hasUnnotifiedOutputRelease = true;
                            }
                        }

                        if (IsPlaybackSupersededOrCancelled(thisPlaybackId, cancellationToken))
                        {
                            return false;
                        }

                        // デバイス初期化および DoP→PCM フォールバック再構築（ファイル I/O・Prime 含む）は _lock 外で実行する
                        AudioOutputCreationResult outputResult = InitializeOutputForPreparedPipeline(
                            prepared,
                            targetBufferSizeMs,
                            trackToPlay.FilePath,
                            thisPlaybackId,
                            targetSampleRate,
                            () => IsPlaybackSupersededOrCancelled(thisPlaybackId, cancellationToken),
                            cancellationToken,
                            out PreparedPlaybackPipeline activePrepared);
                        prepared = activePrepared;
                        preparedOutputDevice = outputResult.OutputDevice;
                        preparedOutputDevice.PlaybackStopped += OnPlaybackStopped;

                        lock (_lock)
                        {
                            if (_pendingPlaybackRequestId != thisPlaybackId || cancellationToken.IsCancellationRequested)
                            {
                                return false;
                            }

                            // 準備中に変更された最新の音量を切り替え確定ロック内で反映する
                            if (activePrepared.VolumeProvider != null)
                            {
                                activePrepared.VolumeProvider.Volume = GetEffectiveLinearGainLocked();
                            }

                            // 念のため既存出力の非残留を保証してから新規デバイスを確定する（CN-PLY-INV-001）
                            StopInternal();
                            CommitPreparedPipelineLocked(activePrepared, preparedOutputDevice, outputResult);
                            prepared = null;
                            preparedOutputDevice = null;
                            ownershipTransferred = true;

                            try
                            {
                                _outputDevice!.Play();
                            }
                            catch
                            {
                                StopInternal();
                                throw;
                            }

                            if (_pendingPlaybackRequestId != thisPlaybackId || _outputDevice.PlaybackState != NAudio.Wave.PlaybackState.Playing)
                            {
                                StopInternal();
                                return false;
                            }

                            _currentPlaybackId = thisPlaybackId;
                            _hasUnnotifiedOutputRelease = false;

                            if (playlistTracks != null)
                            {
                                if (shuffle.HasValue && _isShuffleEnabled != shuffle.Value)
                                {
                                    _isShuffleEnabled = shuffle.Value;
                                    changedShuffle = shuffle.Value;
                                }

                                bool? desiredRepeat = IsProbabilisticShuffleActiveLocked ? true : repeat;
                                if (desiredRepeat.HasValue && _isRepeatEnabled != desiredRepeat.Value)
                                {
                                    _isRepeatEnabled = desiredRepeat.Value;
                                    changedRepeat = desiredRepeat.Value;
                                }

                                endedTrack = CheckAndPreparePlaybackEnded(forceEnded: false);
                                _playedTrackPaths.Clear();
                                _previousTrackHistory.Clear();
                                _recentShuffledTracks.Clear();
                                _userQueue.Clear();
                                ClearPendingUserTracksLocked();
                                _originalAlbumTracks = new List<Track>(playlistTracks);
                                _currentlyPlayingTrack = trackToPlay;
                                _isCurrentlyPlayingFromUserQueue = false;
                                _lastPlayingTrack = trackToPlay;
                                _currentTrackReportedAsEnded = false;
                                ResetPlaybackDurationTrackingLocked();
                                StartPlaybackDurationSegmentLocked();
                                RecordRecentShuffleTrackLocked(trackToPlay);

                                int startIdx = startTrackIndex.HasValue && startTrackIndex.Value >= 0 && startTrackIndex.Value < _originalAlbumTracks.Count
                                    ? startTrackIndex.Value
                                    : _originalAlbumTracks.FindIndex(t => ReferenceEquals(t, trackToPlay));
                                if (startIdx < 0)
                                {
                                    startIdx = _originalAlbumTracks.FindIndex(t => string.Equals(t.FilePath, trackToPlay.FilePath, StringComparison.OrdinalIgnoreCase));
                                }

                                if (_isShuffleEnabled)
                                {
                                    List<Track> remaining = startIdx >= 0
                                        ? _originalAlbumTracks.Where((_, idx) => idx != startIdx).ToList()
                                        : _originalAlbumTracks.Where(t => !string.Equals(t.FilePath, trackToPlay.FilePath, StringComparison.OrdinalIgnoreCase)).ToList();
                                    ApplyShuffledAlbumQueueLocked(remaining, trackToPlay, playCounts);
                                }
                                else
                                {
                                    _isProbabilisticAlbumQueue = false;
                                    List<Track> upcoming = startIdx >= 0
                                        ? _originalAlbumTracks.Skip(startIdx + 1).ToList()
                                        : _originalAlbumTracks.Where(t => !string.Equals(t.FilePath, trackToPlay.FilePath, StringComparison.OrdinalIgnoreCase)).ToList();
                                    SetAlbumQueueFromSequenceLocked(upcoming);
                                }

                                _playlist = new List<Track>(_albumQueue);
                                UpdateFinalTrackMarkerLocked();
                                changedPlaylist = _playlist;
                            }
                            else
                            {
                                if (_currentlyPlayingTrack != null && !string.Equals(_currentlyPlayingTrack.FilePath, trackToPlay.FilePath, StringComparison.OrdinalIgnoreCase))
                                {
                                    endedTrack = CheckAndPreparePlaybackEnded(forceEnded: false);
                                    _playedTrackPaths.Add(_currentlyPlayingTrack.FilePath);
                                    PushPreviousTrackHistoryLocked(_currentlyPlayingTrack, _isCurrentlyPlayingFromUserQueue);
                                }

                                bool selectedFinalTrack = _finalTrackOfQueue != null &&
                                    string.Equals(trackToPlay.FilePath, _finalTrackOfQueue.FilePath, StringComparison.OrdinalIgnoreCase);
                                bool wasInUserQueue = IsTrackInUserQueueLocked(trackToPlay.FilePath);

                                _currentlyPlayingTrack = trackToPlay;
                                _isCurrentlyPlayingFromUserQueue = wasInUserQueue;
                                _lastPlayingTrack = trackToPlay;
                                _currentTrackReportedAsEnded = false;
                                ResetPlaybackDurationTrackingLocked();
                                StartPlaybackDurationSegmentLocked();
                                _userQueue.RemoveAll(t => string.Equals(t.FilePath, trackToPlay.FilePath, StringComparison.OrdinalIgnoreCase));
                                RemoveFromPendingUserTracksLocked(trackToPlay.FilePath);
                                _albumQueue.RemoveAll(t => string.Equals(t.FilePath, trackToPlay.FilePath, StringComparison.OrdinalIgnoreCase));
                                RemoveFromPendingAlbumTracksLocked(trackToPlay.FilePath);
                                ReplenishUserQueueLocked();
                                ReplenishAlbumQueueLocked();
                                changedPlaylist = BuildPlaylistSnapshotLocked();
                                if (!selectedFinalTrack)
                                {
                                    UpdateFinalTrackMarkerLocked();
                                }
                                else
                                {
                                    _isCurrentlyPlayingFinalTrack = true;
                                }
                            }

                            return true;
                        }
                    }
                    finally
                    {
                        // 追い越し・キャンセル・初期化失敗時に確保済みデバイスを遷移ロック解放前に確実に破棄する
                        DisposePreparedResources(preparedOutputDevice, prepared?.ReadAheadBuffer, prepared?.AudioFile, prepared?.DoPProvider);
                        preparedOutputDevice = null;
                        prepared = null;
                    }
                }
            }
            catch
            {
                if (ownershipTransferred)
                {
                    lock (_lock)
                    {
                        if (_pendingPlaybackRequestId == thisPlaybackId)
                        {
                            StopInternal();
                        }
                    }
                }

                return false;
            }
            finally
            {
                DisposePreparedResources(preparedOutputDevice, prepared?.ReadAheadBuffer, prepared?.AudioFile, prepared?.DoPProvider);
            }
            }).ConfigureAwait(false);
        }
        finally
        {
            EndPlaybackLoadingAndNotify(thisPlaybackId);
        }

        if (committed)
        {
            _uiDispatcher.Invoke(() =>
            {
                bool isCurrentPlayback;
                bool currentShuffle;
                bool currentRepeat;
                lock (_lock)
                {
                    isCurrentPlayback = _currentPlaybackId == thisPlaybackId;
                    currentShuffle = _isShuffleEnabled;
                    currentRepeat = _isRepeatEnabled;
                }

                // 停止や後続再生が割り込んで曲通知を破棄する場合でも、設定変更後の最新シャッフル・リピート状態は UI へ同期する
                if (changedShuffle.HasValue)
                {
                    ShuffleChanged?.Invoke(currentShuffle);
                }

                if (changedRepeat.HasValue)
                {
                    RepeatChanged?.Invoke(currentRepeat);
                }

                if (!isCurrentPlayback)
                {
                    return;
                }

                if (sourceName != null)
                {
                    QueueSourceNameChanged?.Invoke(sourceName);
                }

                if (endedTrack != null)
                {
                    TrackPlaybackEnded?.Invoke(endedTrack);
                }

                if (changedPlaylist != null)
                {
                    PlaylistChanged?.Invoke(changedPlaylist);
                }

                TrackChanged?.Invoke(trackToPlay);
                PlaybackStateChanged?.Invoke(true);
            });
            return true;
        }

        bool shouldNotifyStopped;
        lock (_lock)
        {
            shouldNotifyStopped = _hasUnnotifiedOutputRelease
                && _pendingPlaybackRequestId == thisPlaybackId
                && _outputDevice == null;
        }

        if (shouldNotifyStopped)
        {
            _uiDispatcher.Invoke(() =>
            {
                bool stillStopped;
                lock (_lock)
                {
                    stillStopped = _hasUnnotifiedOutputRelease
                        && _pendingPlaybackRequestId == thisPlaybackId
                        && _outputDevice == null;
                    if (stillStopped)
                    {
                        _hasUnnotifiedOutputRelease = false;
                    }
                }

                if (stillStopped)
                {
                    PlaybackStateChanged?.Invoke(false);
                }
            });
        }

        if (cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        return false;
    }

    /// <summary>
    /// ソースサンプルレート自動追従設定に基づき、パイプラインで採用する実効サンプリングレートを解決します
    /// </summary>
    /// <param name="sourceSampleRate">音源本来のサンプリングレート（Hz）</param>
    /// <param name="configuredSampleRate">手動設定されたサンプリングレート（Hz）</param>
    /// <param name="followSourceSampleRate">自動追従を有効にする場合は true</param>
    /// <returns>パイプラインで採用するサンプリングレート（Hz）</returns>
    internal static int ResolveEffectiveSampleRate(int sourceSampleRate, int configuredSampleRate, bool followSourceSampleRate)
    {
        if (followSourceSampleRate && sourceSampleRate > 0)
        {
            return sourceSampleRate;
        }

        return configuredSampleRate > 0 ? configuredSampleRate : sourceSampleRate;
    }

    /// <summary>
    /// 指定されたファイルおよび出力設定において DoP (DSD over PCM) 出力を試行すべきかを判定します
    /// </summary>
    /// <param name="filePath">音声ファイルパス</param>
    /// <param name="outputMode">出力モード</param>
    /// <param name="dsdOutputMode">DSD 出力方式</param>
    /// <returns>DoP 出力を試行すべき場合は true</returns>
    internal static bool ShouldAttemptDoP(string filePath, AudioOutputMode outputMode, DsdOutputMode dsdOutputMode)
    {
        return outputMode == AudioOutputMode.WasapiExclusive
            && dsdOutputMode == DsdOutputMode.DoP
            && DsdFormatParser.IsDsdExtension(filePath);
    }

    private sealed record PreparedPlaybackPipeline(
        AudioSampleStream? AudioFile,
        BufferedAsyncSampleProvider? ReadAheadBuffer,
        WdlResamplingSampleProvider? Resampler,
        EqualizerDsp? Equalizer,
        SampleAggregator? SampleAggregator,
        VolumeSampleProvider? VolumeProvider,
        PositionTrackingSampleProvider? PositionTracker,
        EndOfStreamProvider? EndDetector,
        long TotalTimeTicks,
        AudioOutputMode EffectiveOutputMode,
        DsdDoPWaveProvider? DoPProvider = null,
        bool IsDoP = false,
        string? FallbackNote = null,
        string SourceFilePath = "",
        int SourceSampleRate = 0,
        int SourceBitDepth = 0,
        int SourceChannels = 0,
        int DspSampleRate = 0,
        bool IsPeakNormalizationActive = false,
        string? EffectiveOutputDeviceId = null);

    private PreparedPlaybackPipeline? TryPreparePlaybackPipeline(
        string filePath,
        Guid playbackId,
        int targetSampleRate,
        Func<bool> isCancelledOrSuperseded,
        CancellationToken cancellationToken,
        bool allowDoP = true)
    {
        if (isCancelledOrSuperseded())
        {
            return null;
        }

        AppSettings settings = LoadAppSettings();
        if (isCancelledOrSuperseded())
        {
            return null;
        }

        AudioOutputMode effectiveOutputMode;
        bool followSourceSampleRate;
        DsdOutputMode effectiveDsdOutputMode;
        string? effectiveOutputDeviceId;
        lock (_lock)
        {
            effectiveOutputMode = _hasExplicitOutputSettings ? _outputMode : settings.Playback.AudioOutputMode;
            followSourceSampleRate = _hasExplicitOutputSettings ? _followSourceSampleRate : settings.Playback.FollowSourceSampleRate;
            effectiveDsdOutputMode = _hasExplicitOutputSettings ? _dsdOutputMode : settings.Playback.DsdOutputMode;
            effectiveOutputDeviceId = _hasExplicitOutputDevice ? _outputDeviceId : settings.Playback.OutputDeviceId;
            if (!_hasExplicitShuffleSettings && settings.Playback.ShuffleSettings != null)
            {
                _shuffleSettings = settings.Playback.ShuffleSettings;
                _hasLoadedShuffleSettings = true;
            }
        }

        bool fellBackFromDoP = !allowDoP;

        // DoP (DSD over PCM) ネイティブ出力試行（WASAPI 排他モード時のみ）
        if (allowDoP && ShouldAttemptDoP(filePath, effectiveOutputMode, effectiveDsdOutputMode))
        {
            DsdDoPWaveProvider? dopProvider = null;
            try
            {
                dopProvider = new DsdDoPWaveProvider(filePath);
                dopProvider.EndOfStream += () =>
                {
                    _uiDispatcher.BeginInvoke(() => OnTrackEndedCore(playbackId));
                };

                long dopTotalTicks = dopProvider.TotalTime.Ticks;
                var dopResult = new PreparedPlaybackPipeline(
                    AudioFile: null,
                    ReadAheadBuffer: null,
                    Resampler: null,
                    Equalizer: null,
                    SampleAggregator: null,
                    VolumeProvider: null,
                    PositionTracker: null,
                    EndDetector: null,
                    TotalTimeTicks: dopTotalTicks,
                    EffectiveOutputMode: AudioOutputMode.WasapiExclusive,
                    DoPProvider: dopProvider,
                    IsDoP: true,
                    SourceFilePath: filePath,
                    SourceSampleRate: dopProvider.WaveFormat.SampleRate,
                    SourceBitDepth: 1,
                    SourceChannels: dopProvider.WaveFormat.Channels,
                    DspSampleRate: dopProvider.WaveFormat.SampleRate,
                    IsPeakNormalizationActive: false,
                    EffectiveOutputDeviceId: effectiveOutputDeviceId);
                dopProvider = null;
                return dopResult;
            }
            catch (Exception ex)
            {
                fellBackFromDoP = true;
                Logger.Warn(ex, "DoP パイプライン準備に失敗したためリアルタイム PCM 変換へフォールバックします: {0}", filePath);
            }
            finally
            {
                dopProvider?.Dispose();
            }
        }

        AudioSampleStream? preparedAudioFile = null;
        BufferedAsyncSampleProvider? preparedReadAheadBuffer = null;
        try
        {
            preparedAudioFile = AudioStreamReaderFactory.Create(filePath);
            var audioFileForSeek = preparedAudioFile;
            preparedReadAheadBuffer = new BufferedAsyncSampleProvider(
                preparedAudioFile,
                targetTime => audioFileForSeek.CurrentTime = targetTime);
            ISampleProvider sourceProvider = preparedReadAheadBuffer;

            if (isCancelledOrSuperseded())
            {
                return null;
            }

            if (settings.Playback.EnableNormalize)
            {
                float normalizeGain = CalculateNormalizeGain(filePath, isCancelledOrSuperseded, out bool cancelled);
                if (cancelled)
                {
                    return null;
                }

                sourceProvider = new VolumeSampleProvider(sourceProvider) { Volume = normalizeGain };
            }

            // 再生開始前に最小限の初期 PCM をロック外で事前充填する（追い越し・キャンセル時は即時中断）
            preparedReadAheadBuffer.Prime(isCancelledOrSuperseded, cancellationToken);

            if (isCancelledOrSuperseded())
            {
                return null;
            }

            int effectiveSampleRate = ResolveEffectiveSampleRate(
                preparedAudioFile.WaveFormat.SampleRate,
                targetSampleRate,
                followSourceSampleRate);

            WdlResamplingSampleProvider? preparedResampler = null;
            if (preparedAudioFile.WaveFormat.SampleRate != effectiveSampleRate)
            {
                preparedResampler = new WdlResamplingSampleProvider(sourceProvider, effectiveSampleRate);
                sourceProvider = preparedResampler;
            }

            var preparedEqualizer = new EqualizerDsp(sourceProvider, Frequencies);
            float initialLinearGain;
            lock (_lock)
            {
                preparedEqualizer.SetAllGains(_equalizerBandGains);
                preparedEqualizer.IsEnabled = _equalizerEnabled;
                preparedEqualizer.SetPreampGain(_equalizerPreampDb);
                preparedEqualizer.IsLimiterEnabled = _equalizerLimiterEnabled;
                initialLinearGain = GetEffectiveLinearGainLocked();
            }
            var aggregator = new SampleAggregator(preparedEqualizer);
            var preparedVolumeProvider = new VolumeSampleProvider(aggregator)
            {
                Volume = initialLinearGain
            };
            long totalTicks = preparedAudioFile.TotalTime.Ticks;
            var preparedPositionTracker = new PositionTrackingSampleProvider(preparedVolumeProvider, totalTicks);

            var endDetector = new EndOfStreamProvider(preparedPositionTracker);
            endDetector.EndOfStream += () =>
            {
                _uiDispatcher.BeginInvoke(() => OnTrackEndedCore(playbackId));
            };

            var result = new PreparedPlaybackPipeline(
                preparedAudioFile,
                preparedReadAheadBuffer,
                preparedResampler,
                preparedEqualizer,
                aggregator,
                preparedVolumeProvider,
                preparedPositionTracker,
                endDetector,
                totalTicks,
                effectiveOutputMode,
                DoPProvider: null,
                IsDoP: false,
                FallbackNote: fellBackFromDoP ? "DoP 非対応のため PCM 変換へフォールバックしました" : null,
                SourceFilePath: filePath,
                SourceSampleRate: preparedAudioFile.WaveFormat.SampleRate,
                SourceBitDepth: preparedAudioFile.WaveFormat.BitsPerSample,
                SourceChannels: preparedAudioFile.WaveFormat.Channels,
                DspSampleRate: effectiveSampleRate,
                IsPeakNormalizationActive: settings.Playback.EnableNormalize,
                EffectiveOutputDeviceId: effectiveOutputDeviceId);
            preparedAudioFile = null;
            preparedReadAheadBuffer = null;
            return result;
        }
        finally
        {
            preparedReadAheadBuffer?.Dispose();
            preparedAudioFile?.Dispose();
        }
    }

    private AudioOutputCreationResult InitializeOutputForPreparedPipeline(
        PreparedPlaybackPipeline initialPrepared,
        int targetBufferSizeMs,
        string filePath,
        Guid playbackId,
        int targetSampleRate,
        Func<bool> isCancelledOrSuperseded,
        CancellationToken cancellationToken,
        out PreparedPlaybackPipeline activePrepared)
    {
        activePrepared = initialPrepared;
        string? targetDeviceId = initialPrepared.EffectiveOutputDeviceId;
        if (initialPrepared.IsDoP && initialPrepared.DoPProvider != null)
        {
            AudioOutputCreationResult? dopOutput = null;
            try
            {
                dopOutput = string.IsNullOrWhiteSpace(targetDeviceId)
                    ? _outputFactory.CreateAndInitWaveProviderOutputDevice(
                        initialPrepared.DoPProvider,
                        targetBufferSizeMs,
                        AudioOutputMode.WasapiExclusive,
                        allowFallback: false)
                    : _outputFactory.CreateAndInitWaveProviderOutputDevice(
                        initialPrepared.DoPProvider,
                        targetBufferSizeMs,
                        AudioOutputMode.WasapiExclusive,
                        allowFallback: false,
                        outputDeviceId: targetDeviceId);

                if (dopOutput.Backend == AudioOutputBackend.WasapiExclusiveEventSync)
                {
                    Logger.Info(
                        "DoP ネイティブ出力を WASAPI 排他モードで初期化しました（コンテナ: {0}, {1}Hz/{2}ch）。",
                        initialPrepared.DoPProvider.ContainerFormat,
                        initialPrepared.DoPProvider.WaveFormat.SampleRate,
                        initialPrepared.DoPProvider.WaveFormat.Channels);
                    return dopOutput;
                }

                // 排他モード以外が返却された場合は DoP 破壊防止のため破棄して PCM 変換へフォールバック
                Logger.Warn("DoP 出力には WASAPI 排他モードが必要なため、リアルタイム PCM 変換へフォールバックします。");
                dopOutput.OutputDevice.Dispose();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "DoP 出力デバイスの初期化に失敗したため、リアルタイム PCM 変換へフォールバックします。");
                dopOutput?.OutputDevice.Dispose();
            }

            // DoP リソースを破棄し PCM 変換パイプラインへ切替（失敗時のリソースリークを防止）
            initialPrepared.DoPProvider.Dispose();
            var fallbackPipeline = TryPreparePlaybackPipeline(
                filePath,
                playbackId,
                targetSampleRate,
                isCancelledOrSuperseded,
                cancellationToken,
                allowDoP: false) ?? throw new InvalidOperationException("DoP フォールバック先の PCM パイプライン準備に失敗しました。");

            try
            {
                string? fallbackDeviceId = fallbackPipeline.EffectiveOutputDeviceId;
                AudioOutputCreationResult fallbackOutput = string.IsNullOrWhiteSpace(fallbackDeviceId)
                    ? _outputFactory.CreateAndInitOutputDevice(
                        fallbackPipeline.EndDetector!,
                        targetBufferSizeMs,
                        fallbackPipeline.EffectiveOutputMode)
                    : _outputFactory.CreateAndInitOutputDevice(
                        fallbackPipeline.EndDetector!,
                        targetBufferSizeMs,
                        fallbackPipeline.EffectiveOutputMode,
                        fallbackDeviceId);
                activePrepared = fallbackPipeline;
                return fallbackOutput;
            }
            catch
            {
                DisposePreparedResources(null, fallbackPipeline.ReadAheadBuffer, fallbackPipeline.AudioFile, fallbackPipeline.DoPProvider);
                throw;
            }
        }

        return string.IsNullOrWhiteSpace(targetDeviceId)
            ? _outputFactory.CreateAndInitOutputDevice(
                initialPrepared.EndDetector!,
                targetBufferSizeMs,
                initialPrepared.EffectiveOutputMode)
            : _outputFactory.CreateAndInitOutputDevice(
                initialPrepared.EndDetector!,
                targetBufferSizeMs,
                initialPrepared.EffectiveOutputMode,
                targetDeviceId);
    }

    private void CommitPreparedPipelineLocked(
        PreparedPlaybackPipeline prepared,
        IWavePlayer outputDevice,
        AudioOutputCreationResult outputResult)
    {
        if (prepared.Equalizer != null)
        {
            prepared.Equalizer.SetAllGains(_equalizerBandGains);
            prepared.Equalizer.IsEnabled = _equalizerEnabled;
            prepared.Equalizer.SetPreampGain(_equalizerPreampDb);
            prepared.Equalizer.IsLimiterEnabled = _equalizerLimiterEnabled;
        }

        _audioFile = prepared.AudioFile;
        _dopProvider = prepared.DoPProvider;
        _readAheadBuffer = prepared.ReadAheadBuffer;
        _resampler = prepared.Resampler;
        Volatile.Write(ref _equalizer, prepared.Equalizer);
        Volatile.Write(ref _sampleAggregator, prepared.SampleAggregator);
        Volatile.Write(ref _positionTracker, prepared.PositionTracker);
        Interlocked.Exchange(ref _totalTimeTicks, prepared.TotalTimeTicks);
        _masterVolumeProvider = prepared.VolumeProvider;
        Volatile.Write(ref _outputDevice, outputDevice);
        _isDoPActive = prepared.IsDoP;

        string statusText = BuildOutputStatusText(prepared, outputResult);
        Volatile.Write(ref _activeOutputStatusText, statusText);

        bool isEqStageEnabled = !prepared.IsDoP && _equalizerEnabled;
        var signalPath = BuildSignalPathInfo(
            track: _currentlyPlayingTrack,
            sourceFilePath: prepared.SourceFilePath,
            sourceSampleRate: prepared.SourceSampleRate,
            sourceBitDepth: prepared.SourceBitDepth,
            sourceChannels: prepared.SourceChannels,
            isResampled: prepared.Resampler != null,
            dspSampleRate: prepared.DspSampleRate,
            isEqualizerActive: isEqStageEnabled && HasActiveEqualizerBandLocked(),
            equalizerPreampDb: isEqStageEnabled ? _equalizerPreampDb : 0.0f,
            isLimiterEnabled: isEqStageEnabled && _equalizerLimiterEnabled,
            isPeakNormalizationActive: prepared.IsPeakNormalizationActive,
            isDoP: prepared.IsDoP,
            outputBackend: outputResult.Backend,
            outputDeviceName: string.Empty, // デバイス名は後続の UI/モニター連携（#615 等）で補完予定
            outputLatencyMs: _bufferSizeMs);
        Volatile.Write(ref _baseSignalPathInfo, signalPath);

        if (!string.IsNullOrEmpty(statusText))
        {
            _uiDispatcher.BeginInvoke(() => OutputStatusChanged?.Invoke(statusText));
        }

        string? fallbackMessage = BuildOutputFallbackMessage(prepared, outputResult);
        if (!string.IsNullOrEmpty(fallbackMessage))
        {
            _uiDispatcher.BeginInvoke(() => OutputFallbackOccurred?.Invoke(fallbackMessage));
        }
    }

    /// <summary>
    /// 現在の再生パイプライン構成と出力結果から不変のシグナルパス情報スナップショットを構築します
    /// </summary>
    /// <param name="track">再生中トラック（未指定可）</param>
    /// <param name="sourceFilePath">音源ファイルパス</param>
    /// <param name="sourceSampleRate">音源サンプリングレート（Hz）</param>
    /// <param name="sourceBitDepth">音源ビット深度（bit）</param>
    /// <param name="sourceChannels">音源チャネル数</param>
    /// <param name="isResampled">リサンプリング有無</param>
    /// <param name="dspSampleRate">DSP サンプリングレート（Hz）</param>
    /// <param name="isEqualizerActive">イコライザー実効有効状態</param>
    /// <param name="equalizerPreampDb">プリアンプゲイン（dB）</param>
    /// <param name="isLimiterEnabled">ソフトリミッター有効状態</param>
    /// <param name="isPeakNormalizationActive">ピークノーマライズ有効状態</param>
    /// <param name="isDoP">DoP 出力有効状態</param>
    /// <param name="outputBackend">採用された出力バックエンド</param>
    /// <param name="outputDeviceName">出力デバイス名</param>
    /// <param name="outputLatencyMs">出力レイテンシ（ms）</param>
    /// <returns>構築されたシグナルパス情報</returns>
    internal static AudioSignalPathInfo BuildSignalPathInfo(
        Track? track,
        string sourceFilePath,
        int sourceSampleRate,
        int sourceBitDepth,
        int sourceChannels,
        bool isResampled,
        int dspSampleRate,
        bool isEqualizerActive,
        float equalizerPreampDb,
        bool isLimiterEnabled,
        bool isPeakNormalizationActive,
        bool isDoP,
        AudioOutputBackend outputBackend,
        string outputDeviceName,
        int outputLatencyMs)
    {
        int effectiveSourceSampleRate = track?.SampleRate > 0 ? track.SampleRate : sourceSampleRate;
        int effectiveBitDepth = track?.BitsPerSample > 0 ? track.BitsPerSample : sourceBitDepth;
        int effectiveBitrateKbps = track?.Bitrate > 0 ? track.Bitrate : 0;
        int effectiveDspSampleRate = dspSampleRate > 0 ? dspSampleRate : effectiveSourceSampleRate;

        string sourceFormatLabel = FormatSourceLabel(track, sourceFilePath, effectiveSourceSampleRate, effectiveBitDepth, isDoP);
        string outputModeLabel = isDoP
            ? "WASAPI DoP"
            : outputBackend switch
            {
                AudioOutputBackend.WasapiExclusiveEventSync => "WASAPI Exclusive",
                AudioOutputBackend.WaveOutEvent => "WaveOut",
                _ => "WASAPI Shared"
            };

        bool isWasapiExclusive = outputBackend == AudioOutputBackend.WasapiExclusiveEventSync;
        bool isBitExact = AudioSignalPathInfo.EvaluateBitExact(
            isDoP: isDoP,
            isWasapiExclusive: isWasapiExclusive,
            isResampled: isResampled,
            isEqualizerActive: isEqualizerActive,
            equalizerPreampDb: equalizerPreampDb,
            isLimiterEnabled: isLimiterEnabled,
            isPeakNormalizationActive: isPeakNormalizationActive);

        return new AudioSignalPathInfo(
            sourceFormatLabel: sourceFormatLabel,
            sourceSampleRate: effectiveSourceSampleRate,
            sourceBitDepth: effectiveBitDepth,
            sourceChannels: sourceChannels,
            bitrateKbps: effectiveBitrateKbps,
            isResampled: isResampled,
            dspSampleRate: effectiveDspSampleRate,
            isEqualizerActive: isEqualizerActive,
            equalizerPreampDb: equalizerPreampDb,
            isLimiterEnabled: isLimiterEnabled,
            isPeakNormalizationActive: isPeakNormalizationActive,
            outputModeLabel: outputModeLabel,
            outputDeviceName: outputDeviceName,
            outputSampleRate: effectiveDspSampleRate,
            outputLatencyMs: outputLatencyMs,
            isBitExact: isBitExact,
            limiterGainReductionDb: 0.0f,
            clipCount: 0L);
    }

    private static string FormatSourceLabel(
        Track? track,
        string sourceFilePath,
        int sampleRate,
        int bitDepth,
        bool isDoP)
    {
        string format = !string.IsNullOrWhiteSpace(track?.Format)
            ? track.Format.Trim().ToUpperInvariant()
            : System.IO.Path.GetExtension(sourceFilePath).TrimStart('.').ToUpperInvariant();

        if (isDoP || format.StartsWith("DSD", StringComparison.OrdinalIgnoreCase) || format is "DSF" or "DFF")
        {
            return format.StartsWith("DSD", StringComparison.OrdinalIgnoreCase) ? format : "DSD";
        }

        if (sampleRate <= 0)
        {
            return format;
        }

        string srText = (sampleRate % 1000 == 0)
            ? $"{sampleRate / 1000}k"
            : $"{sampleRate / 1000.0:0.#}k";

        string rateBit = bitDepth > 0 ? $"{srText}/{bitDepth}b" : srText;
        return string.IsNullOrEmpty(format) ? rateBit : $"{format} {rateBit}";
    }

    private bool HasActiveEqualizerBandLocked()
    {
        for (int i = 0; i < _equalizerBandGains.Length; i++)
        {
            if (MathF.Abs(_equalizerBandGains[i]) >= EqualizerDsp.GAIN_EPSILON)
            {
                return true;
            }
        }

        return false;
    }

    private void RefreshSignalPathDspStateLocked()
    {
        var current = Volatile.Read(ref _baseSignalPathInfo);
        if (string.IsNullOrEmpty(current.OutputModeLabel))
        {
            return;
        }

        bool isDoP = string.Equals(current.OutputModeLabel, "WASAPI DoP", StringComparison.Ordinal);
        bool isWasapiExclusive = isDoP || string.Equals(current.OutputModeLabel, "WASAPI Exclusive", StringComparison.Ordinal);
        bool isEqStageEnabled = !isDoP && _equalizerEnabled;
        bool isEqActive = isEqStageEnabled && HasActiveEqualizerBandLocked();
        float preampDb = isEqStageEnabled ? _equalizerPreampDb : 0.0f;
        bool limiterEnabled = isEqStageEnabled && _equalizerLimiterEnabled;

        bool isBitExact = AudioSignalPathInfo.EvaluateBitExact(
            isDoP: isDoP,
            isWasapiExclusive: isWasapiExclusive,
            isResampled: current.IsResampled,
            isEqualizerActive: isEqActive,
            equalizerPreampDb: preampDb,
            isLimiterEnabled: limiterEnabled,
            isPeakNormalizationActive: current.IsPeakNormalizationActive);

        Volatile.Write(
            ref _baseSignalPathInfo,
            current with
            {
                IsEqualizerActive = isEqActive,
                EqualizerPreampDb = preampDb,
                IsLimiterEnabled = limiterEnabled,
                IsBitExact = isBitExact
            });
    }

    private static string BuildOutputStatusText(PreparedPlaybackPipeline prepared, AudioOutputCreationResult outputResult)
    {
        if (prepared.IsDoP)
        {
            return "DoP 出力中（WASAPI 排他・EQ/ソフト音量バイパス）";
        }

        if (!string.IsNullOrEmpty(prepared.FallbackNote))
        {
            return prepared.FallbackNote;
        }

        if (outputResult.IsFallback && !string.IsNullOrEmpty(outputResult.FallbackReason))
        {
            return $"フォールバック出力中 ({outputResult.Backend}): {outputResult.FallbackReason}";
        }

        return FormatOutputBackendDisplayName(outputResult.Backend);
    }

    private static string? BuildOutputFallbackMessage(PreparedPlaybackPipeline prepared, AudioOutputCreationResult outputResult)
    {
        bool hasDoPFallback = !prepared.IsDoP && !string.IsNullOrEmpty(prepared.FallbackNote);
        bool hasOutputFallback = outputResult.IsFallback;
        if (!hasDoPFallback && !hasOutputFallback)
        {
            return null;
        }

        string? outputFallbackMessage = null;
        if (hasOutputFallback)
        {
            string backendName = FormatOutputBackendDisplayName(outputResult.Backend);
            outputFallbackMessage = !string.IsNullOrEmpty(outputResult.FallbackReason)
                ? $"フォールバック出力中 ({backendName}): {outputResult.FallbackReason}"
                : $"{backendName}へフォールバックしました";
        }

        if (hasDoPFallback && outputFallbackMessage != null)
        {
            return $"{prepared.FallbackNote}（{outputFallbackMessage}）";
        }

        return hasDoPFallback ? prepared.FallbackNote : outputFallbackMessage;
    }

    private static string FormatOutputBackendDisplayName(AudioOutputBackend backend)
    {
        return backend switch
        {
            AudioOutputBackend.WasapiExclusiveEventSync => "WASAPI 排他モード",
            AudioOutputBackend.WaveOutEvent => "WaveOut",
            _ => "WASAPI 共有モード"
        };
    }

    private AppSettings LoadAppSettings()
    {
        if (_settingsService != null)
        {
            return LoadSettingsSync(_settingsService);
        }

        using var fallbackRepo = new AudioEffector.Infrastructure.Repository.JsonSettingsRepository();
        using var fallbackSettings = new AudioEffector.Application.ApplicationServices.SettingsApplicationService(
            fallbackRepo,
            null,
            AudioEffector.Infrastructure.Repository.JsonFileLockHelper.Default);
        return LoadSettingsSync(fallbackSettings);
    }

    private static AppSettings LoadSettingsSync(AudioEffector.Application.ApplicationServices.ISettingsService settingsService)
    {
        if (System.Threading.SynchronizationContext.Current == null)
        {
            return settingsService.LoadSettingsAsync().GetAwaiter().GetResult();
        }

        return Task.Run(() => settingsService.LoadSettingsAsync()).GetAwaiter().GetResult();
    }

    private static float CalculateNormalizeGain(string filePath, Func<bool> isCancelled, out bool cancelled)
    {
        float maxPeak = 0;
        using (var tempReader = AudioStreamReaderFactory.Create(filePath))
        {
            float[] buffer = new float[tempReader.WaveFormat.SampleRate * tempReader.WaveFormat.Channels];
            int read;
            while ((read = tempReader.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (isCancelled())
                {
                    cancelled = true;
                    return 1.0f;
                }

                for (int i = 0; i < read; i++)
                {
                    var abs = Math.Abs(buffer[i]);
                    if (abs > maxPeak)
                    {
                        maxPeak = abs;
                    }
                }
            }
        }

        cancelled = false;
        return maxPeak > 0 ? 0.98f / maxPeak : 1.0f;
    }

    private void DisposePreparedResources(
        IWavePlayer? preparedOutputDevice,
        BufferedAsyncSampleProvider? preparedReadAheadBuffer,
        AudioSampleStream? preparedAudioFile,
        DsdDoPWaveProvider? preparedDoPProvider = null)
    {
        if (preparedOutputDevice != null)
        {
            preparedOutputDevice.PlaybackStopped -= OnPlaybackStopped;
            try
            {
                preparedOutputDevice.Stop();
            }
            catch { }

            try
            {
                preparedOutputDevice.Dispose();
            }
            catch { }
        }

        if (preparedReadAheadBuffer != null)
        {
            try
            {
                preparedReadAheadBuffer.Dispose();
            }
            catch { }
        }

        if (preparedAudioFile != null)
        {
            try
            {
                preparedAudioFile.Dispose();
            }
            catch { }
        }

        if (preparedDoPProvider != null)
        {
            try
            {
                preparedDoPProvider.Dispose();
            }
            catch { }
        }
    }

    private bool BeginPlaybackLoadingLocked(Guid playbackId)
    {
        _activeLoadingPlaybackId = playbackId;
        bool changed = !_isPlaybackLoading;
        Volatile.Write(ref _isPlaybackLoading, true);
        return changed;
    }

    private bool EndPlaybackLoadingLocked(Guid playbackId)
    {
        if (_activeLoadingPlaybackId != playbackId)
        {
            return false;
        }

        _activeLoadingPlaybackId = null;
        bool changed = _isPlaybackLoading;
        Volatile.Write(ref _isPlaybackLoading, false);
        return changed;
    }

    private bool ClearPlaybackLoadingLocked()
    {
        _activeLoadingPlaybackId = null;
        bool changed = _isPlaybackLoading;
        Volatile.Write(ref _isPlaybackLoading, false);
        return changed;
    }

    private void EndPlaybackLoadingAndNotify(Guid playbackId)
    {
        bool changed;
        lock (_lock)
        {
            changed = EndPlaybackLoadingLocked(playbackId);
        }

        if (changed)
        {
            NotifyPlaybackLoadingChanged(false);
        }
    }

    private void NotifyPlaybackLoadingChanged(bool isLoading)
    {
        PlaybackLoadingStateChanged?.Invoke(isLoading);
    }

    private bool IsCurrentPlaybackInvalidatedOrCancelled(Guid playbackId, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return true;
        }

        lock (_lock)
        {
            return _currentPlaybackId != playbackId;
        }
    }

    private bool IsPlaybackSupersededOrCancelled(Guid playbackId, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return true;
        }

        lock (_lock)
        {
            return _pendingPlaybackRequestId != playbackId;
        }
    }


    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        // 曲切替や停止後に旧デバイスから遅延発火した通知で現在の再生状態を誤遷移させない（playThread 上の自己 Join デッドロック回避のためロックフリー検証）
        if (!ReferenceEquals(sender, Volatile.Read(ref _outputDevice)))
        {
            return;
        }

        if (e.Exception != null)
        {
            Logger.Warn(e.Exception, "オーディオ出力デバイスが例外により停止しました（デバイス切断・構成変更等）。非同期でリソースを解放します。");

            // WasapiOut の PlaybackStopped は内部 playThread 上で発火し得るため、自己 Join デッドロックを避けて別スレッドで解放する
            _ = Task.Run(() =>
            {
                lock (_outputTransitionLock)
                {
                    lock (_lock)
                    {
                        if (ReferenceEquals(sender, _outputDevice))
                        {
                            StopInternal();
                            _hasUnnotifiedOutputRelease = false;
                        }
                    }
                }
            });
        }

        PlaybackStopped?.Invoke();
        PlaybackStateChanged?.Invoke(false);
    }

    private void StopInternal()
    {
        PausePlaybackDurationSegmentLocked();

        IWavePlayer? outputDevice = _outputDevice;
        Volatile.Write(ref _outputDevice, null);
        if (outputDevice != null)
        {
            outputDevice.PlaybackStopped -= OnPlaybackStopped;
            try
            {
                outputDevice.Stop();
            }
            catch { }

            try
            {
                outputDevice.Dispose();
            }
            catch { }
        }

        try
        {
            if (_readAheadBuffer != null)
            {
                _readAheadBuffer.Dispose();
                _readAheadBuffer = null;
            }
        }
        catch { }

        try
        {
            if (_audioFile != null)
            {
                _audioFile.Dispose();
                _audioFile = null;
            }
        }
        catch { }

        try
        {
            if (_dopProvider != null)
            {
                _dopProvider.Dispose();
                _dopProvider = null;
            }
        }
        catch { }

        _resampler = null;
        _masterVolumeProvider = null;
        _isDoPActive = false;
        Volatile.Write(ref _activeOutputStatusText, string.Empty);
        Volatile.Write(ref _baseSignalPathInfo, AudioSignalPathInfo.Empty);
        Volatile.Write(ref _equalizer, null);
        Volatile.Write(ref _sampleAggregator, null);
        Volatile.Write(ref _positionTracker, null);
        Interlocked.Exchange(ref _totalTimeTicks, 0L);
    }

    /// <summary>
    /// 再生と一時停止を切り替えます
    /// </summary>
    public async void TogglePlayPause()
    {
        lock (_lock)
        {
            if (_outputDevice == null)
            {
                if (_currentlyPlayingTrack != null)
                {
                    PlayTrackInternal(_currentlyPlayingTrack);
                    return;
                }
                else if (_userQueue.Count > 0 || _albumQueue.Count > 0)
                {
                    PlayCurrent();
                    return;
                }
            }

            if (_outputDevice != null)
            {
                if (_outputDevice.PlaybackState == NAudio.Wave.PlaybackState.Playing)
                {
                    _outputDevice.Pause();
                    PausePlaybackDurationSegmentLocked();
                }
                else if (_outputDevice.PlaybackState == NAudio.Wave.PlaybackState.Paused)
                {
                    _outputDevice.Play();
                    StartPlaybackDurationSegmentLocked();
                }
            }
        }

        await Task.Delay(100);
        PlaybackStateChanged?.Invoke(IsPlaying);
    }

    /// <summary>
    /// 再生を一時停止します（すでに一時停止中の場合は状態を維持して <see langword="true"/> を返します）
    /// </summary>
    /// <returns>一時停止状態になった、またはすでに一時停止中だった場合は <see langword="true"/>、停止中（トラック未ロード）で一時停止できない場合は <see langword="false"/></returns>
    public bool Pause()
    {
        bool pausedNow = false;
        bool alreadyPaused = false;
        lock (_lock)
        {
            if (_outputDevice != null)
            {
                if (_outputDevice.PlaybackState == NAudio.Wave.PlaybackState.Playing)
                {
                    _outputDevice.Pause();
                    pausedNow = _outputDevice.PlaybackState == NAudio.Wave.PlaybackState.Paused;
                    if (pausedNow)
                    {
                        PausePlaybackDurationSegmentLocked();
                    }
                }
                else if (_outputDevice.PlaybackState == NAudio.Wave.PlaybackState.Paused)
                {
                    alreadyPaused = true;
                }
            }
        }

        if (pausedNow)
        {
            PlaybackStateChanged?.Invoke(false);
            return true;
        }

        return alreadyPaused;
    }

    /// <summary>
    /// 一時停止中の再生を再開、または待機中トラック／キュー先頭の再生を開始します（すでに再生中の場合は状態を維持して <see langword="true"/> を返します）
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>再生状態になった、またはすでに再生中だった場合は <see langword="true"/>、再開対象トラックが存在しないまたは再生開始に失敗した場合は <see langword="false"/></returns>
    public Task<bool> ResumeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        bool resumedNow = false;
        bool alreadyPlaying = false;
        Track? trackToStart = null;
        lock (_lock)
        {
            if (_outputDevice != null)
            {
                if (_outputDevice.PlaybackState == NAudio.Wave.PlaybackState.Playing)
                {
                    alreadyPlaying = true;
                }
                else if (_outputDevice.PlaybackState == NAudio.Wave.PlaybackState.Paused)
                {
                    _outputDevice.Play();
                    StartPlaybackDurationSegmentLocked();
                    resumedNow = true;
                }
            }
            else if (_currentlyPlayingTrack != null)
            {
                trackToStart = _currentlyPlayingTrack;
            }
            else if (_userQueue.Count > 0)
            {
                trackToStart = _userQueue[0];
            }
            else if (_albumQueue.Count > 0)
            {
                trackToStart = _albumQueue[0];
            }
        }

        if (resumedNow)
        {
            PlaybackStateChanged?.Invoke(true);
            return Task.FromResult(true);
        }

        if (alreadyPlaying)
        {
            return Task.FromResult(true);
        }

        if (trackToStart != null)
        {
            return PlayTrackTransactionalAsync(
                trackToStart,
                playlistTracks: null,
                shuffle: null,
                repeat: null,
                sourceName: null,
                startTrackIndex: null,
                cancellationToken);
        }

        return Task.FromResult(false);
    }

    /// <summary>
    /// 次の楽曲へ進みます
    /// </summary>
    public async void Next()
    {
        (Track? nextTrack, _, bool nextFromUserQueue) = AdvanceToNextTrack(expectedPlaybackId: null, isNaturalCompletion: false);
        if (nextTrack != null)
        {
            PlayTrackInternal(nextTrack, recordPreviousHistory: true, isFromUserQueue: nextFromUserQueue);
        }

        await Task.Delay(100);
        PlaybackStateChanged?.Invoke(IsPlaying);
    }

    /// <summary>
    /// 次の楽曲へ進み、遷移先の再生開始完了またはキュー末尾での停止まで非同期で待機します
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>次曲遷移の結果（<see cref="NextTrackResult"/>）</returns>
    public async Task<NextTrackResult> NextAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        (Track? nextTrack, bool delegatedToPlaylistEnded, bool nextFromUserQueue) = AdvanceToNextTrack(expectedPlaybackId: null, isNaturalCompletion: false);
        if (delegatedToPlaylistEnded)
        {
            return NextTrackResult.DelegatedToPlaylistEnded;
        }

        if (nextTrack == null)
        {
            return NextTrackResult.StoppedAtEnd;
        }

        bool started = await PlayTrackCoreAsync(nextTrack, cancellationToken, recordPreviousHistory: true, isFromUserQueue: nextFromUserQueue).ConfigureAwait(false);
        return started ? NextTrackResult.Started : NextTrackResult.Failed;
    }

    private void OnTrackEnded()
    {
        OnTrackEndedCore(null);
    }

    private void OnTrackEndedCore(Guid? expectedPlaybackId)
    {
        (Track? nextTrack, _, bool nextFromUserQueue) = AdvanceToNextTrack(expectedPlaybackId, isNaturalCompletion: true);
        if (nextTrack != null)
        {
            PlayTrackInternal(nextTrack, recordPreviousHistory: true, isFromUserQueue: nextFromUserQueue);
        }
    }

    private (Track? NextTrack, bool DelegatedToPlaylistEnded, bool NextFromUserQueue) AdvanceToNextTrack(Guid? expectedPlaybackId, bool isNaturalCompletion)
    {
        Track? endedTrack = null;
        Track? nextTrack = null;
        bool playlistEmpty = false;
        bool nextFromUserQueue = false;
        List<Track>? newPlaylist = null;
        Guid pendingPlaybackRequestIdBeforeEnd = Guid.Empty;
        Guid currentPlaybackIdBeforeEnd = Guid.Empty;
        Track? lastTrackBeforeEnd = null;

        IReadOnlyDictionary<TrackId, int>? playCounts = null;
        if (_isShuffleEnabled)
        {
            EnsureShuffleSettingsLoaded();
            playCounts = TryLoadPlayCountSnapshot();
        }

        lock (_lock)
        {
            if (_stopRequested) return (null, false, false);
            if (expectedPlaybackId.HasValue && _currentPlaybackId != expectedPlaybackId.Value) return (null, false, false);

            Track? finishingTrack = _lastPlayingTrack ?? _currentlyPlayingTrack;
            endedTrack = CheckAndPreparePlaybackEnded(forceEnded: isNaturalCompletion);
            bool isFinalTrackEnded;
            if (finishingTrack != null && _currentlyPlayingTrack != null &&
                string.Equals(finishingTrack.FilePath, _currentlyPlayingTrack.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                isFinalTrackEnded = _isCurrentlyPlayingFinalTrack;
            }
            else
            {
                isFinalTrackEnded = finishingTrack != null && _finalTrackOfQueue != null &&
                    string.Equals(finishingTrack.FilePath, _finalTrackOfQueue.FilePath, StringComparison.OrdinalIgnoreCase);
            }

            bool consumedFromAlbumQueue = false;
            if (_userQueue.Count > 0)
            {
                nextTrack = _userQueue[0];
                _userQueue.RemoveAt(0);
                ReplenishUserQueueLocked();
                nextFromUserQueue = true;
            }
            else if (_albumQueue.Count > 0)
            {
                nextTrack = _albumQueue[0];
                _albumQueue.RemoveAt(0);
                consumedFromAlbumQueue = true;
            }

            if (nextTrack != null)
            {
                if (_currentlyPlayingTrack != null && !string.IsNullOrEmpty(_currentlyPlayingTrack.FilePath))
                {
                    _playedTrackPaths.Add(_currentlyPlayingTrack.FilePath);
                }

                RecordRecentShuffleTrackLocked(nextTrack);
            }

            // アルバムキューから消費した場合、スライディングウィンドウ／確率抽選先読みキューの不足分を補充する
            if (consumedFromAlbumQueue)
            {
                ReplenishAlbumQueueLocked(nextTrack, playCounts, replenishProbabilistic: true);
            }

            newPlaylist = BuildPlaylistSnapshotLocked();

            if (nextTrack == null || (!IsRepeatEnabled && isFinalTrackEnded))
            {
                if (IsRepeatEnabled && _originalAlbumTracks.Count > 0 && nextTrack == null)
                {
                    if (_isShuffleEnabled && _shuffleSettings.Mode == ShuffleMode.Probabilistic)
                    {
                        var singleContext = new ShuffleContext(
                            candidates: _originalAlbumTracks,
                            settings: _shuffleSettings,
                            currentTrack: _currentlyPlayingTrack,
                            recentHistory: _recentShuffledTracks,
                            playCounts: playCounts);
                        nextTrack = _shuffleOrderGenerator.SelectNextTrack(singleContext) ?? _originalAlbumTracks[0];
                        RecordRecentShuffleTrackLocked(nextTrack);
                        ClearPendingAlbumTracksLocked();
                        int lookahead = Math.Min(_originalAlbumTracks.Count, ProbabilisticLookaheadSize);
                        _albumQueue = BuildProbabilisticQueueLocked(_originalAlbumTracks, nextTrack, lookahead, playCounts);
                        _isProbabilisticAlbumQueue = true;
                    }
                    else
                    {
                        var repeatTracks = new List<Track>(_originalAlbumTracks);
                        if (_isShuffleEnabled)
                        {
                            ShuffleTracksLocked(repeatTracks, _currentlyPlayingTrack, playCounts);
                        }
                        nextTrack = repeatTracks[0];
                        RecordRecentShuffleTrackLocked(nextTrack);
                        SetAlbumQueueFromSequenceLocked(repeatTracks.Skip(1).ToList());
                        _isProbabilisticAlbumQueue = false;
                    }

                    newPlaylist = BuildPlaylistSnapshotLocked();
                    UpdateFinalTrackMarkerLocked(nextTrack);
                }
                else
                {
                    playlistEmpty = true;
                    nextTrack = null;
                    StopInternal();
                    ResetPlaybackDurationTrackingLocked();
                    _hasUnnotifiedOutputRelease = false;
                    // 末尾停止済みの旧再生世代に対する遅延 OnTrackEndedCore 通知を遮断するため無効化する
                    _currentPlaybackId = Guid.Empty;
                    // リピート OFF での末尾終了停止時は最後の楽曲を保持する（CN-PQ-012）
                    _isCurrentlyPlayingFromUserQueue = false;
                    _finalTrackOfQueue = null;
                    _isCurrentlyPlayingFinalTrack = false;
                    pendingPlaybackRequestIdBeforeEnd = _pendingPlaybackRequestId;
                    currentPlaybackIdBeforeEnd = _currentPlaybackId;
                    lastTrackBeforeEnd = _currentlyPlayingTrack;
                }
            }
            else
            {
                UpdateFinalTrackMarkerLocked(nextTrack);
            }
        }

        if (endedTrack != null)
        {
            TrackPlaybackEnded?.Invoke(endedTrack);
        }

        if (newPlaylist != null)
        {
            PlaylistChanged?.Invoke(newPlaylist);
        }

        if (playlistEmpty)
        {
            PlaylistEnded?.Invoke(this, EventArgs.Empty);

            // PlaylistEnded のハンドラ（次アルバム自動再生等）によって新しい再生が開始されていない場合のみ、停止イベントを発火する
            bool hasNewPlaybackStarted;
            lock (_lock)
            {
                hasNewPlaybackStarted =
                    _playlist.Count > 0 ||
                    _outputDevice != null ||
                    _pendingPlaybackRequestId != pendingPlaybackRequestIdBeforeEnd ||
                    _currentPlaybackId != currentPlaybackIdBeforeEnd ||
                    !ReferenceEquals(_currentlyPlayingTrack, lastTrackBeforeEnd);
            }

            if (!hasNewPlaybackStarted)
            {
                PlaybackStopped?.Invoke();
                PlaybackStateChanged?.Invoke(false);
                PositionChanged?.Invoke(TimeSpan.Zero);
            }

            return (null, hasNewPlaybackStarted, false);
        }

        return (nextTrack, false, nextFromUserQueue);
    }

    /// <summary>
    /// 前の楽曲に戻ります
    /// </summary>
    public async void Previous()
    {
        (Track? trackToPlay, _, List<Track>? changedPlaylist, bool? nextFromUserQueue) = PreparePreviousTrack();

        if (changedPlaylist != null)
        {
            PlaylistChanged?.Invoke(changedPlaylist);
        }

        if (trackToPlay != null)
        {
            PlayTrackInternal(trackToPlay, recordPreviousHistory: false, isFromUserQueue: nextFromUserQueue);
        }

        await Task.Delay(100);
        PlaybackStateChanged?.Invoke(IsPlaying);
    }

    /// <summary>
    /// 前の楽曲（または再生位置が 3 秒超の場合は現在曲の先頭）へ戻り、切り替え完了まで非同期で待機します
    /// </summary>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>先頭シークまたは遷移先楽曲の再生開始に成功した場合は <see langword="true"/>、対象トラックが存在しないまたは再生開始に失敗した場合は <see langword="false"/></returns>
    public async Task<bool> PreviousAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        (Track? trackToPlay, bool soughtToStart, List<Track>? changedPlaylist, bool? nextFromUserQueue) = PreparePreviousTrack();

        if (changedPlaylist != null)
        {
            PlaylistChanged?.Invoke(changedPlaylist);
        }

        if (soughtToStart)
        {
            return true;
        }

        if (trackToPlay != null)
        {
            return await PlayTrackCoreAsync(trackToPlay, cancellationToken, recordPreviousHistory: false, isFromUserQueue: nextFromUserQueue).ConfigureAwait(false);
        }

        return false;
    }

    private (Track? TrackToPlay, bool SoughtToStart, List<Track>? ChangedPlaylist, bool? NextFromUserQueue) PreparePreviousTrack()
    {
        Track? trackToPlay = null;
        bool soughtToStart = false;
        List<Track>? changedPlaylist = null;
        bool? nextFromUserQueue = null;

        lock (_lock)
        {
            if (_audioFile != null && CurrentTime.TotalSeconds > PreviousSeekThresholdSeconds)
            {
                if (_readAheadBuffer != null)
                {
                    _readAheadBuffer.Seek(TimeSpan.Zero);
                }
                else
                {
                    _audioFile.CurrentTime = TimeSpan.Zero;
                }
                Volatile.Read(ref _positionTracker)?.ResetPosition(0L);
                soughtToStart = true;
            }
            else if (_dopProvider != null && CurrentTime.TotalSeconds > PreviousSeekThresholdSeconds && _currentlyPlayingTrack != null)
            {
                // DoP ネイティブ出力時は再生位置 3 秒超でも先頭から再再生する
                trackToPlay = _currentlyPlayingTrack;
                nextFromUserQueue = _isCurrentlyPlayingFromUserQueue;
            }
            else if (_currentlyPlayingTrack != null)
            {
                Track currentTrack = _currentlyPlayingTrack;
                if (_previousTrackHistory.Count > 0)
                {
                    PreviousTrackEntry previousEntry = _previousTrackHistory[^1];
                    _previousTrackHistory.RemoveAt(_previousTrackHistory.Count - 1);
                    Track previousTrack = previousEntry.Track;

                    // 戻り前の現在曲を元のキュー先頭へ戻し、次の「次の曲」操作と整合させる
                    if (_isCurrentlyPlayingFromUserQueue || FindTrackIndexLocked(_originalAlbumTracks, currentTrack) < 0)
                    {
                        _userQueue.Insert(0, currentTrack);
                        TrimUserQueueOverflowToBacklogLocked();
                    }
                    else
                    {
                        if (!_isProbabilisticAlbumQueue)
                        {
                            // リピート循環後等に次曲キューへ戻り先トラック・現在曲が重複残留しないよう整理してから先頭復元する
                            RemoveTrackFromAlbumQueuesLocked(previousTrack.FilePath);
                            RemoveTrackFromAlbumQueuesLocked(currentTrack.FilePath);
                        }

                        PrependToAlbumQueueLocked(currentTrack);
                    }

                    changedPlaylist = BuildPlaylistSnapshotLocked();
                    UpdateFinalTrackMarkerLocked(previousTrack);
                    trackToPlay = previousTrack;
                    nextFromUserQueue = previousEntry.WasFromUserQueue;
                }
                else if (_originalAlbumTracks.Count > 0)
                {
                    int currentIdx = FindTrackIndexLocked(_originalAlbumTracks, currentTrack);
                    if (currentIdx > 0)
                    {
                        Track previousTrack = _originalAlbumTracks[currentIdx - 1];
                        if (!_isShuffleEnabled)
                        {
                            SetAlbumQueueFromSequenceLocked(_originalAlbumTracks.Skip(currentIdx).ToList());
                            _isProbabilisticAlbumQueue = false;
                        }
                        else
                        {
                            RemoveTrackFromAlbumQueuesLocked(previousTrack.FilePath);
                            RemoveTrackFromAlbumQueuesLocked(currentTrack.FilePath);
                            PrependToAlbumQueueLocked(currentTrack);
                        }

                        changedPlaylist = BuildPlaylistSnapshotLocked();
                        UpdateFinalTrackMarkerLocked(previousTrack);
                        trackToPlay = previousTrack;
                        nextFromUserQueue = false;
                    }
                    else if (IsRepeatEnabled && currentIdx == 0)
                    {
                        // 先頭曲再生中でリピート有効の場合、末尾曲へ循環
                        trackToPlay = _originalAlbumTracks[^1];
                        SetAlbumQueueFromSequenceLocked(_originalAlbumTracks.Take(_originalAlbumTracks.Count - 1).ToList());
                        _isProbabilisticAlbumQueue = false;
                        changedPlaylist = BuildPlaylistSnapshotLocked();
                        UpdateFinalTrackMarkerLocked(trackToPlay);
                        nextFromUserQueue = false;
                    }
                    else
                    {
                        trackToPlay = currentTrack;
                        nextFromUserQueue = _isCurrentlyPlayingFromUserQueue;
                    }
                }
                else
                {
                    trackToPlay = currentTrack;
                    nextFromUserQueue = _isCurrentlyPlayingFromUserQueue;
                }
            }
        }

        return (trackToPlay, soughtToStart, changedPlaylist, nextFromUserQueue);
    }

    private void PushPreviousTrackHistoryLocked(Track track, bool wasFromUserQueue)
    {
        if (track == null || string.IsNullOrEmpty(track.FilePath))
        {
            return;
        }

        _previousTrackHistory.Add(new PreviousTrackEntry(track, wasFromUserQueue));
        if (_previousTrackHistory.Count > MaxPreviousTrackHistorySize)
        {
            _previousTrackHistory.RemoveAt(0);
        }
    }

    private void RemoveTrackFromAlbumQueuesLocked(string filePath)
    {
        _albumQueue.RemoveAll(t => string.Equals(t.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
        RemoveFromPendingAlbumTracksLocked(filePath);
    }

    private void PrependToAlbumQueueLocked(Track track)
    {
        if (_isProbabilisticAlbumQueue)
        {
            _albumQueue.Insert(0, track);
            if (_albumQueue.Count > ProbabilisticLookaheadSize)
            {
                _albumQueue.RemoveAt(_albumQueue.Count - 1);
            }
            return;
        }

        List<Track> upcoming = CollectAllRemainingAlbumTracksLocked();
        upcoming.Insert(0, track);
        SetAlbumQueueFromSequenceLocked(upcoming);
    }

    private static int FindTrackIndexLocked(List<Track> tracks, Track target)
    {
        int idx = tracks.FindIndex(t => ReferenceEquals(t, target));
        if (idx >= 0)
        {
            return idx;
        }

        return tracks.FindIndex(t => string.Equals(t.FilePath, target.FilePath, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 再生を停止します
    /// </summary>
    /// <param name="internalStop">内部要因による停止かどうか</param>
    public void Stop(bool internalStop = false)
    {
        bool playlistEmpty = false;
        bool notifyLoadingEnded = false;
        Track? endedTrack = null;
        lock (_lock)
        {
            if (internalStop) _stopRequested = true;

            // 準備中の非同期再生要求および現在の再生 ID を無効化する
            _pendingPlaybackRequestId = Guid.NewGuid();
            _currentPlaybackId = Guid.Empty;
            notifyLoadingEnded = ClearPlaybackLoadingLocked();

            endedTrack = CheckAndPreparePlaybackEnded(forceEnded: false);

            StopInternal();
            ResetPlaybackDurationTrackingLocked();
            _hasUnnotifiedOutputRelease = false;
            _isOutputDeviceReinitializing = false;
            _reinitializingTrack = null;
            _currentlyPlayingTrack = null;
            _isCurrentlyPlayingFinalTrack = false;
            _stopRequested = false;
            playlistEmpty = (_playlist.Count == 0);
        }

        if (notifyLoadingEnded)
        {
            NotifyPlaybackLoadingChanged(false);
        }

        if (endedTrack != null)
        {
            TrackPlaybackEnded?.Invoke(endedTrack);
        }

        PlaybackStopped?.Invoke();
        PlaybackStateChanged?.Invoke(false);
        if (playlistEmpty)
        {
            TrackChanged?.Invoke(null);
        }
    }

    /// <summary>
    /// 指定位置（パーセンテージ）へシークします
    /// </summary>
    /// <param name="percentage">シーク位置（0.0〜1.0）</param>
    public void SeekTo(double percentage)
    {
        TimeSpan? seekedTime = null;
        lock (_lock)
        {
            if (_audioFile != null)
            {
                var targetTime = TimeSpan.FromSeconds(_audioFile.TotalTime.TotalSeconds * Math.Clamp(percentage, 0.0, 1.0));
                if (_readAheadBuffer != null)
                {
                    _readAheadBuffer.Seek(targetTime);
                }
                else
                {
                    _audioFile.CurrentTime = targetTime;
                }
                Volatile.Read(ref _positionTracker)?.ResetPosition(targetTime.Ticks);
                _hasSeekedCurrentTrack = true;
                seekedTime = targetTime;
            }
            else if (_dopProvider != null)
            {
                var targetTime = TimeSpan.FromSeconds(_dopProvider.TotalTime.TotalSeconds * Math.Clamp(percentage, 0.0, 1.0));
                _dopProvider.CurrentTime = targetTime;
                _hasSeekedCurrentTrack = true;
                seekedTime = targetTime;
            }
        }

        if (seekedTime.HasValue)
        {
            PositionChanged?.Invoke(seekedTime.Value);
        }
    }

    /// <summary>
    /// イコライザー特定バンドのゲインを設定します
    /// </summary>
    /// <param name="bandIndex">バンドインデックス（0〜9）</param>
    /// <param name="gain">ゲイン値（dB）</param>
    public void SetGain(int bandIndex, float gain)
    {
        lock (_lock)
        {
            if (bandIndex >= 0 && bandIndex < _equalizerBandGains.Length && float.IsFinite(gain))
            {
                _equalizerBandGains[bandIndex] = gain;
                RefreshSignalPathDspStateLocked();
            }
        }

        Volatile.Read(ref _equalizer)?.UpdateGain(bandIndex, gain);
    }

    /// <summary>
    /// イコライザーの有効／バイパス状態を設定します
    /// </summary>
    /// <param name="enabled">有効にする場合は <see langword="true"/>、バイパスする場合は <see langword="false"/></param>
    public void SetEqualizerEnabled(bool enabled)
    {
        lock (_lock)
        {
            _equalizerEnabled = enabled;
            RefreshSignalPathDspStateLocked();
        }

        var eq = Volatile.Read(ref _equalizer);
        if (eq != null)
        {
            eq.IsEnabled = enabled;
        }
    }

    /// <summary>
    /// イコライザーのプリアンプゲイン（-12.0dB〜+12.0dB）を設定します
    /// </summary>
    /// <param name="preampDb">プリアンプゲイン（dB）</param>
    public void SetEqualizerPreamp(float preampDb)
    {
        float clamped;
        lock (_lock)
        {
            if (!float.IsFinite(preampDb))
            {
                return;
            }

            clamped = Math.Clamp(preampDb, EqualizerDsp.MIN_PREAMP_DB, EqualizerDsp.MAX_PREAMP_DB);
            _equalizerPreampDb = clamped;
            RefreshSignalPathDspStateLocked();
        }

        Volatile.Read(ref _equalizer)?.SetPreampGain(clamped);
    }

    /// <summary>
    /// イコライザー出力のソフトリミッター有効／無効を設定します
    /// </summary>
    /// <param name="enabled">有効にする場合は <see langword="true"/></param>
    public void SetEqualizerLimiterEnabled(bool enabled)
    {
        lock (_lock)
        {
            _equalizerLimiterEnabled = enabled;
            RefreshSignalPathDspStateLocked();
        }

        var eq = Volatile.Read(ref _equalizer);
        if (eq != null)
        {
            eq.IsLimiterEnabled = enabled;
        }
    }

    /// <summary>
    /// イコライザー処理後の最新出力ピークレベル（リニア最大絶対振幅）を取得します
    /// </summary>
    /// <returns>ピークレベル（未再生時は 0.0f）</returns>
    public float GetEqualizerPeakLevel()
    {
        var eq = Volatile.Read(ref _equalizer);
        return eq != null ? eq.ConsumePeakLevel() : 0.0f;
    }

    /// <summary>
    /// 現在の再生時間位置（ロックフリー参照）
    /// </summary>
    public TimeSpan CurrentTime
    {
        get
        {
            var tracker = Volatile.Read(ref _positionTracker);
            if (tracker != null)
            {
                return tracker.CurrentTime;
            }

            lock (_lock)
            {
                return _dopProvider != null ? _dopProvider.CurrentTime : TimeSpan.Zero;
            }
        }
    }

    /// <summary>
    /// 現在ロード中の楽曲の総再生時間（ロックフリー参照）
    /// </summary>
    public TimeSpan TotalTime => TimeSpan.FromTicks(Interlocked.Read(ref _totalTimeTicks));

    /// <summary>
    /// シーク操作のために再生を一時停止します
    /// </summary>
    public void PauseForSeek()
    {
        lock (_lock)
        {
            _wasPlayingBeforeSeek = IsPlaying;
            if (_wasPlayingBeforeSeek)
            {
                _outputDevice?.Pause();
                if (_outputDevice?.PlaybackState != NAudio.Wave.PlaybackState.Paused)
                {
                    _wasPlayingBeforeSeek = false;
                }
                else
                {
                    PausePlaybackDurationSegmentLocked();
                }
            }
        }
    }

    /// <summary>
    /// シーク操作完了後に再生を再開します
    /// </summary>
    public void ResumeAfterSeek()
    {
        lock (_lock)
        {
            if (_wasPlayingBeforeSeek && _outputDevice != null)
            {
                _outputDevice.Play();
                StartPlaybackDurationSegmentLocked();
            }
        }
    }

    private float _volume = 1.0f;
    private bool _isMuted;
    private float _preMuteVolume = 1.0f;

    /// <summary>
    /// 音量値（0.0〜1.0）
    /// </summary>
    public float Volume
    {
        get
        {
            lock (_lock)
            {
                return _volume;
            }
        }
        set
        {
            float newVol;
            bool? mutedChangedTo = null;
            lock (_lock)
            {
                float clamped = float.IsNaN(value) ? 0.0f : Math.Clamp(value, 0.0f, 1.0f);
                _volume = clamped;
                if (clamped > 0.0f)
                {
                    _preMuteVolume = clamped;
                    if (_isMuted)
                    {
                        _isMuted = false;
                        mutedChangedTo = false;
                    }
                }
                if (_masterVolumeProvider != null)
                {
                    _masterVolumeProvider.Volume = GetEffectiveLinearGainLocked();
                }
                newVol = _volume;
            }
            VolumeChanged?.Invoke(newVol);
            if (mutedChangedTo.HasValue)
            {
                MutedChanged?.Invoke(mutedChangedTo.Value);
            }
        }
    }

    /// <summary>
    /// 現在ミュート状態かどうかを取得します
    /// </summary>
    public bool IsMuted
    {
        get
        {
            lock (_lock)
            {
                return _isMuted;
            }
        }
    }

    /// <summary>
    /// ミュート状態を設定します（解除時はミュート前の音量へ復元します）
    /// </summary>
    /// <param name="muted">ミュートする場合は <see langword="true"/>、解除する場合は <see langword="false"/></param>
    public void SetMuted(bool muted)
    {
        float? changedVolume = null;
        bool stateChanged = false;

        lock (_lock)
        {
            if (_isMuted == muted)
            {
                return;
            }

            _isMuted = muted;
            stateChanged = true;

            if (muted)
            {
                if (_volume > 0.0f)
                {
                    _preMuteVolume = _volume;
                }
                else if (_preMuteVolume <= 0.0f)
                {
                    _preMuteVolume = 1.0f;
                }

                _volume = 0.0f;
            }
            else
            {
                _volume = _preMuteVolume > 0.0f ? _preMuteVolume : 1.0f;
            }

            if (_masterVolumeProvider != null)
            {
                _masterVolumeProvider.Volume = GetEffectiveLinearGainLocked();
            }

            changedVolume = _volume;
        }

        if (changedVolume.HasValue)
        {
            VolumeChanged?.Invoke(changedVolume.Value);
        }

        if (stateChanged)
        {
            MutedChanged?.Invoke(muted);
        }
    }

    /// <summary>
    /// ミュート状態を反転します
    /// </summary>
    /// <returns>切り替え後のミュート状態</returns>
    public bool ToggleMute()
    {
        bool targetMuted;
        float? changedVolume = null;

        lock (_lock)
        {
            targetMuted = !_isMuted;
            _isMuted = targetMuted;

            if (targetMuted)
            {
                if (_volume > 0.0f)
                {
                    _preMuteVolume = _volume;
                }
                else if (_preMuteVolume <= 0.0f)
                {
                    _preMuteVolume = 1.0f;
                }

                _volume = 0.0f;
            }
            else
            {
                _volume = _preMuteVolume > 0.0f ? _preMuteVolume : 1.0f;
            }

            if (_masterVolumeProvider != null)
            {
                _masterVolumeProvider.Volume = GetEffectiveLinearGainLocked();
            }

            changedVolume = _volume;
        }

        if (changedVolume.HasValue)
        {
            VolumeChanged?.Invoke(changedVolume.Value);
        }

        MutedChanged?.Invoke(targetMuted);
        return targetMuted;
    }

    private float GetEffectiveLinearGainLocked()
    {
        return _isMuted ? 0.0f : VolumeCurve.ToLinearGain(_volume);
    }

    /// <summary>
    /// サンプリングレートおよびバッファサイズを更新します
    /// </summary>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <param name="bufferSizeMs">バッファサイズ（ミリ秒）</param>
    public void UpdateAudioProperties(int sampleRate, int bufferSizeMs)
    {
        lock (_lock)
        {
            _sampleRate = sampleRate;
            _bufferSizeMs = AudioOutputFactory.NormalizeLatencyMs(bufferSizeMs);
        }
    }

    /// <summary>
    /// 出力モード・ソースサンプルレート自動追従・DSD 出力方式を更新します
    /// </summary>
    /// <param name="outputMode">オーディオ出力モード</param>
    /// <param name="followSourceSampleRate">ソースサンプルレート自動追従の有効状態</param>
    /// <param name="dsdOutputMode">DSD 出力方式</param>
    public void UpdateAudioOutputSettings(AudioOutputMode outputMode, bool followSourceSampleRate, DsdOutputMode dsdOutputMode)
    {
        lock (_lock)
        {
            _outputMode = outputMode;
            _followSourceSampleRate = followSourceSampleRate;
            _dsdOutputMode = dsdOutputMode;
            _hasExplicitOutputSettings = true;
        }
    }

    /// <summary>
    /// 使用する音声出力デバイス識別子を更新します（<see langword="null"/> または空白でシステム既定デバイス）。
    /// 再生中または一時停止中の場合は、現在の再生位置と再生状態を保持したまま新しい出力デバイスへ再初期化します
    /// </summary>
    /// <param name="outputDeviceId">出力デバイス識別子（WASAPI <c>MMDevice.ID</c>。<see langword="null"/> でシステム既定）</param>
    public void UpdateOutputDevice(string? outputDeviceId)
    {
        _ = UpdateOutputDeviceAsync(outputDeviceId);
    }

    /// <summary>
    /// 使用する音声出力デバイス識別子を更新し、再生中または一時停止中の場合は出力デバイスの再初期化完了まで非同期で待機します
    /// </summary>
    /// <param name="outputDeviceId">出力デバイス識別子（<see langword="null"/> または空白でシステム既定）</param>
    /// <param name="cancellationToken">キャンセル要求トークン</param>
    /// <returns>再初期化不要または再初期化が正常に完了した場合は <see langword="true"/></returns>
    internal async Task<bool> UpdateOutputDeviceAsync(string? outputDeviceId, CancellationToken cancellationToken = default)
    {
        string? normalized = string.IsNullOrWhiteSpace(outputDeviceId) ? null : outputDeviceId.Trim();
        Track? activeTrack = null;
        bool wasPlaying = false;
        bool shouldReinitialize = false;
        TimeSpan resumePosition = TimeSpan.Zero;
        int targetSampleRate;
        int targetBufferSizeMs;
        Guid reinitPlaybackId = Guid.Empty;

        lock (_lock)
        {
            bool changed = !_hasExplicitOutputDevice
                || !string.Equals(_outputDeviceId, normalized, StringComparison.Ordinal);
            _outputDeviceId = normalized;
            _hasExplicitOutputDevice = true;

            if (!changed)
            {
                return true;
            }

            targetSampleRate = _sampleRate;
            targetBufferSizeMs = _bufferSizeMs;

            if (_currentlyPlayingTrack != null && _outputDevice != null)
            {
                NAudio.Wave.PlaybackState state = _outputDevice.PlaybackState;
                if (state == NAudio.Wave.PlaybackState.Playing || state == NAudio.Wave.PlaybackState.Paused)
                {
                    shouldReinitialize = true;
                    activeTrack = _currentlyPlayingTrack;
                    wasPlaying = state == NAudio.Wave.PlaybackState.Playing;
                    if (wasPlaying)
                    {
                        PausePlaybackDurationSegmentLocked();
                    }
                    resumePosition = CurrentTime;
                    reinitPlaybackId = Guid.NewGuid();
                    _pendingPlaybackRequestId = reinitPlaybackId;
                    _currentPlaybackId = reinitPlaybackId;
                    _isOutputDeviceReinitializing = true;
                    _reinitializingTrack = activeTrack;
                    _reinitializingWasPlaying = wasPlaying;
                    _reinitializingResumePosition = resumePosition;
                }
            }
            else if (_isOutputDeviceReinitializing && _reinitializingTrack != null && _currentlyPlayingTrack != null)
            {
                // 先行のデバイス再初期化で _outputDevice が一時解放中の間に後続切替が来た場合も、
                // 状態スナップショットを引き継ぎつつ新しい ID を発行して先行再初期化を追い越しキャンセルする
                shouldReinitialize = true;
                activeTrack = _reinitializingTrack;
                wasPlaying = _reinitializingWasPlaying;
                resumePosition = _reinitializingResumePosition;
                reinitPlaybackId = Guid.NewGuid();
                _pendingPlaybackRequestId = reinitPlaybackId;
                _currentPlaybackId = reinitPlaybackId;
            }
        }

        OutputDeviceChanged?.Invoke(normalized);

        if (!shouldReinitialize || activeTrack == null)
        {
            return true;
        }

        bool notifyLoadingStarted = false;
        lock (_lock)
        {
            if (_currentPlaybackId == reinitPlaybackId)
            {
                notifyLoadingStarted = BeginPlaybackLoadingLocked(reinitPlaybackId);
            }
        }

        try
        {
            if (notifyLoadingStarted)
            {
                NotifyPlaybackLoadingChanged(true);
            }

            return await ReinitializeOutputDeviceCoreAsync(
                activeTrack,
                resumePosition,
                wasPlaying,
                reinitPlaybackId,
                targetSampleRate,
                targetBufferSizeMs,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            EndPlaybackLoadingAndNotify(reinitPlaybackId);
        }
    }

    private async Task<bool> ReinitializeOutputDeviceCoreAsync(
        Track activeTrack,
        TimeSpan resumePosition,
        bool wasPlaying,
        Guid thisPlaybackId,
        int targetSampleRate,
        int targetBufferSizeMs,
        CancellationToken cancellationToken)
    {
        bool reinitialized = await Task.Run(() =>
        {
            PreparedPlaybackPipeline? prepared = null;
            IWavePlayer? preparedOutputDevice = null;
            try
            {
                prepared = TryPreparePlaybackPipeline(
                    activeTrack.FilePath,
                    thisPlaybackId,
                    targetSampleRate,
                    () => IsCurrentPlaybackInvalidatedOrCancelled(thisPlaybackId, cancellationToken),
                    cancellationToken);
                if (prepared == null || IsCurrentPlaybackInvalidatedOrCancelled(thisPlaybackId, cancellationToken))
                {
                    return false;
                }

                ApplyResumePositionToPreparedPipeline(prepared, resumePosition);

                lock (_outputTransitionLock)
                {
                    try
                    {
                        lock (_lock)
                        {
                            if (_currentPlaybackId != thisPlaybackId || cancellationToken.IsCancellationRequested)
                            {
                                return false;
                            }

                            if (_outputDevice != null || _readAheadBuffer != null || _audioFile != null || _dopProvider != null)
                            {
                                StopInternal();
                                _hasUnnotifiedOutputRelease = true;
                            }
                        }

                        if (IsCurrentPlaybackInvalidatedOrCancelled(thisPlaybackId, cancellationToken))
                        {
                            return false;
                        }

                        AudioOutputCreationResult outputResult = InitializeOutputForPreparedPipeline(
                            prepared,
                            targetBufferSizeMs,
                            activeTrack.FilePath,
                            thisPlaybackId,
                            targetSampleRate,
                            () => IsCurrentPlaybackInvalidatedOrCancelled(thisPlaybackId, cancellationToken),
                            cancellationToken,
                            out PreparedPlaybackPipeline activePrepared);
                        bool replacedByFallback = !ReferenceEquals(activePrepared, prepared);
                        prepared = activePrepared;
                        if (replacedByFallback && activePrepared != null)
                        {
                            ApplyResumePositionToPreparedPipeline(activePrepared, resumePosition);
                        }

                        preparedOutputDevice = outputResult.OutputDevice;
                        preparedOutputDevice.PlaybackStopped += OnPlaybackStopped;

                        lock (_lock)
                        {
                            if (_currentPlaybackId != thisPlaybackId || cancellationToken.IsCancellationRequested)
                            {
                                return false;
                            }

                            if (activePrepared!.VolumeProvider != null)
                            {
                                activePrepared.VolumeProvider.Volume = wasPlaying ? GetEffectiveLinearGainLocked() : 0.0f;
                            }

                            StopInternal();
                            CommitPreparedPipelineLocked(activePrepared, preparedOutputDevice, outputResult);
                            prepared = null;
                            preparedOutputDevice = null;

                            try
                            {
                                if (wasPlaying)
                                {
                                    _outputDevice!.Play();
                                }
                                else
                                {
                                    // 一時停止状態を保持したまま新しい出力デバイスを待機させる（無音のまま Play → Pause で Paused 状態へ遷移）
                                    _outputDevice!.Play();
                                    _outputDevice.Pause();
                                    if (_masterVolumeProvider != null)
                                    {
                                        _masterVolumeProvider.Volume = GetEffectiveLinearGainLocked();
                                    }
                                }
                            }
                            catch
                            {
                                StopInternal();
                                throw;
                            }

                            NAudio.Wave.PlaybackState expectedState = wasPlaying
                                ? NAudio.Wave.PlaybackState.Playing
                                : NAudio.Wave.PlaybackState.Paused;
                            if (_currentPlaybackId != thisPlaybackId || _outputDevice.PlaybackState != expectedState)
                            {
                                StopInternal();
                                return false;
                            }

                            _hasUnnotifiedOutputRelease = false;
                            _isOutputDeviceReinitializing = false;
                            _reinitializingTrack = null;
                            if (wasPlaying)
                            {
                                StartPlaybackDurationSegmentLocked();
                            }
                            return true;
                        }
                    }
                    finally
                    {
                        DisposePreparedResources(preparedOutputDevice, prepared?.ReadAheadBuffer, prepared?.AudioFile, prepared?.DoPProvider);
                        preparedOutputDevice = null;
                        prepared = null;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "出力デバイス切替時の再生パイプライン再初期化に失敗しました。");
                lock (_lock)
                {
                    if (_currentPlaybackId == thisPlaybackId)
                    {
                        StopInternal();
                    }
                }

                return false;
            }
            finally
            {
                DisposePreparedResources(preparedOutputDevice, prepared?.ReadAheadBuffer, prepared?.AudioFile, prepared?.DoPProvider);
            }
        }).ConfigureAwait(false);

        if (!reinitialized)
        {
            bool isCurrentPlayback;
            lock (_lock)
            {
                isCurrentPlayback = _currentPlaybackId == thisPlaybackId;
                if (isCurrentPlayback)
                {
                    _isOutputDeviceReinitializing = false;
                    _reinitializingTrack = null;
                    if (_outputDevice == null)
                    {
                        _hasUnnotifiedOutputRelease = false;
                    }
                }
            }

            if (isCurrentPlayback)
            {
                PlaybackStateChanged?.Invoke(false);
            }
        }

        return reinitialized;
    }

    private static void ApplyResumePositionToPreparedPipeline(PreparedPlaybackPipeline prepared, TimeSpan resumePosition)
    {
        if (resumePosition <= TimeSpan.Zero)
        {
            return;
        }

        long maxTicks = prepared.TotalTimeTicks;
        TimeSpan clamped = maxTicks > 0 && resumePosition.Ticks > maxTicks
            ? TimeSpan.FromTicks(maxTicks)
            : resumePosition;

        if (prepared.ReadAheadBuffer != null)
        {
            prepared.ReadAheadBuffer.Seek(clamped);
            prepared.PositionTracker?.ResetPosition(clamped.Ticks);
        }
        else if (prepared.AudioFile != null)
        {
            prepared.AudioFile.CurrentTime = clamped;
            prepared.PositionTracker?.ResetPosition(clamped.Ticks);
        }
        else if (prepared.DoPProvider != null)
        {
            prepared.DoPProvider.CurrentTime = clamped;
        }
    }

    /// <summary>
    /// 最新の再生波形スナップショットからオンデマンドでFFT振幅を計算し、呼び出し側バッファへ書き込みます
    /// </summary>
    /// <param name="destination">FFT振幅値の書き込み先バッファ</param>
    /// <param name="sampleRate">算出対象のサンプリングレート（Hz）</param>
    /// <returns>算出に成功した場合は <see langword="true"/></returns>
    public bool TryGetLatestFftMagnitudes(double[] destination, out int sampleRate)
    {
        if (destination is null)
        {
            sampleRate = 0;
            return false;
        }

        var aggregator = Volatile.Read(ref _sampleAggregator);
        if (aggregator is null)
        {
            sampleRate = 0;
            return false;
        }

        return aggregator.TryCalculateFftMagnitudes(destination, out sampleRate);
    }

    /// <summary>
    /// 最新の再生ステレオ波形（L/R）スナップショットをオンデマンドでコピーします
    /// </summary>
    /// <param name="leftDest">左チャネル波形の書き込み先バッファ</param>
    /// <param name="rightDest">右チャネル波形の書き込み先バッファ</param>
    /// <param name="sampleRate">サンプリングレート（Hz）</param>
    /// <returns>コピーに成功した場合は <see langword="true"/></returns>
    public bool TryGetLatestStereoSamples(Span<float> leftDest, Span<float> rightDest, out int sampleRate)
    {
        var aggregator = Volatile.Read(ref _sampleAggregator);
        if (aggregator is null)
        {
            sampleRate = 0;
            return false;
        }

        return aggregator.TryCopyLatestStereoSamples(leftDest, rightDest, out sampleRate);
    }

    /// <summary>
    /// 最新の再生ステレオ波形スナップショットからオンデマンドでMid/SideそれぞれのFFT振幅を計算し、呼び出し側バッファへ書き込みます
    /// </summary>
    /// <param name="midDest">Mid成分のFFT振幅書き込み先バッファ</param>
    /// <param name="sideDest">Side成分のFFT振幅書き込み先バッファ</param>
    /// <param name="sampleRate">算出対象のサンプリングレート（Hz）</param>
    /// <returns>算出に成功した場合は <see langword="true"/></returns>
    public bool TryGetLatestMidSideFftMagnitudes(Span<double> midDest, Span<double> sideDest, out int sampleRate)
    {
        var aggregator = Volatile.Read(ref _sampleAggregator);
        if (aggregator is null)
        {
            sampleRate = 0;
            return false;
        }

        return aggregator.TryCalculateMidSideFftMagnitudes(midDest, sideDest, out sampleRate);
    }

    /// <summary>
    /// 現在の再生パイプラインのシグナルパス情報および最新のDSPテレメトリ（リミッターGR・クリップ回数）をロックフリーで取得します
    /// </summary>
    /// <returns>現在のシグナルパス＆DSPテレメトリ（未再生時は <see cref="AudioSignalPathInfo.Empty"/>）</returns>
    public AudioSignalPathInfo GetCurrentSignalPathInfo()
    {
        var baseInfo = Volatile.Read(ref _baseSignalPathInfo);
        var eq = Volatile.Read(ref _equalizer);
        if (eq is null)
        {
            return baseInfo;
        }

        return baseInfo with
        {
            LimiterGainReductionDb = eq.ConsumeLimiterGainReductionDb(),
            ClipCount = eq.ClipCount
        };
    }

    /// <summary>
    /// 再生中のオーディオ出力における 0 dBFS 超過クリップカウンタを 0 にリセットします
    /// </summary>
    public void ResetAudioClipCount()
    {
        Volatile.Read(ref _equalizer)?.ResetClipCount();
    }

    /// <summary>
    /// アンマネージドリソースおよびオーディオエンジンを解放します
    /// </summary>
    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// ストリーム末尾を検知するためのISampleProviderラッパークラス
/// </summary>
public class EndOfStreamProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private bool _endReached;

    /// <summary>
    /// ストリーム末尾到達時に発生するイベント
    /// </summary>
    public event Action? EndOfStream;

    /// <summary>
    /// EndOfStreamProviderを初期化します
    /// </summary>
    /// <param name="source">ラップ対象のサンプルプロバイダー</param>
    public EndOfStreamProvider(ISampleProvider source)
    {
        _source = source;
    }

    /// <summary>
    /// 波形フォーマット
    /// </summary>
    public WaveFormat WaveFormat => _source.WaveFormat;

    /// <summary>
    /// 音声サンプルデータを読み込みます
    /// </summary>
    /// <param name="buffer">読み込み先バッファ</param>
    /// <param name="offset">バッファ内の開始オフセット</param>
    /// <param name="count">読み込みサンプル数</param>
    /// <returns>実際に読み込まれたサンプル数</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        try
        {
            int read = _source.Read(buffer, offset, count);
            if (read == 0 && !_endReached)
            {
                _endReached = true;
                EndOfStream?.Invoke();
            }
            return read;
        }
        catch (System.Runtime.InteropServices.InvalidComObjectException)
        {
            return 0;
        }
        catch (ObjectDisposedException)
        {
            return 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
