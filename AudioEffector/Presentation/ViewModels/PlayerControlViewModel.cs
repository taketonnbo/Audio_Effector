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
    private bool _isUpdatingProgressInternally;
    private bool _isDraggingProgress;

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
    private ObservableCollection<TrackItemViewModel> _userQueueItems = new();
    private ObservableCollection<Track> _albumQueue = new();
    private ObservableCollection<TrackItemViewModel> _albumQueueItems = new();
    private ObservableCollection<Track> _playHistory = new();
    private ObservableCollection<TrackItemViewModel> _playHistoryItems = new();
    private int _selectedQueueTabIndex;
    private ObservableCollection<Track> _playbackListTracks = new();
    private ObservableCollection<TrackItemViewModel> _playbackListTrackItems = new();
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
                SpectrumAnalyzer.SetPlayingState(value);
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
                _appAudioService.SetRepeatEnabled(value);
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
            var previous = _userQueue;
            var next = value ?? new ObservableCollection<Track>();
            if (SetProperty(ref _userQueue, next))
            {
                if (previous != null)
                {
                    previous.CollectionChanged -= OnUserQueueCollectionChanged;
                }

                _userQueue.CollectionChanged += OnUserQueueCollectionChanged;
                RebuildUserQueueItems();
                OnPropertyChanged(nameof(HasUserQueue));
                OnPropertyChanged(nameof(UserQueueCountText));
            }
        }
    }

    /// <summary>
    /// ユーザーが手動で追加した予約キューの表示用 ViewModel コレクション
    /// </summary>
    public ObservableCollection<TrackItemViewModel> UserQueueItems
    {
        get => _userQueueItems;
        private set => SetProperty(ref _userQueueItems, value);
    }

    /// <summary>
    /// アルバムから引き続いて再生される予定のキュー
    /// </summary>
    public ObservableCollection<Track> AlbumQueue
    {
        get => _albumQueue;
        set
        {
            var previous = _albumQueue;
            var next = value ?? new ObservableCollection<Track>();
            if (SetProperty(ref _albumQueue, next))
            {
                if (previous != null)
                {
                    previous.CollectionChanged -= OnAlbumQueueCollectionChanged;
                }

                _albumQueue.CollectionChanged += OnAlbumQueueCollectionChanged;
                RebuildAlbumQueueItems();
                OnPropertyChanged(nameof(HasAlbumQueue));
                OnPropertyChanged(nameof(AlbumQueueCountText));
                OnPropertyChanged(nameof(AlbumQueueTitle));
            }
        }
    }

    /// <summary>
    /// アルバムから引き続いて再生される予定のキューの表示用 ViewModel コレクション
    /// </summary>
    public ObservableCollection<TrackItemViewModel> AlbumQueueItems
    {
        get => _albumQueueItems;
        private set => SetProperty(ref _albumQueueItems, value);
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
        set
        {
            var previous = _playHistory;
            var next = value ?? new ObservableCollection<Track>();
            if (SetProperty(ref _playHistory, next))
            {
                if (previous != null)
                {
                    previous.CollectionChanged -= OnPlayHistoryCollectionChanged;
                }

                _playHistory.CollectionChanged += OnPlayHistoryCollectionChanged;
                RebuildPlayHistoryItems();
            }
        }
    }

    /// <summary>
    /// 再生終了した楽曲の履歴表示用 ViewModel コレクション（直近100件、最新が先頭）
    /// </summary>
    public ObservableCollection<TrackItemViewModel> PlayHistoryItems
    {
        get => _playHistoryItems;
        private set => SetProperty(ref _playHistoryItems, value);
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
    /// 現在画面右ペインに表示されているトラックのコレクション
    /// </summary>
    public ObservableCollection<Track> PlaybackListTracks
    {
        get => _playbackListTracks;
        set
        {
            if (SetProperty(ref _playbackListTracks, value))
            {
                RebuildPlaybackListTrackItems();
                SyncTrackPlayingStates(_currentTrack);
                OnPropertyChanged(nameof(PlaybackListTracksCountText));
            }
        }
    }

    /// <summary>
    /// 現在画面右ペインに表示されているトラックの表示用 ViewModel コレクション
    /// </summary>
    public ObservableCollection<TrackItemViewModel> PlaybackListTrackItems
    {
        get => _playbackListTrackItems;
        private set => SetProperty(ref _playbackListTrackItems, value);
    }

    private void RebuildPlaybackListTrackItems()
    {
        PlaybackListTrackItems = BuildTrackItemCollection(_playbackListTracks);
    }

    private void RebuildUserQueueItems()
    {
        UserQueueItems = BuildTrackItemCollection(_userQueue);
    }

    private void RebuildAlbumQueueItems()
    {
        AlbumQueueItems = BuildTrackItemCollection(_albumQueue);
    }

    private void RebuildPlayHistoryItems()
    {
        PlayHistoryItems = BuildTrackItemCollection(_playHistory);
    }

    private ObservableCollection<TrackItemViewModel> BuildTrackItemCollection(ObservableCollection<Track>? source)
    {
        if (source == null || source.Count == 0)
        {
            return new ObservableCollection<TrackItemViewModel>();
        }

        var items = new ObservableCollection<TrackItemViewModel>();
        foreach (var track in source)
        {
            if (track != null)
            {
                items.Add(ResolveTrackItem(track));
            }
        }

        return items;
    }

    private void OnUserQueueCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RebuildUserQueueItems();
        OnPropertyChanged(nameof(HasUserQueue));
        OnPropertyChanged(nameof(UserQueueCountText));
    }

    private void OnAlbumQueueCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RebuildAlbumQueueItems();
        OnPropertyChanged(nameof(HasAlbumQueue));
        OnPropertyChanged(nameof(AlbumQueueCountText));
        OnPropertyChanged(nameof(AlbumQueueTitle));
    }

    private void OnPlayHistoryCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RebuildPlayHistoryItems();
    }

    private TrackItemViewModel ResolveTrackItem(Track track) =>
        _trackItemResolver?.Invoke(track) ?? new TrackItemViewModel(track);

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

        // イベント購読登録
        _userQueue.CollectionChanged += OnUserQueueCollectionChanged;
        _albumQueue.CollectionChanged += OnAlbumQueueCollectionChanged;
        _playHistory.CollectionChanged += OnPlayHistoryCollectionChanged;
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
        var trackList = tracks.ToList();
        PlaybackListName = name;
        PlaybackListSubtitle = subtitle;
        AlbumQueueSourceName = name ?? string.Empty;
        PlaybackListTracks = new ObservableCollection<Track>(trackList);
        if (updateAudioService)
        {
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

    /// <summary>
    /// 指定されたトラックを再生します
    /// </summary>
    /// <param name="obj">再生対象のトラック</param>
    public void PlayTrack(object? obj)
    {
        if (LibraryViewModel.UnwrapTrack(obj) is not Track track) return;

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
        if (LibraryViewModel.UnwrapTrack(obj) is not Track track) return;
        _appAudioService.EnqueueTracks(new[] { track }, playNext: true);
        _toastService?.ShowInfo($"「{track.Title}」を次に再生に追加しました");
    }

    /// <summary>
    /// 指定されたトラックを再生キューの末尾に追加します
    /// </summary>
    /// <param name="obj">追加対象のトラック</param>
    public void EnqueueTrack(object? obj)
    {
        if (LibraryViewModel.UnwrapTrack(obj) is not Track track) return;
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

        if (PlayQueue.Count <= 1 && PlayQueue.Contains(track))
        {
            ClearQueue();
            return;
        }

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
        CurrentTrack = null;
        TotalTimeDisplay = "00:00";
        CurrentTimeDisplay = "00:00";
        Progress = 0.0;
        NowPlayingImage = null;
        _ = _appAudioService.ClearQueueAsync();
    }

    /// <summary>
    /// 予約キューのみを全クリアします
    /// </summary>
    public void ClearUserQueue()
    {
        _appAudioService.ClearUserQueue();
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
        if (_playbackListTrackItems != null)
        {
            foreach (var trackItem in _playbackListTrackItems)
            {
                if (trackItem == null) continue;
                bool shouldBePlaying = currentTrack != null && IsSameTrack(trackItem.Model, currentTrack);
                if (trackItem.IsPlaying != shouldBePlaying)
                {
                    trackItem.SetPlaying(shouldBePlaying);
                }
            }
        }

        if (PlaybackListTracks != null && _trackItemResolver != null)
        {
            foreach (var track in PlaybackListTracks)
            {
                if (track == null) continue;
                var item = _trackItemResolver(track);
                bool shouldBePlaying = currentTrack != null && IsSameTrack(track, currentTrack);
                if (item.IsPlaying != shouldBePlaying)
                {
                    item.SetPlaying(shouldBePlaying);
                }
            }
        }

        if (PlayQueue != null && _trackItemResolver != null)
        {
            foreach (var track in PlayQueue)
            {
                if (track == null) continue;
                var item = _trackItemResolver(track);
                bool shouldBePlaying = currentTrack != null && IsSameTrack(track, currentTrack);
                if (item.IsPlaying != shouldBePlaying)
                {
                    item.SetPlaying(shouldBePlaying);
                }
            }
        }

        if (currentTrack != null && _trackItemResolver != null)
        {
            var currentItem = _trackItemResolver(currentTrack);
            if (!currentItem.IsPlaying)
            {
                currentItem.SetPlaying(true);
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
