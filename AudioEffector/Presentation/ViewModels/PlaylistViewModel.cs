using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Events;
using AudioEffector.Domain.Services;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Views;
using Microsoft.Extensions.DependencyInjection;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// プレイリストの作成、一覧表示、楽曲の追加・削除・再生を担当するViewModel
/// </summary>
public sealed class PlaylistViewModel : ViewModelBase, IDisposable, IHandle<PlaylistUpdatedEvent>
{
    private readonly PlaylistApplicationService _playlistService;
    private readonly LibraryApplicationService _libraryService;
    private readonly IAudioService _audioService;
    private readonly IEventBus _eventBus;
    private readonly IDialogService _dialogService;
    private readonly IToastService? _toastService;
    private readonly bool _hasExplicitDialogService;
    private readonly object _playlistsLoadLock = new();
    private CancellationTokenSource? _trackLoadCancellation;
    private long _trackLoadVersion;
    private UserPlaylist? _selectedPlaylist;
    private Track? _selectedTrack;
    private string _currentPlaylistName = string.Empty;
    private bool _isFavoritesView;
    private bool _hasLoadError;
    private string? _lastErrorMessage;
    private Task? _playlistsLoadTask;
    private volatile bool _isPlaylistsLoaded;
    private bool _disposed;

    /// <summary>
    /// ユーザーが作成したプレイリストのコレクション
    /// </summary>
    public ObservableCollection<UserPlaylist> UserPlaylists { get; } = [];

    /// <summary>
    /// 現在表示しているプレイリストまたはお気に入りの楽曲コレクション
    /// </summary>
    public ObservableCollection<Track> PlaylistTracks { get; } = [];

    /// <summary>
    /// 選択中のプレイリスト
    /// </summary>
    public UserPlaylist? SelectedPlaylist
    {
        get => _selectedPlaylist;
        set => _ = SelectPlaylistAsync(value);
    }

    /// <summary>
    /// 現在表示中のプレイリスト
    /// </summary>
    public UserPlaylist? CurrentViewingPlaylist => SelectedPlaylist;

    /// <summary>
    /// 選択中のトラック
    /// </summary>
    public Track? SelectedTrack
    {
        get => _selectedTrack;
        set => SetProperty(ref _selectedTrack, value);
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
    /// お気に入り一覧を表示中かどうか
    /// </summary>
    public bool IsFavoritesView
    {
        get => _isFavoritesView;
        private set => SetProperty(ref _isFavoritesView, value);
    }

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

    /// <summary>
    /// プレイリスト画面内の操作によって画面遷移が必要になったことを通知します。
    /// </summary>
    public event Action<ViewType>? ViewRequested;

    /// <summary>
    /// プレイリスト再生開始時に再生リスト表示の更新を要求します。
    /// </summary>
    public event Action<IReadOnlyList<Track>, string, string>? PlaybackRequested;

    /// <summary>
    /// お気に入り画面からの削除をライブラリ側へ要求します。
    /// </summary>
    public event Action<Track>? FavoriteRemovalRequested;

    /// <summary>
    /// プレイリストViewModelを初期化します。
    /// </summary>
    /// <param name="playlistService">プレイリストアプリケーションサービス</param>
    /// <param name="libraryService">ライブラリアプリケーションサービス</param>
    /// <param name="audioService">既存再生サービス</param>
    /// <param name="eventBus">イベントバス</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    public PlaylistViewModel(
        PlaylistApplicationService playlistService,
        LibraryApplicationService libraryService,
        IAudioService audioService,
        IEventBus eventBus,
        IDialogService? dialogService = null,
        IToastService? toastService = null)
    {
        _playlistService = playlistService ?? throw new ArgumentNullException(nameof(playlistService));
        _libraryService = libraryService ?? throw new ArgumentNullException(nameof(libraryService));
        _audioService = audioService ?? throw new ArgumentNullException(nameof(audioService));
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _hasExplicitDialogService = dialogService != null;
        _dialogService = dialogService ?? new DialogService();
        _toastService = toastService ?? App.ServiceProvider?.GetService<IToastService>();

        CreatePlaylistCommand = new RelayCommand(CreatePlaylist);
        DeletePlaylistCommand = new RelayCommand(DeletePlaylist);
        PlayPlaylistCommand = new RelayCommand(parameter => _ = PlayPlaylistAsync(parameter as UserPlaylist, shuffle: false));
        ShufflePlayPlaylistCommand = new RelayCommand(parameter => _ = PlayPlaylistAsync(parameter as UserPlaylist, shuffle: true));
        RenamePlaylistCommand = new RelayCommand(RenamePlaylist);
        RemoveFromPlaylistCommand = new RelayCommand(parameter => _ = RemoveTrackAsync(parameter as Track));
        ShowPlaylistCommand = new RelayCommand(parameter =>
        {
            if (parameter is UserPlaylist playlist)
            {
                ViewRequested?.Invoke(ViewType.PlaylistTracks);
                _ = SelectPlaylistAsync(playlist);
            }
        });
        ShowPlaylistSelectorCommand = new RelayCommand(_ =>
        {
            IsFavoritesView = false;
            ViewRequested?.Invoke(ViewType.Playlists);
        });
        ShowAddToPlaylistDialogCommand = new RelayCommand(
            parameter =>
            {
                if (parameter is Track track)
                {
                    ShowAddTracksDialog([track]);
                }
            },
            parameter => parameter is Track);
        AddSelectedToPlaylistCommand = new RelayCommand(AddSelectedTracksToPlaylist, CanAddSelectedTracksToPlaylist);
        ShowAddAlbumToPlaylistDialogCommand = new RelayCommand(
            parameter =>
            {
                if (parameter is Album album && album.Tracks.Count > 0)
                {
                    ShowAddTracksDialog(album.Tracks);
                }
            },
            parameter => parameter is Album album && album.Tracks.Count > 0);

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
            Result<List<UserPlaylist>> loadResult = await Task.Run(
                () => _playlistService.TryLoadPlaylists(),
                CancellationToken.None).ConfigureAwait(false);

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

        Result<List<UserPlaylist>> loadResult = _playlistService.TryLoadPlaylists();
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
        RunOnUiThread(() =>
        {
            if (_disposed || (onlyIfNotLoaded && _isPlaylistsLoaded))
            {
                return;
            }

            HasLoadError = false;
            LastErrorMessage = null;
            UserPlaylists.Clear();
            foreach (var playlist in loadedPlaylists)
            {
                UpdatePlaylistThumbnails(playlist);
                UserPlaylists.Add(playlist);
            }

            _isPlaylistsLoaded = true;
        });
    }

