using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows.Input;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 中央ワークスペース上部のパンくずリスト（BreadcrumbBarView）を管理するViewModel
/// </summary>
public sealed class BreadcrumbBarViewModel : ViewModelBase, IDisposable
{
    private readonly IBreadcrumbContext _context;
    private readonly MainViewModelBreadcrumbContext? _ownedContext;
    private bool _isVisible;
    private bool _disposed;

    /// <summary>
    /// 現在の階層を表すパンくず要素コレクションを取得します
    /// </summary>
    public ObservableCollection<BreadcrumbItemViewModel> Items { get; } = new();

    /// <summary>
    /// パンくずリストを表示するかどうかを取得します
    /// </summary>
    public bool IsVisible
    {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    /// <summary>
    /// MainViewModelと連携してBreadcrumbBarViewModelを初期化します
    /// </summary>
    /// <param name="mainViewModel">親のMainViewModel</param>
    public BreadcrumbBarViewModel(MainViewModel mainViewModel)
    {
        var ownedContext = new MainViewModelBreadcrumbContext(mainViewModel);
        _context = ownedContext;
        _ownedContext = ownedContext;
        _isVisible = _context.IsBreadcrumbVisible;
        _context.StateChanged += OnContextStateChanged;

        Refresh();
    }

    /// <summary>
    /// テスト用コンテキストを注入してBreadcrumbBarViewModelを初期化します
    /// </summary>
    /// <param name="context">パンくず状態・操作コンテキスト</param>
    internal BreadcrumbBarViewModel(IBreadcrumbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _isVisible = _context.IsBreadcrumbVisible;
        _context.StateChanged += OnContextStateChanged;

        Refresh();
    }

    /// <summary>
    /// 現在の画面状態からパンくずリストを再構築します
    /// </summary>
    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        IsVisible = _context.IsBreadcrumbVisible;
        CloseAllDropDowns();
        Items.Clear();

        switch (_context.CurrentViewType)
        {
            case ViewType.Albums:
                AddLibraryRoot(canNavigate: false);
                Items.Add(CreateItem("アルバム", isCurrent: true));
                break;

            case ViewType.AlbumDetail:
                BuildAlbumDetailBreadcrumbs();
                break;

            case ViewType.Playlists:
                BuildPlaylistsBreadcrumbs();
                break;

            case ViewType.PlaylistTracks:
                BuildPlaylistTracksBreadcrumbs();
                break;

            case ViewType.Artists:
                BuildArtistsBreadcrumbs();
                break;

            case ViewType.Folders:
                BuildFolderBreadcrumbs();
                break;

            case ViewType.DeviceSync:
                BuildDeviceSyncBreadcrumbs();
                break;

            case ViewType.Equalizer:
                BuildEqualizerBreadcrumbs();
                break;

            case ViewType.AllSongs:
                AddLibraryRoot(canNavigate: true);
                Items.Add(CreateItem("すべての曲", isCurrent: true));
                break;

            case ViewType.Favorites:
                AddLibraryRoot(canNavigate: true);
                Items.Add(CreateItem("お気に入り", isCurrent: true));
                break;

            case ViewType.Recent:
                AddLibraryRoot(canNavigate: true);
                Items.Add(CreateItem("最近再生した曲", isCurrent: true));
                break;

            case ViewType.ListeningStats:
                AddLibraryRoot(canNavigate: true);
                Items.Add(CreateItem("リスニング統計", isCurrent: true));
                break;

            default:
                AddLibraryRoot(canNavigate: true);
                Items.Add(CreateItem(_context.CurrentViewType.ToString(), isCurrent: true));
                break;
        }
    }

    /// <summary>
    /// 開いているすべての兄弟ドロップダウンを閉じます
    /// </summary>
    public void CloseAllDropDowns()
    {
        foreach (var item in Items)
        {
            if (item.IsDropDownOpen)
            {
                item.IsDropDownOpen = false;
            }
        }
    }

    private void AddLibraryRoot(bool canNavigate)
    {
        ICommand? command = canNavigate
            ? new RelayCommand(_ => _context.SwitchView(ViewType.Albums))
            : null;
        Items.Add(CreateItem("ライブラリ", isCurrent: false, navigateCommand: command));
    }

