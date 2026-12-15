using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Views;
using Microsoft.Extensions.DependencyInjection;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 左側メイン画面「リスニング統計」ビューを担当する ViewModel
/// 期間フィルタ別の KPI サマリ、曲・アーティスト・アルバム TOP 10 ランキング、
/// 日別・月別再生推移、時間帯別・曜日別傾向、および再生・プレイリスト作成・画面遷移アクションを提供します
/// </summary>
public sealed class LibraryStatsViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    /// 各ランキングの既定表示件数（TOP 10）
    /// </summary>
    public const int DefaultTopCount = LibraryStatsApplicationService.DefaultTopCount;

    private static readonly (DayOfWeek Day, string ShortLabel, string FullLabel)[] OrderedDayOfWeekLabels =
    [
        (DayOfWeek.Monday, "月", "月曜日"),
        (DayOfWeek.Tuesday, "火", "火曜日"),
        (DayOfWeek.Wednesday, "水", "水曜日"),
        (DayOfWeek.Thursday, "木", "木曜日"),
        (DayOfWeek.Friday, "金", "金曜日"),
        (DayOfWeek.Saturday, "土", "土曜日"),
        (DayOfWeek.Sunday, "日", "日曜日"),
    ];

    private readonly LibraryStatsApplicationService _libraryStatsService;
    private readonly ListeningStatsApplicationService _listeningStatsService;
    private readonly LibraryViewModel _libraryViewModel;
    private readonly IAudioService _audioService;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly PlaylistViewModel? _playlistViewModel;
    private readonly IDialogService _dialogService;
    private readonly IToastService? _toastService;
    private readonly Func<string, string?> _playlistNamePrompt;
    private readonly Action<string, string, bool> _messageNotifier;

    private readonly StatsCommand _selectPeriodFilterCommand;
    private readonly StatsCommand _playTopTracksCommand;
    private readonly StatsCommand _createTopTracksPlaylistCommand;
    private readonly StatsCommand _playTrackCommand;
    private readonly StatsCommand _playNextTrackCommand;
    private readonly StatsCommand _enqueueTrackCommand;
    private readonly StatsCommand _addTrackToPlaylistCommand;
    private readonly StatsCommand _navigateToArtistCommand;
    private readonly StatsCommand _navigateToAlbumCommand;
    private readonly StatsCommand _selectArtistRankingCommand;
    private readonly StatsCommand _selectAlbumRankingCommand;
    private readonly StatsCommand _selectDailyTrendCommand;
    private readonly StatsCommand _selectMonthlyTrendCommand;
    private readonly StatsCommand _selectHourlyHabitCommand;
    private readonly StatsCommand _selectDayOfWeekHabitCommand;
    private readonly StatsCommand _refreshCommand;

    private sealed class StatsCommand : ICommand
    {
        private readonly Action<object?> _execute;
        private readonly Predicate<object?>? _canExecute;

        public StatsCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => _canExecute == null || _canExecute(parameter);

        public void Execute(object? parameter) => _execute(parameter);

        public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }

    private StatsPeriodFilter _selectedPeriodFilter = StatsPeriodFilter.AllTime;
    private LibraryStatsSnapshot? _currentSnapshot;
    private bool _isArtistRankingSelected = true;
    private bool _isMonthlyTrendSelected = true;
    private bool _isDayOfWeekHabitSelected;
    private bool _isActiveView;
    private bool _isDirty = true;
    private int _isDeferredRefreshScheduled;
    private bool _disposed;

    /// <summary>よく聴く曲 TOP 10 コレクション</summary>
    public ObservableCollection<LibraryStatsTrackItemViewModel> TopTracks { get; } = new();

    /// <summary>よく聴くアーティスト TOP 10 コレクション</summary>
    public ObservableCollection<LibraryStatsArtistItemViewModel> TopArtists { get; } = new();

    /// <summary>よく聴くアルバム TOP 10 コレクション</summary>
    public ObservableCollection<LibraryStatsAlbumItemViewModel> TopAlbums { get; } = new();

    /// <summary>現在表示中の再生推移グラフバー一覧（日別または月別）</summary>
    public ObservableCollection<LibraryStatsChartBarViewModel> TrendBars { get; } = new();

    /// <summary>現在表示中のリスニング傾向グラフバー一覧（時間帯別または曜日別）</summary>
    public ObservableCollection<LibraryStatsChartBarViewModel> HabitBars { get; } = new();

    /// <summary>
    /// 再生リスト更新および再生開始を要求するイベント（対象トラック群, 開始トラック, リスト名, サブタイトル）
    /// </summary>
    public event Action<IReadOnlyList<Track>, Track?, string, string>? PlaybackRequested;

    /// <summary>
    /// 再生キューへの追加を要求するイベント（対象トラック群, playNext: true なら次に再生）
    /// </summary>
    public event Action<IReadOnlyList<Track>, bool>? EnqueueRequested;

    /// <summary>
    /// 指定アーティスト画面への遷移を要求するイベント（アーティスト名）
    /// </summary>
    public event Action<string>? ArtistNavigationRequested;

    /// <summary>
    /// 指定アルバム詳細画面への遷移を要求するイベント（対象アルバム）
    /// </summary>
    public event Action<Album>? AlbumNavigationRequested;

    /// <summary>
    /// 選択中の集計期間フィルタ（今週／今月／今年／全期間）
    /// </summary>
    public StatsPeriodFilter SelectedPeriodFilter
    {
        get => _selectedPeriodFilter;
        set
        {
            if (SetProperty(ref _selectedPeriodFilter, value))
            {
                _isMonthlyTrendSelected = IsMonthlyTrendAvailable
                    && value is StatsPeriodFilter.ThisYear or StatsPeriodFilter.AllTime;
                NotifyPeriodPropertiesChanged();
                OnPropertyChanged(nameof(IsDailyTrendSelected));
                OnPropertyChanged(nameof(IsMonthlyTrendSelected));
                OnPropertyChanged(nameof(TrendChartTitle));
                _selectMonthlyTrendCommand.RaiseCanExecuteChanged();
                Refresh();
            }
        }
    }

    /// <summary>「今週」フィルタが選択されているかどうか</summary>
    public bool IsThisWeekSelected => _selectedPeriodFilter == StatsPeriodFilter.ThisWeek;

    /// <summary>「今月」フィルタが選択されているかどうか</summary>
    public bool IsThisMonthSelected => _selectedPeriodFilter == StatsPeriodFilter.ThisMonth;

    /// <summary>「今年」フィルタが選択されているかどうか</summary>
    public bool IsThisYearSelected => _selectedPeriodFilter == StatsPeriodFilter.ThisYear;

    /// <summary>「全期間」フィルタが選択されているかどうか</summary>
    public bool IsAllTimeSelected => _selectedPeriodFilter == StatsPeriodFilter.AllTime;

    /// <summary>選択中期間の日本語表示名</summary>
    public string SelectedPeriodDisplayName => GetPeriodDisplayName(_selectedPeriodFilter);

    /// <summary>選択期間内に 1 件以上の再生データが存在するかどうか</summary>
    public bool HasData => _currentSnapshot?.HasData == true;

    /// <summary>選択期間内の再生データが 0 件かどうか</summary>
    public bool IsEmpty => !HasData;

    /// <summary>よく聴く曲 TOP 10 にデータが存在するかどうか</summary>
    public bool HasTopTracks => TopTracks.Count > 0;

    /// <summary>よく聴くアーティスト TOP 10 にデータが存在するかどうか</summary>
    public bool HasTopArtists => TopArtists.Count > 0;

    /// <summary>よく聴くアルバム TOP 10 にデータが存在するかどうか</summary>
    public bool HasTopAlbums => TopAlbums.Count > 0;

    /// <summary>エンプティ状態の見出し文言</summary>
    public string EmptyStateTitle => _selectedPeriodFilter == StatsPeriodFilter.AllTime
        ? "リスニング統計データがありません"
        : string.Format(CultureInfo.InvariantCulture, "「{0}」の再生データがありません", SelectedPeriodDisplayName);

    /// <summary>エンプティ状態の補足説明文言</summary>
    public string EmptyStateMessage => _selectedPeriodFilter == StatsPeriodFilter.AllTime
        ? "楽曲を最後まで再生すると、再生回数・ランキング・視聴傾向がここに自動集計されます。"
        : "他の期間フィルタへ切り替えるか、楽曲を再生して統計データを蓄積してください。";

    /// <summary>総再生回数</summary>
    public int TotalPlayCount => _currentSnapshot?.Summary.TotalPlayCount ?? 0;

    /// <summary>総再生回数の表示文字列</summary>
    public string TotalPlayCountDisplay =>
        string.Format(CultureInfo.InvariantCulture, "{0:N0} 回", TotalPlayCount);

    /// <summary>日平均再生時間の表示文字列</summary>
    public string DailyAverageListeningDurationDisplay =>
        string.Format(
            CultureInfo.InvariantCulture,
            "日平均 {0}",
            ListeningStatsViewModel.FormatDuration(_currentSnapshot?.Summary.DailyAverageListeningDuration ?? TimeSpan.Zero));

    /// <summary>累計再生時間の表示文字列</summary>
    public string TotalListeningDurationDisplay =>
        ListeningStatsViewModel.FormatDuration(_currentSnapshot?.Summary.TotalListeningDuration ?? TimeSpan.Zero);

    /// <summary>ユニーク再生曲数の表示文字列</summary>
    public string UniqueTrackCountDisplay =>
        string.Format(CultureInfo.InvariantCulture, "{0:N0} 曲", _currentSnapshot?.Summary.UniqueTrackCount ?? 0);

    /// <summary>ユニークアーティスト数・アルバム数の内訳表示文字列</summary>
    public string UniqueLibraryBreakdownDisplay =>
        string.Format(
            CultureInfo.InvariantCulture,
            "{0:N0} アーティスト / {1:N0} アルバム",
            _currentSnapshot?.Summary.UniqueArtistCount ?? 0,
            _currentSnapshot?.Summary.UniqueAlbumCount ?? 0);

    /// <summary>トップアーティスト名表示文字列</summary>
    public string TopArtistNameDisplay =>
        !string.IsNullOrWhiteSpace(_currentSnapshot?.Summary.TopArtistName)
            ? _currentSnapshot!.Summary.TopArtistName
            : "—";

    /// <summary>トップアーティスト再生回数表示文字列</summary>
    public string TopArtistPlayCountDisplay =>
        (_currentSnapshot?.Summary.TopArtistPlayCount ?? 0) > 0
            ? string.Format(CultureInfo.InvariantCulture, "{0:N0} 回再生", _currentSnapshot!.Summary.TopArtistPlayCount)
            : "再生データなし";

    /// <summary>右カラムランキングでアーティスト表示が選択されているかどうか</summary>
    public bool IsArtistRankingSelected
    {
        get => _isArtistRankingSelected;
        set
        {
            if (SetProperty(ref _isArtistRankingSelected, value))
            {
                OnPropertyChanged(nameof(IsAlbumRankingSelected));
            }
        }
    }

    /// <summary>右カラムランキングでアルバム表示が選択されているかどうか</summary>
    public bool IsAlbumRankingSelected => !_isArtistRankingSelected;

    /// <summary>現在の集計期間で月別推移が提供可能かどうか</summary>
    public bool IsMonthlyTrendAvailable => StatsDateRange.SupportsMonthlyTrendForFilter(_selectedPeriodFilter);

    /// <summary>再生推移グラフで月別表示が選択されているかどうか</summary>
    public bool IsMonthlyTrendSelected
    {
        get => _isMonthlyTrendSelected;
        set
        {
            bool coercedValue = value && IsMonthlyTrendAvailable;
            if (SetProperty(ref _isMonthlyTrendSelected, coercedValue))
            {
                OnPropertyChanged(nameof(IsDailyTrendSelected));
                OnPropertyChanged(nameof(TrendChartTitle));
                RebuildTrendBars();
            }
        }
    }

    /// <summary>再生推移グラフで日別表示が選択されているかどうか</summary>
    public bool IsDailyTrendSelected => !_isMonthlyTrendSelected;

    /// <summary>再生推移グラフの見出し文字列</summary>
    public string TrendChartTitle => _isMonthlyTrendSelected ? "月別の再生推移" : "日別の再生推移";

    /// <summary>リスニング傾向グラフで曜日別表示が選択されているかどうか</summary>
    public bool IsDayOfWeekHabitSelected
    {
        get => _isDayOfWeekHabitSelected;
        set
        {
            if (SetProperty(ref _isDayOfWeekHabitSelected, value))
            {
                OnPropertyChanged(nameof(IsHourlyHabitSelected));
                OnPropertyChanged(nameof(HabitPeakInsight));
                RebuildHabitBars();
            }
        }
    }

    /// <summary>リスニング傾向グラフで時間帯別表示が選択されているかどうか</summary>
    public bool IsHourlyHabitSelected => !_isDayOfWeekHabitSelected;

    /// <summary>現在選択中のリスニング傾向（時間帯別または曜日別）のピークインサイト文言</summary>
    public string HabitPeakInsight
    {
        get
        {
            if (_currentSnapshot == null)
            {
                return "再生データが蓄積されると傾向が表示されます。";
            }

            ListeningHabitDistribution habits = _currentSnapshot.Habits;
            if (_isDayOfWeekHabitSelected)
            {
                return habits.PeakDayOfWeek.HasValue
                    ? string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}が最もよく聴かれています（{1:N0} 回）",
                        GetDayOfWeekFullLabel(habits.PeakDayOfWeek.Value),
                        habits.PeakDayOfWeekPlayCount)
                    : "再生データが蓄積されると、よく聴く曜日の傾向が表示されます。";
            }

            return habits.PeakHour.HasValue
                ? string.Format(
                    CultureInfo.InvariantCulture,
                    "{0:00}:00 台が最もよく聴かれています（{1:N0} 回）",
                    habits.PeakHour.Value,
                    habits.PeakHourPlayCount)
                : "再生データが蓄積されると、よく聴く時間帯の傾向が表示されます。";
        }
    }

    /// <summary>
    /// 統計ビューが現在画面上に表示中かどうか（非表示時は更新を遅延します）
    /// </summary>
    public bool IsActiveView
    {
        get => _isActiveView;
        set
        {
            if (SetProperty(ref _isActiveView, value) && value && _isDirty)
            {
                _isDirty = false;
                Refresh();
            }
        }
    }

    /// <summary>プレイリスト ViewModel への参照</summary>
    public PlaylistViewModel? Playlist => _playlistViewModel ?? _libraryViewModel.Playlist;

    /// <summary>期間フィルタを選択するコマンド</summary>
    public ICommand SelectPeriodFilterCommand => _selectPeriodFilterCommand;

    /// <summary>表示中のよく聴く曲 TOP 10 を先頭から連続再生するコマンド</summary>
    public ICommand PlayTopTracksCommand => _playTopTracksCommand;

    /// <summary>表示中のよく聴く曲 TOP 10 から新規プレイリストを作成するコマンド</summary>
    public ICommand CreateTopTracksPlaylistCommand => _createTopTracksPlaylistCommand;

    /// <summary>指定されたランキング楽曲を即時再生するコマンド</summary>
    public ICommand PlayTrackCommand => _playTrackCommand;

    /// <summary>指定されたランキング楽曲を次に再生するコマンド</summary>
    public ICommand PlayNextTrackCommand => _playNextTrackCommand;

    /// <summary>指定されたランキング楽曲を再生キュー末尾に追加するコマンド</summary>
    public ICommand EnqueueTrackCommand => _enqueueTrackCommand;

    /// <summary>指定されたランキング楽曲を既存プレイリストへ追加するダイアログを開くコマンド</summary>
    public ICommand AddTrackToPlaylistCommand => _addTrackToPlaylistCommand;

    /// <summary>指定されたアーティスト（または楽曲のアーティスト）画面へ遷移するコマンド</summary>
    public ICommand NavigateToArtistCommand => _navigateToArtistCommand;

    /// <summary>指定されたアルバム詳細画面へ遷移するコマンド</summary>
    public ICommand NavigateToAlbumCommand => _navigateToAlbumCommand;

    /// <summary>右カラムランキングをアーティスト表示へ切り替えるコマンド</summary>
    public ICommand SelectArtistRankingCommand => _selectArtistRankingCommand;

    /// <summary>右カラムランキングをアルバム表示へ切り替えるコマンド</summary>
    public ICommand SelectAlbumRankingCommand => _selectAlbumRankingCommand;

    /// <summary>推移グラフを日別表示へ切り替えるコマンド</summary>
    public ICommand SelectDailyTrendCommand => _selectDailyTrendCommand;

    /// <summary>推移グラフを月別表示へ切り替えるコマンド</summary>
    public ICommand SelectMonthlyTrendCommand => _selectMonthlyTrendCommand;

    /// <summary>傾向グラフを時間帯別表示へ切り替えるコマンド</summary>
    public ICommand SelectHourlyHabitCommand => _selectHourlyHabitCommand;

    /// <summary>傾向グラフを曜日別表示へ切り替えるコマンド</summary>
    public ICommand SelectDayOfWeekHabitCommand => _selectDayOfWeekHabitCommand;

    /// <summary>統計データを最新状態へ再読み込みするコマンド</summary>
    public ICommand RefreshCommand => _refreshCommand;

    /// <summary>
    /// <see cref="LibraryStatsViewModel"/> を初期化します
    /// </summary>
    /// <param name="libraryStatsService">ライブラリ全体統計集計サービス</param>
    /// <param name="listeningStatsService">再生統計更新通知サービス</param>
    /// <param name="libraryViewModel">ライブラリ ViewModel</param>
    /// <param name="audioService">音声再生サービス</param>
    /// <param name="uiDispatcher">UI スレッドディスパッチャー</param>
    /// <param name="playlistViewModel">プレイリスト ViewModel（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    [ActivatorUtilitiesConstructor]
    public LibraryStatsViewModel(
        LibraryStatsApplicationService libraryStatsService,
        ListeningStatsApplicationService listeningStatsService,
        LibraryViewModel libraryViewModel,
        IAudioService audioService,
        IUiDispatcher uiDispatcher,
        PlaylistViewModel? playlistViewModel = null,
        IToastService? toastService = null,
        IDialogService? dialogService = null)
        : this(
            libraryStatsService,
            listeningStatsService,
            libraryViewModel,
            audioService,
            uiDispatcher,
            playlistViewModel,
            playlistNamePrompt: null,
            messageNotifier: null,
            toastService: toastService,
            dialogService: dialogService)
    {
    }

    /// <summary>
    /// テスト用にダイアログ入力および通知デリゲートを差し替えて <see cref="LibraryStatsViewModel"/> を初期化します
    /// </summary>
    /// <param name="libraryStatsService">ライブラリ全体統計集計サービス</param>
    /// <param name="listeningStatsService">再生統計更新通知サービス</param>
    /// <param name="libraryViewModel">ライブラリ ViewModel</param>
    /// <param name="audioService">音声再生サービス</param>
    /// <param name="uiDispatcher">UI スレッドディスパッチャー</param>
    /// <param name="playlistViewModel">プレイリスト ViewModel（任意）</param>
    /// <param name="playlistNamePrompt">新規プレイリスト名入力プロンプト（任意）</param>
    /// <param name="messageNotifier">完了・エラー通知デリゲート（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    internal LibraryStatsViewModel(
        LibraryStatsApplicationService libraryStatsService,
        ListeningStatsApplicationService listeningStatsService,
        LibraryViewModel libraryViewModel,
        IAudioService audioService,
        IUiDispatcher uiDispatcher,
        PlaylistViewModel? playlistViewModel,
        Func<string, string?>? playlistNamePrompt,
        Action<string, string, bool>? messageNotifier,
        IToastService? toastService = null,
        IDialogService? dialogService = null)
    {
        _libraryStatsService = libraryStatsService ?? throw new ArgumentNullException(nameof(libraryStatsService));
        _listeningStatsService = listeningStatsService ?? throw new ArgumentNullException(nameof(listeningStatsService));
        _libraryViewModel = libraryViewModel ?? throw new ArgumentNullException(nameof(libraryViewModel));
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
        _playlistViewModel = playlistViewModel;
        _dialogService = dialogService ?? App.ServiceProvider?.GetService<IDialogService>() ?? new DialogService();
        _toastService = toastService ?? App.ServiceProvider?.GetService<IToastService>();
        _playlistNamePrompt = playlistNamePrompt ?? ShowDefaultPlaylistNamePrompt;
        _messageNotifier = messageNotifier ?? ShowDefaultMessage;

        _selectPeriodFilterCommand = new StatsCommand(SelectPeriodFilter);
        _playTopTracksCommand = new StatsCommand(_ => PlayTopTracks(), _ => TopTracks.Count > 0);
        _createTopTracksPlaylistCommand = new StatsCommand(
            _ => CreateTopTracksPlaylist(),
            _ => TopTracks.Count > 0 && Playlist != null);
        _playTrackCommand = new StatsCommand(PlayTrackItem, CanHandleTrackParameter);
        _playNextTrackCommand = new StatsCommand(param => EnqueueTrackItem(param, playNext: true), CanHandleTrackParameter);
        _enqueueTrackCommand = new StatsCommand(param => EnqueueTrackItem(param, playNext: false), CanHandleTrackParameter);
        _addTrackToPlaylistCommand = new StatsCommand(AddTrackToPlaylist, param => CanHandleTrackParameter(param) && Playlist != null);
        _navigateToArtistCommand = new StatsCommand(NavigateToArtist, CanHandleArtistParameter);
        _navigateToAlbumCommand = new StatsCommand(NavigateToAlbum, param => param is LibraryStatsAlbumItemViewModel);
        _selectArtistRankingCommand = new StatsCommand(_ => IsArtistRankingSelected = true);
        _selectAlbumRankingCommand = new StatsCommand(_ => IsArtistRankingSelected = false);
        _selectDailyTrendCommand = new StatsCommand(_ => IsMonthlyTrendSelected = false);
        _selectMonthlyTrendCommand = new StatsCommand(_ => IsMonthlyTrendSelected = true, _ => IsMonthlyTrendAvailable);
        _selectHourlyHabitCommand = new StatsCommand(_ => IsDayOfWeekHabitSelected = false);
        _selectDayOfWeekHabitCommand = new StatsCommand(_ => IsDayOfWeekHabitSelected = true);
        _refreshCommand = new StatsCommand(_ => Refresh());

        _listeningStatsService.StatsUpdated += OnStatsUpdated;
        _listeningStatsService.StatsReset += OnStatsReset;
        _libraryViewModel.LibrarySynced += OnLibrarySynced;
        _libraryViewModel.TrackRemoved += OnLibraryTrackRemoved;
        _libraryViewModel.AlbumRemoved += OnLibraryAlbumRemoved;
    }

    /// <summary>
    /// 現在の期間フィルタに基づき統計データを最新状態へ再集計します
    /// </summary>
    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        _uiDispatcher.Invoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            _isDirty = false;
            RefreshCore();
        });
    }

    /// <summary>
    /// 表示中のよく聴く曲 TOP 10 を先頭から連続再生します
    /// </summary>
    public void PlayTopTracks()
    {
        List<Track> tracks = ResolveCurrentTopTracks();
        if (tracks.Count == 0)
        {
            return;
        }

        Track first = tracks[0];
        string listName = string.Format(CultureInfo.InvariantCulture, "よく聴く曲 TOP {0}（{1}）", tracks.Count, SelectedPeriodDisplayName);
        string subtitle = string.Format(CultureInfo.InvariantCulture, "{0} 曲", tracks.Count);
        _audioService.SetPlaylist(tracks, first);
        PlaybackRequested?.Invoke(tracks, first, listName, subtitle);
        _audioService.PlayTrack(first);
    }

    /// <summary>
    /// 表示中のよく聴く曲 TOP 10 から新規ユーザープレイリストを作成します
    /// </summary>
    /// <returns>作成された <see cref="UserPlaylist"/>（キャンセルまたは失敗時は null）</returns>
    public UserPlaylist? CreateTopTracksPlaylist()
    {
        PlaylistViewModel? playlistVm = Playlist;
        if (playlistVm == null)
        {
            return null;
        }

        List<Track> tracks = ResolveCurrentTopLibraryTracks();
        if (tracks.Count == 0)
        {
            _messageNotifier(
                "現在のライブラリ内に存在する楽曲が見つからないため、プレイリストを作成できませんでした。",
                "プレイリスト作成不可",
                true);
            return null;
        }

        string defaultName = string.Format(
            CultureInfo.InvariantCulture,
            "よく聴く曲 TOP {0}（{1}）",
            tracks.Count,
            SelectedPeriodDisplayName);
        string? playlistName = _playlistNamePrompt(defaultName);
        if (string.IsNullOrWhiteSpace(playlistName))
        {
            return null;
        }

        UserPlaylist? created = playlistVm.CreatePlaylistWithTracks(playlistName.Trim(), tracks);
        if (created != null)
        {
            int registeredCount = created.TrackCount;
            _messageNotifier(
                string.Format(CultureInfo.InvariantCulture, "プレイリスト「{0}」を作成しました（{1} 曲）。", created.Name, registeredCount),
                "プレイリスト作成完了",
                false);
        }

        return created;
    }

    /// <summary>
    /// 期間フィルタの日本語表示名を取得します
    /// </summary>
    /// <param name="filter">期間フィルタ種別</param>
    /// <returns>日本語表示名</returns>
    public static string GetPeriodDisplayName(StatsPeriodFilter filter)
    {
        return filter switch
        {
            StatsPeriodFilter.ThisWeek => "今週",
            StatsPeriodFilter.ThisMonth => "今月",
            StatsPeriodFilter.ThisYear => "今年",
            StatsPeriodFilter.AllTime => "全期間",
            _ => "全期間",
        };
    }

    private void SelectPeriodFilter(object? parameter)
    {
        if (parameter is StatsPeriodFilter filter)
        {
            SelectedPeriodFilter = filter;
        }
        else if (parameter is string text && Enum.TryParse(text, ignoreCase: true, out StatsPeriodFilter parsed))
        {
            SelectedPeriodFilter = parsed;
        }
    }

    private void PlayTrackItem(object? parameter)
    {
        Track? target = ResolveTrackFromParameter(parameter);
        if (target == null)
        {
            return;
        }

        List<Track> tracks = ResolveCurrentTopTracks();
        Track? matchedInList = tracks.FirstOrDefault(
            t => string.Equals(t.FilePath, target.FilePath, StringComparison.OrdinalIgnoreCase));
        if (matchedInList != null)
        {
            target = matchedInList;
        }
        else
        {
            tracks.Insert(0, target);
        }

        string listName = string.Format(CultureInfo.InvariantCulture, "よく聴く曲 TOP {0}（{1}）", tracks.Count, SelectedPeriodDisplayName);
        string subtitle = string.Format(CultureInfo.InvariantCulture, "{0} 曲", tracks.Count);
        _audioService.SetPlaylist(tracks, target);
        PlaybackRequested?.Invoke(tracks, target, listName, subtitle);
        _audioService.PlayTrack(target);
    }

    private void EnqueueTrackItem(object? parameter, bool playNext)
    {
        Track? target = ResolveTrackFromParameter(parameter);
        if (target == null)
        {
            return;
        }

        if (EnqueueRequested != null)
        {
            EnqueueRequested.Invoke(new[] { target }, playNext);
        }
        else
        {
            _audioService.EnqueueTracks(new[] { target }, playNext);
        }
    }

    private void AddTrackToPlaylist(object? parameter)
    {
        PlaylistViewModel? playlistVm = Playlist;
        if (playlistVm == null)
        {
            return;
        }

        Track? target = ResolveLibraryTrackFromParameter(parameter);
        if (target == null)
        {
            _messageNotifier(
                "現在のライブラリ内に該当楽曲が見つからないため、プレイリストへ追加できませんでした。",
                "プレイリスト追加不可",
                true);
            return;
        }

        playlistVm.ShowAddToPlaylistDialogCommand.Execute(target);
    }

    private void NavigateToArtist(object? parameter)
    {
        string? artistName = parameter switch
        {
            LibraryStatsArtistItemViewModel artistItem => artistItem.ArtistName,
            LibraryStatsTrackItemViewModel trackItem => trackItem.Artist,
            string text => text,
            _ => null,
        };

        if (string.IsNullOrWhiteSpace(artistName))
        {
            return;
        }

        ArtistNavigationRequested?.Invoke(artistName.Trim());
    }

    private void NavigateToAlbum(object? parameter)
    {
        if (parameter is not LibraryStatsAlbumItemViewModel albumItem)
        {
            return;
        }

        Album? album = ResolveAlbumFromLibrary(albumItem);
        if (album == null)
        {
            _messageNotifier(
                "現在のライブラリ内に対象アルバムが見つかりませんでした。",
                "アルバム未検出",
                true);
            return;
        }

        AlbumNavigationRequested?.Invoke(album);
    }

    private static bool CanHandleTrackParameter(object? parameter) =>
        parameter is LibraryStatsTrackItemViewModel or Track;

    private static bool CanHandleArtistParameter(object? parameter) =>
        parameter switch
        {
            LibraryStatsArtistItemViewModel a => !string.IsNullOrWhiteSpace(a.ArtistName),
            LibraryStatsTrackItemViewModel t => !string.IsNullOrWhiteSpace(t.Artist),
            string s => !string.IsNullOrWhiteSpace(s),
            _ => false,
        };

    private List<Track> ResolveCurrentTopLibraryTracks()
    {
        var tracks = new List<Track>(TopTracks.Count);
        foreach (LibraryStatsTrackItemViewModel item in TopTracks)
        {
            Track? resolved = ResolveTrackFromLibrary(item.Stat.TrackId);
            if (resolved != null)
            {
                tracks.Add(resolved);
            }
        }

        return tracks;
    }

    private Track? ResolveLibraryTrackFromParameter(object? parameter)
    {
        return parameter switch
        {
            LibraryStatsTrackItemViewModel item => ResolveTrackFromLibrary(item.Stat.TrackId),
            Track track => ResolveTrackFromLibrary(track.Id),
            _ => null,
        };
    }

    private List<Track> ResolveCurrentTopTracks()
    {
        var tracks = new List<Track>(TopTracks.Count);
        foreach (LibraryStatsTrackItemViewModel item in TopTracks)
        {
            Track? resolved = ResolveTrackFromLibrary(item.Stat.TrackId);
            if (resolved != null)
            {
                tracks.Add(resolved);
            }
        }

        return tracks;
    }

    private Track? ResolveTrackFromParameter(object? parameter)
    {
        return parameter switch
        {
            LibraryStatsTrackItemViewModel item => ResolveTrackFromLibrary(item.Stat.TrackId),
            Track track => track,
            _ => null,
        };
    }

    private Track? ResolveTrackFromLibrary(TrackId trackId)
    {
        if (trackId.Value == Guid.Empty)
        {
            return null;
        }

        Track? matched = _libraryViewModel.Tracks.FirstOrDefault(t => t.Id == trackId);
        if (matched != null)
        {
            return matched;
        }

        foreach (Album album in _libraryViewModel.Albums)
        {
            matched = album.Tracks.FirstOrDefault(t => t.Id == trackId);
            if (matched != null)
            {
                return matched;
            }
        }

        return null;
    }

    private Album? ResolveAlbumFromLibrary(LibraryStatsAlbumItemViewModel albumItem)
    {
        if (albumItem.Stat.RepresentativeTrackId is { } repTrackId && repTrackId.Value != Guid.Empty)
        {
            foreach (Album album in _libraryViewModel.Albums)
            {
                if (album.Tracks.Any(t => t.Id == repTrackId))
                {
                    return album;
                }
            }

            Track? repTrack = ResolveTrackFromLibrary(repTrackId);
            if (repTrack != null && repTrack.AlbumId.Value != Guid.Empty)
            {
                Album? matchedByAlbumId = _libraryViewModel.Albums.FirstOrDefault(a => a.Id == repTrack.AlbumId);
                if (matchedByAlbumId != null)
                {
                    return matchedByAlbumId;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(albumItem.RepresentativeFilePath))
        {
            foreach (Album album in _libraryViewModel.Albums)
            {
                if (album.Tracks.Any(t =>
                    !string.IsNullOrWhiteSpace(t.FilePath)
                    && string.Equals(t.FilePath, albumItem.RepresentativeFilePath, StringComparison.OrdinalIgnoreCase)))
                {
                    return album;
                }
            }
        }

        return _libraryViewModel.Albums.FirstOrDefault(a =>
            string.Equals(a.Title, albumItem.AlbumTitle, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.Artist, albumItem.ArtistName, StringComparison.OrdinalIgnoreCase));
    }

    private void OnStatsUpdated(TrackListeningStat updatedStat)
    {
        _ = updatedStat;
        ScheduleDeferredRefresh();
    }

    private void OnStatsReset()
    {
        if (_disposed)
        {
            return;
        }

        _uiDispatcher.BeginInvoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            _isDirty = false;
            RefreshCore();
        });
    }

    private void OnLibrarySynced(LibrarySyncResult result)
    {
        _ = result;
        ScheduleDeferredRefresh();
    }

    private void OnLibraryTrackRemoved(Track removedTrack)
    {
        _ = removedTrack;
        ScheduleDeferredRefresh();
    }

    private void OnLibraryAlbumRemoved(Album removedAlbum)
    {
        _ = removedAlbum;
        ScheduleDeferredRefresh();
    }

    private void ScheduleDeferredRefresh()
    {
        if (_disposed || Interlocked.Exchange(ref _isDeferredRefreshScheduled, 1) != 0)
        {
            return;
        }

        _uiDispatcher.BeginInvoke(() =>
        {
            Interlocked.Exchange(ref _isDeferredRefreshScheduled, 0);
            if (_disposed)
            {
                return;
            }

            if (_isActiveView)
            {
                _isDirty = false;
                RefreshCore();
            }
            else
            {
                _isDirty = true;
            }
        });
    }

    private void RefreshCore()
    {
        IReadOnlyCollection<Track> libraryTracks = CollectLibraryTracks();
        Dictionary<TrackId, Track> libraryTrackMap = BuildLibraryTrackMap(libraryTracks);
        _currentSnapshot = _libraryStatsService.GetStats(
            new LibraryStatsQuery(
                PeriodFilter: _selectedPeriodFilter,
                TopCount: DefaultTopCount,
                LibraryTracks: libraryTracks));

        TopTracks.Clear();
        long maxTrackDurationTicks = _currentSnapshot.TopTracks.Count > 0 ? _currentSnapshot.TopTracks.Max(s => s.TotalListeningDuration.Ticks) : 0L;
        int maxTrackPlays = _currentSnapshot.TopTracks.Count > 0 ? _currentSnapshot.TopTracks.Max(s => s.PlayCount) : 0;
        foreach (RankedTrackStat stat in _currentSnapshot.TopTracks)
        {
            TopTracks.Add(new LibraryStatsTrackItemViewModel(
                stat,
                CalculateRankingRatioPercent(stat.TotalListeningDuration, maxTrackDurationTicks, stat.PlayCount, maxTrackPlays)));
        }

        TopArtists.Clear();
        long maxArtistDurationTicks = _currentSnapshot.TopArtists.Count > 0 ? _currentSnapshot.TopArtists.Max(s => s.TotalListeningDuration.Ticks) : 0L;
        int maxArtistPlays = _currentSnapshot.TopArtists.Count > 0 ? _currentSnapshot.TopArtists.Max(s => s.PlayCount) : 0;
        foreach (RankedArtistStat stat in _currentSnapshot.TopArtists)
        {
            TopArtists.Add(new LibraryStatsArtistItemViewModel(
                stat,
                CalculateRankingRatioPercent(stat.TotalListeningDuration, maxArtistDurationTicks, stat.PlayCount, maxArtistPlays),
                ResolveRepresentativeFilePath(stat.RepresentativeTrackId, libraryTrackMap)));
        }

        TopAlbums.Clear();
        long maxAlbumDurationTicks = _currentSnapshot.TopAlbums.Count > 0 ? _currentSnapshot.TopAlbums.Max(s => s.TotalListeningDuration.Ticks) : 0L;
        int maxAlbumPlays = _currentSnapshot.TopAlbums.Count > 0 ? _currentSnapshot.TopAlbums.Max(s => s.PlayCount) : 0;
        foreach (RankedAlbumStat stat in _currentSnapshot.TopAlbums)
        {
            TopAlbums.Add(new LibraryStatsAlbumItemViewModel(
                stat,
                CalculateRankingRatioPercent(stat.TotalListeningDuration, maxAlbumDurationTicks, stat.PlayCount, maxAlbumPlays),
                ResolveRepresentativeFilePath(stat.RepresentativeTrackId, libraryTrackMap)));
        }

        RebuildTrendBars();
        RebuildHabitBars();
        NotifySnapshotPropertiesChanged();
        RaiseCommandsCanExecuteChanged();
    }

    private static Dictionary<TrackId, Track> BuildLibraryTrackMap(IReadOnlyCollection<Track> libraryTracks)
    {
        var map = new Dictionary<TrackId, Track>(libraryTracks.Count);
        foreach (Track track in libraryTracks)
        {
            if (track != null && track.Id.Value != Guid.Empty)
            {
                map.TryAdd(track.Id, track);
            }
        }

        return map;
    }

    private static string? ResolveRepresentativeFilePath(
        TrackId? representativeTrackId,
        Dictionary<TrackId, Track> libraryTrackMap)
    {
        if (representativeTrackId is { } trackId
            && trackId.Value != Guid.Empty
            && libraryTrackMap.TryGetValue(trackId, out Track? track))
        {
            return track.FilePath.Value;
        }

        return null;
    }

    private IReadOnlyCollection<Track> CollectLibraryTracks()
    {
        if (_libraryViewModel.Tracks.Count > 0)
        {
            return _libraryViewModel.Tracks.ToList();
        }

        if (_libraryViewModel.Albums.Count > 0)
        {
            return _libraryViewModel.Albums
                .SelectMany(a => a.Tracks)
                .ToList();
        }

        return Array.Empty<Track>();
    }

    private void RebuildTrendBars()
    {
        TrendBars.Clear();
        if (_currentSnapshot == null)
        {
            return;
        }

        bool showMonthly = _isMonthlyTrendSelected && IsMonthlyTrendAvailable;
        IReadOnlyList<ListeningTrendPoint> source = showMonthly
            ? _currentSnapshot.MonthlyTrends
            : _currentSnapshot.DailyTrends;
        int maxCount = source.Count > 0 ? source.Max(p => p.PlayCount) : 0;
        int labelStep = source.Count > 15 ? 5 : (source.Count > 10 ? 2 : 1);
        bool useShortDayLabel = source.Count <= 7;

        for (int i = 0; i < source.Count; i++)
        {
            ListeningTrendPoint point = source[i];
            bool showAxisLabel = labelStep == 1 || i == 0 || i == source.Count - 1 || (i % labelStep == 0);
            string axisLabel;
            string detailLabel;
            if (showMonthly)
            {
                axisLabel = string.Format(CultureInfo.InvariantCulture, "{0}月", point.BucketStart.Month);
                detailLabel = string.Format(CultureInfo.InvariantCulture, "{0:yyyy年M月}", point.BucketStart);
            }
            else
            {
                axisLabel = useShortDayLabel
                    ? string.Format(CultureInfo.InvariantCulture, "{0:MM/dd}", point.BucketStart)
                    : string.Format(CultureInfo.InvariantCulture, "{0:M/d}", point.BucketStart);
                detailLabel = string.Format(CultureInfo.InvariantCulture, "{0:yyyy/MM/dd}", point.BucketStart);
            }

            TrendBars.Add(new LibraryStatsChartBarViewModel(
                showAxisLabel ? axisLabel : string.Empty,
                detailLabel,
                point.PlayCount,
                point.TotalListeningDuration,
                CalculateRatio(point.PlayCount, maxCount),
                isPeak: maxCount > 0 && point.PlayCount == maxCount));
        }
    }

    private void RebuildHabitBars()
    {
        HabitBars.Clear();
        if (_currentSnapshot == null)
        {
            return;
        }

        IReadOnlyList<ListeningHabitBucket> source = _isDayOfWeekHabitSelected
            ? _currentSnapshot.Habits.DayOfWeekBuckets
            : _currentSnapshot.Habits.HourlyBuckets;
        int maxCount = source.Count > 0 ? source.Max(b => b.PlayCount) : 0;
        bool thinHourlyLabels = !_isDayOfWeekHabitSelected && source.Count == 24;

        for (int i = 0; i < source.Count; i++)
        {
            ListeningHabitBucket bucket = source[i];
            bool showAxisLabel = !thinHourlyLabels || (i % 3 == 0);
            string axisLabel;
            string detailLabel;
            if (_isDayOfWeekHabitSelected)
            {
                (axisLabel, detailLabel) = GetDayOfWeekBucketLabels(bucket.Key);
            }
            else
            {
                axisLabel = bucket.Key.ToString(CultureInfo.InvariantCulture);
                detailLabel = string.Format(CultureInfo.InvariantCulture, "{0:00}:00〜{0:00}:59", bucket.Key);
            }

            HabitBars.Add(new LibraryStatsChartBarViewModel(
                showAxisLabel ? axisLabel : string.Empty,
                detailLabel,
                bucket.PlayCount,
                bucket.TotalListeningDuration,
                CalculateRatio(bucket.PlayCount, maxCount),
                bucket.IsPeak));
        }
    }

    private static double CalculateRankingRatioPercent(
        TimeSpan duration,
        long maxDurationTicks,
        int playCount,
        int maxPlayCount) =>
        maxDurationTicks > 0
            ? Math.Clamp(duration.Ticks * 100.0 / maxDurationTicks, 0.0, 100.0)
            : CalculatePercent(playCount, maxPlayCount);

    private static double CalculatePercent(int count, int maxCount) =>
        maxCount > 0 ? Math.Clamp(count * 100.0 / maxCount, 0.0, 100.0) : 0.0;

    private static double CalculateRatio(int count, int maxCount) =>
        maxCount > 0 ? Math.Clamp((double)count / maxCount, 0.0, 1.0) : 0.0;

    private static (string ShortLabel, string FullLabel) GetDayOfWeekBucketLabels(int bucketKey)
    {
        if (bucketKey >= 0 && bucketKey < OrderedDayOfWeekLabels.Length)
        {
            var entry = OrderedDayOfWeekLabels[bucketKey];
            return (entry.ShortLabel, entry.FullLabel);
        }

        string fallback = bucketKey.ToString(CultureInfo.InvariantCulture);
        return (fallback, fallback);
    }

    private static string GetDayOfWeekFullLabel(DayOfWeek dayOfWeek)
    {
        foreach (var entry in OrderedDayOfWeekLabels)
        {
            if (entry.Day == dayOfWeek)
            {
                return entry.FullLabel;
            }
        }

        return dayOfWeek.ToString();
    }

    private void NotifyPeriodPropertiesChanged()
    {
        OnPropertyChanged(nameof(IsThisWeekSelected));
        OnPropertyChanged(nameof(IsThisMonthSelected));
        OnPropertyChanged(nameof(IsThisYearSelected));
        OnPropertyChanged(nameof(IsAllTimeSelected));
        OnPropertyChanged(nameof(IsMonthlyTrendAvailable));
        OnPropertyChanged(nameof(SelectedPeriodDisplayName));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateMessage));
    }

    private void NotifySnapshotPropertiesChanged()
    {
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasTopTracks));
        OnPropertyChanged(nameof(HasTopArtists));
        OnPropertyChanged(nameof(HasTopAlbums));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateMessage));
        OnPropertyChanged(nameof(TotalPlayCount));
        OnPropertyChanged(nameof(TotalPlayCountDisplay));
        OnPropertyChanged(nameof(DailyAverageListeningDurationDisplay));
        OnPropertyChanged(nameof(TotalListeningDurationDisplay));
        OnPropertyChanged(nameof(UniqueTrackCountDisplay));
        OnPropertyChanged(nameof(UniqueLibraryBreakdownDisplay));
        OnPropertyChanged(nameof(TopArtistNameDisplay));
        OnPropertyChanged(nameof(TopArtistPlayCountDisplay));
        OnPropertyChanged(nameof(HabitPeakInsight));
    }

    private void RaiseCommandsCanExecuteChanged()
    {
        _playTopTracksCommand.RaiseCanExecuteChanged();
        _createTopTracksPlaylistCommand.RaiseCanExecuteChanged();
        _playTrackCommand.RaiseCanExecuteChanged();
        _playNextTrackCommand.RaiseCanExecuteChanged();
        _enqueueTrackCommand.RaiseCanExecuteChanged();
        _addTrackToPlaylistCommand.RaiseCanExecuteChanged();
        _navigateToArtistCommand.RaiseCanExecuteChanged();
        _navigateToAlbumCommand.RaiseCanExecuteChanged();
        _selectMonthlyTrendCommand.RaiseCanExecuteChanged();
        CommandManager.InvalidateRequerySuggested();
    }

    private string? ShowDefaultPlaylistNamePrompt(string defaultName)
    {
        PlaylistViewModel? playlistVm = Playlist;
        playlistVm?.EnsurePlaylistsLoaded();

        return _dialogService.ShowInput(
            message: "新規プレイリスト名を入力してください:",
            title: "新規プレイリスト",
            defaultText: defaultName,
            maxLength: PlaylistViewModel.PlaylistNameMaxLength,
            validator: playlistVm != null
                ? input => playlistVm.ValidatePlaylistName(input)
                : null);
    }

    private void ShowDefaultMessage(string message, string title, bool isError)
    {
        if (isError)
        {
            _toastService?.ShowWarning(message);
        }
        else
        {
            _toastService?.ShowSuccess(message);
        }
    }

    /// <summary>
    /// イベント購読を解除してリソースを解放します
    /// </summary>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _listeningStatsService.StatsUpdated -= OnStatsUpdated;
            _listeningStatsService.StatsReset -= OnStatsReset;
            _libraryViewModel.LibrarySynced -= OnLibrarySynced;
            _libraryViewModel.TrackRemoved -= OnLibraryTrackRemoved;
            _libraryViewModel.AlbumRemoved -= OnLibraryAlbumRemoved;
        }
    }
}