    /// <summary>
    /// 対象プレイリストを選択し、所属トラックを読み込みます。
    /// </summary>
    /// <param name="playlist">選択するプレイリスト。選択解除時はnull</param>
    /// <returns>トラック読み込み処理</returns>
    public Task SelectPlaylistAsync(UserPlaylist? playlist)
    {
        if (!SetProperty(ref _selectedPlaylist, playlist, nameof(SelectedPlaylist)))
        {
            return playlist == null ? Task.CompletedTask : LoadPlaylistTracksAsync(playlist);
        }

        OnPropertyChanged(nameof(CurrentViewingPlaylist));
        IsFavoritesView = false;
        CurrentPlaylistName = playlist?.Name ?? string.Empty;

        if (playlist == null)
        {
            CancelPendingTrackLoad();
            RunOnUiThread(PlaylistTracks.Clear);
            return Task.CompletedTask;
        }

        return LoadPlaylistTracksAsync(playlist);
    }

    /// <summary>
    /// お気に入り一覧をプレイリスト用の共通ビューに表示します。
    /// </summary>
    /// <param name="tracks">表示するお気に入りトラック</param>
    public void ShowFavorites(IEnumerable<Track> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        CancelPendingTrackLoad();

        if (_selectedPlaylist != null)
        {
            _selectedPlaylist = null;
            OnPropertyChanged(nameof(SelectedPlaylist));
            OnPropertyChanged(nameof(CurrentViewingPlaylist));
        }

        IsFavoritesView = true;
        CurrentPlaylistName = "Favorites";
        ReplaceDisplayedTracks(tracks);
    }

    /// <summary>
    /// お気に入り表示中のコレクションへ楽曲を追加します。
    /// </summary>
    /// <param name="track">追加する楽曲</param>
    public void AddFavoriteTrack(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        var referenceEntry = FavoriteTrackEntry.FromTrack(track);
        if (IsFavoritesView && !PlaylistTracks.Any(item => IsSameDisplayedTrack(item, track, referenceEntry)))
        {
            RunOnUiThread(() => PlaylistTracks.Add(track));
        }
    }

    /// <summary>
    /// 表示中コレクションから楽曲を取り除きます。
    /// </summary>
    /// <param name="track">削除する楽曲</param>
    public void RemoveDisplayedTrack(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        var referenceEntry = FavoriteTrackEntry.FromTrack(track);
        RunOnUiThread(() =>
        {
            var displayedTrack = PlaylistTracks.FirstOrDefault(item => IsSameDisplayedTrack(item, track, referenceEntry));
            if (displayedTrack != null)
            {
                PlaylistTracks.Remove(displayedTrack);
            }
        });
    }

