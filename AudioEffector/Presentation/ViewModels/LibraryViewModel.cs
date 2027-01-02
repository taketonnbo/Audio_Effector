using System;
using System.Collections.Concurrent;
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
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Collections;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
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
    private readonly AudioApplicationService _audioApplicationService;
    private readonly ISettingsService _settingsService;
    private readonly IUiSettingsService _uiSettingsService;
    private readonly IFileSystemService _fileSystemService;
    private readonly IDialogService _dialogService;
    private readonly IToastService? _toastService;
    private readonly IUndoRedoService? _undoRedoService;
    private readonly Func<string, Track>? _trackMetadataLoaderOverride;
    private readonly Func<string, IEnumerable<string>>? _fileEnumeratorOverride;
    private readonly object _favoritesLock = new();
    private readonly object _favoritesInitLock = new();
    private readonly object _headlessChunkSyncLock = new();
    private readonly List<FavoriteTrackEntry> _favoriteEntries = new();
    private readonly Dictionary<TrackId, Track> _offlineFavoriteTracksCache = new();
    private readonly List<Track> _stagedChunkTracks = new();
    private readonly HashSet<string> _stagedChunkPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _trackLastWriteTimes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _trackFileSizes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<TrackId, TrackItemViewModel> _trackItemsById = new();
    private readonly Dictionary<AlbumId, AlbumItemViewModel> _albumItemsById = new();
    private readonly BulkObservableCollection<Track> _tracks = new();
    private readonly BulkObservableCollection<Album> _albums = new();
    private readonly BulkObservableCollection<AlbumItemViewModel> _albumItems = new();
    private readonly BulkObservableCollection<AlbumItemViewModel> _filteredAlbums = new();

    private bool _favoritesLoaded;
    private bool _offlineFavoriteTracksCacheLoaded;
    private Task? _favoritesLoadTask;
    private long _lastProgressReportTick;
    private double _latestScanProgress;
    private int _isProgressDispatchPending;
    private long _scanGeneration;

    /// <summary>
    /// テスト用設定：スキャン進捗通知のスロットリング間隔（ミリ秒）を取得または設定します
    /// </summary>
    internal long ScanProgressThrottleIntervalMs { get; set; } = ScanProgressThrottleMs;

    /// <summary>
    /// テスト用設定：スキャン時のチャンク段階通知件数を取得または設定します
    /// </summary>
    internal int ScanChunkSize { get; set; } = LibraryApplicationService.DefaultScanChunkSize;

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
    /// 全アルバムの表示用 ViewModel コレクション
    /// </summary>
    public ObservableCollection<AlbumItemViewModel> AlbumItems => _albumItems;

    /// <summary>
    /// アルバム検索フィルタ適用後の表示用アルバムコレクション
    /// </summary>
    public ObservableCollection<AlbumItemViewModel> FilteredAlbums => _filteredAlbums;

    /// <summary>
    /// 指定された楽曲ドメインエンティティに対応する共有 <see cref="TrackItemViewModel"/> を取得または生成します
    /// </summary>
    /// <param name="track">対象の楽曲エンティティ</param>
    /// <returns>共有 <see cref="TrackItemViewModel"/></returns>
    public TrackItemViewModel GetOrCreateTrackItem(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (_trackItemsById.TryGetValue(track.Id, out var existing))
        {
            if (ReferenceEquals(existing.Model, track))
            {
                return existing;
            }

            var replacement = new TrackItemViewModel(track)
            {
                IsPlaying = existing.IsPlaying,
                IsOnDevice = existing.IsOnDevice,
                IsSelected = existing.IsSelected,
            };
            _trackItemsById[track.Id] = replacement;
            return replacement;
        }

        var created = new TrackItemViewModel(track);
        _trackItemsById[track.Id] = created;
        return created;
    }

    /// <summary>
    /// 指定されたトラック ID に対応する共有 <see cref="TrackItemViewModel"/> を取得します（未登録時は null）
    /// </summary>
    /// <param name="trackId">トラック ID</param>
    /// <returns>登録済みの <see cref="TrackItemViewModel"/>、未登録時は null</returns>
    public TrackItemViewModel? TryGetTrackItem(TrackId trackId) =>
        _trackItemsById.TryGetValue(trackId, out var item) ? item : null;

    /// <summary>
    /// 指定されたアルバムドメインエンティティに対応する共有 <see cref="AlbumItemViewModel"/> を取得または生成します
    /// </summary>
    /// <param name="album">対象のアルバムエンティティ</param>
    /// <returns>共有 <see cref="AlbumItemViewModel"/></returns>
    public AlbumItemViewModel GetOrCreateAlbumItem(Album album)
    {
        ArgumentNullException.ThrowIfNull(album);
        if (_albumItemsById.TryGetValue(album.Id, out var existing))
        {
            if (ReferenceEquals(existing.Model, album))
            {
                if (existing.Tracks.Count != album.Tracks.Count)
                {
                    existing.SyncFromModel(GetOrCreateTrackItem);
                }

                return existing;
            }

            existing.DetachTrackSubscriptions();
            var replacement = new AlbumItemViewModel(album, GetOrCreateTrackItem)
            {
                IsOnDevice = existing.IsOnDevice,
                IsSelected = existing.IsSelected,
                IsTracksExpanded = existing.IsTracksExpanded,
                IsTrayFlippedUp = existing.IsTrayFlippedUp,
            };
            _albumItemsById[album.Id] = replacement;
            return replacement;
        }

        var created = new AlbumItemViewModel(album, GetOrCreateTrackItem);
        _albumItemsById[album.Id] = created;
        return created;
    }

    /// <summary>
    /// 指定されたアルバム ID に対応する共有 <see cref="AlbumItemViewModel"/> を取得します（未登録時は null）
    /// </summary>
    /// <param name="albumId">アルバム ID</param>
    /// <returns>登録済みの <see cref="AlbumItemViewModel"/>、未登録時は null</returns>
    public AlbumItemViewModel? TryGetAlbumItem(AlbumId albumId) =>
        _albumItemsById.TryGetValue(albumId, out var item) ? item : null;

    /// <summary>
    /// 指定されたトラック ID の再生中状態（UI 状態）を更新します
    /// </summary>
    /// <param name="trackId">対象のトラック ID</param>
    /// <param name="isPlaying">再生中であれば true</param>
    public void SetTrackPlaying(TrackId trackId, bool isPlaying)
    {
        if (_trackItemsById.TryGetValue(trackId, out var item))
        {
            item.SetPlaying(isPlaying);
        }
    }

    /// <summary>
    /// 指定された楽曲の再生中状態（UI 状態）を更新します
    /// </summary>
    /// <param name="track">対象の楽曲（null の場合は何もしない）</param>
    /// <param name="isPlaying">再生中であれば true</param>
    public void SetTrackPlaying(Track? track, bool isPlaying)
    {
        if (track is null)
        {
            return;
        }

        GetOrCreateTrackItem(track).SetPlaying(isPlaying);
    }

    /// <summary>
    /// 指定されたトラック ID のお気に入り状態変更を共有 <see cref="TrackItemViewModel"/> へ通知します
    /// </summary>
    /// <param name="trackId">対象のトラック ID</param>
    public void NotifyTrackFavoriteChanged(TrackId trackId)
    {
        if (_trackItemsById.TryGetValue(trackId, out var item))
        {
            item.NotifyFavoriteChanged();
        }
    }

    /// <summary>
    /// 指定されたトラック ID のメタデータ変更を共有 <see cref="TrackItemViewModel"/> へ通知します
    /// </summary>
    /// <param name="trackId">対象のトラック ID</param>
    public void NotifyTrackMetadataChanged(TrackId trackId)
    {
        if (_trackItemsById.TryGetValue(trackId, out var item))
        {
            item.SyncFromModel();
        }
    }

    /// <summary>
    /// コマンドパラメータ等から <see cref="Track"/> エンティティを取り出します
    /// </summary>
    /// <param name="parameter"><see cref="Track"/>、<see cref="TrackItemViewModel"/>、または <see cref="AllSongsTrackItem"/></param>
    /// <returns>解決された <see cref="Track"/>、解決できない場合は null</returns>
    public static Track? UnwrapTrack(object? parameter) => parameter switch
    {
        Track track => track,
        TrackItemViewModel item => item.Model,
        AllSongsTrackItem row => row.Model,
        _ => null,
    };

    /// <summary>
    /// コマンドパラメータ等から <see cref="Album"/> エンティティを取り出します
    /// </summary>
    /// <param name="parameter"><see cref="Album"/> または <see cref="AlbumItemViewModel"/></param>
    /// <returns>解決された <see cref="Album"/>、解決できない場合は null</returns>
    public static Album? UnwrapAlbum(object? parameter) => parameter switch
    {
        Album album => album,
        AlbumItemViewModel item => item.Model,
        _ => null,
    };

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
    /// 表示対象のアルバムが 0 件かどうか（ライブラリ自体が空、または検索一致 0 件）
    /// </summary>
    public bool IsAlbumListEmpty => _filteredAlbums.Count == 0;

    /// <summary>
    /// ライブラリ内のアルバム自体が 0 件かどうか
    /// </summary>
    public bool HasNoAlbums => _albums.Count == 0;

    /// <summary>
    /// アルバム一覧が空のときに表示する見出しテキスト
    /// </summary>
    public string AlbumEmptyTitle => HasNoAlbums
        ? "表示するアルバムがありません"
        : "一致するアルバムが見つかりません";

    /// <summary>
    /// アルバム一覧が空のときに表示する補足案内テキスト
    /// </summary>
    public string AlbumEmptySubtitle => HasNoAlbums
        ? "フォルダをスキャンして楽曲を追加してください"
        : "検索キーワードを変更またはクリアしてください";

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
        UiSettings? uiSettings = _uiSettingsService.LoadSettings();
        ApplyAlbumArtSize(uiSettings?.AlbumArtSize ?? AlbumArtGridSize.Medium);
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

    /// <summary>フォルダスキャン画面を開いてスキャンを開始する要求コマンド</summary>
    public ICommand OpenFolderScanCommand { get; }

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

    /// <summary>フォルダスキャン導線要求イベント</summary>
    public event Action? FolderScanRequested;

    /// <summary>
    /// LibraryViewModelを初期化します
    /// </summary>
    /// <param name="libraryService">ライブラリアプリケーションサービス</param>
    /// <param name="audioService">再生制御サービス</param>
    /// <param name="settingsService">設定サービス</param>
    /// <param name="playlistViewModel">プレイリスト専用ViewModel</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス（任意）</param>
    /// <param name="uiSettingsService">UI 設定サービス（任意）</param>
    /// <param name="audioApplicationService">再生・キュー操作アプリケーションサービス（任意）</param>
    /// <param name="undoRedoService">共通 Undo / Redo 履歴サービス（任意）</param>
    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public LibraryViewModel(
        LibraryApplicationService libraryService,
        IAudioService audioService,
        ISettingsService settingsService,
        PlaylistViewModel? playlistViewModel = null,
        IDialogService? dialogService = null,
        IToastService? toastService = null,
        IFileSystemService? fileSystemService = null,
        IUiSettingsService? uiSettingsService = null,
        AudioApplicationService? audioApplicationService = null,
        IUndoRedoService? undoRedoService = null)
        : this(libraryService, audioService, settingsService, playlistViewModel, trackMetadataLoader: null, fileEnumerator: null, dialogService: dialogService, toastService: toastService, fileSystemService: fileSystemService, uiSettingsService: uiSettingsService, audioApplicationService: audioApplicationService, undoRedoService: undoRedoService)
    {
    }

    /// <summary>
    /// カスタムメタデータローダーやファイル列挙デリゲートを指定してLibraryViewModelを初期化します（主に単体テスト用）
    /// </summary>
    /// <param name="libraryService">ライブラリアプリケーションサービス</param>
    /// <param name="audioService">再生制御サービス</param>
    /// <param name="settingsService">設定サービス</param>
    /// <param name="playlistViewModel">プレイリスト専用ViewModel</param>
    /// <param name="trackMetadataLoader">ファイルパスからTrackを生成するメタデータローダー（省略時は <see cref="LibraryApplicationService"/> 既定のメタデータ抽出器を使用）</param>
    /// <param name="fileEnumerator">フォルダー配下のファイルパスを列挙するデリゲート（省略時は <see cref="IFileSystemService"/> を使用）</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス（任意）</param>
    /// <param name="uiSettingsService">UI 設定サービス（任意）</param>
    /// <param name="audioApplicationService">再生・キュー操作アプリケーションサービス（任意）</param>
    /// <param name="undoRedoService">共通 Undo / Redo 履歴サービス（任意）</param>
    public LibraryViewModel(
        LibraryApplicationService libraryService,
        IAudioService audioService,
        ISettingsService settingsService,
        PlaylistViewModel? playlistViewModel,
        Func<string, Track>? trackMetadataLoader,
        Func<string, IEnumerable<string>>? fileEnumerator = null,
        IDialogService? dialogService = null,
        IToastService? toastService = null,
        IFileSystemService? fileSystemService = null,
        IUiSettingsService? uiSettingsService = null,
        AudioApplicationService? audioApplicationService = null,
        IUndoRedoService? undoRedoService = null)
    {
        _libraryService = libraryService ?? throw new ArgumentNullException(nameof(libraryService));
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _audioApplicationService = audioApplicationService ?? AudioApplicationServiceFactory.CreateForAudioService(_audioService);
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _uiSettingsService = uiSettingsService
            ?? App.ServiceProvider?.GetService<IUiSettingsService>()
            ?? new InMemoryUiSettingsService();
        _fileSystemService = fileSystemService ?? App.ServiceProvider?.GetService<IFileSystemService>() ?? DefaultFileSystemService.Instance;
        _dialogService = dialogService ?? new DialogService();
        _toastService = toastService ?? App.ServiceProvider?.GetService<IToastService>();
        _undoRedoService = undoRedoService ?? App.ServiceProvider?.GetService<IUndoRedoService>();
        _trackMetadataLoaderOverride = trackMetadataLoader;
        _fileEnumeratorOverride = fileEnumerator;
        Playlist = playlistViewModel;
        AppSettings? initialSettings = SettingsSyncRunner.LoadSettings(_settingsService);
        UiSettings? initialUiSettings = _uiSettingsService.LoadSettings();
        _currentLibraryPath = initialSettings?.Library.LastLibraryPath?.Value;
        _albumArtSize = initialUiSettings != null && Enum.IsDefined(initialUiSettings.AlbumArtSize)
            ? initialUiSettings.AlbumArtSize
            : AlbumArtGridSize.Medium;
        _selectedSortOptionItem = SortOptions[0];

        ScanFolderCommand = new RelayCommand(folder =>
        {
            if (folder is string folderPath && !string.IsNullOrWhiteSpace(folderPath))
            {
                LoadLibrary(folderPath);
            }
        });
        OpenFolderScanCommand = new RelayCommand(_ => FolderScanRequested?.Invoke());

        ToggleViewCommand = new RelayCommand(_ => IsGridView = !IsGridView);
        ToggleSortDirectionCommand = new RelayCommand(_ => IsAscending = !IsAscending);
        ClearAlbumSearchCommand = new RelayCommand(_ => ClearAlbumSearch());
        _albums.CollectionChanged += OnAlbumsCollectionChanged;

        PlayAlbumCommand = new RelayCommand(PlayAlbum);
        ToggleAlbumTracksCommand = new RelayCommand(param =>
        {
            var album = UnwrapAlbum(param);
            if (album != null)
            {
                ToggleAlbumTracks(album);
            }
        });
        PlayNextAlbumCommand = new RelayCommand(PlayNextAlbum);
        EnqueueAlbumCommand = new RelayCommand(EnqueueAlbum);
        DeleteAlbumCommand = new RelayCommand(DeleteAlbum);

        PlayTrackCommand = new RelayCommand(PlayTrack, CanPlayOrEnqueueTrack);
        PlayNextCommand = new RelayCommand(PlayNextTrack, CanPlayOrEnqueueTrack);
        EnqueueTrackCommand = new RelayCommand(EnqueueTrack, CanPlayOrEnqueueTrack);
        ToggleFavoriteCommand = new RelayCommand(ToggleFavorite);
        DeleteTrackCommand = new RelayCommand(DeleteTrack);

        ShowTrackPropertiesCommand = new RelayCommand(ShowTrackProperties, CanShowTrackProperties);
        OpenFileLocationCommand = new RelayCommand(OpenFileLocation, CanOpenFileLocation);
        ShowAlbumInfoCommand = new RelayCommand(param =>
        {
            var album = UnwrapAlbum(param);
            if (album != null)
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
            : SettingsSyncRunner.LoadSettings(_settingsService)?.Library.LastLibraryPath?.Value;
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
        AppSettings? settings = null;
        if (string.IsNullOrWhiteSpace(rootFolder))
        {
            settings = await _settingsService.LoadSettingsAsync(cancellationToken);
            string? savedLibraryPath = settings?.Library.LastLibraryPath?.Value;
            rootFolder = !string.IsNullOrWhiteSpace(savedLibraryPath)
                ? savedLibraryPath
                : CurrentLibraryPath;
        }

        if (string.IsNullOrWhiteSpace(rootFolder) || !_fileSystemService.DirectoryExists(rootFolder))
        {
            return new LibrarySyncResult(0, 0, 0, Tracks.Count, Albums.Count);
        }

        var previousCts = _loadCts;
        previousCts?.Cancel();
        previousCts?.Dispose();

        var currentCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loadCts = currentCts;
        var token = currentCts.Token;
        long scanGeneration = Interlocked.Increment(ref _scanGeneration);

        CurrentLibraryPath = rootFolder;
        Volatile.Write(ref _latestScanProgress, 0.0);
        Interlocked.Exchange(ref _lastProgressReportTick, 0);
        Interlocked.Exchange(ref _isProgressDispatchPending, 0);
        ScanProgress = 0.0;
        IsLoading = true;

        settings ??= await _settingsService.LoadSettingsAsync(token);
        bool detectModified = settings?.Library.DetectMetadataChangesOnRescan ?? false;

        Dictionary<string, Track> existingTracksByPath = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, DateTime> previousWriteTimes = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, long> previousFileSizes = new(StringComparer.OrdinalIgnoreCase);
        List<Track> currentTracksSnapshot = new();
        Dictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId> existingAlbumIdsSnapshot = new();
        RunOnUiThread(() =>
        {
            if (_stagedChunkTracks.Count > 0)
            {
                RemoveStagedChunksFromTracksOnUiThread();
                SyncAlbumsFromTracks();
            }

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
        var chunkDispatchState = new ScanChunkDispatchState(scanGeneration, existingTracksByPath, token);

        try
        {
            await Task.Run(async () =>
            {
                if (!IsCurrentScanGeneration(scanGeneration, token)) return;

                // Phase 1 のお気に入り照合実行前までに非同期ロードを確実に合流させる
                await InitializeFavoritesAsync(token).ConfigureAwait(false);
                if (!IsCurrentScanGeneration(scanGeneration, token)) return;

                var syncRequest = new LibraryFolderSyncRequest
                {
                    FolderPath = rootFolder,
                    CurrentTracks = currentTracksSnapshot,
                    PreviousWriteTimesUtc = previousWriteTimes,
                    PreviousFileSizes = previousFileSizes,
                    ExistingAlbumIdsByKey = existingAlbumIdsSnapshot,
                    DetectMetadataChanges = detectModified,
                    AutoPersist = true,
                    ReconcileFavorites = false,
                    MaxDegreeOfParallelism = MaxMetadataParseParallelism,
                    ScanChunkSize = ScanChunkSize,
                    FileEnumeratorOverride = _fileEnumeratorOverride,
                    MetadataExtractorOverride = _trackMetadataLoaderOverride != null
                        ? file => _trackMetadataLoaderOverride(file)
                        : null
                };

                var progressReporter = new DirectProgress<double>(
                    progressValue => ReportScanProgress(progressValue, force: progressValue >= 1.0, token));
                var chunkReporter = new DirectProgress<IReadOnlyList<Track>>(
                    chunk => EnqueueScanChunk(chunk, chunkDispatchState));

                var plan = await _libraryService.LoadAndSyncFolderAsync(
                    syncRequest,
                    onPhase1Restored: phase1 =>
                    {
                        RunOnUiThread(() =>
                        {
                            if (!IsCurrentScanGeneration(scanGeneration, token)) return;

                            var tracksToAdd = new List<Track>(phase1.Tracks.Count);
                            foreach (var cachedTrack in phase1.Tracks)
                            {
                                if (existingTracksByPath.TryAdd(cachedTrack.FilePath.Value, cachedTrack))
                                {
                                    tracksToAdd.Add(cachedTrack);
                                    if (phase1.FileLastWriteTimesUtc.TryGetValue(cachedTrack.FilePath.Value, out DateTime utc))
                                    {
                                        _trackLastWriteTimes[cachedTrack.FilePath.Value] = utc;
                                    }

                                    if (phase1.FileSizes.TryGetValue(cachedTrack.FilePath.Value, out long fileSize))
                                    {
                                        _trackFileSizes[cachedTrack.FilePath.Value] = fileSize;
                                    }
                                }
                            }

                            if (tracksToAdd.Count > 0)
                            {
                                _tracks.AddRange(tracksToAdd);
                            }

                            SyncAlbumsFromTracks(phase1.PersistedAlbumIdsByKey, phase1.ResolvedAlbumIdentities);
                            ApplyFavoritesToTracks(Tracks.ToList());
                            if (ReferenceEquals(_loadCts, currentCts))
                            {
                                IsLoading = false;
                            }
                        });
                        return Task.CompletedTask;
                    },
                    progress: progressReporter,
                    cancellationToken: token,
                    chunkProgress: chunkReporter).ConfigureAwait(false);

                if (!IsCurrentScanGeneration(scanGeneration, token) || plan.EnumerationFailed)
                {
                    return;
                }

                if (plan.RestoredFromCache && !plan.HasDiff)
                {
                    RunOnUiThread(() =>
                    {
                        if (!IsCurrentScanGeneration(scanGeneration, token)) return;

                        chunkDispatchState.ClearPending();
                        ScanProgress = 1.0;
                        syncResult = new LibrarySyncResult(
                            AddedCount: 0,
                            RemovedCount: 0,
                            UpdatedCount: 0,
                            TotalTrackCount: Tracks.Count,
                            TotalAlbumCount: Albums.Count,
                            SkippedEmptyFileCount: plan.SkippedEmptyFileCount);
                        LastSyncResult = syncResult;
                        InvalidateOfflineFavoriteTracksCache();
                        LibrarySynced?.Invoke(syncResult);
                        if (syncResult.SkippedEmptyFileCount > 0)
                        {
                            NotifyLibrarySyncResult(syncResult);
                        }
                    });
                    return;
                }

                RunOnUiThread(() =>
                {
                    if (!IsCurrentScanGeneration(scanGeneration, token)) return;

                    chunkDispatchState.ClearPending();

                    // 1. 仮チャンクの正規化および削除・新規追加トラックの反映を単一通知へ統合（DeferNotifications）
                    bool hadStagedChunks = _stagedChunkTracks.Count > 0;
                    if (hadStagedChunks || plan.RemovedTracks.Count > 0 || plan.AddedTracks.Count > 0)
                    {
                        Track? stagedSelectedTrack = null;
                        if (hadStagedChunks && SelectedTrack != null && _stagedChunkTracks.Contains(SelectedTrack))
                        {
                            stagedSelectedTrack = SelectedTrack;
                        }

                        using (_tracks.DeferNotifications())
                        {
                            if (hadStagedChunks)
                            {
                                var stagedSet = new HashSet<Track>(_stagedChunkTracks);
                                var removedSet = plan.RemovedTracks.Count > 0
                                    ? new HashSet<Track>(plan.RemovedTracks)
                                    : null;
                                var reconciledTracks = new List<Track>(Math.Max(0, _tracks.Count - stagedSet.Count + plan.AddedTracks.Count));
                                foreach (var existing in _tracks)
                                {
                                    if (stagedSet.Contains(existing))
                                    {
                                        continue;
                                    }

                                    if (removedSet != null && removedSet.Contains(existing))
                                    {
                                        continue;
                                    }

                                    reconciledTracks.Add(existing);
                                }

                                if (plan.AddedTracks.Count > 0)
                                {
                                    reconciledTracks.AddRange(plan.AddedTracks);
                                }

                                _tracks.ReplaceAll(reconciledTracks);
                                _stagedChunkTracks.Clear();
                                _stagedChunkPaths.Clear();
                            }
                            else
                            {
                                foreach (var removed in plan.RemovedTracks)
                                {
                                    _tracks.Remove(removed);
                                }

                                if (plan.AddedTracks.Count > 0)
                                {
                                    _tracks.AddRange(plan.AddedTracks);
                                }
                            }
                        }

                        if (stagedSelectedTrack != null)
                        {
                            SelectedTrack = plan.AddedTracks.FirstOrDefault(t =>
                                string.Equals(t.FilePath.Value, stagedSelectedTrack.FilePath.Value, StringComparison.OrdinalIgnoreCase));
                        }
                        else if (SelectedTrack != null && plan.RemovedTracks.Contains(SelectedTrack))
                        {
                            SelectedTrack = null;
                        }

                        foreach (var removed in plan.RemovedTracks)
                        {
                            TrackRemoved?.Invoke(removed);
                        }
                    }

                    // 2. 更新された既存トラックのメタデータをインプレース反映（インスタンス参照を維持）
                    int updatedCount = 0;
                    foreach (var kvp in plan.ModifiedTracksByPath)
                    {
                        if (existingTracksByPath.TryGetValue(kvp.Key, out var existingTrack))
                        {
                            CopyTrackMetadata(kvp.Value, existingTrack);
                            updatedCount++;
                        }
                    }

                    // 2b. 旧キャッシュ形式からの移行レコードへファイルメタデータを補完
                    foreach (string backfillPath in plan.MetadataBackfillPaths)
                    {
                        if (existingTracksByPath.TryGetValue(backfillPath, out var existingTrack))
                        {
                            if (plan.CurrentWriteTimesUtc.TryGetValue(backfillPath, out DateTime writeUtc) && writeUtc != DateTime.MinValue)
                            {
                                _trackLastWriteTimes[backfillPath] = writeUtc;
                            }

                            if (plan.CurrentFileSizes.TryGetValue(backfillPath, out long? fileSize) && fileSize.HasValue)
                            {
                                existingTrack.UpdateFileSize(fileSize.Value);
                                _trackFileSizes[backfillPath] = fileSize.Value;
                            }
                        }
                    }

                    // 3. ファイル更新日時・サイズキャッシュを同期
                    foreach (var removed in plan.RemovedTracks)
                    {
                        _trackLastWriteTimes.Remove(removed.FilePath);
                        _trackFileSizes.Remove(removed.FilePath);
                    }

                    foreach (var added in plan.AddedTracks)
                    {
                        string addedPath = added.FilePath.Value;
                        if (plan.CurrentWriteTimesUtc.TryGetValue(addedPath, out DateTime writeUtc) && writeUtc != DateTime.MinValue)
                        {
                            _trackLastWriteTimes[addedPath] = writeUtc;
                        }

                        if (plan.CurrentFileSizes.TryGetValue(addedPath, out long? fileSize) && fileSize.HasValue)
                        {
                            _trackFileSizes[addedPath] = fileSize.Value;
                        }
                    }

                    foreach (string modPath in plan.ModifiedTracksByPath.Keys)
                    {
                        if (plan.CurrentWriteTimesUtc.TryGetValue(modPath, out DateTime writeUtc) && writeUtc != DateTime.MinValue)
                        {
                            _trackLastWriteTimes[modPath] = writeUtc;
                        }

                        if (plan.CurrentFileSizes.TryGetValue(modPath, out long? fileSize) && fileSize.HasValue)
                        {
                            _trackFileSizes[modPath] = fileSize.Value;
                        }
                    }

                    // 4. アルバムコレクションを事前ソート済みの一括反映で差分同期
                    bool hasTrackDiff = hadStagedChunks || plan.RemovedTracks.Count > 0 || plan.AddedTracks.Count > 0 || updatedCount > 0 || (Tracks.Count > 0 && Albums.Count == 0);
                    if (hasTrackDiff)
                    {
                        SyncAlbumsFromTracks(plan.PersistedAlbumIdsByKey, plan.Phase2PreResolvedIdentities);
                    }
                    else if (plan.MetadataBackfillPaths.Count > 0 && string.Equals(SelectedSortOption, "DataSize", StringComparison.Ordinal))
                    {
                        SortLibrary();
                    }

                    // 5. お気に入り状態の再照合（TrackId による O(N) 高速突き合わせ）
                    if (!plan.RestoredFromCache || hasTrackDiff)
                    {
                        ApplyFavoritesToTracks(Tracks.ToList());
                    }

                    ScanProgress = 1.0;
                    syncResult = new LibrarySyncResult(
                        AddedCount: plan.AddedTracks.Count,
                        RemovedCount: plan.RemovedTracks.Count,
                        UpdatedCount: updatedCount,
                        TotalTrackCount: Tracks.Count,
                        TotalAlbumCount: Albums.Count,
                        SkippedEmptyFileCount: plan.SkippedEmptyFileCount);
                    LastSyncResult = syncResult;
                    InvalidateOfflineFavoriteTracksCache();
                    LibrarySynced?.Invoke(syncResult);
                    NotifyLibrarySyncResult(syncResult);
                });
            }, token);
        }
        catch (OperationCanceledException)
        {
            // キャンセル時は正常終了
        }
        finally
        {
            chunkDispatchState.ClearPending();
            if (ReferenceEquals(_loadCts, currentCts))
            {
                if (Volatile.Read(ref _scanGeneration) == scanGeneration)
                {
                    bool resetProgress = token.IsCancellationRequested;
                    RunOnUiThread(() =>
                    {
                        if (_stagedChunkTracks.Count > 0)
                        {
                            RemoveStagedChunksFromTracksOnUiThread();
                            SyncAlbumsFromTracks();
                        }

                        if (resetProgress)
                        {
                            ScanProgress = 0.0;
                        }
                    });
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

    private bool IsCurrentScanGeneration(long generation, CancellationToken token) =>
        !_disposed
        && !token.IsCancellationRequested
        && Volatile.Read(ref _scanGeneration) == generation;

    private void EnqueueScanChunk(IReadOnlyList<Track> chunk, ScanChunkDispatchState state)
    {
        if (chunk == null || chunk.Count == 0 || !IsCurrentScanGeneration(state.Generation, state.Token))
        {
            return;
        }

        state.PendingChunks.Enqueue(chunk);

        if (Interlocked.Exchange(ref state.IsFlushPending, 1) != 0)
        {
            return;
        }

        Dispatcher? dispatcher = GetActiveUiDispatcher();
        if (dispatcher == null)
        {
            lock (_headlessChunkSyncLock)
            {
                Interlocked.Exchange(ref state.IsFlushPending, 0);
                FlushPendingScanChunksOnUiThread(state);
            }
            return;
        }

        try
        {
            _ = dispatcher.InvokeAsync(() =>
            {
                Interlocked.Exchange(ref state.IsFlushPending, 0);
                FlushPendingScanChunksOnUiThread(state);
            }, DispatcherPriority.Background, CancellationToken.None);
        }
        catch (TaskCanceledException)
        {
            Interlocked.Exchange(ref state.IsFlushPending, 0);
        }
    }

    private void FlushPendingScanChunksOnUiThread(ScanChunkDispatchState state)
    {
        if (!IsCurrentScanGeneration(state.Generation, state.Token))
        {
            state.ClearPending();
            return;
        }

        var tracksToAdd = new List<Track>();
        while (state.PendingChunks.TryDequeue(out var chunk))
        {
            foreach (var track in chunk)
            {
                if (track == null || !track.IsAvailable || track.FilePath.IsEmpty)
                {
                    continue;
                }

                string path = track.FilePath.Value;
                if (!state.ExistingTracksByPath.ContainsKey(path) && _stagedChunkPaths.Add(path))
                {
                    tracksToAdd.Add(track);
                    _stagedChunkTracks.Add(track);
                }
            }
        }

        if (tracksToAdd.Count == 0)
        {
            return;
        }

        _tracks.AddRange(tracksToAdd);
        SyncAlbumsFromTracks();
    }

    private void RemoveStagedChunksFromTracksOnUiThread()
    {
        if (_stagedChunkTracks.Count == 0)
        {
            return;
        }

        var stagedSet = new HashSet<Track>(_stagedChunkTracks);
        var remaining = new List<Track>(Math.Max(0, _tracks.Count - stagedSet.Count));
        foreach (var track in _tracks)
        {
            if (!stagedSet.Contains(track))
            {
                remaining.Add(track);
            }
        }

        _tracks.ReplaceAll(remaining);
        if (SelectedTrack != null && stagedSet.Contains(SelectedTrack))
        {
            SelectedTrack = null;
        }

        _stagedChunkTracks.Clear();
        _stagedChunkPaths.Clear();
    }

    private sealed class ScanChunkDispatchState(
        long generation,
        Dictionary<string, Track> existingTracksByPath,
        CancellationToken token)
    {
        public long Generation { get; } = generation;

        public CancellationToken Token { get; } = token;

        public Dictionary<string, Track> ExistingTracksByPath { get; } = existingTracksByPath;

        public ConcurrentQueue<IReadOnlyList<Track>> PendingChunks { get; } = new();

        public int IsFlushPending;

        public void ClearPending()
        {
            while (PendingChunks.TryDequeue(out _))
            {
            }
        }
    }

    private sealed class DirectProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    private static void CopyTrackMetadata(Track source, Track destination)
    {
        destination.SyncMetadataFrom(source);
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
                    track.AssignAlbum(identity.AlbumId);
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
                bool metadataChanged =
                    !string.Equals(existingAlbum.Title, albumTitle, StringComparison.Ordinal) ||
                    !string.Equals(existingAlbum.Artist, representativeArtist, StringComparison.Ordinal) ||
                    existingAlbum.Year != albumYear;
                if (metadataChanged)
                {
                    existingAlbum.UpdateMetadata(albumTitle, representativeArtist, albumYear);
                }

                bool tracksChanged = !AreTrackListsIdentical(existingAlbum.Tracks, orderedTracks);
                if (tracksChanged)
                {
                    existingAlbum.ReplaceTracks(orderedTracks);
                }

                if (_albumItemsById.TryGetValue(existingAlbum.Id, out var existingItem))
                {
                    bool itemTracksOutOfSync = !AreAlbumItemTracksInSync(existingItem, existingAlbum.Tracks);
                    if (tracksChanged || itemTracksOutOfSync)
                    {
                        existingItem.SyncFromModel(GetOrCreateTrackItem);
                    }
                    else if (metadataChanged)
                    {
                        existingItem.NotifyMetadataPropertiesChanged();
                    }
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

        PruneStaleItemRegistries();
    }

    private static bool AreAlbumItemTracksInSync(AlbumItemViewModel albumItem, IReadOnlyList<Track> modelTracks)
    {
        if (albumItem.Tracks.Count != modelTracks.Count)
        {
            return false;
        }

        for (int i = 0; i < modelTracks.Count; i++)
        {
            if (!ReferenceEquals(albumItem.Tracks[i].Model, modelTracks[i]))
            {
                return false;
            }
        }

        return true;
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

    private static bool AreTrackListsIdentical(IReadOnlyList<Track> current, List<Track> target)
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

        SyncAlbumItemsFromAlbums();
        if (e.Action is NotifyCollectionChangedAction.Remove
            or NotifyCollectionChangedAction.Reset
            or NotifyCollectionChangedAction.Replace)
        {
            PruneStaleItemRegistries();
        }
        ApplyAlbumFilter();
    }

    private void RemoveAlbumItemFromRegistry(AlbumId albumId)
    {
        if (_albumItemsById.Remove(albumId, out var removedAlbumItem))
        {
            removedAlbumItem.DetachTrackSubscriptions();
        }
    }

    private void RemoveTrackItemFromRegistryIfInactive(TrackId trackId)
    {
        if (_audioService.CurrentTrack?.Id == trackId)
        {
            return;
        }

        _trackItemsById.Remove(trackId);
    }

    private void PruneStaleItemRegistries()
    {
        if (_albumItemsById.Count > 0)
        {
            var activeAlbumIds = new HashSet<AlbumId>(_albums.Count);
            foreach (var album in _albums)
            {
                activeAlbumIds.Add(album.Id);
            }

            List<AlbumId>? staleAlbumIds = null;
            foreach (var id in _albumItemsById.Keys)
            {
                if (!activeAlbumIds.Contains(id))
                {
                    staleAlbumIds ??= new List<AlbumId>();
                    staleAlbumIds.Add(id);
                }
            }

            if (staleAlbumIds != null)
            {
                foreach (var id in staleAlbumIds)
                {
                    RemoveAlbumItemFromRegistry(id);
                }
            }
        }

        if (_trackItemsById.Count > 0)
        {
            var activeTrackIds = new HashSet<TrackId>(_tracks.Count + 1);
            foreach (var track in _tracks)
            {
                activeTrackIds.Add(track.Id);
            }

            foreach (var album in _albums)
            {
                foreach (var track in album.Tracks)
                {
                    activeTrackIds.Add(track.Id);
                }
            }

            if (_audioService.CurrentTrack is { } currentTrack)
            {
                activeTrackIds.Add(currentTrack.Id);
            }

            List<TrackId>? staleTrackIds = null;
            foreach (var id in _trackItemsById.Keys)
            {
                if (!activeTrackIds.Contains(id))
                {
                    staleTrackIds ??= new List<TrackId>();
                    staleTrackIds.Add(id);
                }
            }

            if (staleTrackIds != null)
            {
                foreach (var id in staleTrackIds)
                {
                    _trackItemsById.Remove(id);
                }
            }
        }
    }

    private void SyncAlbumItemsFromAlbums()
    {
        var items = _albums.Select(GetOrCreateAlbumItem).ToList();
        if (!AreAlbumItemListsIdentical(_albumItems, items))
        {
            _albumItems.ReplaceAll(items);
        }
    }

    private static bool AreAlbumItemListsIdentical(BulkObservableCollection<AlbumItemViewModel> current, List<AlbumItemViewModel> next)
    {
        if (current.Count != next.Count)
        {
            return false;
        }

        for (int i = 0; i < current.Count; i++)
        {
            if (!ReferenceEquals(current[i], next[i]))
            {
                return false;
            }
        }

        return true;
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

        List<AlbumItemViewModel> filtered;
        if (string.IsNullOrWhiteSpace(_albumSearchKeyword))
        {
            filtered = _albums.Select(GetOrCreateAlbumItem).ToList();
        }
        else
        {
            string[] tokens = _albumSearchKeyword.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            filtered = _albums
                .Where(album => MatchesAlbumSearch(album, tokens))
                .Select(GetOrCreateAlbumItem)
                .ToList();
        }

        if (!AreAlbumItemListsIdentical(_filteredAlbums, filtered))
        {
            _filteredAlbums.ReplaceAll(filtered);
        }

        OnPropertyChanged(nameof(IsAlbumSearchEmpty));
        OnPropertyChanged(nameof(IsAlbumListEmpty));
        OnPropertyChanged(nameof(HasNoAlbums));
        OnPropertyChanged(nameof(AlbumEmptyTitle));
        OnPropertyChanged(nameof(AlbumEmptySubtitle));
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

        SetTrackPlaying(startTrack, true);
        PlaybackRequested?.Invoke(tracks, startTrack, album.Title, album.Artist);
        int startIndex = tracks.IndexOf(startTrack);
        _ = _audioApplicationService.PlayCollectionAsync(
            tracks,
            startTrack: startTrack,
            sourceName: album.Title,
            startTrackIndex: startIndex >= 0 ? startIndex : null);
    }

    /// <summary>
    /// アルバム全体を再生します（コマンドパラメータ用）
    /// </summary>
    private void PlayAlbum(object? parameter)
    {
        var album = UnwrapAlbum(parameter);
        if (album != null)
        {
            PlayAlbum(album);
        }
    }

    /// <summary>
    /// アルバムを次に再生するようキューに追加します
    /// </summary>
    private void PlayNextAlbum(object? parameter)
    {
        var album = UnwrapAlbum(parameter);
        if (album != null && album.Tracks.Count > 0)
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
        var album = UnwrapAlbum(parameter);
        if (album != null && album.Tracks.Count > 0)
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
            var currentItem = GetOrCreateAlbumItem(album);
            currentItem.IsTracksExpanded = false;
            currentItem.IsTrayFlippedUp = false;
            ExpandedAlbum = null;
        }
        else
        {
            if (_expandedAlbum != null)
            {
                var previousItem = GetOrCreateAlbumItem(_expandedAlbum);
                previousItem.IsTracksExpanded = false;
                previousItem.IsTrayFlippedUp = false;
            }
            GetOrCreateAlbumItem(album).IsTracksExpanded = true;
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
            var expandedItem = GetOrCreateAlbumItem(_expandedAlbum);
            expandedItem.IsTracksExpanded = false;
            expandedItem.IsTrayFlippedUp = false;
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
        var album = UnwrapAlbum(parameter);
        if (album != null)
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
                RemoveAlbumItemFromRegistry(album.Id);

                using (_tracks.DeferNotifications())
                {
                    foreach (var track in tracksToRemove)
                    {
                        _tracks.Remove(track);
                        RemoveTrackItemFromRegistryIfInactive(track.Id);
                    }
                }

                RemoveFavoriteEntries(tracksToRemove);
                SyncLibraryTracksSafe(Tracks.ToList());
                AlbumRemoved?.Invoke(album);
            }
        }
    }

    private static bool CanPlayOrEnqueueTrack(object? parameter)
    {
        var track = UnwrapTrack(parameter);
        return track is { IsAvailable: true };
    }

    private bool CanShowTrackProperties(object? parameter)
    {
        return CanAccessTrackFile(UnwrapTrack(parameter));
    }

    private bool CanOpenFileLocation(object? parameter)
    {
        return CanAccessTrackFile(UnwrapTrack(parameter));
    }

    private bool CanAccessTrackFile(Track? track)
    {
        return track is { IsAvailable: true }
            && !track.FilePath.IsEmpty
            && _fileSystemService.FileExists(track.FilePath);
    }

    /// <summary>
    /// トラックを再生します
    /// </summary>
    private void PlayTrack(object? parameter)
    {
        var track = UnwrapTrack(parameter);
        if (track is not { IsAvailable: true })
        {
            return;
        }

        // 所属アルバムを探してキューをセット
        var album = Albums.FirstOrDefault(a => a.Tracks.Contains(track));
        if (album != null)
        {
            var fullTracks = album.Tracks.Where(t => t.IsAvailable).ToList();
            if (fullTracks.Count == 0)
            {
                return;
            }

            int trackIndex = fullTracks.IndexOf(track);
            // #276: 途中曲から再生開始した際に選択曲より前の楽曲を再生キューに残さない
            var queueTracks = trackIndex >= 0
                ? fullTracks.Skip(trackIndex).ToList()
                : fullTracks;

            // #299: 右側パネルにはアルバムの全収録曲を表示し、再生キューには選択曲以降のみを渡す
            PlaybackRequested?.Invoke(fullTracks, track, album.Title, album.Artist);
            _ = _audioApplicationService.PlayCollectionAsync(
                queueTracks,
                startTrack: track,
                sourceName: album.Title,
                startTrackIndex: 0);
        }
        else
        {
            PlaybackRequested?.Invoke([track], track, track.Album, track.Artist);
            _ = _audioApplicationService.PlayCollectionAsync(
                [track],
                startTrack: track,
                sourceName: track.Album,
                startTrackIndex: 0);
        }
    }

    /// <summary>
    /// トラックを次に再生するようキューに追加します
    /// </summary>
    private void PlayNextTrack(object? parameter)
    {
        var track = UnwrapTrack(parameter);
        if (track is { IsAvailable: true })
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
        var track = UnwrapTrack(parameter);
        if (track is { IsAvailable: true })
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

        var parts = new List<string>(4);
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

        string skipMessage = syncResult.SkippedEmptyFileCount > 0
            ? $"空ファイル {syncResult.SkippedEmptyFileCount} 件をスキップしました"
            : string.Empty;

        if (parts.Count > 0)
        {
            if (skipMessage.Length > 0)
            {
                parts.Add(skipMessage);
            }

            _toastService.ShowSuccess($"ライブラリスキャン完了（{string.Join(" / ", parts)}）");
        }
        else if (skipMessage.Length > 0)
        {
            _toastService.ShowInfo($"ライブラリスキャン完了（全 {syncResult.TotalTrackCount} 曲・変更なし / {skipMessage}）");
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
            var loadedFavorites = (await _libraryService
                .GetFavoritesAsync(includeTracks: false, CancellationToken.None)
                .ConfigureAwait(false)).Entries;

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

        var loadedFavorites = LoadFavoriteEntriesSafe();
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
        var track = UnwrapTrack(parameter);
        if (_disposed || track == null || track.Id.Value == Guid.Empty)
        {
            return;
        }

        EnsureFavoritesLoaded();

        bool previousFavoriteState = track.IsFavorite;
        bool newFavoriteState = !previousFavoriteState;

        // 永続化はロック外で先行実行し、失敗時はメモリ・UI 状態を変更しない
        (bool succeeded, bool changed) = SetFavoriteStateSafe(track.Id, newFavoriteState);
        if (!succeeded)
        {
            return;
        }

        ApplyFavoriteStateToMemory(track, newFavoriteState);
        NotifyTrackFavoriteChanged(track.Id);
        if (parameter is TrackItemViewModel paramItem)
        {
            paramItem.NotifyFavoriteChanged();
        }

        FavoriteToggled?.Invoke(track);

        if (changed && previousFavoriteState != newFavoriteState)
        {
            TrackId targetTrackId = track.Id;
            Track targetTrack = track;
            string displayTitle = string.IsNullOrWhiteSpace(track.Title) ? "無題の楽曲" : track.Title;
            string opDesc = newFavoriteState
                ? $"「{displayTitle}」をお気に入りに追加"
                : $"「{displayTitle}」をお気に入りから解除";
            _undoRedoService?.Record(new DelegateUndoableOperation(
                opDesc,
                ct => ApplyFavoriteStateForUndoRedoAsync(targetTrackId, targetTrack, previousFavoriteState, ct),
                ct => ApplyFavoriteStateForUndoRedoAsync(targetTrackId, targetTrack, newFavoriteState, ct)));
        }
    }

    private void ApplyFavoriteStateToMemory(Track track, bool isFavorite)
    {
        track.SetFavorite(isFavorite);

        // ライブラリ内の同一楽曲インスタンスへお気に入り状態を同期し、Tracks 残留有無を判定
        bool existsInLibraryTracks = false;
        foreach (var libraryTrack in Tracks)
        {
            if (libraryTrack.Id == track.Id)
            {
                existsInLibraryTracks = true;
                if (!ReferenceEquals(libraryTrack, track))
                {
                    libraryTrack.SetFavorite(isFavorite);
                }
            }
        }

        lock (_favoritesLock)
        {
            if (isFavorite)
            {
                if (!_favoriteEntries.Any(entry => entry.TrackId == track.Id))
                {
                    _favoriteEntries.Add(FavoriteTrackEntry.FromTrack(track));
                }

                // オフライン曲だけでなく DeleteTrack 等で Tracks から除外済み（IsAvailable が true のまま）の曲もキャッシュへ保持する
                if (!track.IsAvailable || !existsInLibraryTracks)
                {
                    _offlineFavoriteTracksCache[track.Id] = track;
                }
            }
            else
            {
                _favoriteEntries.RemoveAll(entry => entry.TrackId == track.Id);
                _offlineFavoriteTracksCache.Remove(track.Id);
            }
        }
    }

    private async Task ApplyFavoriteStateForUndoRedoAsync(
        TrackId trackId,
        Track track,
        bool targetState,
        CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return;
        }

        // 冪等再同期ポリシー: 外部変更等で戻り値 changed が false でもメモリ・UI 状態は targetState へ揃える
        _ = await _libraryService.SetFavoriteStateAsync(trackId, targetState, cancellationToken).ConfigureAwait(false);
        if (_disposed)
        {
            return;
        }

        InvokeOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            ApplyFavoriteStateToMemory(track, targetState);
            NotifyTrackFavoriteChanged(trackId);
            FavoriteToggled?.Invoke(track);
        });
    }

    private static void InvokeOnUiThread(Action action)
    {
        var dispatcher = GetActiveUiDispatcher();
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        try
        {
            dispatcher.Invoke(action);
        }
        catch (TaskCanceledException)
        {
            action();
        }
    }

    /// <summary>
    /// リポジトリからお気に入り一覧を再読み込みし、現在のライブラリ内トラックのお気に入り表示状態を即時同期します
    /// </summary>
    public void ReloadFavoritesFromRepository()
    {
        var loadedFavorites = LoadFavoriteEntriesSafe();
        ApplyReloadedFavoriteEntries(loadedFavorites);
    }

    /// <summary>
    /// リポジトリからお気に入り一覧を非同期で再読み込みし、現在のライブラリ内トラックのお気に入り表示状態を安全に同期します
    /// 読み込みに失敗した場合は例外を送出し、既存のお気に入り状態・表示を破壊しません
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>再読み込み完了タスク</returns>
    public async Task ReloadFavoritesFromRepositoryAsync(CancellationToken cancellationToken = default)
    {
        var result = await _libraryService
            .GetFavoritesAsync(includeTracks: false, cancellationToken)
            .ConfigureAwait(false);
        ApplyReloadedFavoriteEntries(result.Entries);
    }

    private void ApplyReloadedFavoriteEntries(IReadOnlyList<FavoriteTrackEntry> loadedFavorites)
    {
        lock (_favoritesLock)
        {
            _favoriteEntries.Clear();
            _favoriteEntries.AddRange(loadedFavorites);
            _favoritesLoaded = true;
            _offlineFavoriteTracksCache.Clear();
            _offlineFavoriteTracksCacheLoaded = false;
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
                    NotifyTrackFavoriteChanged(track.Id);
                }
            }
        });
    }

    /// <summary>
    /// 現在のライブラリ内トラック一覧へお気に入り状態を <see cref="TrackId"/> で照合・反映します
    /// </summary>
    public void SyncFavoritesWithLibraryTracks()
    {
        ApplyFavoritesToTracks(Tracks.ToList());
    }

    /// <summary>
    /// 指定されたトラックがお気に入り登録されているかどうかを <see cref="TrackId"/> で判定します
    /// </summary>
    /// <param name="track">判定対象のトラック</param>
    /// <returns>お気に入り登録されている場合はtrue</returns>
    public bool IsTrackFavorite(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        EnsureFavoritesLoaded();

        lock (_favoritesLock)
        {
            return _favoriteEntries.Any(entry => entry.TrackId == track.Id);
        }
    }

    /// <summary>
    /// お気に入り一覧表示用のトラックリストを永続化済み全トラック（オフライン楽曲を含む）から <see cref="TrackId"/> 一致で解決して取得します（CN-LIB-INV-004）
    /// </summary>
    /// <returns>お気に入り登録順に解決されたトラック一覧（利用可能曲およびオフライン曲を含む）</returns>
    public IReadOnlyList<Track> GetFavoriteTracks()
    {
        EnsureFavoritesLoaded();

        List<FavoriteTrackEntry> snapshot;
        lock (_favoritesLock)
        {
            snapshot = _favoriteEntries.ToList();
        }

        if (snapshot.Count == 0)
        {
            return Array.Empty<Track>();
        }

        var candidateTracks = Tracks.ToList();
        var loadedTrackIds = new HashSet<TrackId>(candidateTracks.Count);
        foreach (var track in candidateTracks)
        {
            loadedTrackIds.Add(track.Id);
        }

        List<TrackId>? unresolvedIds = null;
        foreach (var entry in snapshot)
        {
            if (!loadedTrackIds.Contains(entry.TrackId))
            {
                unresolvedIds ??= new List<TrackId>();
                unresolvedIds.Add(entry.TrackId);
            }
        }

        if (unresolvedIds is { Count: > 0 })
        {
            bool needsReload;
            lock (_favoritesLock)
            {
                needsReload = !_offlineFavoriteTracksCacheLoaded;
            }

            if (needsReload && TryLoadPersistedTracksSafe(out var persistedTracks))
            {
                var favoriteIdSet = new HashSet<TrackId>(snapshot.Count);
                foreach (var entry in snapshot)
                {
                    favoriteIdSet.Add(entry.TrackId);
                }

                lock (_favoritesLock)
                {
                    _offlineFavoriteTracksCache.Clear();
                    foreach (var persistedTrack in persistedTracks)
                    {
                        if (persistedTrack != null && favoriteIdSet.Contains(persistedTrack.Id))
                        {
                            _offlineFavoriteTracksCache[persistedTrack.Id] = persistedTrack;
                        }
                    }

                    _offlineFavoriteTracksCacheLoaded = true;
                }
            }

            lock (_favoritesLock)
            {
                foreach (var trackId in unresolvedIds)
                {
                    if (_offlineFavoriteTracksCache.TryGetValue(trackId, out var cachedTrack) &&
                        loadedTrackIds.Add(cachedTrack.Id))
                    {
                        candidateTracks.Add(cachedTrack);
                    }
                }
            }
        }

        return LibraryTrackStateHelper.ApplyFavorites(snapshot, candidateTracks);
    }

    private void InvalidateOfflineFavoriteTracksCache()
    {
        lock (_favoritesLock)
        {
            _offlineFavoriteTracksCache.Clear();
            _offlineFavoriteTracksCacheLoaded = false;
        }
    }

    private bool TryLoadPersistedTracksSafe(out IReadOnlyList<Track> persistedTracks)
    {
        try
        {
            persistedTracks = _libraryService.GetPersistedTracksAsync().GetAwaiter().GetResult();
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
            persistedTracks = Array.Empty<Track>();
            return false;
        }
    }

    private IReadOnlyList<Track> ApplyFavoritesToTracks(IReadOnlyList<Track> tracks)
    {
        EnsureFavoritesLoaded();

        List<FavoriteTrackEntry> snapshot;
        lock (_favoritesLock)
        {
            snapshot = _favoriteEntries.ToList();
        }

        return LibraryTrackStateHelper.ApplyFavorites(snapshot, tracks);
    }

    private void RemoveFavoriteEntries(IEnumerable<Track> removedTracks)
    {
        EnsureFavoritesLoaded();

        lock (_favoritesLock)
        {
            foreach (var track in removedTracks)
            {
                if (_favoriteEntries.RemoveAll(entry => entry.TrackId == track.Id) > 0)
                {
                    _offlineFavoriteTracksCache.Remove(track.Id);
                    SetFavoriteStateSafe(track.Id, false);
                }
            }
        }
    }

    /// <summary>
    /// トラックをライブラリから削除します
    /// </summary>
    private void DeleteTrack(object? parameter)
    {
        var track = UnwrapTrack(parameter);
        if (track != null)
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
                    album.RemoveTrack(track);
                    if (album.Tracks.Count == 0)
                    {
                        Albums.Remove(album);
                        RemoveAlbumItemFromRegistry(album.Id);
                    }
                    else if (_albumItemsById.TryGetValue(album.Id, out var albumItem))
                    {
                        albumItem.SyncFromModel(GetOrCreateTrackItem);
                    }
                }

                Tracks.Remove(track);
                RemoveTrackItemFromRegistryIfInactive(track.Id);
                RemoveFavoriteEntries([track]);
                SyncLibraryTracksSafe(Tracks.ToList());

                TrackRemoved?.Invoke(track);
            }
        }
    }

    private IReadOnlyList<FavoriteTrackEntry> LoadFavoriteEntriesSafe()
    {
        try
        {
            return _libraryService.GetFavoritesAsync(includeTracks: false).GetAwaiter().GetResult().Entries;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
            return Array.Empty<FavoriteTrackEntry>();
        }
    }

    private (bool Succeeded, bool Changed) SetFavoriteStateSafe(TrackId trackId, bool isFavorite)
    {
        try
        {
            bool changed = _libraryService.SetFavoriteStateAsync(trackId, isFavorite).GetAwaiter().GetResult();
            return (true, changed);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
            return (false, false);
        }
    }

    private void SyncLibraryTracksSafe(IReadOnlyList<Track> tracks)
    {
        try
        {
            _libraryService.SyncLibraryTracksAsync(tracks).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
        }
    }

    /// <summary>
    /// 単体テスト用に「ファイルの場所を開く」実プロセス起動処理を差し替えるフック（未指定時は explorer.exe を起動）
    /// </summary>
    internal Action<string>? FileLocationOpener { get; set; }

    private void ShowTrackProperties(object? parameter)
    {
        var track = UnwrapTrack(parameter);
        if (!CanAccessTrackFile(track))
        {
            return;
        }

        if (TrackPropertiesDialogPresenter != null)
        {
            TrackPropertiesDialogPresenter(track!, _toastService);
            return;
        }

        var dialog = CreateConfiguredTrackPropertiesDialog(track!, _toastService, DialogService.ResolveOwnerWindow());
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

    private void OpenFileLocation(object? parameter)
    {
        var track = UnwrapTrack(parameter);
        if (!CanAccessTrackFile(track))
        {
            return;
        }

        if (FileLocationOpener != null)
        {
            FileLocationOpener(track!.FilePath);
            return;
        }

        System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{track!.FilePath}\"");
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
        var results = await _libraryService.SearchTracksAsync(new TrackSearchQuery(Keyword: keyword));
        RunOnUiThread(() =>
        {
            _tracks.ReplaceAll(results.Tracks);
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

    private void RunOnUiThread(Action action)
    {
        var dispatcher = GetActiveUiDispatcher();
        if (dispatcher == null)
        {
            lock (_headlessChunkSyncLock)
            {
                action();
            }

            return;
        }

        if (dispatcher.CheckAccess())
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
                lock (_headlessChunkSyncLock)
                {
                    action();
                }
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
        Interlocked.Increment(ref _scanGeneration);
        _albums.CollectionChanged -= OnAlbumsCollectionChanged;
        foreach (var albumItem in _albumItemsById.Values)
        {
            albumItem.DetachTrackSubscriptions();
        }
        _albumItemsById.Clear();
        _trackItemsById.Clear();
        _stagedChunkTracks.Clear();
        _stagedChunkPaths.Clear();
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
/// <param name="SkippedEmptyFileCount">スキャン時にスキップした 0 バイト空ファイルの件数</param>
public sealed record LibrarySyncResult(
    int AddedCount,
    int RemovedCount,
    int UpdatedCount,
    int TotalTrackCount,
    int TotalAlbumCount,
    int SkippedEmptyFileCount = 0);