    private void BuildAlbumDetailBreadcrumbs()
    {
        AddLibraryRoot(canNavigate: true);
        Items.Add(CreateItem(
            "アルバム",
            isCurrent: false,
            navigateCommand: new RelayCommand(_ => _context.SwitchView(ViewType.Albums))));

        Album? currentAlbum = _context.CurrentAlbum;
        string albumLabel = !string.IsNullOrWhiteSpace(currentAlbum?.Title)
            ? currentAlbum.Title
            : "アルバム詳細";
        bool hasSiblings = _context.Albums.Count > 0;

        Items.Add(CreateItem(
            albumLabel,
            isCurrent: true,
            hasSiblings: hasSiblings,
            siblingsFactory: BuildAlbumSiblings,
            toolTipText: currentAlbum != null && !string.IsNullOrWhiteSpace(currentAlbum.Artist)
                ? $"{albumLabel} - {currentAlbum.Artist}"
                : albumLabel));
    }

    private List<BreadcrumbSiblingItemViewModel> BuildAlbumSiblings()
    {
        Album? currentAlbum = _context.CurrentAlbum;
        var albums = _context.Albums;
        var list = new List<BreadcrumbSiblingItemViewModel>(albums.Count);

        foreach (var album in albums)
        {
            var capturedAlbum = album;
            bool isSelected = ReferenceEquals(capturedAlbum, currentAlbum)
                || (currentAlbum != null
                    && string.Equals(capturedAlbum.Title, currentAlbum.Title, StringComparison.Ordinal)
                    && string.Equals(capturedAlbum.Artist, currentAlbum.Artist, StringComparison.Ordinal));
            list.Add(new BreadcrumbSiblingItemViewModel(
                capturedAlbum.Title,
                () =>
                {
                    CloseAllDropDowns();
                    _context.NavigateToAlbumDetail(capturedAlbum);
                },
                isSelected: isSelected,
                subLabel: capturedAlbum.Artist));
        }

        return list;
    }

    private void BuildPlaylistsBreadcrumbs()
    {
        AddLibraryRoot(canNavigate: true);

        UserPlaylist? selected = _context.SelectedPlaylist;
        if (selected == null)
        {
            Items.Add(CreateItem("プレイリスト", isCurrent: true));
            return;
        }

        Items.Add(CreateItem(
            "プレイリスト",
            isCurrent: false,
            navigateCommand: null));

        bool hasSiblings = _context.UserPlaylists.Count > 0;
        Items.Add(CreateItem(
            selected.Name,
            isCurrent: true,
            hasSiblings: hasSiblings,
            siblingsFactory: BuildPlaylistSiblings));
    }

    private void BuildPlaylistTracksBreadcrumbs()
    {
        AddLibraryRoot(canNavigate: true);
        Items.Add(CreateItem(
            "プレイリスト",
            isCurrent: false,
            navigateCommand: new RelayCommand(_ => _context.ShowPlaylistSelector())));

        UserPlaylist? selected = _context.SelectedPlaylist;
        string playlistLabel = !string.IsNullOrWhiteSpace(selected?.Name)
            ? selected.Name
            : (!string.IsNullOrWhiteSpace(_context.CurrentPlaylistName) ? _context.CurrentPlaylistName : "プレイリスト");
        bool hasSiblings = _context.UserPlaylists.Count > 0;

        Items.Add(CreateItem(
            playlistLabel,
            isCurrent: true,
            hasSiblings: hasSiblings,
            siblingsFactory: BuildPlaylistSiblings));
    }

    private List<BreadcrumbSiblingItemViewModel> BuildPlaylistSiblings()
    {
        UserPlaylist? current = _context.SelectedPlaylist;
        var playlists = _context.UserPlaylists;
        var list = new List<BreadcrumbSiblingItemViewModel>(playlists.Count);

        foreach (var playlist in playlists)
        {
            var captured = playlist;
            bool isSelected = ReferenceEquals(captured, current)
                || (current != null && captured.Id == current.Id);
            list.Add(new BreadcrumbSiblingItemViewModel(
                captured.Name,
                () =>
                {
                    CloseAllDropDowns();
                    _context.SelectPlaylist(captured);
                },
                isSelected: isSelected));
        }

        return list;
    }