    private static bool IsSameDisplayedTrack(Track item, Track target, FavoriteTrackEntry targetEntry)
    {
        return ReferenceEquals(item, target) ||
               (!string.IsNullOrEmpty(target.FilePath) && PathsEqual(item.FilePath, target.FilePath)) ||
               FavoriteTrackMatcher.IsMatchForRemoval(targetEntry, item);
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
        if (SelectedPlaylist?.Id == domainEvent.Playlist.Id)
        {
            return SelectPlaylistAsync(domainEvent.Playlist);
        }

        return Task.CompletedTask;
    }

    private async Task<IReadOnlyList<Track>> ResolveTracksAsync(UserPlaylist playlist, CancellationToken cancellationToken)
    {
        // TrackIds が正本として存在する場合は、MCP 側と同一の ID ベース解決を使用する
        if (playlist.TrackIds.Count > 0)
        {
            return await _playlistService.ResolvePlaylistTracksAsync(playlist, cancellationToken);
        }

        if (playlist.TrackPaths.Count == 0)
        {
            return await _playlistService.GetPlaylistTracksAsync(playlist.Id, cancellationToken);
        }

        var tracks = new List<Track>(playlist.TrackPaths.Count);
        foreach (string path in playlist.TrackPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var track = await _libraryService.GetTrackByPathAsync(path, cancellationToken);
            if (track != null)
            {
                tracks.Add(track);
            }
        }

        return tracks;
    }

    /// <summary>
    /// プレイリスト名の最大文字数
    /// </summary>
    internal const int PlaylistNameMaxLength = InputBox.DefaultMaxLength;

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

        var playlist = new UserPlaylist { Name = name.Trim() };
        if (!TryPersistPlaylist(playlist))
        {
            return;
        }

        UserPlaylists.Add(playlist);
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

        var playlist = new UserPlaylist { Name = playlistName.Trim() };
        Result<IReadOnlyList<Track>> addResult = _playlistService.TryAddTracksPreservingOrder(playlist, trackList);
        if (addResult.IsFailure)
        {
            ReportPersistenceFailure(addResult.ErrorMessage);
            return null;
        }

        if (!TryPersistPlaylist(playlist))
        {
            return null;
        }

