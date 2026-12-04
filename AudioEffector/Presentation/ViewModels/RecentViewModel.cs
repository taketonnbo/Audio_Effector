using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows.Input;
using System.Windows.Threading;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Services;
using Microsoft.Extensions.DependencyInjection;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// サイドメニュー「最近再生した曲」ビューを担当するViewModel。
/// 再生履歴の自動記録・JSON永続化（<see cref="TrackId"/> ベース）・検索フィルタリング・再再生・履歴削除を提供します。
/// </summary>
public sealed class RecentViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    /// 保持する最大履歴件数
    /// </summary>
    public const int MaxHistoryCount = 100;

    private readonly IRecentTrackRepository? _repository;
    private readonly IListeningStatsRepository? _statsRepository;
    private readonly ITrackRepository? _trackRepository;
    private readonly ListeningStatsApplicationService? _listeningStatsService;
    private readonly LibraryViewModel _libraryViewModel;
    private readonly IAudioService _audioService;
    private readonly IToastService? _toastService;
    private readonly Func<DateTime> _clock;
    private readonly List<RecentTrackEntry> _rawEntries = new();
    private readonly List<RecentTrackItemViewModel> _allEntries = new();
    private readonly Dictionary<TrackId, Track> _knownTracks = new();

    private string _searchKeyword = string.Empty;
    private RecentTrackItemViewModel? _selectedEntry;
    private string _summaryText = "最近再生した 0 曲";
    private int _isLibrarySyncPending;
    private bool _isActiveView;
    private bool _isLoaded;
    private bool _isDirty = true;
    private bool _disposed;

    /// <summary>
    /// 検索フィルタ適用後の表示用履歴エントリコレクション（新しい順）
    /// </summary>
    public ObservableCollection<RecentTrackItemViewModel> FilteredEntries { get; } = new();

    /// <summary>
    /// 最近再生したトラック一覧（互換用）
    /// </summary>
    public ObservableCollection<Track> RecentTracks { get; } = new();

    /// <summary>
    /// 履歴内検索キーワード（曲名・アーティスト・アルバム）
    /// </summary>
    public string SearchKeyword
    {
        get => _searchKeyword;
        set
        {
            if (SetProperty(ref _searchKeyword, value ?? string.Empty))
            {
                if (!_isLoaded)
                {
                    LoadHistory();
                }
                else
                {
                    ApplyFilter();
                }
            }
        }
    }

    /// <summary>
    /// 現在選択中の履歴エントリ
    /// </summary>
    public RecentTrackItemViewModel? SelectedEntry
    {
        get => _selectedEntry;
        set => SetProperty(ref _selectedEntry, value);
    }

    /// <summary>
    /// 履歴件数のサマリーテキスト
    /// </summary>
    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    /// <summary>
    /// 表示中の履歴が空かどうか
    /// </summary>
    public bool IsEmpty => FilteredEntries.Count == 0;

    /// <summary>
    /// 履歴が1件以上存在するかどうか
    /// </summary>
    public bool HasHistory => _allEntries.Count > 0;

    /// <summary>
    /// 再生履歴の初回読み込みが完了しているかどうか
    /// </summary>
    public bool IsLoaded => _isLoaded;

    /// <summary>
    /// 「最近再生した曲」ビューが現在画面上に表示中かどうか（非表示時は初回読み込みおよびライブラリ同期を遅延します）
    /// </summary>
    public bool IsActiveView
    {
        get => _isActiveView;
        set
        {
            if (SetProperty(ref _isActiveView, value) && value)
            {
                if (!_isLoaded)
                {
                    LoadHistory();
                }
                else if (_isDirty)
                {
                    _isDirty = false;
                    RunOnUiThread(() =>
                    {
                        if (_disposed)
                        {
                            return;
                        }

                        SyncAllEntriesWithLibrary();
                        ApplyFilterCore();
                    });
                }
            }
        }
    }

    /// <summary>
    /// プレイリスト専用ViewModelへの参照（コンテキストメニュー用）
    /// </summary>
    public PlaylistViewModel? Playlist => _libraryViewModel.Playlist;

    /// <summary>表示中の履歴を先頭から連続再生するコマンド</summary>
    public ICommand PlayFromHistoryCommand { get; }

    /// <summary>指定された履歴エントリの楽曲を即時再生するコマンド</summary>
    public ICommand PlayEntryCommand { get; }

    /// <summary>指定された履歴エントリの楽曲を次に再生するコマンド</summary>
    public ICommand PlayNextCommand { get; }

    /// <summary>指定された履歴エントリの楽曲をキュー末尾に追加するコマンド</summary>
    public ICommand EnqueueTrackCommand { get; }

    /// <summary>お気に入り登録状態を切り替えるコマンド</summary>
    public ICommand ToggleFavoriteCommand { get; }

    /// <summary>指定された履歴エントリを1件削除するコマンド</summary>
    public ICommand RemoveEntryCommand { get; }

    /// <summary>すべての再生履歴をクリアするコマンド</summary>
    public ICommand ClearHistoryCommand { get; }

    /// <summary>検索キーワードをクリアするコマンド</summary>
    public ICommand ClearSearchCommand { get; }

    /// <summary>
    /// 再生リスト更新および再生開始を要求するイベント（対象トラック群, 開始トラック, リスト名, サブタイトル）
    /// </summary>
    public event Action<IReadOnlyList<Track>, Track?, string, string>? PlaybackRequested;

    /// <summary>
    /// 再生キューへの追加を要求するイベント（対象トラック群, playNext: trueなら次に再生）
    /// </summary>
    public event Action<IReadOnlyList<Track>, bool>? EnqueueRequested;

    /// <summary>
    /// 統合リスニング統計リポジトリを用いて RecentViewModel を初期化します
    /// </summary>
    /// <param name="statsRepository">リスニング統計リポジトリ</param>
    /// <param name="libraryViewModel">ライブラリViewModel</param>
    /// <param name="audioService">音声再生サービス</param>
    /// <param name="clock">現在時刻プロバイダ（テスト用、省略時はDateTime.Now）</param>
    /// <param name="listeningStatsService">全リセット通知を購読するリスニング統計アプリケーションサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="trackRepository">トラックメタデータ解決用リポジトリ（任意）</param>
    [ActivatorUtilitiesConstructor]
    public RecentViewModel(
        IListeningStatsRepository statsRepository,
        LibraryViewModel libraryViewModel,
        IAudioService audioService,
        Func<DateTime>? clock = null,
        ListeningStatsApplicationService? listeningStatsService = null,
        IToastService? toastService = null,
        ITrackRepository? trackRepository = null)
        : this(
            null,
            statsRepository ?? throw new ArgumentNullException(nameof(statsRepository)),
            libraryViewModel,
            audioService,
            clock,
            listeningStatsService,
            toastService,
            trackRepository)
    {
    }

    /// <summary>
    /// RecentViewModelを初期化します（旧 <see cref="IRecentTrackRepository"/> 互換コンストラクタ）
    /// </summary>
    /// <param name="repository">再生履歴リポジトリ</param>
    /// <param name="libraryViewModel">ライブラリViewModel</param>
    /// <param name="audioService">音声再生サービス</param>
    /// <param name="clock">現在時刻プロバイダ（テスト用、省略時はDateTime.Now）</param>
    /// <param name="listeningStatsService">全リセット通知を購読するリスニング統計アプリケーションサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="trackRepository">トラックメタデータ解決用リポジトリ（任意）</param>
    internal RecentViewModel(
        IRecentTrackRepository repository,
        LibraryViewModel libraryViewModel,
        IAudioService audioService,
        Func<DateTime>? clock = null,
        ListeningStatsApplicationService? listeningStatsService = null,
        IToastService? toastService = null,
        ITrackRepository? trackRepository = null)
        : this(
            repository ?? throw new ArgumentNullException(nameof(repository)),
            null,
            libraryViewModel,
            audioService,
            clock,
            listeningStatsService,
            toastService,
            trackRepository)
    {
    }

    private RecentViewModel(
        IRecentTrackRepository? repository,
        IListeningStatsRepository? statsRepository,
        LibraryViewModel libraryViewModel,
        IAudioService audioService,
        Func<DateTime>? clock,
        ListeningStatsApplicationService? listeningStatsService,
        IToastService? toastService,
        ITrackRepository? trackRepository)
    {
        _repository = repository;
        _statsRepository = statsRepository;
        _trackRepository = trackRepository ?? App.ServiceProvider?.GetService<ITrackRepository>();
        _listeningStatsService = listeningStatsService;
        _libraryViewModel = libraryViewModel ?? throw new ArgumentNullException(nameof(libraryViewModel));
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _toastService = toastService ?? App.ServiceProvider?.GetService<IToastService>();
        _clock = clock ?? (() => DateTime.Now);

        PlayFromHistoryCommand = new RelayCommand(_ => PlayFromHistory(), _ => FilteredEntries.Count > 0);
        PlayEntryCommand = new RelayCommand(PlayEntry);
        PlayNextCommand = new RelayCommand(param => EnqueueEntry(param, playNext: true));
        EnqueueTrackCommand = new RelayCommand(param => EnqueueEntry(param, playNext: false));
        ToggleFavoriteCommand = new RelayCommand(param =>
        {
            var track = ExtractTrack(param);
            if (track != null)
            {
                _libraryViewModel.ToggleFavoriteCommand.Execute(track);
            }
        });
        RemoveEntryCommand = new RelayCommand(RemoveEntry);
        ClearHistoryCommand = new RelayCommand(_ => ClearHistory(), _ => _allEntries.Count > 0);
        ClearSearchCommand = new RelayCommand(_ => SearchKeyword = string.Empty);

        _audioService.TrackChanged += OnAudioTrackChanged;
        _libraryViewModel.Tracks.CollectionChanged += OnLibraryTracksChanged;
        _libraryViewModel.LibrarySynced += OnLibrarySynced;
        if (_listeningStatsService != null)
        {
            _listeningStatsService.StatsReset += OnListeningStatsReset;
        }
    }

    /// <summary>
    /// 再生履歴が未読み込みの場合にのみリポジトリから読み込みます
    /// </summary>
    public void EnsureLoaded()
    {
        if (!_disposed && !_isLoaded)
        {
            LoadHistory();
        }
    }

    /// <summary>
    /// リポジトリから再生履歴を読み込み、表示リストを初期化します
    /// </summary>
    public void LoadHistory()
    {
        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                if (_statsRepository != null)
                {
                    DisplayHistory(ExtractRecentEntries(_statsRepository.Load()));
                }
                else if (_repository != null)
                {
                    DisplayHistory(_repository.Load());
                }
            }
            catch (Exception ex) when (IsHistoryUnavailable(ex))
            {
                System.Diagnostics.Trace.TraceWarning(ex.Message);
            }
        });
    }

    /// <summary>
    /// 再生された楽曲を履歴の先頭に追加・更新し、表示側の上限を維持しつつ永続化します
    /// </summary>
    /// <param name="track">再生されたトラック</param>
    public void RecordTrack(Track? track)
    {
        if (_disposed || track == null || track.Id.Value == Guid.Empty)
        {
            return;
        }

        var playedAt = _clock();
        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            var libraryTrack = FindLibraryTrack(track.Id) ?? track;
            _knownTracks[libraryTrack.Id] = libraryTrack;

            if (_statsRepository != null)
            {
                UpdateStatsHistory(
                    data =>
                    {
                        TrackListeningStat? existing = data.FindTrackStat(libraryTrack.Id);
                        if (existing == null)
                        {
                            existing = TrackListeningStat.FromTrack(libraryTrack);
                            data.TrackStats.Add(existing);
                        }

                        existing.RecordRecentPlayed(playedAt);
                    },
                    entries =>
                    {
                        entries.RemoveAll(e => e.TrackId == libraryTrack.Id);
                        entries.Insert(0, new RecentTrackEntry(libraryTrack.Id, playedAt));
                        if (entries.Count > MaxHistoryCount)
                        {
                            entries.RemoveRange(MaxHistoryCount, entries.Count - MaxHistoryCount);
                        }
                    });
            }
            else
            {
                UpdateHistory(entries =>
                {
                    entries.RemoveAll(e => e.TrackId == libraryTrack.Id);
                    entries.Insert(0, new RecentTrackEntry(libraryTrack.Id, playedAt));

                    if (entries.Count > MaxHistoryCount)
                    {
                        entries.RemoveRange(MaxHistoryCount, entries.Count - MaxHistoryCount);
                    }
                });
            }
        });
    }

    /// <summary>
    /// 表示中の履歴リスト先頭から連続再生を開始します
    /// </summary>
    public void PlayFromHistory()
    {
        if (FilteredEntries.Count == 0)
        {
            return;
        }

        var tracks = FilteredEntries.Select(e => e.Track).ToList();
        var first = tracks[0];
        _audioService.SetPlaylist(tracks, first);
        PlaybackRequested?.Invoke(tracks, first, "最近再生した曲", $"{tracks.Count} 曲");
        _audioService.PlayTrack(first);
    }

    /// <summary>
    /// 指定された履歴エントリ（またはトラック）を即時再生します
    /// </summary>
    /// <param name="parameter">再生対象のRecentTrackItemViewModelまたはTrack</param>
    public void PlayEntry(object? parameter)
    {
        var track = ExtractTrack(parameter);
        if (track == null)
        {
            return;
        }

        var tracks = FilteredEntries.Count > 0
            ? FilteredEntries.Select(e => e.Track).ToList()
            : new List<Track> { track };
        if (!tracks.Contains(track))
        {
            tracks.Insert(0, track);
        }

        _audioService.SetPlaylist(tracks, track);
        PlaybackRequested?.Invoke(tracks, track, "最近再生した曲", $"{tracks.Count} 曲");
        _audioService.PlayTrack(track);
    }

    /// <summary>
    /// 指定された履歴エントリを1件削除し永続化します
    /// </summary>
    /// <param name="parameter">削除対象のRecentTrackItemViewModel、RecentTrackEntry、Track、またはTrackId</param>
    public void RemoveEntry(object? parameter)
    {
        TrackId? trackId = parameter switch
        {
            RecentTrackItemViewModel item => item.TrackId,
            RecentTrackEntry entry => entry.TrackId,
            Track track => track.Id,
            TrackId id => id,
            _ => null,
        };

        if (_disposed || !trackId.HasValue || trackId.Value.Value == Guid.Empty)
        {
            return;
        }

        TrackId targetId = trackId.Value;

        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (_statsRepository != null)
            {
                UpdateStatsHistory(
                    data =>
                    {
                        TrackListeningStat? stat = data.FindTrackStat(targetId);
                        if (stat != null)
                        {
                            stat.RecentPlayedAt = null;
                        }
                    },
                    entries => entries.RemoveAll(e => e.TrackId == targetId));
            }
            else
            {
                UpdateHistory(entries => entries.RemoveAll(e => e.TrackId == targetId));
            }
        });
    }

    /// <summary>
    /// すべての再生履歴を削除し永続化します
    /// </summary>
    public void ClearHistory()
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

            if (_statsRepository != null)
            {
                UpdateStatsHistory(
                    data =>
                    {
                        foreach (TrackListeningStat stat in data.TrackStats)
                        {
                            stat.RecentPlayedAt = null;
                        }
                    },
                    entries => entries.Clear());
            }
            else
            {
                UpdateHistory(entries => entries.Clear());
            }

            _toastService?.ShowInfo("再生履歴をクリアしました");
        });
    }

    private static bool IsHistoryUnavailable(Exception ex) =>
        ex is System.IO.IOException or UnauthorizedAccessException or TimeoutException or System.Text.Json.JsonException or OverflowException;

    private void UpdateStatsHistory(Action<ListeningStatsData> updateStats, Action<List<RecentTrackEntry>> fallbackUpdate)
    {
        try
        {
            ListeningStatsData updated = _statsRepository!.Update(updateStats);
            DisplayHistory(ExtractRecentEntries(updated));
        }
        catch (Exception ex) when (IsHistoryUnavailable(ex))
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
            fallbackUpdate(_rawEntries);
            RebuildResolvedEntries();
            ApplyFilterCore();
        }
    }

    private void UpdateHistory(Action<List<RecentTrackEntry>> update)
    {
        try
        {
            DisplayHistory(_repository!.Update(update));
        }
        catch (Exception ex) when (IsHistoryUnavailable(ex))
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
            update(_rawEntries);
            RebuildResolvedEntries();
            ApplyFilterCore();
        }
    }

    private static List<RecentTrackEntry> ExtractRecentEntries(ListeningStatsData data)
    {
        return data.TrackStats
            .Where(stat => stat.RecentPlayedAt.HasValue)
            .OrderByDescending(stat => stat.RecentPlayedAt!.Value)
            .Select(stat => stat.ToRecentTrackEntry()!)
            .ToList();
    }

    private void DisplayHistory(IReadOnlyList<RecentTrackEntry> loaded)
    {
        _rawEntries.Clear();
        _rawEntries.AddRange(loaded.Take(MaxHistoryCount));

        RebuildResolvedEntries();
        _isLoaded = true;
        _isDirty = false;
        ApplyFilterCore();
    }

    private void RebuildResolvedEntries()
    {
        var trackMap = BuildTrackLookupMap();
        _allEntries.Clear();
        foreach (var entry in _rawEntries.Take(MaxHistoryCount))
        {
            if (trackMap.TryGetValue(entry.TrackId, out var resolvedTrack))
            {
                _allEntries.Add(new RecentTrackItemViewModel(resolvedTrack, entry.PlayedAt));
            }
        }
    }

    private void EnqueueEntry(object? parameter, bool playNext)
    {
        var track = ExtractTrack(parameter);
        if (track == null)
        {
            return;
        }

        if (EnqueueRequested != null)
        {
            EnqueueRequested.Invoke(new[] { track }, playNext);
        }
        else
        {
            _audioService.EnqueueTracks(new[] { track }, playNext);
        }
    }

    private void ApplyFilter()
    {
        RunOnUiThread(ApplyFilterCore);
    }

    private void ApplyFilterCore()
    {
        if (_disposed)
        {
            return;
        }

        IEnumerable<RecentTrackItemViewModel> query = _allEntries;

        if (!string.IsNullOrWhiteSpace(_searchKeyword))
        {
            string keyword = _searchKeyword.Trim();
            query = query.Where(e =>
                (!string.IsNullOrEmpty(e.Title) && e.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(e.Artist) && e.Artist.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(e.Album) && e.Album.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
        }

        var filtered = query.ToList();

        FilteredEntries.Clear();
        RecentTracks.Clear();
        RecentTrackItemViewModel? nextSelected = null;
        foreach (var entry in filtered)
        {
            FilteredEntries.Add(entry);
            RecentTracks.Add(entry.Track);

            if (_selectedEntry != null)
            {
                if (ReferenceEquals(entry, _selectedEntry) ||
                    (nextSelected == null && entry.TrackId == _selectedEntry.TrackId))
                {
                    nextSelected = entry;
                }
            }
        }

        if (!ReferenceEquals(_selectedEntry, nextSelected))
        {
            SelectedEntry = nextSelected;
        }

        SummaryText = string.Format(CultureInfo.InvariantCulture, "最近再生した {0:N0} 曲", filtered.Count);
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasHistory));
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnAudioTrackChanged(Track? track)
    {
        if (track != null)
        {
            RecordTrack(track);
        }
    }

    private void OnLibraryTracksChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_isActiveView)
        {
            _isDirty = true;
            return;
        }

        ScheduleLibrarySync();
    }

    private void OnLibrarySynced(LibrarySyncResult result)
    {
        if (result.UpdatedCount > 0)
        {
            if (!_isActiveView)
            {
                _isDirty = true;
                return;
            }

            SyncAllEntriesWithLibrary();
            ApplyFilter();
        }
    }

    private void OnListeningStatsReset()
    {
        if (_disposed)
        {
            return;
        }

        LoadHistory();
    }

    private void ScheduleLibrarySync()
    {
        if (_disposed || _rawEntries.Count == 0)
        {
            return;
        }

        Dispatcher? dispatcher = !Thread.CurrentThread.IsThreadPoolThread
            && Thread.CurrentThread.GetApartmentState() == ApartmentState.STA
            ? Dispatcher.FromThread(Thread.CurrentThread)
            : null;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            SyncAllEntriesWithLibrary();
            return;
        }

        // 同一フレーム内の連続的な追加・削除を1回の同期へコアレッシングする（O(N×M) 防止）
        if (Interlocked.Exchange(ref _isLibrarySyncPending, 1) == 0)
        {
            dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                Interlocked.Exchange(ref _isLibrarySyncPending, 0);
                if (!_disposed)
                {
                    if (_isActiveView)
                    {
                        _isDirty = false;
                        SyncAllEntriesWithLibrary();
                    }
                    else
                    {
                        _isDirty = true;
                    }
                }
            }));
        }
    }

    private void SyncAllEntriesWithLibrary()
    {
        if (_disposed || _rawEntries.Count == 0)
        {
            return;
        }

        int previousCount = _allEntries.Count;
        var previousTracks = _allEntries.Select(e => e.Track).ToList();
        RebuildResolvedEntries();

        bool updated = previousCount != _allEntries.Count;
        if (!updated)
        {
            for (int i = 0; i < _allEntries.Count; i++)
            {
                if (!ReferenceEquals(previousTracks[i], _allEntries[i].Track))
                {
                    updated = true;
                    break;
                }
            }
        }

        if (updated)
        {
            ApplyFilterCore();
        }
    }

    private Dictionary<TrackId, Track> BuildTrackLookupMap()
    {
        var map = new Dictionary<TrackId, Track>(_libraryViewModel.Tracks.Count + _knownTracks.Count);

        // 1. ライブラリ上の最新トラックインスタンスを最優先で登録
        foreach (var track in _libraryViewModel.Tracks)
        {
            if (track != null && track.Id.Value != Guid.Empty)
            {
                map[track.Id] = track;
            }
        }

        // 2. ライブラリ未ロード時に備え、ITrackRepository からも未解決分を補完
        if (_trackRepository != null && _rawEntries.Any(e => !map.ContainsKey(e.TrackId)))
        {
            try
            {
                var persistedTracks = _trackRepository.GetAllAsync().GetAwaiter().GetResult();
                if (persistedTracks != null)
                {
                    foreach (var track in persistedTracks)
                    {
                        if (track != null && track.Id.Value != Guid.Empty)
                        {
                            map.TryAdd(track.Id, track);
                        }
                    }
                }
            }
            catch (Exception ex) when (IsHistoryUnavailable(ex))
            {
                System.Diagnostics.Trace.TraceWarning(ex.Message);
            }
        }

        // 3. 当該セッション内で再生されたトラックのフォールバックキャッシュ
        foreach (var kvp in _knownTracks)
        {
            map.TryAdd(kvp.Key, kvp.Value);
        }

        return map;
    }

    private Track? FindLibraryTrack(TrackId trackId)
    {
        return _libraryViewModel.Tracks.FirstOrDefault(t => t.Id == trackId);
    }

    private static Track? ExtractTrack(object? parameter)
    {
        return parameter switch
        {
            RecentTrackItemViewModel entry => entry.Track,
            Track track => track,
            _ => null,
        };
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
            _audioService.TrackChanged -= OnAudioTrackChanged;
            _libraryViewModel.Tracks.CollectionChanged -= OnLibraryTracksChanged;
            _libraryViewModel.LibrarySynced -= OnLibrarySynced;
            if (_listeningStatsService != null)
            {
                _listeningStatsService.StatsReset -= OnListeningStatsReset;
            }
        }
    }
}
