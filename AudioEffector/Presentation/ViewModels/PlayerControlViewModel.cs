using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Collections;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.Views;
using Microsoft.Extensions.DependencyInjection;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 音声の再生・一時停止・停止・シーク・キュー管理・音量制御を担当する専門ViewModel。
/// 不正シーク防止機構および単一情報源（Single Source of Truth）を徹底し、安全な再生制御を提供します。
/// スペクトラムアナライザの計測・表示設定・永続化責務は <see cref="SpectrumAnalyzerViewModel"/> へ委譲し、
/// 再生状態変化およびトラック切替時のリセット通知のみを疎結合に連携します。
/// </summary>
public class PlayerControlViewModel : ViewModelBase, IDisposable,
    IHandle<TrackChangedEvent>,
    IHandle<PlaybackStateChangedEvent>,
    IHandle<VolumeChangedEvent>
{
    /// <summary>
    /// 右側再生リストに表示する最大スライディングウィンドウ件数
    /// </summary>
    public const int MaxPlaybackListWindowSize = IAudioService.AlbumQueueWindowSize;

    private const int MaxHistoryCount = 100;

    private readonly IAudioService _audioService;
    private readonly IEventBus _eventBus;
    private readonly ISettingsService _settingsService;
    private readonly AudioApplicationService _appAudioService;
    private readonly IToastService? _toastService;
    private readonly IDialogService _dialogService;
    private readonly IMetadataExtractor? _metadataExtractor;
    private readonly IFileSystemService _fileSystemService;
    private readonly bool _ownsSpectrumAnalyzer;

    // タイマーおよびシーク制御
    private readonly DispatcherTimer _timer;

    // キュー・履歴の固定コレクションインスタンス
    private readonly BulkObservableCollection<Track> _playQueue = new();
    private readonly BulkObservableCollection<Track> _userQueue = new();
    private readonly BulkObservableCollection<TrackItemViewModel> _userQueueItems = new();
    private readonly BulkObservableCollection<Track> _albumQueue = new();
    private readonly BulkObservableCollection<TrackItemViewModel> _albumQueueItems = new();
    private readonly BulkObservableCollection<Track> _playHistory = new();
    private readonly BulkObservableCollection<TrackItemViewModel> _playHistoryItems = new();
    private readonly BulkObservableCollection<Track> _playbackListTracks = new();
    private readonly BulkObservableCollection<TrackItemViewModel> _playbackListTrackItems = new();
    private readonly List<Track> _allPlaybackListTracks = new();

    private bool _isUpdatingProgressInternally;
    private bool _isDraggingProgress;

    // 状態フィールド
    private Track? _currentTrack;
    private bool _isPlaying;
    private bool _isPlaybackLoading;
    private double _progress;
    private float _volume = 0.5f;
    private bool _isMuted;
    private float _preMuteVolume = 1.0f;
    private bool _isShuffleEnabled;
    private bool _isAlbumRepeat;
    private int _repeatMode; // 0: None, 1: All, 2: One
    private string _currentTimeDisplay = "00:00";
    private string _totalTimeDisplay = "00:00";
    private ImageSource? _nowPlayingImage;
    private int _trackArtworkGeneration;

    // キュー・履歴関連状態フィールド
    private int _selectedQueueTabIndex;
    private int _playbackListWindowStartIndex;
    private bool _isPlaybackListSlidingWindow;
    private int _remainingUserQueueCount;
    private int _remainingAlbumQueueCount;
    private bool _isSyncingUserQueue;
    private bool _isSyncingAlbumQueue;
    private bool _isSyncingPlayHistory;
    private bool _isSyncingPlaybackListTracks;
    private Func<Track, TrackItemViewModel>? _trackItemResolver;
    private string _playbackListName = "No Album Selected";
    private string _playbackListSubtitle = string.Empty;
    private string _albumQueueSourceName = string.Empty;
    private bool _isMiniPlayerQueueOpen;
    private bool _disposed;

    #region 公開イベント

    /// <summary>
    /// 再生トラックが変更された際に発生するイベント
    /// </summary>
    public event Action<Track?>? TrackChanged;

    /// <summary>
    /// 再生状態（再生中/一時停止・停止）が変更された際に発生するイベント
    /// </summary>
    public event Action<bool>? PlaybackStateChanged;

    /// <summary>
    /// 再生準備中（楽曲ロード・出力デバイス初期化中）状態が変更された際に発生するイベント
    /// </summary>
    public event Action<bool>? PlaybackLoadingStateChanged;

    /// <summary>
    /// 外部ビュー（プレイリストやお気に入りなど）での再生要求を受け取るアクション
    /// </summary>
    public Func<Track, bool>? TrackPlayHandler { get; set; }

    /// <summary>
    /// お気に入り切り替え要求アクション
    /// </summary>
    public Action<Track>? FavoriteToggleRequested { get; set; }

    #endregion

    #region 公開プロパティ

    /// <summary>
    /// スペクトラムアナライザの計測・表示設定・永続化を担当する専門 ViewModel
    /// </summary>
    public SpectrumAnalyzerViewModel SpectrumAnalyzer { get; }

    /// <summary>
    /// 現在再生中のトラック
    /// </summary>
    public Track? CurrentTrack
    {
        get => _currentTrack;
        set
        {
            var previousTrack = _currentTrack;
            if (SetProperty(ref _currentTrack, value))
            {
                ClearPreviousTrackPlayingState(previousTrack, value);
                AdvancePlaybackListWindowForTrack(value);
                UpdateTrackDisplays(value);
                SyncTrackPlayingStates(value);
                TrackChanged?.Invoke(value);
            }
        }
    }

    /// <summary>
    /// 再生中フラグ
    /// </summary>
    public bool IsPlaying
    {
        get => _isPlaying;
        set
        {
            if (SetProperty(ref _isPlaying, value))
            {
                SpectrumAnalyzer.SetPlayingState(value);
                SyncTrackAudioPlayingState(value);
                PlaybackStateChanged?.Invoke(value);
            }
        }
    }

    /// <summary>
    /// 再生準備中（楽曲ロード・出力デバイス初期化中）フラグ
    /// </summary>
    public bool IsPlaybackLoading
    {
        get => _isPlaybackLoading;
        set
        {
            if (SetProperty(ref _isPlaybackLoading, value))
            {
                PlaybackLoadingStateChanged?.Invoke(value);
            }
        }
    }

    /// <summary>
    /// 現在の再生位置（進捗、0.0〜100.0）
    /// 内部タイマーからの更新中はシーク処理を実行しません（不正シーク排除）
    /// </summary>
    public double Progress
    {
        get => _progress;
        set
        {
            if (double.IsNaN(value))
            {
                return;
            }

            if (SetProperty(ref _progress, value))
            {
                // ドラッグ操作中は実シークを連打せず、経過時間表示のみリアルタイムプレビュー更新する
                if (_isDraggingProgress && !_isUpdatingProgressInternally)
                {
                    UpdatePreviewCurrentTimeDisplay(value);
                }
            }
        }
    }

    /// <summary>
    /// 既存互換用再生進捗位置（0.0〜1.0）
    /// </summary>
    public double Position
    {
        get => _progress / 100.0;
        set
        {
            if (value >= 0.0 && value <= 1.0)
            {
                Progress = value * 100.0;
            }
        }
    }

    /// <summary>
    /// シークバーがドラッグ操作中かどうか
    /// </summary>
    public bool IsDraggingProgress
    {
        get => _isDraggingProgress;
        set => SetProperty(ref _isDraggingProgress, value);
    }

    /// <summary>
    /// 音量値（0.0〜1.0）
    /// </summary>
    public float Volume
    {
        get => _volume;
        set
        {
            if (Math.Abs(_volume - value) > 0.0001f)
            {
                _volume = value;
                if (value > 0.0001f)
                {
                    _preMuteVolume = value;
                    if (_isMuted)
                    {
                        _isMuted = false;
                        OnPropertyChanged(nameof(IsMuted));
                    }
                }

                float clampedVolume = float.IsFinite(value)
                    ? Math.Clamp(value, Domain.ValueObjects.Volume.MIN_VOLUME, Domain.ValueObjects.Volume.MAX_VOLUME)
                    : 0.0f;
                _ = _appAudioService.SetVolumeAsync(Domain.ValueObjects.Volume.FromFloat(clampedVolume));
                OnPropertyChanged();
                OnPropertyChanged(nameof(VolumePercent));

                // 設定の永続化
                try
                {
                    SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithPlayback(p => p.WithVolume(value)));
                }
                catch
                {
                    // 設定保存失敗時は継続
                }
            }
        }
    }

    /// <summary>
    /// 音量のパーセント表示文字列（例: "50%"）
    /// </summary>
    public string VolumePercent => $"{(int)(Volume * 100)}%";

    /// <summary>
    /// ミュート状態
    /// </summary>
    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (SetProperty(ref _isMuted, value))
            {
                if (value)
                {
                    _preMuteVolume = _volume > 0 ? _volume : (_preMuteVolume > 0 ? _preMuteVolume : 1.0f);
                    _ = _appAudioService.SetMuteAsync(true);

                    if (Math.Abs(_volume - 0f) > 0.0001f)
                    {
                        _volume = 0f;
                        OnPropertyChanged(nameof(Volume));
                        OnPropertyChanged(nameof(VolumePercent));
                    }
                }
                else
                {
                    _ = _appAudioService.SetMuteAsync(false);

                    if (Math.Abs(_volume - _preMuteVolume) > 0.0001f)
                    {
                        _volume = _preMuteVolume;
                        OnPropertyChanged(nameof(Volume));
                        OnPropertyChanged(nameof(VolumePercent));
                    }
                }
            }
        }
    }

    private bool IsProbabilisticShuffleActive =>
        _isShuffleEnabled
        && (_appAudioService.ShuffleSettings ?? ShuffleSettings.Default).Mode == ShuffleMode.Probabilistic;

    /// <summary>
    /// シャッフル再生が有効かどうか
    /// </summary>
    public bool IsShuffleEnabled
    {
        get => _isShuffleEnabled;
        set
        {
            if (SetProperty(ref _isShuffleEnabled, value))
            {
                _appAudioService.SetShuffleEnabled(value);
                if (IsProbabilisticShuffleActive && !_isAlbumRepeat)
                {
                    _isAlbumRepeat = true;
                    _repeatMode = 1;
                    OnPropertyChanged(nameof(IsAlbumRepeat));
                    OnPropertyChanged(nameof(RepeatMode));
                }

                OnPropertyChanged(nameof(IsShuffle));
            }
        }
    }

    /// <summary>
    /// 既存互換用シャッフルフラグ
    /// </summary>
    public bool IsShuffle
    {
        get => IsShuffleEnabled;
        set => IsShuffleEnabled = value;
    }

    /// <summary>
    /// アルバムリピートモードが有効かどうか
    /// </summary>
    public bool IsAlbumRepeat
    {
        get => _isAlbumRepeat;
        set
        {
            bool effectiveValue = (!value && IsProbabilisticShuffleActive) ? true : value;
            if (SetProperty(ref _isAlbumRepeat, effectiveValue))
            {
                _appAudioService.SetRepeatEnabled(effectiveValue);
                _repeatMode = effectiveValue ? 1 : 0;
                OnPropertyChanged(nameof(RepeatMode));
            }
            else if (value != effectiveValue)
            {
                OnPropertyChanged(nameof(IsAlbumRepeat));
                OnPropertyChanged(nameof(RepeatMode));
            }
        }
    }

    /// <summary>
    /// リピートモード（0: なし, 1: 全曲, 2: 1曲）
    /// </summary>
    public int RepeatMode
    {
        get => _repeatMode;
        set
        {
            int effectiveMode = (value == 0 && IsProbabilisticShuffleActive) ? 1 : value;
            if (SetProperty(ref _repeatMode, effectiveMode))
            {
                IsAlbumRepeat = effectiveMode > 0;
            }
            else if (value != effectiveMode)
            {
                OnPropertyChanged(nameof(RepeatMode));
            }
        }
    }

    /// <summary>
    /// 現在の再生時間表示文字列（"mm:ss"）
    /// </summary>
    public string CurrentTimeDisplay
    {
        get => _currentTimeDisplay;
        set
        {
            if (SetProperty(ref _currentTimeDisplay, value))
            {
                OnPropertyChanged(nameof(CurrentTime));
            }
        }
    }

    /// <summary>
    /// 総再生時間表示文字列（"mm:ss"）
    /// </summary>
    public string TotalTimeDisplay
    {
        get => _totalTimeDisplay;
        set
        {
            if (SetProperty(ref _totalTimeDisplay, value))
            {
                OnPropertyChanged(nameof(TotalTime));
            }
        }
    }

    /// <summary>
    /// 既存互換用現在の再生時間文字列
    /// </summary>
    public string CurrentTime
    {
        get => _currentTimeDisplay;
        set => CurrentTimeDisplay = value;
    }

    /// <summary>
    /// 既存互換用総再生時間文字列
    /// </summary>
    public string TotalTime
    {
        get => _totalTimeDisplay;
        set => TotalTimeDisplay = value;
    }

    /// <summary>
    /// 現在再生中のアルバムアート画像
    /// </summary>
    public ImageSource? NowPlayingImage
    {
        get => _nowPlayingImage;
        set
        {
            if (SetProperty(ref _nowPlayingImage, value))
            {
                OnPropertyChanged(nameof(MiniPlayerAlbumArtImage));
            }
        }
    }

    /// <summary>
    /// ミニプレイヤー表示用の現在再生中トラックの実アルバムアート画像を取得します（未再生・未設定時は null）
    /// </summary>
    public ImageSource? MiniPlayerAlbumArtImage => _nowPlayingImage;

    #endregion

    #region 再生キュー関連プロパティ

    /// <summary>
    /// 実際の再生予定キュー（固定 <see cref="BulkObservableCollection{T}"/> インスタンスを流用し差分同期）
    /// </summary>
    public ObservableCollection<Track> PlayQueue
    {
        get => _playQueue;
        set
        {
            var next = value is IReadOnlyList<Track> list ? list : value?.ToList() ?? [];
            SyncCollectionIncrementally(_playQueue, next, IsSameTrack);
            OnPropertyChanged(nameof(TotalPlayQueueCount));
            SyncTrackPlayingStates(CurrentTrack);
        }
    }

    /// <summary>
    /// ユーザーが手動で追加した予約キュー（最大 100 件スライディングウィンドウ・固定インスタンス）
    /// </summary>
    public ObservableCollection<Track> UserQueue
    {
        get => _userQueue;
        set
        {
            var next = value is IReadOnlyList<Track> list ? list : value?.ToList() ?? [];
            SyncUserQueueCore(next, next.Count);
        }
    }

    /// <summary>
    /// ユーザーが手動で追加した予約キューの表示用 ViewModel コレクション
    /// </summary>
    public ObservableCollection<TrackItemViewModel> UserQueueItems => _userQueueItems;

    /// <summary>
    /// 予約キューの実際の残り総曲数（ウィンドウ上限 100 ではなく未補充バックログを含む総数）
    /// </summary>
    public int RemainingUserQueueCount
    {
        get => _remainingUserQueueCount;
        private set
        {
            int normalized = Math.Max(0, value);
            if (SetProperty(ref _remainingUserQueueCount, normalized))
            {
                OnPropertyChanged(nameof(UserQueueCountText));
                OnPropertyChanged(nameof(TotalPlayQueueCount));
            }
        }
    }

    /// <summary>
    /// アルバムから引き続いて再生される予定のキュー（最大 100 件スライディングウィンドウ・固定インスタンス）
    /// </summary>
    public ObservableCollection<Track> AlbumQueue
    {
        get => _albumQueue;
        set
        {
            var next = value is IReadOnlyList<Track> list ? list : value?.ToList() ?? [];
            SyncAlbumQueueCore(next, next.Count);
        }
    }

    /// <summary>
    /// アルバムから引き続いて再生される予定のキューの表示用 ViewModel コレクション
    /// </summary>
    public ObservableCollection<TrackItemViewModel> AlbumQueueItems => _albumQueueItems;

    /// <summary>
    /// アルバム残り曲キューの実際の残り総曲数（ウィンドウ上限 100 ではなく未補充バックログを含む総数）
    /// </summary>
    public int RemainingAlbumQueueCount
    {
        get => _remainingAlbumQueueCount;
        private set
        {
            int normalized = Math.Max(0, value);
            if (SetProperty(ref _remainingAlbumQueueCount, normalized))
            {
                OnPropertyChanged(nameof(AlbumQueueCountText));
                OnPropertyChanged(nameof(TotalPlayQueueCount));
            }
        }
    }

    /// <summary>
    /// 再生キュー全体の残り総曲数（予約キュー残り総曲数＋アルバム残り総曲数）
    /// </summary>
    public int TotalPlayQueueCount => Math.Max(_playQueue.Count, _remainingUserQueueCount + _remainingAlbumQueueCount);

    /// <summary>
    /// 予約キューが存在するかどうか
    /// </summary>
    public bool HasUserQueue => _userQueue.Count > 0;

    /// <summary>
    /// アルバムキューが存在するかどうか
    /// </summary>
    public bool HasAlbumQueue => _albumQueue.Count > 0;

    /// <summary>
    /// 予約キュー曲数表示テキスト（ウィンドウ上限ではなく実際の残り総曲数を表示）
    /// </summary>
    public string UserQueueCountText => $"{RemainingUserQueueCount} tracks";

    /// <summary>
    /// アルバム残り曲キューの生成元リスト名（右ペイン表示の <see cref="PlaybackListName"/> とは独立して保持）
    /// </summary>
    public string AlbumQueueSourceName
    {
        get => _albumQueueSourceName;
        private set
        {
            if (SetProperty(ref _albumQueueSourceName, value))
            {
                OnPropertyChanged(nameof(AlbumQueueTitle));
            }
        }
    }

    /// <summary>
    /// アルバムキュータイトル
    /// </summary>
    public string AlbumQueueTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(AlbumQueueSourceName) && AlbumQueueSourceName != "No Album Selected")
            {
                return $"次のアルバムから: {AlbumQueueSourceName}";
            }

            var fallbackAlbum = _albumQueue.FirstOrDefault()?.Album;
            if (!string.IsNullOrWhiteSpace(fallbackAlbum) && fallbackAlbum != "No Album Selected")
            {
                return $"次のアルバムから: {fallbackAlbum}";
            }

            return "アルバムの残り曲";
        }
    }

    /// <summary>
    /// アルバムキュー曲数表示テキスト（ウィンドウ上限ではなく実際の残り総曲数を表示）
    /// </summary>
    public string AlbumQueueCountText => $"{RemainingAlbumQueueCount} tracks";

    /// <summary>
    /// 再生終了した楽曲の履歴コレクション（直近100件、最新が先頭・固定インスタンス）
    /// </summary>
    public ObservableCollection<Track> PlayHistory
    {
        get => _playHistory;
        set
        {
            var next = value is IReadOnlyList<Track> list ? list : value?.ToList() ?? [];
            SyncPlayHistoryCore(next);
        }
    }

    /// <summary>
    /// 再生終了した楽曲の履歴表示用 ViewModel コレクション（直近100件、最新が先頭）
    /// </summary>
    public ObservableCollection<TrackItemViewModel> PlayHistoryItems => _playHistoryItems;

    /// <summary>
    /// 再生キューパネルで選択されているタブのインデックス（0: 再生リスト, 1: 履歴）
    /// </summary>
    public int SelectedQueueTabIndex
    {
        get => _selectedQueueTabIndex;
        set => SetProperty(ref _selectedQueueTabIndex, value);
    }

    /// <summary>
    /// 再生リストの名称（アルバム名やプレイリスト名）
    /// </summary>
    public string PlaybackListName
    {
        get => _playbackListName;
        set => SetProperty(ref _playbackListName, value);
    }

    /// <summary>
    /// 再生リストのサブタイトル（アーティスト名など）
    /// </summary>
    public string PlaybackListSubtitle
    {
        get => _playbackListSubtitle;
        set => SetProperty(ref _playbackListSubtitle, value);
    }

    /// <summary>
    /// 共有 <see cref="TrackItemViewModel"/> を解決するリゾルバ（通常は <see cref="LibraryViewModel.GetOrCreateTrackItem"/>）
    /// </summary>
    public Func<Track, TrackItemViewModel>? TrackItemResolver
    {
        get => _trackItemResolver;
        set
        {
            _trackItemResolver = value;
            RebuildPlaybackListTrackItems();
            RebuildUserQueueItems();
            RebuildAlbumQueueItems();
            RebuildPlayHistoryItems();
        }
    }

    /// <summary>
    /// 現在画面右ペインに表示されているトラックのコレクション（最大 <see cref="MaxPlaybackListWindowSize"/> 曲・固定インスタンス）
    /// </summary>
    public ObservableCollection<Track> PlaybackListTracks
    {
        get => _playbackListTracks;
        set
        {
            var next = value is IReadOnlyList<Track> list ? list : value?.ToList() ?? [];
            ApplyPlaybackListSource(next, startTrack: null);
            SyncTrackPlayingStates(_currentTrack);
        }
    }

    /// <summary>
    /// 現在画面右ペインに表示されているトラックの表示用 ViewModel コレクション（最大 <see cref="MaxPlaybackListWindowSize"/> 曲・固定インスタンス）
    /// </summary>
    public ObservableCollection<TrackItemViewModel> PlaybackListTrackItems => _playbackListTrackItems;

    /// <summary>
    /// 右側再生リストの実際の残り総曲数（ウィンドウ上限 100 ではなく未補充バックログを含む総数）
    /// </summary>
    public int TotalPlaybackListCount => Math.Max(0, _allPlaybackListTracks.Count - _playbackListWindowStartIndex);

    /// <summary>
    /// スナップショット比較による共通差分反映ヘルパー。
    /// 単一要素の追加・削除・移動・シフト（先頭／任意1件削除＋末尾1件補充）を差分通知として反映し、
    /// それ以外の全体変更は <see cref="BulkObservableCollection{T}.ReplaceAll"/> へ安全にフォールバックします。
    /// </summary>
    /// <typeparam name="T">要素の型</typeparam>
    /// <param name="target">同期対象の <see cref="BulkObservableCollection{T}"/></param>
    /// <param name="next">反映目標のスナップショット</param>
    /// <param name="equals">要素の等価判定関数（省略時は既定比較子）</param>
    internal static void SyncCollectionIncrementally<T>(
        BulkObservableCollection<T> target,
        IReadOnlyList<T> next,
        Func<T, T, bool>? equals = null)
    {
        target.SyncIncrementally(next, equals);
    }

    private void SyncUserQueueCore(IReadOnlyList<Track> next, int remainingCount)
    {
        _isSyncingUserQueue = true;
        try
        {
            SyncCollectionIncrementally(_userQueue, next, IsSameTrack);
        }
        finally
        {
            _isSyncingUserQueue = false;
        }

        SyncTrackItemCollection(_userQueueItems, _userQueue);
        RemainingUserQueueCount = Math.Max(_userQueue.Count, remainingCount);
        OnPropertyChanged(nameof(HasUserQueue));
        OnPropertyChanged(nameof(UserQueueCountText));
        OnPropertyChanged(nameof(TotalPlayQueueCount));
    }

    private void SyncAlbumQueueCore(IReadOnlyList<Track> next, int remainingCount)
    {
        _isSyncingAlbumQueue = true;
        try
        {
            SyncCollectionIncrementally(_albumQueue, next, IsSameTrack);
        }
        finally
        {
            _isSyncingAlbumQueue = false;
        }

        SyncTrackItemCollection(_albumQueueItems, _albumQueue);
        RemainingAlbumQueueCount = Math.Max(_albumQueue.Count, remainingCount);
        OnPropertyChanged(nameof(HasAlbumQueue));
        OnPropertyChanged(nameof(AlbumQueueCountText));
        OnPropertyChanged(nameof(AlbumQueueTitle));
        OnPropertyChanged(nameof(TotalPlayQueueCount));
    }

    private void SyncPlayHistoryCore(IReadOnlyList<Track> next)
    {
        _isSyncingPlayHistory = true;
        try
        {
            SyncCollectionIncrementally(_playHistory, next, IsSameTrack);
        }
        finally
        {
            _isSyncingPlayHistory = false;
        }

        SyncTrackItemCollection(_playHistoryItems, _playHistory);
    }

    private void ApplyPlaybackListSource(IReadOnlyList<Track> tracks, Track? startTrack)
    {
        _allPlaybackListTracks.Clear();
        for (int i = 0; i < tracks.Count; i++)
        {
            if (tracks[i] != null)
            {
                _allPlaybackListTracks.Add(tracks[i]);
            }
        }

        _isPlaybackListSlidingWindow = _allPlaybackListTracks.Count > MaxPlaybackListWindowSize;
        _playbackListWindowStartIndex = 0;

        if (_isPlaybackListSlidingWindow && startTrack != null)
        {
            int startIndex = FindTrackIndex(_allPlaybackListTracks, startTrack);
            if (startIndex >= 0)
            {
                _playbackListWindowStartIndex = startIndex;
            }
        }

        SyncPlaybackListWindow();
    }

    private void SyncPlaybackListWindow()
    {
        if (_allPlaybackListTracks.Count == 0)
        {
            _playbackListWindowStartIndex = 0;
            _isPlaybackListSlidingWindow = false;
        }
        else if (_playbackListWindowStartIndex >= _allPlaybackListTracks.Count)
        {
            _playbackListWindowStartIndex = Math.Max(0, _allPlaybackListTracks.Count - 1);
        }

        int remaining = Math.Max(0, _allPlaybackListTracks.Count - _playbackListWindowStartIndex);
        int windowCount = Math.Min(MaxPlaybackListWindowSize, remaining);
        var windowTracks = new List<Track>(windowCount);
        for (int i = 0; i < windowCount; i++)
        {
            windowTracks.Add(_allPlaybackListTracks[_playbackListWindowStartIndex + i]);
        }

        _isSyncingPlaybackListTracks = true;
        try
        {
            SyncCollectionIncrementally(_playbackListTracks, windowTracks, IsSameTrack);
        }
        finally
        {
            _isSyncingPlaybackListTracks = false;
        }

        SyncTrackItemCollection(_playbackListTrackItems, _playbackListTracks);
        UpdatePlaybackListDisplayNumbers();
        OnPropertyChanged(nameof(TotalPlaybackListCount));
        OnPropertyChanged(nameof(PlaybackListTracksCountText));
    }

    private void ClearPreviousTrackPlayingState(Track? previousTrack, Track? nextTrack)
    {
        if (previousTrack == null || IsSameTrack(previousTrack, nextTrack))
        {
            return;
        }

        if (_trackItemResolver != null)
        {
            var previousSharedItem = _trackItemResolver(previousTrack);
            if (previousSharedItem.IsPlaying)
            {
                previousSharedItem.SetPlaying(false);
            }
        }

        for (int i = 0; i < _playbackListTrackItems.Count; i++)
        {
            var item = _playbackListTrackItems[i];
            if (item != null && IsSameTrack(item.Model, previousTrack) && item.IsPlaying)
            {
                item.SetPlaying(false);
            }
        }
    }

    private void AdvancePlaybackListWindowForTrack(Track? track)
    {
        if (!_isPlaybackListSlidingWindow || track == null || _allPlaybackListTracks.Count == 0)
        {
            return;
        }

        int trackIndex = FindTrackIndex(_allPlaybackListTracks, track, _playbackListWindowStartIndex);
        if (trackIndex < 0)
        {
            trackIndex = FindTrackIndex(_allPlaybackListTracks, track, 0);
        }

        if (trackIndex >= 0 && trackIndex != _playbackListWindowStartIndex)
        {
            _playbackListWindowStartIndex = trackIndex;
            SyncPlaybackListWindow();
        }
    }

    private void UpdatePlaybackListDisplayNumbers()
    {
        for (int i = 0; i < _playbackListTrackItems.Count; i++)
        {
            _playbackListTrackItems[i]?.SetPlaybackListNumber(_playbackListWindowStartIndex + i + 1);
        }
    }

    private static int FindTrackIndex(List<Track> source, Track target, int startIndex = 0)
    {
        int clampedStart = Math.Clamp(startIndex, 0, source.Count);
        for (int i = clampedStart; i < source.Count; i++)
        {
            if (IsSameTrack(source[i], target))
            {
                return i;
            }
        }

        return -1;
    }

    private void RebuildPlaybackListTrackItems()
    {
        _playbackListTrackItems.ReplaceAll(BuildTrackItemList(_playbackListTracks));
        UpdatePlaybackListDisplayNumbers();
    }

    private void RebuildUserQueueItems()
    {
        _userQueueItems.ReplaceAll(BuildTrackItemList(_userQueue));
    }

    private void RebuildAlbumQueueItems()
    {
        _albumQueueItems.ReplaceAll(BuildTrackItemList(_albumQueue));
    }

    private void RebuildPlayHistoryItems()
    {
        _playHistoryItems.ReplaceAll(BuildTrackItemList(_playHistory));
    }

    private void SyncTrackItemCollection(BulkObservableCollection<TrackItemViewModel> target, IReadOnlyList<Track> source)
    {
        var nextItems = BuildTrackItemList(source);
        SyncCollectionIncrementally(target, nextItems, IsSameTrackItem);
    }

    private List<TrackItemViewModel> BuildTrackItemList(IReadOnlyList<Track> source)
    {
        if (source.Count == 0)
        {
            return [];
        }

        var items = new List<TrackItemViewModel>(source.Count);
        for (int i = 0; i < source.Count; i++)
        {
            var track = source[i];
            if (track != null)
            {
                items.Add(ResolveTrackItem(track));
            }
        }

        return items;
    }

    private static bool IsSameTrackItem(TrackItemViewModel? a, TrackItemViewModel? b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a == null || b == null)
        {
            return false;
        }

        return IsSameTrack(a.Model, b.Model);
    }

    private void OnUserQueueCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_isSyncingUserQueue)
        {
            return;
        }

        SyncTrackItemCollection(_userQueueItems, _userQueue);
        RemainingUserQueueCount = _userQueue.Count;
        OnPropertyChanged(nameof(HasUserQueue));
        OnPropertyChanged(nameof(UserQueueCountText));
        OnPropertyChanged(nameof(TotalPlayQueueCount));
    }

    private void OnAlbumQueueCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_isSyncingAlbumQueue)
        {
            return;
        }

        SyncTrackItemCollection(_albumQueueItems, _albumQueue);
        RemainingAlbumQueueCount = _albumQueue.Count;
        OnPropertyChanged(nameof(HasAlbumQueue));
        OnPropertyChanged(nameof(AlbumQueueCountText));
        OnPropertyChanged(nameof(AlbumQueueTitle));
        OnPropertyChanged(nameof(TotalPlayQueueCount));
    }

    private void OnPlayHistoryCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_isSyncingPlayHistory)
        {
            return;
        }

        SyncTrackItemCollection(_playHistoryItems, _playHistory);
    }

    private void OnPlaybackListTracksCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_isSyncingPlaybackListTracks)
        {
            return;
        }

        // 外部（ライブラリ削除等）から直接 PlaybackListTracks.Remove(...) された場合もバックログと自動補充を連動する
        if (e.Action == NotifyCollectionChangedAction.Remove && e.OldItems != null)
        {
            foreach (var item in e.OldItems)
            {
                if (item is Track removed)
                {
                    int index = FindTrackIndex(_allPlaybackListTracks, removed, _playbackListWindowStartIndex);
                    if (index < 0)
                    {
                        index = FindTrackIndex(_allPlaybackListTracks, removed, 0);
                    }

                    if (index >= 0)
                    {
                        _allPlaybackListTracks.RemoveAt(index);
                        if (index < _playbackListWindowStartIndex)
                        {
                            _playbackListWindowStartIndex = Math.Max(0, _playbackListWindowStartIndex - 1);
                        }
                    }
                }
            }

            SyncPlaybackListWindow();
            return;
        }

        if (e.Action == NotifyCollectionChangedAction.Reset && _playbackListTracks.Count == 0)
        {
            _allPlaybackListTracks.Clear();
            _playbackListWindowStartIndex = 0;
            _isPlaybackListSlidingWindow = false;
            SyncTrackItemCollection(_playbackListTrackItems, _playbackListTracks);
            OnPropertyChanged(nameof(TotalPlaybackListCount));
            OnPropertyChanged(nameof(PlaybackListTracksCountText));
            return;
        }

        ApplyPlaybackListSource(_playbackListTracks.ToList(), startTrack: null);
    }

    private TrackItemViewModel ResolveTrackItem(Track track) =>
        _trackItemResolver?.Invoke(track) ?? new TrackItemViewModel(track);

    /// <summary>
    /// トラックリストの総曲数表示文字列（ウィンドウ上限ではなく実際の残り総曲数を表示）
    /// </summary>
    public string PlaybackListTracksCountText
    {
        get
        {
            int count = TotalPlaybackListCount;
            return count == 1 ? "Tracklist (1 track)" : $"Tracklist ({count} tracks)";
        }
    }

    #endregion

    #region コマンド

    /// <summary>
    /// 再生/一時停止トグルコマンド
    /// </summary>
    public ICommand TogglePlayPauseCommand { get; }

    /// <summary>
    /// 停止コマンド
    /// </summary>
    public ICommand StopCommand { get; }

    /// <summary>
    /// 次曲コマンド
    /// </summary>
    public ICommand NextCommand { get; }

    /// <summary>
    /// 前曲コマンド
    /// </summary>
    public ICommand PreviousCommand { get; }

    /// <summary>
    /// シャッフルトグルコマンド
    /// </summary>
    public ICommand ToggleShuffleCommand { get; }

    /// <summary>
    /// リピートトグルコマンド
    /// </summary>
    public ICommand ToggleRepeatCommand { get; }

    /// <summary>
    /// ミュート切り替えコマンド
    /// </summary>
    public ICommand ToggleMuteCommand { get; }

    /// <summary>
    /// 音量増加コマンド
    /// </summary>
    public ICommand IncreaseVolumeCommand { get; }

    /// <summary>
    /// 音量減少コマンド
    /// </summary>
    public ICommand DecreaseVolumeCommand { get; }

    /// <summary>
    /// トラック再生コマンド
    /// </summary>
    public ICommand PlayTrackCommand { get; }

    /// <summary>
    /// 次に再生コマンド
    /// </summary>
    public ICommand PlayNextCommand { get; }

    /// <summary>
    /// キューに追加コマンド
    /// </summary>
    public ICommand EnqueueTrackCommand { get; }

    /// <summary>
    /// キューから再生コマンド
    /// </summary>
    public ICommand PlayFromQueueCommand { get; }

    /// <summary>
    /// ミニプレイヤーの連結再生キューが開いているかどうか
    /// </summary>
    public bool IsMiniPlayerQueueOpen
    {
        get => _isMiniPlayerQueueOpen;
        set => SetProperty(ref _isMiniPlayerQueueOpen, value);
    }

    /// <summary>
    /// ミニプレイヤーの連結再生キュー開閉を切り替えるコマンド
    /// </summary>
    public ICommand ToggleMiniPlayerQueueCommand { get; }

    /// <summary>
    /// ミニプレイヤーの連結再生キューを閉じるコマンド
    /// </summary>
    public ICommand CloseMiniPlayerQueueCommand { get; }

    /// <summary>
    /// キューからトラックを削除するコマンド
    /// </summary>
    public ICommand RemoveFromQueueCommand { get; }

    /// <summary>
    /// キューを全クリアするコマンド
    /// </summary>
    public ICommand ClearQueueCommand { get; }

    /// <summary>
    /// 予約キューのみを全クリアするコマンド
    /// </summary>
    public ICommand ClearUserQueueCommand { get; }

    /// <summary>
    /// 最後に再生コマンド（旧: キューに追加）
    /// </summary>
    public ICommand PlayLastCommand { get; }

    /// <summary>
    /// 再生履歴を全クリアするコマンド
    /// </summary>
    public ICommand ClearHistoryCommand { get; }

    /// <summary>
    /// 指定されたトラックを履歴から削除するコマンド
    /// </summary>
    public ICommand RemoveFromHistoryCommand { get; }

    /// <summary>
    /// 履歴からトラックを即時再生するコマンド
    /// </summary>
    public ICommand PlayFromHistoryCommand { get; }

    /// <summary>
    /// 選択中のタブ（再生リストまたは履歴）に応じた全クリアを実行するコマンド
    /// </summary>
    public ICommand ClearCurrentTabCommand { get; }

    /// <summary>
    /// 再生キューのタブ（0: 再生リスト, 1: 履歴）を選択するコマンド
    /// </summary>
    public ICommand SelectQueueTabCommand { get; }

    #endregion

    /// <summary>
    /// PlayerControlViewModelを初期化します
    /// </summary>
    /// <param name="audioService">オーディオ再生サービス</param>
    /// <param name="audioEngine">オーディオ再生エンジン</param>
    /// <param name="eventBus">イベントバス</param>
    /// <param name="settingsService">設定サービス</param>
    /// <param name="appAudioService">アプリケーションオーディオサービス（オプション）</param>
    /// <param name="spectrumAnalyzer">スペクトラムアナライザ ViewModel（オプション）</param>
    /// <param name="toastService">トースト通知サービス（オプション）</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（オプション）</param>
    /// <param name="metadataExtractor">メタデータ・カバーアート抽出器（オプション）</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス（オプション）</param>
    /// <param name="uiSettingsService">UI 設定サービス（オプション）</param>
    public PlayerControlViewModel(
        IAudioService audioService,
        IAudioEngine audioEngine,
        IEventBus eventBus,
        ISettingsService settingsService,
        AudioApplicationService? appAudioService = null,
        SpectrumAnalyzerViewModel? spectrumAnalyzer = null,
        IToastService? toastService = null,
        IDialogService? dialogService = null,
        IMetadataExtractor? metadataExtractor = null,
        IFileSystemService? fileSystemService = null,
        IUiSettingsService? uiSettingsService = null)
    {
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        ArgumentNullException.ThrowIfNull(audioEngine);
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _appAudioService = appAudioService ?? AudioApplicationServiceFactory.CreateForAudioService(_audioService, _eventBus);
        if (spectrumAnalyzer != null)
        {
            SpectrumAnalyzer = spectrumAnalyzer;
            _ownsSpectrumAnalyzer = false;
        }
        else
        {
            IUiSettingsService resolvedUiSettings = uiSettingsService
                ?? App.ServiceProvider?.GetService<IUiSettingsService>()
                ?? new InMemoryUiSettingsService();
            SpectrumAnalyzer = new SpectrumAnalyzerViewModel(audioService, audioEngine, resolvedUiSettings);
            _ownsSpectrumAnalyzer = true;
        }
        _toastService = toastService ?? App.ServiceProvider?.GetService<IToastService>();
        _dialogService = dialogService
            ?? App.ServiceProvider?.GetService<IDialogService>()
            ?? new DialogService();
        _metadataExtractor = metadataExtractor ?? App.ServiceProvider?.GetService<IMetadataExtractor>();
        _fileSystemService = fileSystemService
            ?? App.ServiceProvider?.GetService<IFileSystemService>()
            ?? DefaultFileSystemService.Instance;

        // コマンド初期化
        TogglePlayPauseCommand = new RelayCommand(_ => TogglePlayPause());
        StopCommand = new RelayCommand(_ => Stop());
        NextCommand = new RelayCommand(_ => Next());
        PreviousCommand = new RelayCommand(_ => Previous());
        ToggleShuffleCommand = new RelayCommand(_ => ToggleShuffle());
        ToggleRepeatCommand = new RelayCommand(_ => ToggleRepeat());
        ToggleMuteCommand = new RelayCommand(_ => ToggleMute());
        IncreaseVolumeCommand = new RelayCommand(_ => IncreaseVolume());
        DecreaseVolumeCommand = new RelayCommand(_ => DecreaseVolume());
        PlayTrackCommand = new RelayCommand(o => PlayTrack(o), CanPlayOrEnqueueTrack);
        PlayNextCommand = new RelayCommand(o => PlayNext(o), CanPlayOrEnqueueTrack);
        EnqueueTrackCommand = new RelayCommand(o => EnqueueTrack(o), CanPlayOrEnqueueTrack);
        PlayFromQueueCommand = new RelayCommand(o => PlayFromQueue(o));
        ToggleMiniPlayerQueueCommand = new RelayCommand(_ => IsMiniPlayerQueueOpen = !IsMiniPlayerQueueOpen);
        CloseMiniPlayerQueueCommand = new RelayCommand(_ => IsMiniPlayerQueueOpen = false);
        RemoveFromQueueCommand = new RelayCommand(o => RemoveFromQueue(o));
        ClearQueueCommand = new RelayCommand(_ => ClearQueueWithConfirmation());
        ClearUserQueueCommand = new RelayCommand(_ => ClearUserQueue());
        PlayLastCommand = new RelayCommand(o => EnqueueTrack(o), CanPlayOrEnqueueTrack);
        ClearHistoryCommand = new RelayCommand(_ => ClearHistory());
        RemoveFromHistoryCommand = new RelayCommand(o => RemoveFromHistory(o));
        PlayFromHistoryCommand = new RelayCommand(o => PlayFromHistory(o));
        ClearCurrentTabCommand = new RelayCommand(_ => ClearCurrentTabWithConfirmation());
        SelectQueueTabCommand = new RelayCommand(p =>
        {
            if (p != null && int.TryParse(p.ToString(), out int index))
            {
                SelectedQueueTabIndex = index;
            }
        });

        // イベント購読登録
        _userQueue.CollectionChanged += OnUserQueueCollectionChanged;
        _albumQueue.CollectionChanged += OnAlbumQueueCollectionChanged;
        _playHistory.CollectionChanged += OnPlayHistoryCollectionChanged;
        _playbackListTracks.CollectionChanged += OnPlaybackListTracksCollectionChanged;
        _eventBus.Subscribe<TrackChangedEvent>(HandleAsync);
        _eventBus.Subscribe<PlaybackStateChangedEvent>(HandleAsync);
        _eventBus.Subscribe<VolumeChangedEvent>(HandleAsync);

        _audioService.TrackChanged += OnAudioServiceTrackChanged;
        _audioService.PlaybackStateChanged += OnAudioServicePlaybackStateChanged;
        _audioService.PlaybackLoadingStateChanged += OnAudioServicePlaybackLoadingStateChanged;
        _audioService.PlaylistChanged += OnAudioServicePlaylistChanged;
        _audioService.VolumeChanged += OnAudioServiceVolumeChanged;
        _audioService.MutedChanged += OnAudioServiceMutedChanged;
        _audioService.PositionChanged += OnAudioServicePositionChanged;
        _audioService.ShuffleChanged += OnAudioServiceShuffleChanged;
        _audioService.RepeatChanged += OnAudioServiceRepeatChanged;
        _audioService.QueueSourceNameChanged += OnAudioServiceQueueSourceNameChanged;
        _audioService.TrackPlaybackEnded += OnAudioServiceTrackPlaybackEnded;
        _audioService.OutputFallbackOccurred += OnAudioServiceOutputFallbackOccurred;

        // 設定の反映
        try
        {
            var settings = SettingsSyncRunner.LoadSettings(_settingsService);
            float initialVolume = settings.Playback.Volume.Value;
            _volume = initialVolume;
            _preMuteVolume = initialVolume > 0.0001f ? initialVolume : 1.0f;
            float clampedInitial = float.IsFinite(initialVolume)
                ? Math.Clamp(initialVolume, Domain.ValueObjects.Volume.MIN_VOLUME, Domain.ValueObjects.Volume.MAX_VOLUME)
                : 0.5f;
            _ = _appAudioService.SetVolumeAsync(Domain.ValueObjects.Volume.FromFloat(clampedInitial));
        }
        catch
        {
            _volume = 0.5f;
            _preMuteVolume = 0.5f;
        }

        _isMuted = _audioService.IsMuted;
        _isPlaybackLoading = _audioService.IsPlaybackLoading;

        // 定期タイマーの初期化（500ms）
        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _timer.Tick += OnTimerTick;
        _timer.Start();
    }

    #region 再生リスト一括設定

    /// <summary>
    /// 再生リスト（トラックコレクション、名称、サブタイトル）を一括設定します
    /// </summary>
    /// <param name="tracks">設定するトラックコレクション</param>
    /// <param name="name">再生リスト名</param>
    /// <param name="subtitle">サブタイトル</param>
    /// <param name="updateAudioService">AudioServiceへプレイリストを設定するかどうか（呼び出し元で既に設定済みの場合はfalse）</param>
    /// <param name="startTrack">最初に再生対象とするトラック（省略可）</param>
    public void SetPlaybackList(IEnumerable<Track> tracks, string name, string subtitle, bool updateAudioService = true, Track? startTrack = null)
    {
        var trackList = tracks is List<Track> existingList ? existingList : tracks.ToList();
        PlaybackListName = name;
        PlaybackListSubtitle = subtitle;
        AlbumQueueSourceName = name ?? string.Empty;
        ApplyPlaybackListSource(trackList, startTrack);
        if (updateAudioService)
        {
            _audioService.SetPlaylist(trackList, startTrack);
        }
        SyncTrackPlayingStates(_currentTrack);
    }

    /// <summary>
    /// 右側再生リスト（バックログ含む）から指定トラックを削除し、必要に応じて末尾へ自動補充します
    /// </summary>
    /// <param name="track">削除対象のトラック</param>
    public void RemoveTrackFromPlaybackList(Track? track)
    {
        if (track == null || _allPlaybackListTracks.Count == 0)
        {
            return;
        }

        int index = FindTrackIndex(_allPlaybackListTracks, track, _playbackListWindowStartIndex);
        if (index < 0)
        {
            index = FindTrackIndex(_allPlaybackListTracks, track, 0);
        }

        if (index < 0)
        {
            return;
        }

        _allPlaybackListTracks.RemoveAt(index);
        if (index < _playbackListWindowStartIndex)
        {
            _playbackListWindowStartIndex = Math.Max(0, _playbackListWindowStartIndex - 1);
        }

        SyncPlaybackListWindow();
        SyncTrackPlayingStates(_currentTrack);
    }

    /// <summary>
    /// 右側再生リストおよび未表示バックログをすべてクリアします（コレクションインスタンス参照は維持）
    /// </summary>
    public void ClearPlaybackList()
    {
        _allPlaybackListTracks.Clear();
        _playbackListWindowStartIndex = 0;
        _isPlaybackListSlidingWindow = false;
        SyncPlaybackListWindow();
        PlaybackListName = "No Album Selected";
        PlaybackListSubtitle = string.Empty;
        AlbumQueueSourceName = string.Empty;
    }

    /// <summary>
    /// 指定トラックが右側再生リスト（未表示バックログ含む）に含まれているかどうかを判定します
    /// </summary>
    /// <param name="track">判定対象のトラック</param>
    /// <returns>含まれている場合は <see langword="true"/></returns>
    public bool ContainsInPlaybackList(Track? track)
    {
        if (track == null || _allPlaybackListTracks.Count == 0)
        {
            return false;
        }

        return FindTrackIndex(_allPlaybackListTracks, track, 0) >= 0;
    }

    #endregion

    #region 再生制御ロジック

    /// <summary>
    /// 再生と一時停止を切り替えます
    /// </summary>
    public void TogglePlayPause()
    {
        _ = _appAudioService.TogglePlayPauseAsync();
    }

    /// <summary>
    /// 再生を停止します
    /// </summary>
    public void Stop()
    {
        _ = _appAudioService.StopAsync();
    }

    /// <summary>
    /// 次の曲を再生します
    /// </summary>
    public void Next()
    {
        _ = _appAudioService.NextTrackAsync();
    }

    /// <summary>
    /// 前の曲を再生します
    /// </summary>
    public void Previous()
    {
        _ = _appAudioService.PreviousTrackAsync();
    }

    /// <summary>
    /// シャッフル再生の有効/無効を切り替えます
    /// </summary>
    public void ToggleShuffle()
    {
        IsShuffleEnabled = !IsShuffleEnabled;
    }

    /// <summary>
    /// リピート再生の有効/無効を切り替えます
    /// </summary>
    public void ToggleRepeat()
    {
        IsAlbumRepeat = !IsAlbumRepeat;
    }

    /// <summary>
    /// ミュート状態を切り替えます
    /// </summary>
    public void ToggleMute()
    {
        IsMuted = !IsMuted;
    }

    /// <summary>
    /// 音量を5%増加します
    /// </summary>
    public void IncreaseVolume()
    {
        Volume = Math.Min(1.0f, Volume + 0.05f);
    }

    /// <summary>
    /// 音量を5%減少します
    /// </summary>
    public void DecreaseVolume()
    {
        Volume = Math.Max(0.0f, Volume - 0.05f);
    }

    private static bool CanPlayOrEnqueueTrack(object? obj)
    {
        return LibraryViewModel.UnwrapTrack(obj) is { IsAvailable: true };
    }

    /// <summary>
    /// 指定されたトラックを再生します
    /// </summary>
    /// <param name="obj">再生対象のトラック</param>
    public void PlayTrack(object? obj)
    {
        if (LibraryViewModel.UnwrapTrack(obj) is not { IsAvailable: true } track) return;

        // 同一トラックなら再生/一時停止をトグル（キューを再構築しない）
        if (CurrentTrack != null && IsSameTrack(CurrentTrack, track))
        {
            _ = _appAudioService.TogglePlayPauseAsync();
            return;
        }

        // 外部ハンドラ（MainViewModelのアルバム・プレイリスト解決）があれば優先実行
        if (TrackPlayHandler != null && TrackPlayHandler(track))
        {
            return;
        }

        _ = _appAudioService.PlayTrackAsync(PlayTrackRequest.FromTrack(track));
    }

    /// <summary>
    /// 指定されたトラックを現在の再生曲の直後に挿入します
    /// </summary>
    /// <param name="obj">挿入対象のトラック</param>
    public void PlayNext(object? obj)
    {
        if (LibraryViewModel.UnwrapTrack(obj) is not { IsAvailable: true } track) return;
        _appAudioService.EnqueueTracks(new[] { track }, playNext: true);
        _toastService?.ShowInfo($"「{track.Title}」を次に再生に追加しました");
    }

    /// <summary>
    /// 指定されたトラックを再生キューの末尾に追加します
    /// </summary>
    /// <param name="obj">追加対象のトラック</param>
    public void EnqueueTrack(object? obj)
    {
        if (LibraryViewModel.UnwrapTrack(obj) is not { IsAvailable: true } track) return;
        _appAudioService.EnqueueTracks(new[] { track }, playNext: false);
        _toastService?.ShowInfo($"「{track.Title}」を再生キューに追加しました");
    }

    /// <summary>
    /// 再生キュー内の指定トラックを再生します
    /// </summary>
    /// <param name="obj">再生対象のトラック</param>
    public void PlayFromQueue(object? obj)
    {
        if (LibraryViewModel.UnwrapTrack(obj) is not Track track) return;

        if (track == CurrentTrack)
        {
            _ = _appAudioService.TogglePlayPauseAsync();
        }
        else
        {
            _ = _appAudioService.PlayTrackAsync(PlayTrackRequest.FromTrack(track));
        }
    }

    /// <summary>
    /// 指定されたトラックを再生キューから削除します
    /// </summary>
    /// <param name="obj">削除対象のトラック</param>
    public void RemoveFromQueue(object? obj)
    {
        if (LibraryViewModel.UnwrapTrack(obj) is not Track track) return;

        bool isCurrent = CurrentTrack != null && IsSameTrack(CurrentTrack, track);
        int oldIndex = PlayQueue.IndexOf(track);

        PlayQueue.Remove(track);
        _appAudioService.RemoveFromQueue(track);

        if (isCurrent && PlayQueue.Count > 0)
        {
            int nextIndex = Math.Clamp(oldIndex, 0, PlayQueue.Count - 1);
            var nextTrack = PlayQueue[nextIndex];
            _ = _appAudioService.PlayTrackAsync(PlayTrackRequest.FromTrack(nextTrack));
        }
    }

    /// <summary>
    /// 確認ダイアログを表示し、ユーザーが承諾した場合のみ再生キューを全クリアします。
    /// 予約キュー・アルバム残り曲（未補充バックログを含む）がすべて空の場合は、
    /// 現在再生中であっても確認ダイアログを表示せず無操作とします。
    /// </summary>
    public void ClearQueueWithConfirmation()
    {
        if (TotalPlayQueueCount == 0)
        {
            return;
        }

        bool confirmed = _dialogService.ShowConfirmation(
            "再生キューをすべてクリアしますか？",
            "再生キューのクリア",
            DialogIcon.Warning,
            DialogButtons.YesNo,
            isDestructive: true);
        if (!confirmed)
        {
            return;
        }

        ClearQueue();
    }

    /// <summary>
    /// 現在再生中の楽曲を維持したまま、再生キューを全クリアします
    /// </summary>
    public void ClearQueue()
    {
        _playQueue.ReplaceAll(Array.Empty<Track>());
        SyncUserQueueCore(Array.Empty<Track>(), 0);
        SyncAlbumQueueCore(Array.Empty<Track>(), 0);
        ClearPlaybackList();
        _ = _appAudioService.ClearQueueAsync();
    }

    /// <summary>
    /// 予約キューのみを全クリアします。予約キューが空の場合は無操作とします。
    /// </summary>
    public void ClearUserQueue()
    {
        if (_userQueue.Count == 0 && _remainingUserQueueCount == 0)
        {
            return;
        }

        _appAudioService.ClearUserQueue();
        SyncCollectionIncrementally(_playQueue, _albumQueue, IsSameTrack);
        SyncUserQueueCore(Array.Empty<Track>(), 0);
    }

    /// <summary>
    /// 予約キュー内の指定インデックスにあるトラックを別の位置へ移動します
    /// </summary>
    /// <param name="fromIndex">移動元のインデックス（0始まり）</param>
    /// <param name="toIndex">移動先のインデックス（0始まり）</param>
    public void MoveUserQueueItem(int fromIndex, int toIndex)
    {
        _appAudioService.MoveUserQueueItem(fromIndex, toIndex);
    }

    /// <summary>
    /// アルバム残り曲キュー内の指定インデックスにあるトラックを別の位置へ移動します
    /// </summary>
    /// <param name="fromIndex">移動元のインデックス（0始まり）</param>
    /// <param name="toIndex">移動先のインデックス（0始まり）</param>
    public void MoveAlbumQueueItem(int fromIndex, int toIndex)
    {
        _appAudioService.MoveAlbumQueueItem(fromIndex, toIndex);
    }

    /// <summary>
    /// アルバム残り曲キューの指定トラックを予約キューの指定位置へ昇格移動します
    /// </summary>
    /// <param name="fromAlbumIndex">移動元のアルバムキューインデックス（0始まり）</param>
    /// <param name="toUserIndex">移動先の予約キュー挿入インデックス（0始まり）</param>
    public void MoveAlbumQueueItemToUserQueue(int fromAlbumIndex, int toUserIndex)
    {
        _appAudioService.MoveAlbumQueueItemToUserQueue(fromAlbumIndex, toUserIndex);
    }

    /// <summary>
    /// 確認ダイアログを表示し、ユーザーが承諾した場合のみ再生履歴を全クリアします。
    /// 再生履歴が空の場合は確認ダイアログを表示せず無操作とします。
    /// </summary>
    public void ClearHistoryWithConfirmation()
    {
        if (PlayHistory.Count == 0)
        {
            return;
        }

        bool confirmed = _dialogService.ShowConfirmation(
            "再生履歴をすべてクリアしますか？",
            "再生履歴のクリア",
            DialogIcon.Warning,
            DialogButtons.YesNo,
            isDestructive: true);
        if (!confirmed)
        {
            return;
        }

        ClearHistory();
    }

    /// <summary>
    /// 再生履歴を全クリアします
    /// </summary>
    public void ClearHistory()
    {
        PlayHistory.Clear();
    }

    /// <summary>
    /// 指定されたトラックを再生履歴から削除します
    /// </summary>
    /// <param name="obj">削除対象のトラック</param>
    public void RemoveFromHistory(object? obj)
    {
        if (LibraryViewModel.UnwrapTrack(obj) is not Track track) return;
        PlayHistory.Remove(track);
    }

    /// <summary>
    /// 履歴から指定されたトラックを即時再生します（キュー先頭に追加し再生リストタブへ自動切替）
    /// </summary>
    /// <param name="obj">再生対象のトラック</param>
    public void PlayFromHistory(object? obj)
    {
        if (LibraryViewModel.UnwrapTrack(obj) is not Track track) return;

        SelectedQueueTabIndex = 0;
        _ = _appAudioService.PlayTrackAsync(PlayTrackRequest.FromTrack(track, insertAtBeginning: true));
    }

    /// <summary>
    /// 選択中のタブ（0: 再生キュー, 1: 履歴）に応じて全クリアを実行します。
    /// 再生キュータブ／履歴タブともに確認ダイアログ経由で全クリアを実行します。
    /// </summary>
    public void ClearCurrentTabWithConfirmation()
    {
        if (SelectedQueueTabIndex == 1)
        {
            ClearHistoryWithConfirmation();
        }
        else
        {
            ClearQueueWithConfirmation();
        }
    }

    /// <summary>
    /// 選択中のタブ（0: 再生キュー, 1: 履歴）に応じて全クリアを実行します
    /// </summary>
    public void ClearCurrentTab()
    {
        if (SelectedQueueTabIndex == 1)
        {
            ClearHistory();
        }
        else
        {
            ClearQueue();
        }
    }

    /// <summary>
    /// 再生終了した楽曲を履歴コレクションに追加します
    /// </summary>
    /// <param name="track">追加対象のトラック</param>
    public void AddTrackToHistory(Track track)
    {
        if (track == null) return;

        RunOnUiThread(() =>
        {
            // 既存の同一曲があれば削除して先頭へ再配置
            var existing = PlayHistory.FirstOrDefault(t => IsSameTrack(t, track));
            if (existing != null)
            {
                PlayHistory.Remove(existing);
            }

            PlayHistory.Insert(0, track);

            while (PlayHistory.Count > MaxHistoryCount)
            {
                PlayHistory.RemoveAt(PlayHistory.Count - 1);
            }
        });
    }

    private void OnAudioServiceTrackPlaybackEnded(Track track)
    {
        AddTrackToHistory(track);
    }

    #endregion

    #region シーク処理（不正シーク完全排除）

    /// <summary>
    /// スライダーのドラッグ操作を開始します
    /// </summary>
    public void StartDragging()
    {
        IsDraggingProgress = true;
        _audioService.PauseForSeek();
    }

    /// <summary>
    /// スライダーのドラッグ操作を完了し、最終位置へ 1 回だけシークしてから再生を再開します
    /// </summary>
    /// <param name="finalProgress">確定するシーク位置（0.0〜100.0）。省略時は現在の <see cref="Progress"/> を使用します</param>
    public void StopDragging(double? finalProgress = null)
    {
        double targetProgress = finalProgress ?? _progress;
        if (!double.IsNaN(targetProgress))
        {
            double clampedPercentage = Math.Clamp(targetProgress, 0.0, 100.0);
            _isUpdatingProgressInternally = true;
            try
            {
                Progress = clampedPercentage;
            }
            finally
            {
                _isUpdatingProgressInternally = false;
            }

            UpdatePreviewCurrentTimeDisplay(clampedPercentage);
            _ = _appAudioService.SeekAsync(SeekRequest.FromRatio(Math.Clamp(clampedPercentage / 100.0, 0.0, 1.0)));
        }

        IsDraggingProgress = false;
        _audioService.ResumeAfterSeek();
    }

    /// <summary>
    /// シーク確定を行わずにドラッグ状態のみを解除し、再生位置表示を実位置へ復元して再生状態を再開します（ウィンドウ終了・切替時用）
    /// </summary>
    public void CancelDragging()
    {
        var total = _audioService.TotalTime;
        if (total.TotalSeconds > 0)
        {
            var current = _audioService.CurrentTime;
            _isUpdatingProgressInternally = true;
            try
            {
                Progress = Math.Clamp((current.TotalSeconds / total.TotalSeconds) * 100.0, 0.0, 100.0);
            }
            finally
            {
                _isUpdatingProgressInternally = false;
            }

            CurrentTimeDisplay = current.ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
        }

        IsDraggingProgress = false;
        _audioService.ResumeAfterSeek();
    }

    private void UpdatePreviewCurrentTimeDisplay(double progressPercentage)
    {
        var total = _audioService.TotalTime;
        if (total.TotalSeconds <= 0)
        {
            return;
        }

        double ratio = Math.Clamp(progressPercentage / 100.0, 0.0, 1.0);
        var previewTime = TimeSpan.FromSeconds(total.TotalSeconds * ratio);
        CurrentTimeDisplay = previewTime.ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 指定パーセント位置へ確実にシークします
    /// </summary>
    /// <param name="percentage">シーク先位置（0.0〜100.0）</param>
    public void Seek(double percentage)
    {
        if (double.IsNaN(percentage))
        {
            return;
        }

        var clampedPercentage = Math.Clamp(percentage, 0.0, 100.0);
        _isUpdatingProgressInternally = true;
        try
        {
            Progress = clampedPercentage;
        }
        finally
        {
            _isUpdatingProgressInternally = false;
        }
        _ = _appAudioService.SeekAsync(SeekRequest.FromRatio(Math.Clamp(clampedPercentage / 100.0, 0.0, 1.0)));
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        SpectrumAnalyzer.RefreshWindowMinimizedState();
        if (_audioService == null) return;

        if (CurrentTrack == null)
        {
            CurrentTimeDisplay = "00:00";
            TotalTimeDisplay = "00:00";
            Progress = 0.0;
            return;
        }

        if (!_audioService.IsPlaying && !_isDraggingProgress)
        {
            return;
        }

        var current = _audioService.CurrentTime;
        var total = _audioService.TotalTime;

        if (!_isDraggingProgress)
        {
            CurrentTimeDisplay = current.ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
        }

        TotalTimeDisplay = total.ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture);

        if (total.TotalSeconds > 0 && !_isDraggingProgress)
        {
            _isUpdatingProgressInternally = true;
            try
            {
                Progress = (current.TotalSeconds / total.TotalSeconds) * 100.0;
            }
            finally
            {
                _isUpdatingProgressInternally = false;
            }
        }
    }

    #endregion

    #region イベント受信・UI反映

    private void OnAudioServiceTrackChanged(Track? track)
    {
        RunOnUiThread(() =>
        {
            SpectrumAnalyzer.ResetSpectrum();
            CurrentTrack = track;
            Progress = 0.0;
            if (track == null)
            {
                UpdateTrackDisplays(null);
                ClearPlaybackList();
            }
        });
    }

    private void OnAudioServicePlaybackStateChanged(bool isPlaying)
    {
        RunOnUiThread(() =>
        {
            IsPlaying = isPlaying;
        });
    }

    private void OnAudioServicePlaybackLoadingStateChanged(bool isLoading)
    {
        if (_disposed)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            IsPlaybackLoading = isLoading;
        });
    }

    private void OnAudioServicePlaylistChanged(List<Track> playlist)
    {
        RunOnUiThread(() =>
        {
            IReadOnlyList<Track> nextPlayQueue = playlist ?? (IReadOnlyList<Track>)Array.Empty<Track>();
            IReadOnlyList<Track> nextUserQueue = _audioService.UserQueue ?? Array.Empty<Track>();
            IReadOnlyList<Track> nextAlbumQueue = _audioService.AlbumQueue ?? Array.Empty<Track>();
            int remainingUserCount = Math.Max(nextUserQueue.Count, _audioService.RemainingUserQueueCount);
            int remainingAlbumCount = Math.Max(nextAlbumQueue.Count, _audioService.RemainingAlbumQueueCount);

            SyncCollectionIncrementally(_playQueue, nextPlayQueue, IsSameTrack);
            SyncUserQueueCore(nextUserQueue, remainingUserCount);
            SyncAlbumQueueCore(nextAlbumQueue, remainingAlbumCount);
            SyncTrackPlayingStates(CurrentTrack);
        });
    }

    private void OnAudioServiceVolumeChanged(float volume)
    {
        RunOnUiThread(() =>
        {
            if (Math.Abs(_volume - volume) > 0.0001f)
            {
                _volume = volume;
                if (volume > 0.0001f)
                {
                    _preMuteVolume = volume;
                }

                OnPropertyChanged(nameof(Volume));
                OnPropertyChanged(nameof(VolumePercent));
            }
        });
    }

    private void OnAudioServiceMutedChanged(bool isMuted)
    {
        RunOnUiThread(() =>
        {
            if (_isMuted != isMuted)
            {
                _isMuted = isMuted;
                OnPropertyChanged(nameof(IsMuted));
            }
        });
    }

    private void OnAudioServicePositionChanged(TimeSpan position)
    {
        RunOnUiThread(() =>
        {
            if (_isDraggingProgress)
            {
                return;
            }

            TimeSpan total = _audioService.TotalTime;
            if (total <= TimeSpan.Zero && _currentTrack != null)
            {
                total = _currentTrack.Duration;
            }

            TimeSpan clamped = position < TimeSpan.Zero
                ? TimeSpan.Zero
                : (total > TimeSpan.Zero && position > total ? total : position);

            CurrentTimeDisplay = clamped.ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
            if (total > TimeSpan.Zero)
            {
                TotalTimeDisplay = total.ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
                _isUpdatingProgressInternally = true;
                try
                {
                    Progress = (clamped.TotalSeconds / total.TotalSeconds) * 100.0;
                }
                finally
                {
                    _isUpdatingProgressInternally = false;
                }
            }
            else if (clamped <= TimeSpan.Zero)
            {
                _isUpdatingProgressInternally = true;
                try
                {
                    Progress = 0.0;
                }
                finally
                {
                    _isUpdatingProgressInternally = false;
                }
            }
        });
    }

    private void OnAudioServiceShuffleChanged(bool isShuffleEnabled)
    {
        RunOnUiThread(() =>
        {
            if (_isShuffleEnabled != isShuffleEnabled)
            {
                _isShuffleEnabled = isShuffleEnabled;
                OnPropertyChanged(nameof(IsShuffleEnabled));
                OnPropertyChanged(nameof(IsShuffle));
            }
        });
    }

    private void OnAudioServiceRepeatChanged(bool isRepeatEnabled)
    {
        RunOnUiThread(() =>
        {
            if (_isAlbumRepeat != isRepeatEnabled)
            {
                _isAlbumRepeat = isRepeatEnabled;
                _repeatMode = isRepeatEnabled ? 1 : 0;
                OnPropertyChanged(nameof(IsAlbumRepeat));
                OnPropertyChanged(nameof(RepeatMode));
            }
        });
    }

    private void OnAudioServiceQueueSourceNameChanged(string sourceName)
    {
        RunOnUiThread(() =>
        {
            AlbumQueueSourceName = sourceName ?? string.Empty;
        });
    }

    private void OnAudioServiceOutputFallbackOccurred(string message)
    {
        if (_disposed || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            _toastService?.ShowWarning(message);
        });
    }

    private void UpdateTrackDisplays(Track? track)
    {
        int artworkGeneration = Interlocked.Increment(ref _trackArtworkGeneration);

        if (track == null)
        {
            TotalTimeDisplay = "00:00";
            CurrentTimeDisplay = "00:00";
            Progress = 0.0;
            NowPlayingImage = null;
            return;
        }

        TotalTimeDisplay = track.Duration.ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
        CurrentTimeDisplay = "00:00";
        Progress = 0.0;

        // カバーアート画像の設定
        if (_fileSystemService.FileExists(track.FilePath))
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    IMetadataExtractor? extractor = _metadataExtractor ?? App.ServiceProvider?.GetService<IMetadataExtractor>();
                    byte[]? bin = extractor != null
                        ? await extractor.ExtractAlbumArtBytesAsync(track.FilePath).ConfigureAwait(false)
                        : null;

                    if (Volatile.Read(ref _trackArtworkGeneration) != artworkGeneration)
                    {
                        return;
                    }

                    if (bin != null && bin.Length > 0)
                    {
                        RunOnUiThread(() =>
                        {
                            if (Volatile.Read(ref _trackArtworkGeneration) != artworkGeneration)
                            {
                                return;
                            }

                            try
                            {
                                var image = new BitmapImage();
                                using var mem = new MemoryStream(bin);
                                mem.Position = 0;
                                image.BeginInit();
                                image.DecodePixelWidth = 500;
                                image.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
                                image.CacheOption = BitmapCacheOption.OnLoad;
                                image.StreamSource = mem;
                                image.EndInit();
                                image.Freeze();

                                if (Volatile.Read(ref _trackArtworkGeneration) != artworkGeneration)
                                {
                                    return;
                                }

                                NowPlayingImage = image;
                            }
                            catch
                            {
                                if (Volatile.Read(ref _trackArtworkGeneration) == artworkGeneration)
                                {
                                    NowPlayingImage = null;
                                }
                            }
                        });
                    }
                    else
                    {
                        RunOnUiThread(() =>
                        {
                            if (Volatile.Read(ref _trackArtworkGeneration) == artworkGeneration)
                            {
                                NowPlayingImage = null;
                            }
                        });
                    }
                }
                catch
                {
                    // 画像読み込み失敗時は最新世代のみクリア
                    RunOnUiThread(() =>
                    {
                        if (Volatile.Read(ref _trackArtworkGeneration) == artworkGeneration)
                        {
                            NowPlayingImage = null;
                        }
                    });
                }
            });
        }
        else
        {
            NowPlayingImage = null;
        }
    }

    /// <summary>
    /// PlaybackListTracks 内のトラックの再生中状態（IsPlaying）を同期します。
    /// 現在の再生中トラックのみを true にし、それ以外を false に排他制御します。
    /// プロパティ値に変更がある場合のみ代入することで、不要な PropertyChanged 通知を抑止します。
    /// </summary>
    /// <param name="currentTrack">現在再生中のトラック（未再生または停止時は null）</param>
    public void SyncTrackPlayingStates(Track? currentTrack)
    {
        bool isPlayerPlaying = _isPlaying;

        if (_playbackListTrackItems != null)
        {
            foreach (var trackItem in _playbackListTrackItems)
            {
                if (trackItem == null) continue;
                bool shouldBePlaying = currentTrack != null && IsSameTrack(trackItem.Model, currentTrack);
                ApplyTrackPlaybackState(trackItem, shouldBePlaying, isPlayerPlaying);
            }
        }

        if (PlaybackListTracks != null && _trackItemResolver != null)
        {
            foreach (var track in PlaybackListTracks)
            {
                if (track == null) continue;
                var item = _trackItemResolver(track);
                bool shouldBePlaying = currentTrack != null && IsSameTrack(track, currentTrack);
                ApplyTrackPlaybackState(item, shouldBePlaying, isPlayerPlaying);
            }
        }

        if (_playQueue != null && _trackItemResolver != null)
        {
            for (int i = 0; i < _playQueue.Count; i++)
            {
                var track = _playQueue[i];
                if (track == null) continue;
                var item = _trackItemResolver(track);
                bool shouldBePlaying = currentTrack != null && IsSameTrack(track, currentTrack);
                ApplyTrackPlaybackState(item, shouldBePlaying, isPlayerPlaying);
            }
        }

        if (currentTrack != null && _trackItemResolver != null)
        {
            var currentItem = _trackItemResolver(currentTrack);
            ApplyTrackPlaybackState(currentItem, isCurrentTrack: true, isPlayerPlaying);
        }
    }

    private void SyncTrackAudioPlayingState(bool isAudioPlaying)
    {
        if (_playbackListTrackItems != null)
        {
            for (int i = 0; i < _playbackListTrackItems.Count; i++)
            {
                var trackItem = _playbackListTrackItems[i];
                if (trackItem == null) continue;
                bool shouldBeAudioPlaying = isAudioPlaying && trackItem.IsPlaying;
                if (trackItem.IsAudioPlaying != shouldBeAudioPlaying)
                {
                    trackItem.SetAudioPlaying(shouldBeAudioPlaying);
                }
            }
        }

        if (PlaybackListTracks != null && _trackItemResolver != null)
        {
            foreach (var track in PlaybackListTracks)
            {
                if (track == null) continue;
                var item = _trackItemResolver(track);
                bool shouldBeAudioPlaying = isAudioPlaying && item.IsPlaying;
                if (item.IsAudioPlaying != shouldBeAudioPlaying)
                {
                    item.SetAudioPlaying(shouldBeAudioPlaying);
                }
            }
        }

        if (_playQueue != null && _trackItemResolver != null)
        {
            for (int i = 0; i < _playQueue.Count; i++)
            {
                var track = _playQueue[i];
                if (track == null) continue;
                var item = _trackItemResolver(track);
                bool shouldBeAudioPlaying = isAudioPlaying && item.IsPlaying;
                if (item.IsAudioPlaying != shouldBeAudioPlaying)
                {
                    item.SetAudioPlaying(shouldBeAudioPlaying);
                }
            }
        }

        if (_currentTrack != null && _trackItemResolver != null)
        {
            var currentItem = _trackItemResolver(_currentTrack);
            bool shouldBeAudioPlaying = isAudioPlaying && currentItem.IsPlaying;
            if (currentItem.IsAudioPlaying != shouldBeAudioPlaying)
            {
                currentItem.SetAudioPlaying(shouldBeAudioPlaying);
            }
        }
    }

    private static void ApplyTrackPlaybackState(TrackItemViewModel item, bool isCurrentTrack, bool isPlayerPlaying)
    {
        if (item.IsPlaying != isCurrentTrack)
        {
            item.SetPlaying(isCurrentTrack);
        }

        bool shouldBeAudioPlaying = isCurrentTrack && isPlayerPlaying;
        if (item.IsAudioPlaying != shouldBeAudioPlaying)
        {
            item.SetAudioPlaying(shouldBeAudioPlaying);
        }
    }

    /// <summary>
    /// 2つのトラックが同一の楽曲であるかを判定します。
    /// オブジェクト参照、ファイルパス、トラックIDの順で判定します。
    /// </summary>
    /// <param name="a">比較対象のトラックA</param>
    /// <param name="b">比較対象のトラックB</param>
    /// <returns>同一楽曲と判定された場合は true、それ以外は false</returns>
    public static bool IsSameTrack(Track? a, Track? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null) return false;
        if (!string.IsNullOrEmpty(a.FilePath) && !string.IsNullOrEmpty(b.FilePath))
        {
            return string.Equals(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase);
        }
        return a.Id == b.Id;
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.InvokeAsync(action);
        }
    }

    #endregion

    #region IHandle イベント購読

    /// <summary>
    /// トラック変更イベントを受信して画面表示を更新します
    /// </summary>
    /// <param name="domainEvent">トラック変更イベント</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task HandleAsync(TrackChangedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        RunOnUiThread(() =>
        {
            SpectrumAnalyzer.ResetSpectrum();
            CurrentTrack = domainEvent.Track;
        });
        return Task.CompletedTask;
    }

    /// <summary>
    /// 再生状態変更イベントを受信して画面表示を更新します
    /// </summary>
    /// <param name="domainEvent">再生状態変更イベント</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task HandleAsync(PlaybackStateChangedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        RunOnUiThread(() =>
        {
            IsPlaying = domainEvent.State == PlaybackState.Playing;
        });
        return Task.CompletedTask;
    }

    /// <summary>
    /// 音量変更イベントを受信して画面表示を更新します
    /// </summary>
    /// <param name="domainEvent">音量変更イベント</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task HandleAsync(VolumeChangedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        RunOnUiThread(() =>
        {
            float newVolume = (float)domainEvent.Volume;
            if (Math.Abs(_volume - newVolume) > 0.0001f)
            {
                _volume = newVolume;
                if (newVolume > 0.0001f)
                {
                    _preMuteVolume = newVolume;
                }

                OnPropertyChanged(nameof(Volume));
                OnPropertyChanged(nameof(VolumePercent));
            }

            if (_isMuted != domainEvent.IsMuted)
            {
                _isMuted = domainEvent.IsMuted;
                OnPropertyChanged(nameof(IsMuted));
            }
        });
        return Task.CompletedTask;
    }

    #endregion

    #region IDisposable

    /// <summary>
    /// リソースを解放しイベント購読を解除します
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _timer.Stop();
        _timer.Tick -= OnTimerTick;

        _userQueue.CollectionChanged -= OnUserQueueCollectionChanged;
        _albumQueue.CollectionChanged -= OnAlbumQueueCollectionChanged;
        _playHistory.CollectionChanged -= OnPlayHistoryCollectionChanged;
        _playbackListTracks.CollectionChanged -= OnPlaybackListTracksCollectionChanged;

        _audioService.TrackChanged -= OnAudioServiceTrackChanged;
        _audioService.PlaybackStateChanged -= OnAudioServicePlaybackStateChanged;
        _audioService.PlaybackLoadingStateChanged -= OnAudioServicePlaybackLoadingStateChanged;
        _audioService.PlaylistChanged -= OnAudioServicePlaylistChanged;
        _audioService.VolumeChanged -= OnAudioServiceVolumeChanged;
        _audioService.MutedChanged -= OnAudioServiceMutedChanged;
        _audioService.PositionChanged -= OnAudioServicePositionChanged;
        _audioService.ShuffleChanged -= OnAudioServiceShuffleChanged;
        _audioService.RepeatChanged -= OnAudioServiceRepeatChanged;
        _audioService.QueueSourceNameChanged -= OnAudioServiceQueueSourceNameChanged;
        _audioService.TrackPlaybackEnded -= OnAudioServiceTrackPlaybackEnded;
        _audioService.OutputFallbackOccurred -= OnAudioServiceOutputFallbackOccurred;

        _eventBus.Unsubscribe<TrackChangedEvent>(HandleAsync);
        _eventBus.Unsubscribe<PlaybackStateChangedEvent>(HandleAsync);
        _eventBus.Unsubscribe<VolumeChangedEvent>(HandleAsync);

        if (_ownsSpectrumAnalyzer)
        {
            SpectrumAnalyzer.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    #endregion
}