        UpdatePlaylistThumbnails(playlist);
        RunOnUiThread(() => UserPlaylists.Add(playlist));
        return playlist;
    }

    private void DeletePlaylist(object? parameter)
    {
        var playlist = parameter as UserPlaylist ?? SelectedPlaylist;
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

        Result deleteResult = _playlistService.TryDeletePlaylist(playlist.Id);
        if (deleteResult.IsFailure)
        {
            ReportPersistenceFailure(deleteResult.ErrorMessage);
            return;
        }

        LastErrorMessage = null;
        UserPlaylists.Remove(playlist);
        if (ReferenceEquals(SelectedPlaylist, playlist))
        {
            _ = SelectPlaylistAsync(null);
            ViewRequested?.Invoke(ViewType.Playlists);
        }

        _toastService?.ShowInfo($"プレイリスト「{playlist.Name}」を削除しました");
    }

    private void RenamePlaylist(object? parameter)
    {
        var playlist = parameter as UserPlaylist ?? SelectedPlaylist;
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
        DateTime previousUpdatedAt = playlist.UpdatedAt;
        playlist.Name = newName.Trim();
        playlist.UpdatedAt = DateTime.UtcNow;

        if (!TryPersistPlaylist(playlist))
        {
            playlist.Name = previousName;
            playlist.UpdatedAt = previousUpdatedAt;
            return false;
        }

        int index = UserPlaylists.IndexOf(playlist);
        if (index >= 0)
        {
            UserPlaylists[index] = playlist;
        }

        if (ReferenceEquals(SelectedPlaylist, playlist))
        {
            CurrentPlaylistName = playlist.Name;
        }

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
        var tracks = shuffle ? resolvedTracks.OrderBy(_ => Guid.NewGuid()).ToList() : resolvedTracks.ToList();
        if (tracks.Count == 0)
        {
            return;
        }

        _audioService.SetPlaylist(tracks);
        PlaybackRequested?.Invoke(tracks, playlist.Name, shuffle ? "Playlist (Shuffled)" : "Playlist");
        _audioService.PlayTrack(tracks[0]);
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

        if (IsFavoritesView)
        {
            FavoriteRemovalRequested?.Invoke(track);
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

        var previousIds = playlist.TrackIds.ToList();
        var previousPaths = playlist.TrackPaths.ToList();
        DateTime previousUpdatedAt = playlist.UpdatedAt;

        if (!PlaylistApplicationService.RemoveTrackPreservingUnresolved(playlist, track))
        {
            var remainingTracks = PlaylistTracks.ToList();
            remainingTracks.RemoveAt(index);
            PlaylistApplicationService.SyncPlaylistTracks(playlist, remainingTracks);
        }

        if (!TryPersistPlaylist(playlist))
        {
            playlist.ReplaceTracks(previousIds, previousPaths);
            playlist.UpdatedAt = previousUpdatedAt;
            return;
        }

        PlaylistTracks.RemoveAt(index);
        UpdatePlaylistThumbnails(playlist);
        _toastService?.ShowInfo($"「{track.Title}」を「{playlist.Name}」から除外しました");
        await Task.CompletedTask;
    }

    private bool CanAddSelectedTracksToPlaylist(object? parameter)
    {
        return parameter switch
        {
            Track => true,
            Album album => album.Tracks.Count > 0,
            IEnumerable<Track> trackList => trackList.Any(),
            _ => PlaylistTracks.Any(track => track.IsSelected)
        };
    }

    private void AddSelectedTracksToPlaylist(object? parameter)
    {
        IEnumerable<Track> tracks = parameter switch
        {
            Track track => [track],
            Album album => album.Tracks,
            IEnumerable<Track> trackList => trackList,
            _ => PlaylistTracks.Where(track => track.IsSelected)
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

        var dialog = new PlaylistSelectionDialog(UserPlaylists, tracks[0]);
        SetDialogOwner(dialog);
        if (dialog.ShowDialog() != true || dialog.SelectedPlaylist == null)
        {
            return;
        }

        int addedCount = AddTracks(dialog.SelectedPlaylist, tracks);
        NotifyAddTracksResult(dialog.SelectedPlaylist, tracks, addedCount);

        foreach (var track in tracks)
        {
            track.IsSelected = false;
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

    private int AddTracks(UserPlaylist playlist, IEnumerable<Track> requestedTracks)
    {
        var previousIds = playlist.TrackIds.ToList();
        var previousPaths = playlist.TrackPaths.ToList();
        DateTime previousUpdatedAt = playlist.UpdatedAt;

        Result<IReadOnlyList<Track>> addResult = _playlistService.TryAddTracksPreservingOrder(playlist, requestedTracks);
        if (addResult.IsFailure)
        {
            playlist.ReplaceTracks(previousIds, previousPaths);
            playlist.UpdatedAt = previousUpdatedAt;
            ReportPersistenceFailure(addResult.ErrorMessage);
            return 0;
        }

        IReadOnlyList<Track> addedTracks = addResult.Value;
        if (addedTracks.Count == 0)
        {
            return 0;
        }

        if (!TryPersistPlaylist(playlist))
        {
            playlist.ReplaceTracks(previousIds, previousPaths);
            playlist.UpdatedAt = previousUpdatedAt;
            return 0;
        }

        if (ReferenceEquals(SelectedPlaylist, playlist) && !IsFavoritesView)
        {
            foreach (Track track in addedTracks)
            {
                PlaylistTracks.Add(track);
            }
        }

        UpdatePlaylistThumbnails(playlist);
        return addedTracks.Count;
    }

    private bool TryPersistPlaylist(UserPlaylist playlist)
    {
        Result result = _playlistService.TrySavePlaylist(playlist);
        if (result.IsFailure)
        {
            ReportPersistenceFailure(result.ErrorMessage);
            return false;
        }

        LastErrorMessage = null;
        return true;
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

    private void UpdatePlaylistThumbnails(UserPlaylist playlist)
    {
        var thumbnailPaths = playlist.TrackPaths
            .Select(path => new { Path = path, Directory = SafeGetDirectoryName(path) })
            .Where(item => !string.IsNullOrWhiteSpace(item.Directory))
            .GroupBy(item => item.Directory!, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First().Path)
            .Take(4)
            .ToList();

        RunOnUiThread(() =>
        {
            playlist.ThumbnailTrackPaths.Clear();
            foreach (string path in thumbnailPaths)
            {
                playlist.ThumbnailTrackPaths.Add(path);
            }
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
        PlaylistTracks.Clear();
        foreach (var track in tracks)
        {
            PlaylistTracks.Add(track);
        }
    }

    private void CancelPendingTrackLoad()
    {
        Interlocked.Increment(ref _trackLoadVersion);
        var cancellation = Interlocked.Exchange(ref _trackLoadCancellation, null);
        cancellation?.Cancel();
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
        _eventBus.Unsubscribe<PlaylistUpdatedEvent>(HandleAsync);
        _disposed = true;
    }
}