    private void BuildArtistsBreadcrumbs()
    {
        AddLibraryRoot(canNavigate: true);

        ArtistGroup? selectedArtist = _context.SelectedArtist;
        if (selectedArtist == null)
        {
            Items.Add(CreateItem("アーティスト", isCurrent: true));
            return;
        }

        Items.Add(CreateItem(
            "アーティスト",
            isCurrent: false,
            navigateCommand: new RelayCommand(_ => _context.SelectArtist(null))));

        bool hasSiblings = _context.Artists.Count > 0;
        Items.Add(CreateItem(
            selectedArtist.Name,
            isCurrent: true,
            hasSiblings: hasSiblings,
            siblingsFactory: BuildArtistSiblings));
    }

    private List<BreadcrumbSiblingItemViewModel> BuildArtistSiblings()
    {
        ArtistGroup? current = _context.SelectedArtist;
        var artists = _context.Artists;
        var list = new List<BreadcrumbSiblingItemViewModel>(artists.Count);

        foreach (var artist in artists)
        {
            var captured = artist;
            bool isSelected = ReferenceEquals(captured, current)
                || (current != null && string.Equals(captured.Name, current.Name, StringComparison.OrdinalIgnoreCase));
            list.Add(new BreadcrumbSiblingItemViewModel(
                captured.Name,
                () =>
                {
                    CloseAllDropDowns();
                    _context.SelectArtist(captured);
                },
                isSelected: isSelected));
        }

        return list;
    }

    private void BuildFolderBreadcrumbs()
    {
        var segments = ParseLocalPathSegments(_context.CurrentFolderPath);
        if (segments.Count == 0)
        {
            Items.Add(CreateItem("フォルダ", isCurrent: true));
            return;
        }

        Items.Add(CreateItem("フォルダ", isCurrent: false));

        for (int i = 0; i < segments.Count; i++)
        {
            var (label, fullPath) = segments[i];
            bool isLast = i == segments.Count - 1;
            ICommand? command = isLast
                ? null
                : new RelayCommand(_ => _context.NavigateFolderPath(fullPath));

            Items.Add(CreateItem(
                label,
                isCurrent: isLast,
                navigateCommand: command,
                toolTipText: fullPath));
        }
    }

