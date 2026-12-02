using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.Collections;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// ヘッダー中央のグローバル検索およびコマンドパレット（通常検索 / &gt; コマンド / # タグ）を担当するViewModel
/// </summary>
public sealed class CommandPaletteViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    /// 候補一覧の最大表示件数
    /// </summary>
    public const int MaxResultCount = 50;

    /// <summary>
    /// インクリメンタル検索の既定デバウンス待機時間（ミリ秒）
    /// </summary>
    public const int DefaultSearchDebounceMs = 80;

    private static readonly char[] SearchSeparators = [' ', '\u3000', '\t'];

    private readonly Func<IReadOnlyList<Track>> _tracksProvider;
    private readonly Func<IReadOnlyList<Album>> _albumsProvider;
    private readonly Func<IReadOnlyList<UserPlaylist>> _playlistsProvider;
    private readonly Func<IReadOnlyList<(string TagName, int TrackCount)>> _tagsProvider;
    private readonly Func<IReadOnlyList<CommandPaletteActionDescriptor>> _commandsProvider;
    private readonly Action<Track> _onTrackSelected;
    private readonly Action<Album> _onAlbumSelected;
    private readonly Action<string> _onArtistSelected;
    private readonly Action<UserPlaylist> _onPlaylistSelected;
    private readonly Action<string> _onTagSelected;
    private readonly IUiDispatcher? _uiDispatcher;
    private readonly TimeSpan _searchDebounceDelay;
    private readonly BulkObservableCollection<CommandPaletteItem> _results = new();
    private readonly object _debounceLock = new();

    private CancellationTokenSource? _searchCts;
    private long _searchVersion;
    private bool _isOpen;
    private string _queryText = string.Empty;
    private CommandPaletteMode _currentMode = CommandPaletteMode.Search;
    private CommandPaletteItem? _selectedItem;
    private int _selectedIndex = -1;
    private int _totalMatchCount;
    private bool _disposed;

    /// <summary>
    /// 検索結果・候補一覧コレクション（最大 50 件、仮想化リスト向け一括差し替え対応）
    /// </summary>
    public ObservableCollection<CommandPaletteItem> Results => _results;

    /// <summary>
    /// オーバーレイが表示中かどうかを取得または設定します
    /// </summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (SetProperty(ref _isOpen, value))
            {
                if (!value)
                {
                    CancelPendingSearch();
                }

                OnPropertyChanged(nameof(IsEmptyStateVisible));
            }
        }
    }

    /// <summary>
    /// 検索入力テキストを取得または設定します
    /// </summary>
    public string QueryText
    {
        get => _queryText;
        set
        {
            string normalized = value ?? string.Empty;
            if (SetProperty(ref _queryText, normalized))
            {
                UpdateModeFromQuery(normalized);
                OnPropertyChanged(nameof(HasQueryText));
                OnPropertyChanged(nameof(IsPlaceholderVisible));
                if (_isOpen)
                {
                    ScheduleRefresh(immediate: _searchDebounceDelay <= TimeSpan.Zero);
                }
            }
        }
    }

    /// <summary>
    /// 入力テキストが空でないかどうかを取得します
    /// </summary>
    public bool HasQueryText => !string.IsNullOrEmpty(_queryText);

    /// <summary>
    /// プレースホルダーテキストを表示すべきかどうかを取得します
    /// </summary>
    public bool IsPlaceholderVisible => string.IsNullOrEmpty(_queryText);

    /// <summary>
    /// 現在の検索モード（通常検索 / コマンド / タグ）を取得します
    /// </summary>
    public CommandPaletteMode CurrentMode
    {
        get => _currentMode;
        private set
        {
            if (SetProperty(ref _currentMode, value))
            {
                OnPropertyChanged(nameof(ModeBadgeText));
                OnPropertyChanged(nameof(EmptyStateMessage));
            }
        }
    }

    /// <summary>
    /// 現在の検索モードを示すバッジ表示文字列を取得します
    /// </summary>
    public string ModeBadgeText => _currentMode switch
    {
        CommandPaletteMode.Command => "コマンド",
        CommandPaletteMode.Tag => "タグ",
        _ => "検索"
    };

    /// <summary>
    /// 検索入力欄のプレースホルダー文字列を取得します
    /// </summary>
    public string PlaceholderText => "楽曲・アルバム・アーティスト・プレイリストを検索... (> コマンド / # タグ)";

    /// <summary>
    /// 候補が 0 件のときに表示する空状態メッセージを取得します
    /// </summary>
    public string EmptyStateMessage => _currentMode switch
    {
        CommandPaletteMode.Command => "一致するコマンドがありません",
        CommandPaletteMode.Tag => "一致するスマートタグがありません",
        _ => "一致する候補がありません"
    };

    /// <summary>
    /// フッターに表示する候補件数サマリ文字列を取得します
    /// </summary>
    public string StatusSummaryText
    {
        get
        {
            if (_results.Count == 0)
            {
                return "0 件";
            }

            if (_totalMatchCount > _results.Count)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "上位 {0} 件を表示（全 {1} 件一致）",
                    _results.Count,
                    _totalMatchCount);
            }

            return string.Format(CultureInfo.InvariantCulture, "{0} 件の候補", _results.Count);
        }
    }

    /// <summary>
    /// 候補が 1 件以上存在するかどうかを取得します
    /// </summary>
    public bool HasResults => _results.Count > 0;

    /// <summary>
    /// 空状態メッセージを表示すべきかどうかを取得します
    /// </summary>
    public bool IsEmptyStateVisible => _isOpen && _results.Count == 0;

    /// <summary>
    /// 現在選択中の候補項目を取得または設定します
    /// </summary>
    public CommandPaletteItem? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetProperty(ref _selectedItem, value))
            {
                int index = value != null ? _results.IndexOf(value) : -1;
                if (_selectedIndex != index)
                {
                    _selectedIndex = index;
                    OnPropertyChanged(nameof(SelectedIndex));
                }
            }
        }
    }

    /// <summary>
    /// 現在選択中の候補インデックスを取得または設定します
    /// </summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int clamped = _results.Count == 0 ? -1 : Math.Clamp(value, -1, _results.Count - 1);
            if (SetProperty(ref _selectedIndex, clamped))
            {
                CommandPaletteItem? item = clamped >= 0 && clamped < _results.Count ? _results[clamped] : null;
                if (!ReferenceEquals(_selectedItem, item))
                {
                    _selectedItem = item;
                    OnPropertyChanged(nameof(SelectedItem));
                }
            }
        }
    }

    /// <summary>
    /// 通常検索モードでパレットを開くコマンド
    /// </summary>
    public ICommand OpenSearchCommand { get; }

    /// <summary>
    /// コマンドモード（&gt;）でパレットを開くコマンド
    /// </summary>
    public ICommand OpenCommandsCommand { get; }

    /// <summary>
    /// タグモード（#）でパレットを開くコマンド
    /// </summary>
    public ICommand OpenTagsCommand { get; }

    /// <summary>
    /// パレットを閉じるコマンド
    /// </summary>
    public ICommand CloseCommand { get; }

    /// <summary>
    /// 選択中または指定された候補を実行するコマンド
    /// </summary>
    public ICommand ExecuteSelectedCommand { get; }

    /// <summary>
    /// 選択位置を 1 つ上へ移動するコマンド
    /// </summary>
    public ICommand MoveSelectionUpCommand { get; }

    /// <summary>
    /// 選択位置を 1 つ下へ移動するコマンド
    /// </summary>
    public ICommand MoveSelectionDownCommand { get; }

    /// <summary>
    /// <see cref="CommandPaletteViewModel"/> の新しいインスタンスを初期化します
    /// </summary>
    /// <param name="tracksProvider">ライブラリ楽曲一覧取得デリゲート</param>
    /// <param name="albumsProvider">アルバム一覧取得デリゲート</param>
    /// <param name="playlistsProvider">プレイリスト一覧取得デリゲート</param>
    /// <param name="tagsProvider">スマートタグ一覧（タグ名と曲数）取得デリゲート</param>
    /// <param name="commandsProvider">登録済みアプリコマンド一覧取得デリゲート</param>
    /// <param name="onTrackSelected">楽曲確定時コールバック</param>
    /// <param name="onAlbumSelected">アルバム確定時コールバック</param>
    /// <param name="onArtistSelected">アーティスト確定時コールバック</param>
    /// <param name="onPlaylistSelected">プレイリスト確定時コールバック</param>
    /// <param name="onTagSelected">スマートタグ確定時コールバック</param>
    /// <param name="uiDispatcher">UI スレッドディスパッチャー（省略可）</param>
    /// <param name="searchDebounceDelay">検索デバウンス待機時間（未指定時は 80ms）</param>
    public CommandPaletteViewModel(
        Func<IReadOnlyList<Track>> tracksProvider,
        Func<IReadOnlyList<Album>> albumsProvider,
        Func<IReadOnlyList<UserPlaylist>> playlistsProvider,
        Func<IReadOnlyList<(string TagName, int TrackCount)>> tagsProvider,
        Func<IReadOnlyList<CommandPaletteActionDescriptor>> commandsProvider,
        Action<Track> onTrackSelected,
        Action<Album> onAlbumSelected,
        Action<string> onArtistSelected,
        Action<UserPlaylist> onPlaylistSelected,
        Action<string> onTagSelected,
        IUiDispatcher? uiDispatcher = null,
        TimeSpan? searchDebounceDelay = null)
    {
        _tracksProvider = tracksProvider ?? throw new ArgumentNullException(nameof(tracksProvider));
        _albumsProvider = albumsProvider ?? throw new ArgumentNullException(nameof(albumsProvider));
        _playlistsProvider = playlistsProvider ?? throw new ArgumentNullException(nameof(playlistsProvider));
        _tagsProvider = tagsProvider ?? throw new ArgumentNullException(nameof(tagsProvider));
        _commandsProvider = commandsProvider ?? throw new ArgumentNullException(nameof(commandsProvider));
        _onTrackSelected = onTrackSelected ?? throw new ArgumentNullException(nameof(onTrackSelected));
        _onAlbumSelected = onAlbumSelected ?? throw new ArgumentNullException(nameof(onAlbumSelected));
        _onArtistSelected = onArtistSelected ?? throw new ArgumentNullException(nameof(onArtistSelected));
        _onPlaylistSelected = onPlaylistSelected ?? throw new ArgumentNullException(nameof(onPlaylistSelected));
        _onTagSelected = onTagSelected ?? throw new ArgumentNullException(nameof(onTagSelected));
        _uiDispatcher = uiDispatcher;
        _searchDebounceDelay = searchDebounceDelay ?? TimeSpan.FromMilliseconds(DefaultSearchDebounceMs);

        OpenSearchCommand = new RelayCommand(_ => Open(CommandPaletteMode.Search));
        OpenCommandsCommand = new RelayCommand(_ => Open(CommandPaletteMode.Command));
        OpenTagsCommand = new RelayCommand(_ => Open(CommandPaletteMode.Tag));
        CloseCommand = new RelayCommand(_ => Close());
        ExecuteSelectedCommand = new RelayCommand(param => ExecuteItem(param as CommandPaletteItem ?? SelectedItem));
        MoveSelectionUpCommand = new RelayCommand(_ => MoveSelectionUp());
        MoveSelectionDownCommand = new RelayCommand(_ => MoveSelectionDown());
    }

    /// <summary>
    /// 指定された初期モードでコマンドパレットを開きます
    /// </summary>
    /// <param name="mode">初期表示モード</param>
    public void Open(CommandPaletteMode mode = CommandPaletteMode.Search)
    {
        if (_disposed)
        {
            return;
        }

        string initialQuery = mode switch
        {
            CommandPaletteMode.Command => ">",
            CommandPaletteMode.Tag => "#",
            _ => string.Empty
        };

        _queryText = initialQuery;
        OnPropertyChanged(nameof(QueryText));
        OnPropertyChanged(nameof(HasQueryText));
        OnPropertyChanged(nameof(IsPlaceholderVisible));
        UpdateModeFromQuery(initialQuery);

        IsOpen = true;
        RefreshImmediate();
    }

    /// <summary>
    /// コマンドパレットを閉じます
    /// </summary>
    public void Close()
    {
        if (!_isOpen)
        {
            return;
        }

        IsOpen = false;
    }

    /// <summary>
    /// 候補の選択位置を 1 つ上へ移動します（先頭時は末尾へ循環）
    /// </summary>
    public void MoveSelectionUp()
    {
        if (_results.Count == 0)
        {
            return;
        }

        SelectedIndex = _selectedIndex <= 0 ? _results.Count - 1 : _selectedIndex - 1;
    }

    /// <summary>
    /// 候補の選択位置を 1 つ下へ移動します（末尾時は先頭へ循環）
    /// </summary>
    public void MoveSelectionDown()
    {
        if (_results.Count == 0)
        {
            return;
        }

        SelectedIndex = (_selectedIndex + 1) % _results.Count;
    }

    /// <summary>
    /// 指定された候補項目を実行し、パレットを閉じます
    /// </summary>
    /// <param name="item">実行対象の候補項目</param>
    /// <returns>実行が行われた場合は <c>true</c></returns>
    public bool ExecuteItem(CommandPaletteItem? item)
    {
        if (item == null)
        {
            return false;
        }

        Close();

        if (item.ExecuteAction != null)
        {
            item.ExecuteAction();
            return true;
        }

        switch (item.Kind)
        {
            case CommandPaletteItemKind.Track when item.Payload is Track track:
                _onTrackSelected(track);
                return true;
            case CommandPaletteItemKind.Album when item.Payload is Album album:
                _onAlbumSelected(album);
                return true;
            case CommandPaletteItemKind.Artist when item.Payload is string artistName:
                _onArtistSelected(artistName);
                return true;
            case CommandPaletteItemKind.Playlist when item.Payload is UserPlaylist playlist:
                _onPlaylistSelected(playlist);
                return true;
            case CommandPaletteItemKind.Tag when item.Payload is string tagName:
                _onTagSelected(tagName);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// 現在の入力文字列に基づいて候補一覧を即座に再構築します
    /// </summary>
    public void RefreshImmediate()
    {
        if (_disposed)
        {
            return;
        }

        CancelPendingSearch();
        long version = Interlocked.Increment(ref _searchVersion);
        SearchSnapshot snapshot = CaptureSnapshot(_queryText);
        SearchOutcome outcome = ComputeMatches(snapshot);
        ApplySearchOutcome(outcome, version);
    }

    /// <summary>
    /// クエリ文字列からモードと検索キーワード部を解析します
    /// </summary>
    /// <param name="rawQuery">生の入力文字列</param>
    /// <param name="keyword">プレフィックス除去後の検索キーワード</param>
    /// <returns>判定された検索モード</returns>
    public static CommandPaletteMode ParseQuery(string? rawQuery, out string keyword)
    {
        string trimmedStart = (rawQuery ?? string.Empty).TrimStart();
        if (trimmedStart.StartsWith('>') || trimmedStart.StartsWith('＞'))
        {
            keyword = trimmedStart.Substring(1).Trim();
            return CommandPaletteMode.Command;
        }

        if (trimmedStart.StartsWith('#') || trimmedStart.StartsWith('＃'))
        {
            keyword = trimmedStart.Substring(1).Trim();
            return CommandPaletteMode.Tag;
        }

        keyword = trimmedStart.Trim();
        return CommandPaletteMode.Search;
    }

    private void UpdateModeFromQuery(string rawQuery)
    {
        CurrentMode = ParseQuery(rawQuery, out _);
    }

    private void ScheduleRefresh(bool immediate)
    {
        if (_disposed)
        {
            return;
        }

        if (immediate)
        {
            RefreshImmediate();
            return;
        }

        CancellationTokenSource cts = ReplaceSearchCts();
        long version = Interlocked.Increment(ref _searchVersion);
        SearchSnapshot snapshot = CaptureSnapshot(_queryText);
        CancellationToken token = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(_searchDebounceDelay, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();

                SearchOutcome outcome = ComputeMatches(snapshot);
                token.ThrowIfCancellationRequested();

                DispatchToUi(() => ApplySearchOutcome(outcome, version));
            }
            catch (OperationCanceledException)
            {
                // 後続入力またはクローズによりキャンセルされた場合は無視する
            }
        }, CancellationToken.None);
    }

    private SearchSnapshot CaptureSnapshot(string rawQuery)
    {
        CommandPaletteMode mode = ParseQuery(rawQuery, out string keyword);

        if (mode == CommandPaletteMode.Command)
        {
            IReadOnlyList<CommandPaletteActionDescriptor> commands = _commandsProvider() ?? Array.Empty<CommandPaletteActionDescriptor>();
            CommandPaletteActionDescriptor[] executableCommands = commands
                .Where(c => c.CanExecute == null || c.CanExecute())
                .ToArray();
            return new SearchSnapshot(
                mode,
                keyword,
                Array.Empty<Track>(),
                Array.Empty<Album>(),
                Array.Empty<UserPlaylist>(),
                Array.Empty<(string, int)>(),
                executableCommands);
        }

        if (mode == CommandPaletteMode.Tag)
        {
            IReadOnlyList<(string TagName, int TrackCount)> tags = _tagsProvider() ?? Array.Empty<(string, int)>();
            return new SearchSnapshot(
                mode,
                keyword,
                Array.Empty<Track>(),
                Array.Empty<Album>(),
                Array.Empty<UserPlaylist>(),
                tags.ToArray(),
                Array.Empty<CommandPaletteActionDescriptor>());
        }

        IReadOnlyList<Track> tracks = _tracksProvider() ?? Array.Empty<Track>();
        IReadOnlyList<Album> albums = _albumsProvider() ?? Array.Empty<Album>();
        IReadOnlyList<UserPlaylist> playlists = _playlistsProvider() ?? Array.Empty<UserPlaylist>();

        return new SearchSnapshot(
            mode,
            keyword,
            tracks.ToArray(),
            albums.ToArray(),
            playlists.ToArray(),
            Array.Empty<(string, int)>(),
            Array.Empty<CommandPaletteActionDescriptor>());
    }

    private static SearchOutcome ComputeMatches(SearchSnapshot snapshot)
    {
        string[] tokens = string.IsNullOrWhiteSpace(snapshot.Keyword)
            ? Array.Empty<string>()
            : snapshot.Keyword.Split(SearchSeparators, StringSplitOptions.RemoveEmptyEntries);

        return snapshot.Mode switch
        {
            CommandPaletteMode.Command => ComputeCommandMatches(snapshot.Commands, tokens),
            CommandPaletteMode.Tag => ComputeTagMatches(snapshot.Tags, tokens),
            _ => ComputeGlobalSearchMatches(snapshot.Tracks, snapshot.Albums, snapshot.Playlists, tokens)
        };
    }

    private static SearchOutcome ComputeCommandMatches(
        IReadOnlyList<CommandPaletteActionDescriptor> commands,
        string[] tokens)
    {
        var scored = new List<(int Score, int Order, CommandPaletteItem Item)>();
        int order = 0;

        foreach (CommandPaletteActionDescriptor command in commands)
        {
            string searchable = string.Concat(command.Title, " ", command.Subtitle, " ", command.Keywords);
            if (!TryScoreMatch(command.Title, searchable, tokens, out int score))
            {
                continue;
            }

            scored.Add((
                score,
                order++,
                new CommandPaletteItem
                {
                    Id = command.Id,
                    Title = command.Title,
                    Subtitle = command.Subtitle,
                    CategoryLabel = "コマンド",
                    BadgeText = ">",
                    ShortcutHint = command.ShortcutHint,
                    Kind = CommandPaletteItemKind.Command,
                    ExecuteAction = command.Execute
                }));
        }

        return FinalizeOutcome(scored);
    }

    private static SearchOutcome ComputeTagMatches(
        IReadOnlyList<(string TagName, int TrackCount)> tags,
        string[] tokens)
    {
        var scored = new List<(int Score, int Order, CommandPaletteItem Item)>();
        int order = 0;

        foreach ((string tagName, int trackCount) in tags)
        {
            if (string.IsNullOrWhiteSpace(tagName))
            {
                continue;
            }

            string displayTitle = "#" + tagName;
            if (!TryScoreMatch(tagName, displayTitle, tokens, out int score))
            {
                continue;
            }

            string subtitle = string.Format(
                CultureInfo.InvariantCulture,
                "スマートミックスを起動 • {0} 曲",
                trackCount);

            scored.Add((
                score,
                order++,
                new CommandPaletteItem
                {
                    Id = "tag:" + tagName,
                    Title = displayTitle,
                    Subtitle = subtitle,
                    CategoryLabel = "タグ",
                    BadgeText = "#",
                    Kind = CommandPaletteItemKind.Tag,
                    Payload = tagName
                }));
        }

        return FinalizeOutcome(scored);
    }

    private static SearchOutcome ComputeGlobalSearchMatches(
        IReadOnlyList<Track> tracks,
        IReadOnlyList<Album> albums,
        IReadOnlyList<UserPlaylist> playlists,
        string[] tokens)
    {
        var scored = new List<(int Score, int Order, CommandPaletteItem Item)>();
        int order = 0;

        // 1. プレイリスト
        foreach (UserPlaylist playlist in playlists)
        {
            if (string.IsNullOrWhiteSpace(playlist.Name))
            {
                continue;
            }

            if (!TryScoreMatch(playlist.Name, playlist.Name, tokens, out int score))
            {
                continue;
            }

            string subtitle = string.Format(
                CultureInfo.InvariantCulture,
                "プレイリスト • {0} 曲",
                playlist.TrackPaths?.Count ?? 0);

            scored.Add((
                score + 15,
                order++,
                new CommandPaletteItem
                {
                    Id = "playlist:" + playlist.Id,
                    Title = playlist.Name,
                    Subtitle = subtitle,
                    CategoryLabel = "プレイリスト",
                    BadgeText = "≡",
                    Kind = CommandPaletteItemKind.Playlist,
                    Payload = playlist
                }));
        }

        // 2. アルバム
        foreach (Album album in albums)
        {
            if (string.IsNullOrWhiteSpace(album.Title))
            {
                continue;
            }

            string searchable = string.Concat(album.Title, " ", album.Artist);
            if (!TryScoreMatch(album.Title, searchable, tokens, out int score))
            {
                continue;
            }

            string artistDisplay = string.IsNullOrWhiteSpace(album.Artist) ? "Unknown Artist" : album.Artist;
            string subtitle = string.Format(
                CultureInfo.InvariantCulture,
                "{0} • {1} 曲",
                artistDisplay,
                album.Tracks?.Count ?? 0);

            scored.Add((
                score + 10,
                order++,
                new CommandPaletteItem
                {
                    Id = "album:" + album.Title + ":" + album.Artist,
                    Title = album.Title,
                    Subtitle = subtitle,
                    CategoryLabel = "アルバム",
                    BadgeText = "◉",
                    Kind = CommandPaletteItemKind.Album,
                    Payload = album
                }));
        }

        // 3. アーティスト（重複排除して集計）
        var artistCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (Track track in tracks)
        {
            if (string.IsNullOrWhiteSpace(track.Artist))
            {
                continue;
            }

            artistCounts.TryGetValue(track.Artist, out int count);
            artistCounts[track.Artist] = count + 1;
        }

        foreach (Album album in albums)
        {
            if (!string.IsNullOrWhiteSpace(album.Artist) && !artistCounts.ContainsKey(album.Artist))
            {
                artistCounts[album.Artist] = album.Tracks?.Count ?? 0;
            }
        }

        foreach (KeyValuePair<string, int> pair in artistCounts.OrderBy(p => p.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            if (!TryScoreMatch(pair.Key, pair.Key, tokens, out int score))
            {
                continue;
            }

            string subtitle = string.Format(CultureInfo.InvariantCulture, "アーティスト • {0} 曲", pair.Value);
            scored.Add((
                score + 5,
                order++,
                new CommandPaletteItem
                {
                    Id = "artist:" + pair.Key,
                    Title = pair.Key,
                    Subtitle = subtitle,
                    CategoryLabel = "アーティスト",
                    BadgeText = "★",
                    Kind = CommandPaletteItemKind.Artist,
                    Payload = pair.Key
                }));
        }

        // 4. 楽曲
        foreach (Track track in tracks)
        {
            string title = string.IsNullOrWhiteSpace(track.Title) ? track.FilePath : track.Title;
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            string searchable = string.Concat(title, " ", track.Artist, " ", track.Album);
            if (!TryScoreMatch(title, searchable, tokens, out int score))
            {
                continue;
            }

            string artist = string.IsNullOrWhiteSpace(track.Artist) ? "Unknown Artist" : track.Artist;
            string subtitle = string.IsNullOrWhiteSpace(track.Album)
                ? artist
                : string.Concat(artist, " — ", track.Album);

            scored.Add((
                score,
                order++,
                new CommandPaletteItem
                {
                    Id = "track:" + (!string.IsNullOrWhiteSpace(track.FilePath) ? track.FilePath : track.Id.ToString()),
                    Title = title,
                    Subtitle = subtitle,
                    CategoryLabel = "楽曲",
                    BadgeText = "♪",
                    Kind = CommandPaletteItemKind.Track,
                    Payload = track
                }));
        }

        return FinalizeOutcome(scored);
    }

    private static bool TryScoreMatch(string primaryText, string searchableText, string[] tokens, out int score)
    {
        if (tokens.Length == 0)
        {
            score = 0;
            return true;
        }

        int totalScore = 0;
        foreach (string token in tokens)
        {
            if (!searchableText.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                score = 0;
                return false;
            }

            if (string.Equals(primaryText, token, StringComparison.OrdinalIgnoreCase))
            {
                totalScore += 100;
            }
            else if (primaryText.StartsWith(token, StringComparison.OrdinalIgnoreCase))
            {
                totalScore += 60;
            }
            else if (primaryText.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                totalScore += 30;
            }
            else
            {
                totalScore += 10;
            }
        }

        score = totalScore;
        return true;
    }

    private static SearchOutcome FinalizeOutcome(List<(int Score, int Order, CommandPaletteItem Item)> scored)
    {
        int totalMatches = scored.Count;
        List<CommandPaletteItem> topItems = scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Order)
            .Take(MaxResultCount)
            .Select(x => x.Item)
            .ToList();

        return new SearchOutcome(topItems, totalMatches);
    }

    private void ApplySearchOutcome(SearchOutcome outcome, long version)
    {
        if (_disposed || version != Volatile.Read(ref _searchVersion))
        {
            return;
        }

        _totalMatchCount = outcome.TotalMatchCount;
        _results.ReplaceAll(outcome.Items);

        if (_results.Count > 0)
        {
            SelectedIndex = 0;
        }
        else
        {
            SelectedIndex = -1;
        }

        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(IsEmptyStateVisible));
        OnPropertyChanged(nameof(StatusSummaryText));
    }

    private void DispatchToUi(Action action)
    {
        if (_uiDispatcher != null)
        {
            _uiDispatcher.BeginInvoke(action);
            return;
        }

        action();
    }

    private CancellationTokenSource ReplaceSearchCts()
    {
        lock (_debounceLock)
        {
            CancelPendingSearchLocked();
            _searchCts = new CancellationTokenSource();
            return _searchCts;
        }
    }

    private void CancelPendingSearch()
    {
        lock (_debounceLock)
        {
            CancelPendingSearchLocked();
        }
    }

    private void CancelPendingSearchLocked()
    {
        if (_searchCts == null)
        {
            return;
        }

        try
        {
            _searchCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            _searchCts.Dispose();
            _searchCts = null;
        }
    }

    /// <summary>
    /// 保留中のデバウンス検索をキャンセルし、リソースを解放します
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelPendingSearch();
    }

    private sealed record SearchSnapshot(
        CommandPaletteMode Mode,
        string Keyword,
        IReadOnlyList<Track> Tracks,
        IReadOnlyList<Album> Albums,
        IReadOnlyList<UserPlaylist> Playlists,
        IReadOnlyList<(string TagName, int TrackCount)> Tags,
        IReadOnlyList<CommandPaletteActionDescriptor> Commands);

    private sealed record SearchOutcome(
        IReadOnlyList<CommandPaletteItem> Items,
        int TotalMatchCount);
}
