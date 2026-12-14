using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.Collections;
using Microsoft.Extensions.DependencyInjection;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// サイドメニュー「お気に入り」専用ビューを担当するViewModel。
/// お気に入り楽曲の一覧表示、検索フィルタリング、ソート、一括再生・シャッフル再生、
/// リアルタイム同期および個別操作を提供します。
/// </summary>
public sealed class FavoritesViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan DefaultSearchDebounceDelay = TimeSpan.FromMilliseconds(200);

    private readonly LibraryViewModel _libraryViewModel;
    private readonly IAudioService _audioService;
    private readonly AudioApplicationService _audioApplicationService;
    private readonly TimeSpan _searchDebounceDelay;
    private readonly Random _random = new();
    private readonly BulkObservableCollection<Track> _filteredTracks = new();
    private readonly BulkObservableCollection<AllSongsTrackItem> _displayTracks = new();

    private string _searchKeyword = string.Empty;
    private string _selectedSortOption = "Registered";
    private AllSongsSortOption _selectedSortOptionItem;
    private bool _isAscending = true;
    private Track? _selectedTrack;
    private AllSongsTrackItem? _selectedTrackItem;
    private string _summaryText = "全 0 曲 (0 分)";
    private int _totalFavoriteCount;
    private CancellationTokenSource? _searchDebounceCts;
    private int _isRefreshPending;
    private bool _isActiveView;
    private bool _isDirty = true;
    private bool _disposed;

    /// <summary>
    /// 検索・ソート適用後の表示用トラックコレクション
    /// </summary>
    public ObservableCollection<Track> FilteredTracks => _filteredTracks;

    /// <summary>
    /// 1始まりの表示連番を付与した表示用行コレクション（UI仮想化リサイクリング時の連番不整合防止用）
    /// </summary>
    public ObservableCollection<AllSongsTrackItem> DisplayTracks => _displayTracks;

    /// <summary>
    /// 「お気に入り」ビューが現在画面上に表示中かどうか（非表示時は変更に伴う再構築を遅延します）
    /// </summary>
    public bool IsActiveView
    {
        get => _isActiveView;
        set
        {
            if (SetProperty(ref _isActiveView, value) && value && _isDirty)
            {
                _isDirty = false;
                RefreshTracks();
            }
        }
    }

    /// <summary>
    /// ソート順の選択肢一覧（内部キーと日本語表示ラベルのペア）
    /// </summary>
    public IReadOnlyList<AllSongsSortOption> SortOptions { get; } =
    [
        new("Registered", "登録順"),
        new("Title", "タイトル"),
        new("Artist", "アーティスト"),
        new("Album", "アルバム"),
        new("Duration", "時間"),
        new("Format", "形式"),
        new("Genre", "ジャンル"),
    ];

    /// <summary>
    /// 検索キーワード（曲名・アーティスト名・アルバム名・ジャンルを横断フィルタ）
    /// </summary>
    public string SearchKeyword
    {
        get => _searchKeyword;
        set
        {
            if (SetProperty(ref _searchKeyword, value ?? string.Empty))
            {
                ScheduleSearchRefresh();
            }
        }
    }

    /// <summary>
    /// 選択中のソート基準キー（Registered / Title / Artist / Album / Duration / Format / Genre）
    /// </summary>
    public string SelectedSortOption
    {
        get => _selectedSortOption;
        set
        {
            var normalized = value ?? "Registered";
            if (SetProperty(ref _selectedSortOption, normalized))
            {
                var matched = SortOptions.FirstOrDefault(o => string.Equals(o.Key, normalized, StringComparison.Ordinal))
                    ?? SortOptions[0];
                if (!Equals(_selectedSortOptionItem, matched))
                {
                    _selectedSortOptionItem = matched;
                    OnPropertyChanged(nameof(SelectedSortOptionItem));
                }

                RefreshTracks();
            }
        }
    }

    /// <summary>
    /// 選択中のソート選択肢アイテム（ComboBox の SelectedItem バインド用）
    /// </summary>
    public AllSongsSortOption SelectedSortOptionItem
    {
        get => _selectedSortOptionItem;
        set
        {
            var next = value ?? SortOptions[0];
            if (SetProperty(ref _selectedSortOptionItem, next))
            {
                if (!string.Equals(_selectedSortOption, next.Key, StringComparison.Ordinal))
                {
                    _selectedSortOption = next.Key;
                    OnPropertyChanged(nameof(SelectedSortOption));
                }

                RefreshTracks();
            }
        }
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
                RefreshTracks();
            }
        }
    }

    /// <summary>
    /// 現在選択中のトラック
    /// </summary>
    public Track? SelectedTrack
    {
        get => _selectedTrack;
        set
        {
            if (SetProperty(ref _selectedTrack, value))
            {
                var matchedRow = value != null
                    ? DisplayTracks.FirstOrDefault(row => ReferenceEquals(row.Model, value))
                    : null;
                if (!Equals(_selectedTrackItem, matchedRow))
                {
                    _selectedTrackItem = matchedRow;
                    OnPropertyChanged(nameof(SelectedTrackItem));
                }
            }
        }
    }

    /// <summary>
    /// 現在選択中の表示行（ListBox の SelectedItem バインド用）
    /// </summary>
    public AllSongsTrackItem? SelectedTrackItem
    {
        get => _selectedTrackItem;
        set
        {
            if (SetProperty(ref _selectedTrackItem, value))
            {
                var nextTrack = value?.Model;
                if (!ReferenceEquals(_selectedTrack, nextTrack))
                {
                    _selectedTrack = nextTrack;
                    OnPropertyChanged(nameof(SelectedTrack));
                }
            }
        }
    }

    /// <summary>
    /// 表示中の楽曲数および総再生時間のサマリーテキスト
    /// </summary>
    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    /// <summary>
    /// 表示中の楽曲が空かどうか
    /// </summary>
    public bool IsEmpty => FilteredTracks.Count == 0;

    /// <summary>
    /// お気に入り楽曲自体が 0 件かどうか
    /// </summary>
    public bool HasNoFavorites => _totalFavoriteCount == 0;

    /// <summary>
    /// 空状態の見出しテキスト
    /// </summary>
    public string EmptyTitle => HasNoFavorites
        ? "お気に入りの楽曲がありません"
        : "条件に一致するお気に入り楽曲がありません";

    /// <summary>
    /// 空状態の補助案内テキスト
    /// </summary>
    public string EmptySubtitle => HasNoFavorites
        ? "楽曲一覧やプレイヤーの ★ アイコンから追加できます"
        : "検索キーワードを変更またはクリアしてください";

    /// <summary>
    /// プレイリスト専用ViewModelへの参照（コンテキストメニューからのプレイリスト追加用）
    /// </summary>
    public PlaylistViewModel? Playlist => _libraryViewModel.Playlist;

    /// <summary>表示中の全曲を先頭から再生するコマンド</summary>
    public ICommand PlayAllCommand { get; }

    /// <summary>表示中の全曲をシャッフル再生するコマンド</summary>
    public ICommand ShufflePlayCommand { get; }

    /// <summary>指定されたトラックを即時再生するコマンド</summary>
    public ICommand PlayTrackCommand { get; }

    /// <summary>指定されたトラックを次に再生するコマンド</summary>
    public ICommand PlayNextCommand { get; }

    /// <summary>指定されたトラックをキュー末尾に追加するコマンド</summary>
    public ICommand EnqueueTrackCommand { get; }

    /// <summary>お気に入り登録状態を切り替えるコマンド</summary>
    public ICommand ToggleFavoriteCommand { get; }

    /// <summary>ソート昇順・降順を切り替えるコマンド</summary>
    public ICommand ToggleSortDirectionCommand { get; }

    /// <summary>指定されたカラムキーでソート基準の切替または昇降順トグルを行うコマンド</summary>
    public ICommand SortByColumnCommand { get; }

    /// <summary>検索キーワードをクリアするコマンド</summary>
    public ICommand ClearSearchCommand { get; }

    /// <summary>トラックのプロパティを表示するコマンド</summary>
    public ICommand ShowTrackPropertiesCommand { get; }

    /// <summary>ファイルの保存場所をエクスプローラーで開くコマンド</summary>
    public ICommand OpenFileLocationCommand { get; }

    /// <summary>トラックをライブラリから削除するコマンド</summary>
    public ICommand DeleteTrackCommand { get; }

    /// <summary>選択楽曲の LRC 自動生成パネルを開くコマンド</summary>
    public ICommand GenerateLrcCommand { get; }

    /// <summary>
    /// 再生リスト更新および再生開始を要求するイベント（対象トラック群, 開始トラック, リスト名, サブタイトル）
    /// </summary>
    public event Action<IReadOnlyList<Track>, Track?, string, string>? PlaybackRequested;

    /// <summary>
    /// 再生キューへの追加を要求するイベント（対象トラック群, playNext: trueなら次に再生）
    /// </summary>
    public event Action<IReadOnlyList<Track>, bool>? EnqueueRequested;

    /// <summary>
    /// 指定楽曲に対する LRC 自動生成パネル起動を要求するイベント
    /// </summary>
    public event Action<Track>? GenerateLrcRequested;

    /// <summary>
    /// FavoritesViewModelを初期化します（既定の検索デバウンス時間 200ms を適用します）
    /// </summary>
    /// <param name="libraryViewModel">ライブラリViewModel</param>
    /// <param name="audioService">音声再生サービス</param>
    /// <param name="audioApplicationService">再生・キュー操作アプリケーションサービス（任意）</param>
    [ActivatorUtilitiesConstructor]
    public FavoritesViewModel(LibraryViewModel libraryViewModel, IAudioService audioService, AudioApplicationService? audioApplicationService = null)
        : this(libraryViewModel, audioService, DefaultSearchDebounceDelay, audioApplicationService)
    {
    }

    /// <summary>
    /// 検索デバウンス時間を指定してFavoritesViewModelを初期化します
    /// </summary>
    /// <param name="libraryViewModel">ライブラリViewModel</param>
    /// <param name="audioService">音声再生サービス</param>
    /// <param name="searchDebounceDelay">検索キーワード入力時のデバウンス遅延時間</param>
    /// <param name="audioApplicationService">再生・キュー操作アプリケーションサービス（任意）</param>
    public FavoritesViewModel(
        LibraryViewModel libraryViewModel,
        IAudioService audioService,
        TimeSpan searchDebounceDelay,
        AudioApplicationService? audioApplicationService = null)
    {
        _libraryViewModel = libraryViewModel ?? throw new ArgumentNullException(nameof(libraryViewModel));
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _audioApplicationService = audioApplicationService ?? AudioApplicationServiceFactory.CreateForAudioService(_audioService);
        _searchDebounceDelay = searchDebounceDelay < TimeSpan.Zero ? TimeSpan.Zero : searchDebounceDelay;
        _selectedSortOptionItem = SortOptions[0];

        PlayAllCommand = new RelayCommand(_ => PlayAll(), _ => FilteredTracks.Any(t => t.IsAvailable));
        ShufflePlayCommand = new RelayCommand(_ => ShufflePlay(), _ => FilteredTracks.Any(t => t.IsAvailable));
        PlayTrackCommand = new RelayCommand(PlayTrack, CanPlayOrEnqueueTrack);
        PlayNextCommand = new RelayCommand(param => EnqueueSingle(param, playNext: true), CanPlayOrEnqueueTrack);
        EnqueueTrackCommand = new RelayCommand(param => EnqueueSingle(param, playNext: false), CanPlayOrEnqueueTrack);
        ToggleFavoriteCommand = new RelayCommand(param => _libraryViewModel.ToggleFavoriteCommand.Execute(param));
        ToggleSortDirectionCommand = new RelayCommand(_ => IsAscending = !IsAscending);
        SortByColumnCommand = new RelayCommand(param => SortByColumn(param as string));
        ClearSearchCommand = new RelayCommand(_ => SearchKeyword = string.Empty);
        ShowTrackPropertiesCommand = new RelayCommand(
            param => _libraryViewModel.ShowTrackPropertiesCommand.Execute(param),
            param => _libraryViewModel.ShowTrackPropertiesCommand.CanExecute(param));
        OpenFileLocationCommand = new RelayCommand(
            param => _libraryViewModel.OpenFileLocationCommand.Execute(param),
            param => _libraryViewModel.OpenFileLocationCommand.CanExecute(param));
        DeleteTrackCommand = new RelayCommand(param => _libraryViewModel.DeleteTrackCommand.Execute(param));
        GenerateLrcCommand = new RelayCommand(
            param =>
            {
                var track = LibraryViewModel.UnwrapTrack(param);
                if (track is { IsAvailable: true })
                {
                    GenerateLrcRequested?.Invoke(track);
                }
            },
            CanPlayOrEnqueueTrack);

        _libraryViewModel.FavoriteToggled += OnFavoriteToggled;
        _libraryViewModel.TrackRemoved += OnTrackRemoved;
        _libraryViewModel.AlbumRemoved += OnAlbumRemoved;
        _libraryViewModel.LibrarySynced += OnLibrarySynced;
    }

    /// <summary>
    /// 列ヘッダークリック時にソート基準の切り替えまたは昇降順トグルを行います。
    /// 現在選択中と同一の列キーが指定された場合は昇降順を反転し、異なる列キーが指定された場合はその列の昇順へ切り替えます。
    /// </summary>
    /// <param name="sortKey">ソート基準キー（Title / Artist / Album / Duration / Format / Genre 等）</param>
    public void SortByColumn(string? sortKey)
    {
        if (string.IsNullOrWhiteSpace(sortKey))
        {
            return;
        }

        var matched = SortOptions.FirstOrDefault(o => string.Equals(o.Key, sortKey, StringComparison.Ordinal));
        if (matched == null)
        {
            return;
        }

        if (string.Equals(_selectedSortOption, matched.Key, StringComparison.Ordinal))
        {
            IsAscending = !IsAscending;
            return;
        }

        bool sortOptionItemChanged = !Equals(_selectedSortOptionItem, matched);
        bool directionChanged = !_isAscending;

        _selectedSortOption = matched.Key;
        _selectedSortOptionItem = matched;
        _isAscending = true;

        OnPropertyChanged(nameof(SelectedSortOption));
        if (sortOptionItemChanged)
        {
            OnPropertyChanged(nameof(SelectedSortOptionItem));
        }

        if (directionChanged)
        {
            OnPropertyChanged(nameof(IsAscending));
        }

        RefreshTracks();
    }

    /// <summary>
    /// 外部要因（MCP 同期・データ保存先変更など）でお気に入りデータが更新されたことを通知します
    /// </summary>
    public void NotifyFavoritesChanged()
    {
        ScheduleRefresh();
    }

    /// <summary>
    /// お気に入り楽曲から検索・ソート条件を適用して表示リストを再構築します
    /// </summary>
    public void RefreshTracks()
    {
        if (_disposed)
        {
            return;
        }

        _isDirty = false;
        IReadOnlyList<Track> sourceTracks = _libraryViewModel.GetFavoriteTracks();
        int totalFavorites = sourceTracks.Count;

        IEnumerable<Track> query = sourceTracks;

        if (!string.IsNullOrWhiteSpace(_searchKeyword))
        {
            string keyword = _searchKeyword.Trim();
            query = query.Where(t =>
                (!string.IsNullOrEmpty(t.Title) && t.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(t.Artist) && t.Artist.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(t.Album) && t.Album.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(t.Genre) && t.Genre.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
        }

        query = ApplySort(query, _selectedSortOption, _isAscending);
        var sorted = query.ToList();
        var displayRows = new List<AllSongsTrackItem>(sorted.Count);
        AllSongsTrackItem? nextSelectedRow = null;
        for (int i = 0; i < sorted.Count; i++)
        {
            var track = sorted[i];
            var row = new AllSongsTrackItem(i + 1, _libraryViewModel.GetOrCreateTrackItem(track));
            displayRows.Add(row);

            if (_selectedTrack != null && ReferenceEquals(track, _selectedTrack))
            {
                nextSelectedRow = row;
            }
        }

        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            _totalFavoriteCount = totalFavorites;
            _filteredTracks.ReplaceAll(sorted);
            _displayTracks.ReplaceAll(displayRows);

            if (!Equals(_selectedTrackItem, nextSelectedRow))
            {
                _selectedTrackItem = nextSelectedRow;
                OnPropertyChanged(nameof(SelectedTrackItem));
                var nextTrack = nextSelectedRow?.Model;
                if (!ReferenceEquals(_selectedTrack, nextTrack))
                {
                    _selectedTrack = nextTrack;
                    OnPropertyChanged(nameof(SelectedTrack));
                }
            }

            UpdateSummary(sorted);
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(HasNoFavorites));
            OnPropertyChanged(nameof(EmptyTitle));
            OnPropertyChanged(nameof(EmptySubtitle));
            CommandManager.InvalidateRequerySuggested();
        });
    }

    /// <summary>
    /// 表示中の全曲を先頭から再生します
    /// </summary>
    public void PlayAll()
    {
        _ = PlayAllAsync();
    }

    private static bool CanPlayOrEnqueueTrack(object? parameter)
    {
        var track = LibraryViewModel.UnwrapTrack(parameter);
        return track is { IsAvailable: true };
    }

    private async Task PlayAllAsync()
    {
        var list = FilteredTracks.Where(t => t.IsAvailable).ToList();
        if (list.Count == 0)
        {
            return;
        }

        var firstTrack = list[0];
        await _audioApplicationService.PlayCollectionAsync(
            list,
            startTrack: firstTrack,
            sourceName: "お気に入り",
            startTrackIndex: 0);
        PlaybackRequested?.Invoke(list, firstTrack, "お気に入り", $"{list.Count} 曲");
    }

    /// <summary>
    /// 表示中の全曲をワンショットシャッフルして即時再生します
    /// </summary>
    public void ShufflePlay()
    {
        _ = ShufflePlayAsync();
    }

    private async Task ShufflePlayAsync()
    {
        var list = FilteredTracks.Where(t => t.IsAvailable).ToList();
        if (list.Count == 0)
        {
            return;
        }

        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = _random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        var firstTrack = list[0];
        await _audioApplicationService.PlayCollectionAsync(
            list,
            startTrack: firstTrack,
            sourceName: "お気に入り（シャッフル）",
            startTrackIndex: 0);

        var effectiveList = _audioService.IsShuffleEnabled
            ? BuildEffectiveShuffleList(firstTrack, list, _audioService.AlbumQueue)
            : list;

        PlaybackRequested?.Invoke(effectiveList, firstTrack, "お気に入り（シャッフル）", $"{effectiveList.Count} 曲");
    }

    /// <summary>
    /// 指定されたトラックを現在のお気に入り表示リストコンテキストで即時再生します
    /// </summary>
    /// <param name="parameter">再生対象のトラック</param>
    public void PlayTrack(object? parameter)
    {
        _ = PlayTrackCoreAsync(parameter);
    }

    private async Task PlayTrackCoreAsync(object? parameter)
    {
        var track = LibraryViewModel.UnwrapTrack(parameter);
        if (track is not { IsAvailable: true })
        {
            return;
        }

        var list = FilteredTracks.Where(t => t.IsAvailable).ToList();
        int startIndex = list.IndexOf(track);
        if (startIndex < 0)
        {
            list.Insert(0, track);
            startIndex = 0;
        }

        await _audioApplicationService.PlayCollectionAsync(
            list,
            startTrack: track,
            sourceName: "お気に入り",
            startTrackIndex: startIndex);
        PlaybackRequested?.Invoke(list, track, "お気に入り", $"{list.Count} 曲");
    }

    private void EnqueueSingle(object? parameter, bool playNext)
    {
        var track = LibraryViewModel.UnwrapTrack(parameter);
        if (track is not { IsAvailable: true })
        {
            return;
        }

        if (EnqueueRequested != null)
        {
            EnqueueRequested.Invoke(new[] { track }, playNext);
        }
        else
        {
            _audioApplicationService.EnqueueTracks(new[] { track }, playNext);
        }
    }

    private static List<Track> BuildEffectiveShuffleList(Track firstTrack, List<Track> fallbackList, IReadOnlyList<Track> albumQueue)
    {
        if (albumQueue.Count == 0 && fallbackList.Count > 1)
        {
            return fallbackList;
        }

        var effective = new List<Track>(albumQueue.Count + 1) { firstTrack };
        foreach (var item in albumQueue)
        {
            if (!string.Equals(item.FilePath, firstTrack.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                effective.Add(item);
            }
        }

        return effective;
    }

    private static IEnumerable<Track> ApplySort(IEnumerable<Track> tracks, string sortOption, bool isAscending)
    {
        return sortOption switch
        {
            "Registered" => isAscending ? tracks : tracks.Reverse(),
            "Artist" => isAscending
                ? tracks.OrderBy(t => t.Artist, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(t => t.Album, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(t => t.TrackNumber)
                        .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                : tracks.OrderByDescending(t => t.Artist, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(t => t.Album, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(t => t.TrackNumber)
                        .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase),
            "Album" => isAscending
                ? tracks.OrderBy(t => t.Album, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(t => t.TrackNumber)
                        .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                : tracks.OrderByDescending(t => t.Album, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(t => t.TrackNumber)
                        .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase),
            "Duration" => isAscending
                ? tracks.OrderBy(t => t.Duration).ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                : tracks.OrderByDescending(t => t.Duration).ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase),
            "Format" => isAscending
                ? tracks.OrderBy(t => t.Format, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(t => t.Artist, StringComparer.OrdinalIgnoreCase)
                : tracks.OrderByDescending(t => t.Format, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(t => t.Artist, StringComparer.OrdinalIgnoreCase),
            "Genre" => isAscending
                ? tracks.OrderBy(t => t.Genre, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                : tracks.OrderByDescending(t => t.Genre, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase),
            _ => isAscending
                ? tracks.OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Artist, StringComparer.OrdinalIgnoreCase)
                : tracks.OrderByDescending(t => t.Title, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Artist, StringComparer.OrdinalIgnoreCase),
        };
    }

    private void UpdateSummary(List<Track> tracks)
    {
        var totalDuration = TimeSpan.Zero;
        foreach (var track in tracks)
        {
            totalDuration += track.Duration;
        }

        string durationText = totalDuration.TotalHours >= 1.0
            ? string.Format(CultureInfo.InvariantCulture, "{0:F1} 時間", totalDuration.TotalHours)
            : string.Format(CultureInfo.InvariantCulture, "{0} 分", (int)Math.Round(totalDuration.TotalMinutes));

        SummaryText = string.Format(CultureInfo.InvariantCulture, "全 {0:N0} 曲 ({1})", tracks.Count, durationText);
    }

    private void ScheduleSearchRefresh()
    {
        CancelPendingSearchDebounce();

        if (_searchDebounceDelay <= TimeSpan.Zero || string.IsNullOrEmpty(_searchKeyword))
        {
            RefreshTracks();
            return;
        }

        var cts = new CancellationTokenSource();
        _searchDebounceCts = cts;
        _ = RunDebouncedRefreshAsync(cts);
    }

    private async Task RunDebouncedRefreshAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(_searchDebounceDelay, cts.Token).ConfigureAwait(false);
            if (!cts.Token.IsCancellationRequested && !_disposed)
            {
                RunOnUiThread(RefreshTracks);
            }
        }
        catch (OperationCanceledException)
        {
            // 後続入力やDisposeによるキャンセルは正常動作
        }
        finally
        {
            if (ReferenceEquals(_searchDebounceCts, cts))
            {
                _searchDebounceCts = null;
            }
            cts.Dispose();
        }
    }

    private void CancelPendingSearchDebounce()
    {
        var cts = _searchDebounceCts;
        _searchDebounceCts = null;
        if (cts != null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private void OnFavoriteToggled(Track track)
    {
        ScheduleRefresh();
    }

    private void OnTrackRemoved(Track track)
    {
        ScheduleRefresh();
    }

    private void OnAlbumRemoved(Album album)
    {
        ScheduleRefresh();
    }

    private void OnLibrarySynced(LibrarySyncResult result)
    {
        ScheduleRefresh();
    }

    private void ScheduleRefresh()
    {
        if (_disposed)
        {
            return;
        }

        if (!_isActiveView)
        {
            _isDirty = true;
            return;
        }

        Dispatcher? dispatcher = !Thread.CurrentThread.IsThreadPoolThread
            && Thread.CurrentThread.GetApartmentState() == ApartmentState.STA
            ? Dispatcher.FromThread(Thread.CurrentThread)
            : null;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            RefreshTracks();
            return;
        }

        if (Interlocked.Exchange(ref _isRefreshPending, 1) == 0)
        {
            dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                Interlocked.Exchange(ref _isRefreshPending, 0);
                if (!_disposed)
                {
                    if (_isActiveView)
                    {
                        RefreshTracks();
                    }
                    else
                    {
                        _isDirty = true;
                    }
                }
            }));
        }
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

    /// <summary>
    /// リソースを解放します
    /// </summary>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _libraryViewModel.FavoriteToggled -= OnFavoriteToggled;
            _libraryViewModel.TrackRemoved -= OnTrackRemoved;
            _libraryViewModel.AlbumRemoved -= OnAlbumRemoved;
            _libraryViewModel.LibrarySynced -= OnLibrarySynced;
            CancelPendingSearchDebounce();
        }
    }
}