    private void BuildDeviceSyncBreadcrumbs()
    {
        var selectedDevice = _context.SelectedDevice;
        if (selectedDevice == null)
        {
            Items.Add(CreateItem("機器転送", isCurrent: true));
            return;
        }

        Items.Add(CreateItem("機器転送", isCurrent: false));

        var pathSegments = ParseDeviceSubPathSegments(selectedDevice, _context.CurrentDevicePath);
        bool isAtDeviceRoot = pathSegments.Count == 0;
        string rootPath = !string.IsNullOrWhiteSpace(selectedDevice.RootPath)
            ? selectedDevice.RootPath
            : (selectedDevice.Type == MainViewModel.DeviceType.MTP ? @"\" : string.Empty);

        ICommand? deviceNavigateCommand = !isAtDeviceRoot && !string.IsNullOrWhiteSpace(rootPath)
            ? new RelayCommand(_ => _context.NavigateDevicePath(rootPath))
            : null;
        bool hasDeviceSiblings = _context.ConnectedDevices.Count > 1;

        Items.Add(CreateItem(
            selectedDevice.Name,
            isCurrent: isAtDeviceRoot,
            navigateCommand: deviceNavigateCommand,
            hasSiblings: hasDeviceSiblings,
            siblingsFactory: hasDeviceSiblings ? BuildDeviceSiblings : null,
            toolTipText: selectedDevice.Name));

        for (int i = 0; i < pathSegments.Count; i++)
        {
            var (label, fullPath) = pathSegments[i];
            bool isLast = i == pathSegments.Count - 1;
            ICommand? command = isLast
                ? null
                : new RelayCommand(_ => _context.NavigateDevicePath(fullPath));

            Items.Add(CreateItem(
                label,
                isCurrent: isLast,
                navigateCommand: command,
                toolTipText: fullPath));
        }
    }

    private List<BreadcrumbSiblingItemViewModel> BuildDeviceSiblings()
    {
        var current = _context.SelectedDevice;
        var devices = _context.ConnectedDevices;
        var list = new List<BreadcrumbSiblingItemViewModel>(devices.Count);

        foreach (var device in devices)
        {
            var captured = device;
            bool isSelected = ReferenceEquals(captured, current)
                || (current != null && string.Equals(captured.DeviceKey, current.DeviceKey, StringComparison.OrdinalIgnoreCase));
            list.Add(new BreadcrumbSiblingItemViewModel(
                captured.Name,
                () =>
                {
                    CloseAllDropDowns();
                    _context.SelectDevice(captured);
                },
                isSelected: isSelected,
                subLabel: captured.ConnectionTypeLabel));
        }

        return list;
    }

    private void BuildEqualizerBreadcrumbs()
    {
        Items.Add(CreateItem("ツール", isCurrent: false));
        Items.Add(CreateItem("イコライザー", isCurrent: false));

        var selectedPreset = _context.SelectedEqualizerPreset;
        string presetLabel = _context.IsEqualizerUnsavedCustom
            ? "カスタム"
            : (!string.IsNullOrWhiteSpace(selectedPreset?.Name)
                ? selectedPreset.Name
                : (_context.IsEqualizerCustom ? "カスタム" : "未選択"));
        bool hasSiblings = _context.EqualizerPresets.Count > 0;

        Items.Add(CreateItem(
            presetLabel,
            isCurrent: true,
            hasSiblings: hasSiblings,
            siblingsFactory: BuildEqualizerPresetSiblings));
    }

    private List<BreadcrumbSiblingItemViewModel> BuildEqualizerPresetSiblings()
    {
        var current = _context.SelectedEqualizerPreset;
        var presets = _context.EqualizerPresets;
        var list = new List<BreadcrumbSiblingItemViewModel>(presets.Count);

        foreach (var preset in presets)
        {
            var captured = preset;
            bool isSelected = !_context.IsEqualizerUnsavedCustom
                && (ReferenceEquals(captured, current)
                    || (current != null && string.Equals(captured.Name, current.Name, StringComparison.Ordinal)));
            list.Add(new BreadcrumbSiblingItemViewModel(
                captured.Name,
                () =>
                {
                    CloseAllDropDowns();
                    _context.SelectEqualizerPreset(captured);
                },
                isSelected: isSelected));
        }

        return list;
    }

    private BreadcrumbItemViewModel CreateItem(
        string label,
        bool isCurrent,
        ICommand? navigateCommand = null,
        bool hasSiblings = false,
        Func<IReadOnlyList<BreadcrumbSiblingItemViewModel>>? siblingsFactory = null,
        string? toolTipText = null)
    {
        return new BreadcrumbItemViewModel(
            label: label,
            isCurrent: isCurrent,
            navigateCommand: navigateCommand,
            hasSiblings: hasSiblings,
            siblingsFactory: siblingsFactory,
            onDropDownOpening: OnItemDropDownOpening,
            toolTipText: toolTipText);
    }

    private void OnItemDropDownOpening(BreadcrumbItemViewModel openingItem)
    {
        foreach (var item in Items)
        {
            if (!ReferenceEquals(item, openingItem) && item.IsDropDownOpen)
            {
                item.IsDropDownOpen = false;
            }
        }
    }

    private void OnContextStateChanged(object? sender, EventArgs e)
    {
        Refresh();
    }

    /// <summary>
    /// ローカルフォルダパスを階層セグメント（表示名と対応フルパス）のリストへ分解します
    /// </summary>
    /// <param name="rawPath">分解対象のフォルダパス</param>
    /// <returns>ルートから末尾までの階層セグメント一覧</returns>
    internal static IReadOnlyList<(string Label, string FullPath)> ParseLocalPathSegments(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return Array.Empty<(string, string)>();
        }

        string trimmed = rawPath.Trim().Replace('/', '\\');
        var result = new List<(string Label, string FullPath)>();

        string? root = Path.GetPathRoot(trimmed);
        string remainder;
        string runningPath;

        if (!string.IsNullOrEmpty(root))
        {
            string displayRoot = root.Length > 1 ? root.TrimEnd('\\') : root;
            if (displayRoot.EndsWith(':'))
            {
                displayRoot += "\\";
            }

            result.Add((displayRoot, root));
            runningPath = root;
            remainder = trimmed.Substring(root.Length);
        }
        else
        {
            runningPath = string.Empty;
            remainder = trimmed;
        }

        var parts = remainder.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            runningPath = string.IsNullOrEmpty(runningPath)
                ? part
                : (runningPath.EndsWith('\\') ? runningPath + part : runningPath + "\\" + part);
            result.Add((part, runningPath));
        }

