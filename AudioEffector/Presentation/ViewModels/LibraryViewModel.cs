using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Presentation.Collections;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Views;
using Microsoft.Extensions.DependencyInjection;
using PresentationAlbumArtLoader = AudioEffector.Presentation.AttachedProperties.AlbumArtLoader;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 楽曲ライブラリの楽曲一覧、アルバム一覧、フォルダスキャン、ソート、お気に入り切り替えを担当するViewModel
/// </summary>
public sealed class LibraryViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    /// スキャン進捗 UI 通知の最小間隔（ミリ秒）
    /// </summary>
    public const long ScanProgressThrottleMs = 40;

    private static readonly TimeSpan DefaultAlbumSearchDebounceDelay = TimeSpan.FromMilliseconds(200);
    private static readonly int MaxMetadataParseParallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 4);

    private readonly LibraryApplicationService _libraryService;
    private readonly IAudioService _audioService;
    private readonly ISettingsService _settingsService;
    private readonly IDialogService _dialogService;
    private readonly IToastService? _toastService;
    private readonly Func<string, Track> _trackMetadataLoader;
    private readonly Func<string, IEnumerable<string>> _fileEnumerator;
    private readonly object _favoritesLock = new();
    private readonly object _favoritesInitLock = new();
    private readonly List<FavoriteTrackEntry> _favoriteEntries = new();
    private readonly Dictionary<string, DateTime> _trackLastWriteTimes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _trackFileSizes = new(StringComparer.OrdinalIgnoreCase);
    private readonly BulkObservableCollection<Track> _tracks = new();
    private readonly BulkObservableCollection<Album> _albums = new();
    private readonly BulkObservableCollection<Album> _filteredAlbums = new();

    private bool _favoritesLoaded;
    private Task? _favoritesLoadTask;
    private long _lastProgressReportTick;
    private double _latestScanProgress;
    private int _isProgressDispatchPending;

    /// <summary>
    /// テスト用設定：スキャン進捗通知のスロットリング間隔（ミリ秒）を取得または設定します
    /// </summary>
    internal long ScanProgressThrottleIntervalMs { get; set; } = ScanProgressThrottleMs;

    /// <summary>
    /// テスト用設定：アルバム検索デバウンス遅延時間を取得または設定します
    /// </summary>
    internal TimeSpan AlbumSearchDebounceDelay { get; set; } = DefaultAlbumSearchDebounceDelay;

    /// <summary>
    /// 単体テスト用に楽曲プロパティダイアログ表示処理を差し替えるための内部フック（未設定時は <see cref="TrackPropertiesDialog"/> を表示）
    /// </summary>
    internal Action<Track, IToastService?>? TrackPropertiesDialogPresenter { get; set; }

    /// <summary>
    /// お気に入りエントリの初回読み込みが完了しているかどうかを取得します
    /// </summary>
    public bool IsFavoritesLoaded
    {
        get
        {
            lock (_favoritesLock)
            {
                return _favoritesLoaded;
            }
        }
    }

    private Track? _selectedTrack;
    private Album? _selectedAlbum;
    private Album? _expandedAlbum;
    private string _searchKeyword = string.Empty;
    private string _albumSearchKeyword = string.Empty;
    private string _albumSummaryText = "全 0 作品";
    private string? _currentLibraryPath;
    private LibrarySyncResult? _lastSyncResult;
    private bool _isLoading;
    private double _scanProgress;
    private bool _isGridView = true;
    private bool _isAscending = true;
    private string _selectedSortOption = "Artist";
    private AlbumSortOption _selectedSortOptionItem;
    private AlbumArtGridSize _albumArtSize = AlbumArtGridSize.Medium;
    private double _dpiScale = 1.0;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _albumSearchDebounceCts;

    /// <summary>
    /// 全楽曲コレクション
    /// </summary>
    public ObservableCollection<Track> Tracks => _tracks;

    /// <summary>
    /// アルバムコレクション（全アルバムの元データ）
    /// </summary>
    public ObservableCollection<Album> Albums => _albums;

    /// <summary>
    /// アルバム検索フィルタ適用後の表示用アルバムコレクション
    /// </summary>
    public ObservableCollection<Album> FilteredAlbums => _filteredAlbums;

    /// <summary>
    /// プレイリスト専用ViewModelへの参照（ダイアログ呼び出し等用）
    /// </summary>
    public PlaylistViewModel? Playlist { get; }

    /// <summary>
    /// 選択中のトラック
    /// </summary>
    public Track? SelectedTrack
    {
        get => _selectedTrack;
        set => SetProperty(ref _selectedTrack, value);
    }

    /// <summary>
    /// 選択中のアルバム
    /// </summary>
    public Album? SelectedAlbum
    {
        get => _selectedAlbum;
        set => SetProperty(ref _selectedAlbum, value);
    }

    /// <summary>
    /// 現在収録曲トレイを展開しているアルバム
    /// </summary>
    public Album? ExpandedAlbum
    {
        get => _expandedAlbum;
        set => SetProperty(ref _expandedAlbum, value);
    }

    /// <summary>
    /// 検索キーワード（楽曲検索用）
    /// </summary>
    public string SearchKeyword
    {
        get => _searchKeyword;
        set
        {
            if (SetProperty(ref _searchKeyword, value))
            {
                _ = SearchAsync(value);
            }
        }
    }

    /// <summary>
    /// アルバム一覧ツールバーの検索キーワード（アルバム名・アーティスト名・収録曲名によるリアルタイム絞り込み）
    /// </summary>
    public string AlbumSearchKeyword
    {
        get => _albumSearchKeyword;
        set
        {
            string normalized = value ?? string.Empty;
            if (SetProperty(ref _albumSearchKeyword, normalized))
            {
                CloseExpandedAlbum();
                ScheduleAlbumSearchRefresh();
            }
        }
    }

    /// <summary>
    /// アルバム検索キーワードが入力されており、かつ一致するアルバムが 0 件かどうか
    /// </summary>
    public bool IsAlbumSearchEmpty => !string.IsNullOrWhiteSpace(_albumSearchKeyword) && _filteredAlbums.Count == 0;

    /// <summary>
    /// アルバム一覧ツールバー右端に表示する作品数サマリー文字列（通常時: 全 N 作品 / 検索時: M / N 作品）
    /// </summary>
    public string AlbumSummaryText
    {
        get => _albumSummaryText;
        private set => SetProperty(ref _albumSummaryText, value);
    }

    /// <summary>
    /// ライブラリ読み込み・スキャン中かどうか
    /// </summary>
    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            if (SetProperty(ref _isLoading, value))
            {
                OnPropertyChanged(nameof(IsScanning));
            }
        }
    }

    /// <summary>
    /// 互換用：フォルダスキャン中かどうか
    /// </summary>
    public bool IsScanning
    {
        get => _isLoading;
        set => IsLoading = value;
    }

    /// <summary>
    /// スキャン進捗率（0.0〜1.0）
    /// </summary>
    public double ScanProgress
    {
        get => _scanProgress;
        set => SetProperty(ref _scanProgress, value);
    }

    /// <summary>
    /// 現在スキャン対象となっているライブラリフォルダパス
    /// </summary>
    public string? CurrentLibraryPath
    {
        get => _currentLibraryPath;
        private set => SetProperty(ref _currentLibraryPath, value);
    }

    /// <summary>
    /// 直近のライブラリスキャン・差分同期結果
    /// </summary>
    public LibrarySyncResult? LastSyncResult
    {
        get => _lastSyncResult;
        private set => SetProperty(ref _lastSyncResult, value);
    }

    /// <summary>
    /// グリッド表示モードかどうか
    /// </summary>
    public bool IsGridView
    {
        get => _isGridView;
        set
        {
            if (SetProperty(ref _isGridView, value))
            {
                OnPropertyChanged(nameof(IsListView));
                CloseExpandedAlbum();
            }
        }
    }

    /// <summary>
    /// リスト表示モードかどうか
    /// </summary>
    public bool IsListView => !IsGridView;

    /// <summary>
    /// アルバム一覧（グリッド表示）におけるアルバムアートの表示サイズ設定
    /// </summary>
    public AlbumArtGridSize AlbumArtSize => _albumArtSize;

    /// <summary>
    /// アルバムアートワーク本体の表示サイズ（ピクセル）
    /// </summary>
    public double AlbumArtDisplaySize => _albumArtSize switch
    {
        AlbumArtGridSize.Small => 100,
        AlbumArtGridSize.Medium => 130,
        AlbumArtGridSize.Large => 170,
        AlbumArtGridSize.ExtraLarge => 210,
        _ => 130
    };

    /// <summary>
    /// アルバムカードの幅（ピクセル、アートサイズ + 左右余白10px）
    /// </summary>
    public double AlbumCardWidth => AlbumArtDisplaySize + 10;

    /// <summary>
    /// アルバムカードの高さ（ピクセル、アート枠 + タイトル/アーティスト領域30px）
    /// </summary>
    public double AlbumCardHeight => AlbumCardWidth + 30;

    /// <summary>
    /// アルバムカード Expander の幅（ピクセル、カード幅 + 左右余白20px）
    /// </summary>
    public double AlbumExpanderWidth => AlbumCardWidth + 20;

    /// <summary>
    /// アルバム一覧グリッド（<see cref="Controls.VirtualizingWrapPanel"/>）における 1 セルの占有幅（ピクセル、Expander 幅 + 左右 Margin 10px）
    /// </summary>
    public double AlbumGridItemWidth => AlbumExpanderWidth + 10;

    /// <summary>
    /// アルバム一覧グリッド（<see cref="Controls.VirtualizingWrapPanel"/>）における 1 セルの占有高さ（ピクセル、カード高 + 上下 Margin 10px）
    /// </summary>
    public double AlbumGridItemHeight => AlbumCardHeight + 10;

    /// <summary>
    /// アルバムカード内のアート領域行の高さ（GridLength）
    /// </summary>
    public GridLength AlbumArtRowHeight => new(AlbumCardWidth);

    /// <summary>
    /// アルバムアート中央の再生ボタンアイコンサイズ（ピクセル）
    /// </summary>
    public double AlbumPlayIconSize => _albumArtSize switch
    {
        AlbumArtGridSize.Small => 38,
        AlbumArtGridSize.Medium => 50,
        AlbumArtGridSize.Large => 64,
        AlbumArtGridSize.ExtraLarge => 78,
        _ => 50
    };

    /// <summary>
    /// アルバム一覧グリッドのアルバムアート表示サイズおよび DPI スケールに応じたデコード解像度バケット（150 / 300 / 440 px）
    /// </summary>
    public int AlbumArtDecodePixelWidth =>
        PresentationAlbumArtLoader.ResolveDecodePixelWidth(AlbumArtDisplaySize, _dpiScale);

    /// <summary>
    /// アルバムアートサイズ設定を適用し、関連するレイアウトプロパティの変更通知を発火します
    /// </summary>
    /// <param name="size">適用する表示サイズ</param>
    public void ApplyAlbumArtSize(AlbumArtGridSize size)
    {
        AlbumArtGridSize normalized = Enum.IsDefined(size) ? size : AlbumArtGridSize.Medium;
        if (_albumArtSize == normalized)
        {
            return;
        }

        _albumArtSize = normalized;
        OnPropertyChanged(nameof(AlbumArtSize));
        OnPropertyChanged(nameof(AlbumArtDisplaySize));
        OnPropertyChanged(nameof(AlbumArtDecodePixelWidth));
        OnPropertyChanged(nameof(AlbumCardWidth));
        OnPropertyChanged(nameof(AlbumCardHeight));
        OnPropertyChanged(nameof(AlbumExpanderWidth));
        OnPropertyChanged(nameof(AlbumGridItemWidth));
        OnPropertyChanged(nameof(AlbumGridItemHeight));
        OnPropertyChanged(nameof(AlbumArtRowHeight));
        OnPropertyChanged(nameof(AlbumPlayIconSize));
    }

    /// <summary>
    /// ビューの DPI スケール倍率を更新し、デコード解像度バケットが変化した場合のみ変更通知を発火します
    /// </summary>
    /// <param name="dpiScale">DPI スケール倍率（1.0 = 100%）</param>
    public void UpdateDpiScale(double dpiScale)
    {
        double normalized = double.IsFinite(dpiScale) && dpiScale > 0 ? dpiScale : 1.0;
        if (Math.Abs(_dpiScale - normalized) < 0.001)
        {
            return;
        }

        int previousDecodeWidth = AlbumArtDecodePixelWidth;
        _dpiScale = normalized;
        if (AlbumArtDecodePixelWidth != previousDecodeWidth)
        {
            OnPropertyChanged(nameof(AlbumArtDecodePixelWidth));
        }
    }

    /// <summary>
    /// 設定サービスから最新のアルバムアートサイズ設定を再読み込みして反映します
    /// </summary>
    public void ReloadAlbumArtSize()
    {
        AppSettings? settings = _settingsService.LoadSettings();
        ApplyAlbumArtSize(settings?.AlbumArtSize ?? AlbumArtGridSize.Medium);
    }

    /// <summary>
    /// 昇順ソートかどうか
    /// </summary>
    public bool IsAscending
    {
        get => _isAscending;
        set
        {
            if (SetProperty(ref _isAscending, value))
            {
                SortLibrary();
            }
        }
    }

    /// <summary>
    /// ソート順の選択肢一覧（内部キーと日本語表示ラベルのペア）
    /// </summary>
    public IReadOnlyList<AlbumSortOption> SortOptions { get; } =
    [
        new("Artist", "アーティスト"),
        new("Album", "アルバム名"),
        new("ReleaseYear", "リリース年"),
        new("TrackCount", "収録数"),
        new("TotalDuration", "収録時間"),
        new("AudioQuality", "ハイレゾ・ロスレス"),
        new("DataSize", "データサイズ"),
    ];

    /// <summary>
    /// 選択中のソート基準キー（Artist / Album / ReleaseYear / TrackCount / TotalDuration / AudioQuality / DataSize）
    /// </summary>
    public string SelectedSortOption
    {
        get => _selectedSortOption;
        set
        {
            var matched = SortOptions.FirstOrDefault(o => string.Equals(o.Key, value, StringComparison.Ordinal))
                ?? SortOptions[0];
            var normalized = matched.Key;
            var changed = false;

            if (SetProperty(ref _selectedSortOption, normalized))
            {
                changed = true;
            }

            if (!Equals(_selectedSortOptionItem, matched))
            {
                _selectedSortOptionItem = matched;
                OnPropertyChanged(nameof(SelectedSortOptionItem));
                changed = true;
            }

            if (changed)
            {
                SortLibrary();
            }
        }
    }

    /// <summary>
    /// 選択中のソート選択肢アイテム（ComboBox の SelectedItem バインド用）
    /// </summary>
    public AlbumSortOption SelectedSortOptionItem
    {
        get => _selectedSortOptionItem;
        set
        {
            var matched = value != null
                ? SortOptions.FirstOrDefault(o => string.Equals(o.Key, value.Key, StringComparison.Ordinal)) ?? SortOptions[0]
                : SortOptions[0];
            var changed = false;

            if (SetProperty(ref _selectedSortOptionItem, matched))
            {
                changed = true;
            }

            if (!string.Equals(_selectedSortOption, matched.Key, StringComparison.Ordinal))
            {
                _selectedSortOption = matched.Key;
                OnPropertyChanged(nameof(SelectedSortOption));
                changed = true;
            }

            if (changed)
            {
                SortLibrary();
            }
        }
    }

    // コマンド定義
    /// <summary>フォルダスキャンコマンド</summary>
    public ICommand ScanFolderCommand { get; }

    /// <summary>グリッド/リスト表示切り替えコマンド</summary>
    public ICommand ToggleViewCommand { get; }

    /// <summary>ソート昇順/降順切り替えコマンド</summary>
    public ICommand ToggleSortDirectionCommand { get; }

    /// <summary>アルバム検索キーワードをクリアするコマンド</summary>
    public ICommand ClearAlbumSearchCommand { get; }

    /// <summary>アルバム全体再生コマンド</summary>
    public ICommand PlayAlbumCommand { get; }

    /// <summary>アルバム収録曲トレイ展開切り替えコマンド（排他制御）</summary>
    public ICommand ToggleAlbumTracksCommand { get; }

    /// <summary>アルバムを次に再生するコマンド</summary>
    public ICommand PlayNextAlbumCommand { get; }

    /// <summary>アルバムをキュー末尾に追加するコマンド</summary>
    public ICommand EnqueueAlbumCommand { get; }

    /// <summary>アルバム削除コマンド</summary>
    public ICommand DeleteAlbumCommand { get; }

    /// <summary>トラック再生コマンド</summary>
    public ICommand PlayTrackCommand { get; }

    /// <summary>トラックを次に再生するコマンド</summary>
    public ICommand PlayNextCommand { get; }

    /// <summary>トラックをキューに追加するコマンド</summary>
    public ICommand EnqueueTrackCommand { get; }

    /// <summary>お気に入り切り替えコマンド</summary>
    public ICommand ToggleFavoriteCommand { get; }

    /// <summary>トラック削除コマンド</summary>
    public ICommand DeleteTrackCommand { get; }

    /// <summary>アルバム詳細情報表示コマンド（#168）</summary>
    public ICommand ShowAlbumInfoCommand { get; }

    /// <summary>トラックプロパティ表示コマンド</summary>
    public ICommand ShowTrackPropertiesCommand { get; }

    /// <summary>ファイルの場所を開くコマンド</summary>
    public ICommand OpenFileLocationCommand { get; }

    // イベント定義
    /// <summary>再生要求イベント（対象トラック群, 開始トラック, リスト名, サブタイトル）</summary>
    public event Action<IReadOnlyList<Track>, Track?, string, string>? PlaybackRequested;

    /// <summary>キュー追加要求イベント（対象トラック群, playNext: trueなら次に再生、falseなら末尾追加）</summary>
    public event Action<IReadOnlyList<Track>, bool>? EnqueueRequested;

    /// <summary>お気に入り変更イベント</summary>
    public event Action<Track>? FavoriteToggled;

    /// <summary>トラック削除通知イベント</summary>
    public event Action<Track>? TrackRemoved;

    /// <summary>アルバム削除通知イベント</summary>
    public event Action<Album>? AlbumRemoved;

    /// <summary>ライブラリスキャン・差分同期完了通知イベント</summary>
    public event Action<LibrarySyncResult>? LibrarySynced;

    /// <summary>アルバム詳細画面遷移要求イベント</summary>
    public event Action<Album>? AlbumDetailRequested;

    /// <summary>
    /// LibraryViewModelを初期化します
    /// </summary>
    /// <param name="libraryService">ライブラリアプリケーションサービス</param>
    /// <param name="audioService">再生制御サービス</param>
    /// <param name="settingsService">設定サービス</param>
    /// <param name="playlistViewModel">プレイリスト専用ViewModel</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public LibraryViewModel(
        LibraryApplicationService libraryService,
        IAudioService audioService,
        ISettingsService settingsService,
        PlaylistViewModel? playlistViewModel = null,
        IDialogService? dialogService = null,
        IToastService? toastService = null)
        : this(libraryService, audioService, settingsService, playlistViewModel, trackMetadataLoader: null, fileEnumerator: null, dialogService: dialogService, toastService: toastService)
    {
    }

    /// <summary>
    /// カスタムメタデータローダーやファイル列挙デリゲートを指定してLibraryViewModelを初期化します（主に単体テスト用）
    /// </summary>
    /// <param name="libraryService">ライブラリアプリケーションサービス</param>
    /// <param name="audioService">再生制御サービス</param>
    /// <param name="settingsService">設定サービス</param>
    /// <param name="playlistViewModel">プレイリスト専用ViewModel</param>
    /// <param name="trackMetadataLoader">ファイルパスからTrackを生成するメタデータローダー（省略時はTagLibを使用）</param>
    /// <param name="fileEnumerator">フォルダー配下のファイルパスを列挙するデリゲート（省略時は <see cref="Directory.GetFiles(string, string, SearchOption)"/> を使用）</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    public LibraryViewModel(
        LibraryApplicationService libraryService,
        IAudioService audioService,
        ISettingsService settingsService,
        PlaylistViewModel? playlistViewModel,
        Func<string, Track>? trackMetadataLoader,
        Func<string, IEnumerable<string>>? fileEnumerator = null,
        IDialogService? dialogService = null,
        IToastService? toastService = null)
    {
        _libraryService = libraryService ?? throw new ArgumentNullException(nameof(libraryService));
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _dialogService = dialogService ?? new DialogService();
        _toastService = toastService ?? App.ServiceProvider?.GetService<IToastService>();
        _trackMetadataLoader = trackMetadataLoader ?? ExtractTrackFromFile;
        _fileEnumerator = fileEnumerator ?? (folder => Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories));
        Playlist = playlistViewModel;
        AppSettings? initialSettings = _settingsService.LoadSettings();
        _currentLibraryPath = initialSettings?.LastLibraryPath;
        _albumArtSize = initialSettings != null && Enum.IsDefined(initialSettings.AlbumArtSize)
            ? initialSettings.AlbumArtSize
            : AlbumArtGridSize.Medium;
        _selectedSortOptionItem = SortOptions[0];

        ScanFolderCommand = new RelayCommand(folder =>
        {
            if (folder is string folderPath && !string.IsNullOrWhiteSpace(folderPath))
            {
                LoadLibrary(folderPath);
            }
        });

        ToggleViewCommand = new RelayCommand(_ => IsGridView = !IsGridView);
        ToggleSortDirectionCommand = new RelayCommand(_ => IsAscending = !IsAscending);
        ClearAlbumSearchCommand = new RelayCommand(_ => ClearAlbumSearch());
        _albums.CollectionChanged += OnAlbumsCollectionChanged;

        PlayAlbumCommand = new RelayCommand(PlayAlbum);
        ToggleAlbumTracksCommand = new RelayCommand(param =>
        {
            if (param is Album album)
            {
                ToggleAlbumTracks(album);
            }
        });
        PlayNextAlbumCommand = new RelayCommand(PlayNextAlbum);
        EnqueueAlbumCommand = new RelayCommand(EnqueueAlbum);
        DeleteAlbumCommand = new RelayCommand(DeleteAlbum);

        PlayTrackCommand = new RelayCommand(PlayTrack);
        PlayNextCommand = new RelayCommand(PlayNextTrack);
        EnqueueTrackCommand = new RelayCommand(EnqueueTrack);
        ToggleFavoriteCommand = new RelayCommand(ToggleFavorite);
        DeleteTrackCommand = new RelayCommand(DeleteTrack);

        ShowTrackPropertiesCommand = new RelayCommand(ShowTrackProperties);
        OpenFileLocationCommand = new RelayCommand(OpenFileLocation);
        ShowAlbumInfoCommand = new RelayCommand(param =>
        {
            if (param is Album album)
            {
                ShowAlbumInfo(album);
            }
        });
    }

    /// <summary>
    /// 指定されたフォルダー（または保存されたパス）からライブラリをロード・差分同期します
    /// </summary>
    /// <param name="rootFolder">スキャン対象フォルダーパス（省略時は現在のパスまたは設定から読み込み）</param>
    public async void LoadLibrary(string? rootFolder = null)
    {
        try
        {
            await LoadLibraryAsync(rootFolder);
        }
        catch (OperationCanceledException)
        {
            // キャンセル時は正常終了
        }
    }

    /// <summary>
    /// 現在設定されているライブラリフォルダを再スキャンし、追加・削除・更新された楽曲およびアルバムを差分同期します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>差分同期の実行結果</returns>
    public Task<LibrarySyncResult> RescanCurrentFolderAsync(CancellationToken cancellationToken = default)
    {
        string? targetFolder = !string.IsNullOrWhiteSpace(CurrentLibraryPath)
            ? CurrentLibraryPath
            : _settingsService.LoadSettings()?.LastLibraryPath;
        return LoadLibraryAsync(targetFolder, cancellationToken);
    }

    /// <summary>
    /// 指定されたフォルダー（または保存されたパス）からライブラリを非同期でスキャンし、既存コレクションと差分同期します
    /// </summary>
    /// <param name="rootFolder">スキャン対象フォルダーパス（省略時は現在のパスまたは設定から読み込み）</param>
    /// <param name="cancellationToken">外部キャンセレーショントークン</param>
    /// <returns>差分同期の実行結果</returns>
    public async Task<LibrarySyncResult> LoadLibraryAsync(string? rootFolder = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rootFolder))
        {
            var settings = _settingsService.LoadSettings();
            rootFolder = !string.IsNullOrWhiteSpace(settings?.LastLibraryPath)
                ? settings.LastLibraryPath
                : CurrentLibraryPath;
        }

        if (string.IsNullOrWhiteSpace(rootFolder) || !Directory.Exists(rootFolder))
        {
            return new LibrarySyncResult(0, 0, 0, Tracks.Count, Albums.Count);
        }

        var previousCts = _loadCts;
        previousCts?.Cancel();
        previousCts?.Dispose();

        var currentCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loadCts = currentCts;
        var token = currentCts.Token;

        CurrentLibraryPath = rootFolder;
        Volatile.Write(ref _latestScanProgress, 0.0);
        Interlocked.Exchange(ref _lastProgressReportTick, 0);
        Interlocked.Exchange(ref _isProgressDispatchPending, 0);
        ScanProgress = 0.0;
        IsLoading = true;

        bool detectModified = _settingsService.LoadSettings()?.DetectMetadataChangesOnRescan ?? false;

        Dictionary<string, Track> existingTracksByPath = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, DateTime> previousWriteTimes = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, long> previousFileSizes = new(StringComparer.OrdinalIgnoreCase);
        List<Track> currentTracksSnapshot = new();
        Dictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId> existingAlbumIdsSnapshot = new();
        RunOnUiThread(() =>
        {
            foreach (var track in Tracks)
            {
                currentTracksSnapshot.Add(track);
                if (!string.IsNullOrWhiteSpace(track.FilePath))
                {
                    existingTracksByPath.TryAdd(track.FilePath, track);
                }
            }

            foreach (var album in Albums)
            {
                existingAlbumIdsSnapshot.TryAdd(AlbumGroupingResolver.CreateGroupKey(album.Title, album.Artist), album.Id);
            }

            foreach (var kvp in _trackLastWriteTimes)
            {
                previousWriteTimes[kvp.Key] = kvp.Value;
            }

            foreach (var kvp in _trackFileSizes)
            {
                previousFileSizes[kvp.Key] = kvp.Value;
            }
        });

        LibrarySyncResult syncResult = new(0, 0, 0, Tracks.Count, Albums.Count);

        try
        {
            await Task.Run(async () =>
            {
                if (token.IsCancellationRequested) return;

                IReadOnlyList<Track> persistedTracks;
                try
                {
                    persistedTracks = await _libraryService
                        .GetPersistedTracksAsync(token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    persistedTracks = Array.Empty<Track>();
                }

                if (token.IsCancellationRequested) return;

                // Phase 1 のお気に入り照合実行前までに非同期ロードを確実に合流させる
                await InitializeFavoritesAsync(token).ConfigureAwait(false);
                if (token.IsCancellationRequested) return;

                var persistedIdentitiesByPath = new Dictionary<string, (TrackId TrackId, AlbumId AlbumId)>(persistedTracks.Count, StringComparer.OrdinalIgnoreCase);
                var persistedAlbumIdsByKey = new Dictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId>();
                var persistedResolved = AlbumGroupingResolver.Resolve(persistedTracks);
                foreach (var persistedTrack in persistedTracks)
                {
                    if (!string.IsNullOrWhiteSpace(persistedTrack.FilePath))
                    {
                        persistedIdentitiesByPath.TryAdd(persistedTrack.FilePath, (persistedTrack.Id, persistedTrack.AlbumId));
                    }

                    if (persistedResolved.TryGetValue(persistedTrack.Id, out var identity))
                    {
                        persistedAlbumIdsByKey.TryAdd(
                            AlbumGroupingResolver.CreateGroupKey(persistedTrack.Album, identity.AlbumArtist),
                            persistedTrack.AlbumId);
                    }
                }

                // Phase 1: 初回ロード時は tracks.json キャッシュから即時復元し、ローディング表示を最短時間で解除する
                bool restoredFromCache = false;
                IReadOnlyList<FavoriteMetadataChange> phase1FavoriteChanges = [];
                if (existingTracksByPath.Count == 0 && persistedTracks.Count > 0)
                {
                    var phase1Tracks = new List<Track>();
                    var seenPhase1Paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var persistedTrack in persistedTracks)
                    {
                        if (!string.IsNullOrWhiteSpace(persistedTrack.FilePath) &&
                            IsPathUnderFolder(persistedTrack.FilePath, rootFolder) &&
                            seenPhase1Paths.Add(persistedTrack.FilePath))
                        {
                            phase1Tracks.Add(persistedTrack);
                        }
                    }

                    if (phase1Tracks.Count > 0)
                    {
                        // 重いアルバムグループ解決はバックグラウンドスレッドで事前計算しておく
                        var phase1ResolvedIdentities = AlbumGroupingResolver.Resolve(phase1Tracks, persistedAlbumIdsByKey);

                        RunOnUiThread(() =>
                        {
                            if (token.IsCancellationRequested) return;

                            var tracksToAdd = new List<Track>(phase1Tracks.Count);
                            foreach (var cachedTrack in phase1Tracks)
                            {
                                if (existingTracksByPath.TryAdd(cachedTrack.FilePath, cachedTrack))
                                {
                                    tracksToAdd.Add(cachedTrack);
                                    currentTracksSnapshot.Add(cachedTrack);
                                    if (cachedTrack.FileLastWriteTimeUtc.HasValue)
                                    {
                                        DateTime utc = cachedTrack.FileLastWriteTimeUtc.Value.ToUniversalTime();
                                        _trackLastWriteTimes[cachedTrack.FilePath] = utc;
                                        previousWriteTimes[cachedTrack.FilePath] = utc;
                                    }

                                    if (cachedTrack.FileSizeBytes.HasValue)
                                    {
                                        _trackFileSizes[cachedTrack.FilePath] = cachedTrack.FileSizeBytes.Value;
                                        previousFileSizes[cachedTrack.FilePath] = cachedTrack.FileSizeBytes.Value;
                                    }
                                }
                            }

                            if (tracksToAdd.Count > 0)
                            {
                                _tracks.AddRange(tracksToAdd);
                            }

                            SyncAlbumsFromTracks(persistedAlbumIdsByKey, phase1ResolvedIdentities);
                            existingAlbumIdsSnapshot.Clear();
                            foreach (var album in _albums)
                            {
                                existingAlbumIdsSnapshot.TryAdd(AlbumGroupingResolver.CreateGroupKey(album.Title, album.Artist), album.Id);
                            }

                            (_, phase1FavoriteChanges) = ReconcileFavoritesCore(Tracks.ToList(), null, token);
                            restoredFromCache = true;
                            if (ReferenceEquals(_loadCts, currentCts))
                            {
                                IsLoading = false;
                            }
                        });
                    }
                }

                if (token.IsCancellationRequested) return;

                // Phase 2: バックグラウンド差分スキャン
                List<string> files;
                try
                {
                    files = _fileEnumerator(rootFolder)
                        .Where(f => LibraryApplicationService.SupportedAudioExtensions.Contains(Path.GetExtension(f)))
                        .ToList();
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // フォルダー列挙に失敗した場合は全曲削除・永続データ上書きを防ぐため、UI差分適用および永続化同期を中止する
                    System.Diagnostics.Trace.TraceWarning(ex.Message);
                    return;
                }

                if (token.IsCancellationRequested) return;

                var diskFileSet = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
                var removedTracks = existingTracksByPath.Values
                    .Where(t => !diskFileSet.Contains(t.FilePath))
                    .ToList();

                var addedPaths = new List<string>();
                var modifiedPaths = new List<string>();
                var metadataBackfillPaths = new List<string>();
                var currentWriteTimes = new Dictionary<string, DateTime>(files.Count, StringComparer.OrdinalIgnoreCase);
                var currentFileSizes = new Dictionary<string, long?>(files.Count, StringComparer.OrdinalIgnoreCase);

                foreach (string file in files)
                {
                    var (lastWriteUtc, fileSize) = SafeGetFileMetadata(file);
                    currentWriteTimes[file] = lastWriteUtc;
                    currentFileSizes[file] = fileSize;

                    if (!existingTracksByPath.ContainsKey(file))
                    {
                        addedPaths.Add(file);
                    }
                    else
                    {
                        bool hasPrevWrite = previousWriteTimes.TryGetValue(file, out DateTime prevUtc) && prevUtc != DateTime.MinValue;
                        bool hasPrevSize = previousFileSizes.TryGetValue(file, out long prevSize);
                        bool missingCacheMeta = (!hasPrevWrite && lastWriteUtc != DateTime.MinValue)
                            || (!hasPrevSize && fileSize.HasValue);
                        bool writeChanged = hasPrevWrite && prevUtc != lastWriteUtc;
                        bool sizeChanged = hasPrevSize && fileSize.HasValue && prevSize != fileSize.Value;

                        if (detectModified && (missingCacheMeta || writeChanged || sizeChanged))
                        {
                            modifiedPaths.Add(file);
                        }
                        else if (missingCacheMeta)
                        {
                            metadataBackfillPaths.Add(file);
                        }
                    }
                }

                if (token.IsCancellationRequested) return;

                var pathsToParse = new List<string>(addedPaths.Count + modifiedPaths.Count);
                pathsToParse.AddRange(addedPaths);
                pathsToParse.AddRange(modifiedPaths);

                var parsedTracksByPath = new System.Collections.Concurrent.ConcurrentDictionary<string, Track>(StringComparer.OrdinalIgnoreCase);

                if (pathsToParse.Count > 0)
                {
                    int totalToParse = pathsToParse.Count;
                    int processedCount = 0;
                    var parallelOptions = new ParallelOptions
                    {
                        MaxDegreeOfParallelism = MaxMetadataParseParallelism,
                        CancellationToken = token
                    };

                    Parallel.ForEach(pathsToParse, parallelOptions, (file, loopState) =>
                    {
                        if (token.IsCancellationRequested)
                        {
                            loopState.Stop();
                            return;
                        }

                        var parsed = _trackMetadataLoader(file);
                        if (currentWriteTimes.TryGetValue(file, out DateTime parsedWriteUtc) && parsedWriteUtc != DateTime.MinValue)
                        {
                            parsed.FileLastWriteTimeUtc = parsedWriteUtc;
                        }
                        if (currentFileSizes.TryGetValue(file, out long? parsedSize) && parsedSize.HasValue)
                        {
                            parsed.FileSizeBytes = parsedSize.Value;
                        }

                        parsedTracksByPath[file] = parsed;

                        int current = Interlocked.Increment(ref processedCount);
                        double progressValue = (double)current / totalToParse;
                        ReportScanProgress(progressValue, force: current == totalToParse, token);
                    });
                }
                else
                {
                    ReportScanProgress(1.0, force: true, token);
                }

                if (token.IsCancellationRequested) return;

                var addedTracks = new List<Track>(addedPaths.Count);
                foreach (string path in addedPaths)
                {
                    if (parsedTracksByPath.TryGetValue(path, out var addedTrack))
                    {
                        if (persistedIdentitiesByPath.TryGetValue(addedTrack.FilePath, out var existingIdentity) &&
                            (!addedTrack.Id.Equals(existingIdentity.TrackId) || !addedTrack.AlbumId.Equals(existingIdentity.AlbumId)))
                        {
                            addedTrack = CloneTrackWithIds(addedTrack, existingIdentity.TrackId, existingIdentity.AlbumId);
                        }

                        addedTracks.Add(addedTrack);
                    }
                }

                bool hasDiff = removedTracks.Count > 0 || addedTracks.Count > 0 || modifiedPaths.Count > 0 || metadataBackfillPaths.Count > 0;
                if (restoredFromCache && !hasDiff && phase1FavoriteChanges.Count == 0)
                {
                    RunOnUiThread(() =>
                    {
                        if (token.IsCancellationRequested) return;

                        ScanProgress = 1.0;
                        syncResult = new LibrarySyncResult(
                            AddedCount: 0,
                            RemovedCount: 0,
                            UpdatedCount: 0,
                            TotalTrackCount: Tracks.Count,
                            TotalAlbumCount: Albums.Count);
                        LastSyncResult = syncResult;
                        LibrarySynced?.Invoke(syncResult);
                    });
                    return;
                }

                IReadOnlyList<FavoriteMetadataChange> changes = phase1FavoriteChanges;
                List<Track> tracksSnapshot = [];

                // メタデータ更新がない場合は、最終トラック構成のアルバムグループ解決をバックグラウンド側で事前計算する
                IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity>? phase2PreResolvedIdentities = null;
                if (modifiedPaths.Count == 0 && (removedTracks.Count > 0 || addedTracks.Count > 0 || (currentTracksSnapshot.Count > 0 && existingAlbumIdsSnapshot.Count == 0)))
                {
                    var removedSet = removedTracks.Count > 0 ? new HashSet<Track>(removedTracks) : null;
                    var projectedTracks = new List<Track>(currentTracksSnapshot.Count - removedTracks.Count + addedTracks.Count);
                    foreach (var track in currentTracksSnapshot)
                    {
                        if (removedSet == null || !removedSet.Contains(track))
                        {
                            projectedTracks.Add(track);
                        }
                    }

                    projectedTracks.AddRange(addedTracks);

                    var mergedAlbumIdsByKey = new Dictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId>(existingAlbumIdsSnapshot);
                    foreach (var kvp in persistedAlbumIdsByKey)
                    {
                        mergedAlbumIdsByKey.TryAdd(kvp.Key, kvp.Value);
                    }

                    phase2PreResolvedIdentities = AlbumGroupingResolver.Resolve(projectedTracks, mergedAlbumIdsByKey);
                }

                RunOnUiThread(() =>
                {
                    if (token.IsCancellationRequested) return;

                    // 1. 削除・新規追加トラックの反映を単一通知へ統合（DeferNotifications）
                    if (removedTracks.Count > 0 || addedTracks.Count > 0)
                    {
                        using (_tracks.DeferNotifications())
                        {
                            foreach (var removed in removedTracks)
                            {
                                _tracks.Remove(removed);
                                if (ReferenceEquals(SelectedTrack, removed))
                                {
                                    SelectedTrack = null;
                                }
                            }

                            if (addedTracks.Count > 0)
                            {
                                _tracks.AddRange(addedTracks);
                            }
                        }

                        foreach (var removed in removedTracks)
                        {
                            TrackRemoved?.Invoke(removed);
                        }
                    }

                    // 2. 更新された既存トラックのメタデータをインプレース反映（インスタンス参照を維持）
                    int updatedCount = 0;
                    foreach (string modPath in modifiedPaths)
                    {
                        if (existingTracksByPath.TryGetValue(modPath, out var existingTrack) &&
                            parsedTracksByPath.TryGetValue(modPath, out var parsedTrack))
                        {
                            CopyTrackMetadata(parsedTrack, existingTrack);
                            updatedCount++;
                        }
                    }

                    // 2b. 旧キャッシュ形式からの移行レコードへファイルメタデータを補完（TagLib 非実行）
                    foreach (string backfillPath in metadataBackfillPaths)
                    {
                        if (existingTracksByPath.TryGetValue(backfillPath, out var existingTrack))
                        {
                            if (currentWriteTimes.TryGetValue(backfillPath, out DateTime writeUtc) && writeUtc != DateTime.MinValue)
                            {
                                existingTrack.FileLastWriteTimeUtc = writeUtc;
                                _trackLastWriteTimes[backfillPath] = writeUtc;
                            }
                            if (currentFileSizes.TryGetValue(backfillPath, out long? fileSize) && fileSize.HasValue)
                            {
                                existingTrack.FileSizeBytes = fileSize.Value;
                                _trackFileSizes[backfillPath] = fileSize.Value;
                            }
                        }
                    }

                    // 3. ファイル更新日時・サイズキャッシュを同期
                    foreach (var removed in removedTracks)
                    {
                        _trackLastWriteTimes.Remove(removed.FilePath);
                        _trackFileSizes.Remove(removed.FilePath);
                    }
                    foreach (string addedPath in addedPaths)
                    {
                        if (currentWriteTimes.TryGetValue(addedPath, out DateTime writeUtc) && writeUtc != DateTime.MinValue)
                        {
                            _trackLastWriteTimes[addedPath] = writeUtc;
                        }
                        if (currentFileSizes.TryGetValue(addedPath, out long? fileSize) && fileSize.HasValue)
                        {
                            _trackFileSizes[addedPath] = fileSize.Value;
                        }
                    }
                    foreach (string modPath in modifiedPaths)
                    {
                        if (currentWriteTimes.TryGetValue(modPath, out DateTime writeUtc) && writeUtc != DateTime.MinValue)
                        {
                            _trackLastWriteTimes[modPath] = writeUtc;
                        }
                        if (currentFileSizes.TryGetValue(modPath, out long? fileSize) && fileSize.HasValue)
                        {
                            _trackFileSizes[modPath] = fileSize.Value;
                        }
                    }

                    // 4. アルバムコレクションを事前ソート済みの一括反映で差分同期
                    bool hasTrackDiff = removedTracks.Count > 0 || addedTracks.Count > 0 || updatedCount > 0 || (Tracks.Count > 0 && Albums.Count == 0);
                    if (hasTrackDiff)
                    {
                        SyncAlbumsFromTracks(persistedAlbumIdsByKey, phase2PreResolvedIdentities);
                    }
                    else if (metadataBackfillPaths.Count > 0 && string.Equals(SelectedSortOption, "DataSize", StringComparison.Ordinal))
                    {
                        SortLibrary();
                    }

                    // 6. お気に入り状態の再照合（フォルダ移動・パス変更時もメタデータ一致でパスを自動更新）
                    if (!restoredFromCache || hasTrackDiff)
                    {
                        var (_, phase2Changes) = ReconcileFavoritesCore(Tracks.ToList(), null, token);
                        if (phase1FavoriteChanges.Count > 0 && phase2Changes.Count > 0)
                        {
                            var combined = new List<FavoriteMetadataChange>(phase1FavoriteChanges.Count + phase2Changes.Count);
                            combined.AddRange(phase1FavoriteChanges);
                            combined.AddRange(phase2Changes);
                            changes = combined;
                        }
                        else if (phase2Changes.Count > 0)
                        {
                            changes = phase2Changes;
                        }
                    }
                    tracksSnapshot = Tracks.ToList();

                    ScanProgress = 1.0;
                    syncResult = new LibrarySyncResult(
                        AddedCount: addedTracks.Count,
                        RemovedCount: removedTracks.Count,
                        UpdatedCount: updatedCount,
                        TotalTrackCount: Tracks.Count,
                        TotalAlbumCount: Albums.Count);
                    LastSyncResult = syncResult;
                    LibrarySynced?.Invoke(syncResult);
                    NotifyLibrarySyncResult(syncResult);
                });

                _libraryService.SaveFavoriteMetadata(changes);
                bool shouldPersist = !restoredFromCache || hasDiff || changes.Count > 0;
                if (shouldPersist && !token.IsCancellationRequested)
                {
                    try
                    {
                        await _libraryService.SyncLibraryTracksAsync(tracksSnapshot, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Trace.TraceWarning(ex.Message);
                    }
                }
            }, token);
        }
        catch (OperationCanceledException)
        {
            // キャンセル時は正常終了
        }
        finally
        {
            if (ReferenceEquals(_loadCts, currentCts))
            {
                if (token.IsCancellationRequested)
                {
                    RunOnUiThread(() => ScanProgress = 0.0);
                }
                IsLoading = false;
            }
            currentCts.Dispose();
            if (ReferenceEquals(_loadCts, currentCts))
            {
                _loadCts = null;
            }
        }

        return syncResult;
    }

    private static Track ExtractTrackFromFile(string file)
    {
        if (AudioEffector.Infrastructure.Audio.DsdFormatParser.IsDsdExtension(file))
        {
            Track? dsdTrack = TagLibMetadataExtractor.TryExtractDsdMetadata(file);
            if (dsdTrack != null)
            {
                return dsdTrack;
            }
        }

        var track = new Track
        {
            FilePath = file,
            Title = Path.GetFileNameWithoutExtension(file),
            Artist = "Unknown Artist",
            Album = "Unknown Album"
        };

        try
        {
            using var tfile = TagLib.File.Create(file);
            var (title, artist, album, genre) = TagLibMetadataExtractor.ExtractDisplayTags(tfile.Tag, file);
            track.Title = title;
            track.Artist = artist;
            track.AlbumArtist = TagLibMetadataExtractor.ExtractAlbumArtist(tfile.Tag);
            track.Album = album;
            track.Duration = tfile.Properties.Duration;
            track.Year = tfile.Tag.Year;
            track.TrackNumber = tfile.Tag.Track;
            track.Genre = genre;

            track.Bitrate = tfile.Properties.AudioBitrate;
            track.SampleRate = tfile.Properties.AudioSampleRate;
            track.BitsPerSample = tfile.Properties.BitsPerSample;
            var codecDescriptions = TagLibMetadataExtractor.ExtractAudioCodecDescriptions(tfile.Properties);
            track.Format = AudioQualityClassifier.ResolveFormatName(file, codecDescriptions);
            track.IsLossless = AudioQualityClassifier.IsLossless(file, codecDescriptions, track.Format);
            track.IsHiRes = AudioQualityClassifier.IsHiRes(track.SampleRate, track.BitsPerSample, track.Format);
        }
        catch
        {
            // タグ読み込み失敗時はファイル名ベースの既定値を維持
        }

        return track;
    }

    private static (DateTime LastWriteTimeUtc, long? FileSizeBytes) SafeGetFileMetadata(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists)
            {
                return (DateTime.MinValue, null);
            }

            return (info.LastWriteTimeUtc, info.Length);
        }
        catch
        {
            return (DateTime.MinValue, null);
        }
    }

    private static bool IsPathUnderFolder(string filePath, string rootFolder)
    {
        try
        {
            string fullFile = Path.GetFullPath(filePath);
            string fullRoot = Path.GetFullPath(rootFolder)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            return fullFile.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static void CopyTrackMetadata(Track source, Track destination)
    {
        destination.Title = source.Title;
        destination.Artist = source.Artist;
        destination.AlbumArtist = source.AlbumArtist;
        destination.Album = source.Album;
        destination.Duration = source.Duration;
        destination.Year = source.Year;
        destination.TrackNumber = source.TrackNumber;
        destination.Genre = source.Genre;
        destination.Bitrate = source.Bitrate;
        destination.SampleRate = source.SampleRate;
        destination.BitsPerSample = source.BitsPerSample;
        destination.Format = source.Format;
        destination.IsLossless = source.IsLossless;
        destination.IsHiRes = source.IsHiRes;
        destination.FileLastWriteTimeUtc = source.FileLastWriteTimeUtc;
        destination.FileSizeBytes = source.FileSizeBytes;
    }

    private static Track CloneTrackWithIds(Track source, TrackId id, AlbumId albumId)
    {
        return new Track(
            id: id,
            filePath: Domain.ValueObjects.AudioPath.Create(source.FilePath),
            title: source.Title,
            artist: source.Artist,
            album: source.Album,
            duration: source.Duration,
            year: source.Year,
            trackNumber: source.TrackNumber,
            bitrate: source.Bitrate,
            sampleRate: source.SampleRate,
            bitsPerSample: source.BitsPerSample,
            format: source.Format,
            genre: source.Genre,
            isFavorite: source.IsFavorite,
            isLossless: source.IsLossless,
            isHiRes: source.IsHiRes,
            albumId: albumId,
            albumArtist: source.AlbumArtist,
            fileLastWriteTimeUtc: source.FileLastWriteTimeUtc,
            fileSizeBytes: source.FileSizeBytes);
    }

    private void SyncAlbumsFromTracks(
        IReadOnlyDictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId>? persistedAlbumIdsByKey = null,
        IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity>? preResolvedIdentities = null)
    {
        IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity> resolvedIdentities;
        if (CanApplyPreResolvedIdentities(_tracks, preResolvedIdentities))
        {
            resolvedIdentities = preResolvedIdentities!;
            foreach (var track in _tracks)
            {
                if (track != null && resolvedIdentities.TryGetValue(track.Id, out var identity))
                {
                    track.AlbumId = identity.AlbumId;
                }
            }
        }
        else
        {
            var existingAlbumIdsByKey = new Dictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId>(_albums.Count);
            foreach (var album in _albums)
            {
                existingAlbumIdsByKey.TryAdd(AlbumGroupingResolver.CreateGroupKey(album.Title, album.Artist), album.Id);
            }

            if (persistedAlbumIdsByKey != null)
            {
                foreach (var kvp in persistedAlbumIdsByKey)
                {
                    existingAlbumIdsByKey.TryAdd(kvp.Key, kvp.Value);
                }
            }

            resolvedIdentities = AlbumGroupingResolver.ResolveAndApply(_tracks, existingAlbumIdsByKey);
        }

        var grouped = _tracks
            .GroupBy(t => t.AlbumId)
            .ToList();

        var existingAlbumsById = new Dictionary<AlbumId, Album>(_albums.Count);
        foreach (var album in _albums)
        {
            existingAlbumsById.TryAdd(album.Id, album);
        }

        var activeAlbumIds = new HashSet<AlbumId>(grouped.Select(g => g.Key));

        // 収録曲がゼロになったアルバムを特定し、展開・選択状態を解除
        var albumsToRemove = _albums.Where(a => !activeAlbumIds.Contains(a.Id)).ToList();
        foreach (var emptyAlbum in albumsToRemove)
        {
            if (ReferenceEquals(ExpandedAlbum, emptyAlbum))
            {
                CloseExpandedAlbum();
            }
            if (ReferenceEquals(SelectedAlbum, emptyAlbum))
            {
                SelectedAlbum = null;
            }
        }

        // 既存アルバムの更新および新規アルバムの構築をローカルリスト上で完了させる
        var nextAlbums = new List<Album>(grouped.Count);
        foreach (var group in grouped)
        {
            var orderedTracks = group
                .OrderBy(t => t.TrackNumber)
                .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
            uint albumYear = orderedTracks
                .Select(t => t.Year)
                .Where(y => y > 0)
                .GroupBy(y => y)
                .OrderByDescending(z => z.Count())
                .FirstOrDefault()?.Key ?? 0;
            string albumTitle = string.IsNullOrWhiteSpace(orderedTracks[0].Album) ? "Unknown Album" : orderedTracks[0].Album.Trim();
            string representativeArtist = resolvedIdentities.TryGetValue(orderedTracks[0].Id, out var identity)
                ? identity.AlbumArtist
                : (string.IsNullOrWhiteSpace(orderedTracks[0].Artist) ? "Unknown Artist" : orderedTracks[0].Artist.Trim());

            if (existingAlbumsById.TryGetValue(group.Key, out var existingAlbum))
            {
                existingAlbum.Title = albumTitle;
                existingAlbum.Artist = representativeArtist;
                existingAlbum.Year = albumYear;
                if (!AreTrackListsIdentical(existingAlbum.Tracks, orderedTracks))
                {
                    existingAlbum.Tracks = orderedTracks;
                }
                nextAlbums.Add(existingAlbum);
            }
            else
            {
                nextAlbums.Add(new Album(
                    name: albumTitle,
                    artist: representativeArtist,
                    year: albumYear,
                    tracks: orderedTracks,
                    id: group.Key));
            }
        }

        // 現在のソート条件で事前に並べ替えた上で、差分・順序変更がある場合のみ 1 回の Reset で一括反映する
        var sortedAlbums = GetSortedAlbumList(nextAlbums);
        if (!AreAlbumListsIdentical(_albums, sortedAlbums))
        {
            _albums.ReplaceAll(sortedAlbums);
        }
        else if (!string.IsNullOrWhiteSpace(_albumSearchKeyword))
        {
            // 既存 Album の Title / Artist / Tracks が in-place 更新された場合も検索結果を再評価する
            ApplyAlbumFilter();
        }

        foreach (var emptyAlbum in albumsToRemove)
        {
            AlbumRemoved?.Invoke(emptyAlbum);
        }
    }

    private static bool CanApplyPreResolvedIdentities(
        BulkObservableCollection<Track> tracks,
        IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity>? preResolvedIdentities)
    {
        if (preResolvedIdentities == null || preResolvedIdentities.Count != tracks.Count)
        {
            return false;
        }

        foreach (var track in tracks)
        {
            if (track != null && !preResolvedIdentities.ContainsKey(track.Id))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AreTrackListsIdentical(List<Track> current, List<Track> target)
    {
        if (current.Count != target.Count)
        {
            return false;
        }

        for (int i = 0; i < current.Count; i++)
        {
            if (!ReferenceEquals(current[i], target[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AreAlbumListsIdentical(BulkObservableCollection<Album> current, List<Album> target)
    {
        if (current.Count != target.Count)
        {
            return false;
        }

        for (int i = 0; i < current.Count; i++)
        {
            if (!ReferenceEquals(current[i], target[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static int GetAudioQualityRank(Album album)
    {
        if (album.ContainsHiRes)
        {
            return 2;
        }

        if (album.ContainsLossless)
        {
            return 1;
        }

        return 0;
    }

    private List<Album> GetSortedAlbumList(IEnumerable<Album> source)
    {
        return SelectedSortOption switch
        {
            "Artist" => IsAscending
                ? source.OrderBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                        .ToList()
                : source.OrderByDescending(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
            "Album" => IsAscending
                ? source.OrderBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                        .ToList()
                : source.OrderByDescending(a => a.Title, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
            "ReleaseYear" => IsAscending
                ? source.OrderBy(a => a.Year == 0 ? 1 : 0)
                        .ThenBy(a => a.Year)
                        .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                        .ToList()
                : source.OrderBy(a => a.Year == 0 ? 1 : 0)
                        .ThenByDescending(a => a.Year)
                        .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
            "TrackCount" => IsAscending
                ? source.OrderBy(a => a.TrackCount)
                        .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                        .ToList()
                : source.OrderByDescending(a => a.TrackCount)
                        .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
            "TotalDuration" => IsAscending
                ? source.OrderBy(a => a.TotalDuration)
                        .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                        .ToList()
                : source.OrderByDescending(a => a.TotalDuration)
                        .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
            "AudioQuality" => IsAscending
                ? source.OrderBy(GetAudioQualityRank)
                        .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                        .ToList()
                : source.OrderByDescending(GetAudioQualityRank)
                        .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
            "DataSize" => IsAscending
                ? source.OrderBy(a => a.TotalFileSizeBytes)
                        .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                        .ToList()
                : source.OrderByDescending(a => a.TotalFileSizeBytes)
                        .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(a => a.Title, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
            _ => source.ToList()
        };
    }

    /// <summary>
    /// ライブラリをソート条件と昇順/降順に従って並び替えます
    /// </summary>
    public void SortLibrary()
    {
        CloseExpandedAlbum();
        if (_albums.Count == 0) return;

        var sorted = GetSortedAlbumList(_albums);
        if (!AreAlbumListsIdentical(_albums, sorted))
        {
            _albums.ReplaceAll(sorted);
        }
    }

    private void OnAlbumsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        ApplyAlbumFilter();
    }

    private void ClearAlbumSearch()
    {
        CancelPendingAlbumSearchDebounce();
        if (string.IsNullOrEmpty(_albumSearchKeyword))
        {
            return;
        }

        _albumSearchKeyword = string.Empty;
        OnPropertyChanged(nameof(AlbumSearchKeyword));
        CloseExpandedAlbum();
        ApplyAlbumFilter();
    }

    private void ScheduleAlbumSearchRefresh()
    {
        CancelPendingAlbumSearchDebounce();
        if (_disposed)
        {
            return;
        }

        if (AlbumSearchDebounceDelay <= TimeSpan.Zero || string.IsNullOrEmpty(_albumSearchKeyword))
        {
            ApplyAlbumFilter();
            return;
        }

        var cts = new CancellationTokenSource();
        _albumSearchDebounceCts = cts;
        var token = cts.Token;
        var delay = AlbumSearchDebounceDelay;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
                if (token.IsCancellationRequested || _disposed)
                {
                    return;
                }

                void ApplyIfStillActive()
                {
                    if (!token.IsCancellationRequested && !_disposed)
                    {
                        ApplyAlbumFilter();
                    }
                }

                Dispatcher? dispatcher = GetActiveUiDispatcher();
                if (dispatcher == null)
                {
                    ApplyIfStillActive();
                }
                else
                {
                    _ = dispatcher.InvokeAsync(ApplyIfStillActive, DispatcherPriority.Normal, CancellationToken.None);
                }
            }
            catch (OperationCanceledException)
            {
                // キャンセル時は正常終了
            }
            catch (ObjectDisposedException)
            {
                // 破棄時は正常終了
            }
            finally
            {
                if (ReferenceEquals(Interlocked.CompareExchange(ref _albumSearchDebounceCts, null, cts), cts))
                {
                    cts.Dispose();
                }
            }
        }, CancellationToken.None);
    }

    private void CancelPendingAlbumSearchDebounce()
    {
        var previous = Interlocked.Exchange(ref _albumSearchDebounceCts, null);
        if (previous == null)
        {
            return;
        }

        try
        {
            previous.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 既に破棄済み
        }
        finally
        {
            previous.Dispose();
        }
    }

    private void ApplyAlbumFilter()
    {
        if (_disposed)
        {
            return;
        }

        List<Album> filtered;
        if (string.IsNullOrWhiteSpace(_albumSearchKeyword))
        {
            filtered = _albums.ToList();
        }
        else
        {
            string[] tokens = _albumSearchKeyword.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            filtered = _albums.Where(album => MatchesAlbumSearch(album, tokens)).ToList();
        }

        if (!AreAlbumListsIdentical(_filteredAlbums, filtered))
        {
            _filteredAlbums.ReplaceAll(filtered);
        }

        OnPropertyChanged(nameof(IsAlbumSearchEmpty));
        UpdateAlbumSummaryText();
    }

    private void UpdateAlbumSummaryText()
    {
        AlbumSummaryText = string.IsNullOrWhiteSpace(_albumSearchKeyword)
            ? string.Format(CultureInfo.InvariantCulture, "全 {0:N0} 作品", _albums.Count)
            : string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0} 作品", _filteredAlbums.Count, _albums.Count);
    }

    private static bool MatchesAlbumSearch(Album album, string[] tokens)
    {
        foreach (string token in tokens)
        {
            bool matched =
                (!string.IsNullOrEmpty(album.Title) && album.Title.Contains(token, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(album.Artist) && album.Artist.Contains(token, StringComparison.OrdinalIgnoreCase)) ||
                album.Tracks.Any(t => !string.IsNullOrEmpty(t.Title) && t.Title.Contains(token, StringComparison.OrdinalIgnoreCase));

            if (!matched)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// アルバム全体を再生します
    /// </summary>
    /// <param name="album">再生対象のアルバム</param>
    public void PlayAlbum(Album album)
    {
        if (album == null || album.Tracks.Count == 0) return;

        var tracks = album.Tracks.ToList();
        Track startTrack;
        if (_audioService.IsShuffleEnabled)
        {
            var rng = new Random();
            startTrack = tracks[rng.Next(tracks.Count)];
        }
        else
        {
            startTrack = tracks.First();
        }

        startTrack.IsPlaying = true;
        PlaybackRequested?.Invoke(tracks, startTrack, album.Title, album.Artist);
        _audioService.SetPlaylist(tracks, startTrack);
        _audioService.PlayTrack(startTrack);
    }

    /// <summary>
    /// アルバム全体を再生します（コマンドパラメータ用）
    /// </summary>
    private void PlayAlbum(object? parameter)
    {
        if (parameter is Album album)
        {
            PlayAlbum(album);
        }
    }

    /// <summary>
    /// アルバムを次に再生するようキューに追加します
    /// </summary>
    private void PlayNextAlbum(object? parameter)
    {
        if (parameter is Album album && album.Tracks.Count > 0)
        {
            EnqueueRequested?.Invoke(album.Tracks, true);
            _toastService?.ShowInfo($"アルバム「{album.Title}」を次に再生に追加しました（{album.Tracks.Count} 曲）");
        }
    }

    /// <summary>
    /// アルバムをキュー末尾に追加します
    /// </summary>
    private void EnqueueAlbum(object? parameter)
    {
        if (parameter is Album album && album.Tracks.Count > 0)
        {
            EnqueueRequested?.Invoke(album.Tracks, false);
            _toastService?.ShowInfo($"アルバム「{album.Title}」を再生キューに追加しました（{album.Tracks.Count} 曲）");
        }
    }

    /// <summary>
    /// アルバムをライブラリから削除します
    /// </summary>
    /// <summary>
    /// アルバム収録曲トレイの展開・折りたたみを切り替えます（排他制御）。
    /// </summary>
    /// <param name="album">対象のアルバム</param>
    public void ToggleAlbumTracks(Album album)
    {
        ArgumentNullException.ThrowIfNull(album);

        if (_expandedAlbum == album)
        {
            album.IsTracksExpanded = false;
            ExpandedAlbum = null;
        }
        else
        {
            if (_expandedAlbum != null)
            {
                _expandedAlbum.IsTracksExpanded = false;
            }
            album.IsTracksExpanded = true;
            ExpandedAlbum = album;
        }
    }

    /// <summary>
    /// 展開中のアルバム収録曲トレイを安全に閉じます。
    /// </summary>
    public void CloseExpandedAlbum()
    {
        if (_expandedAlbum != null)
        {
            _expandedAlbum.IsTracksExpanded = false;
            ExpandedAlbum = null;
        }
    }

    /// <summary>
    /// アルバムの詳細情報画面への遷移を要求します。展開中の収録曲トレイがあれば自動的に閉じます。
    /// </summary>
    /// <param name="album">対象アルバム</param>
    public void ShowAlbumInfo(Album album)
    {
        ArgumentNullException.ThrowIfNull(album);
        CloseExpandedAlbum();
        AlbumDetailRequested?.Invoke(album);
    }

    private void DeleteAlbum(object? parameter)
    {
        if (parameter is Album album)
        {
            bool confirmed = _dialogService.ShowConfirmation(
                $"アルバム '{album.Title}' をライブラリから除外しますか？\n（ディスク上の音楽ファイルは削除されません）",
                "ライブラリからの除外確認",
                DialogIcon.Question,
                DialogButtons.YesNo,
                isDestructive: true);

            if (confirmed)
            {
                var tracksToRemove = album.Tracks.ToList();
                _albums.Remove(album);

                using (_tracks.DeferNotifications())
                {
                    foreach (var track in tracksToRemove)
                    {
                        _tracks.Remove(track);
                    }
                }

                RemoveFavoriteEntries(tracksToRemove);
                _libraryService.SyncLibraryTracks(Tracks.ToList());
                AlbumRemoved?.Invoke(album);
            }
        }
    }

    /// <summary>
    /// トラックを再生します
    /// </summary>
    private void PlayTrack(object? parameter)
    {
        if (parameter is Track track)
        {
            // 所属アルバムを探してキューをセット
            var album = Albums.FirstOrDefault(a => a.Tracks.Contains(track));
            if (album != null)
            {
                var fullTracks = album.Tracks.ToList();
                int trackIndex = fullTracks.IndexOf(track);
                // #276: 途中曲から再生開始した際に選択曲より前の楽曲を再生キューに残さない
                var queueTracks = trackIndex >= 0
                    ? fullTracks.Skip(trackIndex).ToList()
                    : fullTracks;

                // #299: 右側パネルにはアルバムの全収録曲を表示し、再生キューには選択曲以降のみを渡す
                PlaybackRequested?.Invoke(fullTracks, track, album.Title, album.Artist);
                _audioService.SetPlaylist(queueTracks, track);
            }
            else
            {
                PlaybackRequested?.Invoke([track], track, track.Album, track.Artist);
                _audioService.SetPlaylist([track], track);
            }
            _audioService.PlayTrack(track);
        }
    }

    /// <summary>
    /// トラックを次に再生するようキューに追加します
    /// </summary>
    private void PlayNextTrack(object? parameter)
    {
        if (parameter is Track track)
        {
            EnqueueRequested?.Invoke([track], true);
            _toastService?.ShowInfo($"「{track.Title}」を次に再生に追加しました");
        }
    }

    /// <summary>
    /// トラックをキュー末尾に追加します
    /// </summary>
    private void EnqueueTrack(object? parameter)
    {
        if (parameter is Track track)
        {
            EnqueueRequested?.Invoke([track], false);
            _toastService?.ShowInfo($"「{track.Title}」を再生キューに追加しました");
        }
    }

    private void NotifyLibrarySyncResult(LibrarySyncResult syncResult)
    {
        if (_toastService == null)
        {
            return;
        }

        var parts = new List<string>(3);
        if (syncResult.AddedCount > 0)
        {
            parts.Add($"新規 {syncResult.AddedCount} 曲");
        }

        if (syncResult.UpdatedCount > 0)
        {
            parts.Add($"更新 {syncResult.UpdatedCount} 曲");
        }

        if (syncResult.RemovedCount > 0)
        {
            parts.Add($"削除 {syncResult.RemovedCount} 曲");
        }

        if (parts.Count > 0)
        {
            _toastService.ShowSuccess($"ライブラリスキャン完了（{string.Join(" / ", parts)}）");
        }
        else
        {
            _toastService.ShowInfo($"ライブラリスキャン完了（全 {syncResult.TotalTrackCount} 曲・変更なし）");
        }
    }

    /// <summary>
    /// お気に入りエントリ一覧をリポジトリから非同期で初回読み込みします。
    /// すでに読み込み済みの場合は即座に完了し、同時呼び出し時は進行中の読み込みへ合流します。
    /// 共有読み込み本体は特定呼び出し元のキャンセレーショントークンへ結合しないため、
    /// 先行呼び出し元がキャンセルされても後続の合流元は巻き添え中断されません。
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>読み込み完了タスク</returns>
    public Task InitializeFavoritesAsync(CancellationToken cancellationToken = default)
    {
        if (IsFavoritesLoaded)
        {
            return Task.CompletedTask;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        Task loadTask;
        lock (_favoritesInitLock)
        {
            if (IsFavoritesLoaded)
            {
                return Task.CompletedTask;
            }

            if (_favoritesLoadTask == null || _favoritesLoadTask.IsCompleted)
            {
                _favoritesLoadTask = LoadFavoritesCoreAsync();
            }

            loadTask = _favoritesLoadTask;
        }

        return cancellationToken.CanBeCanceled
            ? loadTask.WaitAsync(cancellationToken)
            : loadTask;
    }

    private async Task LoadFavoritesCoreAsync()
    {
        try
        {
            var loadedFavorites = await _libraryService
                .GetFavoriteEntriesAsync(CancellationToken.None)
                .ConfigureAwait(false);

            lock (_favoritesLock)
            {
                if (!_favoritesLoaded)
                {
                    _favoriteEntries.Clear();
                    _favoriteEntries.AddRange(loadedFavorites);
                    _favoritesLoaded = true;
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
            lock (_favoritesLock)
            {
                _favoritesLoaded = true;
            }
        }
        finally
        {
            lock (_favoritesInitLock)
            {
                _favoritesLoadTask = null;
            }
        }
    }

    private void EnsureFavoritesLoaded()
    {
        lock (_favoritesLock)
        {
            if (_favoritesLoaded)
            {
                return;
            }
        }

        Task? inFlight;
        lock (_favoritesInitLock)
        {
            inFlight = _favoritesLoadTask;
        }

        if (inFlight != null)
        {
            try
            {
                inFlight.GetAwaiter().GetResult();
                lock (_favoritesLock)
                {
                    if (_favoritesLoaded)
                    {
                        return;
                    }
                }
            }
            catch
            {
                // キャンセル・失敗時は同期フォールバックで確実に読み込む
            }
        }

        var loadedFavorites = _libraryService.LoadFavoriteEntries();
        lock (_favoritesLock)
        {
            if (!_favoritesLoaded)
            {
                _favoriteEntries.Clear();
                _favoriteEntries.AddRange(loadedFavorites);
                _favoritesLoaded = true;
            }
        }
    }

    /// <summary>
    /// トラックのお気に入り状態を切り替えます
    /// </summary>
    /// <param name="parameter">対象トラック（Track型）</param>
    public void ToggleFavorite(object? parameter)
    {
        if (parameter is Track track)
        {
            EnsureFavoritesLoaded();

            bool newFavoriteState = !track.IsFavorite;
            track.IsFavorite = newFavoriteState;

            FavoriteTrackEntry referenceEntry = FavoriteTrackEntry.FromTrack(track);

            lock (_favoritesLock)
            {
                if (newFavoriteState)
                {
                    var existing = FavoriteTrackMatcher.FindBestMatchingEntry(track, _favoriteEntries);
                    if (existing != null)
                    {
                        int existingIndex = _favoriteEntries.IndexOf(existing);
                        referenceEntry = existing.WithUpdatedTrack(track);
                        _favoriteEntries[existingIndex] = referenceEntry;
                    }
                    else
                    {
                        _favoriteEntries.Add(referenceEntry);
                    }
                }
                else
                {
                    _favoriteEntries.RemoveAll(entry => FavoriteTrackMatcher.IsMatchForRemoval(entry, track));
                }

                _libraryService.SetFavorite(track, newFavoriteState ? referenceEntry : null);
            }

            // ライブラリ内の同一楽曲インスタンスへお気に入り状態を同期
            foreach (var libraryTrack in Tracks)
            {
                if (!ReferenceEquals(libraryTrack, track) &&
                    FavoriteTrackMatcher.IsMatchForRemoval(referenceEntry, libraryTrack))
                {
                    libraryTrack.SetFavorite(newFavoriteState);
                }
            }

            FavoriteToggled?.Invoke(track);
        }
    }

    /// <summary>
    /// リポジトリからお気に入り一覧を再読み込みし、現在のライブラリ内トラックのお気に入り表示状態を即時同期します
    /// </summary>
    public void ReloadFavoritesFromRepository()
    {
        var loadedFavorites = _libraryService.LoadFavoriteEntries();
        lock (_favoritesLock)
        {
            _favoriteEntries.Clear();
            _favoriteEntries.AddRange(loadedFavorites);
            _favoritesLoaded = true;
        }

        RunOnUiThread(() =>
        {
            var currentTracks = Tracks.ToList();
            foreach (var track in currentTracks)
            {
                bool isFav = IsTrackFavorite(track);
                if (track.IsFavorite != isFav)
                {
                    track.SetFavorite(isFav);
                }
            }
        });
    }

    /// <summary>
    /// 現在のライブラリ内トラック一覧へお気に入り状態を照合・反映し、パスやメタデータの差分があれば永続化します
    /// </summary>
    public void SyncFavoritesWithLibraryTracks()
    {
        ReconcileFavoriteEntries(Tracks.ToList());
    }

    /// <summary>
    /// 指定されたトラックがお気に入り登録されているかどうかをメタデータおよびパスで判定します
    /// </summary>
    /// <param name="track">判定対象のトラック</param>
    /// <returns>お気に入り登録されている場合はtrue</returns>
    public bool IsTrackFavorite(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        EnsureFavoritesLoaded();

        List<FavoriteTrackEntry> snapshot;
        lock (_favoritesLock)
        {
            snapshot = _favoriteEntries.ToList();
        }

        return FavoriteTrackMatcher.FindBestMatchingEntry(track, snapshot) != null;
    }

    /// <summary>
    /// お気に入り一覧表示用のトラックリストをライブラリ内のメタデータ一致（およびフォールバック読込）で解決して取得します
    /// </summary>
    /// <param name="fallbackTrackLoader">ライブラリ内に存在しない楽曲をLastKnownFilePathから読み込むフォールバックローダー（任意）</param>
    /// <returns>お気に入り登録順に解決されたトラック一覧</returns>
    public IReadOnlyList<Track> GetFavoriteTracks(Func<string, Track?>? fallbackTrackLoader = null)
    {
        var result = ReconcileFavoriteEntries(Tracks.ToList(), fallbackTrackLoader);
        return result.MatchedTracks;
    }

    private FavoriteReconciliationResult ReconcileFavoriteEntries(
        IReadOnlyList<Track> tracks,
        Func<string, Track?>? fallbackTrackLoader = null,
        CancellationToken cancellationToken = default)
    {
        var (result, changes) = ReconcileFavoritesCore(tracks, fallbackTrackLoader, cancellationToken);
        _libraryService.SaveFavoriteMetadata(changes);
        return result;
    }

    private (FavoriteReconciliationResult Result, IReadOnlyList<FavoriteMetadataChange> Changes) ReconcileFavoritesCore(
        IReadOnlyList<Track> tracks,
        Func<string, Track?>? fallbackTrackLoader = null,
        CancellationToken cancellationToken = default)
    {
        EnsureFavoritesLoaded();

        List<FavoriteTrackEntry> snapshot;
        lock (_favoritesLock)
        {
            snapshot = _favoriteEntries.ToList();
        }

        var result = FavoriteTrackMatcher.Reconcile(snapshot, tracks, fallbackTrackLoader);
        var changes = new List<FavoriteMetadataChange>();
        if (result.HasEntryChanges && !cancellationToken.IsCancellationRequested)
        {
            lock (_favoritesLock)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    for (int i = 0; i < snapshot.Count; i++)
                    {
                        if (!ReferenceEquals(snapshot[i], result.UpdatedEntries[i]))
                        {
                            int currentIndex = _favoriteEntries.FindIndex(e => ReferenceEquals(e, snapshot[i]));
                            if (currentIndex >= 0)
                            {
                                _favoriteEntries[currentIndex] = result.UpdatedEntries[i];
                                changes.Add(new FavoriteMetadataChange(snapshot[i], result.UpdatedEntries[i]));
                            }
                        }
                    }
                }
            }
        }

        return (result, changes);
    }

    private void RemoveFavoriteEntries(IEnumerable<Track> removedTracks)
    {
        EnsureFavoritesLoaded();

        lock (_favoritesLock)
        {
            foreach (var track in removedTracks)
            {
                if (_favoriteEntries.RemoveAll(entry => FavoriteTrackMatcher.IsMatchForRemoval(entry, track)) > 0)
                {
                    _libraryService.SetFavorite(track, null);
                }
            }
        }
    }

    /// <summary>
    /// トラックをライブラリから削除します
    /// </summary>
    private void DeleteTrack(object? parameter)
    {
        if (parameter is Track track)
        {
            bool confirmed = _dialogService.ShowConfirmation(
                $"'{track.Title}' をライブラリから除外しますか？\n（ディスク上の音楽ファイルは削除されません）",
                "ライブラリからの除外確認",
                DialogIcon.Question,
                DialogButtons.YesNo,
                isDestructive: true);

            if (confirmed)
            {
                var album = Albums.FirstOrDefault(a => a.Tracks.Contains(track));
                if (album != null)
                {
                    album.Tracks.Remove(track);
                    if (album.Tracks.Count == 0)
                    {
                        Albums.Remove(album);
                    }
                }

                Tracks.Remove(track);
                RemoveFavoriteEntries([track]);
                _libraryService.SyncLibraryTracks(Tracks.ToList());

                TrackRemoved?.Invoke(track);
            }
        }
    }

    private void ShowTrackProperties(object? parameter)
    {
        if (parameter is not Track track)
        {
            return;
        }

        if (TrackPropertiesDialogPresenter != null)
        {
            TrackPropertiesDialogPresenter(track, _toastService);
            return;
        }

        var dialog = CreateConfiguredTrackPropertiesDialog(track, _toastService, DialogService.ResolveOwnerWindow());
        _ = dialog.ShowDialog();
    }

    /// <summary>
    /// 対象楽曲・トースト通知サービス・オーナーウィンドウに基づき構成済みの <see cref="TrackPropertiesDialog"/> を生成します
    /// </summary>
    /// <param name="track">表示対象の楽曲</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="owner">オーナーウィンドウ（未取得時は <see langword="null"/>）</param>
    /// <returns>構成済みの <see cref="TrackPropertiesDialog"/></returns>
    internal static TrackPropertiesDialog CreateConfiguredTrackPropertiesDialog(
        Track track,
        IToastService? toastService,
        Window? owner)
    {
        var dialog = new TrackPropertiesDialog(track, toastService);

        if (owner != null && !ReferenceEquals(owner, dialog))
        {
            try
            {
                dialog.Owner = owner;
                dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                dialog.ShowInTaskbar = false;
                return dialog;
            }
            catch (InvalidOperationException)
            {
                // 未表示または終了処理中のオーナーウィンドウ指定時は CenterScreen へ安全フォールバックする
            }
        }

        dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dialog.ShowInTaskbar = true;
        return dialog;
    }

    private static void OpenFileLocation(object? parameter)
    {
        if (parameter is Track track && File.Exists(track.FilePath))
        {
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{track.FilePath}\"");
        }
    }

    /// <summary>
    /// 指定されたフォルダから楽曲をスキャンしてライブラリを更新します（非同期API互換）
    /// </summary>
    /// <param name="folderPath">スキャン対象フォルダーパス</param>
    /// <returns>非同期タスク</returns>
    public async Task ScanFolderAsync(string folderPath)
    {
        await LoadLibraryAsync(folderPath);
    }

    /// <summary>
    /// キーワードでトラックを検索します
    /// </summary>
    /// <param name="keyword">検索キーワード</param>
    /// <returns>非同期タスク</returns>
    public async Task SearchAsync(string keyword)
    {
        var results = await _libraryService.SearchTracksAsync(keyword);
        RunOnUiThread(() =>
        {
            _tracks.ReplaceAll(results);
        });
    }

    /// <summary>
    /// トラックのお気に入り状態を非同期で切り替えます（非同期API互換）
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <returns>非同期タスク</returns>
    public async Task ToggleFavoriteAsync(Track track)
    {
        ToggleFavorite(track);
        await Task.CompletedTask;
    }

    /// <summary>
    /// スキャン進捗値を CAS スロットリング（既定 40ms）＋最新値コアレッシングで UI スレッドへ非同期通知します。
    /// </summary>
    /// <param name="progressValue">進捗値（0.0〜1.0）</param>
    /// <param name="force">スロットリング間隔を無視して必ず通知するかどうか（完了時など）</param>
    /// <param name="token">キャンセレーショントークン</param>
    internal void ReportScanProgress(double progressValue, bool force, CancellationToken token)
    {
        if (token.IsCancellationRequested)
        {
            return;
        }

        Volatile.Write(ref _latestScanProgress, progressValue);

        if (!force)
        {
            long nowTick = Environment.TickCount64;
            long prevTick = Volatile.Read(ref _lastProgressReportTick);
            if (prevTick != 0 && nowTick - prevTick < ScanProgressThrottleIntervalMs)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _lastProgressReportTick, nowTick, prevTick) != prevTick)
            {
                return;
            }
        }

        if (Interlocked.Exchange(ref _isProgressDispatchPending, 1) != 0)
        {
            return;
        }

        Dispatcher? dispatcher = GetActiveUiDispatcher();
        if (dispatcher == null)
        {
            Interlocked.Exchange(ref _isProgressDispatchPending, 0);
            if (!token.IsCancellationRequested)
            {
                ScanProgress = Volatile.Read(ref _latestScanProgress);
            }
            return;
        }

        try
        {
            _ = dispatcher.InvokeAsync(() =>
            {
                Interlocked.Exchange(ref _isProgressDispatchPending, 0);
                if (!token.IsCancellationRequested)
                {
                    ScanProgress = Volatile.Read(ref _latestScanProgress);
                }
            }, DispatcherPriority.Background, CancellationToken.None);
        }
        catch (TaskCanceledException)
        {
            Interlocked.Exchange(ref _isProgressDispatchPending, 0);
        }
    }

    private static Dispatcher? GetActiveUiDispatcher()
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null
            || dispatcher.HasShutdownStarted
            || dispatcher.HasShutdownFinished
            || !dispatcher.Thread.IsAlive
            || dispatcher.Thread.IsThreadPoolThread
            || dispatcher.Thread.GetApartmentState() != ApartmentState.STA)
        {
            return null;
        }

        return dispatcher;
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
            try
            {
                dispatcher.Invoke(action);
            }
            catch (TaskCanceledException)
            {
                action();
            }
        }
    }

    private volatile bool _disposed;

    /// <summary>
    /// アンマネージ リソースの解放および破棄を行います。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _albums.CollectionChanged -= OnAlbumsCollectionChanged;
        CancelPendingAlbumSearchDebounce();
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
    }
}

/// <summary>
/// ライブラリスキャンおよび差分同期の実行結果を表すレコード
/// </summary>
/// <param name="AddedCount">新規追加された楽曲数</param>
/// <param name="RemovedCount">削除された楽曲数</param>
/// <param name="UpdatedCount">メタデータ再解析により更新された楽曲数</param>
/// <param name="TotalTrackCount">同期完了後の総楽曲数</param>
/// <param name="TotalAlbumCount">同期完了後の総アルバム数</param>
public sealed record LibrarySyncResult(
    int AddedCount,
    int RemovedCount,
    int UpdatedCount,
    int TotalTrackCount,
    int TotalAlbumCount);
