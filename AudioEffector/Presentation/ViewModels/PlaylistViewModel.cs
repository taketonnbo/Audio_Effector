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
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Domain.Services;
using AudioEffector.Presentation.Collections;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Views;
using Microsoft.Extensions.DependencyInjection;
using NLog;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// プレイリストの作成、一覧表示、楽曲の追加・削除・再生を担当するViewModel
/// </summary>
public sealed class PlaylistViewModel : ViewModelBase, IDisposable, IHandle<PlaylistUpdatedEvent>
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly PlaylistApplicationService _playlistService;
    private readonly LibraryApplicationService _libraryService;
    private readonly AudioApplicationService _audioApplicationService;
    private readonly IEventBus _eventBus;
    private readonly IDialogService _dialogService;
    private readonly IToastService? _toastService;
    private readonly IUiDispatcher? _uiDispatcher;
    private readonly IUndoRedoService? _undoRedoService;
    private readonly bool _hasExplicitDialogService;
    private readonly object _playlistsLoadLock = new();
    private readonly ConcurrentDictionary<PlaylistId, byte> _deletingPlaylistIds = new();
    private readonly ConcurrentDictionary<PlaylistId, int> _selfUpdatingPlaylistIds = new();
    private readonly Dictionary<PlaylistId, PlaylistItemViewModel> _playlistItemsById = new();
    private readonly BulkObservableCollection<PlaylistItemViewModel> _filteredPlaylists = new();
    private readonly BulkObservableCollection<AllSongsTrackItem> _displayPlaylistTracks = new();
    private CancellationTokenSource? _trackLoadCancellation;
    private long _trackLoadVersion;
    private UserPlaylist? _selectedPlaylist;
    private PlaylistItemViewModel? _selectedPlaylistItem;
    private Track? _selectedTrack;
    private AllSongsTrackItem? _selectedTrackItem;
    private string _currentPlaylistName = string.Empty;
    private string _playlistSearchKeyword = string.Empty;
    private string _selectedPlaylistSortOption = "UpdatedAt";
    private AllSongsSortOption _selectedPlaylistSortOptionItem;
    private bool _isPlaylistSortAscending;
    private string _trackSearchKeyword = string.Empty;
    private string _playlistCountSummaryText = "0 件のプレイリスト";
    private string _selectedPlaylistSummaryText = string.Empty;
    private bool _hasLoadError;
    private string? _lastErrorMessage;
    private Task? _playlistsLoadTask;
    private volatile bool _isPlaylistsLoaded;
    private bool _pendingInitialSelection;
    private bool _suppressFilteredPlaylistsRefresh;
    private bool _suppressDisplayTracksRefresh;
    private bool _isReloadingPlaylists;
    private bool _disposed;

    /// <summary>
    /// 共有 <see cref="TrackItemViewModel"/> を解決するリゾルバ（通常は <see cref="LibraryViewModel.GetOrCreateTrackItem"/>）
    /// </summary>
    public Func<Track, TrackItemViewModel>? TrackItemResolver { get; set; }

    /// <summary>
    /// ユーザーが作成したプレイリストのコレクション
    /// </summary>
    public ObservableCollection<UserPlaylist> UserPlaylists { get; } = [];

    /// <summary>
    /// 検索・ソート適用後の表示用プレイリスト一覧（左ペイン用）
    /// </summary>
    public ObservableCollection<PlaylistItemViewModel> FilteredPlaylists => _filteredPlaylists;

    /// <summary>
    /// 指定されたプレイリストエンティティに対応する共有 <see cref="PlaylistItemViewModel"/> を取得または生成します
    /// </summary>
    /// <param name="playlist">対象のプレイリストエンティティ</param>
    /// <returns>共有 <see cref="PlaylistItemViewModel"/></returns>
    public PlaylistItemViewModel GetOrCreatePlaylistItem(UserPlaylist playlist)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        if (_playlistItemsById.TryGetValue(playlist.Id, out var existing))
        {
            if (ReferenceEquals(existing.Model, playlist))
            {
                return existing;
            }

            var replacement = new PlaylistItemViewModel(playlist);
            replacement.UpdateThumbnailTrackPaths(existing.ThumbnailTrackPaths);
            _playlistItemsById[playlist.Id] = replacement;
            return replacement;
        }

        var created = new PlaylistItemViewModel(playlist);
        _playlistItemsById[playlist.Id] = created;
        return created;
    }

    /// <summary>
    /// コマンドパラメータ等から <see cref="UserPlaylist"/> エンティティを取り出します
    /// </summary>
    /// <param name="parameter"><see cref="UserPlaylist"/> または <see cref="PlaylistItemViewModel"/></param>
    /// <returns>解決された <see cref="UserPlaylist"/>、解決できない場合は null</returns>
    public static UserPlaylist? UnwrapPlaylist(object? parameter) => parameter switch
    {
        UserPlaylist playlist => playlist,
        PlaylistItemViewModel item => item.Model,
        _ => null,
    };

    private TrackItemViewModel ResolveTrackItem(Track track) =>
        TrackItemResolver?.Invoke(track) ?? new TrackItemViewModel(track);

    /// <summary>
    /// 現在表示しているプレイリストの楽曲コレクション
    /// </summary>
    public ObservableCollection<Track> PlaylistTracks { get; } = [];

    /// <summary>
    /// 検索フィルタおよび1始まりの連番を付与した表示用プレイリスト楽曲行コレクション（右ペイン用）
    /// </summary>
    public ObservableCollection<AllSongsTrackItem> DisplayPlaylistTracks => _displayPlaylistTracks;

    /// <summary>
    /// プレイリスト一覧のソート選択肢
    /// </summary>
    public IReadOnlyList<AllSongsSortOption> PlaylistSortOptions { get; } =
    [
        new("UpdatedAt", "更新日順"),
        new("Name", "名前順"),
        new("TrackCount", "曲数順"),
    ];

    /// <summary>
    /// 選択中のプレイリスト
    /// </summary>
    public UserPlaylist? SelectedPlaylist
    {
        get => _selectedPlaylist;
        set
        {
            if (_isReloadingPlaylists)
            {
                return;
            }

            _ = SelectPlaylistAsync(value);
        }
    }

    /// <summary>
    /// 選択中のプレイリスト表示用 ViewModel（左ペイン ListBox の SelectedItem バインド用）
    /// </summary>
    public PlaylistItemViewModel? SelectedPlaylistItem
    {
        get => _selectedPlaylistItem;
        set
        {
            if (_isReloadingPlaylists)
            {
                return;
            }

            _ = SelectPlaylistAsync(value?.Model);
        }
    }

    /// <summary>
    /// プレイリストが選択中かどうか
    /// </summary>
    public bool HasSelectedPlaylist => _selectedPlaylist != null;

    /// <summary>
    /// 現在表示中のプレイリスト
    /// </summary>
    public UserPlaylist? CurrentViewingPlaylist => SelectedPlaylist;

    /// <summary>
    /// 現在表示中のプレイリスト表示用 ViewModel
    /// </summary>
    public PlaylistItemViewModel? CurrentViewingPlaylistItem => SelectedPlaylistItem;

    /// <summary>
    /// 選択中のトラック
    /// </summary>
    public Track? SelectedTrack
    {
        get => _selectedTrack;
        set
        {
            if (SetProperty(ref _selectedTrack, value))
            {
                var matched = value != null
                    ? DisplayPlaylistTracks.FirstOrDefault(r => ReferenceEquals(r.Model, value))
                    : null;
                if (!Equals(_selectedTrackItem, matched))
                {
                    _selectedTrackItem = matched;
                    OnPropertyChanged(nameof(SelectedTrackItem));
                }
            }
        }
    }

    /// <summary>
    /// 選択中のプレイリスト楽曲表示行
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
    /// 現在表示しているプレイリスト名
    /// </summary>
    public string CurrentPlaylistName
    {
        get => _currentPlaylistName;
        private set => SetProperty(ref _currentPlaylistName, value);
    }

    /// <summary>
    /// 左ペイン：プレイリスト検索キーワード
    /// </summary>
    public string PlaylistSearchKeyword
    {
        get => _playlistSearchKeyword;
        set
        {
            if (SetProperty(ref _playlistSearchKeyword, value ?? string.Empty))
            {
                RefreshFilteredPlaylists();
            }
        }
    }

    /// <summary>
    /// 左ペイン：選択中のプレイリストソート基準キー（UpdatedAt / Name / TrackCount）
    /// </summary>
    public string SelectedPlaylistSortOption
    {
        get => _selectedPlaylistSortOption;
        set
        {
            var normalized = value ?? "UpdatedAt";
            if (SetProperty(ref _selectedPlaylistSortOption, normalized))
            {
                var matched = PlaylistSortOptions.FirstOrDefault(o => string.Equals(o.Key, normalized, StringComparison.Ordinal))
                    ?? PlaylistSortOptions[0];
                if (!Equals(_selectedPlaylistSortOptionItem, matched))
                {
                    _selectedPlaylistSortOptionItem = matched;
                    OnPropertyChanged(nameof(SelectedPlaylistSortOptionItem));
                }

                RefreshFilteredPlaylists();
            }
        }
    }

    /// <summary>
    /// 左ペイン：選択中のプレイリストソート選択肢（ComboBox バインド用）
    /// </summary>
    public AllSongsSortOption SelectedPlaylistSortOptionItem
    {
        get => _selectedPlaylistSortOptionItem;
        set
        {
            var next = value ?? PlaylistSortOptions[0];
            if (SetProperty(ref _selectedPlaylistSortOptionItem, next))
            {
                if (!string.Equals(_selectedPlaylistSortOption, next.Key, StringComparison.Ordinal))
                {
                    _selectedPlaylistSortOption = next.Key;
                    OnPropertyChanged(nameof(SelectedPlaylistSortOption));
                }

                RefreshFilteredPlaylists();
            }
        }
    }

    /// <summary>
    /// 左ペイン：プレイリストソートが昇順かどうか
    /// </summary>
    public bool IsPlaylistSortAscending
    {
        get => _isPlaylistSortAscending;
        set
        {
            if (SetProperty(ref _isPlaylistSortAscending, value))
            {
                RefreshFilteredPlaylists();
            }
        }
    }

    /// <summary>
    /// 右ペイン：選択中プレイリスト内の楽曲検索キーワード
    /// </summary>
    public string TrackSearchKeyword
    {
        get => _trackSearchKeyword;
        set
        {
            if (SetProperty(ref _trackSearchKeyword, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(CanReorderTracks));
                OnPropertyChanged(nameof(ReorderHandleToolTip));
                RefreshDisplayPlaylistTracks();
            }
        }
    }

    /// <summary>
    /// 左ペインフッターの総プレイリスト数サマリー
    /// </summary>
    public string PlaylistCountSummaryText
    {
        get => _playlistCountSummaryText;
        private set => SetProperty(ref _playlistCountSummaryText, value);
    }

    /// <summary>
    /// 右ペインHeroヘッダーの曲数・総再生時間・最終更新日時サマリー
    /// </summary>
    public string SelectedPlaylistSummaryText
    {
        get => _selectedPlaylistSummaryText;
        private set => SetProperty(ref _selectedPlaylistSummaryText, value);
    }

    /// <summary>プレイリスト自体が 0 件かどうか</summary>
    public bool HasNoPlaylists => UserPlaylists.Count == 0;

    /// <summary>左ペインの表示中プレイリスト一覧が空かどうか</summary>
    public bool IsPlaylistListEmpty => FilteredPlaylists.Count == 0;

    /// <summary>左ペイン空状態の見出し</summary>
    public string PlaylistListEmptyTitle => HasNoPlaylists
        ? "プレイリストがありません"
        : "該当するプレイリストがありません";

    /// <summary>左ペイン空状態の補足テキスト</summary>
    public string PlaylistListEmptySubtitle => HasNoPlaylists
        ? "「＋ 新規プレイリスト作成」から作成できます"
        : "検索キーワードを変更またはクリアしてください";

    /// <summary>選択中プレイリストの楽曲自体が 0 件かどうか</summary>
    public bool HasNoTracksInPlaylist => PlaylistTracks.Count == 0;

    /// <summary>右ペインの表示中楽曲一覧が空かどうか</summary>
    public bool IsTrackListEmpty => DisplayPlaylistTracks.Count == 0;

    /// <summary>右ペイン楽曲空状態の見出し</summary>
    public string TrackListEmptyTitle => HasNoTracksInPlaylist
        ? "このプレイリストに楽曲がありません"
        : "条件に一致する楽曲がありません";

    /// <summary>右ペイン楽曲空状態の補足テキスト</summary>
    public string TrackListEmptySubtitle => HasNoTracksInPlaylist
        ? "全曲一覧やアルバム画面の右クリックメニューから追加できます"
        : "検索キーワードを変更またはクリアしてください";

    /// <summary>
    /// 現在の表示状態でドラッグ＆ドロップによる曲順並び替えが可能かどうか（検索フィルタ中は誤操作防止のため無効）
    /// </summary>
    public bool CanReorderTracks => SelectedPlaylist != null
        && string.IsNullOrWhiteSpace(_trackSearchKeyword)
        && PlaylistTracks.Count > 1;

    /// <summary>
    /// ドラッグハンドルのツールチップ案内テキスト
    /// </summary>
    public string ReorderHandleToolTip => !string.IsNullOrWhiteSpace(_trackSearchKeyword)
        ? "検索フィルタ中は曲順を並び替えできません"
        : PlaylistTracks.Count <= 1
            ? "2 曲以上で曲順を並び替えできます"
            : "ドラッグして曲順を並び替え";

    /// <summary>
    /// 直近のプレイリスト読み込みが失敗したかどうか
    /// </summary>
    public bool HasLoadError
    {
        get => _hasLoadError;
        private set => SetProperty(ref _hasLoadError, value);
    }

    /// <summary>
    /// 直近の読み込み・保存で発生したエラーメッセージ（正常時はnull）
    /// </summary>
    public string? LastErrorMessage
    {
        get => _lastErrorMessage;
        private set => SetProperty(ref _lastErrorMessage, value);
    }

    /// <summary>プレイリストを作成するコマンド</summary>
    public ICommand CreatePlaylistCommand { get; }

    /// <summary>プレイリストを削除するコマンド</summary>
    public ICommand DeletePlaylistCommand { get; }

    /// <summary>プレイリストを再生するコマンド</summary>
    public ICommand PlayPlaylistCommand { get; }

    /// <summary>プレイリストをシャッフル再生するコマンド</summary>
    public ICommand ShufflePlayPlaylistCommand { get; }

    /// <summary>プレイリスト名を変更するコマンド</summary>
    public ICommand RenamePlaylistCommand { get; }

    /// <summary>表示中の一覧から楽曲を削除するコマンド</summary>
    public ICommand RemoveFromPlaylistCommand { get; }

    /// <summary>プレイリストの楽曲一覧を表示するコマンド</summary>
    public ICommand ShowPlaylistCommand { get; }

    /// <summary>プレイリスト選択画面を表示するコマンド</summary>
    public ICommand ShowPlaylistSelectorCommand { get; }

    /// <summary>楽曲追加先プレイリストを選択するコマンド</summary>
    public ICommand ShowAddToPlaylistDialogCommand { get; }

    /// <summary>選択中の楽曲をプレイリストへ追加するコマンド</summary>
    public ICommand AddSelectedToPlaylistCommand { get; }

    /// <summary>アルバムをプレイリストへ追加するコマンド</summary>
    public ICommand ShowAddAlbumToPlaylistDialogCommand { get; }

    /// <summary>左ペインのプレイリスト検索キーワードをクリアするコマンド</summary>
    public ICommand ClearPlaylistSearchCommand { get; }

    /// <summary>左ペインのプレイリストソート昇降順を切り替えるコマンド</summary>
    public ICommand TogglePlaylistSortDirectionCommand { get; }

    /// <summary>右ペインのプレイリスト内楽曲検索キーワードをクリアするコマンド</summary>
    public ICommand ClearTrackSearchCommand { get; }

    /// <summary>選択中プレイリストの指定楽曲をプレイリストコンテキストで再生するコマンド</summary>
    public ICommand PlayTrackFromPlaylistCommand { get; }

    /// <summary>選択中プレイリスト内の曲順を並び替えるコマンド（(int OldIndex, int NewIndex)）</summary>
    public ICommand ReorderTrackCommand { get; }

    /// <summary>
    /// プレイリスト画面内の操作によって画面遷移が必要になったことを通知します。
    /// </summary>
    public event Action<ViewType>? ViewRequested;

    /// <summary>
    /// プレイリスト再生開始時に再生リスト表示の更新を要求します。
    /// </summary>
    public event Action<IReadOnlyList<Track>, string, string>? PlaybackRequested;

    /// <summary>
    /// プレイリストViewModelを初期化します。
    /// </summary>
    /// <param name="playlistService">プレイリストアプリケーションサービス</param>
    /// <param name="libraryService">ライブラリアプリケーションサービス</param>
    /// <param name="audioService">既存再生サービス</param>
    /// <param name="eventBus">イベントバス</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="audioApplicationService">再生・キュー操作アプリケーションサービス（任意）</param>
    /// <param name="uiDispatcher">UI スレッドディスパッチャー（任意）</param>
    /// <param name="undoRedoService">共通 Undo / Redo 履歴サービス（任意）</param>
    public PlaylistViewModel(
        PlaylistApplicationService playlistService,
        LibraryApplicationService libraryService,
        IAudioService audioService,
        IEventBus eventBus,
        IDialogService? dialogService = null,
        IToastService? toastService = null,
        AudioApplicationService? audioApplicationService = null,
        IUiDispatcher? uiDispatcher = null,
        IUndoRedoService? undoRedoService = null)
    {
        _playlistService = playlistService ?? throw new ArgumentNullException(nameof(playlistService));
        _libraryService = libraryService ?? throw new ArgumentNullException(nameof(libraryService));
        ArgumentNullException.ThrowIfNull(audioService);
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _audioApplicationService = audioApplicationService ?? AudioApplicationServiceFactory.CreateForAudioService(audioService, _eventBus);
        _hasExplicitDialogService = dialogService != null;
        _dialogService = dialogService ?? new DialogService();
        _toastService = toastService ?? App.ServiceProvider?.GetService<IToastService>();
        _uiDispatcher = uiDispatcher ?? App.ServiceProvider?.GetService<IUiDispatcher>();
        _undoRedoService = undoRedoService ?? App.ServiceProvider?.GetService<IUndoRedoService>();
        _selectedPlaylistSortOptionItem = PlaylistSortOptions[0];

        CreatePlaylistCommand = new RelayCommand(CreatePlaylist);
        DeletePlaylistCommand = new RelayCommand(parameter => _ = DeletePlaylistAsync(parameter));
        PlayPlaylistCommand = new RelayCommand(parameter => _ = PlayPlaylistAsync(UnwrapPlaylist(parameter), shuffle: false));
        ShufflePlayPlaylistCommand = new RelayCommand(parameter => _ = PlayPlaylistAsync(UnwrapPlaylist(parameter), shuffle: true));
        RenamePlaylistCommand = new RelayCommand(RenamePlaylist);
        RemoveFromPlaylistCommand = new RelayCommand(parameter => _ = RemoveTrackAsync(LibraryViewModel.UnwrapTrack(parameter)));
        ShowPlaylistCommand = new RelayCommand(parameter =>
        {
            var playlist = UnwrapPlaylist(parameter);
            if (playlist != null)
            {
                ViewRequested?.Invoke(ViewType.Playlists);
                _ = SelectPlaylistAsync(playlist);
            }
        });
        ShowPlaylistSelectorCommand = new RelayCommand(_ =>
        {
            ViewRequested?.Invoke(ViewType.Playlists);
        });
        ClearPlaylistSearchCommand = new RelayCommand(_ => PlaylistSearchKeyword = string.Empty);
        TogglePlaylistSortDirectionCommand = new RelayCommand(_ => IsPlaylistSortAscending = !IsPlaylistSortAscending);
        ClearTrackSearchCommand = new RelayCommand(_ => TrackSearchKeyword = string.Empty);
        PlayTrackFromPlaylistCommand = new RelayCommand(
            PlayTrackFromCurrentPlaylist,
            parameter => LibraryViewModel.UnwrapTrack(parameter) is { IsAvailable: true });
        ReorderTrackCommand = new RelayCommand(
            parameter =>
            {
                if (parameter is ValueTuple<int, int> move)
                {
                    _ = ReorderTrackAsync(move.Item1, move.Item2);
                }
            },
            _ => CanReorderTracks);
        ShowAddToPlaylistDialogCommand = new RelayCommand(
            parameter =>
            {
                var track = LibraryViewModel.UnwrapTrack(parameter);
                if (track != null)
                {
                    ShowAddTracksDialog([track]);
                }
            },
            parameter => LibraryViewModel.UnwrapTrack(parameter) is not null);
        AddSelectedToPlaylistCommand = new RelayCommand(AddSelectedTracksToPlaylist, CanAddSelectedTracksToPlaylist);
        ShowAddAlbumToPlaylistDialogCommand = new RelayCommand(
            parameter =>
            {
                var album = LibraryViewModel.UnwrapAlbum(parameter);
                if (album != null && album.Tracks.Count > 0)
                {
                    ShowAddTracksDialog(album.Tracks);
                }
            },
            parameter => LibraryViewModel.UnwrapAlbum(parameter) is { Tracks.Count: > 0 });

        UserPlaylists.CollectionChanged += OnUserPlaylistsCollectionChanged;
        PlaylistTracks.CollectionChanged += OnPlaylistTracksCollectionChanged;
        _eventBus.Subscribe<PlaylistUpdatedEvent>(HandleAsync);
    }

    /// <summary>
    /// 永続化済みプレイリスト一覧の初回読み込みが完了しているかどうか
    /// </summary>
    public bool IsPlaylistsLoaded => _isPlaylistsLoaded;

    /// <summary>
    /// 永続化済みプレイリストが未読み込みの場合に同期読み込みを 1 回だけ実行します。
    /// </summary>
    public void EnsurePlaylistsLoaded()
    {
        if (_disposed || _isPlaylistsLoaded)
        {
            return;
        }

        LoadPlaylists();
    }

    /// <summary>
    /// 永続化済みプレイリストが未読み込みの場合にバックグラウンドで非同期読み込みを 1 回だけ実行します。
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>読み込み完了タスク</returns>
    public Task EnsurePlaylistsLoadedAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || _isPlaylistsLoaded)
        {
            return Task.CompletedTask;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        Task loadTask;
        lock (_playlistsLoadLock)
        {
            if (_disposed || _isPlaylistsLoaded)
            {
                return Task.CompletedTask;
            }

            if (_playlistsLoadTask == null || _playlistsLoadTask.IsCompleted)
            {
                _playlistsLoadTask = LoadPlaylistsCoreAsync();
            }

            loadTask = _playlistsLoadTask;
        }

        return cancellationToken.CanBeCanceled
            ? loadTask.WaitAsync(cancellationToken)
            : loadTask;
    }

    private async Task LoadPlaylistsCoreAsync()
    {
        try
        {
            Result<List<UserPlaylist>> loadResult = await LoadPlaylistsResultAsync(CancellationToken.None).ConfigureAwait(false);

            if (_disposed)
            {
                return;
            }

            ApplyLoadedPlaylists(loadResult, onlyIfNotLoaded: true);
        }
        finally
        {
            lock (_playlistsLoadLock)
            {
                _playlistsLoadTask = null;
            }
        }
    }

    private async Task<Result<List<UserPlaylist>>> LoadPlaylistsResultAsync(CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<UserPlaylist> playlists = await _playlistService
                .GetAllPlaylistsAsync(cancellationToken)
                .ConfigureAwait(false);
            return Result.Success(playlists.ToList());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "プレイリスト一覧の読み込みに失敗しました。");
            return Result.Failure<List<UserPlaylist>>(
                UserFacingErrorMessageResolver.ResolveErrorMessage(ex, "プレイリストの読み込みに失敗しました"));
        }
    }

    /// <summary>
    /// 永続化リポジトリからプレイリスト一覧をバックグラウンド非同期で強制再読み込みします
    /// 読み込みに失敗した場合はエラー状態を記録し、表示中の一覧を破壊しません
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>再読み込み完了タスク</returns>
    public async Task ReloadPlaylistsFromRepositoryAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        Result<List<UserPlaylist>> loadResult = await LoadPlaylistsResultAsync(cancellationToken).ConfigureAwait(false);
        if (_disposed)
        {
            return;
        }

        ApplyLoadedPlaylists(loadResult, onlyIfNotLoaded: false);
    }

    /// <summary>
    /// 外部更新（MCP サーバからの IPC 通知等）を受けて永続化リポジトリからプレイリスト一覧および選択中プレイリスト詳細を非同期で最新化します。
    /// 現在の左ペイン検索・ソート条件および右ペイン楽曲検索キーワードを維持し、選択中プレイリストが削除されていた場合は安全に選択解除します。
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>再同期完了タスク</returns>
    public async Task SyncPlaylistsFromRepositoryAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        PlaylistId? selectedPlaylistIdBeforeReload = null;
        RunOnUiThread(() =>
        {
            selectedPlaylistIdBeforeReload = _selectedPlaylist?.Id;
        });

        await ReloadPlaylistsFromRepositoryAsync(cancellationToken).ConfigureAwait(false);
        if (_disposed || HasLoadError || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        Task? selectionSyncTask = null;
        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            PlaylistId? targetPlaylistId = selectedPlaylistIdBeforeReload ?? _selectedPlaylist?.Id;
            if (!targetPlaylistId.HasValue)
            {
                return;
            }

            UserPlaylist? matched = UserPlaylists.FirstOrDefault(p => p.Id == targetPlaylistId.Value);
            if (matched != null)
            {
                selectionSyncTask = ReloadSelectedPlaylistPreservingSearchAsync(matched);
            }
            else
            {
                selectionSyncTask = SelectPlaylistAsync(null);
            }
        });

        if (selectionSyncTask != null)
        {
            await selectionSyncTask.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 永続化済みプレイリストを読み込みます。
    /// 読み込みに失敗した場合は空データと区別してエラー状態を記録し、表示中の一覧を破壊しません。
    /// </summary>
    public void LoadPlaylists()
    {
        if (_disposed)
        {
            return;
        }

        Result<List<UserPlaylist>> loadResult = LoadPlaylistsResultAsync(CancellationToken.None).GetAwaiter().GetResult();
        ApplyLoadedPlaylists(loadResult, onlyIfNotLoaded: false);
    }

    private void ApplyLoadedPlaylists(Result<List<UserPlaylist>> loadResult, bool onlyIfNotLoaded)
    {
        if (_disposed || (onlyIfNotLoaded && _isPlaylistsLoaded))
        {
            return;
        }

        if (loadResult.IsFailure || loadResult.Value is null)
        {
            RunOnUiThread(() =>
            {
                if (_disposed || (onlyIfNotLoaded && _isPlaylistsLoaded))
                {
                    return;
                }

                HasLoadError = true;
                LastErrorMessage = loadResult.ErrorMessage;
            });
            return;
        }

        var loadedPlaylists = loadResult.Value;
        Dictionary<TrackId, string>? trackPathsById = null;
        if (loadedPlaylists.Any(p => p.TrackIds.Count > 0))
        {
            trackPathsById = BuildTrackPathLookupSafe();
        }

        RunOnUiThread(() =>
        {
            if (_disposed || (onlyIfNotLoaded && _isPlaylistsLoaded))
            {
                return;
            }

            HasLoadError = false;
            LastErrorMessage = null;
            _isReloadingPlaylists = true;
            try
            {
                _suppressFilteredPlaylistsRefresh = true;
                try
                {
                    UserPlaylists.Clear();
                    foreach (var playlist in loadedPlaylists)
                    {
                        UpdatePlaylistThumbnails(playlist, trackPathsById);
                        UserPlaylists.Add(playlist);
                    }
                }
                finally
                {
                    _suppressFilteredPlaylistsRefresh = false;
                }

                _isPlaylistsLoaded = true;
                PruneStalePlaylistItems();
                RefreshFilteredPlaylists();
            }
            finally
            {
                _isReloadingPlaylists = false;
            }

            if (_pendingInitialSelection && _selectedPlaylist == null && FilteredPlaylists.Count > 0)
            {
                _pendingInitialSelection = false;
                _ = SelectPlaylistAsync(FilteredPlaylists[0].Model);
            }
        });
    }

    /// <summary>
    /// 対象プレイリストを選択し、所属トラックを読み込みます。
    /// </summary>
    /// <param name="playlist">選択するプレイリスト。選択解除時はnull</param>
    /// <returns>トラック読み込み処理</returns>
    public Task SelectPlaylistAsync(UserPlaylist? playlist)
    {
        return SelectPlaylistCoreAsync(playlist, preserveSearchKeyword: false);
    }

    /// <summary>
    /// 選択中プレイリストの検索キーワードを維持したまま最新のプレイリスト定義・楽曲一覧を再読み込みします
    /// </summary>
    /// <param name="playlist">最新化されたプレイリスト</param>
    /// <returns>トラック読み込み処理</returns>
    internal Task ReloadSelectedPlaylistPreservingSearchAsync(UserPlaylist playlist)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        return SelectPlaylistCoreAsync(playlist, preserveSearchKeyword: true);
    }

    private Task SelectPlaylistCoreAsync(UserPlaylist? playlist, bool preserveSearchKeyword)
    {
        if (!preserveSearchKeyword && ReferenceEquals(_selectedPlaylist, playlist))
        {
            return playlist == null ? Task.CompletedTask : LoadPlaylistTracksAsync(playlist);
        }

        _selectedPlaylist = playlist;
        OnPropertyChanged(nameof(SelectedPlaylist));
        _selectedPlaylistItem = playlist != null ? GetOrCreatePlaylistItem(playlist) : null;
        OnPropertyChanged(nameof(SelectedPlaylistItem));
        OnPropertyChanged(nameof(CurrentViewingPlaylist));
        OnPropertyChanged(nameof(CurrentViewingPlaylistItem));
        OnPropertyChanged(nameof(HasSelectedPlaylist));
        CurrentPlaylistName = playlist?.Name ?? string.Empty;
        if (!preserveSearchKeyword && !string.IsNullOrEmpty(_trackSearchKeyword))
        {
            _trackSearchKeyword = string.Empty;
            OnPropertyChanged(nameof(TrackSearchKeyword));
            OnPropertyChanged(nameof(CanReorderTracks));
            OnPropertyChanged(nameof(ReorderHandleToolTip));
        }

        if (playlist == null)
        {
            CancelPendingTrackLoad();
            RunOnUiThread(() =>
            {
                _suppressDisplayTracksRefresh = true;
                try
                {
                    PlaylistTracks.Clear();
                }
                finally
                {
                    _suppressDisplayTracksRefresh = false;
                }

                RefreshDisplayPlaylistTracks();
            });
            return Task.CompletedTask;
        }

        _pendingInitialSelection = false;
        RunOnUiThread(() =>
        {
            _suppressDisplayTracksRefresh = true;
            try
            {
                PlaylistTracks.Clear();
            }
            finally
            {
                _suppressDisplayTracksRefresh = false;
            }

            _displayPlaylistTracks.Clear();
            UpdateSelectedPlaylistSummary(usePlaylistMetadataFallback: true);
        });
        return LoadPlaylistTracksAsync(playlist);
    }

    /// <summary>
    /// 2ペイン画面表示時にプレイリストが未選択であれば先頭プレイリストを自動選択します。
    /// 非同期ロード未完了の場合は完了後に自動選択するよう予約します。
    /// </summary>
    public void EnsureInitialPlaylistSelected()
    {
        if (_disposed || _selectedPlaylist != null)
        {
            return;
        }

        if (FilteredPlaylists.Count > 0)
        {
            _pendingInitialSelection = false;
            _ = SelectPlaylistAsync(FilteredPlaylists[0].Model);
            return;
        }

        if (!_isPlaylistsLoaded)
        {
            _pendingInitialSelection = true;
        }
    }

    /// <summary>
    /// 左ペインの表示用プレイリスト一覧（検索・ソート適用済み）とサマリーを再構築します。
    /// </summary>
    public void RefreshFilteredPlaylists()
    {
        if (_disposed)
        {
            return;
        }

        IEnumerable<UserPlaylist> query = UserPlaylists;
        if (!string.IsNullOrWhiteSpace(_playlistSearchKeyword))
        {
            string keyword = _playlistSearchKeyword.Trim();
            query = query.Where(p => !string.IsNullOrEmpty(p.Name) && p.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        query = _selectedPlaylistSortOption switch
        {
            "Name" => _isPlaylistSortAscending
                ? query.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                : query.OrderByDescending(p => p.Name, StringComparer.OrdinalIgnoreCase),
            "TrackCount" => _isPlaylistSortAscending
                ? query.OrderBy(p => p.TrackCount).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                : query.OrderByDescending(p => p.TrackCount).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
            _ => _isPlaylistSortAscending
                ? query.OrderBy(p => p.UpdatedAt).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                : query.OrderByDescending(p => p.UpdatedAt).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
        };

        var result = query.Select(GetOrCreatePlaylistItem).ToList();
        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            _filteredPlaylists.ReplaceAll(result);
            PlaylistCountSummaryText = string.Format(CultureInfo.InvariantCulture, "全 {0:N0} 件のプレイリスト", UserPlaylists.Count);
            OnPropertyChanged(nameof(HasNoPlaylists));
            OnPropertyChanged(nameof(IsPlaylistListEmpty));
            OnPropertyChanged(nameof(PlaylistListEmptyTitle));
            OnPropertyChanged(nameof(PlaylistListEmptySubtitle));
        });
    }

    /// <summary>
    /// 右ペインの表示用楽曲一覧（検索フィルタ・1始まり連番）およびサマリーを再構築します。
    /// </summary>
    public void RefreshDisplayPlaylistTracks()
    {
        if (_disposed)
        {
            return;
        }

        IEnumerable<Track> query = PlaylistTracks;
        if (!string.IsNullOrWhiteSpace(_trackSearchKeyword))
        {
            string keyword = _trackSearchKeyword.Trim();
            query = query.Where(t =>
                (!string.IsNullOrEmpty(t.Title) && t.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(t.Artist) && t.Artist.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(t.Album) && t.Album.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(t.Genre) && t.Genre.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
        }

        var filtered = query.ToList();
        var rows = new List<AllSongsTrackItem>(filtered.Count);
        AllSongsTrackItem? nextSelectedRow = null;
        for (int i = 0; i < filtered.Count; i++)
        {
            var row = new AllSongsTrackItem(i + 1, ResolveTrackItem(filtered[i]));
            rows.Add(row);
            if (_selectedTrack != null && ReferenceEquals(filtered[i], _selectedTrack))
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

            _displayPlaylistTracks.ReplaceAll(rows);
            if (!Equals(_selectedTrackItem, nextSelectedRow))
            {
                _selectedTrackItem = nextSelectedRow;
                OnPropertyChanged(nameof(SelectedTrackItem));
            }

            UpdateSelectedPlaylistSummary();
            OnPropertyChanged(nameof(HasNoTracksInPlaylist));
            OnPropertyChanged(nameof(IsTrackListEmpty));
            OnPropertyChanged(nameof(TrackListEmptyTitle));
            OnPropertyChanged(nameof(TrackListEmptySubtitle));
            OnPropertyChanged(nameof(CanReorderTracks));
            OnPropertyChanged(nameof(ReorderHandleToolTip));
        });
    }

    /// <summary>
    /// 選択中プレイリスト内の楽曲を指定インデックスへ並び替え、即時永続化とサムネイル再計算を行います（#737）。
    /// </summary>
    /// <param name="oldIndex">移動元の0始まりインデックス</param>
    /// <param name="newIndex">移動先の0始まりインデックス</param>
    /// <returns>並び替えおよび永続化に成功した場合は <see langword="true"/></returns>
    public Task<bool> ReorderTrackAsync(int oldIndex, int newIndex)
    {
        var playlist = SelectedPlaylist;
        if (playlist == null || !string.IsNullOrWhiteSpace(_trackSearchKeyword))
        {
            return Task.FromResult(false);
        }

        if (oldIndex < 0 || oldIndex >= PlaylistTracks.Count ||
            newIndex < 0 || newIndex >= PlaylistTracks.Count ||
            oldIndex == newIndex)
        {
            return Task.FromResult(false);
        }

        var reorderedTracks = new List<Track>(PlaylistTracks);
        Track movedTrack = reorderedTracks[oldIndex];
        reorderedTracks.RemoveAt(oldIndex);
        reorderedTracks.Insert(newIndex, movedTrack);

        int sourceIdIndex;
        int targetIdIndex;
        if (playlist.TrackIds.Count == PlaylistTracks.Count)
        {
            sourceIdIndex = oldIndex;
            targetIdIndex = newIndex;
        }
        else if (playlist.TrackIds.Count > 0)
        {
            // 未解決トラック参照を保持したまま、解決済みトラックの実インデックス同士で並び替える
            Track sourceTrack = PlaylistTracks[oldIndex];
            Track targetTrack = PlaylistTracks[newIndex];
            sourceIdIndex = -1;
            targetIdIndex = -1;
            for (int i = 0; i < playlist.TrackIds.Count; i++)
            {
                if (sourceIdIndex < 0 && playlist.TrackIds[i] == sourceTrack.Id)
                {
                    sourceIdIndex = i;
                }

                if (targetIdIndex < 0 && playlist.TrackIds[i] == targetTrack.Id)
                {
                    targetIdIndex = i;
                }
            }

            if (sourceIdIndex < 0 || targetIdIndex < 0)
            {
                return Task.FromResult(false);
            }
        }
        else
        {
            return Task.FromResult(false);
        }

        return ReorderTrackCoreAsync(playlist, sourceIdIndex, targetIdIndex, reorderedTracks);
    }

    private async Task<bool> ReorderTrackCoreAsync(
        UserPlaylist playlist,
        int sourceIdIndex,
        int targetIdIndex,
        List<Track> reorderedTracks)
    {
        BeginSelfUpdate(playlist.Id);
        try
        {
            PlaylistUpdateResult? updated = await _playlistService
                .ReorderTrackAsync(playlist.Id, sourceIdIndex, targetIdIndex);
            if (updated is null)
            {
                return false;
            }

            if (!ReferenceEquals(playlist, updated.Playlist))
            {
                playlist.ReplaceTracks(updated.Playlist.TrackIds);
            }

            playlist.TouchUpdatedAt(updated.Playlist.UpdatedAt);
            LastErrorMessage = null;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "プレイリスト曲順変更の保存に失敗しました。playlistId={PlaylistId}", playlist.Id);
            ReportPersistenceFailure(UserFacingErrorMessageResolver.ResolveErrorMessage(ex, "プレイリストの保存に失敗しました"));
            return false;
        }
        finally
        {
            EndSelfUpdate(playlist.Id);
        }

        RunOnUiThread(() =>
        {
            ReplaceDisplayedTracks(reorderedTracks);
            UpdatePlaylistThumbnails(playlist, BuildTrackPathLookupFromTracks(reorderedTracks));
            RefreshFilteredPlaylists();
        });

        if (sourceIdIndex != targetIdIndex)
        {
            PlaylistId targetPlaylistId = playlist.Id;
            string playlistName = playlist.Name;
            IReadOnlyList<TrackId> currentIds = playlist.TrackIds;
            TrackId movedTrackId = targetIdIndex >= 0 && targetIdIndex < currentIds.Count
                ? currentIds[targetIdIndex]
                : TrackId.Empty;
            _undoRedoService?.Record(new DelegateUndoableOperation(
                $"「{playlistName}」の曲順変更",
                ct => ReorderWithExpectedTrackCheckAsync(targetPlaylistId, targetIdIndex, sourceIdIndex, movedTrackId, ct),
                ct => ReorderWithExpectedTrackCheckAsync(targetPlaylistId, sourceIdIndex, targetIdIndex, movedTrackId, ct)));
        }

        return true;
    }

    private async Task ExecuteUndoRedoSelfUpdateAsync(
        PlaylistId playlistId,
        Func<CancellationToken, Task> mutation,
        CancellationToken cancellationToken)
    {
        BeginSelfUpdate(playlistId);
        try
        {
            await mutation(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            EndSelfUpdate(playlistId);
        }

        await SyncPlaylistsFromRepositoryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ReorderWithExpectedTrackCheckAsync(
        PlaylistId playlistId,
        int fromIndex,
        int toIndex,
        TrackId expectedTrackId,
        CancellationToken cancellationToken)
    {
        if (expectedTrackId.Value != Guid.Empty)
        {
            IReadOnlyList<UserPlaylist> latestPlaylists = await _playlistService.GetAllPlaylistsAsync(cancellationToken).ConfigureAwait(false);
            UserPlaylist latest = latestPlaylists.FirstOrDefault(p => p.Id == playlistId)
                ?? throw new InvalidOperationException("対象のプレイリストは既に削除または変更されています。");
            if (fromIndex < 0 || fromIndex >= latest.TrackIds.Count || latest.TrackIds[fromIndex] != expectedTrackId)
            {
                throw new InvalidOperationException("プレイリストの収録曲が他の操作で変更されたため、曲順の元に戻す／やり直す操作を中止しました。");
            }
        }

        await ExecuteUndoRedoSelfUpdateAsync(
            playlistId,
            async ct =>
            {
                _ = await _playlistService.ReorderTrackAsync(playlistId, fromIndex, toIndex, ct).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("対象のプレイリストは既に削除または変更されています。");
            },
            cancellationToken).ConfigureAwait(false);
    }

    private void UpdateSelectedPlaylistSummary(bool usePlaylistMetadataFallback = false)
    {
        if (_selectedPlaylist == null)
        {
            SelectedPlaylistSummaryText = string.Empty;
            return;
        }

        int trackCount = usePlaylistMetadataFallback && PlaylistTracks.Count == 0
            ? _selectedPlaylist.TrackCount
            : PlaylistTracks.Count;

        var totalDuration = TimeSpan.Zero;
        foreach (var track in PlaylistTracks)
        {
            totalDuration += track.Duration;
        }

        string durationText = usePlaylistMetadataFallback && PlaylistTracks.Count == 0 && trackCount > 0
            ? "読込中..."
            : TrackDisplayFormatter.FormatTotalDuration(totalDuration);

        string updatedText = _selectedPlaylist.UpdatedAt != default
            ? _selectedPlaylist.UpdatedAt.ToLocalTime().ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture)
            : "-";

        SelectedPlaylistSummaryText = string.Format(
            CultureInfo.InvariantCulture,
            "{0:N0} 曲 • {1} • 更新: {2}",
            trackCount,
            durationText,
            updatedText);
    }

    private void PlayTrackFromCurrentPlaylist(object? parameter)
    {
        _ = PlayTrackFromCurrentPlaylistAsync(parameter);
    }

    private async Task PlayTrackFromCurrentPlaylistAsync(object? parameter)
    {
        var track = LibraryViewModel.UnwrapTrack(parameter);
        if (track is not { IsAvailable: true })
        {
            return;
        }

        var tracks = PlaylistTracks.Where(t => t.IsAvailable).ToList();
        int startIndex = tracks.IndexOf(track);
        if (startIndex < 0)
        {
            tracks.Insert(0, track);
            startIndex = 0;
        }

        await _audioApplicationService.PlayCollectionAsync(
            tracks,
            startTrack: track,
            sourceName: CurrentPlaylistName,
            startTrackIndex: startIndex);
        PlaybackRequested?.Invoke(tracks, CurrentPlaylistName, "プレイリスト");
    }

    private void OnUserPlaylistsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_suppressFilteredPlaylistsRefresh)
        {
            if (e.Action is NotifyCollectionChangedAction.Remove
                or NotifyCollectionChangedAction.Reset
                or NotifyCollectionChangedAction.Replace)
            {
                PruneStalePlaylistItems();
            }

            RefreshFilteredPlaylists();
        }
    }

    private void PruneStalePlaylistItems()
    {
        if (_playlistItemsById.Count == 0)
        {
            return;
        }

        var activeIds = new HashSet<PlaylistId>(UserPlaylists.Count);
        foreach (var playlist in UserPlaylists)
        {
            activeIds.Add(playlist.Id);
        }

        List<PlaylistId>? staleIds = null;
        foreach (var id in _playlistItemsById.Keys)
        {
            if (!activeIds.Contains(id))
            {
                staleIds ??= new List<PlaylistId>();
                staleIds.Add(id);
            }
        }

        if (staleIds != null)
        {
            foreach (var id in staleIds)
            {
                _playlistItemsById.Remove(id);
            }
        }
    }

    private void OnPlaylistTracksCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_suppressDisplayTracksRefresh)
        {
            RefreshDisplayPlaylistTracks();
        }
    }

    /// <summary>
    /// 表示中コレクションから楽曲を取り除きます。
    /// </summary>
    /// <param name="track">削除する楽曲</param>
    public void RemoveDisplayedTrack(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        RunOnUiThread(() =>
        {
            var displayedTrack = PlaylistTracks.FirstOrDefault(item => IsSameDisplayedTrack(item, track));
            if (displayedTrack != null)
            {
                PlaylistTracks.Remove(displayedTrack);
            }
        });
    }

    private static bool IsSameDisplayedTrack(Track item, Track target)
    {
        return ReferenceEquals(item, target) || item.Id == target.Id;
    }

    /// <summary>
    /// プレイリストのトラックを非同期で読み込みます。後から開始した選択を古い結果で上書きしません。
    /// </summary>
    /// <param name="playlist">読み込み対象のプレイリスト</param>
    /// <returns>トラック読み込み処理</returns>
    public async Task LoadPlaylistTracksAsync(UserPlaylist playlist)
    {
        ArgumentNullException.ThrowIfNull(playlist);

        var cancellation = new CancellationTokenSource();
        var previousCancellation = Interlocked.Exchange(ref _trackLoadCancellation, cancellation);
        previousCancellation?.Cancel();
        long loadVersion = Interlocked.Increment(ref _trackLoadVersion);

        try
        {
            var tracks = await ResolveTracksAsync(playlist, cancellation.Token);
            if (cancellation.IsCancellationRequested ||
                loadVersion != Volatile.Read(ref _trackLoadVersion) ||
                !ReferenceEquals(SelectedPlaylist, playlist))
            {
                return;
            }

            RunOnUiThread(() =>
            {
                if (!cancellation.IsCancellationRequested &&
                    loadVersion == Volatile.Read(ref _trackLoadVersion) &&
                    ReferenceEquals(SelectedPlaylist, playlist))
                {
                    ReplaceDisplayedTracks(tracks);
                }
            });
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // 新しい選択が開始されたため、古い読み込み結果を破棄します。
        }
        finally
        {
            Interlocked.CompareExchange(ref _trackLoadCancellation, null, cancellation);
            cancellation.Dispose();
        }
    }

    /// <summary>
    /// プレイリスト更新イベントを処理します。
    /// </summary>
    /// <param name="domainEvent">更新イベント</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>更新処理</returns>
    public Task HandleAsync(PlaylistUpdatedEvent domainEvent, CancellationToken cancellationToken = default)
    {
        if (_deletingPlaylistIds.ContainsKey(domainEvent.Playlist.Id) ||
            (_selfUpdatingPlaylistIds.TryGetValue(domainEvent.Playlist.Id, out int updateCount) && updateCount > 0))
        {
            return Task.CompletedTask;
        }

        if (SelectedPlaylist?.Id == domainEvent.Playlist.Id)
        {
            return SelectPlaylistAsync(domainEvent.Playlist);
        }

        return Task.CompletedTask;
    }

    private void BeginSelfUpdate(PlaylistId playlistId)
    {
        _selfUpdatingPlaylistIds.AddOrUpdate(playlistId, 1, static (_, count) => count + 1);
    }

    private void EndSelfUpdate(PlaylistId playlistId)
    {
        while (_selfUpdatingPlaylistIds.TryGetValue(playlistId, out int current))
        {
            if (current <= 1)
            {
                if (_selfUpdatingPlaylistIds.TryRemove(new KeyValuePair<PlaylistId, int>(playlistId, current)))
                {
                    return;
                }
            }
            else if (_selfUpdatingPlaylistIds.TryUpdate(playlistId, current - 1, current))
            {
                return;
            }
        }
    }

    private Task<IReadOnlyList<Track>> ResolveTracksAsync(UserPlaylist playlist, CancellationToken cancellationToken)
    {
        return _playlistService.GetPlaylistTracksAsync(playlist.Id, playlist, cancellationToken);
    }

    /// <summary>
    /// プレイリスト名の最大文字数
    /// </summary>
    internal const int PlaylistNameMaxLength = UserPlaylist.MaxNameLength;

    private void CreatePlaylist(object? parameter)
    {
        string? name = parameter as string;
        if (string.IsNullOrWhiteSpace(name))
        {
            EnsurePlaylistsLoaded();
            name = _dialogService.ShowInput(
                message: "プレイリスト名を入力してください:",
                title: "新規プレイリスト",
                defaultText: string.Empty,
                maxLength: PlaylistNameMaxLength,
                validator: input => ValidatePlaylistName(input));
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        EnsurePlaylistsLoaded();

        PlaylistCreationResult creationResult;
        try
        {
            creationResult = _playlistService.CreatePlaylistAsync(name.Trim()).GetAwaiter().GetResult();
            LastErrorMessage = null;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "プレイリスト作成の保存に失敗しました。name={PlaylistName}", name);
            ReportPersistenceFailure(UserFacingErrorMessageResolver.ResolveErrorMessage(ex, "プレイリストの保存に失敗しました"));
            return;
        }

        var playlist = creationResult.Playlist;
        UserPlaylists.Add(playlist);
        _ = SelectPlaylistAsync(playlist);
        _toastService?.ShowSuccess($"プレイリスト「{playlist.Name}」を作成しました");
    }

    /// <summary>
    /// 指定された名称と楽曲一覧で新規ユーザープレイリストを作成して永続化します
    /// </summary>
    /// <param name="playlistName">新規プレイリスト名</param>
    /// <param name="tracks">追加する楽曲一覧（順序を保持し重複を除外します）</param>
    /// <returns>作成・保存に成功した <see cref="UserPlaylist"/>（無効入力または保存失敗時は null）</returns>
    public UserPlaylist? CreatePlaylistWithTracks(string? playlistName, IEnumerable<Track> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        if (string.IsNullOrWhiteSpace(playlistName))
        {
            return null;
        }

        var trackList = tracks.Where(t => t != null).ToList();
        if (trackList.Count == 0)
        {
            return null;
        }

        EnsurePlaylistsLoaded();

        PlaylistCreationResult creationResult;
        try
        {
            creationResult = _playlistService
                .CreatePlaylistAsync(playlistName.Trim(), initialTracks: trackList)
                .GetAwaiter()
                .GetResult();
            LastErrorMessage = null;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "楽曲付きプレイリスト作成の保存に失敗しました。name={PlaylistName}", playlistName);
            ReportPersistenceFailure(UserFacingErrorMessageResolver.ResolveErrorMessage(ex, "プレイリストの保存に失敗しました"));
            return null;
        }

        var playlist = creationResult.Playlist;
        UpdatePlaylistThumbnails(playlist, BuildTrackPathLookupFromTracks(trackList));
        RunOnUiThread(() => UserPlaylists.Add(playlist));
        return playlist;
    }

    /// <summary>
    /// 指定されたプレイリストを確認のうえ非同期で削除・永続化し、一覧と選択状態を更新します。
    /// </summary>
    /// <param name="parameter">削除対象のプレイリスト（未指定時は現在選択中のプレイリスト）。</param>
    /// <returns>削除処理の完了を表すタスク。</returns>
    internal async Task DeletePlaylistAsync(object? parameter)
    {
        var playlist = UnwrapPlaylist(parameter) ?? SelectedPlaylist;
        if (playlist == null ||
            !_dialogService.ShowConfirmation(
                $"プレイリスト '{playlist.Name}' を削除しますか？",
                "プレイリストの削除",
                DialogIcon.Warning,
                DialogButtons.YesNo,
                isDestructive: true))
        {
            return;
        }

        UserPlaylist? deleted;
        _deletingPlaylistIds[playlist.Id] = 0;
        try
        {
            deleted = await _playlistService.DeletePlaylistAsync(playlist.Id);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "プレイリストの削除に失敗しました。playlistId={PlaylistId}, name={PlaylistName}", playlist.Id, playlist.Name);
            string message = UserFacingErrorMessageResolver.ResolveErrorMessage(ex, "プレイリストの削除に失敗しました");
            RunOnUiThread(() => ReportPersistenceFailure(message));
            return;
        }
        finally
        {
            _deletingPlaylistIds.TryRemove(playlist.Id, out _);
        }

        if (deleted is not null)
        {
            var deleteSnapshot = new UserPlaylist(
                deleted.Id,
                deleted.Name,
                deleted.TrackIds.ToList(),
                deleted.CreatedAt,
                deleted.UpdatedAt);
            _undoRedoService?.Record(new DelegateUndoableOperation(
                $"プレイリスト「{deleteSnapshot.Name}」を削除",
                ct => ExecuteUndoRedoSelfUpdateAsync(
                    deleteSnapshot.Id,
                    async innerCt =>
                    {
                        await _playlistService.RestorePlaylistSnapshotAsync(deleteSnapshot, innerCt).ConfigureAwait(false);
                    },
                    ct),
                async ct =>
                {
                    _deletingPlaylistIds[deleteSnapshot.Id] = 0;
                    try
                    {
                        _ = await _playlistService.DeletePlaylistAsync(deleteSnapshot.Id, ct).ConfigureAwait(false)
                            ?? throw new InvalidOperationException("対象のプレイリストは既に削除されています。");
                    }
                    finally
                    {
                        _deletingPlaylistIds.TryRemove(deleteSnapshot.Id, out _);
                    }

                    await SyncPlaylistsFromRepositoryAsync(ct).ConfigureAwait(false);
                }));
        }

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

            LastErrorMessage = null;
            UserPlaylists.Remove(playlist);
            _playlistItemsById.Remove(playlist.Id);
            if (SelectedPlaylist?.Id == playlist.Id)
            {
                var nextPlaylist = FilteredPlaylists.FirstOrDefault()?.Model;
                _ = SelectPlaylistAsync(nextPlaylist);
                ViewRequested?.Invoke(ViewType.Playlists);
            }

            _toastService?.ShowInfo($"プレイリスト「{playlist.Name}」を削除しました");
        });
    }

    private void RenamePlaylist(object? parameter)
    {
        var playlist = UnwrapPlaylist(parameter) ?? SelectedPlaylist;
        if (playlist == null)
        {
            return;
        }

        EnsurePlaylistsLoaded();
        string? newName = _dialogService.ShowInput(
            message: "新しいプレイリスト名を入力してください:",
            title: "プレイリスト名の変更",
            defaultText: playlist.Name,
            maxLength: PlaylistNameMaxLength,
            validator: input => ValidatePlaylistName(input, excludingPlaylist: playlist));
        if (string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        RenamePlaylistCore(playlist, newName);
    }

    /// <summary>
    /// プレイリスト名の空文字・文字数上限・重複を検証し、エラーメッセージを返します（正常時は <see langword="null"/>）
    /// </summary>
    /// <param name="input">入力されたプレイリスト名</param>
    /// <param name="excludingPlaylist">重複判定から除外する自身のプレイリスト（リネーム時）</param>
    /// <returns>エラーメッセージ。有効な場合は <see langword="null"/></returns>
    internal string? ValidatePlaylistName(string? input, UserPlaylist? excludingPlaylist = null)
    {
        string trimmed = (input ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return "プレイリスト名を入力してください。";
        }

        if (trimmed.Length > PlaylistNameMaxLength)
        {
            return $"プレイリスト名は {PlaylistNameMaxLength} 文字以内で入力してください。";
        }

        EnsurePlaylistsLoaded();
        bool isDuplicate = UserPlaylists.Any(p =>
            !ReferenceEquals(p, excludingPlaylist)
            && (excludingPlaylist == null || p.Id != excludingPlaylist.Id)
            && string.Equals(p.Name.Trim(), trimmed, StringComparison.OrdinalIgnoreCase));

        if (isDuplicate)
        {
            return "同じ名前のプレイリストが既に存在します。";
        }

        return null;
    }

    /// <summary>
    /// 指定されたプレイリストの名称を変更し、永続化およびトースト通知を行います。
    /// </summary>
    /// <param name="playlist">対象のプレイリスト</param>
    /// <param name="newName">新しいプレイリスト名</param>
    /// <returns>名称変更に成功した場合は <see langword="true"/></returns>
    internal bool RenamePlaylistCore(UserPlaylist playlist, string newName)
    {
        if (playlist == null || string.IsNullOrWhiteSpace(newName))
        {
            return false;
        }

        string previousName = playlist.Name;
        PlaylistUpdateResult? result;
        BeginSelfUpdate(playlist.Id);
        try
        {
            result = _playlistService.RenamePlaylistAsync(playlist.Id, newName).GetAwaiter().GetResult();
            if (result is null)
            {
                return false;
            }

            LastErrorMessage = null;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "プレイリスト名変更の保存に失敗しました。playlistId={PlaylistId}, newName={NewName}", playlist.Id, newName);
            ReportPersistenceFailure(UserFacingErrorMessageResolver.ResolveErrorMessage(ex, "プレイリストの保存に失敗しました"));
            GetOrCreatePlaylistItem(playlist).SyncFromModel();
            return false;
        }
        finally
        {
            EndSelfUpdate(playlist.Id);
        }

        string updatedName = result.Playlist.Name;
        if (!string.Equals(previousName, updatedName, StringComparison.Ordinal))
        {
            PlaylistId targetPlaylistId = playlist.Id;
            _undoRedoService?.Record(new DelegateUndoableOperation(
                $"プレイリスト名を「{updatedName}」に変更",
                ct => ExecuteUndoRedoSelfUpdateAsync(
                    targetPlaylistId,
                    async innerCt =>
                    {
                        _ = await _playlistService.RenamePlaylistAsync(targetPlaylistId, previousName, innerCt).ConfigureAwait(false)
                            ?? throw new InvalidOperationException("対象のプレイリストは既に削除または変更されています。");
                    },
                    ct),
                ct => ExecuteUndoRedoSelfUpdateAsync(
                    targetPlaylistId,
                    async innerCt =>
                    {
                        _ = await _playlistService.RenamePlaylistAsync(targetPlaylistId, updatedName, innerCt).ConfigureAwait(false)
                            ?? throw new InvalidOperationException("対象のプレイリストは既に削除または変更されています。");
                    },
                    ct)));
        }

        playlist.Rename(result.Playlist.Name);
        playlist.TouchUpdatedAt(result.Playlist.UpdatedAt);

        GetOrCreatePlaylistItem(playlist).SyncFromModel();

        _suppressFilteredPlaylistsRefresh = true;
        try
        {
            int index = UserPlaylists.IndexOf(playlist);
            if (index >= 0)
            {
                UserPlaylists[index] = playlist;
            }
        }
        finally
        {
            _suppressFilteredPlaylistsRefresh = false;
        }

        if (ReferenceEquals(SelectedPlaylist, playlist))
        {
            CurrentPlaylistName = playlist.Name;
            UpdateSelectedPlaylistSummary();
        }

        RefreshFilteredPlaylists();
        _toastService?.ShowSuccess($"プレイリスト名を「{playlist.Name}」に変更しました");
        return true;
    }

    private async Task PlayPlaylistAsync(UserPlaylist? requestedPlaylist, bool shuffle)
    {
        var playlist = requestedPlaylist ?? SelectedPlaylist;
        if (playlist == null)
        {
            return;
        }

        IReadOnlyList<Track> resolvedTracks = ReferenceEquals(SelectedPlaylist, playlist) && PlaylistTracks.Count > 0
            ? PlaylistTracks.ToList()
            : await ResolveTracksAsync(playlist, CancellationToken.None);
        var availableTracks = resolvedTracks.Where(t => t.IsAvailable).ToList();
        var tracks = shuffle ? availableTracks.OrderBy(_ => Guid.NewGuid()).ToList() : availableTracks;
        if (tracks.Count == 0)
        {
            return;
        }

        await _audioApplicationService.PlayCollectionAsync(
            tracks,
            startTrack: tracks[0],
            sourceName: playlist.Name,
            startTrackIndex: 0);
        PlaybackRequested?.Invoke(tracks, playlist.Name, shuffle ? "プレイリスト（シャッフル）" : "プレイリスト");
    }

    /// <summary>
    /// 指定されたトラックを確認のうえ現在のプレイリストから除外します。
    /// </summary>
    /// <param name="track">除外対象のトラック。</param>
    /// <returns>除外処理の完了を表すタスク。</returns>
    internal async Task RemoveTrackAsync(Track? track)
    {
        if (track == null)
        {
            return;
        }

        var playlist = SelectedPlaylist;
        if (playlist == null ||
            !_dialogService.ShowConfirmation(
                $"'{track.Title}' をプレイリストから除外しますか？",
                "曲の除外確認",
                DialogIcon.Question,
                DialogButtons.YesNo,
                isDestructive: true))
        {
            return;
        }

        int index = PlaylistTracks.IndexOf(track);
        if (index < 0)
        {
            return;
        }

        int idIndex = playlist.TrackIds.ToList().FindIndex(id => id == track.Id);
        if (idIndex < 0)
        {
            return;
        }

        PlaylistUpdateResult? result;
        BeginSelfUpdate(playlist.Id);
        try
        {
            result = await _playlistService.RemoveTracksAsync(playlist.Id, indices: [idIndex]);
            if (result is null)
            {
                return;
            }

            LastErrorMessage = null;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "プレイリストからの楽曲除外の保存に失敗しました。playlistId={PlaylistId}, trackId={TrackId}", playlist.Id, track.Id);
            ReportPersistenceFailure(UserFacingErrorMessageResolver.ResolveErrorMessage(ex, "プレイリストの保存に失敗しました"));
            return;
        }
        finally
        {
            EndSelfUpdate(playlist.Id);
        }

        if (!ReferenceEquals(playlist, result.Playlist))
        {
            playlist.ReplaceTracks(result.Playlist.TrackIds);
        }

        playlist.TouchUpdatedAt(result.Playlist.UpdatedAt);

        PlaylistTracks.RemoveAt(index);
        UpdatePlaylistThumbnails(playlist, BuildTrackPathLookupFromTracks(PlaylistTracks));
        RefreshFilteredPlaylists();
        _toastService?.ShowInfo($"「{track.Title}」を「{playlist.Name}」から除外しました");

        PlaylistId targetPlaylistId = playlist.Id;
        TrackId removedTrackId = track.Id;
        int removedIdIndex = idIndex;
        _undoRedoService?.Record(new DelegateUndoableOperation(
            $"「{playlist.Name}」から「{track.Title}」を除外",
            ct => ExecuteUndoRedoSelfUpdateAsync(
                targetPlaylistId,
                async innerCt =>
                {
                    _ = await _playlistService.RestoreTrackEntriesAsync(targetPlaylistId, [(removedIdIndex, removedTrackId)], innerCt).ConfigureAwait(false)
                        ?? throw new InvalidOperationException("対象のプレイリストは既に削除または変更されています。");
                },
                ct),
            ct => ExecuteUndoRedoSelfUpdateAsync(
                targetPlaylistId,
                async innerCt =>
                {
                    _ = await _playlistService.RemoveTracksAsync(targetPlaylistId, trackIds: [removedTrackId], cancellationToken: innerCt).ConfigureAwait(false)
                        ?? throw new InvalidOperationException("対象のプレイリストは既に削除または変更されています。");
                },
                ct)));
    }

    private bool CanAddSelectedTracksToPlaylist(object? parameter)
    {
        return parameter switch
        {
            Track => true,
            TrackItemViewModel => true,
            AllSongsTrackItem => true,
            Album album => album.Tracks.Count > 0,
            AlbumItemViewModel albumItem => albumItem.Tracks.Count > 0,
            IEnumerable<Track> trackList => trackList.Any(),
            IEnumerable<TrackItemViewModel> trackItemList => trackItemList.Any(),
            _ => _displayPlaylistTracks.Any(row => row.Track.IsSelected)
        };
    }

    private void AddSelectedTracksToPlaylist(object? parameter)
    {
        IEnumerable<Track> tracks = parameter switch
        {
            Track track => [track],
            TrackItemViewModel trackItem => [trackItem.Model],
            AllSongsTrackItem row => [row.Model],
            Album album => album.Tracks,
            AlbumItemViewModel albumItem => albumItem.Model.Tracks,
            IEnumerable<Track> trackList => trackList,
            IEnumerable<TrackItemViewModel> trackItemList => trackItemList.Select(t => t.Model),
            _ => _displayPlaylistTracks.Where(row => row.Track.IsSelected).Select(row => row.Model)
        };

        var selectedTracks = tracks.Distinct().ToList();
        if (selectedTracks.Count == 0)
        {
            return;
        }

        ShowAddTracksDialog(selectedTracks);
    }

    private void ShowAddTracksDialog(IEnumerable<Track> requestedTracks)
    {
        var tracks = requestedTracks.Distinct().ToList();
        if (tracks.Count == 0)
        {
            return;
        }

        EnsurePlaylistsLoaded();

        var playlistItems = new ObservableCollection<PlaylistItemViewModel>(UserPlaylists.Select(GetOrCreatePlaylistItem));
        var dialog = new PlaylistSelectionDialog(playlistItems, tracks[0], tracks.Count);
        SetDialogOwner(dialog);
        if (dialog.ShowDialog() != true || dialog.SelectedPlaylist == null)
        {
            return;
        }

        int addedCount = AddTracks(dialog.SelectedPlaylist, tracks);
        NotifyAddTracksResult(dialog.SelectedPlaylist, tracks, addedCount);

        foreach (var track in tracks)
        {
            ResolveTrackItem(track).IsSelected = false;
        }
    }

    /// <summary>
    /// プレイリストへの楽曲追加結果をトースト通知で案内します。
    /// </summary>
    /// <param name="playlist">追加先のプレイリスト</param>
    /// <param name="requestedTracks">追加を要求した楽曲一覧</param>
    /// <param name="addedCount">実際に新規追加された曲数</param>
    internal void NotifyAddTracksResult(UserPlaylist playlist, IReadOnlyList<Track> requestedTracks, int addedCount)
    {
        if (playlist == null || requestedTracks == null || requestedTracks.Count == 0)
        {
            return;
        }

        if (requestedTracks.Count == 1)
        {
            if (addedCount == 1)
            {
                _toastService?.ShowSuccess($"「{requestedTracks[0].Title}」を「{playlist.Name}」に追加しました");
            }
            else
            {
                _toastService?.ShowInfo($"「{requestedTracks[0].Title}」は既に「{playlist.Name}」に追加されています");
            }
        }
        else if (addedCount > 0)
        {
            _toastService?.ShowSuccess($"{addedCount} 曲を「{playlist.Name}」に追加しました");
        }
        else
        {
            _toastService?.ShowInfo($"選択した曲はすべて既に「{playlist.Name}」に追加されています");
        }
    }

    /// <summary>
    /// 指定されたプレイリストへ重複を除いた新規楽曲を追加し、表示更新および Undo / Redo 履歴登録を行います
    /// </summary>
    /// <param name="playlist">追加先プレイリスト</param>
    /// <param name="requestedTracks">追加要求トラック一覧</param>
    /// <returns>実際に追加された曲数</returns>
    internal int AddTracks(UserPlaylist playlist, IEnumerable<Track> requestedTracks)
    {
        var requestedList = requestedTracks.Where(t => t != null).ToList();
        if (requestedList.Count == 0)
        {
            return 0;
        }

        PlaylistUpdateResult? result;
        BeginSelfUpdate(playlist.Id);
        try
        {
            result = _playlistService
                .AddTracksAsync(playlist.Id, tracks: requestedList)
                .GetAwaiter()
                .GetResult();
            if (result is null)
            {
                return 0;
            }

            LastErrorMessage = null;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "プレイリストへの楽曲追加の保存に失敗しました。playlistId={PlaylistId}, count={TrackCount}", playlist.Id, requestedList.Count);
            ReportPersistenceFailure(UserFacingErrorMessageResolver.ResolveErrorMessage(ex, "プレイリストの保存に失敗しました"));
            return 0;
        }
        finally
        {
            EndSelfUpdate(playlist.Id);
        }

        if (result.ChangedCount == 0)
        {
            return 0;
        }

        if (!ReferenceEquals(playlist, result.Playlist))
        {
            playlist.ReplaceTracks(result.Playlist.TrackIds);
        }

        playlist.TouchUpdatedAt(result.Playlist.UpdatedAt);

        IReadOnlyList<TrackId> currentIds = result.Playlist.TrackIds;
        int sliceStart = Math.Max(0, currentIds.Count - result.ChangedCount);
        var addedEntries = new List<(int Index, TrackId TrackId)>(currentIds.Count - sliceStart);
        var addedIdSet = new HashSet<TrackId>();
        for (int i = sliceStart; i < currentIds.Count; i++)
        {
            addedEntries.Add((i, currentIds[i]));
            addedIdSet.Add(currentIds[i]);
        }

        var addedTracks = new List<Track>();
        var seenAddedTrackIds = new HashSet<TrackId>();
        foreach (Track track in requestedList)
        {
            if (addedIdSet.Contains(track.Id) && seenAddedTrackIds.Add(track.Id))
            {
                addedTracks.Add(track);
            }
        }

        if (ReferenceEquals(SelectedPlaylist, playlist))
        {
            _suppressDisplayTracksRefresh = true;
            try
            {
                foreach (Track track in addedTracks)
                {
                    PlaylistTracks.Add(track);
                }
            }
            finally
            {
                _suppressDisplayTracksRefresh = false;
            }

            RefreshDisplayPlaylistTracks();
        }

        var pathLookup = BuildTrackPathLookupSafe();
        foreach (Track track in addedTracks)
        {
            if (!string.IsNullOrWhiteSpace(track.FilePath))
            {
                pathLookup[track.Id] = track.FilePath;
            }
        }

        UpdatePlaylistThumbnails(playlist, pathLookup);
        GetOrCreatePlaylistItem(playlist).SyncFromModel();
        RefreshFilteredPlaylists();

        if (addedEntries.Count > 0)
        {
            PlaylistId targetPlaylistId = playlist.Id;
            TrackId[] addedTrackIds = addedEntries.Select(e => e.TrackId).ToArray();
            string opDesc = addedTracks.Count == 1
                ? $"「{playlist.Name}」へ「{addedTracks[0].Title}」を追加"
                : $"「{playlist.Name}」へ {addedEntries.Count} 曲を追加";
            _undoRedoService?.Record(new DelegateUndoableOperation(
                opDesc,
                ct => ExecuteUndoRedoSelfUpdateAsync(
                    targetPlaylistId,
                    async innerCt =>
                    {
                        _ = await _playlistService.RemoveTracksAsync(targetPlaylistId, trackIds: addedTrackIds, cancellationToken: innerCt).ConfigureAwait(false)
                            ?? throw new InvalidOperationException("対象のプレイリストは既に削除または変更されています。");
                    },
                    ct),
                ct => ExecuteUndoRedoSelfUpdateAsync(
                    targetPlaylistId,
                    async innerCt =>
                    {
                        _ = await _playlistService.RestoreTrackEntriesAsync(targetPlaylistId, addedEntries, innerCt).ConfigureAwait(false)
                            ?? throw new InvalidOperationException("対象のプレイリストは既に削除または変更されています。");
                    },
                    ct)));
        }

        return addedEntries.Count;
    }

    private void ReportPersistenceFailure(string? errorMessage)
    {
        LastErrorMessage = errorMessage;
        if (string.IsNullOrWhiteSpace(errorMessage))
        {
            return;
        }

        System.Diagnostics.Trace.TraceWarning(errorMessage);
        if (_hasExplicitDialogService)
        {
            _dialogService.ShowMessage(errorMessage, "プレイリスト保存エラー", DialogButtons.Ok, DialogIcon.Warning);
            return;
        }

        var app = System.Windows.Application.Current;
        if (app != null && app.Dispatcher.CheckAccess() && app.MainWindow is { IsVisible: true })
        {
            _dialogService.ShowMessage(errorMessage, "プレイリスト保存エラー", DialogButtons.Ok, DialogIcon.Warning);
        }
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private Dictionary<TrackId, string> BuildTrackPathLookupSafe()
    {
        var result = new Dictionary<TrackId, string>();
        try
        {
            var tracks = _libraryService.GetPersistedTracksAsync().GetAwaiter().GetResult();
            foreach (var track in tracks)
            {
                if (!string.IsNullOrWhiteSpace(track.FilePath))
                {
                    result.TryAdd(track.Id, track.FilePath);
                }
            }
        }
        catch
        {
            // サムネイル解決失敗時は既存表示を維持
        }

        return result;
    }

    private static Dictionary<TrackId, string> BuildTrackPathLookupFromTracks(IEnumerable<Track> tracks)
    {
        var result = new Dictionary<TrackId, string>();
        foreach (var track in tracks)
        {
            if (track != null && !string.IsNullOrWhiteSpace(track.FilePath))
            {
                result.TryAdd(track.Id, track.FilePath);
            }
        }

        return result;
    }

    private void UpdatePlaylistThumbnails(UserPlaylist playlist, IReadOnlyDictionary<TrackId, string>? trackPathsById = null)
    {
        IReadOnlyDictionary<TrackId, string>? lookup = trackPathsById;
        if (lookup is null && playlist.TrackIds.Count > 0)
        {
            lookup = ReferenceEquals(SelectedPlaylist, playlist) && PlaylistTracks.Count > 0
                ? BuildTrackPathLookupFromTracks(PlaylistTracks)
                : BuildTrackPathLookupSafe();
        }

        var resolvedPaths = new List<string>();
        if (lookup is not null)
        {
            foreach (TrackId trackId in playlist.TrackIds)
            {
                if (lookup.TryGetValue(trackId, out string? path) && !string.IsNullOrWhiteSpace(path))
                {
                    resolvedPaths.Add(path);
                }
            }
        }

        var thumbnailPaths = resolvedPaths
            .Select(path => new { Path = path, Directory = SafeGetDirectoryName(path) })
            .Where(item => !string.IsNullOrWhiteSpace(item.Directory))
            .GroupBy(item => item.Directory!, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First().Path)
            .Take(4)
            .ToList();

        RunOnUiThread(() =>
        {
            GetOrCreatePlaylistItem(playlist).UpdateThumbnailTrackPaths(thumbnailPaths);
        });
    }

    private static string? SafeGetDirectoryName(string path)
    {
        try
        {
            return Path.GetDirectoryName(path);
        }
        catch
        {
            return null;
        }
    }

    private void ReplaceDisplayedTracks(IEnumerable<Track> tracks)
    {
        _suppressDisplayTracksRefresh = true;
        try
        {
            PlaylistTracks.Clear();
            foreach (var track in tracks)
            {
                PlaylistTracks.Add(track);
            }
        }
        finally
        {
            _suppressDisplayTracksRefresh = false;
        }

        RefreshDisplayPlaylistTracks();
    }

    private void CancelPendingTrackLoad()
    {
        Interlocked.Increment(ref _trackLoadVersion);
        var cancellation = Interlocked.Exchange(ref _trackLoadCancellation, null);
        cancellation?.Cancel();
    }

    private void RunOnUiThread(Action action)
    {
        if (_uiDispatcher != null && _uiDispatcher is not WpfUiDispatcher)
        {
            _uiDispatcher.Invoke(action);
            return;
        }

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

    private static void SetDialogOwner(Window dialog)
    {
        if (System.Windows.Application.Current?.MainWindow is { } owner && !ReferenceEquals(owner, dialog))
        {
            dialog.Owner = owner;
        }
    }

    /// <summary>
    /// イベント購読と進行中の読み込みを解放します。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        CancelPendingTrackLoad();
        UserPlaylists.CollectionChanged -= OnUserPlaylistsCollectionChanged;
        PlaylistTracks.CollectionChanged -= OnPlaylistTracksCollectionChanged;
        _eventBus.Unsubscribe<PlaylistUpdatedEvent>(HandleAsync);
        _playlistItemsById.Clear();
        _disposed = true;
    }
}