        return result;
    }

    /// <summary>
    /// デバイス内の現在パスからルート配下のサブフォルダ階層セグメントを抽出します
    /// </summary>
    /// <param name="device">選択中のデバイス</param>
    /// <param name="currentPath">現在開いているデバイス内パス</param>
    /// <returns>デバイスルート配下のサブフォルダセグメント一覧</returns>
    internal static IReadOnlyList<(string Label, string FullPath)> ParseDeviceSubPathSegments(
        MainViewModel.DeviceViewModel device,
        string? currentPath)
    {
        if (device == null || string.IsNullOrWhiteSpace(currentPath))
        {
            return Array.Empty<(string, string)>();
        }

        string normalizedCurrent = currentPath.Trim().Replace('/', '\\');
        string rootPath = !string.IsNullOrWhiteSpace(device.RootPath)
            ? device.RootPath.Trim().Replace('/', '\\')
            : (device.Type == MainViewModel.DeviceType.MTP ? @"\" : string.Empty);

        string relative;
        string runningPath;

        if (device.Type == MainViewModel.DeviceType.MTP)
        {
            runningPath = @"\";
            relative = normalizedCurrent.TrimStart('\\');
        }
        else if (!string.IsNullOrEmpty(rootPath)
                 && normalizedCurrent.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase))
        {
            runningPath = rootPath;
            relative = normalizedCurrent.Substring(rootPath.Length).TrimStart('\\');
        }
        else
        {
            var localSegments = ParseLocalPathSegments(normalizedCurrent);
            return localSegments.Count > 1
                ? localSegments.Skip(1).ToList()
                : Array.Empty<(string, string)>();
        }

        if (string.IsNullOrEmpty(relative))
        {
            return Array.Empty<(string, string)>();
        }

        var parts = relative.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<(string Label, string FullPath)>(parts.Length);

        foreach (var part in parts)
        {
            runningPath = runningPath.EndsWith('\\')
                ? runningPath + part
                : runningPath + "\\" + part;
            result.Add((part, runningPath));
        }

        return result;
    }

    /// <summary>
    /// イベント購読を解除しリソースを解放します
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _context.StateChanged -= OnContextStateChanged;
        CloseAllDropDowns();
        _ownedContext?.Dispose();
    }
}

/// <summary>
/// パンくずリスト構築に必要な現在画面状態とナビゲーション操作を抽象化するコンテキスト
/// </summary>
internal interface IBreadcrumbContext
{
    /// <summary>現在表示中のメインビュー種別を取得します</summary>
    ViewType CurrentViewType { get; }

    /// <summary>パンくずリストを表示するかどうかを取得します</summary>
    bool IsBreadcrumbVisible { get; }

    /// <summary>アルバム詳細画面で現在表示中のアルバムを取得します</summary>
    Album? CurrentAlbum { get; }

    /// <summary>ライブラリ内の全アルバム一覧を取得します</summary>
    IReadOnlyList<Album> Albums { get; }

    /// <summary>現在選択中のプレイリストを取得します</summary>
    UserPlaylist? SelectedPlaylist { get; }

    /// <summary>現在表示中のプレイリスト名を取得します</summary>
    string CurrentPlaylistName { get; }

    /// <summary>ユーザープレイリスト一覧を取得します</summary>
    IReadOnlyList<UserPlaylist> UserPlaylists { get; }

    /// <summary>アーティスト画面で現在選択中のアーティストグループを取得します</summary>
    ArtistGroup? SelectedArtist { get; }

    /// <summary>アーティスト画面で表示中のアーティストグループ一覧を取得します</summary>
    IReadOnlyList<ArtistGroup> Artists { get; }

    /// <summary>フォルダ画面で現在指定されているフォルダパスを取得します</summary>
    string CurrentFolderPath { get; }

    /// <summary>機器転送画面で現在選択中のデバイスを取得します</summary>
    MainViewModel.DeviceViewModel? SelectedDevice { get; }

    /// <summary>接続中の外部デバイス一覧を取得します</summary>
    IReadOnlyList<MainViewModel.DeviceViewModel> ConnectedDevices { get; }

    /// <summary>機器転送画面で現在開いているデバイス内パスを取得します</summary>
    string CurrentDevicePath { get; }

