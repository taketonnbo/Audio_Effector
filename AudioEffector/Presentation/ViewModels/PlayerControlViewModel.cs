using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Events;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Views;
using Microsoft.Extensions.DependencyInjection;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 音声の再生・一時停止・停止・シーク・キュー管理・音量制御・スペクトラム描画を担当する専門ViewModel。
/// 不正シーク防止機構および単一情報源（Single Source of Truth）を徹底し、安全な再生制御を提供します。
/// </summary>
public class PlayerControlViewModel : ViewModelBase, IDisposable,
    IHandle<TrackChangedEvent>,
    IHandle<PlaybackStateChangedEvent>,
    IHandle<VolumeChangedEvent>
{
    private readonly IAudioService _audioService;
    private readonly IAudioEngine _audioEngine;
    private readonly IEventBus _eventBus;
    private readonly ISettingsService _settingsService;
    private readonly ISpectrumCalculator _spectrumCalculator;
    private readonly IAudioAnalysisCalculator _audioAnalysisCalculator;
    private readonly AudioApplicationService? _appAudioService;
    private readonly IToastService? _toastService;
    private readonly IDialogService _dialogService;

    // タイマーおよびシーク制御
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _spectrumTimer;
    private bool _isUpdatingProgressInternally;
    private bool _isDraggingProgress;

    // スペクトラムアナライザー設定
    private const int SpectrumFftMagnitudeLength = 512;
    private const int SpectrumBarCount = SpectrumCalculator.DEFAULT_BAR_COUNT;
    private const double SpectrumBassScale = 0.55;
    private const double SpectrumMidScale = 0.90;
    private const double SpectrumTrebleScale = 2.90;
    private const double SpectrumTrebleTiltDb = 8.5;
    private const double SpectrumSensitivity = 1.65;
    private readonly TimeSpan _spectrumUpdateInterval = TimeSpan.FromMilliseconds(1000.0 / 30.0);
    private readonly double[] _fftMagnitudeBuffer = new double[SpectrumFftMagnitudeLength];
    private readonly double[] _midFftMagnitudeBuffer = new double[SpectrumFftMagnitudeLength];
    private readonly double[] _sideFftMagnitudeBuffer = new double[SpectrumFftMagnitudeLength];
    private readonly double[] _spectrumBarBuffer = new double[SpectrumBarCount];
    private readonly double[] _midBarBuffer = new double[SpectrumBarCount];
    private readonly double[] _sideBarBuffer = new double[SpectrumBarCount];
    private readonly double[] _currentSpectrumBars = new double[SpectrumBarCount];
    private readonly double[] _peakSpectrumBars = new double[SpectrumBarCount];
    private readonly double[] _smoothedMidBars = new double[SpectrumBarCount];
    private readonly double[] _smoothedSideBars = new double[SpectrumBarCount];
    private readonly float[] _stereoLeftBuffer = new float[SpectrumFftMagnitudeLength * 2];
    private readonly float[] _stereoRightBuffer = new float[SpectrumFftMagnitudeLength * 2];

    // 状態フィールド
    private Track? _currentTrack;
    private bool _isPlaying;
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

    // キュー・履歴関連フィールド
    private const int MaxHistoryCount = 100;
    private ObservableCollection<Track> _playQueue = new();
    private ObservableCollection<Track> _userQueue = new();
    private ObservableCollection<Track> _albumQueue = new();
    private ObservableCollection<Track> _playHistory = new();
    private int _selectedQueueTabIndex;
    private ObservableCollection<Track> _playbackListTracks = new();
    private string _playbackListName = "No Album Selected";
    private string _playbackListSubtitle = string.Empty;
    private string _albumQueueSourceName = string.Empty;
    private bool _isMiniPlayerQueueOpen;

    // スペクトラム描画フィールド
    private bool _isSpectrumVisible = true;
    private SpectrumDisplayMode _spectrumDisplayMode = SpectrumDisplayMode.Bars;
    private bool _showPeakHold = true;
    private bool _showDbGrid = true;
    private bool _showPeakFrequency = true;
    private bool _showFftSpec = true;
    private string _peakFrequencyText = "PEAK --";
    private string _fftSpecText = "FFT 1024pt · Hamming";
    private string _topFrequencyLabel = "16kHz";
    private int _lastFftSampleRate;
    private int _spectrumFrameRevision;
    private int _spectrumResetRevision;
    private int _telemetryTextThrottleCounter;
    private float _pendingLimiterGrTextDb;
    private double _phaseCorrelation;
    private double _phasePositiveScale;
    private double _phaseNegativeScale;
    private bool _isPhaseNegative;
    private string _phaseCorrelationText = "+0.00";
    private double _peakLeftScale;
    private double _peakRightScale;
    private double _rmsLeftScale;
    private double _rmsRightScale;
    private double _peakHoldLeftScale;
    private double _peakHoldRightScale;
    private int _peakHoldLeftCount;
    private int _peakHoldRightCount;
    private string _peakDbText = "-∞";
    private string _rmsDbText = "-∞";
    private double _crestFactorDb;
    private string _crestFactorText = "-- dB";
    private string _crestFactorStatus = "--";
    private string _momentaryLufsText = "--.- LUFS";
    private long _audioClipCount;
    private string _clipCountText = "CLIP 0";
    private static readonly TimeSpan SpectrumBackgroundOpacityPersistDebounceDelay = TimeSpan.FromMilliseconds(200);
    private readonly object _spectrumPersistLock = new();
    private CancellationTokenSource? _spectrumPersistDebounceCts;
    private bool _hasPendingSpectrumSettingsPersist;
    private bool _showSpectrumHeaderTelemetry = true;
    private bool _showSpectrumLeftMeters = true;
    private bool _showSpectrumRightTelemetry = true;
    private double _spectrumBackgroundOpacity = AppSettings.DefaultSpectrumBackgroundOpacity;
    private bool _isSpectrumSettingsPopupOpen;
    private bool _isLoadingSpectrumSettings;
    private string _signalSourceLabel = "--";
    private string _signalDspLabel = "--";
    private string _signalOutputLabel = "--";
    private string _signalPathBadgeText = string.Empty;
    private bool _isSignalPathBitExact;
    private bool _isSignalPathResampled;
    private string _signalPathDetailToolTip = string.Empty;
    private double _limiterGrScale;
    private string _limiterGrText = "0.0 dB";
    private bool _isLimiterGrActive;
    private string _spectralCentroidText = "-- Hz";
    private double _lowBandRatio;
    private double _midBandRatio;
    private double _highBandRatio;
    private string _lowBandPercentText = "0%";
    private string _midBandPercentText = "0%";
    private string _highBandPercentText = "0%";
    private GridLength _lowBandGridLength = new(1, GridUnitType.Star);
    private GridLength _midBandGridLength = new(1, GridUnitType.Star);
    private GridLength _highBandGridLength = new(1, GridUnitType.Star);
    private DateTime _lastSpectrumUpdateTime = DateTime.MinValue;
    private int _spectrumGeneration;
    private volatile bool _isWindowMinimized;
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
    /// スペクトラムバーの描画値コレクション（64バンド）
    /// </summary>
    public ObservableCollection<SpectrumBarItem> SpectrumValues { get; } = new();

    /// <summary>
    /// スペクトラムアナライザーが表示されているかどうか
    /// </summary>
    public bool IsSpectrumVisible
    {
        get => _isSpectrumVisible;
        set
        {
            if (SetProperty(ref _isSpectrumVisible, value))
            {
                UpdateSpectrumTimerState();
            }
        }
    }

    /// <summary>
    /// 現在再生中のトラック
    /// </summary>
    public Track? CurrentTrack
    {
        get => _currentTrack;
        set
        {
            if (SetProperty(ref _currentTrack, value))
            {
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
                UpdateSpectrumTimerState();
                if (!value)
                {
                    ResetSpectrum();
                }

                PlaybackStateChanged?.Invoke(value);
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

                _audioService.Volume = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(VolumePercent));

                // 設定の永続化
                try
                {
                    _settingsService.UpdateSettings(settings => settings.Volume = value);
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
                    _audioService.SetMuted(true);

                    if (Math.Abs(_volume - 0f) > 0.0001f)
                    {
                        _volume = 0f;
                        OnPropertyChanged(nameof(Volume));
                        OnPropertyChanged(nameof(VolumePercent));
                    }
                }
                else
                {
                    _audioService.SetMuted(false);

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
                _audioService.IsShuffleEnabled = value;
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
            if (SetProperty(ref _isAlbumRepeat, value))
            {
                _audioService.IsRepeatEnabled = value;
                _repeatMode = value ? 1 : 0;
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
            if (SetProperty(ref _repeatMode, value))
            {
                IsAlbumRepeat = value > 0;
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
    /// 実際の再生予定キュー
    /// </summary>
    public ObservableCollection<Track> PlayQueue
    {
        get => _playQueue;
        set
        {
            if (SetProperty(ref _playQueue, value))
            {
                SyncTrackPlayingStates(CurrentTrack);
            }
        }
    }

    /// <summary>
    /// ユーザーが手動で追加した予約キュー
    /// </summary>
    public ObservableCollection<Track> UserQueue
    {
        get => _userQueue;
        set
        {
            if (SetProperty(ref _userQueue, value))
            {
                OnPropertyChanged(nameof(HasUserQueue));
                OnPropertyChanged(nameof(UserQueueCountText));
            }
        }
    }

    /// <summary>
    /// アルバムから引き続いて再生される予定のキュー
    /// </summary>
    public ObservableCollection<Track> AlbumQueue
    {
        get => _albumQueue;
        set
        {
            if (SetProperty(ref _albumQueue, value))
            {
                OnPropertyChanged(nameof(AlbumQueueCountText));
                OnPropertyChanged(nameof(AlbumQueueTitle));
            }
        }
    }

    /// <summary>
    /// 予約キューが存在するかどうか
    /// </summary>
    public bool HasUserQueue => UserQueue?.Count > 0;

    /// <summary>
    /// アルバムキューが存在するかどうか
    /// </summary>
    public bool HasAlbumQueue => AlbumQueue?.Count > 0;

    /// <summary>
    /// 予約キュー曲数表示テキスト
    /// </summary>
    public string UserQueueCountText => $"{UserQueue?.Count ?? 0} tracks";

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

            var fallbackAlbum = AlbumQueue?.FirstOrDefault()?.Album;
            if (!string.IsNullOrWhiteSpace(fallbackAlbum) && fallbackAlbum != "No Album Selected")
            {
                return $"次のアルバムから: {fallbackAlbum}";
            }

            return "アルバムの残り曲";
        }
    }

    /// <summary>
    /// アルバムキュー曲数表示テキスト
    /// </summary>
    public string AlbumQueueCountText => $"{AlbumQueue?.Count ?? 0} tracks";

    /// <summary>
    /// 再生終了した楽曲の履歴コレクション（直近100件、最新が先頭）
    /// </summary>
    public ObservableCollection<Track> PlayHistory
    {
        get => _playHistory;
        set => SetProperty(ref _playHistory, value);
    }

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
    /// 現在画面右ペインに表示されているトラックのコレクション
    /// </summary>
    public ObservableCollection<Track> PlaybackListTracks
    {
        get => _playbackListTracks;
        set
        {
            if (SetProperty(ref _playbackListTracks, value))
            {
                SyncTrackPlayingStates(_currentTrack);
                OnPropertyChanged(nameof(PlaybackListTracksCountText));
            }
        }
    }

    /// <summary>
    /// トラックリストの総曲数表示文字列
    /// </summary>
    public string PlaybackListTracksCountText
    {
        get
        {
            int count = PlaybackListTracks?.Count ?? 0;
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


    /// <summary>
    /// スペクトラムアナライザーを表示するコマンド
    /// </summary>
    public ICommand SwitchToSpectrumCommand { get; }

    /// <summary>
    /// スペクトラムアナライザーの表示状態を切り替えるコマンド
    /// </summary>
    public ICommand ToggleSpectrumCommand { get; }

    /// <summary>
    /// スペクトラム表示モード（Bars / MidSide / Spectrogram）を切り替えるコマンド
    /// </summary>
    public ICommand SetSpectrumDisplayModeCommand { get; }

    /// <summary>
    /// ピークホールド残像キャップの表示を切り替えるコマンド
    /// </summary>
    public ICommand TogglePeakHoldCommand { get; }

    /// <summary>
    /// dB 水平グリッド線の表示を切り替えるコマンド
    /// </summary>
    public ICommand ToggleDbGridCommand { get; }

    /// <summary>
    /// 中央スペクトラムの表示モード（Bars / MidSide / Spectrogram）
    /// </summary>
    public SpectrumDisplayMode SpectrumDisplayMode
    {
        get => _spectrumDisplayMode;
        set
        {
            if (SetProperty(ref _spectrumDisplayMode, value))
            {
                OnPropertyChanged(nameof(IsBarsMode));
                OnPropertyChanged(nameof(IsMidSideMode));
                OnPropertyChanged(nameof(IsSpectrogramMode));
                SpectrumFrameRevision++;
                PersistSpectrumSettings();
            }
        }
    }

    /// <summary>
    /// 64-Bar モードが選択されているかどうか
    /// </summary>
    public bool IsBarsMode => _spectrumDisplayMode == SpectrumDisplayMode.Bars;

    /// <summary>
    /// Mid/Side モードが選択されているかどうか
    /// </summary>
    public bool IsMidSideMode => _spectrumDisplayMode == SpectrumDisplayMode.MidSide;

    /// <summary>
    /// スペクトログラム（ウォーターフォール）モードが選択されているかどうか
    /// </summary>
    public bool IsSpectrogramMode => _spectrumDisplayMode == SpectrumDisplayMode.Spectrogram;

    /// <summary>
    /// ピークホールド残像キャップを表示するかどうか
    /// </summary>
    public bool ShowPeakHold
    {
        get => _showPeakHold;
        set
        {
            if (SetProperty(ref _showPeakHold, value))
            {
                PersistSpectrumSettings();
            }
        }
    }

    /// <summary>
    /// dB 水平グリッド線を表示するかどうか
    /// </summary>
    public bool ShowDbGrid
    {
        get => _showDbGrid;
        set
        {
            if (SetProperty(ref _showDbGrid, value))
            {
                PersistSpectrumSettings();
            }
        }
    }

    /// <summary>
    /// ヘッダーに支配周波数および音階名を表示するかどうか
    /// </summary>
    public bool ShowPeakFrequency
    {
        get => _showPeakFrequency;
        set => SetProperty(ref _showPeakFrequency, value);
    }

    /// <summary>
    /// ヘッダーに FFT 解析スペックを表示するかどうか
    /// </summary>
    public bool ShowFftSpec
    {
        get => _showFftSpec;
        set => SetProperty(ref _showFftSpec, value);
    }

    /// <summary>
    /// ヘッダー表示用の支配周波数・音階名テキスト（例: "PEAK 440.2 Hz (A4)"）
    /// </summary>
    public string PeakFrequencyText
    {
        get => _peakFrequencyText;
        private set => SetProperty(ref _peakFrequencyText, value);
    }

    /// <summary>
    /// ヘッダー表示用の FFT 解析スペックテキスト（例: "FFT 1024pt · Hamming · 44.1kHz"）
    /// </summary>
    public string FftSpecText
    {
        get => _fftSpecText;
        private set => SetProperty(ref _fftSpecText, value);
    }

    /// <summary>
    /// 周波数軸右端の最大周波数ラベル（通常 "16kHz"、ハイレゾ時 "20kHz"）
    /// </summary>
    public string TopFrequencyLabel
    {
        get => _topFrequencyLabel;
        private set => SetProperty(ref _topFrequencyLabel, value);
    }

    /// <summary>
    /// カスタムスペクトラム描画コントロールの再描画トリガー用フレームリビジョン
    /// </summary>
    public int SpectrumFrameRevision
    {
        get => _spectrumFrameRevision;
        private set => SetProperty(ref _spectrumFrameRevision, value);
    }

    /// <summary>
    /// ウォーターフォール等の履歴バッファクリア用リセットリビジョン
    /// </summary>
    public int SpectrumResetRevision
    {
        get => _spectrumResetRevision;
        private set => SetProperty(ref _spectrumResetRevision, value);
    }

    /// <summary>
    /// スムージング済みの 64 バンド現在値配列（カスタムコントロール描画用・事前確保再利用）
    /// </summary>
    public double[] SpectrumCurrentBars => _currentSpectrumBars;

    /// <summary>
    /// 64 バンドのピークホールド値配列（カスタムコントロール描画用・事前確保再利用）
    /// </summary>
    public double[] SpectrumPeakBars => _peakSpectrumBars;

    /// <summary>
    /// スムージング済みの 64 バンド Mid 成分配列（Mid/Side モード描画用・事前確保再利用）
    /// </summary>
    public double[] SpectrumMidBars => _smoothedMidBars;

    /// <summary>
    /// スムージング済みの 64 バンド Side 成分配列（Mid/Side モード描画用・事前確保再利用）
    /// </summary>
    public double[] SpectrumSideBars => _smoothedSideBars;

    /// <summary>
    /// オーディオ出力の 0 dBFS 超過クリップカウンタを 0 にリセットするコマンド
    /// </summary>
    public ICommand ResetAudioClipCountCommand { get; }

    /// <summary>
    /// 左チャネル波形配列（ゴニオメーター描画用・事前確保再利用）
    /// </summary>
    public float[] StereoLeftSamples => _stereoLeftBuffer;

    /// <summary>
    /// 右チャネル波形配列（ゴニオメーター描画用・事前確保再利用）
    /// </summary>
    public float[] StereoRightSamples => _stereoRightBuffer;

    /// <summary>
    /// ステレオ位相相関値（-1.0 ～ +1.0）
    /// </summary>
    public double PhaseCorrelation
    {
        get => _phaseCorrelation;
        private set => SetProperty(ref _phaseCorrelation, value);
    }

    /// <summary>
    /// 位相相関バーの正相側スケール値（0.0 ～ 1.0）
    /// </summary>
    public double PhasePositiveScale
    {
        get => _phasePositiveScale;
        private set => SetProperty(ref _phasePositiveScale, value);
    }

    /// <summary>
    /// 位相相関バーの逆相側スケール値（0.0 ～ 1.0）
    /// </summary>
    public double PhaseNegativeScale
    {
        get => _phaseNegativeScale;
        private set => SetProperty(ref _phaseNegativeScale, value);
    }

    /// <summary>
    /// 位相相関が負（逆相傾向）かどうか
    /// </summary>
    public bool IsPhaseNegative
    {
        get => _isPhaseNegative;
        private set => SetProperty(ref _isPhaseNegative, value);
    }

    /// <summary>
    /// 位相相関の表示文字列（例: "+0.78"）
    /// </summary>
    public string PhaseCorrelationText
    {
        get => _phaseCorrelationText;
        private set => SetProperty(ref _phaseCorrelationText, value);
    }

    /// <summary>
    /// 左チャネルピークメーターの正規化スケール（0.0 ～ 1.0）
    /// </summary>
    public double PeakLeftScale
    {
        get => _peakLeftScale;
        private set => SetProperty(ref _peakLeftScale, value);
    }

    /// <summary>
    /// 右チャネルピークメーターの正規化スケール（0.0 ～ 1.0）
    /// </summary>
    public double PeakRightScale
    {
        get => _peakRightScale;
        private set => SetProperty(ref _peakRightScale, value);
    }

    /// <summary>
    /// 左チャネル RMS メーターの正規化スケール（0.0 ～ 1.0）
    /// </summary>
    public double RmsLeftScale
    {
        get => _rmsLeftScale;
        private set => SetProperty(ref _rmsLeftScale, value);
    }

    /// <summary>
    /// 右チャネル RMS メーターの正規化スケール（0.0 ～ 1.0）
    /// </summary>
    public double RmsRightScale
    {
        get => _rmsRightScale;
        private set => SetProperty(ref _rmsRightScale, value);
    }

    /// <summary>
    /// 左チャネルピークホールドラインの正規化スケール（0.0 ～ 1.0）
    /// </summary>
    public double PeakHoldLeftScale
    {
        get => _peakHoldLeftScale;
        private set => SetProperty(ref _peakHoldLeftScale, value);
    }

    /// <summary>
    /// 右チャネルピークホールドラインの正規化スケール（0.0 ～ 1.0）
    /// </summary>
    public double PeakHoldRightScale
    {
        get => _peakHoldRightScale;
        private set => SetProperty(ref _peakHoldRightScale, value);
    }

    /// <summary>
    /// 左チャネルピークホールド水平ライン（2px）の Y オフセット（96px メータートラック基準）
    /// </summary>
    public double PeakHoldLeftOffsetY => -(_peakHoldLeftScale * 94.0);

    /// <summary>
    /// 右チャネルピークホールド水平ライン（2px）の Y オフセット（96px メータートラック基準）
    /// </summary>
    public double PeakHoldRightOffsetY => -(_peakHoldRightScale * 94.0);

    /// <summary>
    /// 最新ピークレベル表示テキスト（dBFS）
    /// </summary>
    public string PeakDbText
    {
        get => _peakDbText;
        private set => SetProperty(ref _peakDbText, value);
    }

    /// <summary>
    /// 最新 RMS レベル表示テキスト（dBFS）
    /// </summary>
    public string RmsDbText
    {
        get => _rmsDbText;
        private set => SetProperty(ref _rmsDbText, value);
    }

    /// <summary>
    /// クレストファクター（DR: dB）
    /// </summary>
    public double CrestFactorDb
    {
        get => _crestFactorDb;
        private set => SetProperty(ref _crestFactorDb, value);
    }

    /// <summary>
    /// クレストファクター表示テキスト（例: "12.2 dB"）
    /// </summary>
    public string CrestFactorText
    {
        get => _crestFactorText;
        private set => SetProperty(ref _crestFactorText, value);
    }

    /// <summary>
    /// クレストファクター状態バッジ（WIDE / NORM / LOUD / --）
    /// </summary>
    public string CrestFactorStatus
    {
        get => _crestFactorStatus;
        private set => SetProperty(ref _crestFactorStatus, value);
    }

    /// <summary>
    /// ヘッダー表示用の Momentary LUFS テキスト（例: "-14.2 LUFS"）
    /// </summary>
    public string MomentaryLufsText
    {
        get => _momentaryLufsText;
        private set => SetProperty(ref _momentaryLufsText, value);
    }

    /// <summary>
    /// 0 dBFS 超過累計クリップ回数
    /// </summary>
    public long AudioClipCount
    {
        get => _audioClipCount;
        private set
        {
            if (SetProperty(ref _audioClipCount, value))
            {
                OnPropertyChanged(nameof(HasAudioClip));
                ClipCountText = $"CLIP {value}";
            }
        }
    }

    /// <summary>
    /// クリップが発生しているかどうか（1 回以上で警告ハイライト）
    /// </summary>
    public bool HasAudioClip => _audioClipCount > 0;

    /// <summary>
    /// ヘッダー表示用の CLIP カウンタテキスト（例: "CLIP 0"）
    /// </summary>
    public string ClipCountText
    {
        get => _clipCountText;
        private set => SetProperty(ref _clipCountText, value);
    }

    /// <summary>
    /// ヘッダー計測表示（支配周波数・FFTスペック・LUFS/CLIP）を表示するかどうか（永続化対象）
    /// </summary>
    public bool ShowSpectrumHeaderTelemetry
    {
        get => _showSpectrumHeaderTelemetry;
        set
        {
            if (SetProperty(ref _showSpectrumHeaderTelemetry, value))
            {
                PersistSpectrumSettings();
            }
        }
    }

    /// <summary>
    /// 左ペイン計測パネル（ゴニオメーター・位相相関・Peak/RMS・DR）を表示するかどうか（永続化対象）
    /// </summary>
    public bool ShowSpectrumLeftMeters
    {
        get => _showSpectrumLeftMeters;
        set
        {
            if (SetProperty(ref _showSpectrumLeftMeters, value))
            {
                PersistSpectrumSettings();
            }
        }
    }

    /// <summary>
    /// 右ペイン（シグナルパス・リミッターGR・スペクトル重心・3帯域比率）を表示するかどうか（永続化対象）
    /// </summary>
    public bool ShowSpectrumRightTelemetry
    {
        get => _showSpectrumRightTelemetry;
        set
        {
            if (SetProperty(ref _showSpectrumRightTelemetry, value))
            {
                PersistSpectrumSettings();
            }
        }
    }

    /// <summary>
    /// スペクトラムドロワー領域の背景画像不透明度（0.0〜1.0、既定: 0.35、永続化対象）
    /// </summary>
    public double SpectrumBackgroundOpacity
    {
        get => _spectrumBackgroundOpacity;
        set
        {
            double normalized = AppSettings.NormalizeSpectrumBackgroundOpacity(value);
            if (SetProperty(ref _spectrumBackgroundOpacity, normalized))
            {
                OnPropertyChanged(nameof(SpectrumBackgroundOverlayOpacity));
                SchedulePersistSpectrumSettings();
            }
        }
    }

    /// <summary>
    /// スペクトラムドロワー背景オーバーレイの不透明度（0.0〜1.0、背景不透明度 0% で 1.0、100% で 0.0）
    /// </summary>
    public double SpectrumBackgroundOverlayOpacity => Math.Clamp(1.0 - _spectrumBackgroundOpacity, 0.0, 1.0);

    /// <summary>
    /// ドロワーヘッダーのクイック設定ポップアップが開いているかどうか
    /// </summary>
    public bool IsSpectrumSettingsPopupOpen
    {
        get => _isSpectrumSettingsPopupOpen;
        set => SetProperty(ref _isSpectrumSettingsPopupOpen, value);
    }

    /// <summary>
    /// 右ペイン SIGNAL PATH の音源フォーマット表示ラベル（例: "FLAC 96k/24b"）
    /// </summary>
    public string SignalSourceLabel
    {
        get => _signalSourceLabel;
        private set => SetProperty(ref _signalSourceLabel, value);
    }

    /// <summary>
    /// 右ペイン SIGNAL PATH の DSP 状態表示ラベル（例: "EQ +1.5dB" / "EQ Bypass"）
    /// </summary>
    public string SignalDspLabel
    {
        get => _signalDspLabel;
        private set => SetProperty(ref _signalDspLabel, value);
    }

    /// <summary>
    /// 右ペイン SIGNAL PATH の出力モード表示ラベル（例: "WASAPI Ex" / "WASAPI Shared"）
    /// </summary>
    public string SignalOutputLabel
    {
        get => _signalOutputLabel;
        private set => SetProperty(ref _signalOutputLabel, value);
    }

    /// <summary>
    /// 右ペイン SIGNAL PATH の状態バッジ文字列（"BIT-EXACT" / "RESAMPLED" / "DSP" / ""）
    /// </summary>
    public string SignalPathBadgeText
    {
        get => _signalPathBadgeText;
        private set => SetProperty(ref _signalPathBadgeText, value);
    }

    /// <summary>
    /// 現在のシグナルパスがビットパーフェクト（BIT-EXACT）かどうか
    /// </summary>
    public bool IsSignalPathBitExact
    {
        get => _isSignalPathBitExact;
        private set => SetProperty(ref _isSignalPathBitExact, value);
    }

    /// <summary>
    /// 現在のシグナルパスがリサンプリング（RESAMPLED）されているかどうか
    /// </summary>
    public bool IsSignalPathResampled
    {
        get => _isSignalPathResampled;
        private set => SetProperty(ref _isSignalPathResampled, value);
    }

    /// <summary>
    /// 右ペイン SIGNAL PATH の詳細ツールチップ文字列
    /// </summary>
    public string SignalPathDetailToolTip
    {
        get => _signalPathDetailToolTip;
        private set => SetProperty(ref _signalPathDetailToolTip, value);
    }

    /// <summary>
    /// リミッターゲインリダクション減衰バーのスケール（0.0 ～ 1.0、-12 dB フルスケール）
    /// </summary>
    public double LimiterGrScale
    {
        get => _limiterGrScale;
        private set => SetProperty(ref _limiterGrScale, value);
    }

    /// <summary>
    /// リミッターゲインリダクション表示テキスト（例: "-1.2 dB"）
    /// </summary>
    public string LimiterGrText
    {
        get => _limiterGrText;
        private set => SetProperty(ref _limiterGrText, value);
    }

    /// <summary>
    /// リミッターが現在作動中（GR &lt; -0.05 dB）かどうか
    /// </summary>
    public bool IsLimiterGrActive
    {
        get => _isLimiterGrActive;
        private set => SetProperty(ref _isLimiterGrActive, value);
    }

    /// <summary>
    /// スペクトル重心表示テキスト（例: "1.84 kHz"）
    /// </summary>
    public string SpectralCentroidText
    {
        get => _spectralCentroidText;
        private set => SetProperty(ref _spectralCentroidText, value);
    }

    /// <summary>
    /// 低域（&lt;250Hz）エネルギー比率（0.0 ～ 1.0）
    /// </summary>
    public double LowBandRatio
    {
        get => _lowBandRatio;
        private set => SetProperty(ref _lowBandRatio, value);
    }

    /// <summary>
    /// 中域（250Hz–2.5kHz）エネルギー比率（0.0 ～ 1.0）
    /// </summary>
    public double MidBandRatio
    {
        get => _midBandRatio;
        private set => SetProperty(ref _midBandRatio, value);
    }

    /// <summary>
    /// 高域（&gt;=2.5kHz）エネルギー比率（0.0 ～ 1.0）
    /// </summary>
    public double HighBandRatio
    {
        get => _highBandRatio;
        private set => SetProperty(ref _highBandRatio, value);
    }

    /// <summary>
    /// 低域エネルギー比率パーセントテキスト（例: "34%"）
    /// </summary>
    public string LowBandPercentText
    {
        get => _lowBandPercentText;
        private set => SetProperty(ref _lowBandPercentText, value);
    }

    /// <summary>
    /// 中域エネルギー比率パーセントテキスト（例: "46%"）
    /// </summary>
    public string MidBandPercentText
    {
        get => _midBandPercentText;
        private set => SetProperty(ref _midBandPercentText, value);
    }

    /// <summary>
    /// 高域エネルギー比率パーセントテキスト（例: "20%"）
    /// </summary>
    public string HighBandPercentText
    {
        get => _highBandPercentText;
        private set => SetProperty(ref _highBandPercentText, value);
    }

    /// <summary>
    /// 3 帯域スタックバー用の低域幅比率
    /// </summary>
    public GridLength LowBandGridLength
    {
        get => _lowBandGridLength;
        private set => SetProperty(ref _lowBandGridLength, value);
    }

    /// <summary>
    /// 3 帯域スタックバー用の中域幅比率
    /// </summary>
    public GridLength MidBandGridLength
    {
        get => _midBandGridLength;
        private set => SetProperty(ref _midBandGridLength, value);
    }

    /// <summary>
    /// 3 帯域スタックバー用の高域幅比率
    /// </summary>
    public GridLength HighBandGridLength
    {
        get => _highBandGridLength;
        private set => SetProperty(ref _highBandGridLength, value);
    }

    #endregion

    /// <summary>
    /// PlayerControlViewModelを初期化します
    /// </summary>
    /// <param name="audioService">オーディオ再生サービス</param>
    /// <param name="audioEngine">オーディオ再生エンジン</param>
    /// <param name="eventBus">イベントバス</param>
    /// <param name="settingsService">設定サービス</param>
    /// <param name="appAudioService">アプリケーションオーディオサービス（オプション）</param>
    /// <param name="spectrumCalculator">スペクトラム計算機（オプション）</param>
    /// <param name="audioAnalysisCalculator">高度オーディオ解析計算機（オプション）</param>
    /// <param name="toastService">トースト通知サービス（オプション）</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（オプション）</param>
    public PlayerControlViewModel(
        IAudioService audioService,
        IAudioEngine audioEngine,
        IEventBus eventBus,
        ISettingsService settingsService,
        AudioApplicationService? appAudioService = null,
        ISpectrumCalculator? spectrumCalculator = null,
        IAudioAnalysisCalculator? audioAnalysisCalculator = null,
        IToastService? toastService = null,
        IDialogService? dialogService = null)
    {
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _audioEngine = audioEngine ?? throw new ArgumentNullException(nameof(audioEngine));
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _appAudioService = appAudioService;
        _spectrumCalculator = spectrumCalculator ?? new SpectrumCalculator();
        _audioAnalysisCalculator = audioAnalysisCalculator ?? new AudioAnalysisCalculator();
        _toastService = toastService ?? App.ServiceProvider?.GetService<IToastService>();
        _dialogService = dialogService
            ?? App.ServiceProvider?.GetService<IDialogService>()
            ?? new DialogService();

        // 64バンドのスペクトラムバッファ初期化
        for (int i = 0; i < SpectrumCalculator.DEFAULT_BAR_COUNT; i++)
        {
            SpectrumValues.Add(new SpectrumBarItem());
        }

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
        PlayTrackCommand = new RelayCommand(o => PlayTrack(o));
        PlayNextCommand = new RelayCommand(o => PlayNext(o));
        EnqueueTrackCommand = new RelayCommand(o => EnqueueTrack(o));
        PlayFromQueueCommand = new RelayCommand(o => PlayFromQueue(o));
        ToggleMiniPlayerQueueCommand = new RelayCommand(_ => IsMiniPlayerQueueOpen = !IsMiniPlayerQueueOpen);
        CloseMiniPlayerQueueCommand = new RelayCommand(_ => IsMiniPlayerQueueOpen = false);
        RemoveFromQueueCommand = new RelayCommand(o => RemoveFromQueue(o));
        ClearQueueCommand = new RelayCommand(_ => ClearQueueWithConfirmation());
        ClearUserQueueCommand = new RelayCommand(_ => ClearUserQueue());
        PlayLastCommand = new RelayCommand(o => EnqueueTrack(o));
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
        SwitchToSpectrumCommand = new RelayCommand(_ => IsSpectrumVisible = true);
        ToggleSpectrumCommand = new RelayCommand(_ => IsSpectrumVisible = !IsSpectrumVisible);
        SetSpectrumDisplayModeCommand = new RelayCommand(ExecuteSetSpectrumDisplayMode);
        TogglePeakHoldCommand = new RelayCommand(_ => ShowPeakHold = !ShowPeakHold);
        ToggleDbGridCommand = new RelayCommand(_ => ShowDbGrid = !ShowDbGrid);
        ResetAudioClipCountCommand = new RelayCommand(_ => ResetAudioClipCount());

        // イベント購読登録
        _eventBus.Subscribe<TrackChangedEvent>(HandleAsync);
        _eventBus.Subscribe<PlaybackStateChangedEvent>(HandleAsync);
        _eventBus.Subscribe<VolumeChangedEvent>(HandleAsync);

        _audioService.TrackChanged += OnAudioServiceTrackChanged;
        _audioService.PlaybackStateChanged += OnAudioServicePlaybackStateChanged;
        _audioService.PlaylistChanged += OnAudioServicePlaylistChanged;
        _audioService.VolumeChanged += OnAudioServiceVolumeChanged;
        _audioService.MutedChanged += OnAudioServiceMutedChanged;
        _audioService.PositionChanged += OnAudioServicePositionChanged;
        _audioService.ShuffleChanged += OnAudioServiceShuffleChanged;
        _audioService.RepeatChanged += OnAudioServiceRepeatChanged;
        _audioService.QueueSourceNameChanged += OnAudioServiceQueueSourceNameChanged;
        _audioService.TrackPlaybackEnded += OnAudioServiceTrackPlaybackEnded;
        _audioEngine.FftCalculated += OnFftCalculated;

        // 設定の反映
        try
        {
            var settings = _settingsService.LoadSettings();
            _volume = settings.Volume;
            _preMuteVolume = settings.Volume > 0.0001f ? settings.Volume : 1.0f;
            _audioService.Volume = settings.Volume;
            ApplyLoadedSpectrumSettings(settings);
        }
        catch
        {
            _volume = 0.5f;
            _preMuteVolume = 0.5f;
        }

        _isMuted = _audioService.IsMuted;

        // 定期タイマーの初期化（500ms）
        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _timer.Tick += OnTimerTick;
        _timer.Start();

        // スペクトラム更新タイマーの初期化（約30fps：表示中かつ再生中のみ稼働）
        _spectrumTimer = new DispatcherTimer
        {
            Interval = _spectrumUpdateInterval
        };
        _spectrumTimer.Tick += OnSpectrumTimerTick;
        UpdateSpectrumTimerState();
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
        var trackList = tracks.ToList();
        PlaybackListName = name;
        PlaybackListSubtitle = subtitle;
        AlbumQueueSourceName = name ?? string.Empty;
        PlaybackListTracks = new ObservableCollection<Track>(trackList);
        if (updateAudioService)
        {
            // PlayQueue / UserQueue / AlbumQueue は AudioService.SetPlaylist が発火する PlaylistChanged 経由で同期する
            _audioService.SetPlaylist(trackList, startTrack);
        }
        SyncTrackPlayingStates(_currentTrack);
    }

    #endregion

    #region 再生制御ロジック

    /// <summary>
    /// 再生と一時停止を切り替えます
    /// </summary>
    public void TogglePlayPause()
    {
        _audioService.TogglePlayPause();
    }

    /// <summary>
    /// 再生を停止します
    /// </summary>
    public void Stop()
    {
        _audioService.Stop(false);
    }

    /// <summary>
    /// 次の曲を再生します
    /// </summary>
    public void Next()
    {
        _audioService.Next();
    }

    /// <summary>
    /// 前の曲を再生します
    /// </summary>
    public void Previous()
    {
        _audioService.Previous();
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

    /// <summary>
    /// 指定されたトラックを再生します
    /// </summary>
    /// <param name="obj">再生対象のトラック</param>
    public void PlayTrack(object? obj)
    {
        if (obj is not Track track) return;

        // 同一トラックなら再生/一時停止をトグル（キューを再構築しない）
        if (CurrentTrack != null && IsSameTrack(CurrentTrack, track))
        {
            _audioService.TogglePlayPause();
            return;
        }

        // 外部ハンドラ（MainViewModelのアルバム・プレイリスト解決）があれば優先実行
        if (TrackPlayHandler != null && TrackPlayHandler(track))
        {
            return;
        }

        _audioService.PlayTrack(track);
    }

    /// <summary>
    /// 指定されたトラックを現在の再生曲の直後に挿入します
    /// </summary>
    /// <param name="obj">挿入対象のトラック</param>
    public void PlayNext(object? obj)
    {
        if (obj is not Track track) return;
        _audioService.EnqueueTracks(new[] { track }, playNext: true);
        _toastService?.ShowInfo($"「{track.Title}」を次に再生に追加しました");
    }

    /// <summary>
    /// 指定されたトラックを再生キューの末尾に追加します
    /// </summary>
    /// <param name="obj">追加対象のトラック</param>
    public void EnqueueTrack(object? obj)
    {
        if (obj is not Track track) return;
        _audioService.EnqueueTracks(new[] { track }, playNext: false);
        _toastService?.ShowInfo($"「{track.Title}」を再生キューに追加しました");
    }

    /// <summary>
    /// 再生キュー内の指定トラックを再生します
    /// </summary>
    /// <param name="obj">再生対象のトラック</param>
    public void PlayFromQueue(object? obj)
    {
        if (obj is not Track track) return;

        if (track == CurrentTrack)
        {
            _audioService.TogglePlayPause();
        }
        else
        {
            _audioService.PlayTrack(track);
        }
    }

    /// <summary>
    /// 指定されたトラックを再生キューから削除します
    /// </summary>
    /// <param name="obj">削除対象のトラック</param>
    public void RemoveFromQueue(object? obj)
    {
        if (obj is not Track track) return;

        bool isCurrent = CurrentTrack != null && IsSameTrack(CurrentTrack, track);
        int oldIndex = PlayQueue.IndexOf(track);

        if (PlayQueue.Count <= 1 && PlayQueue.Contains(track))
        {
            ClearQueue();
            return;
        }

        PlayQueue.Remove(track);
        _audioService.RemoveTrack(track);

        if (isCurrent && PlayQueue.Count > 0)
        {
            int nextIndex = Math.Clamp(oldIndex, 0, PlayQueue.Count - 1);
            var nextTrack = PlayQueue[nextIndex];
            _audioService.PlayTrack(nextTrack);
        }
    }

    /// <summary>
    /// 確認ダイアログを表示し、ユーザーが承諾した場合のみ再生キューを全クリアします。
    /// キューが空かつ再生中トラックが存在しない場合は確認ダイアログを表示せずスキップします。
    /// </summary>
    public void ClearQueueWithConfirmation()
    {
        if (PlayQueue.Count == 0 && CurrentTrack == null)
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
    /// 再生キューを全クリアします
    /// </summary>
    public void ClearQueue()
    {
        PlayQueue.Clear();
        PlaybackListTracks = new ObservableCollection<Track>();
        PlaybackListName = "No Album Selected";
        PlaybackListSubtitle = string.Empty;
        AlbumQueueSourceName = string.Empty;
        _audioService.Stop(false);
        CurrentTrack = null;
        TotalTimeDisplay = "00:00";
        CurrentTimeDisplay = "00:00";
        Progress = 0.0;
        NowPlayingImage = null;
        _audioService.SetPlaylist(new List<Track>());
    }

    /// <summary>
    /// 予約キューのみを全クリアします
    /// </summary>
    public void ClearUserQueue()
    {
        _audioService.ClearUserQueue();
        UserQueue.Clear();
        OnPropertyChanged(nameof(HasUserQueue));
        OnPropertyChanged(nameof(UserQueueCountText));
    }

    /// <summary>
    /// 予約キュー内の指定インデックスにあるトラックを別の位置へ移動します
    /// </summary>
    /// <param name="fromIndex">移動元のインデックス（0始まり）</param>
    /// <param name="toIndex">移動先のインデックス（0始まり）</param>
    public void MoveUserQueueItem(int fromIndex, int toIndex)
    {
        _audioService.MoveUserQueueItem(fromIndex, toIndex);
    }

    /// <summary>
    /// アルバム残り曲キュー内の指定インデックスにあるトラックを別の位置へ移動します
    /// </summary>
    /// <param name="fromIndex">移動元のインデックス（0始まり）</param>
    /// <param name="toIndex">移動先のインデックス（0始まり）</param>
    public void MoveAlbumQueueItem(int fromIndex, int toIndex)
    {
        _audioService.MoveAlbumQueueItem(fromIndex, toIndex);
    }

    /// <summary>
    /// アルバム残り曲キューの指定トラックを予約キューの指定位置へ昇格移動します
    /// </summary>
    /// <param name="fromAlbumIndex">移動元のアルバムキューインデックス（0始まり）</param>
    /// <param name="toUserIndex">移動先の予約キュー挿入インデックス（0始まり）</param>
    public void MoveAlbumQueueItemToUserQueue(int fromAlbumIndex, int toUserIndex)
    {
        _audioService.MoveAlbumQueueItemToUserQueue(fromAlbumIndex, toUserIndex);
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
        if (obj is not Track track) return;
        PlayHistory.Remove(track);
    }

    /// <summary>
    /// 履歴から指定されたトラックを即時再生します（キュー先頭に追加し再生リストタブへ自動切替）
    /// </summary>
    /// <param name="obj">再生対象のトラック</param>
    public void PlayFromHistory(object? obj)
    {
        if (obj is not Track track) return;

        SelectedQueueTabIndex = 0;
        _audioService.PlayTrack(track, insertAtBeginning: true);
    }

    /// <summary>
    /// 選択中のタブ（0: 再生キュー, 1: 履歴）に応じて全クリアを実行します。
    /// 再生キュータブ選択時は確認ダイアログ経由で全クリアを実行します。
    /// </summary>
    public void ClearCurrentTabWithConfirmation()
    {
        if (SelectedQueueTabIndex == 1)
        {
            ClearHistory();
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
            _audioService.SeekTo(Math.Clamp(clampedPercentage / 100.0, 0.0, 1.0));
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
        _audioService.SeekTo(Math.Clamp(clampedPercentage / 100.0, 0.0, 1.0));
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        _ = IsMainWindowMinimized();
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
            ResetSpectrum();
            CurrentTrack = track;
            Progress = 0.0;
            if (track == null)
            {
                UpdateTrackDisplays(null);
                PlaybackListTracks = new ObservableCollection<Track>();
                PlaybackListName = "No Album Selected";
                PlaybackListSubtitle = string.Empty;
                AlbumQueueSourceName = string.Empty;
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

    private void OnAudioServicePlaylistChanged(List<Track> playlist)
    {
        RunOnUiThread(() =>
        {
            PlayQueue = new ObservableCollection<Track>(playlist);
            UserQueue = new ObservableCollection<Track>(_audioService.UserQueue ?? Enumerable.Empty<Track>());
            AlbumQueue = new ObservableCollection<Track>(_audioService.AlbumQueue ?? Enumerable.Empty<Track>());
            OnPropertyChanged(nameof(HasUserQueue));
            OnPropertyChanged(nameof(HasAlbumQueue));
            OnPropertyChanged(nameof(UserQueueCountText));
            OnPropertyChanged(nameof(AlbumQueueCountText));
            OnPropertyChanged(nameof(AlbumQueueTitle));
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
        if (File.Exists(track.FilePath))
        {
            Task.Run(() =>
            {
                try
                {
                    byte[]? bin = null;
                    if (AudioEffector.Infrastructure.Audio.DsdFormatParser.IsDsdExtension(track.FilePath))
                    {
                        bin = AudioEffector.Infrastructure.Library.TagLibMetadataExtractor.TryExtractDsdAlbumArtBytes(track.FilePath);
                    }
                    else
                    {
                        using var tfile = TagLib.File.Create(track.FilePath);
                        if (tfile.Tag.Pictures.Length > 0)
                        {
                            bin = tfile.Tag.Pictures[0].Data.Data;
                        }
                    }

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
        if (PlaybackListTracks != null)
        {
            foreach (var track in PlaybackListTracks)
            {
                if (track == null) continue;
                bool shouldBePlaying = currentTrack != null && IsSameTrack(track, currentTrack);
                if (track.IsPlaying != shouldBePlaying)
                {
                    track.IsPlaying = shouldBePlaying;
                }
            }
        }

        if (PlayQueue != null)
        {
            foreach (var track in PlayQueue)
            {
                if (track == null) continue;
                bool shouldBePlaying = currentTrack != null && IsSameTrack(track, currentTrack);
                if (track.IsPlaying != shouldBePlaying)
                {
                    track.IsPlaying = shouldBePlaying;
                }
            }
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

    #region スペクトラム描画ロジック

    /// <summary>
    /// FFT振幅配列からスペクトラムバーの描画値を計算・更新します
    /// </summary>
    /// <param name="fftMagnitudes">FFT振幅配列</param>
    /// <param name="sampleRate">サンプリング周波数</param>
    public void UpdateSpectrum(double[] fftMagnitudes, int sampleRate)
    {
        if (fftMagnitudes == null)
        {
            return;
        }

        int currentGeneration = Volatile.Read(ref _spectrumGeneration);
        var bars = new double[SpectrumBarCount];
        _spectrumCalculator.CalculateBars(
            fftMagnitudes,
            bars,
            sampleRate,
            SpectrumSensitivity,
            SpectrumBassScale,
            SpectrumMidScale,
            SpectrumTrebleScale,
            SpectrumTrebleTiltDb);

        RunOnUiThread(() => ApplySpectrumValues(bars, currentGeneration));
    }

    private void ExecuteSetSpectrumDisplayMode(object? parameter)
    {
        if (parameter is SpectrumDisplayMode mode)
        {
            SpectrumDisplayMode = mode;
            return;
        }

        if (parameter is string text && Enum.TryParse<SpectrumDisplayMode>(text, ignoreCase: true, out var parsed))
        {
            SpectrumDisplayMode = parsed;
        }
    }

    /// <summary>
    /// 30fpsタイマーから1フレーム分のスペクトラム更新を実行します（表示中かつ再生中かつ非最小化時のみ）
    /// </summary>
    /// <returns>スペクトラム値を更新した場合は <see langword="true"/></returns>
    public bool PollSpectrumOnce()
    {
        if (_disposed || !IsSpectrumVisible || !IsPlaying || IsMainWindowMinimized())
        {
            return false;
        }

        int currentGeneration = Volatile.Read(ref _spectrumGeneration);
        if (!_audioService.TryGetLatestFftMagnitudes(_fftMagnitudeBuffer, out int sampleRate))
        {
            return false;
        }

        _spectrumCalculator.CalculateBars(
            _fftMagnitudeBuffer,
            _spectrumBarBuffer,
            sampleRate,
            SpectrumSensitivity,
            SpectrumBassScale,
            SpectrumMidScale,
            SpectrumTrebleScale,
            SpectrumTrebleTiltDb);

        ApplySpectrumValues(_spectrumBarBuffer, currentGeneration);

        if (_spectrumDisplayMode == SpectrumDisplayMode.MidSide
            && _audioService.TryGetLatestMidSideFftMagnitudes(_midFftMagnitudeBuffer, _sideFftMagnitudeBuffer, out int msSampleRate))
        {
            _spectrumCalculator.CalculateBars(
                _midFftMagnitudeBuffer,
                _midBarBuffer,
                msSampleRate,
                SpectrumSensitivity,
                SpectrumBassScale,
                SpectrumMidScale,
                SpectrumTrebleScale,
                SpectrumTrebleTiltDb);
            _spectrumCalculator.CalculateBars(
                _sideFftMagnitudeBuffer,
                _sideBarBuffer,
                msSampleRate,
                SpectrumSensitivity,
                SpectrumBassScale,
                SpectrumMidScale,
                SpectrumTrebleScale,
                SpectrumTrebleTiltDb);
            SmoothAuxBars(_midBarBuffer, _smoothedMidBars);
            SmoothAuxBars(_sideBarBuffer, _smoothedSideBars);
        }

        UpdateFftHeaderMetadata(sampleRate);
        UpdateStereoMetersAndTelemetry(sampleRate);
        SpectrumFrameRevision++;
        return true;
    }

    /// <summary>
    /// クレストファクター（dB）からダイナミックレンジ状態バッジ（WIDE / NORM / LOUD / --）を判定します
    /// </summary>
    /// <param name="crestFactorDb">クレストファクター（dB）</param>
    /// <param name="isActive">有効な信号が検出されているかどうか</param>
    /// <returns>状態バッジ文字列</returns>
    public static string ClassifyCrestFactorStatus(double crestFactorDb, bool isActive)
    {
        if (!isActive || !double.IsFinite(crestFactorDb) || crestFactorDb <= 0.0)
        {
            return "--";
        }

        if (crestFactorDb >= 11.0)
        {
            return "WIDE";
        }

        if (crestFactorDb >= 8.0)
        {
            return "NORM";
        }

        return "LOUD";
    }

    /// <summary>
    /// 位相相関値（-1.0 ～ +1.0）を等幅表示用の符号付き文字列（例: "+0.78"）へ整形します
    /// </summary>
    /// <param name="correlation">位相相関値</param>
    /// <returns>整形済み文字列</returns>
    public static string FormatPhaseCorrelation(double correlation)
    {
        if (!double.IsFinite(correlation))
        {
            return "+0.00";
        }

        double clamped = Math.Clamp(correlation, -1.0, 1.0);
        return clamped >= 0.0
            ? $"+{clamped:0.00}"
            : $"{clamped:0.00}";
    }

    /// <summary>
    /// dBFS 値をメーター表示用の 0.0 ～ 1.0 スケール（-60 dBFS ～ 0 dBFS）へ正規化します
    /// </summary>
    /// <param name="db">レベル値（dBFS）</param>
    /// <returns>0.0 ～ 1.0 の正規化値</returns>
    public static double NormalizeDbToScale(double db)
    {
        if (!double.IsFinite(db) || db <= -60.0)
        {
            return 0.0;
        }

        return Math.Clamp((db + 60.0) / 60.0, 0.0, 1.0);
    }

    /// <summary>
    /// オーディオ出力の 0 dBFS 超過クリップカウンタを 0 にリセットします
    /// </summary>
    public void ResetAudioClipCount()
    {
        _audioService.ResetAudioClipCount();
        AudioClipCount = 0L;
    }

    /// <summary>
    /// シグナルパス情報から右ペイン表示用のラベル・状態バッジ・ツールチップ詳細を整形します
    /// </summary>
    /// <param name="info">現在のシグナルパス情報</param>
    /// <returns>音源ラベル・DSPラベル・出力ラベル・バッジ・BitExact・Resampled・ツールチップのタプル</returns>
    public static (string SourceLabel, string DspLabel, string OutputLabel, string BadgeText, bool IsBitExact, bool IsResampled, string ToolTip) FormatSignalPathDisplay(AudioSignalPathInfo info)
    {
        if (info is null || (string.IsNullOrEmpty(info.SourceFormatLabel) && string.IsNullOrEmpty(info.OutputModeLabel)))
        {
            return ("--", "--", "--", string.Empty, false, false, string.Empty);
        }

        string sourceLabel = string.IsNullOrEmpty(info.SourceFormatLabel) ? "--" : info.SourceFormatLabel;

        string dspLabel;
        if (string.Equals(info.OutputModeLabel, "WASAPI DoP", StringComparison.Ordinal))
        {
            dspLabel = "DoP Bypass";
        }
        else if (info.IsEqualizerActive || MathF.Abs(info.EqualizerPreampDb) >= 0.05f)
        {
            dspLabel = MathF.Abs(info.EqualizerPreampDb) >= 0.05f
                ? $"EQ {info.EqualizerPreampDb:+0.0;-0.0;0.0}dB"
                : "EQ Active";
        }
        else if (info.IsLimiterEnabled && info.IsPeakNormalizationActive)
        {
            dspLabel = "Lim+Norm";
        }
        else if (info.IsLimiterEnabled)
        {
            dspLabel = "Limiter";
        }
        else if (info.IsPeakNormalizationActive)
        {
            dspLabel = "Norm";
        }
        else
        {
            dspLabel = "EQ Bypass";
        }

        string outputLabel = info.OutputModeLabel switch
        {
            "WASAPI Exclusive" => "WASAPI Ex",
            "WASAPI Shared" => "WASAPI Shared",
            "WASAPI DoP" => "DoP",
            "WaveOut" => "WaveOut",
            _ => string.IsNullOrEmpty(info.OutputModeLabel) ? "--" : info.OutputModeLabel
        };

        string badgeText;
        if (info.IsBitExact)
        {
            badgeText = "BIT-EXACT";
        }
        else if (info.IsResampled)
        {
            badgeText = "RESAMPLED";
        }
        else
        {
            badgeText = "DSP";
        }

        string deviceText = string.IsNullOrWhiteSpace(info.OutputDeviceName) ? "既定デバイス" : info.OutputDeviceName;
        string toolTip =
            $"出力: {info.OutputModeLabel} ({deviceText})\n" +
            $"音源: {sourceLabel} ({info.SourceSampleRate} Hz / {info.SourceChannels}ch)\n" +
            $"DSP/出力: {info.OutputSampleRate} Hz · レイテンシ {info.OutputLatencyMs} ms";

        return (sourceLabel, dspLabel, outputLabel, badgeText, info.IsBitExact, info.IsResampled, toolTip);
    }

    /// <summary>
    /// スペクトル重心周波数（Hz）を等幅表示用の文字列（例: "1.84 kHz" / "640 Hz"）へ整形します
    /// </summary>
    /// <param name="centroidHz">スペクトル重心（Hz）</param>
    /// <returns>整形済み文字列</returns>
    public static string FormatSpectralCentroid(double centroidHz)
    {
        if (!double.IsFinite(centroidHz) || centroidHz <= 0.0)
        {
            return "-- Hz";
        }

        return centroidHz >= 1000.0
            ? $"{centroidHz / 1000.0:0.00} kHz"
            : $"{centroidHz:0} Hz";
    }

    private void ApplyLoadedSpectrumSettings(AppSettings settings)
    {
        if (settings is null)
        {
            return;
        }

        _isLoadingSpectrumSettings = true;
        try
        {
            if (Enum.TryParse<SpectrumDisplayMode>(settings.SpectrumDisplayMode, ignoreCase: true, out var parsedMode))
            {
                _spectrumDisplayMode = parsedMode;
            }
            else
            {
                _spectrumDisplayMode = SpectrumDisplayMode.Bars;
            }

            _showPeakHold = settings.ShowSpectrumPeakHold;
            _showDbGrid = settings.ShowSpectrumDbGrid;
            _showSpectrumHeaderTelemetry = settings.ShowSpectrumHeaderTelemetry;
            _showSpectrumLeftMeters = settings.ShowSpectrumLeftMeters;
            _showSpectrumRightTelemetry = settings.ShowSpectrumRightTelemetry;
            _spectrumBackgroundOpacity = AppSettings.NormalizeSpectrumBackgroundOpacity(settings.SpectrumBackgroundOpacity);
        }
        finally
        {
            _isLoadingSpectrumSettings = false;
        }
    }

    private void SchedulePersistSpectrumSettings()
    {
        if (_isLoadingSpectrumSettings || _disposed)
        {
            return;
        }

        CancellationToken token;
        lock (_spectrumPersistLock)
        {
            _hasPendingSpectrumSettingsPersist = true;
            _spectrumPersistDebounceCts?.Cancel();
            _spectrumPersistDebounceCts?.Dispose();
            _spectrumPersistDebounceCts = new CancellationTokenSource();
            token = _spectrumPersistDebounceCts.Token;
        }

        _ = PersistSpectrumSettingsDebouncedAsync(token);
    }

    private async Task PersistSpectrumSettingsDebouncedAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(SpectrumBackgroundOpacityPersistDebounceDelay, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested || _disposed)
            {
                return;
            }

            await PersistSpectrumSettingsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 後続スライダー入力または Dispose によるキャンセル
        }
        catch
        {
            // 設定保存失敗時は再生・UI 更新を継続
        }
    }

    private async Task PersistSpectrumSettingsAsync(CancellationToken cancellationToken)
    {
        if (_isLoadingSpectrumSettings)
        {
            return;
        }

        lock (_spectrumPersistLock)
        {
            if (!_hasPendingSpectrumSettingsPersist)
            {
                return;
            }

            _hasPendingSpectrumSettingsPersist = false;
        }

        try
        {
            string modeName = _spectrumDisplayMode.ToString();
            bool peakHold = _showPeakHold;
            bool dbGrid = _showDbGrid;
            bool headerTelemetry = _showSpectrumHeaderTelemetry;
            bool leftMeters = _showSpectrumLeftMeters;
            bool rightTelemetry = _showSpectrumRightTelemetry;
            double backgroundOpacity = _spectrumBackgroundOpacity;

            await _settingsService.UpdateSettingsAsync(
                s =>
                {
                    s.SpectrumDisplayMode = modeName;
                    s.ShowSpectrumPeakHold = peakHold;
                    s.ShowSpectrumDbGrid = dbGrid;
                    s.ShowSpectrumHeaderTelemetry = headerTelemetry;
                    s.ShowSpectrumLeftMeters = leftMeters;
                    s.ShowSpectrumRightTelemetry = rightTelemetry;
                    s.SpectrumBackgroundOpacity = backgroundOpacity;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // キャンセル時は安全に終了
        }
        catch
        {
            // 設定保存失敗時は再生・UI 更新を継続
        }
    }

    private void FlushPendingSpectrumSettingsPersistence()
    {
        bool shouldFlush;
        lock (_spectrumPersistLock)
        {
            _spectrumPersistDebounceCts?.Cancel();
            _spectrumPersistDebounceCts?.Dispose();
            _spectrumPersistDebounceCts = null;
            shouldFlush = _hasPendingSpectrumSettingsPersist;
            _hasPendingSpectrumSettingsPersist = false;
        }

        if (shouldFlush)
        {
            PersistSpectrumSettings();
        }
    }

    private void PersistSpectrumSettings()
    {
        if (_isLoadingSpectrumSettings)
        {
            return;
        }

        lock (_spectrumPersistLock)
        {
            _spectrumPersistDebounceCts?.Cancel();
            _spectrumPersistDebounceCts?.Dispose();
            _spectrumPersistDebounceCts = null;
            _hasPendingSpectrumSettingsPersist = false;
        }

        try
        {
            string modeName = _spectrumDisplayMode.ToString();
            bool peakHold = _showPeakHold;
            bool dbGrid = _showDbGrid;
            bool headerTelemetry = _showSpectrumHeaderTelemetry;
            bool leftMeters = _showSpectrumLeftMeters;
            bool rightTelemetry = _showSpectrumRightTelemetry;
            double backgroundOpacity = _spectrumBackgroundOpacity;

            _settingsService.UpdateSettings(s =>
            {
                s.SpectrumDisplayMode = modeName;
                s.ShowSpectrumPeakHold = peakHold;
                s.ShowSpectrumDbGrid = dbGrid;
                s.ShowSpectrumHeaderTelemetry = headerTelemetry;
                s.ShowSpectrumLeftMeters = leftMeters;
                s.ShowSpectrumRightTelemetry = rightTelemetry;
                s.SpectrumBackgroundOpacity = backgroundOpacity;
            });
        }
        catch
        {
            // 設定保存失敗時は再生・UI 更新を継続
        }
    }

    private void UpdateStereoMetersAndTelemetry(int fallbackSampleRate)
    {
        bool hasStereo = _audioService.TryGetLatestStereoSamples(_stereoLeftBuffer, _stereoRightBuffer, out int stereoSampleRate);
        int effectiveSampleRate = stereoSampleRate > 0 ? stereoSampleRate : fallbackSampleRate;

        AudioAnalysisSnapshot snapshot = hasStereo
            ? _audioAnalysisCalculator.Analyze(_stereoLeftBuffer, _stereoRightBuffer, _fftMagnitudeBuffer, effectiveSampleRate)
            : AudioAnalysisSnapshot.Empty;

        // 30fps スムーズメーター更新
        double targetPeakL = NormalizeDbToScale(snapshot.PeakLeftDb);
        double targetPeakR = NormalizeDbToScale(snapshot.PeakRightDb);
        double targetRmsL = NormalizeDbToScale(snapshot.RmsLeftDb);
        double targetRmsR = NormalizeDbToScale(snapshot.RmsRightDb);

        PeakLeftScale = SmoothMeter(PeakLeftScale, targetPeakL);
        PeakRightScale = SmoothMeter(PeakRightScale, targetPeakR);
        RmsLeftScale = SmoothMeter(RmsLeftScale, targetRmsL);
        RmsRightScale = SmoothMeter(RmsRightScale, targetRmsR);
        UpdatePeakHold(PeakLeftScale, ref _peakHoldLeftScale, ref _peakHoldLeftCount, nameof(PeakHoldLeftScale), nameof(PeakHoldLeftOffsetY));
        UpdatePeakHold(PeakRightScale, ref _peakHoldRightScale, ref _peakHoldRightCount, nameof(PeakHoldRightScale), nameof(PeakHoldRightOffsetY));

        double smoothedPhase = _phaseCorrelation + ((snapshot.PhaseCorrelation - _phaseCorrelation) * 0.35);
        PhaseCorrelation = smoothedPhase;
        PhasePositiveScale = smoothedPhase > 0.0 ? Math.Clamp(smoothedPhase, 0.0, 1.0) : 0.0;
        PhaseNegativeScale = smoothedPhase < 0.0 ? Math.Clamp(-smoothedPhase, 0.0, 1.0) : 0.0;
        IsPhaseNegative = smoothedPhase < -0.1;
        CrestFactorDb = snapshot.CrestFactorDb;

        AudioSignalPathInfo signalPath = _audioService.GetCurrentSignalPathInfo();
        AudioClipCount = signalPath.ClipCount;

        // リミッター GR バーは 30fps で滑らかに減衰表示（-12 dB フルスケール）
        // 消費型 API のピーク値を間引きフレーム間で取りこぼさないよう最大減衰量（最小値）を蓄積する
        _pendingLimiterGrTextDb = MathF.Min(_pendingLimiterGrTextDb, signalPath.LimiterGainReductionDb);
        double targetGrScale = Math.Clamp(-signalPath.LimiterGainReductionDb / 12.0, 0.0, 1.0);
        LimiterGrScale = SmoothMeter(LimiterGrScale, targetGrScale);
        IsLimiterGrActive = signalPath.LimiterGainReductionDb < -0.05f || LimiterGrScale > 0.01;

        // 数値テキストは ~10fps（3 フレームに 1 回）へ間引きして視認性を維持
        bool shouldUpdateText = (_telemetryTextThrottleCounter % 3) == 0;
        _telemetryTextThrottleCounter++;
        if (!shouldUpdateText)
        {
            return;
        }

        PhaseCorrelationText = FormatPhaseCorrelation(smoothedPhase);

        double maxPeakDb = Math.Max(snapshot.PeakLeftDb, snapshot.PeakRightDb);
        double maxRmsDb = Math.Max(snapshot.RmsLeftDb, snapshot.RmsRightDb);
        bool hasSignal = hasStereo && maxPeakDb > AudioAnalysisSnapshot.MinLevelDb + 1.0;

        PeakDbText = hasSignal ? $"{maxPeakDb:0.0}" : "-∞";
        RmsDbText = hasSignal ? $"{maxRmsDb:0.0}" : "-∞";
        CrestFactorText = hasSignal && snapshot.CrestFactorDb > 0.0 ? $"{snapshot.CrestFactorDb:0.0} dB" : "-- dB";
        CrestFactorStatus = ClassifyCrestFactorStatus(snapshot.CrestFactorDb, hasSignal);
        MomentaryLufsText = hasSignal && snapshot.MomentaryLufs > AudioAnalysisSnapshot.MinLufs + 0.5
            ? $"{snapshot.MomentaryLufs:0.0} LUFS"
            : "--.- LUFS";

        // 右ペイン：シグナルパス・リミッター GR 数値・スペクトル重心・3 帯域エネルギー比率
        (string srcLbl, string dspLbl, string outLbl, string badge, bool isBitExact, bool isResampled, string tooltip) =
            FormatSignalPathDisplay(signalPath);
        SignalSourceLabel = srcLbl;
        SignalDspLabel = dspLbl;
        SignalOutputLabel = outLbl;
        SignalPathBadgeText = badge;
        IsSignalPathBitExact = isBitExact;
        IsSignalPathResampled = isResampled;
        SignalPathDetailToolTip = tooltip;

        float reportedGrDb = _pendingLimiterGrTextDb;
        _pendingLimiterGrTextDb = 0.0f;
        LimiterGrText = reportedGrDb < -0.05f
            ? $"{reportedGrDb:0.0} dB"
            : "0.0 dB";

        SpectralCentroidText = FormatSpectralCentroid(snapshot.SpectralCentroidHz);

        double totalRatio = snapshot.LowBandRatio + snapshot.MidBandRatio + snapshot.HighBandRatio;
        if (totalRatio > 0.001)
        {
            LowBandRatio = snapshot.LowBandRatio;
            MidBandRatio = snapshot.MidBandRatio;
            HighBandRatio = snapshot.HighBandRatio;
            int lowPct = (int)Math.Round(snapshot.LowBandRatio * 100.0);
            int midPct = (int)Math.Round(snapshot.MidBandRatio * 100.0);
            int highPct = Math.Max(0, 100 - lowPct - midPct);
            LowBandPercentText = $"{lowPct}%";
            MidBandPercentText = $"{midPct}%";
            HighBandPercentText = $"{highPct}%";
            LowBandGridLength = new GridLength(Math.Max(0.01, snapshot.LowBandRatio), GridUnitType.Star);
            MidBandGridLength = new GridLength(Math.Max(0.01, snapshot.MidBandRatio), GridUnitType.Star);
            HighBandGridLength = new GridLength(Math.Max(0.01, snapshot.HighBandRatio), GridUnitType.Star);
        }
        else
        {
            LowBandRatio = 0.0;
            MidBandRatio = 0.0;
            HighBandRatio = 0.0;
            LowBandPercentText = "0%";
            MidBandPercentText = "0%";
            HighBandPercentText = "0%";
            LowBandGridLength = new GridLength(1, GridUnitType.Star);
            MidBandGridLength = new GridLength(1, GridUnitType.Star);
            HighBandGridLength = new GridLength(1, GridUnitType.Star);
        }
    }

    private static double SmoothMeter(double current, double target)
    {
        return target > current
            ? current + ((target - current) * 0.55)
            : current - ((current - target) * 0.14);
    }

    private void UpdatePeakHold(double currentLevel, ref double holdValue, ref int holdFrames, string scalePropertyName, string offsetPropertyName)
    {
        double nextHold = holdValue;
        if (currentLevel >= holdValue)
        {
            nextHold = currentLevel;
            holdFrames = 14;
        }
        else if (holdFrames > 0)
        {
            holdFrames--;
        }
        else
        {
            nextHold = Math.Max(currentLevel, holdValue - 0.025);
        }

        if (Math.Abs(nextHold - holdValue) > 1e-4)
        {
            holdValue = nextHold;
            OnPropertyChanged(scalePropertyName);
            OnPropertyChanged(offsetPropertyName);
        }
    }

    private void UpdateFftHeaderMetadata(int sampleRate)
    {
        if (sampleRate > 0 && sampleRate != _lastFftSampleRate)
        {
            _lastFftSampleRate = sampleRate;
            string srText = (sampleRate % 1000 == 0)
                ? $"{sampleRate / 1000}kHz"
                : $"{sampleRate / 1000.0:0.#}kHz";
            FftSpecText = $"FFT {SpectrumFftMagnitudeLength * 2}pt · Hamming · {srText}";
            TopFrequencyLabel = sampleRate >= 88200 ? "20kHz" : "16kHz";
        }

        if (_showPeakFrequency)
        {
            (double freqHz, string noteName) = _audioAnalysisCalculator.CalculateDominantFrequency(_fftMagnitudeBuffer, sampleRate);
            if (freqHz > 0.0)
            {
                PeakFrequencyText = string.IsNullOrEmpty(noteName)
                    ? $"PEAK {freqHz:0.0} Hz"
                    : $"PEAK {freqHz:0.0} Hz ({noteName})";
            }
            else
            {
                PeakFrequencyText = "PEAK --";
            }
        }
    }

    private static void SmoothAuxBars(ReadOnlySpan<double> source, double[] target)
    {
        int count = Math.Min(source.Length, target.Length);
        for (int i = 0; i < count; i++)
        {
            double current = target[i];
            double next = Math.Min(78.0, source[i]);
            target[i] = next > current
                ? current + ((next - current) * 0.45)
                : current - ((current - next) * 0.075);
        }
    }

    private void OnSpectrumTimerTick(object? sender, EventArgs e)
    {
        PollSpectrumOnce();
    }

    private void UpdateSpectrumTimerState()
    {
        if (_spectrumTimer == null)
        {
            return;
        }

        bool shouldRun = !_disposed && IsSpectrumVisible && IsPlaying;
        if (shouldRun)
        {
            if (!_spectrumTimer.IsEnabled)
            {
                _spectrumTimer.Start();
            }
        }
        else if (_spectrumTimer.IsEnabled)
        {
            _spectrumTimer.Stop();
        }
    }

    private bool IsMainWindowMinimized()
    {
        var app = System.Windows.Application.Current;
        if (app == null)
        {
            return _isWindowMinimized;
        }

        if (!app.Dispatcher.CheckAccess())
        {
            return _isWindowMinimized;
        }

        bool minimized = app.MainWindow?.WindowState == WindowState.Minimized;
        _isWindowMinimized = minimized;
        return minimized;
    }

    private void ApplySpectrumValues(ReadOnlySpan<double> bars, int expectedGeneration)
    {
        if (expectedGeneration != Volatile.Read(ref _spectrumGeneration))
        {
            return;
        }

        int count = Math.Min(bars.Length, SpectrumValues.Count);
        for (int i = 0; i < count; i++)
        {
            var item = SpectrumValues[i];
            double current = item.Value;
            double target = Math.Min(78.0, bars[i]);
            item.Value = target > current
                ? current + ((target - current) * 0.45)
                : current - ((current - target) * 0.075);

            if (item.Value >= item.PeakValue)
            {
                item.PeakValue = item.Value;
                item.PeakHoldCount = 14;
            }
            else if (item.PeakHoldCount > 0)
            {
                item.PeakHoldCount--;
            }
            else
            {
                item.PeakValue = Math.Max(item.Value, item.PeakValue - 1.3);
            }

            if (i < _currentSpectrumBars.Length)
            {
                _currentSpectrumBars[i] = item.Value;
                _peakSpectrumBars[i] = item.PeakValue;
            }
        }
    }

    private void OnFftCalculated(object? sender, FftCalculatedEventArgs e)
    {
        if (!IsSpectrumVisible || IsMainWindowMinimized()) return;

        DateTime now = DateTime.UtcNow;
        if (now - _lastSpectrumUpdateTime < _spectrumUpdateInterval) return;

        _lastSpectrumUpdateTime = now;
        UpdateSpectrum(e.Magnitudes, e.SampleRate);
    }

    private void ResetSpectrum()
    {
        Interlocked.Increment(ref _spectrumGeneration);

        RunOnUiThread(() =>
        {
            foreach (var item in SpectrumValues)
            {
                item.Value = 0.0;
                item.PeakValue = 0.0;
                item.PeakHoldCount = 0;
            }

            Array.Clear(_currentSpectrumBars, 0, _currentSpectrumBars.Length);
            Array.Clear(_peakSpectrumBars, 0, _peakSpectrumBars.Length);
            Array.Clear(_smoothedMidBars, 0, _smoothedMidBars.Length);
            Array.Clear(_smoothedSideBars, 0, _smoothedSideBars.Length);
            Array.Clear(_stereoLeftBuffer, 0, _stereoLeftBuffer.Length);
            Array.Clear(_stereoRightBuffer, 0, _stereoRightBuffer.Length);
            _telemetryTextThrottleCounter = 0;
            _pendingLimiterGrTextDb = 0.0f;
            PhaseCorrelation = 0.0;
            PhasePositiveScale = 0.0;
            PhaseNegativeScale = 0.0;
            IsPhaseNegative = false;
            PhaseCorrelationText = "+0.00";
            PeakLeftScale = 0.0;
            PeakRightScale = 0.0;
            RmsLeftScale = 0.0;
            RmsRightScale = 0.0;
            _peakHoldLeftScale = 0.0;
            _peakHoldRightScale = 0.0;
            _peakHoldLeftCount = 0;
            _peakHoldRightCount = 0;
            OnPropertyChanged(nameof(PeakHoldLeftScale));
            OnPropertyChanged(nameof(PeakHoldRightScale));
            OnPropertyChanged(nameof(PeakHoldLeftOffsetY));
            OnPropertyChanged(nameof(PeakHoldRightOffsetY));
            PeakDbText = "-∞";
            RmsDbText = "-∞";
            CrestFactorDb = 0.0;
            CrestFactorText = "-- dB";
            CrestFactorStatus = "--";
            MomentaryLufsText = "--.- LUFS";
            SignalSourceLabel = "--";
            SignalDspLabel = "--";
            SignalOutputLabel = "--";
            SignalPathBadgeText = string.Empty;
            IsSignalPathBitExact = false;
            IsSignalPathResampled = false;
            SignalPathDetailToolTip = string.Empty;
            LimiterGrScale = 0.0;
            LimiterGrText = "0.0 dB";
            IsLimiterGrActive = false;
            SpectralCentroidText = "-- Hz";
            LowBandRatio = 0.0;
            MidBandRatio = 0.0;
            HighBandRatio = 0.0;
            LowBandPercentText = "0%";
            MidBandPercentText = "0%";
            HighBandPercentText = "0%";
            LowBandGridLength = new GridLength(1, GridUnitType.Star);
            MidBandGridLength = new GridLength(1, GridUnitType.Star);
            HighBandGridLength = new GridLength(1, GridUnitType.Star);
            PeakFrequencyText = "PEAK --";
            SpectrumResetRevision++;
            SpectrumFrameRevision++;
        });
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
            ResetSpectrum();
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
            Volume = (float)domainEvent.Volume;
            IsMuted = domainEvent.IsMuted;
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
        FlushPendingSpectrumSettingsPersistence();

        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        _spectrumTimer.Stop();
        _spectrumTimer.Tick -= OnSpectrumTimerTick;

        _audioService.TrackChanged -= OnAudioServiceTrackChanged;
        _audioService.PlaybackStateChanged -= OnAudioServicePlaybackStateChanged;
        _audioService.PlaylistChanged -= OnAudioServicePlaylistChanged;
        _audioService.VolumeChanged -= OnAudioServiceVolumeChanged;
        _audioService.MutedChanged -= OnAudioServiceMutedChanged;
        _audioService.PositionChanged -= OnAudioServicePositionChanged;
        _audioService.ShuffleChanged -= OnAudioServiceShuffleChanged;
        _audioService.RepeatChanged -= OnAudioServiceRepeatChanged;
        _audioService.QueueSourceNameChanged -= OnAudioServiceQueueSourceNameChanged;
        _audioService.TrackPlaybackEnded -= OnAudioServiceTrackPlaybackEnded;
        _audioEngine.FftCalculated -= OnFftCalculated;

        _eventBus.Unsubscribe<TrackChangedEvent>(HandleAsync);
        _eventBus.Unsubscribe<PlaybackStateChangedEvent>(HandleAsync);
        _eventBus.Unsubscribe<VolumeChangedEvent>(HandleAsync);

        GC.SuppressFinalize(this);
    }

    #endregion
}