    /// <summary>イコライザー画面で現在選択中のプリセットを取得します</summary>
    EqualizerPreset? SelectedEqualizerPreset { get; }

    /// <summary>イコライザーがカスタム設定状態かどうかを取得します</summary>
    bool IsEqualizerCustom { get; }

    /// <summary>イコライザーが保存済みプリセットから乖離した未保存編集状態かどうかを取得します</summary>
    bool IsEqualizerUnsavedCustom => false;

    /// <summary>利用可能なイコライザープリセット一覧を取得します</summary>
    IReadOnlyList<EqualizerPreset> EqualizerPresets { get; }

    /// <summary>パンくず表示または構成に影響する状態が変化した際に発火するイベント</summary>
    event EventHandler? StateChanged;

    /// <summary>指定したビュー種別へ画面を切り替えます</summary>
    /// <param name="viewType">切り替え先のビュー種別</param>
    void SwitchView(ViewType viewType);

    /// <summary>指定したアルバムの詳細画面へ遷移します</summary>
    /// <param name="album">表示対象のアルバム</param>
    void NavigateToAlbumDetail(Album album);

    /// <summary>指定したプレイリストの楽曲一覧へ切り替えます</summary>
    /// <param name="playlist">表示対象のプレイリスト</param>
    void SelectPlaylist(UserPlaylist playlist);

    /// <summary>プレイリスト一覧画面へ戻ります</summary>
    void ShowPlaylistSelector();

    /// <summary>アーティスト画面の選択アーティストを切り替えます（null で一覧へ戻る）</summary>
    /// <param name="artist">選択対象のアーティストグループ（解除時は null）</param>
    void SelectArtist(ArtistGroup? artist);

    /// <summary>フォルダ画面の現在パスを指定フォルダへ変更します</summary>
    /// <param name="path">移動先のフォルダパス</param>
    void NavigateFolderPath(string path);

    /// <summary>機器転送画面の選択デバイスを切り替えます</summary>
    /// <param name="device">選択対象のデバイス</param>
    void SelectDevice(MainViewModel.DeviceViewModel device);

    /// <summary>機器転送画面のデバイス内ディレクトリを指定パスへ移動します</summary>
    /// <param name="path">移動先のデバイス内パス</param>
    void NavigateDevicePath(string path);

    /// <summary>イコライザープリセットを切り替えます</summary>
    /// <param name="preset">適用するプリセット</param>
    void SelectEqualizerPreset(EqualizerPreset preset);
}

/// <summary>
/// MainViewModel と各子 ViewModel の状態を購読して IBreadcrumbContext を提供するアダプター
/// </summary>
internal sealed class MainViewModelBreadcrumbContext : IBreadcrumbContext, IDisposable
{
    private readonly MainViewModel _mainViewModel;
    private readonly AlbumDetailViewModel? _albumDetail;
    private readonly PlaylistViewModel? _playlist;
    private readonly ArtistsViewModel? _artists;
    private readonly FolderViewModel? _folder;
    private readonly DeviceBrowserViewModel? _deviceBrowser;
    private readonly EqualizerViewModel? _equalizer;
    private bool _disposed;

    /// <inheritdoc />
    public event EventHandler? StateChanged;

    /// <summary>
    /// MainViewModelBreadcrumbContextを初期化します
    /// </summary>
    /// <param name="mainViewModel">親のMainViewModel</param>
    public MainViewModelBreadcrumbContext(MainViewModel mainViewModel)
    {
        _mainViewModel = mainViewModel ?? throw new ArgumentNullException(nameof(mainViewModel));
        _albumDetail = mainViewModel.AlbumDetail;
        _playlist = mainViewModel.Playlist;
        _artists = mainViewModel.Artists;
        _folder = mainViewModel.Folder;
        _deviceBrowser = mainViewModel.DeviceBrowser;
        _equalizer = mainViewModel.Equalizer;

        _mainViewModel.PropertyChanged += OnMainViewModelPropertyChanged;

        if (_albumDetail != null)
        {
            _albumDetail.PropertyChanged += OnAlbumDetailPropertyChanged;
        }

        if (_playlist != null)
        {
            _playlist.PropertyChanged += OnPlaylistPropertyChanged;
        }

        if (_artists != null)
        {
            _artists.PropertyChanged += OnArtistsPropertyChanged;
        }

        if (_folder != null)
        {
            _folder.PropertyChanged += OnFolderPropertyChanged;
        }

        if (_deviceBrowser != null)
        {
            _deviceBrowser.PropertyChanged += OnDeviceBrowserPropertyChanged;
        }

        if (_equalizer != null)
        {
            _equalizer.PropertyChanged += OnEqualizerPropertyChanged;
        }
    }

    /// <inheritdoc />
    public ViewType CurrentViewType => _mainViewModel.CurrentViewType;

    /// <inheritdoc />
    public bool IsBreadcrumbVisible => _mainViewModel.IsBreadcrumbVisible;

    /// <inheritdoc />
    public Album? CurrentAlbum => _albumDetail?.CurrentAlbum;

    /// <inheritdoc />
    public IReadOnlyList<Album> Albums => _mainViewModel.Albums;

    /// <inheritdoc />
    public UserPlaylist? SelectedPlaylist => _playlist?.SelectedPlaylist;

    /// <inheritdoc />
    public string CurrentPlaylistName => _playlist?.CurrentPlaylistName ?? string.Empty;

    /// <inheritdoc />
    public IReadOnlyList<UserPlaylist> UserPlaylists => _playlist?.UserPlaylists ?? (IReadOnlyList<UserPlaylist>)Array.Empty<UserPlaylist>();

    /// <inheritdoc />
    public ArtistGroup? SelectedArtist => _artists?.SelectedArtist;

    /// <inheritdoc />
    public IReadOnlyList<ArtistGroup> Artists => _artists?.FilteredArtists ?? (IReadOnlyList<ArtistGroup>)Array.Empty<ArtistGroup>();

    /// <inheritdoc />
    public string CurrentFolderPath => _folder?.CurrentFolderPath ?? string.Empty;

    /// <inheritdoc />
    public MainViewModel.DeviceViewModel? SelectedDevice => _deviceBrowser?.SelectedDevice;

    /// <inheritdoc />
    public IReadOnlyList<MainViewModel.DeviceViewModel> ConnectedDevices => _deviceBrowser?.RemovableDrives ?? (IReadOnlyList<MainViewModel.DeviceViewModel>)Array.Empty<MainViewModel.DeviceViewModel>();

    /// <inheritdoc />
    public string CurrentDevicePath => _deviceBrowser?.CurrentDevicePath ?? string.Empty;

    /// <inheritdoc />
    public EqualizerPreset? SelectedEqualizerPreset => _equalizer?.SelectedPreset;

    /// <inheritdoc />
    public bool IsEqualizerCustom => _equalizer?.IsCustom ?? false;

    /// <inheritdoc />
    public bool IsEqualizerUnsavedCustom => _equalizer?.HasUnsavedChanges ?? false;

    /// <inheritdoc />
    public IReadOnlyList<EqualizerPreset> EqualizerPresets => _equalizer?.Presets ?? (IReadOnlyList<EqualizerPreset>)Array.Empty<EqualizerPreset>();

    /// <inheritdoc />
    public void SwitchView(ViewType viewType)
    {
        if (_mainViewModel.SwitchViewCommand.CanExecute(viewType))
        {
            _mainViewModel.SwitchViewCommand.Execute(viewType);
        }
        else
        {
            _mainViewModel.CurrentViewType = viewType;
        }
    }

    /// <inheritdoc />
    public void NavigateToAlbumDetail(Album album)
    {
        ArgumentNullException.ThrowIfNull(album);
        _mainViewModel.NavigateToAlbumDetail(album);
    }

    /// <inheritdoc />
    public void SelectPlaylist(UserPlaylist playlist)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        if (_playlist != null && _playlist.ShowPlaylistCommand.CanExecute(playlist))
        {
            _playlist.ShowPlaylistCommand.Execute(playlist);
        }
    }

    /// <inheritdoc />
    public void ShowPlaylistSelector()
    {
        if (_playlist != null && _playlist.ShowPlaylistSelectorCommand.CanExecute(null))
        {
            _playlist.ShowPlaylistSelectorCommand.Execute(null);
        }
        else
        {
            _mainViewModel.CurrentViewType = ViewType.Playlists;
        }
    }

    /// <inheritdoc />
    public void SelectArtist(ArtistGroup? artist)
    {
        if (_artists != null)
        {
            _artists.SelectedArtist = artist;
        }
    }

    /// <inheritdoc />
    public void NavigateFolderPath(string path)
    {
        if (_folder != null && !string.IsNullOrWhiteSpace(path))
        {
            _folder.CurrentFolderPath = path;
        }
    }

    /// <inheritdoc />
    public void SelectDevice(MainViewModel.DeviceViewModel device)
    {
        if (_deviceBrowser != null)
        {
            _deviceBrowser.SelectedDevice = device;
        }
    }

    /// <inheritdoc />
    public void NavigateDevicePath(string path)
    {
        if (_deviceBrowser != null && !string.IsNullOrWhiteSpace(path))
        {
            var target = new MainViewModel.DirectoryItem
            {
                FullPath = path,
                IsFolder = true
            };
            if (_deviceBrowser.NavigateDirectoryCommand.CanExecute(target))
            {
                _deviceBrowser.NavigateDirectoryCommand.Execute(target);
            }
        }
    }

    /// <inheritdoc />
    public void SelectEqualizerPreset(EqualizerPreset preset)
    {
        if (_equalizer != null)
        {
            if (_equalizer.SelectPresetCommand.CanExecute(preset))
            {
                _equalizer.SelectPresetCommand.Execute(preset);
            }
            else
            {
                _equalizer.SelectedPreset = preset;
            }
        }
    }

    private void OnMainViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.CurrentViewType)
            or nameof(MainViewModel.IsBreadcrumbVisible)
            or null
            or "")
        {
            RaiseStateChanged();
        }
    }

    private void OnAlbumDetailPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AlbumDetailViewModel.CurrentAlbum)
            or nameof(AlbumDetailViewModel.AlbumTitle)
            or null
            or "")
        {
            if (_mainViewModel.CurrentViewType == ViewType.AlbumDetail)
            {
                RaiseStateChanged();
            }
        }
    }

    private void OnPlaylistPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlaylistViewModel.SelectedPlaylist)
            or nameof(PlaylistViewModel.CurrentPlaylistName)
            or null
            or "")
        {
            if (_mainViewModel.CurrentViewType is ViewType.PlaylistTracks or ViewType.Playlists)
            {
                RaiseStateChanged();
            }
        }
    }

    private void OnArtistsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ArtistsViewModel.SelectedArtist) or null or "")
        {
            if (_mainViewModel.CurrentViewType == ViewType.Artists)
            {
                RaiseStateChanged();
            }
        }
    }

    private void OnFolderPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FolderViewModel.CurrentFolderPath) or null or "")
        {
            if (_mainViewModel.CurrentViewType == ViewType.Folders)
            {
                RaiseStateChanged();
            }
        }
    }

    private void OnDeviceBrowserPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DeviceBrowserViewModel.SelectedDevice)
            or nameof(DeviceBrowserViewModel.CurrentDevicePath)
            or null
            or "")
        {
            if (_mainViewModel.CurrentViewType == ViewType.DeviceSync)
            {
                RaiseStateChanged();
            }
        }
    }

    private void OnEqualizerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EqualizerViewModel.SelectedPreset)
            or nameof(EqualizerViewModel.IsCustom)
            or nameof(EqualizerViewModel.HasUnsavedChanges)
            or null
            or "")
        {
            if (_mainViewModel.CurrentViewType == ViewType.Equalizer)
            {
                RaiseStateChanged();
            }
        }
    }

    private void RaiseStateChanged()
    {
        if (!_disposed)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// すべてのイベント購読を解除します
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _mainViewModel.PropertyChanged -= OnMainViewModelPropertyChanged;

        if (_albumDetail != null)
        {
            _albumDetail.PropertyChanged -= OnAlbumDetailPropertyChanged;
        }

        if (_playlist != null)
        {
            _playlist.PropertyChanged -= OnPlaylistPropertyChanged;
        }

        if (_artists != null)
        {
            _artists.PropertyChanged -= OnArtistsPropertyChanged;
        }

        if (_folder != null)
        {
            _folder.PropertyChanged -= OnFolderPropertyChanged;
        }

        if (_deviceBrowser != null)
        {
            _deviceBrowser.PropertyChanged -= OnDeviceBrowserPropertyChanged;
        }

        if (_equalizer != null)
        {
            _equalizer.PropertyChanged -= OnEqualizerPropertyChanged;
        }
    }
}
