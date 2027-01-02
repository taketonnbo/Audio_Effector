using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.Views;
using MediaDevices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using NLog;

namespace AudioEffector.Presentation.ViewModels
{
    /// <summary>
    /// アプリケーションのメインViewModel。
    /// UIのロジック、データバインディング、およびサービス間の連携を担当します。
    /// </summary>
    public class MainViewModel : ViewModelBase, IDisposable, IShortcutCommandTarget
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private readonly IAudioService _audioService;
        private readonly AudioApplicationService _audioApplicationService;
        private readonly bool _audioServiceOwnedByFallbackProvider;
        private readonly LibraryApplicationService? _libraryService;
        private readonly ISettingsService _settingsService;
        private readonly IUiSettingsService _uiSettingsService;
        private readonly IMetadataExtractor _metadataExtractor;
        private readonly IFileSystemService _fileSystemService;
        private readonly IDataDirectoryProvider? _dataDirectoryProvider;
        private readonly IDataDirectoryMigrationService? _dataDirectoryMigrationService;
        private readonly ILogConfigurationManager? _logConfigurationManager;
        private readonly bool _ownsAllSongs;
        private readonly bool _ownsFavorites;
        private readonly bool _ownsArtists;
        private readonly bool _ownsRecent;
        private readonly bool _ownsAlbumDetail;
        private readonly bool _ownsLyrics;
        private readonly bool _ownsLrcGenerator;
        private readonly bool _ownsListeningStats;
        private readonly bool _ownsSmartTags;
        private readonly bool _ownsLibraryStats;
        private readonly IToastService _toastService;
        private readonly bool _ownsToastService;
        private readonly TabBackgroundImageLoader _tabBackgroundImageLoader = new();
        private readonly IUiDispatcher? _uiDispatcher;
        private readonly object _deviceDebounceLock = new();
        private readonly CancellationTokenSource _lifecycleCts = new();
        private readonly RelayCommand _refreshWorkspaceCommand;
        private readonly RelayCommand _switchViewCommand;
        private readonly RelayCommand _switchToDeviceSyncCommand;
        private ServiceProvider? _fallbackServiceProvider;
        private ListeningStatsApplicationService? _listeningStatsService;
        private SmartTagsApplicationService? _smartTagsService;
        private RightExtensionPanelType _activeRightExtensionPanel = RightExtensionPanelType.None;
        private Track? _selectedTagsTargetTrack;
        private RightExtensionCommand? _toggleAlbumViewSizeModeCommand;
        private RightExtensionCommand? _selectRightExtensionTabCommand;
        private RightExtensionCommand? _returnTagsToPlayingTrackCommand;
        private bool _isRefreshing;
        private int _isRefreshingFlag;
        private bool _autoPlayNextAlbum = true;
        private volatile bool _disposed;

        private sealed class RightExtensionCommand : ICommand
        {
            private readonly Action<object?> _execute;
            private readonly Predicate<object?>? _canExecute;

            public RightExtensionCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
            {
                _execute = execute ?? throw new ArgumentNullException(nameof(execute));
                _canExecute = canExecute;
            }

            public event EventHandler? CanExecuteChanged;

            public bool CanExecute(object? parameter) => _canExecute == null || _canExecute(parameter);

            public void Execute(object? parameter) => _execute(parameter);

            public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// 設定が更新された際に発生するイベント
        /// </summary>
        public event Action? SettingsUpdated;

        /// <summary>
        /// コマンドパレットの表示が要求された際に発生するイベント
        /// </summary>
        public event EventHandler? OpenCommandPaletteRequested;

        /// <summary>
        /// ミニプレイヤーへの切り替えが要求された際に発生するイベント
        /// </summary>
        public event EventHandler? SwitchToMiniPlayerRequested;

        /// <summary>
        /// アプリケーション終了が要求された際に発生するイベント
        /// </summary>
        public event EventHandler? ExitApplicationRequested;

        /// <summary>
        /// レイアウトが初期状態へリセットされた際に発生するイベント（後続 Zen Mode・プリセット連携用フック）
        /// </summary>
        public event EventHandler? LayoutResetRequested;

        /// <summary>
        /// 再生コントロール専用ViewModel
        /// </summary>
        public Presentation.ViewModels.PlayerControlViewModel? PlayerControl { get; }

        /// <summary>
        /// スペクトラムアナライザ専用ViewModel
        /// </summary>
        public Presentation.ViewModels.SpectrumAnalyzerViewModel? SpectrumAnalyzer { get; }

        /// <summary>
        /// ライブラリ専用ViewModel
        /// </summary>
        public Presentation.ViewModels.LibraryViewModel? Library { get; }

        /// <summary>
        /// アルバム情報詳細画面専用ViewModel
        /// </summary>
        public Presentation.ViewModels.AlbumDetailViewModel AlbumDetail { get; }

        /// <summary>
        /// すべての曲専用ViewModel
        /// </summary>
        public Presentation.ViewModels.AllSongsViewModel AllSongs { get; }

        /// <summary>
        /// お気に入り専用ViewModel
        /// </summary>
        public Presentation.ViewModels.FavoritesViewModel Favorites { get; }

        /// <summary>
        /// アーティスト一覧専用ViewModel
        /// </summary>
        public Presentation.ViewModels.ArtistsViewModel Artists { get; }

        /// <summary>
        /// 最近再生した曲専用ViewModel
        /// </summary>
        public Presentation.ViewModels.RecentViewModel Recent { get; }

        /// <summary>
        /// プレイリスト専用ViewModel
        /// </summary>
        public Presentation.ViewModels.PlaylistViewModel? Playlist { get; }

        /// <summary>
        /// イコライザー専用ViewModel
        /// </summary>
        public Presentation.ViewModels.EqualizerViewModel? Equalizer { get; }

        /// <summary>
        /// デバイス同期専用ViewModel
        /// </summary>
        public Presentation.ViewModels.DeviceSyncViewModel? DeviceSync { get; }

        /// <summary>
        /// 再生中情報専用ViewModel
        /// </summary>
        public Presentation.ViewModels.NowPlayingViewModel? NowPlaying { get; }

        /// <summary>
        /// 歌詞表示専用ViewModel
        /// </summary>
        public Presentation.ViewModels.LyricsViewModel? Lyrics { get; }

        /// <summary>
        /// LRC 自動生成専用ViewModel
        /// </summary>
        public Presentation.ViewModels.LrcGeneratorViewModel? LrcGenerator { get; }

        /// <summary>
        /// リスニング統計ダッシュボード専用ViewModel
        /// </summary>
        public Presentation.ViewModels.ListeningStatsViewModel? ListeningStats { get; }

        /// <summary>
        /// タグクラウド管理＆スマートミックス生成専用ViewModel
        /// </summary>
        public Presentation.ViewModels.SmartTagsViewModel? SmartTags { get; }

        /// <summary>
        /// 左側メイン画面ライブラリ全体リスニング統計専用ViewModel
        /// </summary>
        public Presentation.ViewModels.LibraryStatsViewModel LibraryStats { get; }

        /// <summary>
        /// フォルダーブラウズ専用ViewModel
        /// </summary>
        public FolderViewModel Folder { get; }

        /// <summary>
        /// デバイスブラウズ・転送専用ViewModel
        /// </summary>
        public DeviceBrowserViewModel DeviceBrowser { get; }

        /// <summary>
        /// グローバル検索・コマンドパレット専用ViewModel
        /// </summary>
        public CommandPaletteViewModel CommandPalette { get; }

        /// <summary>
        /// コマンドパレットをコマンド実行モード（&gt;）で開くコマンド
        /// </summary>
        public ICommand OpenCommandPaletteCommandsCommand { get; }

        /// <summary>
        /// 非ブロッキング トースト通知サービス
        /// </summary>
        public IToastService ToastService => _toastService;

        /// <summary>
        /// 現在表示中のトースト通知一覧（<see cref="Views.MainWindow"/> のオーバーレイへバインド）
        /// </summary>
        public ObservableCollection<ToastNotification> ToastNotifications => _toastService.Notifications;

        /// <summary>
        /// 指定された ID またはインスタンスのトースト通知を閉じるコマンド
        /// </summary>
        public ICommand DismissToastCommand { get; }

        /// <summary>
        /// コードビハインドからAudioServiceへアクセスするためのプロパティ
        /// </summary>
        public IAudioService AudioService => _audioService; // Public accessor for code-behind

        /// <summary>
        /// コードビハインドからSettingsServiceへアクセスするためのプロパティ
        /// </summary>
        public ISettingsService SettingsService => _settingsService;

        /// <summary>
        /// プレゼンテーション層 UI 設定サービスを取得します
        /// </summary>
        public IUiSettingsService UiSettingsService => _uiSettingsService;

        /// <summary>
        /// OS からのデバイス着脱通知を 1 回のチェックへ集約するデバウンス時間（ミリ秒）
        /// </summary>
        public const int DeviceChangeDebounceMs = 300;

        /// <summary>
        /// 起動直後の UI 描画完了後に初回デバイス確認を実行するまでの遅延時間（ミリ秒）
        /// </summary>
        public const int InitialDeviceCheckDelayMs = 500;

        /// <summary>
        /// 機器転送画面アクティブ時のみ稼働するフォールバック監視間隔（秒）
        /// </summary>
        public const int DeviceSyncFallbackIntervalSeconds = 10;

        private Track? _currentTrack;
        private bool _isPlaying;
        private bool _isPlaybackLoading;
        private string _currentTimeDisplay = "00:00";
        private BitmapImage? _nowPlayingImage;
        private BitmapImage? _miniPlayerAlbumArtImage;
        private int _trackArtworkGeneration;
        private string _totalTimeDisplay = "00:00";
        private double _progress;
        private CancellationTokenSource? _deviceCheckDebounceCts;
        private DispatcherTimer? _deviceSyncFallbackTimer;
        private int _isCheckingDevices;
        private int _hasPendingDeviceRecheck;
        private int _hasTriggeredDeviceCheck;
        private string _lastDeviceSignature = string.Empty;
        private bool _isNowPlayingVisible = true;
        private bool _isLoading;
        private bool _isGridView = true;
        private string _selectedSortOption = "Artist";
        private ViewType _currentViewType = ViewType.Albums;
        private TabBackgroundConfig _defaultTabBackground = new();
        private Dictionary<string, TabBackgroundConfig> _tabBackgrounds = new(StringComparer.OrdinalIgnoreCase);
        private ImageSource? _currentTabBackgroundImageSource;
        private double _currentTabBackgroundOpacity;
        private double _currentTabBackgroundBlurRadius;
        private bool _isTabBackgroundVisible;
        private int _tabBackgroundLoadVersion;
        private Task _pendingTabBackgroundLoadTask = Task.CompletedTask;

        /// <summary>
        /// テスト用フック：カスタム背景画像の非同期読み込みを差し替えます
        /// </summary>
        internal Func<string?, int, double, CancellationToken, Task<ImageSource?>>? TabBackgroundCustomImageLoaderOverride { get; set; }

        /// <summary>
        /// 現在進行中のタブ背景非同期読み込みタスクの完了を待機します（テスト検証用）
        /// </summary>
        /// <returns>進行中のタブ背景読み込みタスク</returns>
        internal Task WaitForPendingTabBackgroundLoadAsync() => _pendingTabBackgroundLoadTask;

        private readonly record struct DeviceConnectionSnapshot(bool IsConnected, string Signature, string DisplayName = "");

        /// <summary>
        /// テスト用フック：外部デバイス接続判定（DriveInfo / MTP 列挙）を差し替えます
        /// </summary>
        internal Func<bool>? DeviceConnectionProbeOverride { get; set; }

        /// <summary>
        /// テスト用フック：接続デバイス構成スナップショットの識別子文字列を差し替えます
        /// </summary>
        internal Func<string?>? DeviceSignatureProbeOverride { get; set; }

        /// <summary>
        /// テスト用設定：デバイス着脱通知のデバウンス待機時間（ミリ秒）を取得または設定します
        /// </summary>
        internal int DeviceChangeDebounceDelayMs { get; set; } = DeviceChangeDebounceMs;

        /// <summary>
        /// 機器転送画面アクティブ時限定のフォールバックタイマーが稼働中かどうかを取得します（テスト検証用）
        /// </summary>
        internal bool IsDeviceSyncFallbackTimerRunning => _deviceSyncFallbackTimer?.IsEnabled == true;

        /// <summary>
        /// 現在表示されているメインコンテンツのビュー種別を取得または設定します
        /// </summary>
        public ViewType CurrentViewType
        {
            get => _currentViewType;
            set
            {
                if (_currentViewType != value)
                {
                    var previousViewType = _currentViewType;
                    _currentViewType = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsLibraryVisible));
                    OnPropertyChanged(nameof(IsAlbumsSectionActive));
                    OnPropertyChanged(nameof(IsFolderViewVisible));
                    OnPropertyChanged(nameof(IsPlaylistSelectorVisible));
                    OnPropertyChanged(nameof(IsPlaylistTracksVisible));
                    OnPropertyChanged(nameof(IsPlaylistSectionActive));
                    OnPropertyChanged(nameof(IsDeviceSyncVisible));
                    OnPropertyChanged(nameof(IsFavoritesView));
                    OnPropertyChanged(nameof(IsMainLoadingOverlayVisible));

                    if (previousViewType == ViewType.AlbumDetail && _currentViewType != ViewType.AlbumDetail)
                    {
                        AlbumDetail?.SetAlbum(null);
                    }

                    if (AllSongs != null)
                    {
                        AllSongs.IsActiveView = _currentViewType == ViewType.AllSongs;
                    }

                    if (Favorites != null)
                    {
                        Favorites.IsActiveView = _currentViewType == ViewType.Favorites;
                    }

                    if (Artists != null)
                    {
                        Artists.IsActiveView = _currentViewType == ViewType.Artists;
                    }

                    if (Recent != null)
                    {
                        Recent.IsActiveView = _currentViewType == ViewType.Recent;
                    }

                    if (LibraryStats != null)
                    {
                        LibraryStats.IsActiveView = _currentViewType == ViewType.ListeningStats;
                    }

                    if (_currentViewType is ViewType.Playlists or ViewType.PlaylistTracks)
                    {
                        _ = Playlist?.EnsurePlaylistsLoadedAsync();
                    }

                    if (_currentViewType == ViewType.DeviceSync)
                    {
                        if (SpectrumAnalyzer != null)
                        {
                            SpectrumAnalyzer.IsSpectrumVisible = false;
                        }
                        DeviceBrowser.RefreshDrives();
                        StartDeviceSyncFallbackTimer();
                    }
                    else if (previousViewType == ViewType.DeviceSync)
                    {
                        StopDeviceSyncFallbackTimer();
                    }

                    UpdateCurrentTabBackground();
                    UpdateSidebarPlaylistSelectionState();
                }
            }
        }

        /// <summary>
        /// 表示ビューを切り替えるコマンドを取得します
        /// </summary>
        public ICommand SwitchViewCommand { get; }

        /// <summary>
        /// アルバム情報画面からアルバム一覧画面へ戻るコマンドを取得します
        /// </summary>
        public ICommand BackToAlbumsCommand { get; }

        private SidebarDisplayMode _sidebarMode = SidebarDisplayMode.AutoExpand;
        /// <summary>
        /// 左サイドバーの表示・固定モード（自動展開 / 常時展開 / 常時閉）を取得または設定します
        /// </summary>
        public SidebarDisplayMode SidebarMode
        {
            get => _sidebarMode;
            set => SetSidebarMode(value, persist: true);
        }

        /// <summary>
        /// 左サイドバーが固定展開状態（232px）かどうかを示すプロパティ
        /// </summary>
        public bool IsSidebarPinned
        {
            get => _sidebarMode == SidebarDisplayMode.PinnedExpanded;
            set => SetSidebarMode(
                value ? SidebarDisplayMode.PinnedExpanded : SidebarDisplayMode.AutoExpand,
                persist: true);
        }

        private readonly ObservableCollection<SidebarPlaylistItemViewModel> _sidebarPlaylists = [];
        private bool _isSidebarPlaylistsExpanded;
        private List<string> _pinnedPlaylistIds = [];
        private int _hiddenSidebarPlaylistCount;
        private bool _isSidebarPlaylistChildSelected;

        /// <summary>
        /// 左サイドバーのプレイリスト子項目一覧を展開表示するかどうかを取得または設定します
        /// </summary>
        public bool IsSidebarPlaylistsExpanded
        {
            get => _isSidebarPlaylistsExpanded;
            set
            {
                if (_isSidebarPlaylistsExpanded == value)
                {
                    return;
                }

                _isSidebarPlaylistsExpanded = value;
                OnPropertyChanged();
                _uiSettingsService.UpdateSettings(settings => settings.IsSidebarPlaylistsExpanded = value);
                if (value && Playlist != null && !Playlist.IsPlaylistsLoaded)
                {
                    _ = Playlist.EnsurePlaylistsLoadedAsync();
                }

                UpdateSidebarPlaylistSelectionState();
            }
        }

        /// <summary>
        /// 左サイドバーにインデント表示するプレイリスト一覧（ピン留め優先 → 最終更新日時降順、最大 5 件）
        /// </summary>
        public ObservableCollection<SidebarPlaylistItemViewModel> SidebarPlaylists => _sidebarPlaylists;

        /// <summary>
        /// 表示上限を超えたため省略されているプレイリスト件数
        /// </summary>
        public int HiddenSidebarPlaylistCount
        {
            get => _hiddenSidebarPlaylistCount;
            private set
            {
                if (SetProperty(ref _hiddenSidebarPlaylistCount, value))
                {
                    OnPropertyChanged(nameof(HasHiddenSidebarPlaylists));
                    OnPropertyChanged(nameof(HiddenSidebarPlaylistsText));
                }
            }
        }

        /// <summary>
        /// 表示上限超過の「すべて表示...」リンクを表示するかどうか
        /// </summary>
        public bool HasHiddenSidebarPlaylists => _hiddenSidebarPlaylistCount > 0;

        /// <summary>
        /// 上限超過時のリンク文言
        /// </summary>
        public string HiddenSidebarPlaylistsText => $"すべて表示...（他 {_hiddenSidebarPlaylistCount} 件）";

        /// <summary>
        /// サイドバーのプレイリスト一覧読込が完了しているかどうか
        /// </summary>
        public bool IsSidebarPlaylistsLoaded => Playlist?.IsPlaylistsLoaded ?? false;

        /// <summary>
        /// 読込完了後に表示対象プレイリストが 0 件かどうか
        /// </summary>
        public bool IsSidebarPlaylistsEmpty => IsSidebarPlaylistsLoaded && _sidebarPlaylists.Count == 0;

        /// <summary>
        /// 現在サイドバー上に表示されている子プレイリスト項目が選択中かどうか（親行の控えめインジケータ用）
        /// </summary>
        public bool IsSidebarPlaylistChildSelected
        {
            get => _isSidebarPlaylistChildSelected;
            private set => SetProperty(ref _isSidebarPlaylistChildSelected, value);
        }

        /// <summary>
        /// 現在のピン留めプレイリスト ID 一覧（正規化済み・登録順）
        /// </summary>
        public IReadOnlyList<string> PinnedPlaylistIds => _pinnedPlaylistIds;

        /// <summary>
        /// 左サイドバーのプレイリスト子項目展開状態を切り替えるコマンド
        /// </summary>
        public ICommand ToggleSidebarPlaylistsExpandedCommand { get; }

        /// <summary>
        /// 左サイドバーの子プレイリスト項目を開き、一覧画面へ遷移するコマンド
        /// </summary>
        public ICommand OpenPlaylistFromSidebarCommand { get; }

        /// <summary>
        /// 左サイドバーから新規プレイリスト作成を開始するコマンド
        /// </summary>
        public ICommand CreatePlaylistFromSidebarCommand { get; }

        /// <summary>
        /// プレイリストの左サイドバーピン留め／解除を切り替えるコマンド
        /// </summary>
        public ICommand TogglePinPlaylistCommand { get; }

        /// <summary>
        /// 指定されたプレイリストが左サイドバーへピン留めされているかを判定します
        /// </summary>
        /// <param name="playlistId">判定対象のプレイリスト ID</param>
        /// <returns>ピン留めされている場合は true</returns>
        public bool IsPlaylistPinned(PlaylistId playlistId)
        {
            string target = playlistId.ToString();
            return _pinnedPlaylistIds.Contains(target, StringComparer.OrdinalIgnoreCase);
        }

        private void TogglePinPlaylist(object? parameter)
        {
            var playlist = PlaylistViewModel.UnwrapPlaylist(parameter);
            if (playlist == null)
            {
                return;
            }

            TogglePinPlaylist(playlist);
        }

        private void TogglePinPlaylist(UserPlaylist playlist)
        {
            string targetId = playlist.Id.ToString();
            int existingIndex = _pinnedPlaylistIds.FindIndex(id => string.Equals(id, targetId, StringComparison.OrdinalIgnoreCase));
            if (existingIndex >= 0)
            {
                _pinnedPlaylistIds.RemoveAt(existingIndex);
            }
            else
            {
                _pinnedPlaylistIds.Add(targetId);
            }

            var persistedCopy = _pinnedPlaylistIds.ToList();
            _uiSettingsService.UpdateSettings(settings => settings.PinnedPlaylistIds = persistedCopy.ToList());
            Playlist?.SyncPinnedStates();
            RefreshSidebarPlaylists();
            OnPropertyChanged(nameof(PinnedPlaylistIds));
        }

        private void OpenPlaylistFromSidebar(object? parameter)
        {
            var playlist = PlaylistViewModel.UnwrapPlaylist(parameter);
            if (playlist == null)
            {
                return;
            }

            if (SwitchViewCommand.CanExecute(ViewType.Playlists))
            {
                SwitchViewCommand.Execute(ViewType.Playlists);
            }
            else
            {
                CurrentViewType = ViewType.Playlists;
            }

            if (Playlist != null)
            {
                _ = Playlist.SelectPlaylistAsync(playlist);
            }
        }

        /// <summary>
        /// サイドバー表示対象プレイリスト一覧をハイブリッドロジックで差分更新します
        /// </summary>
        /// <remarks>
        /// 空ディレクトリ切替や JSON 破損フォールバック時の誤消去を防ぐため、
        /// ここでは永続化済み <see cref="PinnedPlaylistIds"/> の自動削除は行いません
        /// </remarks>
        internal void RefreshSidebarPlaylists()
        {
            if (_disposed)
            {
                return;
            }

            var allPlaylists = Playlist?.UserPlaylists ?? [];
            var selection = SidebarPlaylistSelector.Select(
                allPlaylists,
                _pinnedPlaylistIds,
                SidebarPlaylistSelector.DefaultMaxCount);

            var selectedId = Playlist?.SelectedPlaylist?.Id;
            bool isPlaylistView = IsPlaylistSectionActive;

            var entries = selection.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                bool isItemSelected = isPlaylistView && selectedId.HasValue && entry.Playlist.Id == selectedId.Value;

                if (i < _sidebarPlaylists.Count && _sidebarPlaylists[i].Id == entry.Playlist.Id)
                {
                    _sidebarPlaylists[i].UpdateFrom(entry.Playlist, entry.IsPinned, isItemSelected);
                    continue;
                }

                int existingIndex = -1;
                for (int j = i + 1; j < _sidebarPlaylists.Count; j++)
                {
                    if (_sidebarPlaylists[j].Id == entry.Playlist.Id)
                    {
                        existingIndex = j;
                        break;
                    }
                }

                if (existingIndex >= 0)
                {
                    _sidebarPlaylists.Move(existingIndex, i);
                    _sidebarPlaylists[i].UpdateFrom(entry.Playlist, entry.IsPinned, isItemSelected);
                }
                else
                {
                    _sidebarPlaylists.Insert(i, new SidebarPlaylistItemViewModel(entry.Playlist, entry.IsPinned, isItemSelected));
                }
            }

            while (_sidebarPlaylists.Count > entries.Count)
            {
                _sidebarPlaylists.RemoveAt(_sidebarPlaylists.Count - 1);
            }

            HiddenSidebarPlaylistCount = selection.HiddenCount;
            OnPropertyChanged(nameof(IsSidebarPlaylistsLoaded));
            OnPropertyChanged(nameof(IsSidebarPlaylistsEmpty));
            UpdateSidebarPlaylistSelectionState();
        }

        private void UpdateSidebarPlaylistSelectionState()
        {
            var selectedId = Playlist?.SelectedPlaylist?.Id;
            bool isPlaylistView = IsPlaylistSectionActive;
            bool childSelectedInSidebar = false;

            foreach (var item in _sidebarPlaylists)
            {
                bool isItemSelected = isPlaylistView && selectedId.HasValue && item.Id == selectedId.Value;
                item.IsSelected = isItemSelected;
                if (isItemSelected)
                {
                    childSelectedInSidebar = true;
                }
            }

            IsSidebarPlaylistChildSelected = childSelectedInSidebar;
        }

        private void OnPlaylistsChanged(object? sender, EventArgs e)
        {
            RefreshSidebarPlaylists();
        }

        private void OnPlaylistDeleted(object? sender, PlaylistId deletedPlaylistId)
        {
            if (_disposed)
            {
                return;
            }

            string targetId = deletedPlaylistId.ToString();
            int removedCount = _pinnedPlaylistIds.RemoveAll(id => string.Equals(id, targetId, StringComparison.OrdinalIgnoreCase));
            if (removedCount > 0)
            {
                var persistedCopy = _pinnedPlaylistIds.ToList();
                _uiSettingsService.UpdateSettings(settings => settings.PinnedPlaylistIds = persistedCopy.ToList());
                OnPropertyChanged(nameof(PinnedPlaylistIds));
            }

            RefreshSidebarPlaylists();
        }

        private void OnPlaylistViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(PlaylistViewModel.SelectedPlaylist)
                or nameof(PlaylistViewModel.CurrentViewingPlaylist))
            {
                UpdateSidebarPlaylistSelectionState();
            }
        }

        /// <summary>
        /// 左サイドバーが自動展開モード（ホバー展開）かどうかを取得します
        /// </summary>
        public bool IsSidebarAutoExpand => _sidebarMode == SidebarDisplayMode.AutoExpand;

        /// <summary>
        /// 左サイドバーが常時閉（折りたたみ固定）モードかどうかを取得します
        /// </summary>
        public bool IsSidebarCollapsedPinned => _sidebarMode == SidebarDisplayMode.PinnedCollapsed;

        /// <summary>
        /// 左サイドバーが何らかの固定モード（常時展開または常時閉）かどうかを取得します
        /// </summary>
        public bool IsSidebarPinActive => _sidebarMode != SidebarDisplayMode.AutoExpand;

        private void SetSidebarMode(SidebarDisplayMode value, bool persist, bool forcePersist = false)
        {
            SidebarDisplayMode normalized = Enum.IsDefined(value)
                ? value
                : SidebarDisplayMode.AutoExpand;
            bool changed = _sidebarMode != normalized;
            if (changed)
            {
                _sidebarMode = normalized;
                OnPropertyChanged(nameof(SidebarMode));
                OnPropertyChanged(nameof(IsSidebarPinned));
                OnPropertyChanged(nameof(IsSidebarAutoExpand));
                OnPropertyChanged(nameof(IsSidebarCollapsedPinned));
                OnPropertyChanged(nameof(IsSidebarPinActive));
            }

            if (persist && (changed || forcePersist))
            {
                _uiSettingsService.UpdateSettings(settings => settings.SetSidebarMode(normalized));
            }
        }

        private void CycleSidebarMode()
        {
            SidebarMode = _sidebarMode switch
            {
                SidebarDisplayMode.AutoExpand => SidebarDisplayMode.PinnedExpanded,
                SidebarDisplayMode.PinnedExpanded => SidebarDisplayMode.PinnedCollapsed,
                SidebarDisplayMode.PinnedCollapsed => SidebarDisplayMode.AutoExpand,
                _ => SidebarDisplayMode.AutoExpand
            };
        }

        private static bool TryParseSidebarDisplayMode(object? parameter, out SidebarDisplayMode mode)
        {
            if (parameter is SidebarDisplayMode typed)
            {
                mode = typed;
                return Enum.IsDefined(typed);
            }

            if (parameter is string text && Enum.TryParse(text, ignoreCase: true, out SidebarDisplayMode parsed)
                && Enum.IsDefined(parsed))
            {
                mode = parsed;
                return true;
            }

            mode = SidebarDisplayMode.AutoExpand;
            return false;
        }

        /// <summary>
        /// 左サイドバーの表示・固定モードを循環切替（自動展開 → 常時展開 → 常時閉）するコマンドを取得します
        /// </summary>
        public ICommand ToggleSidebarPinCommand { get; }

        /// <summary>
        /// 左サイドバーの表示・固定モードを指定値へ直接切り替えるコマンドを取得します
        /// </summary>
        public ICommand SetSidebarModeCommand { get; }

        private bool _isZenMode;
        private WorkspaceLayoutSnapshot? _zenModeSavedLayout;

        /// <summary>
        /// フォーカスモード（Zen Mode）が有効かどうかを取得します
        /// </summary>
        public bool IsZenMode
        {
            get => _isZenMode;
            private set
            {
                if (_isZenMode != value)
                {
                    _isZenMode = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>
        /// フォーカスモード開始前に退避されたワークスペースペイン状態スナップショットを取得します
        /// </summary>
        internal WorkspaceLayoutSnapshot? ZenModeSavedLayout => _zenModeSavedLayout;

        /// <summary>
        /// フォーカスモード（Zen Mode）の有効／解除を切り替えるコマンドを取得します
        /// </summary>
        public ICommand ToggleZenModeCommand { get; }

        /// <summary>
        /// フォーカスモード（Zen Mode）を終了し直前のペイン状態へ復帰するコマンドを取得します
        /// </summary>
        public ICommand ExitZenModeCommand { get; }

        /// <summary>
        /// ワークスペースのレイアウトプリセット（鑑賞モード／歌詞・タグ編集モード／初期レイアウト）を適用するコマンドを取得します
        /// </summary>
        public ICommand ApplyLayoutPresetCommand { get; }

        private bool _isAlwaysOnTop;
        /// <summary>
        /// メインウィンドウを常に最前面（Always on Top）に表示するかどうかを取得または設定します
        /// </summary>
        public bool IsAlwaysOnTop
        {
            get => _isAlwaysOnTop;
            set
            {
                if (_isAlwaysOnTop != value)
                {
                    _isAlwaysOnTop = value;
                    OnPropertyChanged();
                    _uiSettingsService.UpdateSettings(settings => settings.IsAlwaysOnTop = value);
                }
            }
        }

        /// <summary>
        /// 常に手前に表示（Always on Top）を切り替えるコマンドを取得します
        /// </summary>
        public ICommand ToggleAlwaysOnTopCommand { get; }

        private bool _isBreadcrumbVisible = true;
        /// <summary>
        /// パンくずリストを表示するかどうかを取得または設定します
        /// </summary>
        public bool IsBreadcrumbVisible
        {
            get => _isBreadcrumbVisible;
            set => SetBreadcrumbVisible(value, persist: true);
        }

        private void SetBreadcrumbVisible(bool value, bool persist)
        {
            if (_isBreadcrumbVisible != value)
            {
                _isBreadcrumbVisible = value;
                OnPropertyChanged(nameof(IsBreadcrumbVisible));
                if (persist)
                {
                    _uiSettingsService.UpdateSettings(settings => settings.IsBreadcrumbBarVisible = value);
                }
            }
        }

        /// <summary>
        /// パンくずリストの表示 ON/OFF を切り替えるコマンドを取得します
        /// </summary>
        public ICommand ToggleBreadcrumbVisibilityCommand { get; }

        /// <summary>
        /// 中央ワークスペース上部のパンくずリストを管理するViewModelを取得します
        /// </summary>
        public BreadcrumbBarViewModel BreadcrumbBar { get; }

        private bool _isStatusBarVisible = true;
        /// <summary>
        /// メインウィンドウ最下端のステータスバー（フッター）を表示するかどうかを取得または設定します
        /// </summary>
        public bool IsStatusBarVisible
        {
            get => _isStatusBarVisible;
            set => SetStatusBarVisible(value, persist: true);
        }

        private void SetStatusBarVisible(bool value, bool persist)
        {
            if (_isStatusBarVisible != value)
            {
                _isStatusBarVisible = value;
                OnPropertyChanged(nameof(IsStatusBarVisible));
                if (persist)
                {
                    _uiSettingsService.UpdateSettings(settings => settings.IsStatusBarVisible = value);
                }
            }
        }

        /// <summary>
        /// 下部ステータスバーの表示 ON/OFF を切り替えるコマンドを取得します
        /// </summary>
        public ICommand ToggleStatusBarCommand { get; }

        /// <summary>
        /// メインウィンドウ最下端の IDE 風ステータスバーを管理するViewModelを取得します
        /// </summary>
        public StatusBarViewModel StatusBar { get; }

        private bool _isDarkTheme = true;
        /// <summary>
        /// 現在ダークテーマが適用されているかどうかを取得します
        /// </summary>
        public bool IsDarkTheme
        {
            get => _isDarkTheme;
            private set
            {
                if (_isDarkTheme != value)
                {
                    _isDarkTheme = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>
        /// テーマ（Dark / Light）を切り替えるコマンドを取得します
        /// </summary>
        public ICommand ToggleThemeCommand { get; }

        /// <summary>
        /// コマンドパレットを開くコマンドを取得します（後続 Sub Issue 連携用フック）
        /// </summary>
        public ICommand OpenCommandPaletteCommand { get; }

        /// <summary>
        /// 画面の表示データを手動で最新化するコマンドを取得します
        /// </summary>
        public ICommand RefreshWorkspaceCommand { get; }

        /// <summary>
        /// 画面データの手動リフレッシュ処理を実行中かどうかを取得します
        /// </summary>
        public bool IsRefreshing
        {
            get => _isRefreshing;
            private set
            {
                if (_isRefreshing != value)
                {
                    _isRefreshing = value;
                    OnPropertyChanged();
                    _refreshWorkspaceCommand.RaiseCanExecuteChanged();
                }
            }
        }

        /// <summary>
        /// フォルダ画面へ遷移してフォルダスキャンを開始するコマンドを取得します
        /// </summary>
        public ICommand ScanFolderCommand { get; }

        /// <summary>
        /// プレイリスト画面へ遷移して新規プレイリスト作成を開始するコマンドを取得します
        /// </summary>
        public ICommand CreatePlaylistCommand { get; }

        /// <summary>
        /// データ保存先フォルダをエクスプローラーで開くコマンドを取得します
        /// </summary>
        public ICommand OpenDataDirectoryCommand { get; }

        /// <summary>
        /// アプリケーション終了を要求するコマンドを取得します
        /// </summary>
        public ICommand ExitApplicationCommand { get; }

        /// <summary>
        /// ミニプレイヤーへの切り替えを要求するコマンドを取得します
        /// </summary>
        public ICommand SwitchToMiniPlayerCommand { get; }

        /// <summary>
        /// ペイン配置・レイアウトを初期状態へリセットするコマンドを取得します
        /// </summary>
        public ICommand ResetLayoutCommand { get; }

        /// <summary>
        /// 右側下部拡張タブ（歌詞 / ダッシュボード / タグ / LRCエディタ）へ直接遷移するコマンドを取得します
        /// </summary>
        public ICommand OpenRightExtensionTabCommand { get; }

        /// <summary>
        /// MCP サーバーの稼働状態を表示するコマンドを取得します
        /// </summary>
        public ICommand ShowMcpServerStatusCommand { get; }

        /// <summary>
        /// アプリ情報・ライセンス表示ダイアログを表示するコマンドを取得します
        /// </summary>
        public ICommand ShowAboutDialogCommand { get; }

        /// <summary>
        /// キーボードショートカット一覧ダイアログを表示するコマンドを取得します
        /// </summary>
        public ICommand ShowShortcutListCommand { get; }

        /// <summary>
        /// テスト用フック：フォルダをエクスプローラーで開く処理を差し替えます
        /// </summary>
        internal Action<string>? FolderOpenerOverride { get; set; }

        /// <summary>
        /// テスト用フック：テーマ適用処理を差し替えます
        /// </summary>
        internal Action<ThemeType>? ThemeApplierOverride { get; set; }

        /// <summary>
        /// テスト用フック：情報ダイアログ通知処理を差し替えます
        /// </summary>
        internal Action<string, string>? StatusDialogNotifierOverride { get; set; }

        /// <summary>
        /// テスト用フック：MCP サーバー状態確認専用ダイアログの表示処理を差し替えます
        /// </summary>
        internal Action<Views.McpServerStatusSnapshot, Func<Views.McpServerStatusSnapshot>>? McpServerStatusDialogOpenerOverride { get; set; }

        /// <summary>
        /// テスト用フック：アプリ情報・ライセンスダイアログの表示処理を差し替えます
        /// </summary>
        internal Action? AboutDialogOpenerOverride { get; set; }

        /// <summary>
        /// テスト用フック：キーボードショートカット一覧ダイアログの表示処理を差し替えます
        /// </summary>
        internal Action? ShortcutListDialogOpenerOverride { get; set; }

        /// <summary>
        /// テスト用フック：MCP IPC サーバーの稼働状態とパイプ名取得処理を差し替えます
        /// </summary>
        internal Func<(bool IsRunning, string? PipeName)>? McpServerStatusProviderOverride { get; set; }

        private bool _isRightPanelOpen;
        /// <summary>
        /// 右側タブパネルが開いているかどうかを示すプロパティ
        /// Falseの場合は画面上部にコンパクトプレイヤーが表示されます
        /// </summary>
        public bool IsRightPanelOpen
        {
            get => _isRightPanelOpen;
            set
            {
                if (_isRightPanelOpen != value)
                {
                    _isRightPanelOpen = value;
                    OnPropertyChanged();
                    NotifyRightExtensionVisibilityChanged();
                }
            }
        }

        /// <summary>
        /// 右側タブパネルの開閉状態を切り替えるコマンドを取得します
        /// </summary>
        public ICommand ToggleRightPanelCommand { get; }

        private bool _isPlayQueuePanelOpen;
        /// <summary>
        /// 再生キュースライドパネルが開いているかどうかを示すプロパティ
        /// </summary>
        public bool IsPlayQueuePanelOpen
        {
            get => _isPlayQueuePanelOpen;
            set
            {
                _isPlayQueuePanelOpen = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// 再生キュースライドパネルの開閉状態を切り替えるコマンドを取得します
        /// </summary>
        public ICommand TogglePlayQueuePanelCommand { get; }

        /// <summary>
        /// 再生キュースライドパネルを閉じるコマンドを取得します
        /// </summary>
        public ICommand ClosePlayQueuePanelCommand { get; }

        /// <summary>
        /// 再生キューからトラックを削除するコマンドを取得します
        /// </summary>
        public ICommand RemoveFromQueueCommand { get; }

        /// <summary>
        /// 再生キューを全クリアするコマンドを取得します
        /// </summary>
        public ICommand ClearQueueCommand { get; }

        /// <summary>
        /// 再生履歴を全クリアするコマンドを取得します
        /// </summary>
        public ICommand ClearHistoryCommand { get; }

        /// <summary>
        /// 再生履歴からトラックを削除するコマンドを取得します
        /// </summary>
        public ICommand RemoveFromHistoryCommand { get; }

        /// <summary>
        /// 履歴からトラックを即時再生するコマンドを取得します
        /// </summary>
        public ICommand PlayFromHistoryCommand { get; }

        /// <summary>
        /// 選択中のタブ（再生リストまたは履歴）に応じた全クリアを実行するコマンドを取得します
        /// </summary>
        public ICommand ClearCurrentTabCommand { get; }

        /// <summary>
        /// 再生キューのタブ（0: 再生リスト, 1: 履歴）を選択するコマンドを取得します
        /// </summary>
        public ICommand SelectQueueTabCommand { get; }


        private bool _isAlbumViewMaximized = true;
        /// <summary>
        /// 右側パネルのアルバム情報表示が最大化（全画面）モードかどうかを示すプロパティ
        /// Trueの場合は特大アートとフルハイトトラックリスト、Falseの場合は上部にコンパクトプレイヤーと下部に3タブ拡張領域を表示します
        /// </summary>
        public bool IsAlbumViewMaximized
        {
            get => _isAlbumViewMaximized;
            set
            {
                if (!value && !HasRightExtensionTarget)
                {
                    return;
                }

                if (_isAlbumViewMaximized != value)
                {
                    _isAlbumViewMaximized = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(CanToggleAlbumViewSizeMode));

                    if (!value && _activeRightExtensionPanel == RightExtensionPanelType.None)
                    {
                        _activeRightExtensionPanel = RightExtensionPanelType.Lyrics;
                        OnPropertyChanged(nameof(ActiveRightExtensionPanel));
                        NotifyRightExtensionTabPropertiesChanged();
                    }

                    NotifyRightExtensionVisibilityChanged();
                    RaiseRightExtensionCommandsCanExecuteChanged();
                }
            }
        }

        /// <summary>
        /// 現在再生中の楽曲が存在するかどうかを取得します
        /// </summary>
        public bool HasCurrentTrack => CurrentTrack != null;

        /// <summary>
        /// 右側拡張領域を表示するための対象楽曲（再生中または右クリック選択曲）が存在するかどうかを取得します
        /// </summary>
        public bool HasRightExtensionTarget =>
            CurrentTrack != null
            || ListeningStats?.TargetTrack != null
            || LrcGenerator?.TargetTrack != null
            || SmartTags?.TargetTrack != null
            || _selectedTagsTargetTrack != null;

        /// <summary>
        /// 右上の拡大／縮小ボタンが実行可能かどうかを取得します（未再生時は最大化からコンパクト表示へ開けません）
        /// </summary>
        public bool CanToggleAlbumViewSizeMode => !IsAlbumViewMaximized || HasCurrentTrack;

        /// <summary>
        /// 右側アルバム表示のサイズモード（最大化 / コンパクト）を切り替えるコマンドを取得します
        /// </summary>
        public ICommand ToggleAlbumViewSizeModeCommand { get; }

        /// <summary>
        /// 右側タブ下部拡張領域に現在選択されている排他パネル種別を取得または設定します
        /// </summary>
        public RightExtensionPanelType ActiveRightExtensionPanel
        {
            get => _activeRightExtensionPanel;
            set
            {
                if (_activeRightExtensionPanel != value)
                {
                    _activeRightExtensionPanel = value;
                    OnPropertyChanged();
                    NotifyRightExtensionTabPropertiesChanged();
                    NotifyRightExtensionVisibilityChanged();
                }
            }
        }

        /// <summary>
        /// 右側タブ下部拡張領域全体（3タブバー含む）が表示中かどうかを取得します
        /// </summary>
        public bool IsRightExtensionAreaVisible => IsRightPanelOpen && !IsAlbumViewMaximized;

        /// <summary>
        /// 3タブバー上で「歌詞」タブが選択状態かどうかを取得します（LRC 自動生成パネル表示中もアクティブ扱い）
        /// </summary>
        public bool IsLyricsTabSelected =>
            _activeRightExtensionPanel is RightExtensionPanelType.Lyrics or RightExtensionPanelType.LrcGenerator;

        /// <summary>
        /// 3タブバー上で「ダッシュボード」タブが選択状態かどうかを取得します
        /// </summary>
        public bool IsDashboardTabSelected => _activeRightExtensionPanel == RightExtensionPanelType.Dashboard;

        /// <summary>
        /// 3タブバー上で「タグ」タブが選択状態かどうかを取得します
        /// </summary>
        public bool IsTagsTabSelected => _activeRightExtensionPanel == RightExtensionPanelType.Tags;

        /// <summary>
        /// 歌詞パネルが選択状態かどうかを取得します
        /// </summary>
        public bool IsLyricsPanelVisible => _activeRightExtensionPanel == RightExtensionPanelType.Lyrics;

        /// <summary>
        /// 歌詞パネルが画面上に実際に表示されているかどうかを取得します（非表示時は Collapsed 連動）
        /// </summary>
        public bool IsLyricsViewVisible => IsRightExtensionAreaVisible && IsLyricsPanelVisible;

        /// <summary>
        /// LRC 自動生成パネルが選択状態かどうかを取得します
        /// </summary>
        public bool IsLrcGeneratorPanelVisible => _activeRightExtensionPanel == RightExtensionPanelType.LrcGenerator;

        /// <summary>
        /// LRC 自動生成パネルが画面上に実際に表示されているかどうかを取得します（非表示時は Collapsed 連動）
        /// </summary>
        public bool IsLrcGeneratorViewVisible => IsRightExtensionAreaVisible && IsLrcGeneratorPanelVisible;

        /// <summary>
        /// ダッシュボードパネルが選択状態かどうかを取得します
        /// </summary>
        public bool IsDashboardPanelVisible => _activeRightExtensionPanel == RightExtensionPanelType.Dashboard;

        /// <summary>
        /// ダッシュボードパネルが画面上に実際に表示されているかどうかを取得します（非表示時は Collapsed 連動）
        /// </summary>
        public bool IsDashboardViewVisible => IsRightExtensionAreaVisible && IsDashboardPanelVisible;

        /// <summary>
        /// タグパネルが選択状態かどうかを取得します
        /// </summary>
        public bool IsTagsPanelVisible => _activeRightExtensionPanel == RightExtensionPanelType.Tags;

        /// <summary>
        /// タグパネルが画面上に実際に表示されているかどうかを取得します（非表示時は Collapsed 連動）
        /// </summary>
        public bool IsTagsViewVisible => IsRightExtensionAreaVisible && IsTagsPanelVisible;

        /// <summary>
        /// タグパネルの表示対象楽曲（右クリック指定曲、未指定時は現在再生中楽曲）を取得します
        /// </summary>
        public Track? TagsTargetTrack => _selectedTagsTargetTrack ?? CurrentTrack;

        /// <summary>
        /// タグパネルで再生中以外の楽曲を表示しているかどうかを取得します
        /// </summary>
        public bool IsTagsShowingNonPlayingTrack =>
            _selectedTagsTargetTrack != null && !IsSameTrack(_selectedTagsTargetTrack, CurrentTrack);

        /// <summary>
        /// タグパネルで「再生中の曲に戻す」操作が可能かどうかを取得します
        /// </summary>
        public bool CanReturnTagsToPlayingTrack => IsTagsShowingNonPlayingTrack && CurrentTrack != null;

        /// <summary>
        /// タグパネルの対象楽曲タイトル表示文字列を取得します
        /// </summary>
        public string TagsTargetTrackTitle =>
            string.IsNullOrWhiteSpace(TagsTargetTrack?.Title) ? "楽曲が選択されていません" : TagsTargetTrack.Title;

        /// <summary>
        /// タグパネルの対象楽曲アーティスト表示文字列を取得します
        /// </summary>
        public string TagsTargetTrackArtist =>
            string.IsNullOrWhiteSpace(TagsTargetTrack?.Artist) ? string.Empty : TagsTargetTrack.Artist;

        /// <summary>
        /// 右側タブ下部拡張領域のタブ（歌詞 / ダッシュボード / タグ）を切り替えるコマンドを取得します
        /// </summary>
        public ICommand SelectRightExtensionTabCommand { get; }

        /// <summary>
        /// 指定楽曲（未指定時は現在再生中楽曲）を対象にダッシュボードタブを開くコマンドを取得します
        /// </summary>
        public ICommand OpenTrackDashboardCommand { get; }

        /// <summary>
        /// 指定楽曲（未指定時は現在再生中楽曲）を対象にタグタブを開くコマンドを取得します
        /// </summary>
        public ICommand OpenTrackTagsCommand { get; }

        /// <summary>
        /// タグタブの表示対象を現在再生中の楽曲へ戻すコマンドを取得します
        /// </summary>
        public ICommand ReturnTagsToPlayingTrackCommand { get; }

        /// <summary>
        /// 指定楽曲（未指定時は現在再生中楽曲）を対象に LRC 自動生成パネルを開くコマンドを取得します
        /// </summary>
        public ICommand OpenLrcGeneratorCommand { get; }

        private bool _isLibraryVisible = true;
        private bool _isFolderViewVisible;

        private string _playbackListName = "No Album Selected";

        /// <summary>
        /// 再生リストの名称（アルバム名やプレイリスト名）。
        /// </summary>
        public string PlaybackListName
        {
            get => PlayerControl?.PlaybackListName ?? _playbackListName;
            set
            {
                _playbackListName = value;
                if (PlayerControl != null)
                {
                    PlayerControl.PlaybackListName = value;
                }
                OnPropertyChanged();
            }
        }

        private string _playbackListSubtitle = "";

        /// <summary>
        /// 再生リストのサブタイトル（アーティスト名など）。
        /// </summary>
        public string PlaybackListSubtitle
        {
            get => PlayerControl?.PlaybackListSubtitle ?? _playbackListSubtitle;
            set
            {
                _playbackListSubtitle = value;
                if (PlayerControl != null)
                {
                    PlayerControl.PlaybackListSubtitle = value;
                }
                OnPropertyChanged();
            }
        }

        private ObservableCollection<Track> _playbackListTracks = new ObservableCollection<Track>();

        /// <summary>
        /// 現在画面の右ペインに表示されているトラックのコレクション（アルバム・プレイリスト）。
        /// </summary>
        public ObservableCollection<Track> PlaybackListTracks
        {
            get => PlayerControl?.PlaybackListTracks ?? _playbackListTracks;
            set
            {
                _playbackListTracks = value;
                if (PlayerControl != null)
                {
                    PlayerControl.PlaybackListTracks = value;
                }
                OnPropertyChanged();
                OnPropertyChanged(nameof(PlaybackListTrackItems));
                OnPropertyChanged(nameof(PlaybackListTracksCountText));
                OnPropertyChanged(nameof(TotalPlaybackListCount));
            }
        }

        /// <summary>
        /// 現在画面の右ペインに表示されているトラックの表示用 ViewModel コレクション
        /// </summary>
        public ObservableCollection<TrackItemViewModel> PlaybackListTrackItems =>
            PlayerControl?.PlaybackListTrackItems ?? new ObservableCollection<TrackItemViewModel>();

        /// <summary>
        /// トラックリストの総曲数表示文字列（例: "Tracklist (9 tracks)"）。
        /// </summary>
        public string PlaybackListTracksCountText => PlayerControl?.PlaybackListTracksCountText ?? ((PlaybackListTracks?.Count ?? 0) == 1 ? "Tracklist (1 track)" : $"Tracklist ({PlaybackListTracks?.Count ?? 0} tracks)");

        /// <summary>
        /// 右側再生リストの実際の残り総曲数（ウィンドウ上限 100 ではなく未補充バックログを含む総数）。
        /// </summary>
        public int TotalPlaybackListCount => PlayerControl?.TotalPlaybackListCount ?? (PlaybackListTracks?.Count ?? 0);

        private ObservableCollection<Track> _playQueue = new ObservableCollection<Track>();

        /// <summary>
        /// 実際の再生予定キュー。
        /// </summary>
        public ObservableCollection<Track> PlayQueue
        {
            get => PlayerControl?.PlayQueue ?? _playQueue;
            set
            {
                _playQueue = value;
                if (PlayerControl != null)
                {
                    PlayerControl.PlayQueue = value;
                }
                OnPropertyChanged();
                OnPropertyChanged(nameof(TotalPlayQueueCount));
            }
        }

        /// <summary>
        /// 再生キュー全体の残り総曲数（予約キュー残り総曲数＋アルバム残り総曲数）。
        /// </summary>
        public int TotalPlayQueueCount => PlayerControl?.TotalPlayQueueCount ?? (PlayQueue?.Count ?? 0);

        /// <summary>
        /// 予約キューの実際の残り総曲数（ウィンドウ上限 100 ではなく未補充バックログを含む総数）。
        /// </summary>
        public int RemainingUserQueueCount => PlayerControl?.RemainingUserQueueCount ?? (UserQueue?.Count ?? 0);

        /// <summary>
        /// アルバム残り曲キューの実際の残り総曲数（ウィンドウ上限 100 ではなく未補充バックログを含む総数）。
        /// </summary>
        public int RemainingAlbumQueueCount => PlayerControl?.RemainingAlbumQueueCount ?? (AlbumQueue?.Count ?? 0);

        /// <summary>
        /// ユーザーが手動で追加した予約キュー
        /// </summary>
        public ObservableCollection<Track> UserQueue => PlayerControl?.UserQueue ?? new ObservableCollection<Track>();

        /// <summary>
        /// ユーザーが手動で追加した予約キューの表示用 ViewModel コレクション
        /// </summary>
        public ObservableCollection<TrackItemViewModel> UserQueueItems =>
            PlayerControl?.UserQueueItems ?? new ObservableCollection<TrackItemViewModel>();

        /// <summary>
        /// アルバムから引き続いて再生される予定のキュー
        /// </summary>
        public ObservableCollection<Track> AlbumQueue => PlayerControl?.AlbumQueue ?? new ObservableCollection<Track>();

        /// <summary>
        /// アルバムから引き続いて再生される予定のキューの表示用 ViewModel コレクション
        /// </summary>
        public ObservableCollection<TrackItemViewModel> AlbumQueueItems =>
            PlayerControl?.AlbumQueueItems ?? new ObservableCollection<TrackItemViewModel>();

        /// <summary>
        /// 予約キューが存在するかどうか
        /// </summary>
        public bool HasUserQueue => PlayerControl?.HasUserQueue ?? false;

        /// <summary>
        /// アルバムキューが存在するかどうか
        /// </summary>
        public bool HasAlbumQueue => PlayerControl?.HasAlbumQueue ?? false;

        /// <summary>
        /// 予約キュー曲数表示テキスト
        /// </summary>
        public string UserQueueCountText => PlayerControl?.UserQueueCountText ?? "0 tracks";

        /// <summary>
        /// アルバムキュータイトル
        /// </summary>
        public string AlbumQueueTitle => PlayerControl?.AlbumQueueTitle ?? "アルバムの残り曲";

        /// <summary>
        /// アルバムキュー曲数表示テキスト
        /// </summary>
        public string AlbumQueueCountText => PlayerControl?.AlbumQueueCountText ?? "0 tracks";

        /// <summary>
        /// 予約キューのみを全クリアするコマンド
        /// </summary>
        public ICommand? ClearUserQueueCommand => PlayerControl?.ClearUserQueueCommand;

        /// <summary>
        /// 予約キュー内の指定インデックスにあるトラックを別の位置へ移動します
        /// </summary>
        /// <param name="fromIndex">移動元のインデックス（0始まり）</param>
        /// <param name="toIndex">移動先のインデックス（0始まり）</param>
        public void MoveUserQueueItem(int fromIndex, int toIndex)
        {
            PlayerControl?.MoveUserQueueItem(fromIndex, toIndex);
        }

        /// <summary>
        /// アルバム残り曲キュー内の指定インデックスにあるトラックを別の位置へ移動します
        /// </summary>
        /// <param name="fromIndex">移動元のインデックス（0始まり）</param>
        /// <param name="toIndex">移動先のインデックス（0始まり）</param>
        public void MoveAlbumQueueItem(int fromIndex, int toIndex)
        {
            PlayerControl?.MoveAlbumQueueItem(fromIndex, toIndex);
        }

        /// <summary>
        /// アルバム残り曲キューの指定トラックを予約キューの指定位置へ昇格移動します
        /// </summary>
        /// <param name="fromAlbumIndex">移動元のアルバムキューインデックス（0始まり）</param>
        /// <param name="toUserIndex">移動先の予約キュー挿入インデックス（0始まり）</param>
        public void MoveAlbumQueueItemToUserQueue(int fromAlbumIndex, int toUserIndex)
        {
            PlayerControl?.MoveAlbumQueueItemToUserQueue(fromAlbumIndex, toUserIndex);
        }

        /// <summary>
        /// 最後に再生コマンド（旧: キューに追加）
        /// </summary>
        public ICommand? PlayLastCommand => PlayerControl?.PlayLastCommand;

        private ObservableCollection<Track> _playHistory = new ObservableCollection<Track>();

        /// <summary>
        /// 再生終了した楽曲の履歴コレクション。
        /// </summary>
        public ObservableCollection<Track> PlayHistory
        {
            get => PlayerControl?.PlayHistory ?? _playHistory;
            set
            {
                _playHistory = value;
                if (PlayerControl != null)
                {
                    PlayerControl.PlayHistory = value;
                }
                OnPropertyChanged();
                OnPropertyChanged(nameof(PlayHistoryItems));
            }
        }

        /// <summary>
        /// 再生終了した楽曲の履歴表示用 ViewModel コレクション。
        /// </summary>
        public ObservableCollection<TrackItemViewModel> PlayHistoryItems =>
            PlayerControl?.PlayHistoryItems ?? new ObservableCollection<TrackItemViewModel>();

        private int _selectedQueueTabIndex;

        /// <summary>
        /// 再生キューパネルで選択されているタブのインデックス（0: 再生リスト, 1: 履歴）
        /// </summary>
        public int SelectedQueueTabIndex
        {
            get => PlayerControl?.SelectedQueueTabIndex ?? _selectedQueueTabIndex;
            set
            {
                _selectedQueueTabIndex = value;
                if (PlayerControl != null)
                {
                    PlayerControl.SelectedQueueTabIndex = value;
                }
                OnPropertyChanged();
            }
        }

        private BitmapImage? _defaultNowPlayingImage;

        private Track? _lastPlayedTrack;
        private Album? _lastPlayedAlbum;

        // ... (existing code) ...

        /// <summary>
        /// ViewModelの初期化を行い、各サービスのインスタンス生成、データの読み込み、コマンドの初期化を行います。
        /// </summary>
        public MainViewModel()
            : this(dataDirectoryProvider: null, dataDirectoryMigrationService: null, logConfigurationManager: null)
        {
        }

        /// <summary>
        /// DI コンテナからデータディレクトリ・ログ設定関連サービスを受け取り、ViewModel を初期化します。
        /// </summary>
        /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ（任意）</param>
        /// <param name="dataDirectoryMigrationService">データディレクトリ移行サービス（任意）</param>
        /// <param name="logConfigurationManager">ログ出力構成マネージャ（任意）</param>
        [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
        public MainViewModel(
            IDataDirectoryProvider? dataDirectoryProvider,
            IDataDirectoryMigrationService? dataDirectoryMigrationService,
            ILogConfigurationManager? logConfigurationManager = null)
        {
            _dataDirectoryProvider = dataDirectoryProvider
                ?? (App.ServiceProvider != null
                    ? Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<IDataDirectoryProvider>(App.ServiceProvider)
                    : null);
            _dataDirectoryMigrationService = dataDirectoryMigrationService
                ?? (App.ServiceProvider != null
                    ? Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<IDataDirectoryMigrationService>(App.ServiceProvider)
                    : null);
            _logConfigurationManager = logConfigurationManager
                ?? (App.ServiceProvider != null
                    ? Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<ILogConfigurationManager>(App.ServiceProvider)
                    : null);

            var resolvedToastService = App.ServiceProvider != null
                ? Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<IToastService>(App.ServiceProvider)
                : null;
            if (resolvedToastService != null)
            {
                _toastService = resolvedToastService;
            }
            else
            {
                _toastService = new ToastService();
                _ownsToastService = true;
            }

            DismissToastCommand = new RelayCommand(parameter =>
            {
                if (parameter is Guid id)
                {
                    _toastService.Dismiss(id);
                }
                else if (parameter is ToastNotification notification)
                {
                    _toastService.Dismiss(notification.Id);
                }
            });

            if (App.ServiceProvider != null)
            {
                PlayerControl = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Presentation.ViewModels.PlayerControlViewModel>(App.ServiceProvider);
                Library = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Presentation.ViewModels.LibraryViewModel>(App.ServiceProvider);
                Playlist = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Presentation.ViewModels.PlaylistViewModel>(App.ServiceProvider);
                Equalizer = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Presentation.ViewModels.EqualizerViewModel>(App.ServiceProvider);
                DeviceSync = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Presentation.ViewModels.DeviceSyncViewModel>(App.ServiceProvider);
                NowPlaying = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Presentation.ViewModels.NowPlayingViewModel>(App.ServiceProvider);
            }

            _settingsService = ResolveService<ISettingsService>();
            _uiSettingsService = ResolveService<IUiSettingsService>();
            var resolvedAudioService = App.ServiceProvider?.GetService<IAudioService>();
            if (resolvedAudioService != null)
            {
                _audioService = resolvedAudioService;
                _audioServiceOwnedByFallbackProvider = false;
            }
            else
            {
                _audioService = ResolveService<IAudioService>();
                _audioServiceOwnedByFallbackProvider = true;
            }
            _audioApplicationService = App.ServiceProvider?.GetService<AudioApplicationService>()
                ?? AudioApplicationServiceFactory.CreateForAudioService(_audioService, ResolveService<IEventBus>());
            _metadataExtractor = App.ServiceProvider?.GetService<IMetadataExtractor>()
                ?? AppCompositionRoot.CreateDefaultMetadataExtractor();
            _fileSystemService = App.ServiceProvider?.GetService<IFileSystemService>() ?? DefaultFileSystemService.Instance;
            _libraryService = App.ServiceProvider?.GetService<LibraryApplicationService>();
            if (Playlist != null)
            {
                Playlist.IsPlaylistPinnedResolver = IsPlaylistPinned;
                Playlist.PinToggleRequested = TogglePinPlaylist;
                Playlist.PlaylistsChanged += OnPlaylistsChanged;
                Playlist.PlaylistDeleted += OnPlaylistDeleted;
                Playlist.PropertyChanged += OnPlaylistViewModelPropertyChanged;
                Playlist.ViewRequested += viewType =>
                {
                    CurrentViewType = viewType;
                };
                Playlist.PlaybackRequested += (tracks, name, subtitle) =>
                {
                    ApplyPlaybackList(tracks, name, subtitle);
                };
            }

            if (PlayerControl == null)
            {
#pragma warning disable CA2000 // オブジェクトの破棄
                PlayerControl = new Presentation.ViewModels.PlayerControlViewModel(
                    _audioService,
                    ResolveService<IAudioEngine>(),
                    ResolveService<IEventBus>(),
                    _settingsService,
                    appAudioService: _audioApplicationService,
                    toastService: _toastService,
                    metadataExtractor: _metadataExtractor,
                    fileSystemService: _fileSystemService,
                    uiSettingsService: _uiSettingsService);
#pragma warning restore CA2000 // オブジェクトの破棄
            }

            if (PlayerControl != null)
            {
                SpectrumAnalyzer = PlayerControl.SpectrumAnalyzer;
                PlayerControl.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName != null)
                    {
                        OnPropertyChanged(e.PropertyName);
                    }
                };
                PlayerControl.TrackPlayHandler = track =>
                {
                    if (IsPlaylistTracksVisible && Playlist is { PlaylistTracks.Count: > 0 } playlistViewModel && playlistViewModel.PlaylistTracks.Contains(track))
                    {
                        PlayerControl.SetPlaybackList(playlistViewModel.PlaylistTracks, playlistViewModel.CurrentPlaylistName, "Playlist", startTrack: track);
                        return false;
                    }
                    var album = Albums.FirstOrDefault(a => a.Tracks.Contains(track));
                    if (album != null)
                    {
                        PlayerControl.SetPlaybackList(album.Tracks, album.Title, album.Artist, startTrack: track);
                        return false;
                    }
                    return false;
                };
                PlayerControl.FavoriteToggleRequested = track => ToggleFavorite(track);
                PlayerControl.TrackChanged += track =>
                {
                    if (track != null)
                    {
                        CurrentAlbum = Albums.FirstOrDefault(a => a.Tracks.Contains(track));
                    }
                    else
                    {
                        CurrentAlbum = null;
                    }
                };
            }

            Domain.Repositories.ITrackRepository? sharedTrackRepo = App.ServiceProvider?.GetService<Domain.Repositories.ITrackRepository>();
            if (Library == null)
            {
#pragma warning disable CA2000 // オブジェクトの破棄
                var libraryService = _libraryService ?? ResolveService<LibraryApplicationService>();
                sharedTrackRepo ??= ResolveService<Domain.Repositories.ITrackRepository>();
                Library = new Presentation.ViewModels.LibraryViewModel(
                    libraryService,
                    _audioService,
                    _settingsService,
                    Playlist,
                    toastService: _toastService,
                    fileSystemService: _fileSystemService,
                    uiSettingsService: _uiSettingsService,
                    audioApplicationService: _audioApplicationService);
#pragma warning restore CA2000 // オブジェクトの破棄
            }

            if (Library != null)
            {
                if (Playlist != null)
                {
                    Playlist.TrackItemResolver = Library.GetOrCreateTrackItem;
                }

                if (PlayerControl != null)
                {
                    PlayerControl.TrackItemResolver = Library.GetOrCreateTrackItem;
                }

                Library.PlaybackRequested += (tracks, startTrack, name, subtitle) =>
                {
                    ApplyPlaybackList(tracks, name, subtitle, startTrack);
                };
                Library.EnqueueRequested += (tracks, playNext) =>
                {
                    _audioApplicationService.EnqueueTracks(tracks, playNext);
                };
                Library.FavoriteToggled += track =>
                {
                    if (track == CurrentTrack)
                    {
                        OnPropertyChanged(nameof(CurrentTrack));
                        OnPropertyChanged(nameof(CurrentTrackItem));
                    }
                };
                Library.TrackRemoved += track =>
                {
                    Playlist?.RemoveDisplayedTrack(track);
                    if (PlayerControl != null)
                    {
                        PlayerControl.RemoveTrackFromPlaybackList(track);
                    }
                    else
                    {
                        PlaybackListTracks.Remove(track);
                    }
                };
                Library.AlbumRemoved += album =>
                {
                    if (album == null)
                    {
                        return;
                    }

                    if (PlayerControl != null)
                    {
                        var remainingPaths = Library?.Tracks?
                            .Where(t => !string.IsNullOrWhiteSpace(t.FilePath.Value))
                            .Select(t => t.FilePath.Value)
                            .ToHashSet(StringComparer.OrdinalIgnoreCase);

                        foreach (var track in album.Tracks)
                        {
                            if (remainingPaths != null && !string.IsNullOrWhiteSpace(track.FilePath.Value) && remainingPaths.Contains(track.FilePath.Value))
                            {
                                continue;
                            }

                            Playlist?.RemoveDisplayedTrack(track);
                            PlayerControl.RemoveTrackFromPlaybackList(track);
                        }
                    }
                    else
                    {
                        RemoveTracksNotInLibrary(album, Library?.Tracks, Playlist, PlaybackListTracks);
                    }
                };
                Library.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == nameof(Library.IsLoading))
                    {
                        OnPropertyChanged(nameof(IsLoading));
                        OnPropertyChanged(nameof(IsMainLoadingOverlayVisible));
                    }
                };
                Library.AlbumDetailRequested += OnLibraryAlbumDetailRequested;
                Library.FolderScanRequested += OnLibraryFolderScanRequested;
            }

            var resolvedAlbumDetail = App.ServiceProvider != null
                ? Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Presentation.ViewModels.AlbumDetailViewModel>(App.ServiceProvider)
                : null;
            if (resolvedAlbumDetail != null)
            {
                AlbumDetail = resolvedAlbumDetail;
                _ownsAlbumDetail = false;
            }
            else
            {
                AlbumDetail = new Presentation.ViewModels.AlbumDetailViewModel(
                    Library!,
                    _audioService,
                    Playlist,
                    metadataExtractor: _metadataExtractor);
                _ownsAlbumDetail = true;
            }

            AlbumDetail.PlaybackRequested += OnAlbumDetailPlaybackRequested;
            AlbumDetail.EnqueueRequested += OnAlbumDetailEnqueueRequested;
            AlbumDetail.BackRequested += OnAlbumDetailBackRequested;

            var resolvedAllSongs = App.ServiceProvider != null
                ? Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Presentation.ViewModels.AllSongsViewModel>(App.ServiceProvider)
                : null;
            if (resolvedAllSongs != null)
            {
                AllSongs = resolvedAllSongs;
                _ownsAllSongs = false;
            }
            else
            {
                AllSongs = new Presentation.ViewModels.AllSongsViewModel(Library!, _audioService, _audioApplicationService);
                _ownsAllSongs = true;
            }

            AllSongs.PlaybackRequested += OnAllSongsPlaybackRequested;
            AllSongs.EnqueueRequested += OnAllSongsEnqueueRequested;
            AllSongs.GenerateLrcRequested += OpenLrcGenerator;

            var resolvedFavorites = App.ServiceProvider != null
                ? Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Presentation.ViewModels.FavoritesViewModel>(App.ServiceProvider)
                : null;
            if (resolvedFavorites != null)
            {
                Favorites = resolvedFavorites;
                _ownsFavorites = false;
            }
            else
            {
                Favorites = new Presentation.ViewModels.FavoritesViewModel(Library!, _audioService, _audioApplicationService);
                _ownsFavorites = true;
            }

            Favorites.PlaybackRequested += OnAllSongsPlaybackRequested;
            Favorites.EnqueueRequested += OnAllSongsEnqueueRequested;
            Favorites.GenerateLrcRequested += OpenLrcGenerator;

            var resolvedArtists = App.ServiceProvider != null
                ? Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Presentation.ViewModels.ArtistsViewModel>(App.ServiceProvider)
                : null;
            if (resolvedArtists != null)
            {
                Artists = resolvedArtists;
                _ownsArtists = false;
            }
            else
            {
                Artists = new Presentation.ViewModels.ArtistsViewModel(Library!, _audioService, _audioApplicationService);
                _ownsArtists = true;
            }

            Artists.PlaybackRequested += OnArtistsPlaybackRequested;
            Artists.EnqueueRequested += OnArtistsEnqueueRequested;

            ListeningStatsApplicationService sharedListeningStatsService = ResolveService<ListeningStatsApplicationService>();
            _listeningStatsService = sharedListeningStatsService;

            var resolvedRecent = App.ServiceProvider?.GetService<Presentation.ViewModels.RecentViewModel>();
            if (resolvedRecent != null)
            {
                Recent = resolvedRecent;
                _ownsRecent = false;
            }
            else
            {
                var fallbackLibraryService = _libraryService ?? ResolveService<LibraryApplicationService>();
                Recent = new Presentation.ViewModels.RecentViewModel(
                    sharedListeningStatsService,
                    Library!,
                    _audioService,
                    toastService: _toastService,
                    libraryService: fallbackLibraryService);
                _ownsRecent = true;
            }

            Recent.PlaybackRequested += OnRecentPlaybackRequested;
            Recent.EnqueueRequested += OnRecentEnqueueRequested;

            var resolvedLyrics = App.ServiceProvider?.GetService<Presentation.ViewModels.LyricsViewModel>();
            _uiDispatcher = App.ServiceProvider?.GetService<IUiDispatcher>();
            IUiDispatcher sharedUiDispatcher = _uiDispatcher
                ?? new Presentation.Services.WpfUiDispatcher();
            if (resolvedLyrics != null)
            {
                Lyrics = resolvedLyrics;
                _ownsLyrics = false;
            }
            else
            {
                var lyricsEventBus = ResolveService<IEventBus>();
                var sharedLyricsAppService = ResolveService<LyricsApplicationService>();
                Lyrics = new Presentation.ViewModels.LyricsViewModel(
                    _audioService,
                    lyricsEventBus,
                    sharedLyricsAppService,
                    sharedUiDispatcher);
                _ownsLyrics = true;
            }

            Lyrics.CloseRequested += OnLyricsCloseRequested;
            Lyrics.GenerateLrcRequested += OpenLrcGenerator;

            var resolvedLrcGenerator = App.ServiceProvider?.GetService<Presentation.ViewModels.LrcGeneratorViewModel>();
            if (resolvedLrcGenerator != null)
            {
                LrcGenerator = resolvedLrcGenerator;
                _ownsLrcGenerator = false;
            }
            else
            {
                var lrcGenAppService = ResolveService<LrcGenerationApplicationService>();
                LrcGenerator = new Presentation.ViewModels.LrcGeneratorViewModel(
                    lrcGenAppService,
                    _audioService,
                    sharedUiDispatcher,
                    _settingsService,
                    _toastService);
                _ownsLrcGenerator = true;
            }

            LrcGenerator.BackToLyricsRequested += OnLrcGeneratorBackToLyricsRequested;
            LrcGenerator.CloseRequested += OnLrcGeneratorCloseRequested;

            var resolvedListeningStats = App.ServiceProvider?.GetService<Presentation.ViewModels.ListeningStatsViewModel>();
            if (resolvedListeningStats != null)
            {
                ListeningStats = resolvedListeningStats;
                _ownsListeningStats = false;
            }
            else
            {
                ListeningStats = new Presentation.ViewModels.ListeningStatsViewModel(
                    sharedListeningStatsService,
                    _audioService,
                    sharedUiDispatcher,
                    Library);
                _ownsListeningStats = true;
            }

            var sharedSmartTagsService = ResolveService<SmartTagsApplicationService>();
            _smartTagsService = sharedSmartTagsService;
            var resolvedSmartTags = App.ServiceProvider?.GetService<Presentation.ViewModels.SmartTagsViewModel>();
            if (resolvedSmartTags != null)
            {
                SmartTags = resolvedSmartTags;
                _ownsSmartTags = false;
            }
            else
            {
                SmartTags = new Presentation.ViewModels.SmartTagsViewModel(
                    sharedSmartTagsService,
                    _audioService,
                    sharedUiDispatcher,
                    Library,
                    _toastService);
                _ownsSmartTags = true;
            }

            SmartTags.PlaybackRequested += OnSmartTagsPlaybackRequested;
            SmartTags.PropertyChanged += OnSmartTagsPropertyChanged;

            var resolvedLibraryStats = App.ServiceProvider?.GetService<Presentation.ViewModels.LibraryStatsViewModel>();
            if (resolvedLibraryStats != null)
            {
                LibraryStats = resolvedLibraryStats;
                _ownsLibraryStats = false;
            }
            else
            {
                var libraryStatsAppService = ResolveService<LibraryStatsApplicationService>();
                LibraryStats = new Presentation.ViewModels.LibraryStatsViewModel(
                    libraryStatsAppService,
                    sharedListeningStatsService,
                    Library!,
                    _audioService,
                    sharedUiDispatcher,
                    Playlist,
                    _toastService);
                _ownsLibraryStats = true;
            }

            LibraryStats.PlaybackRequested += OnLibraryStatsPlaybackRequested;
            LibraryStats.EnqueueRequested += OnLibraryStatsEnqueueRequested;
            LibraryStats.ArtistNavigationRequested += OnLibraryStatsArtistNavigationRequested;
            LibraryStats.AlbumNavigationRequested += OnLibraryStatsAlbumNavigationRequested;
            AllSongs.IsActiveView = CurrentViewType == ViewType.AllSongs;
            Favorites.IsActiveView = CurrentViewType == ViewType.Favorites;
            Artists.IsActiveView = CurrentViewType == ViewType.Artists;
            Recent.IsActiveView = CurrentViewType == ViewType.Recent;
            LibraryStats.IsActiveView = CurrentViewType == ViewType.ListeningStats;

            var appSettings = SettingsSyncRunner.LoadSettings(_settingsService);
            _audioService.UpdateAudioProperties(appSettings.Playback.SampleRate, appSettings.Playback.AudioBufferSizeMs);

            _audioService.TrackChanged += OnTrackChanged;
            _audioService.PlaybackStateChanged += OnPlaybackStateChanged;
            _audioService.PlaylistChanged += OnPlaylistChanged;
            _audioService.VolumeChanged += OnVolumeChanged;

            LoadDefaultImages();
            NowPlayingImage = _defaultNowPlayingImage;
            MiniPlayerAlbumArtImage = _defaultNowPlayingImage;

            Folder = Library != null
                ? new FolderViewModel(_settingsService, Library, fileSystemService: _fileSystemService)
                : new FolderViewModel(_settingsService, path => LoadLibrary(path), fileSystemService: _fileSystemService);
            // 再生制御系コマンド（PlayerControlViewModelへ完全委譲）
            TogglePlayPauseCommand = PlayerControl!.TogglePlayPauseCommand;
            StopCommand = PlayerControl!.StopCommand;
            NextCommand = PlayerControl!.NextCommand;
            PreviousCommand = PlayerControl!.PreviousCommand;
            PlayTrackCommand = PlayerControl!.PlayTrackCommand;
            PlayNextCommand = PlayerControl!.PlayNextCommand;
            EnqueueTrackCommand = PlayerControl!.EnqueueTrackCommand;
            PlayFromQueueCommand = PlayerControl!.PlayFromQueueCommand;
            ToggleMiniPlayerQueueCommand = PlayerControl!.ToggleMiniPlayerQueueCommand;
            CloseMiniPlayerQueueCommand = PlayerControl!.CloseMiniPlayerQueueCommand;
            RemoveFromQueueCommand = PlayerControl!.RemoveFromQueueCommand;
            ClearQueueCommand = PlayerControl!.ClearQueueCommand;
            ClearHistoryCommand = PlayerControl!.ClearHistoryCommand;
            RemoveFromHistoryCommand = PlayerControl!.RemoveFromHistoryCommand;
            PlayFromHistoryCommand = PlayerControl!.PlayFromHistoryCommand;
            ClearCurrentTabCommand = PlayerControl!.ClearCurrentTabCommand;
            SelectQueueTabCommand = PlayerControl!.SelectQueueTabCommand;
            ToggleShuffleCommand = PlayerControl!.ToggleShuffleCommand;
            ToggleRepeatCommand = PlayerControl!.ToggleRepeatCommand;
            IncreaseVolumeCommand = PlayerControl!.IncreaseVolumeCommand;
            DecreaseVolumeCommand = PlayerControl!.DecreaseVolumeCommand;
            ToggleMuteCommand = PlayerControl!.ToggleMuteCommand;

            // ライブラリ・アルバム系コマンド（LibraryViewModelへ完全委譲）
            PlayAlbumCommand = Library!.PlayAlbumCommand;
            PlayNextAlbumCommand = Library!.PlayNextAlbumCommand;
            EnqueueAlbumCommand = Library!.EnqueueAlbumCommand;
            DeleteAlbumCommand = Library!.DeleteAlbumCommand;
            DeleteTrackCommand = Library!.DeleteTrackCommand;
            ShowTrackPropertiesCommand = Library!.ShowTrackPropertiesCommand;
            OpenFileLocationCommand = Library!.OpenFileLocationCommand;
            ToggleViewCommand = Library!.ToggleViewCommand;
            ToggleSortDirectionCommand = Library!.ToggleSortDirectionCommand;
            ToggleFavoriteCommand = Library!.ToggleFavoriteCommand;

            // ナビゲーション・表示切り替えコマンド
            ShowFavoritesCommand = new RelayCommand(o => ShowFavorites());
            _switchViewCommand = new RelayCommand(
                param =>
                {
                    if (param is ViewType viewType && (viewType != ViewType.DeviceSync || IsDeviceConnected))
                    {
                        CurrentViewType = viewType;
                    }
                },
                param => param is not ViewType viewType || viewType != ViewType.DeviceSync || IsDeviceConnected);
            SwitchViewCommand = _switchViewCommand;
            ShowLibraryCommand = new RelayCommand(o => ShowLibrary());
            BackToAlbumsCommand = new RelayCommand(_ => CurrentViewType = ViewType.Albums);
            ShowFolderCommand = new RelayCommand(o => ShowFolder());
            ToggleSelectionModeCommand = new RelayCommand(o => IsSelectionMode = !IsSelectionMode);

            // Device Sync Command Initialization
            _switchToDeviceSyncCommand = new RelayCommand(
                _ => CurrentViewType = ViewType.DeviceSync,
                _ => IsDeviceConnected);
            SwitchToDeviceSyncCommand = _switchToDeviceSyncCommand;

            var transcodeService = ResolveService<IAudioTranscodeService>();
            var deviceLrcParser = ResolveService<Domain.Services.ILrcParser>();
            var dataTransferService = ResolveService<DataTransferApplicationService>();
            var albumItemsRef = Library?.AlbumItems ?? new ObservableCollection<AlbumItemViewModel>();
            DeviceBrowser = new DeviceBrowserViewModel(
                albumItemsRef,
                () => albumItemsRef,
                () => { },
                settingsService: _settingsService,
                audioTranscodeService: transcodeService,
                lrcParser: deviceLrcParser,
                onLibraryImportCompleted: OnDeviceLibraryImportCompleted,
                toastService: _toastService,
                fileSystemService: _fileSystemService,
                dataTransferService: dataTransferService);
            ShowSettingsCommand = new RelayCommand(o => ShowSettings());
            ToggleSidebarPinCommand = new RelayCommand(_ => CycleSidebarMode());
            ToggleSidebarPlaylistsExpandedCommand = new RelayCommand(_ => IsSidebarPlaylistsExpanded = !IsSidebarPlaylistsExpanded);
            OpenPlaylistFromSidebarCommand = new RelayCommand(
                OpenPlaylistFromSidebar,
                parameter => PlaylistViewModel.UnwrapPlaylist(parameter) is not null);
            CreatePlaylistFromSidebarCommand = new RelayCommand(_ => CreatePlaylistFromMenu());
            TogglePinPlaylistCommand = new RelayCommand(
                TogglePinPlaylist,
                parameter => PlaylistViewModel.UnwrapPlaylist(parameter) is not null);
            SetSidebarModeCommand = new RelayCommand(param =>
            {
                if (TryParseSidebarDisplayMode(param, out SidebarDisplayMode mode))
                {
                    SidebarMode = mode;
                }
            });
            ToggleAlwaysOnTopCommand = new RelayCommand(_ => IsAlwaysOnTop = !IsAlwaysOnTop);
            ToggleBreadcrumbVisibilityCommand = new RelayCommand(_ => IsBreadcrumbVisible = !IsBreadcrumbVisible);
            ToggleStatusBarCommand = new RelayCommand(_ => IsStatusBarVisible = !IsStatusBarVisible);
            ToggleThemeCommand = new RelayCommand(_ => ToggleTheme());
            ScanFolderCommand = new RelayCommand(_ => ScanFolderFromMenu());
            CreatePlaylistCommand = new RelayCommand(_ => CreatePlaylistFromMenu());
            OpenDataDirectoryCommand = new RelayCommand(_ => OpenDataDirectory());
            ExitApplicationCommand = new RelayCommand(_ => ExitApplicationRequested?.Invoke(this, EventArgs.Empty));
            SwitchToMiniPlayerCommand = new RelayCommand(_ => SwitchToMiniPlayerRequested?.Invoke(this, EventArgs.Empty));
            ResetLayoutCommand = new RelayCommand(_ => ResetLayout());
            ToggleZenModeCommand = new RelayCommand(_ => ToggleZenMode());
            ExitZenModeCommand = new RelayCommand(_ => ExitZenMode());
            ApplyLayoutPresetCommand = new RelayCommand(param =>
            {
                if (TryParseLayoutPreset(param, out WorkspaceLayoutPreset preset))
                {
                    ApplyLayoutPreset(preset);
                }
            });
            OpenRightExtensionTabCommand = new RelayCommand(param =>
            {
                if (param is RightExtensionPanelType tab)
                {
                    OpenRightExtensionTab(tab);
                }
            });
            ShowMcpServerStatusCommand = new RelayCommand(_ => ShowMcpServerStatus());
            ShowAboutDialogCommand = new RelayCommand(_ => ShowAboutDialog());
            ShowShortcutListCommand = new RelayCommand(_ => ShowShortcutList());
            ToggleRightPanelCommand = new RelayCommand(o => IsRightPanelOpen = !IsRightPanelOpen);
            TogglePlayQueuePanelCommand = new RelayCommand(o => IsPlayQueuePanelOpen = !IsPlayQueuePanelOpen);
            ClosePlayQueuePanelCommand = new RelayCommand(o => IsPlayQueuePanelOpen = false);
            _toggleAlbumViewSizeModeCommand = new RightExtensionCommand(
                _ => ToggleAlbumViewSizeMode(),
                _ => CanToggleAlbumViewSizeMode);
            ToggleAlbumViewSizeModeCommand = _toggleAlbumViewSizeModeCommand;
            _selectRightExtensionTabCommand = new RightExtensionCommand(
                param =>
                {
                    if (param is RightExtensionPanelType tab)
                    {
                        SelectRightExtensionTab(tab);
                    }
                },
                _ => HasRightExtensionTarget);
            SelectRightExtensionTabCommand = _selectRightExtensionTabCommand;
            OpenTrackDashboardCommand = new RelayCommand(param => OpenTrackDashboard(LibraryViewModel.UnwrapTrack(param) ?? CurrentTrack));
            OpenTrackTagsCommand = new RelayCommand(param => OpenTrackTags(LibraryViewModel.UnwrapTrack(param) ?? CurrentTrack));
            _returnTagsToPlayingTrackCommand = new RightExtensionCommand(
                _ => ReturnTagsToPlayingTrack(),
                _ => CanReturnTagsToPlayingTrack);
            ReturnTagsToPlayingTrackCommand = _returnTagsToPlayingTrackCommand;
            OpenLrcGeneratorCommand = new RelayCommand(param => OpenLrcGenerator(LibraryViewModel.UnwrapTrack(param) ?? CurrentTrack));
            UpdateRightExtensionActiveViewStates();

            CommandPalette = new CommandPaletteViewModel(
                tracksProvider: () => Library?.Tracks.ToArray() ?? Array.Empty<Track>(),
                albumsProvider: () => Library?.Albums.ToArray() ?? Array.Empty<Album>(),
                playlistsProvider: () =>
                {
                    if (Playlist != null && !Playlist.IsPlaylistsLoaded)
                    {
                        _ = Playlist.EnsurePlaylistsLoadedAsync();
                    }

                    return Playlist?.UserPlaylists.ToArray() ?? Array.Empty<UserPlaylist>();
                },
                tagsProvider: () => SmartTags?.GetTagCloudSnapshot()
                    .Select(t => (t.TagName, t.TrackCount))
                    .ToArray() ?? Array.Empty<(string, int)>(),
                commandsProvider: BuildCommandPaletteActions,
                onTrackSelected: PlayTrackFromPalette,
                onAlbumSelected: NavigateToAlbumDetail,
                onArtistSelected: SelectArtistFromPalette,
                onPlaylistSelected: OpenPlaylistFromPalette,
                onTagSelected: ExecuteTagFromPalette,
                uiDispatcher: _uiDispatcher);
            OpenCommandPaletteCommand = new RelayCommand(_ =>
            {
                if (Playlist != null && !Playlist.IsPlaylistsLoaded)
                {
                    _ = Playlist.EnsurePlaylistsLoadedAsync();
                }

                CommandPalette.Open(CommandPaletteMode.Search);
                OpenCommandPaletteRequested?.Invoke(this, EventArgs.Empty);
            });
            OpenCommandPaletteCommandsCommand = new RelayCommand(_ => CommandPalette.Open(CommandPaletteMode.Command));
            _refreshWorkspaceCommand = new RelayCommand(
                _ => _ = RefreshWorkspaceAsync(),
                _ => !IsRefreshing && !_disposed);
            RefreshWorkspaceCommand = _refreshWorkspaceCommand;

            _audioService.PlaylistEnded += OnPlaylistEnded;

            var settings = SettingsSyncRunner.LoadSettings(_settingsService);
            var uiSettings = _uiSettingsService.LoadSettings();
            _autoPlayNextAlbum = settings.Playback.AutoPlayNextAlbum;
            _sidebarMode = uiSettings.GetEffectiveSidebarMode();
            _isSidebarPlaylistsExpanded = uiSettings.IsSidebarPlaylistsExpanded;
            _pinnedPlaylistIds = UiSettings.NormalizePinnedPlaylistIds(uiSettings.PinnedPlaylistIds);
            Playlist?.SyncPinnedStates();
            RefreshSidebarPlaylists();
            if (_isSidebarPlaylistsExpanded && Playlist != null && !Playlist.IsPlaylistsLoaded)
            {
                _ = Playlist.EnsurePlaylistsLoadedAsync();
            }
            _isAlwaysOnTop = uiSettings.IsAlwaysOnTop;
            _isBreadcrumbVisible = uiSettings.IsBreadcrumbBarVisible;
            _isStatusBarVisible = uiSettings.IsStatusBarVisible;
            _isDarkTheme = AudioEffector.Presentation.Themes.ThemeManager.ResolveEffectiveTheme(uiSettings.Theme) == ThemeType.Dark;
            BreadcrumbBar = new BreadcrumbBarViewModel(this);
            StatusBar = new StatusBarViewModel(this);
            ApplyTabBackgroundSettings(uiSettings.DefaultTabBackground, uiSettings.TabBackgrounds);
            if (uiSettings.LeftColumnWidth > 0)
            {
                LeftColumnWidth = new GridLength(uiSettings.LeftColumnWidth);
            }
            // Load Volume
            Volume = settings.Playback.Volume.Value;

            LoadLibrary();
            _ = RunInitialDeviceCheckAsync(_lifecycleCts.Token);
        }

        private void OnVolumeChanged(float newVolume)
        {
            OnPropertyChanged(nameof(Volume));
            OnPropertyChanged(nameof(VolumePercent));
        }

        private void LoadDefaultImages()
        {
            try
            {
                // Load Now Playing Default (explicit component URI so it resolves even when Application.ResourceAssembly is unset in tests)
                var uriNowPlaying = new Uri("pack://application:,,,/AudioEffector;component/Assets/Images/default_now_playing_bg.png", UriKind.Absolute);
                var bitmapNowPlaying = new BitmapImage();
                bitmapNowPlaying.BeginInit();
                bitmapNowPlaying.UriSource = uriNowPlaying;
                bitmapNowPlaying.CacheOption = BitmapCacheOption.OnLoad;
                bitmapNowPlaying.EndInit();
                bitmapNowPlaying.Freeze();
                _defaultNowPlayingImage = bitmapNowPlaying;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load default images: {ex.Message}");
            }
        }

        // ...


        /// <summary>
        /// デバイスの種類（ファイルシステム または MTP）
        /// </summary>
        public enum DeviceType
        {
            /// <summary>
            /// USBマスストレージなどのファイルシステムデバイス
            /// </summary>
            FileSystem,

            /// <summary>
            /// ポータブルデバイスなどのMTPデバイス
            /// </summary>
            MTP
        }

        /// <summary>
        /// 接続されたデバイスを表すViewModel
        /// </summary>
        public class DeviceViewModel : ViewModelBase
        {
            private long _totalSpaceBytes;
            private long _freeSpaceBytes;
            private bool _hasStorageInfo;

            /// <summary>
            /// デバイス名を取得または設定します
            /// </summary>
            public string Name { get; set; } = string.Empty;

            /// <summary>
            /// 既定転送先フォルダ記憶用の機器識別子を取得または設定します
            /// </summary>
            public string DeviceKey { get; set; } = string.Empty;

            /// <summary>
            /// デバイス種別を取得または設定します
            /// </summary>
            public DeviceType Type { get; set; }

            /// <summary>
            /// 接続種別の表示ラベル（"MTP" または "USB"）を取得します
            /// </summary>
            public string ConnectionTypeLabel => Type == DeviceType.MTP ? "MTP" : "USB";

            /// <summary>
            /// ファイルシステムデバイスの場合のドライブ情報を取得または設定します
            /// </summary>
            public DriveInfo? Drive { get; set; }

            /// <summary>
            /// Application 層から取得した接続デバイス記述情報を取得または設定します
            /// </summary>
            internal ConnectedDeviceDescriptor? Descriptor { get; set; }

            /// <summary>
            /// MTPデバイスの場合のデバイスインスタンスを取得または設定します
            /// </summary>
            public MediaDevice? MtpDevice { get; set; }

            /// <summary>
            /// デバイスのルートパスを取得または設定します
            /// </summary>
            public string RootPath { get; set; } = string.Empty; // For MTP, this might be device ID or root

            /// <summary>
            /// ストレージ容量情報が取得できているかどうかを取得します
            /// </summary>
            public bool HasStorageInfo
            {
                get => _hasStorageInfo;
                private set
                {
                    if (SetProperty(ref _hasStorageInfo, value))
                    {
                        OnPropertyChanged(nameof(StorageSummaryText));
                    }
                }
            }

            /// <summary>
            /// デバイスの総容量（バイト）を取得または設定します
            /// </summary>
            public long TotalSpaceBytes
            {
                get => _totalSpaceBytes;
                set
                {
                    long normalized = Math.Max(0L, value);
                    if (SetProperty(ref _totalSpaceBytes, normalized))
                    {
                        HasStorageInfo = normalized > 0;
                        OnPropertyChanged(nameof(UsedSpaceBytes));
                        OnPropertyChanged(nameof(UsedSpaceRatio));
                        OnPropertyChanged(nameof(StorageSummaryText));
                    }
                }
            }

            /// <summary>
            /// デバイスの空き容量（バイト）を取得または設定します
            /// </summary>
            public long FreeSpaceBytes
            {
                get => _freeSpaceBytes;
                set
                {
                    long normalized = Math.Max(0L, value);
                    if (SetProperty(ref _freeSpaceBytes, normalized))
                    {
                        OnPropertyChanged(nameof(UsedSpaceBytes));
                        OnPropertyChanged(nameof(UsedSpaceRatio));
                        OnPropertyChanged(nameof(StorageSummaryText));
                    }
                }
            }

            /// <summary>
            /// デバイスの使用済み容量（バイト）を取得します
            /// </summary>
            public long UsedSpaceBytes => _totalSpaceBytes > _freeSpaceBytes ? _totalSpaceBytes - _freeSpaceBytes : 0L;

            /// <summary>
            /// デバイスの使用率（0.0〜1.0）を取得します
            /// </summary>
            public double UsedSpaceRatio => _totalSpaceBytes > 0
                ? Math.Clamp((double)UsedSpaceBytes / _totalSpaceBytes, 0.0, 1.0)
                : 0.0;

            /// <summary>
            /// 空き容量／総容量の表示用サマリテキストを取得します
            /// </summary>
            public string StorageSummaryText => HasStorageInfo
                ? $"{FormatByteSize(_freeSpaceBytes)} 空き / {FormatByteSize(_totalSpaceBytes)}"
                : "容量情報取得不可";

            /// <summary>
            /// デバイスの総容量および空き容量を一括更新します
            /// </summary>
            /// <param name="totalBytes">総容量（バイト）</param>
            /// <param name="freeBytes">空き容量（バイト）</param>
            public void UpdateStorageSpace(long totalBytes, long freeBytes)
            {
                long normalizedTotal = Math.Max(0L, totalBytes);
                long normalizedFree = Math.Clamp(freeBytes, 0L, normalizedTotal);
                _totalSpaceBytes = normalizedTotal;
                _freeSpaceBytes = normalizedFree;
                _hasStorageInfo = normalizedTotal > 0;

                OnPropertyChanged(nameof(TotalSpaceBytes));
                OnPropertyChanged(nameof(FreeSpaceBytes));
                OnPropertyChanged(nameof(UsedSpaceBytes));
                OnPropertyChanged(nameof(UsedSpaceRatio));
                OnPropertyChanged(nameof(HasStorageInfo));
                OnPropertyChanged(nameof(StorageSummaryText));
            }

            /// <summary>
            /// ストレージ容量情報を未取得状態へリセットします
            /// </summary>
            public void ClearStorageSpace()
            {
                UpdateStorageSpace(0L, 0L);
            }

            /// <summary>
            /// バイト数を人間が読みやすい単位（B / KB / MB / GB / TB）へフォーマットします
            /// </summary>
            /// <param name="bytes">フォーマット対象のバイト数</param>
            /// <returns>フォーマット済み文字列</returns>
            internal static string FormatByteSize(long bytes)
            {
                if (bytes <= 0)
                {
                    return "0 B";
                }

                string[] units = { "B", "KB", "MB", "GB", "TB" };
                double size = bytes;
                int unitIndex = 0;
                while (size >= 1024.0 && unitIndex < units.Length - 1)
                {
                    size /= 1024.0;
                    unitIndex++;
                }

                return unitIndex == 0
                    ? string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0} {1}", size, units[unitIndex])
                    : string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} {1}", size, units[unitIndex]);
            }
        }

        /// <summary>
        /// デバイス同期画面の表示状態。
        /// </summary>
        public bool IsDeviceSyncVisible => CurrentViewType == ViewType.DeviceSync;


        /// <summary>
        /// 現在再生中の曲のアルバムアート画像を取得または設定します
        /// </summary>
        public BitmapImage? NowPlayingImage
        {
            get => _nowPlayingImage;
            set
            {
                _nowPlayingImage = value;
                OnPropertyChanged();
                UpdateCurrentTabBackground();
            }
        }

        /// <summary>
        /// 現在のメインコンテンツタブに表示する背景画像ソースを取得します
        /// </summary>
        public ImageSource? CurrentTabBackgroundImageSource
        {
            get => _currentTabBackgroundImageSource;
            private set
            {
                if (!ReferenceEquals(_currentTabBackgroundImageSource, value))
                {
                    _currentTabBackgroundImageSource = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>
        /// 現在のメインコンテンツタブに表示する背景画像の不透明度（0.0〜1.0）を取得します
        /// </summary>
        public double CurrentTabBackgroundOpacity
        {
            get => _currentTabBackgroundOpacity;
            private set
            {
                if (Math.Abs(_currentTabBackgroundOpacity - value) > 0.0005)
                {
                    _currentTabBackgroundOpacity = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>
        /// 現在のメインコンテンツタブに表示する背景画像のぼかし半径（0.0〜50.0）を取得します
        /// </summary>
        public double CurrentTabBackgroundBlurRadius
        {
            get => _currentTabBackgroundBlurRadius;
            private set
            {
                if (Math.Abs(_currentTabBackgroundBlurRadius - value) > 0.05)
                {
                    _currentTabBackgroundBlurRadius = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasTabBackgroundBlur));
                }
            }
        }

        /// <summary>
        /// 現在のメインコンテンツタブで背景画像レイヤーを表示すべきかどうかを取得します
        /// </summary>
        public bool IsTabBackgroundVisible
        {
            get => _isTabBackgroundVisible;
            private set
            {
                if (_isTabBackgroundVisible != value)
                {
                    _isTabBackgroundVisible = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasTabBackgroundBlur));
                }
            }
        }

        /// <summary>
        /// 現在のメインコンテンツタブ背景に事前ブラーが適用されているかどうかを取得します
        /// </summary>
        public bool HasTabBackgroundBlur => _isTabBackgroundVisible && _currentTabBackgroundBlurRadius > 0.01;

        /// <summary>
        /// 既定の再生中アルバムアート画像（凍結済み）を取得します
        /// </summary>
        internal BitmapImage? DefaultNowPlayingImage => _defaultNowPlayingImage;

        /// <summary>
        /// ミニプレイヤー表示用の現在再生中トラックのアルバムアート画像を取得または設定します（未再生・未設定時は凍結済みの既定アートワークを返します）
        /// </summary>
        public BitmapImage? MiniPlayerAlbumArtImage
        {
            get => _miniPlayerAlbumArtImage ?? _defaultNowPlayingImage;
            set
            {
                var normalized = value ?? _defaultNowPlayingImage;
                if (!ReferenceEquals(_miniPlayerAlbumArtImage, normalized))
                {
                    _miniPlayerAlbumArtImage = normalized;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>
        /// テストや差し替え用の非同期埋め込みアートワークバイト列ローダー（未設定時は <see cref="IMetadataExtractor"/> によるファイル読み込みを使用）
        /// </summary>
        internal Func<string, Task<byte[]?>>? TrackArtworkBytesLoader { get; set; }

        private ObservableCollection<Album> _albums = new ObservableCollection<Album>();

        /// <summary>
        /// ライブラリ内のアルバムコレクションを取得または設定します
        /// </summary>
        public ObservableCollection<Album> Albums
        {
            get => Library?.Albums ?? _albums;
            set
            {
                if (Library != null)
                {
                    Library.Albums.Clear();
                    foreach (var a in value) Library.Albums.Add(a);
                }
                _albums = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// ライブラリビューが表示されているかどうかを示す値を取得または設定します
        /// </summary>
        public bool IsLibraryVisible
        {
            get => _isLibraryVisible;
            set
            {
                _isLibraryVisible = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// フォルダービューが表示されているかどうかを示す値を取得または設定します
        /// </summary>
        public bool IsFolderViewVisible
        {
            get => _isFolderViewVisible;
            set
            {
                _isFolderViewVisible = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// プレイリスト選択画面が表示されているかどうかを示す値を取得します
        /// </summary>
        public bool IsPlaylistSelectorVisible => CurrentViewType == ViewType.Playlists;

        /// <summary>
        /// プレイリスト楽曲一覧が表示されているかどうかを示す値を取得します
        /// </summary>
        public bool IsPlaylistTracksVisible => CurrentViewType == ViewType.PlaylistTracks;

        /// <summary>
        /// データ読み込み中かどうかを示す値を取得または設定します
        /// </summary>
        public bool IsLoading
        {
            get => _isLoading || (Library?.IsLoading ?? false);
            set
            {
                _isLoading = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsMainLoadingOverlayVisible));
            }
        }

        /// <summary>
        /// メイン画面の全画面ローディングオーバーレイを表示するかどうかを取得します
        /// フォルダタブ表示中はフォルダタブ内のプログレスインジケーターを使用するため非表示とします
        /// </summary>
        public bool IsMainLoadingOverlayVisible => IsLoading && CurrentViewType != ViewType.Folders;

        /// <summary>
        /// グリッド表示モードかどうか。
        /// </summary>
        public bool IsGridView
        {
            get => _isGridView;
            set
            {
                _isGridView = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsListView));
            }
        }

        /// <summary>
        /// リスト表示モードかどうか。
        /// </summary>
        public bool IsListView
        {
            get => !_isGridView;
            set
            {
                IsGridView = !value;
                OnPropertyChanged(nameof(IsGridView));
            }
        }

        /// <summary>
        /// ライブラリのソート順選択肢一覧を取得します
        /// </summary>
        public List<string> SortOptions { get; } = new List<string> { "Artist", "Album" };

        /// <summary>
        /// 選択されているライブラリのソート順を取得または設定します
        /// </summary>
        public string SelectedSortOption
        {
            get => _selectedSortOption;
            set
            {
                _selectedSortOption = value;
                OnPropertyChanged();
                SortLibrary();
            }
        }

        /// <summary>
        /// シャッフル再生が有効かどうかを取得または設定します
        /// </summary>
        public bool IsShuffleEnabled
        {
            get => PlayerControl?.IsShuffleEnabled ?? _audioService.IsShuffleEnabled;
            set
            {
                if (PlayerControl != null)
                {
                    PlayerControl.IsShuffleEnabled = value;
                }
                else
                {
                    _audioService.IsShuffleEnabled = value;
                }
                OnPropertyChanged();
            }
        }

        private Album? _currentAlbum;

        /// <summary>
        /// 現在再生中のアルバムを取得または設定します
        /// </summary>
        public Album? CurrentAlbum
        {
            get => _currentAlbum;
            set
            {
                _currentAlbum = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// 現在再生中のトラックの表示用 ViewModel を取得します
        /// </summary>
        public TrackItemViewModel? CurrentTrackItem
        {
            get
            {
                var track = CurrentTrack;
                if (track == null)
                {
                    return null;
                }

                return Library != null
                    ? Library.GetOrCreateTrackItem(track)
                    : new TrackItemViewModel(track);
            }
        }

        /// <summary>
        /// 現在再生中のトラックを取得または設定します
        /// </summary>
        public Track? CurrentTrack
        {
            get => PlayerControl?.CurrentTrack ?? _currentTrack;
            set
            {
                _currentTrack = value;
                if (PlayerControl != null)
                {
                    PlayerControl.CurrentTrack = value;
                }
                OnPropertyChanged();
                OnPropertyChanged(nameof(CurrentTrackItem));

                if (value != null)
                {
                    CurrentAlbum = Albums.FirstOrDefault(a => a.Tracks.Contains(value));
                }
                else
                {
                    CurrentAlbum = null;
                }

                if (_selectedTagsTargetTrack != null && IsSameTrack(_selectedTagsTargetTrack, value))
                {
                    _selectedTagsTargetTrack = null;
                }

                SmartTags?.SyncCurrentPlayingTrack(value);

                OnPropertyChanged(nameof(HasCurrentTrack));
                OnPropertyChanged(nameof(HasRightExtensionTarget));
                OnPropertyChanged(nameof(CanToggleAlbumViewSizeMode));
                NotifyTagsTargetProperties();
                RaiseRightExtensionCommandsCanExecuteChanged();
            }
        }

        /// <summary>
        /// 現在再生中かどうかを示す値を取得または設定します
        /// </summary>
        public bool IsPlaying
        {
            get => PlayerControl?.IsPlaying ?? _isPlaying;
            set
            {
                _isPlaying = value;
                if (PlayerControl != null)
                {
                    PlayerControl.IsPlaying = value;
                }
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// 現在再生準備中（楽曲ロード・出力デバイス初期化中）かどうかを示す値を取得または設定します
        /// </summary>
        public bool IsPlaybackLoading
        {
            get => PlayerControl?.IsPlaybackLoading ?? _isPlaybackLoading;
            set
            {
                _isPlaybackLoading = value;
                if (PlayerControl != null)
                {
                    PlayerControl.IsPlaybackLoading = value;
                }
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// 現在の再生時間表示文字列を取得または設定します
        /// </summary>
        public string CurrentTimeDisplay
        {
            get => PlayerControl?.CurrentTimeDisplay ?? _currentTimeDisplay;
            set
            {
                _currentTimeDisplay = value;
                if (PlayerControl != null)
                {
                    PlayerControl.CurrentTimeDisplay = value;
                }
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// 総再生時間表示文字列を取得または設定します
        /// </summary>
        public string TotalTimeDisplay
        {
            get => PlayerControl?.TotalTimeDisplay ?? _totalTimeDisplay;
            set
            {
                _totalTimeDisplay = value;
                if (PlayerControl != null)
                {
                    PlayerControl.TotalTimeDisplay = value;
                }
                OnPropertyChanged();
            }
        }

        private bool _isDraggingProgress;
        /// <summary>
        /// 現在の再生位置（進捗、0-100）
        /// ドラッグ操作中は再生位置を更新しません
        /// </summary>
        public double Progress
        {
            get => PlayerControl?.Progress ?? _progress;
            set
            {
                if (double.IsNaN(value))
                {
                    return;
                }

                _progress = value;
                if (PlayerControl != null)
                {
                    PlayerControl.Progress = value;
                }
                else if (_isDraggingProgress)
                {
                    var total = _audioService.TotalTime;
                    if (total.TotalSeconds > 0)
                    {
                        var previewTime = TimeSpan.FromSeconds(total.TotalSeconds * Math.Clamp(value / 100.0, 0.0, 1.0));
                        CurrentTimeDisplay = previewTime.ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// シークバーがドラッグ操作中かどうか
        /// </summary>
        public bool IsDraggingProgress
        {
            get => PlayerControl?.IsDraggingProgress ?? _isDraggingProgress;
            set
            {
                _isDraggingProgress = value;
                if (PlayerControl != null)
                {
                    PlayerControl.IsDraggingProgress = value;
                }
            }
        }

        /// <summary>
        /// 指定パーセント位置へシークします
        /// </summary>
        /// <param name="percentage">シーク位置（0-100）</param>
        public void Seek(double percentage)
        {
            if (double.IsNaN(percentage))
            {
                return;
            }

            if (PlayerControl != null)
            {
                PlayerControl.Seek(percentage);
            }
            else
            {
                var clampedPercentage = Math.Clamp(percentage, 0.0, 100.0);
                _progress = clampedPercentage;
                OnPropertyChanged(nameof(Progress));
                _audioService.SeekTo(Math.Clamp(clampedPercentage / 100.0, 0.0, 1.0));
            }
        }

        /// <summary>
        /// "Now Playing"セクションが表示されているかどうか
        /// </summary>
        public bool IsNowPlayingVisible
        {
            get => _isNowPlayingVisible;
            set
            {
                _isNowPlayingVisible = value;
                OnPropertyChanged();
            }
        }

        // コマンド定義

        private bool _isDeviceConnected;
        private string _connectedDeviceDisplayText = string.Empty;

        /// <summary>
        /// 接続中の外部デバイスの表示名（未接続時は空文字）を取得します
        /// </summary>
        public string ConnectedDeviceDisplayText
        {
            get => _connectedDeviceDisplayText;
            private set
            {
                if (!string.Equals(_connectedDeviceDisplayText, value, StringComparison.Ordinal))
                {
                    _connectedDeviceDisplayText = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>
        /// 外部デバイスが接続されているかどうかを示す値を取得または設定します
        /// </summary>
        public bool IsDeviceConnected
        {
            get => _isDeviceConnected;
            set
            {
                if (_isDeviceConnected != value)
                {
                    _isDeviceConnected = value;
                    OnPropertyChanged();
                    _switchToDeviceSyncCommand.RaiseCanExecuteChanged();
                    _switchViewCommand.RaiseCanExecuteChanged();
                    if (_isDeviceConnected)
                    {
                        DeviceBrowser.RefreshDrives();
                    }
                    else
                    {
                        ConnectedDeviceDisplayText = string.Empty;
                        if (CurrentViewType == ViewType.DeviceSync)
                        {
                            CurrentViewType = ViewType.Albums;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 再生/一時停止を切り替えるコマンドを取得します
        /// </summary>
        public ICommand TogglePlayPauseCommand { get; }

        /// <summary>
        /// 次のトラックへ進むコマンドを取得します
        /// </summary>
        public ICommand NextCommand { get; }

        /// <summary>
        /// 前のトラックへ戻るコマンドを取得します
        /// </summary>
        public ICommand PreviousCommand { get; }

        /// <summary>
        /// 指定したトラックを再生するコマンドを取得します
        /// </summary>
        public ICommand PlayTrackCommand { get; }

        /// <summary>
        /// お気に入り状態を切り替えるコマンドを取得します
        /// </summary>
        public ICommand ToggleFavoriteCommand { get; }

        /// <summary>
        /// 表示ビューの切り替えコマンドを取得します
        /// </summary>
        public ICommand ToggleViewCommand { get; }

        /// <summary>
        /// お気に入り楽曲一覧を表示するコマンドを取得します
        /// </summary>
        public ICommand ShowFavoritesCommand { get; }

        /// <summary>
        /// ライブラリ一覧を表示するコマンドを取得します
        /// </summary>
        public ICommand ShowLibraryCommand { get; }

        /// <summary>
        /// フォルダーツリービューを表示するコマンドを取得します
        /// </summary>
        public ICommand ShowFolderCommand { get; }

        /// <summary>
        /// アルバム全体を再生するコマンドを取得します
        /// </summary>
        public ICommand PlayAlbumCommand { get; }

        /// <summary>
        /// 次に再生するアルバムとしてキューに追加するコマンドを取得します
        /// </summary>
        public ICommand PlayNextAlbumCommand { get; }

        /// <summary>
        /// アルバムをキューの末尾に追加するコマンドを取得します
        /// </summary>
        public ICommand EnqueueAlbumCommand { get; }

        /// <summary>
        /// アルバムを削除するコマンドを取得します
        /// </summary>
        public ICommand DeleteAlbumCommand { get; }

        /// <summary>
        /// 指定トラックを次に再生するようキューに追加するコマンドを取得します
        /// </summary>
        public ICommand PlayNextCommand { get; }

        /// <summary>
        /// 指定トラックをキューの末尾に追加するコマンドを取得します
        /// </summary>
        public ICommand EnqueueTrackCommand { get; }

        /// <summary>
        /// トラックプロパティを表示するコマンドを取得します
        /// </summary>
        public ICommand ShowTrackPropertiesCommand { get; }

        /// <summary>
        /// ファイルの保存場所をエクスプローラーで開くコマンドを取得します
        /// </summary>
        public ICommand OpenFileLocationCommand { get; }

        /// <summary>
        /// トラックを削除するコマンドを取得します
        /// </summary>
        public ICommand DeleteTrackCommand { get; }

        /// <summary>
        /// ミニプレイヤーの連結再生キューが開いているかどうかを取得または設定します
        /// </summary>
        public bool IsMiniPlayerQueueOpen
        {
            get => PlayerControl?.IsMiniPlayerQueueOpen ?? false;
            set
            {
                if (PlayerControl != null)
                {
                    PlayerControl.IsMiniPlayerQueueOpen = value;
                }
            }
        }

        /// <summary>
        /// ミニプレイヤーの連結再生キュー開閉を切り替えるコマンドを取得します
        /// </summary>
        public ICommand ToggleMiniPlayerQueueCommand { get; }

        /// <summary>
        /// ミニプレイヤーの連結再生キューを閉じるコマンドを取得します
        /// </summary>
        public ICommand CloseMiniPlayerQueueCommand { get; }

        /// <summary>
        /// 再生キュー内の指定曲を再生するコマンドを取得します
        /// </summary>
        public ICommand PlayFromQueueCommand { get; }

        // Device Sync Commands

        /// <summary>
        /// デバイス同期画面へ切り替えるコマンドを取得します
        /// </summary>
        public ICommand SwitchToDeviceSyncCommand { get; }

        private bool _isAscending = true;

        /// <summary>
        /// ソート順が昇順かどうかを取得または設定します
        /// </summary>
        public bool IsAscending
        {
            get => _isAscending;
            set
            {
                _isAscending = value;
                OnPropertyChanged();
                SortLibrary();
            }
        }

        private bool _isSelectionMode;
        /// <summary>
        /// トラック選択モードが有効かどうか
        /// </summary>
        public bool IsSelectionMode
        {
            get => _isSelectionMode;
            set
            {
                _isSelectionMode = value;
                OnPropertyChanged();
            }
        }

        private bool _isAlbumRepeat;
        /// <summary>
        /// アルバムリピートモードが有効かどうか
        /// </summary>
        public bool IsAlbumRepeat
        {
            get => PlayerControl?.IsAlbumRepeat ?? _isAlbumRepeat;
            set
            {
                if (PlayerControl != null)
                {
                    PlayerControl.IsAlbumRepeat = value;
                }
                else
                {
                    _isAlbumRepeat = value;
                    _audioService.IsRepeatEnabled = value;
                }
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// ソート順（昇順/降順）を切り替えるコマンドを取得します
        /// </summary>
        public ICommand ToggleSortDirectionCommand { get; }

        /// <summary>
        /// トラック選択モードの有効/無効を切り替えるコマンドを取得します
        /// </summary>
        public ICommand ToggleSelectionModeCommand { get; }

        /// <summary>
        /// シャッフル再生の有効/無効を切り替えるコマンドを取得します
        /// </summary>
        public ICommand ToggleShuffleCommand { get; }

        /// <summary>
        /// リピート再生の有効/無効を切り替えるコマンドを取得します
        /// </summary>
        public ICommand ToggleRepeatCommand { get; }

        /// <summary>
        /// 音量を上げるコマンドを取得します
        /// </summary>
        public ICommand IncreaseVolumeCommand { get; }

        /// <summary>
        /// 音量を下げるコマンドを取得します
        /// </summary>
        public ICommand DecreaseVolumeCommand { get; }

        /// <summary>
        /// 再生を停止するコマンドを取得します
        /// </summary>
        public ICommand StopCommand { get; }

        /// <summary>
        /// ミュート状態を切り替えるコマンドを取得します
        /// </summary>
        public ICommand ToggleMuteCommand { get; }

        private bool _isMuted;

        /// <summary>
        /// ミュート状態
        /// </summary>
        public bool IsMuted
        {
            get => PlayerControl?.IsMuted ?? _isMuted;
            set
            {
                if (PlayerControl != null)
                {
                    PlayerControl.IsMuted = value;
                }
                else
                {
                    _isMuted = value;
                }
                OnPropertyChanged();
            }
        }

        private void ToggleMute()
        {
            PlayerControl?.ToggleMute();
        }

        /// <summary>
        /// 音量（0.0 - 1.0）
        /// 変更時に設定ファイルへ保存されます
        /// </summary>
        public float Volume
        {
            get => PlayerControl?.Volume ?? _audioService.Volume;
            set
            {
                if (PlayerControl != null)
                {
                    PlayerControl.Volume = value;
                }
                else if (_audioService.Volume != value)
                {
                    _audioService.Volume = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(VolumePercent));

                    // Save settings
                    // 設定を保存
                    SettingsSyncRunner.UpdateSettings(_settingsService, settings => settings.WithPlayback(p => p.WithVolume(value)));
                }
                OnPropertyChanged();
                OnPropertyChanged(nameof(VolumePercent));
            }
        }

        /// <summary>
        /// 音量のパーセント表示文字列を取得します
        /// </summary>
        public string VolumePercent => PlayerControl?.VolumePercent ?? $"{(int)(Volume * 100)}%";

        /// <summary>
        /// 外部デバイス上のディレクトリまたはファイルアイテムを表すクラス
        /// </summary>
        public class DirectoryItem
        {
            /// <summary>
            /// アイテム名を取得または設定します
            /// </summary>
            public string Name { get; set; } = string.Empty;

            /// <summary>
            /// アイテムのフルパスを取得または設定します
            /// </summary>
            public string FullPath { get; set; } = string.Empty;

            /// <summary>
            /// フォルダーかどうかを示す値を取得または設定します
            /// </summary>
            public bool IsFolder { get; set; }
        }

        private GridLength _leftColumnWidth = new GridLength(300);
        /// <summary>
        /// 左カラム（サイドバー）の幅
        /// </summary>
        public GridLength LeftColumnWidth
        {
            get => _leftColumnWidth;
            set
            {
                _leftColumnWidth = value;
                OnPropertyChanged();
                _uiSettingsService.UpdateSettings(settings => settings.LeftColumnWidth = value.Value);
            }
        }

        /// <summary>
        /// 設定ダイアログを表示するコマンドを取得します
        /// </summary>
        public ICommand ShowSettingsCommand { get; }



        /// <summary>
        /// ライブラリをソート条件（アーティスト/アルバム）と昇順/降順に従って並び替えます。
        /// </summary>
        private void SortLibrary()
        {
            Library?.SortLibrary();
        }




        private Brush? _spectrumBarBrush;
        /// <summary>
        /// スペクトラムアナライザーのバーのブラシ
        /// アルバムアートの主要な色に基づいて動的に更新されます
        /// </summary>
        public Brush SpectrumBarBrush
        {
            get
            {
                if (_spectrumBarBrush == null)
                {
                    // Default Gradient: Horizontal, Right (Low Sat) to Left (High Sat)
                    var brush = new LinearGradientBrush();
                    brush.StartPoint = new Point(1, 0.5); // Right
                    brush.EndPoint = new Point(0, 0.5);   // Left

                    // Right (High Freq): Low Saturation (pale), High Opacity (Bright)
                    brush.GradientStops.Add(new GradientStop(Color.FromArgb(242, 200, 250, 255), 0.0));
                    // Left (Low Freq): High Saturation (vibrant)
                    brush.GradientStops.Add(new GradientStop(Color.FromArgb(153, 0, 229, 255), 1.0));

                    _spectrumBarBrush = brush;
                }
                return _spectrumBarBrush;
            }

            set
            {
                _spectrumBarBrush = value;
                OnPropertyChanged();
            }
        }

        private Brush _spectrumBorderBrush = new SolidColorBrush(Color.FromArgb(230, 0, 229, 255)); // Default Neon Cyan Border (90%)

        /// <summary>
        /// スペクトラムアナライザーのボーダーブラシを取得または設定します
        /// </summary>
        public Brush SpectrumBorderBrush
        {
            get => _spectrumBorderBrush;
            set
            {
                _spectrumBorderBrush = value;
                OnPropertyChanged();
            }
        }

        private Color _spectrumShadowColor = Color.FromRgb(0, 229, 255); // Default Neon Cyan

        /// <summary>
        /// スペクトラムアナライザーのシャドウ色を取得または設定します
        /// </summary>
        public Color SpectrumShadowColor
        {
            get => _spectrumShadowColor;
            set
            {
                _spectrumShadowColor = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// アルバムアートを解析し、スペクトラムアナライザーの色（バー、ボーダー、シャドウ）を更新します。
        /// </summary>
        /// <param name="bitmap">解析対象の画像。</param>
        private void UpdateSpectrumBrush(BitmapSource bitmap)
        {
            try
            {
                // 1. Force Convert to Bgra32 to ensure byte order is B-G-R-A
                var converted = new FormatConvertedBitmap();
                converted.BeginInit();
                converted.Source = bitmap;
                converted.DestinationFormat = PixelFormats.Bgra32;
                converted.EndInit();
                converted.Freeze();

                // 2. Resize to small size for performance
                var resized = new TransformedBitmap(converted, new ScaleTransform(100.0 / converted.PixelWidth, 100.0 / converted.PixelHeight));
                resized.Freeze();
                int width = resized.PixelWidth;
                int height = resized.PixelHeight;
                int stride = width * 4;
                byte[] pixels = new byte[height * stride];
                resized.CopyPixels(pixels, stride, 0);

                // 3. Histogram / Bucketing Approach
                // Buckets for Hue (0-360), e.g., 36 buckets of 10 degrees
                long[] bucketR = new long[36];
                long[] bucketG = new long[36];
                long[] bucketB = new long[36];
                int[] bucketCount = new int[36];

                for (int i = 0; i < pixels.Length; i += 4)
                {
                    byte b = pixels[i];
                    byte g = pixels[i + 1];
                    byte r = pixels[i + 2];
                    // alpha is pixels[i+3], ignore

                    Color c = Color.FromRgb(r, g, b);
                    ColorToHsv(c, out double h, out double s, out double v);

                    // Skip grays, blacks, whites
                    if (s < 0.2 || v < 0.2) continue;

                    int bucketIndex = (int)(h / 10.0);
                    if (bucketIndex >= 36) bucketIndex = 35;

                    bucketR[bucketIndex] += r;
                    bucketG[bucketIndex] += g;
                    bucketB[bucketIndex] += b;
                    bucketCount[bucketIndex]++;
                }

                // Find winning bucket
                int maxCount = 0;
                int winningBucket = -1;
                for (int i = 0; i < 36; i++)
                {
                    if (bucketCount[i] > maxCount)
                    {
                        maxCount = bucketCount[i];
                        winningBucket = i;
                    }
                }

                Color finalColor;
                if (winningBucket != -1)
                {
                    byte avgR = (byte)(bucketR[winningBucket] / bucketCount[winningBucket]);
                    byte avgG = (byte)(bucketG[winningBucket] / bucketCount[winningBucket]);
                    byte avgB = (byte)(bucketB[winningBucket] / bucketCount[winningBucket]);
                    finalColor = Color.FromRgb(avgR, avgG, avgB);
                }
                else
                {
                    // Fallback to simple average if no vibrant pixels found
                    long sumR = 0, sumG = 0, sumB = 0;
                    int total = 0;
                    for (int i = 0; i < pixels.Length; i += 4)
                    {
                        sumB += pixels[i];
                        sumG += pixels[i + 1];
                        sumR += pixels[i + 2];
                        total++;
                    }
                    if (total > 0)
                    {
                        finalColor = Color.FromRgb((byte)(sumR / total), (byte)(sumG / total), (byte)(sumB / total));
                    }
                    else
                    {
                        finalColor = Color.FromRgb(64, 235, 255);
                    }
                }

                // 4. Boost Saturation/Value
                ColorToHsv(finalColor, out double fh, out double fs, out double fv);

                // Vertical Neon Gradient (Bottom -> Top)
                var brush = new LinearGradientBrush();
                brush.StartPoint = new Point(0.5, 1.0); // Bottom
                brush.EndPoint = new Point(0.5, 0.0);   // Top

                // Bottom: Deep Vibrant Purple/Magenta (Offset 0.0)
                Color colorBottom = HsvToColor((fh + 40) % 360, 0.85, 0.85);
                colorBottom.A = 220;

                // Middle: Bright Vibrant Neon Accent (Offset 0.5)
                Color colorMid = HsvToColor(fh, 0.95, 1.0);
                colorMid.A = 255;

                // Top: Luminous White-tinted Neon (Offset 1.0)
                Color colorTop = HsvToColor(fh, 0.15, 1.0);
                colorTop.A = 255;

                brush.GradientStops.Add(new GradientStop(colorBottom, 0.0));
                brush.GradientStops.Add(new GradientStop(colorMid, 0.5));
                brush.GradientStops.Add(new GradientStop(colorTop, 1.0));
                brush.Freeze();

                SpectrumBarBrush = brush;
                SpectrumShadowColor = HsvToColor(fh, 1.0, 1.0);

                Color borderColor = HsvToColor(fh, 0.2, 1.0);
                borderColor.A = 240;
                var solidBorderBrush = new SolidColorBrush(borderColor);
                solidBorderBrush.Freeze();
                SpectrumBorderBrush = solidBorderBrush;
            }
            catch
            {
                System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    var brush = new LinearGradientBrush();
                    brush.StartPoint = new Point(0.5, 1.0);
                    brush.EndPoint = new Point(0.5, 0.0);

                    brush.GradientStops.Add(new GradientStop(Color.FromArgb(220, 139, 92, 246), 0.0)); // Deep Purple
                    brush.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 229, 255), 0.5));   // Electric Cyan
                    brush.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 1.0)); // White Neon Tip
                    brush.Freeze();

                    SpectrumBarBrush = brush;
                    SpectrumShadowColor = Color.FromRgb(0, 229, 255);

                    var borderColor = Color.FromArgb(240, 204, 249, 255);
                    var solidBorderBrush = new SolidColorBrush(borderColor);
                    solidBorderBrush.Freeze();
                    SpectrumBorderBrush = solidBorderBrush;
                });
            }
        }

        private void OnPlaylistChanged(List<Track> playlist)
        {
            // PlayerControlViewModel 側で AudioService.PlaylistChanged を購読し差分同期を行うため、二重再構築を抑止する
            if (PlayerControl != null)
            {
                return;
            }

            RunOnUiThread(() =>
            {
                PlayQueue = new System.Collections.ObjectModel.ObservableCollection<Track>(playlist);
            });
        }

        /// <summary>
        /// 再生中のトラックが変更されたときに呼び出されます。
        /// スペクトラムの更新、アルバムアートの読み込み、背景画像の更新を行います。
        /// </summary>
        /// <param name="track">新しいトラック。</param>
        private void OnTrackChanged(Track? track)
        {
            if (CurrentTrack != null)
            {
                Library?.SetTrackPlaying(CurrentTrack, false);
            }

            CurrentTrack = track;
            Progress = 0;
            int artworkGeneration = System.Threading.Interlocked.Increment(ref _trackArtworkGeneration);

            if (track == null)
            {
                CurrentAlbum = null;
                if (PlayerControl != null)
                {
                    PlayerControl.ClearPlaybackList();
                }
                else
                {
                    PlaybackListTracks = new ObservableCollection<Track>();
                    PlaybackListName = "No Album Selected";
                    PlaybackListSubtitle = string.Empty;
                }
                PlayerControl?.SyncTrackPlayingStates(null);
                RunOnUiThread(() =>
                {
                    if (System.Threading.Volatile.Read(ref _trackArtworkGeneration) != artworkGeneration)
                    {
                        return;
                    }

                    NowPlayingImage = _defaultNowPlayingImage;
                    MiniPlayerAlbumArtImage = _defaultNowPlayingImage;
                });
                return;
            }

            Library?.SetTrackPlaying(track, true);

            PlayerControl?.SyncTrackPlayingStates(track);

            if (track != null)
            {
                _lastPlayedTrack = track;
                _lastPlayedAlbum = CurrentAlbum;
                RunOnUiThread(() =>
                {
                    bool isContained = PlayerControl != null
                        ? PlayerControl.ContainsInPlaybackList(track)
                        : (PlaybackListTracks != null && PlaybackListTracks.Any(t => PlayerControlViewModel.IsSameTrack(t, track)));

                    if (!IsPlaylistTracksVisible && !isContained)
                    {
                        var album = Albums.FirstOrDefault(a => a.Tracks.Any(t => PlayerControlViewModel.IsSameTrack(t, track)));
                        if (album != null)
                        {
                            ApplyPlaybackList(album.Tracks, album.Title, album.Artist, track);
                        }
                    }
                    PlayerControl?.SyncTrackPlayingStates(track);
                });
            }

            var customArtworkLoader = TrackArtworkBytesLoader;
            if (track != null && (customArtworkLoader != null || _fileSystemService.FileExists(track.FilePath)))
            {
                _ = LoadAndApplyTrackArtworkAsync(track.FilePath, artworkGeneration, customArtworkLoader);
            }
            else
            {
                RunOnUiThread(() =>
                {
                    if (System.Threading.Volatile.Read(ref _trackArtworkGeneration) != artworkGeneration)
                    {
                        return;
                    }

                    NowPlayingImage = _defaultNowPlayingImage;
                    MiniPlayerAlbumArtImage = _defaultNowPlayingImage;
                    ApplyDefaultSpectrumBrushes();
                });
            }
        }

        private T ResolveService<T>()
            where T : notnull
        {
            if (App.ServiceProvider != null)
            {
                var resolved = App.ServiceProvider.GetService<T>();
                if (resolved != null)
                {
                    return resolved;
                }
            }

            _fallbackServiceProvider ??= AppCompositionRoot.CreateFallbackServiceProvider(App.ServiceProvider);
            return _fallbackServiceProvider.GetRequiredService<T>();
        }

        private Task<byte[]?> ReadEmbeddedArtworkBytesAsync(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return Task.FromResult<byte[]?>(null);
            }

            return _metadataExtractor
                .ExtractAlbumArtBytesAsync(AudioPath.Create(filePath));
        }

        private async Task LoadAndApplyTrackArtworkAsync(string filePath, int artworkGeneration, Func<string, Task<byte[]?>>? customArtworkLoader)
        {
            try
            {
                byte[]? bin = customArtworkLoader != null
                    ? await customArtworkLoader(filePath).ConfigureAwait(false)
                    : await ReadEmbeddedArtworkBytesAsync(filePath).ConfigureAwait(false);

                if (System.Threading.Volatile.Read(ref _trackArtworkGeneration) != artworkGeneration)
                {
                    return;
                }

                if (bin != null && bin.Length > 0)
                {
                    RunOnUiThread(() =>
                    {
                        if (System.Threading.Volatile.Read(ref _trackArtworkGeneration) != artworkGeneration)
                        {
                            return;
                        }

                        try
                        {
                            var image = new BitmapImage();
                            using (var mem = new MemoryStream(bin))
                            {
                                mem.Position = 0;
                                image.BeginInit();
                                image.DecodePixelWidth = 500;
                                image.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
                                image.CacheOption = BitmapCacheOption.OnLoad;
                                image.UriSource = null;
                                image.StreamSource = mem;
                                image.EndInit();
                            }
                            image.Freeze();

                            if (System.Threading.Volatile.Read(ref _trackArtworkGeneration) != artworkGeneration)
                            {
                                return;
                            }

                            NowPlayingImage = image;
                            MiniPlayerAlbumArtImage = image;

                            // Update Spectrum Bar Color
                            UpdateSpectrumBrush(image);
                        }
                        catch
                        {
                            if (System.Threading.Volatile.Read(ref _trackArtworkGeneration) != artworkGeneration)
                            {
                                return;
                            }

                            // 画像デコード中断 (COMException E_ABORT) 等の例外を安全に無視・フォールバック
                            NowPlayingImage = _defaultNowPlayingImage;
                            MiniPlayerAlbumArtImage = _defaultNowPlayingImage;
                        }
                    });
                }
                else
                {
                    RunOnUiThread(() =>
                    {
                        if (System.Threading.Volatile.Read(ref _trackArtworkGeneration) != artworkGeneration)
                        {
                            return;
                        }

                        try
                        {
                            NowPlayingImage = _defaultNowPlayingImage;
                            MiniPlayerAlbumArtImage = _defaultNowPlayingImage;

                            // Border: Brighter (Lower Saturation), 100% Opacity
                            var borderColor = Color.FromRgb(204, 249, 255);
                            borderColor.A = 255;
                            var solidBorderBrush = new SolidColorBrush(borderColor);
                            solidBorderBrush.Freeze();
                            SpectrumBorderBrush = solidBorderBrush;
                        }
                        catch
                        {
                            // 例外無視
                        }
                    });
                }
            }
            catch
            {
                if (System.Threading.Volatile.Read(ref _trackArtworkGeneration) != artworkGeneration)
                {
                    return;
                }

                RunOnUiThread(() =>
                {
                    if (System.Threading.Volatile.Read(ref _trackArtworkGeneration) != artworkGeneration)
                    {
                        return;
                    }

                    NowPlayingImage = _defaultNowPlayingImage;
                    MiniPlayerAlbumArtImage = _defaultNowPlayingImage;
                    ApplyDefaultSpectrumBrushes();
                });
            }
        }

        private void ApplyDefaultSpectrumBrushes()
        {
            // Default Gradient: Right to Left
            var brush = new LinearGradientBrush();
            brush.StartPoint = new Point(1, 0.5);
            brush.EndPoint = new Point(0, 0.5);
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(242, 200, 250, 255), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(153, 0, 229, 255), 1.0));
            brush.Freeze();
            SpectrumBarBrush = brush;
            SpectrumShadowColor = Color.FromRgb(0, 229, 255);

            // Border: Brighter (Lower Saturation), 100% Opacity
            var borderColor = Color.FromRgb(204, 249, 255);
            borderColor.A = 255;
            var solidBorderBrush = new SolidColorBrush(borderColor);
            solidBorderBrush.Freeze();
            SpectrumBorderBrush = solidBorderBrush;
        }

        // HSV Helpers
        /// <summary>
        /// RGBカラーをHSV色空間に変換します。
        /// </summary>
        private void ColorToHsv(Color color, out double hue, out double saturation, out double value)
        {
            int max = Math.Max(color.R, Math.Max(color.G, color.B));
            int min = Math.Min(color.R, Math.Min(color.G, color.B));

            // Calculate Hue
            if (max == min)
            {
                hue = 0;
            }
            else if (max == color.R)
            {
                hue = (60 * (color.G - color.B) / (double)(max - min) + 360) % 360;
            }
            else if (max == color.G)
            {
                hue = (60 * (color.B - color.R) / (double)(max - min) + 120);
            }
            else
            {
                hue = (60 * (color.R - color.G) / (double)(max - min) + 240);
            }

            saturation = (max == 0) ? 0 : 1d - (1d * min / max);
            value = max / 255d;
        }

        /// <summary>
        /// HSV色空間からRGBカラーを作成します。
        /// </summary>
        private Color HsvToColor(double hue, double saturation, double value)
        {
            int hi = Convert.ToInt32(Math.Floor(hue / 60)) % 6;
            double f = hue / 60 - Math.Floor(hue / 60);

            value = value * 255;
            int v = Convert.ToInt32(value);
            int p = Convert.ToInt32(value * (1 - saturation));
            int q = Convert.ToInt32(value * (1 - f * saturation));
            int t = Convert.ToInt32(value * (1 - (1 - f) * saturation));

            if (hi == 0)
                return Color.FromRgb((byte)v, (byte)t, (byte)p);
            else if (hi == 1)
                return Color.FromRgb((byte)q, (byte)v, (byte)p);
            else if (hi == 2)
                return Color.FromRgb((byte)p, (byte)v, (byte)t);
            else if (hi == 3)
                return Color.FromRgb((byte)p, (byte)q, (byte)v);
            else if (hi == 4)
                return Color.FromRgb((byte)t, (byte)p, (byte)v);
            else
                return Color.FromRgb((byte)v, (byte)p, (byte)q);
        }

        private void OnPlaybackStateChanged(bool isPlaying)
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
            {
                _ = dispatcher.InvokeAsync(() =>
                {
                    IsPlaying = isPlaying;
                });
            }
            else
            {
                IsPlaying = isPlaying;
            }
        }

        /// <summary>
        /// OS からのデバイス着脱通知（WM_DEVICECHANGE 等）を受け取り、デバウンス後に接続機器状態を再確認します
        /// </summary>
        public void NotifyDeviceChange()
        {
            if (_disposed)
            {
                return;
            }

            Interlocked.Exchange(ref _hasTriggeredDeviceCheck, 1);

            CancellationTokenSource? nextCts = null;
            CancellationTokenSource? ownedCts = null;
            CancellationTokenSource? previousCts = null;
            try
            {
                lock (_deviceDebounceLock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    previousCts = _deviceCheckDebounceCts;
                    try
                    {
                        nextCts = CancellationTokenSource.CreateLinkedTokenSource(_lifecycleCts.Token);
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }

                    _deviceCheckDebounceCts = nextCts;
                    ownedCts = nextCts;
                    nextCts = null;
                }
            }
            finally
            {
                nextCts?.Dispose();
            }

            if (previousCts != null)
            {
                try
                {
                    previousCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
                finally
                {
                    previousCts.Dispose();
                }
            }

            if (ownedCts != null)
            {
                _ = DebouncedCheckConnectedDevicesAsync(ownedCts);
            }
        }

        private async Task DebouncedCheckConnectedDevicesAsync(CancellationTokenSource cts)
        {
            try
            {
                int delayMs = Math.Max(0, DeviceChangeDebounceDelayMs);
                if (delayMs > 0)
                {
                    await Task.Delay(delayMs, cts.Token).ConfigureAwait(false);
                }

                if (cts.IsCancellationRequested || _disposed)
                {
                    return;
                }

                await CheckConnectedDevicesAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 後続通知によるデバウンス更新または破棄時のキャンセル
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                bool shouldDispose = false;
                lock (_deviceDebounceLock)
                {
                    if (ReferenceEquals(_deviceCheckDebounceCts, cts))
                    {
                        _deviceCheckDebounceCts = null;
                        shouldDispose = true;
                    }
                }

                if (shouldDispose)
                {
                    cts.Dispose();
                }
            }
        }

        private async Task RunInitialDeviceCheckAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(InitialDeviceCheckDelayMs, cancellationToken).ConfigureAwait(false);
                if (_disposed || cancellationToken.IsCancellationRequested || Volatile.Read(ref _hasTriggeredDeviceCheck) != 0)
                {
                    return;
                }

                await CheckConnectedDevicesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 終了時キャンセルは無視
            }
            catch (ObjectDisposedException)
            {
            }
        }

        /// <summary>
        /// 接続中のリムーバブルドライブおよび MTP デバイスをバックグラウンドで確認し、UI 状態へ反映します
        /// </summary>
        /// <param name="cancellationToken">処理を中断するためのキャンセルトークン</param>
        /// <returns>非同期確認処理を表すタスク</returns>
        public async Task CheckConnectedDevicesAsync(CancellationToken cancellationToken = default)
        {
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            Interlocked.Exchange(ref _hasTriggeredDeviceCheck, 1);

            if (Interlocked.Exchange(ref _isCheckingDevices, 1) != 0)
            {
                Volatile.Write(ref _hasPendingDeviceRecheck, 1);
                return;
            }

            try
            {
                while (!_disposed && !cancellationToken.IsCancellationRequested)
                {
                    Volatile.Write(ref _hasPendingDeviceRecheck, 0);

                    DeviceConnectionSnapshot snapshot = await Task.Run(DetectConnectedDevicesSnapshot, cancellationToken).ConfigureAwait(false);

                    if (_disposed || cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    await ApplyDeviceConnectionStateAsync(snapshot).ConfigureAwait(false);

                    if (Interlocked.Exchange(ref _hasPendingDeviceRecheck, 0) == 0)
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // キャンセル時は安全に終了
            }
            finally
            {
                Interlocked.Exchange(ref _isCheckingDevices, 0);

                // チェック完了直前に別通知が割り込んだ場合の取りこぼし防止
                if (!_disposed && !cancellationToken.IsCancellationRequested &&
                    Interlocked.Exchange(ref _hasPendingDeviceRecheck, 0) != 0)
                {
                    try
                    {
                        _ = CheckConnectedDevicesAsync(_lifecycleCts.Token);
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }
            }
        }

        private DeviceConnectionSnapshot DetectConnectedDevicesSnapshot()
        {
            var probeOverride = DeviceConnectionProbeOverride;
            if (probeOverride != null)
            {
                try
                {
                    bool connected = probeOverride();
                    string signature;
                    var signatureOverride = DeviceSignatureProbeOverride;
                    if (signatureOverride != null)
                    {
                        signature = signatureOverride() ?? string.Empty;
                    }
                    else
                    {
                        signature = connected ? "override:connected" : string.Empty;
                    }

                    return new DeviceConnectionSnapshot(connected, signature);
                }
                catch
                {
                    return new DeviceConnectionSnapshot(false, string.Empty);
                }
            }

            var deviceKeys = new List<string>();
            var deviceNames = new List<string>();
            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (drive.DriveType == DriveType.Removable && drive.IsReady)
                    {
                        deviceKeys.Add($"fs:{drive.Name}");
                        string driveLabel = drive.Name.TrimEnd('\\');
                        try
                        {
                            if (!string.IsNullOrWhiteSpace(drive.VolumeLabel))
                            {
                                driveLabel = $"{drive.VolumeLabel} ({driveLabel})";
                            }
                        }
                        catch
                        {
                            // VolumeLabel 取得失敗時はドライブ文字のみを使用
                        }

                        deviceNames.Add(driveLabel);
                    }
                }
            }
            catch
            {
                // Ignore DriveInfo exceptions
            }

            try
            {
                foreach (var device in MediaDevice.GetDevices())
                {
                    string key = !string.IsNullOrWhiteSpace(device.DeviceId)
                        ? device.DeviceId
                        : (device.FriendlyName ?? device.Description ?? "mtp");
                    deviceKeys.Add($"mtp:{key}");
                    string displayName = !string.IsNullOrWhiteSpace(device.FriendlyName)
                        ? device.FriendlyName
                        : (!string.IsNullOrWhiteSpace(device.Description) ? device.Description : "MTP デバイス");
                    deviceNames.Add(displayName);
                }
            }
            catch
            {
                // Ignore MTP exceptions
            }

            if (deviceKeys.Count == 0)
            {
                return new DeviceConnectionSnapshot(false, string.Empty, string.Empty);
            }

            deviceKeys.Sort(StringComparer.OrdinalIgnoreCase);
            string summaryName = deviceNames.Count == 1
                ? deviceNames[0]
                : $"{deviceNames[0]} (+{deviceNames.Count - 1})";
            return new DeviceConnectionSnapshot(true, string.Join("|", deviceKeys), summaryName);
        }

        private Task ApplyDeviceConnectionStateAsync(DeviceConnectionSnapshot snapshot)
        {
            void Apply()
            {
                if (_disposed)
                {
                    return;
                }

                bool changed = _isDeviceConnected != snapshot.IsConnected;
                bool topologyChanged = !string.Equals(_lastDeviceSignature, snapshot.Signature, StringComparison.OrdinalIgnoreCase);
                bool wasInDeviceSync = CurrentViewType == ViewType.DeviceSync;
                _lastDeviceSignature = snapshot.Signature;

                ConnectedDeviceDisplayText = snapshot.IsConnected ? snapshot.DisplayName : string.Empty;

                if (changed)
                {
                    IsDeviceConnected = snapshot.IsConnected;
                }
                else if (snapshot.IsConnected && topologyChanged && CurrentViewType == ViewType.DeviceSync)
                {
                    DeviceBrowser.RefreshDrives();
                }

                if (!IsDeviceConnected && (wasInDeviceSync || CurrentViewType == ViewType.DeviceSync))
                {
                    CurrentViewType = ViewType.Albums;
                    _toastService.ShowWarning("接続機器が切断されたため、ライブラリ画面へ戻りました");
                }
                else if (changed && snapshot.IsConnected)
                {
                    _toastService.ShowInfo("外部機器を検出しました");
                }
                else if (changed && !snapshot.IsConnected)
                {
                    _toastService.ShowInfo("外部機器の接続が解除されました");
                }
            }

            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
            {
                if (dispatcher.CheckAccess())
                {
                    Apply();
                    return Task.CompletedTask;
                }

                return dispatcher.InvokeAsync(Apply).Task;
            }

            Apply();
            return Task.CompletedTask;
        }

        private void StartDeviceSyncFallbackTimer()
        {
            if (_disposed)
            {
                return;
            }

            if (_deviceSyncFallbackTimer == null)
            {
                _deviceSyncFallbackTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(DeviceSyncFallbackIntervalSeconds)
                };
                _deviceSyncFallbackTimer.Tick += OnDeviceSyncFallbackTimerTick;
            }

            if (!_deviceSyncFallbackTimer.IsEnabled)
            {
                _deviceSyncFallbackTimer.Start();
            }
        }

        private void StopDeviceSyncFallbackTimer()
        {
            if (_deviceSyncFallbackTimer != null && _deviceSyncFallbackTimer.IsEnabled)
            {
                _deviceSyncFallbackTimer.Stop();
            }
        }

        private void OnDeviceSyncFallbackTimerTick(object? sender, EventArgs e)
        {
            if (_disposed || CurrentViewType != ViewType.DeviceSync)
            {
                StopDeviceSyncFallbackTimer();
                return;
            }

            try
            {
                _ = CheckConnectedDevicesAsync(_lifecycleCts.Token);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void CancelDeviceChangeDebounce()
        {
            CancellationTokenSource? cts;
            lock (_deviceDebounceLock)
            {
                cts = _deviceCheckDebounceCts;
                _deviceCheckDebounceCts = null;
            }

            if (cts != null)
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
                finally
                {
                    cts.Dispose();
                }
            }
        }



        /// <summary>
        /// 指定されたフォルダー（または設定された最後のパス）からライブラリを非同期でロードします。
        /// </summary>
        private void LoadLibrary(string? rootFolder = null)
        {
            Library?.LoadLibrary(rootFolder);
        }

        private void OnDeviceLibraryImportCompleted(string importedDestinationFolder)
        {
            if (string.IsNullOrWhiteSpace(importedDestinationFolder))
            {
                return;
            }

            try
            {
                string? currentLibraryPath = SettingsSyncRunner.LoadSettings(_settingsService).Library.LastLibraryPath?.Value;
                if (!string.IsNullOrWhiteSpace(currentLibraryPath)
                    && DevicePathHelper.IsPathWithinDirectory(importedDestinationFolder, currentLibraryPath))
                {
                    LoadLibrary(currentLibraryPath);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "逆転送完了後のPCライブラリ自動反映に失敗しました。");
            }
        }

        private void ToggleFavorite(object? obj)
        {
            var targetTrack = LibraryViewModel.UnwrapTrack(obj) ?? CurrentTrack;
            if (targetTrack != null)
            {
                Library?.ToggleFavorite(targetTrack);
            }
        }

        private void OnPlaylistEnded(object? sender, EventArgs e)
        {
            // リピートOFFかつ次アルバム自動移行が有効な場合のみ、次のアルバムを再生する
            if (!IsAlbumRepeat && _autoPlayNextAlbum)
            {
                Action action = () =>
                {
                    var targetTrack = CurrentTrack ?? _lastPlayedTrack;
                    var targetAlbum = CurrentAlbum ?? _lastPlayedAlbum;
                    if (targetAlbum == null && targetTrack != null)
                    {
                        targetAlbum = Albums.FirstOrDefault(a => a.Tracks.Any(t => t.FilePath == targetTrack.FilePath));
                    }

                    if (targetAlbum != null)
                    {
                        int index = Albums.IndexOf(targetAlbum);
                        if (index >= 0 && index < Albums.Count - 1)
                        {
                            var nextAlbum = Albums[index + 1];
                            if (nextAlbum.Tracks.Count > 0)
                            {
                                if (Library != null)
                                {
                                    Library.PlayAlbum(nextAlbum);
                                }
                                else
                                {
                                    var tracks = nextAlbum.Tracks.ToList();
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

                                    ApplyPlaybackList(tracks, nextAlbum.Title, nextAlbum.Artist, startTrack);

                                    _audioService.SetPlaylist(tracks, startTrack);
                                    _audioService.PlayTrack(startTrack);
                                }
                            }
                        }
                    }
                };

                var dispatcher = System.Windows.Application.Current?.Dispatcher;
                if (dispatcher != null && !dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished && !dispatcher.CheckAccess())
                {
                    dispatcher.Invoke(action);
                }
                else
                {
                    action();
                }
            }
        }

        /// <summary>
        /// リソースのクリーンアップを行います
        /// </summary>
        public void Cleanup()
        {
            StopDeviceSyncFallbackTimer();
            CancelDeviceChangeDebounce();
            try
            {
                _lifecycleCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            if (Lyrics != null)
            {
                Lyrics.IsActiveView = false;
            }
            SpectrumAnalyzer?.FlushPendingSpectrumSettingsPersistence();
            _audioService.Dispose();
        }

        /// <summary>
        /// アルバムセクション（アルバム一覧またはアルバム情報詳細）がアクティブかどうかを示す値を取得します
        /// </summary>
        public bool IsAlbumsSectionActive => CurrentViewType is ViewType.Albums or ViewType.AlbumDetail;

        /// <summary>
        /// 指定されたアルバムの詳細情報画面へ遷移します
        /// </summary>
        /// <param name="album">表示対象のアルバム</param>
        public void NavigateToAlbumDetail(Album album)
        {
            ArgumentNullException.ThrowIfNull(album);
            AlbumDetail.SetAlbum(album);
            CurrentViewType = ViewType.AlbumDetail;
        }

        /// <summary>
        /// プレイリストセクションがアクティブかどうかを示す値を取得します
        /// </summary>
        public bool IsPlaylistSectionActive => CurrentViewType is ViewType.Playlists or ViewType.PlaylistTracks;

        /// <summary>
        /// 現在お気に入り画面を表示しているかどうかを示す値を取得します
        /// </summary>
        public bool IsFavoritesView => CurrentViewType == ViewType.Favorites;

        private void ShowFavorites()
        {
            CurrentViewType = ViewType.Favorites;
        }

        private void ShowLibrary()
        {
            CurrentViewType = ViewType.Albums;
        }

        private void ShowFolder()
        {
            CurrentViewType = ViewType.Folders;
        }

        /// <summary>
        /// 指定されたパスのトラック情報を読み込みます。
        /// メタデータとカバーアートを取得します。
        /// </summary>
        private Track? LoadTrack(string filePath, bool resolveFavoriteState = true)
        {
            if (!_fileSystemService.FileExists(filePath))
                return null;

            try
            {
                Track? track = _metadataExtractor
                    .ExtractMetadataAsync(AudioPath.Create(filePath))
                    .GetAwaiter()
                    .GetResult();
                if (track != null && resolveFavoriteState)
                {
                    track.SetFavorite(Library?.IsTrackFavorite(track) ?? false);
                }

                return track;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 設定画面や単体テストから共有されるリスニング統計アプリケーションサービスを取得します
        /// </summary>
        internal ListeningStatsApplicationService? ListeningStatsService => _listeningStatsService;

        /// <summary>
        /// アルバム再生終了時の次アルバム自動移行設定が現在有効かどうかを取得します
        /// </summary>
        internal bool AutoPlayNextAlbum => _autoPlayNextAlbum;

        /// <summary>
        /// アルバム再生終了時の次アルバム自動移行設定を即時反映します
        /// </summary>
        /// <param name="enabled">次アルバムへ自動移行する場合は true</param>
        internal void ApplyAutoPlayNextAlbum(bool enabled)
        {
            _autoPlayNextAlbum = enabled;
        }

        /// <summary>
        /// 設定サービスから次アルバム自動移行設定を再読み込みして同期します
        /// </summary>
        internal void ReloadAutoPlayNextAlbumSetting()
        {
            _autoPlayNextAlbum = SettingsSyncRunner.LoadSettings(_settingsService).Playback.AutoPlayNextAlbum;
        }

        /// <summary>
        /// 設定画面からのタブ背景設定変更をメインビューへ即時適用します
        /// </summary>
        /// <param name="defaultConfig">全体共通の背景設定</param>
        /// <param name="tabConfigs">タブ別の個別背景設定辞書</param>
        internal void ApplyTabBackgroundSettings(
            TabBackgroundConfig? defaultConfig,
            IReadOnlyDictionary<string, TabBackgroundConfig>? tabConfigs)
        {
            _defaultTabBackground = defaultConfig?.Clone() ?? new TabBackgroundConfig();
            var nextMap = new Dictionary<string, TabBackgroundConfig>(StringComparer.OrdinalIgnoreCase);
            if (tabConfigs != null)
            {
                foreach (var kvp in tabConfigs)
                {
                    if (!string.IsNullOrWhiteSpace(kvp.Key) && kvp.Value != null)
                    {
                        nextMap[kvp.Key.Trim()] = kvp.Value.Clone();
                    }
                }
            }

            _tabBackgrounds = nextMap;
            UpdateCurrentTabBackground();
        }

        /// <summary>
        /// 設定サービスからタブ背景設定を再読み込みして現在のビューへ反映します
        /// </summary>
        internal void ReloadTabBackgroundSettings()
        {
            var uiSettings = _uiSettingsService.LoadSettings();
            ApplyTabBackgroundSettings(uiSettings.DefaultTabBackground, uiSettings.TabBackgrounds);
        }

        private BitmapImage? GetActiveAlbumArtForTabBackground()
        {
            if (_nowPlayingImage == null || ReferenceEquals(_nowPlayingImage, _defaultNowPlayingImage))
            {
                return null;
            }

            return _nowPlayingImage;
        }

        private void UpdateCurrentTabBackground()
        {
            if (_disposed)
            {
                return;
            }

            int version = Interlocked.Increment(ref _tabBackgroundLoadVersion);
            TabBackgroundConfig effective = TabBackgroundTargetItem.ResolveEffectiveConfig(
                _currentViewType,
                _defaultTabBackground,
                _tabBackgrounds);

            if (effective.BackgroundType == TabBackgroundType.Default)
            {
                ClearCurrentTabBackground();
                _pendingTabBackgroundLoadTask = Task.CompletedTask;
                return;
            }

            if (effective.BackgroundType == TabBackgroundType.CustomImage)
            {
                if (string.IsNullOrWhiteSpace(effective.ImagePath))
                {
                    ClearCurrentTabBackground();
                    _pendingTabBackgroundLoadTask = Task.CompletedTask;
                    return;
                }

                if (TabBackgroundCustomImageLoaderOverride == null
                    && _tabBackgroundImageLoader.TryGetCachedImage(
                        effective.ImagePath,
                        TabBackgroundImageLoader.DefaultMainDecodePixelWidth,
                        effective.BlurRadius,
                        out var cachedImage))
                {
                    ApplyResolvedTabBackground(cachedImage, effective.Opacity, effective.BlurRadius);
                    _pendingTabBackgroundLoadTask = Task.CompletedTask;
                    return;
                }

                _pendingTabBackgroundLoadTask = LoadCustomTabBackgroundAsync(
                    version,
                    effective.ImagePath,
                    effective.Opacity,
                    effective.BlurRadius);
                return;
            }

            if (effective.BackgroundType == TabBackgroundType.AlbumArt)
            {
                var albumArt = GetActiveAlbumArtForTabBackground();
                if (albumArt == null)
                {
                    ClearCurrentTabBackground();
                    _pendingTabBackgroundLoadTask = Task.CompletedTask;
                    return;
                }

                if (_tabBackgroundImageLoader.TryGetCachedBlurredSource(
                    albumArt,
                    effective.BlurRadius,
                    out var cachedAlbumArt))
                {
                    ApplyResolvedTabBackground(cachedAlbumArt, effective.Opacity, effective.BlurRadius);
                    _pendingTabBackgroundLoadTask = Task.CompletedTask;
                    return;
                }

                _pendingTabBackgroundLoadTask = LoadAlbumArtTabBackgroundAsync(
                    version,
                    albumArt,
                    effective.Opacity,
                    effective.BlurRadius);
                return;
            }

            ClearCurrentTabBackground();
            _pendingTabBackgroundLoadTask = Task.CompletedTask;
        }

        private async Task LoadCustomTabBackgroundAsync(
            int version,
            string imagePath,
            double opacity,
            double blurRadius)
        {
            try
            {
                CancellationToken ct = _lifecycleCts.Token;
                ImageSource? loaded = TabBackgroundCustomImageLoaderOverride != null
                    ? await TabBackgroundCustomImageLoaderOverride(
                        imagePath,
                        TabBackgroundImageLoader.DefaultMainDecodePixelWidth,
                        blurRadius,
                        ct).ConfigureAwait(false)
                    : await _tabBackgroundImageLoader.LoadImageAsync(
                        imagePath,
                        TabBackgroundImageLoader.DefaultMainDecodePixelWidth,
                        blurRadius,
                        ct).ConfigureAwait(false);

                await RunOnUiThreadAsync(() =>
                {
                    if (_disposed || Volatile.Read(ref _tabBackgroundLoadVersion) != version)
                    {
                        return;
                    }

                    ApplyResolvedTabBackground(loaded, opacity, blurRadius);
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Dispose 等によるキャンセルは正常終了として無視
            }
            catch (ObjectDisposedException)
            {
                // Dispose 競合時は安全に無視
            }
        }

        private async Task LoadAlbumArtTabBackgroundAsync(
            int version,
            ImageSource albumArt,
            double opacity,
            double blurRadius)
        {
            try
            {
                CancellationToken ct = _lifecycleCts.Token;
                ImageSource? blurred = await _tabBackgroundImageLoader.CreateBlurredSourceAsync(
                    albumArt,
                    blurRadius,
                    TabBackgroundImageLoader.DefaultBlurDecodePixelWidth,
                    ct).ConfigureAwait(false);

                await RunOnUiThreadAsync(() =>
                {
                    if (_disposed || Volatile.Read(ref _tabBackgroundLoadVersion) != version)
                    {
                        return;
                    }

                    ApplyResolvedTabBackground(blurred, opacity, blurRadius);
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Dispose 等によるキャンセルは正常終了として無視
            }
            catch (ObjectDisposedException)
            {
                // Dispose 競合時は安全に無視
            }
        }

        private void ApplyResolvedTabBackground(ImageSource? resolvedSource, double opacity, double blurRadius)
        {
            if (resolvedSource == null)
            {
                ClearCurrentTabBackground();
                return;
            }

            CurrentTabBackgroundImageSource = resolvedSource;
            CurrentTabBackgroundOpacity = opacity;
            CurrentTabBackgroundBlurRadius = blurRadius;
            IsTabBackgroundVisible = true;
        }

        private void ClearCurrentTabBackground()
        {
            CurrentTabBackgroundImageSource = null;
            CurrentTabBackgroundOpacity = 0.0;
            CurrentTabBackgroundBlurRadius = 0.0;
            IsTabBackgroundVisible = false;
        }

        private void ShowSettings(string? initialCategory = null)
        {
            var settingsViewModel = new SettingsViewModel(
                _settingsService,
                _audioService,
                _dataDirectoryProvider,
                _dataDirectoryMigrationService,
                folderPicker: null,
                migrationPrompt: null,
                messageNotifier: null,
                logConfigurationManager: _logConfigurationManager,
                folderOpener: null,
                listeningStatsService: _listeningStatsService,
                resetConfirmationPrompt: null,
                imageFilePicker: null,
                currentAlbumArtProvider: GetActiveAlbumArtForTabBackground,
                toastService: _toastService,
                startupManager: App.ServiceProvider?.GetService<IStartupManager>() ?? AppCompositionRoot.CreateDefaultStartupManager(),
                fileSystemService: _fileSystemService,
                uiSettingsService: _uiSettingsService,
                globalHotkeyManager: App.ServiceProvider?.GetService<IGlobalHotkeyManager>());

            if (!string.IsNullOrWhiteSpace(initialCategory)
                && settingsViewModel.Categories.Contains(initialCategory))
            {
                settingsViewModel.SelectedCategory = initialCategory;
            }

            void OnDataDirectoryChanged() => ReloadDataAfterDirectoryChange();
            void OnAlbumArtSizeChanged(AlbumArtGridSize size) => Library?.ApplyAlbumArtSize(size);
            void OnAutoPlayNextAlbumChanged(bool enabled) => ApplyAutoPlayNextAlbum(enabled);
            void OnTabBackgroundSettingsChanged(TabBackgroundConfig defaultConfig, IReadOnlyDictionary<string, TabBackgroundConfig> tabConfigs)
                => ApplyTabBackgroundSettings(defaultConfig, tabConfigs);

            settingsViewModel.DataDirectoryChanged += OnDataDirectoryChanged;
            settingsViewModel.AlbumArtSizeChanged += OnAlbumArtSizeChanged;
            settingsViewModel.AutoPlayNextAlbumChanged += OnAutoPlayNextAlbumChanged;
            settingsViewModel.TabBackgroundSettingsChanged += OnTabBackgroundSettingsChanged;
            try
            {
                var settingsDialog = new SettingsDialog(settingsViewModel);
                if (System.Windows.Application.Current?.MainWindow != null)
                {
                    settingsDialog.Owner = System.Windows.Application.Current.MainWindow;
                }
                settingsDialog.ShowDialog();
            }
            finally
            {
                settingsViewModel.DetachExternalSubscriptions();
                settingsViewModel.DataDirectoryChanged -= OnDataDirectoryChanged;
                settingsViewModel.AlbumArtSizeChanged -= OnAlbumArtSizeChanged;
                settingsViewModel.AutoPlayNextAlbumChanged -= OnAutoPlayNextAlbumChanged;
                settingsViewModel.TabBackgroundSettingsChanged -= OnTabBackgroundSettingsChanged;
            }

            Library?.ReloadAlbumArtSize();
            ReloadAutoPlayNextAlbumSetting();
            ReloadTabBackgroundSettings();
            SyncThemeFromSettings();
            SettingsUpdated?.Invoke();
        }

        private void SyncThemeFromSettings()
        {
            var uiSettings = _uiSettingsService.LoadSettings();
            IsDarkTheme = AudioEffector.Presentation.Themes.ThemeManager.ResolveEffectiveTheme(uiSettings.Theme) == ThemeType.Dark;
        }

        /// <summary>
        /// テーマ（Dark / Light）を切り替え、設定へ永続化します
        /// </summary>
        public void ToggleTheme()
        {
            ThemeType nextTheme = IsDarkTheme ? ThemeType.Light : ThemeType.Dark;
            _uiSettingsService.UpdateSettings(settings => settings.Theme = nextTheme);
            IsDarkTheme = nextTheme == ThemeType.Dark;

            if (ThemeApplierOverride != null)
            {
                ThemeApplierOverride(nextTheme);
            }
            else if (System.Windows.Application.Current != null)
            {
                AudioEffector.Presentation.Themes.ThemeManager.ApplyTheme(nextTheme);
            }

            SettingsUpdated?.Invoke();
        }

        /// <summary>
        /// ペイン配置・レイアウトを初期状態へリセットします
        /// </summary>
        public void ResetLayout()
        {
            WorkspaceLayoutSnapshot? savedZenLayout = _zenModeSavedLayout;
            _zenModeSavedLayout = null;
            IsZenMode = false;
            SetSidebarMode(
                SidebarDisplayMode.AutoExpand,
                persist: true,
                forcePersist: savedZenLayout.HasValue && savedZenLayout.Value.EffectiveSidebarMode != SidebarDisplayMode.AutoExpand);
            IsRightPanelOpen = false;
            IsPlayQueuePanelOpen = false;
            IsAlbumViewMaximized = true;
            IsBreadcrumbVisible = true;
            IsStatusBarVisible = true;
            LeftColumnWidth = new GridLength(300);

            if (SpectrumAnalyzer != null)
            {
                SpectrumAnalyzer.IsSpectrumVisible = true;
            }

            LayoutResetRequested?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// フォーカスモード（Zen Mode）の有効／解除を切り替えます
        /// </summary>
        public void ToggleZenMode()
        {
            if (IsZenMode)
            {
                ExitZenMode();
            }
            else
            {
                EnterZenMode();
            }
        }

        /// <summary>
        /// 現在のペイン開閉状態をスナップショットへ退避し、フォーカスモード（Zen Mode）へ移行します
        /// </summary>
        public void EnterZenMode()
        {
            if (IsZenMode)
            {
                return;
            }

            _zenModeSavedLayout = CaptureWorkspaceLayoutSnapshot();

            // 周辺ペインを一時格納してワークスペース／再生情報へ集中表示する（ユーザーの永続ピン設定は書き換えない）
            if (_sidebarMode == SidebarDisplayMode.PinnedExpanded)
            {
                SetSidebarMode(SidebarDisplayMode.AutoExpand, persist: false);
            }
            IsPlayQueuePanelOpen = false;
            if (SpectrumAnalyzer != null)
            {
                SpectrumAnalyzer.IsSpectrumVisible = false;
            }

            SetBreadcrumbVisible(false, persist: false);
            SetStatusBarVisible(false, persist: false);
            IsZenMode = true;
        }

        /// <summary>
        /// フォーカスモード（Zen Mode）を終了し、開始前に退避したペイン状態を完全復元します
        /// </summary>
        public void ExitZenMode()
        {
            if (!IsZenMode)
            {
                return;
            }

            WorkspaceLayoutSnapshot? saved = _zenModeSavedLayout;
            _zenModeSavedLayout = null;
            IsZenMode = false;

            if (saved.HasValue)
            {
                RestoreWorkspaceLayoutSnapshot(saved.Value);
            }
        }

        /// <summary>
        /// 指定されたワークスペース・レイアウトプリセットへ各ペイン構成を一括切替します
        /// </summary>
        /// <param name="preset">適用するレイアウトプリセット種別</param>
        public void ApplyLayoutPreset(WorkspaceLayoutPreset preset)
        {
            if (preset == WorkspaceLayoutPreset.Default)
            {
                ResetLayout();
                return;
            }

            // プリセット適用時はフォーカスモードを明示解除し、Zen Mode による一時的なパンくず非表示を退避前状態へ戻す
            WorkspaceLayoutSnapshot? savedZenLayout = _zenModeSavedLayout;
            _zenModeSavedLayout = null;
            IsZenMode = false;
            if (savedZenLayout.HasValue)
            {
                SetBreadcrumbVisible(savedZenLayout.Value.IsBreadcrumbVisible, persist: false);
                SetStatusBarVisible(savedZenLayout.Value.IsStatusBarVisible, persist: false);
            }

            switch (preset)
            {
                case WorkspaceLayoutPreset.Listening:
                    SetSidebarMode(
                        SidebarDisplayMode.AutoExpand,
                        persist: true,
                        forcePersist: savedZenLayout.HasValue && savedZenLayout.Value.EffectiveSidebarMode != SidebarDisplayMode.AutoExpand);
                    IsPlayQueuePanelOpen = false;
                    IsRightPanelOpen = true;
                    IsAlbumViewMaximized = true;
                    if (SpectrumAnalyzer != null)
                    {
                        SpectrumAnalyzer.IsSpectrumVisible = true;
                    }
                    break;

                case WorkspaceLayoutPreset.Editing:
                    SidebarMode = SidebarDisplayMode.PinnedExpanded;
                    IsPlayQueuePanelOpen = false;
                    IsRightPanelOpen = true;
                    if (HasRightExtensionTarget)
                    {
                        if (ActiveRightExtensionPanel == RightExtensionPanelType.None)
                        {
                            ActiveRightExtensionPanel = RightExtensionPanelType.Lyrics;
                        }

                        IsAlbumViewMaximized = false;
                    }

                    if (SpectrumAnalyzer != null)
                    {
                        SpectrumAnalyzer.IsSpectrumVisible = false;
                    }
                    break;
            }
        }

        /// <summary>
        /// 現在の各ペイン開閉状態を <see cref="WorkspaceLayoutSnapshot"/> として取得します
        /// </summary>
        /// <returns>現在のレイアウトスナップショット</returns>
        internal WorkspaceLayoutSnapshot CaptureWorkspaceLayoutSnapshot() => new(
            IsSidebarPinned: IsSidebarPinned,
            IsRightPanelOpen: IsRightPanelOpen,
            IsAlbumViewMaximized: IsAlbumViewMaximized,
            ActiveRightExtensionPanel: ActiveRightExtensionPanel,
            IsPlayQueuePanelOpen: IsPlayQueuePanelOpen,
            IsSpectrumVisible: SpectrumAnalyzer?.IsSpectrumVisible ?? false,
            IsBreadcrumbVisible: IsBreadcrumbVisible,
            IsStatusBarVisible: IsStatusBarVisible,
            SidebarMode: SidebarMode);

        private void RestoreWorkspaceLayoutSnapshot(WorkspaceLayoutSnapshot snapshot)
        {
            SetSidebarMode(snapshot.EffectiveSidebarMode, persist: false);
            IsPlayQueuePanelOpen = snapshot.IsPlayQueuePanelOpen;
            if (SpectrumAnalyzer != null)
            {
                SpectrumAnalyzer.IsSpectrumVisible = snapshot.IsSpectrumVisible;
            }

            SetBreadcrumbVisible(snapshot.IsBreadcrumbVisible, persist: false);
            SetStatusBarVisible(snapshot.IsStatusBarVisible, persist: false);
            IsRightPanelOpen = snapshot.IsRightPanelOpen;
            ActiveRightExtensionPanel = snapshot.ActiveRightExtensionPanel;
            IsAlbumViewMaximized = snapshot.IsAlbumViewMaximized;
        }

        private static bool TryParseLayoutPreset(object? parameter, out WorkspaceLayoutPreset preset)
        {
            if (parameter is WorkspaceLayoutPreset typedPreset)
            {
                preset = typedPreset;
                return true;
            }

            if (parameter is string text && Enum.TryParse(text, ignoreCase: true, out WorkspaceLayoutPreset parsed))
            {
                preset = parsed;
                return true;
            }

            preset = WorkspaceLayoutPreset.Default;
            return false;
        }

        private void ScanFolderFromMenu()
        {
            CurrentViewType = ViewType.Folders;
            if (Folder.ScanNewFolderCommand.CanExecute(null))
            {
                Folder.ScanNewFolderCommand.Execute(null);
            }
        }

        private void CreatePlaylistFromMenu()
        {
            CurrentViewType = ViewType.Playlists;
            if (Playlist != null && Playlist.CreatePlaylistCommand.CanExecute(null))
            {
                Playlist.CreatePlaylistCommand.Execute(null);
            }
        }

        private string ResolveDataDirectoryPath(SystemAppSettings? loadedSettings = null)
        {
            string? targetDir = _dataDirectoryProvider?.DataDirectory;
            if (string.IsNullOrWhiteSpace(targetDir))
            {
                var settings = loadedSettings ?? SettingsSyncRunner.LoadSystemSettings(_settingsService) ?? SystemAppSettings.Default;
                targetDir = !string.IsNullOrWhiteSpace(settings.DataDirectoryPath)
                    ? settings.DataDirectoryPath
                    : Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "AudioEffector");
            }

            return targetDir;
        }

        private void OpenDataDirectory()
        {
            string targetDir = ResolveDataDirectoryPath();

            if (FolderOpenerOverride != null)
            {
                FolderOpenerOverride(targetDir);
                return;
            }

            try
            {
                _fileSystemService.CreateDirectory(targetDir);
                var startInfo = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{targetDir}\"",
                    UseShellExecute = true
                };
                using var process = System.Diagnostics.Process.Start(startInfo);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Logger.Warn(ex, "データ保存先フォルダ ({0}) を開けませんでした。", targetDir);
            }
        }

        private void OpenRightExtensionTab(RightExtensionPanelType tab)
        {
            switch (tab)
            {
                case RightExtensionPanelType.Lyrics:
                    SelectRightExtensionTab(RightExtensionPanelType.Lyrics);
                    break;
                case RightExtensionPanelType.Dashboard:
                    OpenTrackDashboard(CurrentTrack);
                    break;
                case RightExtensionPanelType.Tags:
                    OpenTrackTags(CurrentTrack);
                    break;
                case RightExtensionPanelType.LrcGenerator:
                    OpenLrcGenerator(CurrentTrack);
                    break;
                default:
                    CloseRightExtensionPanel();
                    break;
            }
        }

        /// <summary>
        /// MCP サーバーの現在の稼働状態と IPC パイプ名のスナップショットを取得します
        /// </summary>
        /// <returns>稼働中フラグと IPC パイプ名のタプル</returns>
        internal (bool IsRunning, string? PipeName) GetMcpServerStatusSnapshot()
        {
            if (McpServerStatusProviderOverride != null)
            {
                return McpServerStatusProviderOverride();
            }

            if (System.Windows.Application.Current is App app)
            {
                return (app.IsMcpIpcServerRunning, app.McpIpcPipeName);
            }

            return (false, null);
        }

        /// <summary>
        /// MCP サーバー状態確認ダイアログ表示用の最新スナップショットを構築し、下部ステータスバーの表示も同期します
        /// </summary>
        /// <returns>最新の MCP サーバー状態スナップショット</returns>
        internal Views.McpServerStatusSnapshot BuildMcpServerStatusSnapshot()
        {
            var (isRunning, pipeName) = GetMcpServerStatusSnapshot();
            StatusBar?.RefreshMcpStatus();

            var systemSettings = SettingsSyncRunner.LoadSystemSettings(_settingsService) ?? SystemAppSettings.Default;
            string dataDirectoryPath = ResolveDataDirectoryPath(systemSettings);

            return new Views.McpServerStatusSnapshot(
                isRunning,
                pipeName,
                systemSettings.McpDefaultLaunchMode,
                dataDirectoryPath);
        }

        private void ShowMcpServerStatus()
        {
            Views.McpServerStatusSnapshot snapshot = BuildMcpServerStatusSnapshot();

            if (McpServerStatusDialogOpenerOverride != null)
            {
                McpServerStatusDialogOpenerOverride(snapshot, BuildMcpServerStatusSnapshot);
                return;
            }

            if (StatusDialogNotifierOverride != null)
            {
                string statusText = snapshot.IsRunning
                    ? Views.McpServerStatusDialog.RunningStatusLabel
                    : Views.McpServerStatusDialog.StoppedStatusLabel;
                string pipeDisplay = string.IsNullOrWhiteSpace(snapshot.PipeName)
                    ? Views.McpServerStatusDialog.DisconnectedPipeFallback
                    : snapshot.PipeName;
                string message = $"MCP サーバー連携状態: {statusText}\nIPC パイプ名: {pipeDisplay}";
                StatusDialogNotifierOverride("MCP サーバー状態", message);
                return;
            }

            var dialog = new Views.McpServerStatusDialog(
                snapshot,
                refreshSnapshotProvider: BuildMcpServerStatusSnapshot,
                toastService: _toastService);
            if (System.Windows.Application.Current?.MainWindow != null)
            {
                dialog.Owner = System.Windows.Application.Current.MainWindow;
            }

            dialog.ShowDialog();
        }

        private void ShowAboutDialog()
        {
            if (AboutDialogOpenerOverride != null)
            {
                AboutDialogOpenerOverride();
                return;
            }

            var dialog = new Views.AboutDialog(_toastService);
            if (System.Windows.Application.Current?.MainWindow != null)
            {
                dialog.Owner = System.Windows.Application.Current.MainWindow;
            }

            dialog.ShowDialog();
        }

        private void ShowShortcutList()
        {
            if (ShortcutListDialogOpenerOverride != null)
            {
                ShortcutListDialogOpenerOverride();
                return;
            }

            var dialog = new Views.ShortcutListDialog(_uiSettingsService);
            if (System.Windows.Application.Current?.MainWindow != null)
            {
                dialog.Owner = System.Windows.Application.Current.MainWindow;
            }

            dialog.ShowDialog();
            if (dialog.OpenShortcutSettingsRequested)
            {
                ShowSettings("ショートカット");
            }
        }

        /// <summary>
        /// データ保存先ディレクトリの変更完了後に各画面の永続化データ（プレイリスト・お気に入り・再生履歴・イコライザープリセット・ライブラリトラック整合）を再読み込みします
        /// </summary>
        internal void ReloadDataAfterDirectoryChange()
        {
            Library?.ReloadFavoritesFromRepository();
            Favorites?.NotifyFavoritesChanged();
            Playlist?.LoadPlaylists();
            if (!IsFavoritesView && Playlist?.SelectedPlaylist != null)
            {
                var selectedId = Playlist.SelectedPlaylist.Id;
                var matched = Playlist.UserPlaylists.FirstOrDefault(p => p.Id == selectedId);
                if (matched != null)
                {
                    _ = Playlist.SelectPlaylistAsync(matched);
                }
                else
                {
                    _ = Playlist.SelectPlaylistAsync(null);
                    if (CurrentViewType == ViewType.PlaylistTracks)
                    {
                        CurrentViewType = ViewType.Playlists;
                    }
                }
            }

            Recent.LoadHistory();
            ListeningStats?.Refresh();
            SmartTags?.Refresh();
            LibraryStats?.Refresh();
            if (Equalizer != null)
            {
                _ = Equalizer.LoadPresetsAsync();
            }

            if (Library != null
                && !string.IsNullOrWhiteSpace(Library.CurrentLibraryPath)
                && _fileSystemService.DirectoryExists(Library.CurrentLibraryPath))
            {
                _ = Library.RescanCurrentFolderAsync();
            }

            if (CurrentTrack != null)
            {
                OnPropertyChanged(nameof(CurrentTrack));
            }
        }

        /// <summary>
        /// 再生状態や適用中イコライザー設定を中断・上書きせずに、各画面の永続化データおよび表示状態を非同期で最新化します
        /// </summary>
        /// <returns>リフレッシュ処理の完了を表すタスク</returns>
        public async Task RefreshWorkspaceAsync()
        {
            if (_disposed || Interlocked.CompareExchange(ref _isRefreshingFlag, 1, 0) != 0)
            {
                return;
            }

            var errors = new List<Exception>();
            bool isFlagReleased = false;

            try
            {
                CancellationToken lifecycleToken = _lifecycleCts.Token;
                if (_disposed || lifecycleToken.IsCancellationRequested)
                {
                    return;
                }

                await RunOnUiThreadAsync(() => IsRefreshing = true).ConfigureAwait(false);

                // 1. お気に入り（非同期・非破壊リロード。失敗時は既存表示を維持してエラー記録）
                if (Library != null && !_disposed && !lifecycleToken.IsCancellationRequested)
                {
                    try
                    {
                        await Library.ReloadFavoritesFromRepositoryAsync(lifecycleToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (lifecycleToken.IsCancellationRequested || _disposed)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex);
                    }
                }

                if (_disposed || lifecycleToken.IsCancellationRequested)
                {
                    return;
                }

                await RunOnUiThreadAsync(() =>
                {
                    if (_disposed)
                    {
                        return;
                    }

                    ExecuteRefreshStep(() => Favorites.NotifyFavoritesChanged(), errors);
                }).ConfigureAwait(false);

                // 2. プレイリスト（再読込前に選択IDを退避し、強制再読込後に選択維持／削除済みフォールバックを一貫適用）
                if (Playlist != null && !_disposed && !lifecycleToken.IsCancellationRequested)
                {
                    try
                    {
                        PlaylistId? selectedPlaylistIdBeforeReload = null;
                        await RunOnUiThreadAsync(() =>
                        {
                            selectedPlaylistIdBeforeReload = Playlist.SelectedPlaylist?.Id;
                        }).ConfigureAwait(false);

                        await Playlist.ReloadPlaylistsFromRepositoryAsync(lifecycleToken).ConfigureAwait(false);
                        if (Playlist.HasLoadError)
                        {
                            errors.Add(new InvalidOperationException(
                                Playlist.LastErrorMessage ?? "プレイリストの読み込みに失敗しました"));
                        }
                        else if (!_disposed && !lifecycleToken.IsCancellationRequested)
                        {
                            Task? playlistSelectionTask = null;
                            await RunOnUiThreadAsync(() =>
                            {
                                if (_disposed)
                                {
                                    return;
                                }

                                PlaylistId? targetPlaylistId = selectedPlaylistIdBeforeReload ?? Playlist.SelectedPlaylist?.Id;
                                if (!targetPlaylistId.HasValue)
                                {
                                    return;
                                }

                                var matched = Playlist.UserPlaylists.FirstOrDefault(p => p.Id == targetPlaylistId.Value);
                                if (matched != null)
                                {
                                    playlistSelectionTask = Playlist.ReloadSelectedPlaylistPreservingSearchAsync(matched);
                                }
                                else
                                {
                                    playlistSelectionTask = Playlist.SelectPlaylistAsync(null);
                                    if (CurrentViewType == ViewType.PlaylistTracks)
                                    {
                                        CurrentViewType = ViewType.Playlists;
                                    }
                                }
                            }).ConfigureAwait(false);

                            if (playlistSelectionTask != null)
                            {
                                await playlistSelectionTask.ConfigureAwait(false);
                            }
                        }
                    }
                    catch (OperationCanceledException) when (lifecycleToken.IsCancellationRequested || _disposed)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex);
                    }
                }

                // 3. イコライザープリセット一覧（適用中バンドゲイン・DSP 状態を保持したまま一覧のみ最新化）
                if (Equalizer != null && !_disposed && !lifecycleToken.IsCancellationRequested)
                {
                    try
                    {
                        await Equalizer.ReloadPresetsPreservingStateAsync(lifecycleToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (lifecycleToken.IsCancellationRequested || _disposed)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex);
                    }
                }

                // 4. 再生履歴・タグキャッシュ・統計キャッシュ・機器同期（表示中のみ）をバックグラウンド非同期で読み込み
                if (!_disposed && !lifecycleToken.IsCancellationRequested)
                {
                    try
                    {
                        await Recent.LoadHistoryAsync(lifecycleToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (lifecycleToken.IsCancellationRequested || _disposed)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex);
                    }
                }

                if (_smartTagsService != null && !_disposed && !lifecycleToken.IsCancellationRequested)
                {
                    try
                    {
                        await _smartTagsService.GetAllTagNamesAsync(lifecycleToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (lifecycleToken.IsCancellationRequested || _disposed)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex);
                    }
                }

                if (_listeningStatsService != null && !_disposed && !lifecycleToken.IsCancellationRequested)
                {
                    try
                    {
                        await Task.Run(() => _listeningStatsService.GetAllStatsSnapshot(), lifecycleToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (lifecycleToken.IsCancellationRequested || _disposed)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex);
                    }
                }

                bool shouldRefreshDrives = false;
                if (!_disposed && !lifecycleToken.IsCancellationRequested)
                {
                    await RunOnUiThreadAsync(() =>
                    {
                        shouldRefreshDrives = !_disposed && CurrentViewType == ViewType.DeviceSync;
                    }).ConfigureAwait(false);
                }

                if (shouldRefreshDrives && !_disposed && !lifecycleToken.IsCancellationRequested)
                {
                    try
                    {
                        await DeviceBrowser.RefreshDrivesAsync(lifecycleToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (lifecycleToken.IsCancellationRequested || _disposed)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex);
                    }
                }

                if (_disposed || lifecycleToken.IsCancellationRequested)
                {
                    return;
                }

                // 5. キャッシュ同期済みのスマートタグ・統計を UI へ反映し、非ブロッキングトーストを通知
                await RunOnUiThreadAsync(() =>
                {
                    if (_disposed)
                    {
                        return;
                    }

                    ExecuteRefreshStep(() => SmartTags?.Refresh(), errors);
                    ExecuteRefreshStep(() => ListeningStats?.Refresh(), errors);
                    ExecuteRefreshStep(() => LibraryStats.Refresh(), errors);

                    if (errors.Count == 0)
                    {
                        _toastService.ShowSuccess("画面を最新の状態に更新しました");
                    }
                    else
                    {
                        foreach (var error in errors)
                        {
                            System.Diagnostics.Trace.TraceWarning($"[RefreshWorkspace] 画面リフレッシュ中にエラーが発生しました: {error}");
                        }

                        _toastService.ShowError("一部の画面データの更新に失敗しました");
                    }
                }).ConfigureAwait(false);
            }
            catch (ObjectDisposedException) when (_disposed)
            {
                // 破棄時の CancellationTokenSource 参照競合は静かに終了する
            }
            catch (OperationCanceledException) when (_disposed)
            {
                // 破棄時のキャンセルは静かに終了する
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning($"[RefreshWorkspace] 画面リフレッシュ中に予期しないエラーが発生しました: {ex}");
                if (!_disposed)
                {
                    try
                    {
                        await RunOnUiThreadAsync(() => _toastService.ShowError("画面の更新に失敗しました")).ConfigureAwait(false);
                    }
                    catch (Exception toastEx) when (toastEx is OperationCanceledException or ObjectDisposedException)
                    {
                        // シャットダウン中の通知失敗は無視する
                    }
                }
            }
            finally
            {
                try
                {
                    if (!_disposed)
                    {
                        await RunOnUiThreadAsync(() =>
                        {
                            Interlocked.Exchange(ref _isRefreshingFlag, 0);
                            isFlagReleased = true;
                            if (!_disposed)
                            {
                                IsRefreshing = false;
                            }
                            else
                            {
                                _isRefreshing = false;
                            }
                        }).ConfigureAwait(false);
                    }
                    else
                    {
                        _isRefreshing = false;
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
                {
                    _isRefreshing = false;
                }
                finally
                {
                    if (!isFlagReleased)
                    {
                        _isRefreshing = false;
                        Interlocked.Exchange(ref _isRefreshingFlag, 0);
                    }
                }
            }
        }

        private static void ExecuteRefreshStep(Action action, List<Exception> errors)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                errors.Add(ex);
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

        private Task RunOnUiThreadAsync(Action action)
        {
            if (_uiDispatcher != null && _uiDispatcher is not Presentation.Services.WpfUiDispatcher)
            {
                _uiDispatcher.Invoke(action);
                return Task.CompletedTask;
            }

            return RunOnUiThreadAsync(action, System.Windows.Application.Current?.Dispatcher);
        }

        /// <summary>
        /// 指定された Dispatcher 上でアクションを非同期実行します。Dispatcher がシャットダウン中または終了済みの場合は安全にスキップします。
        /// </summary>
        /// <param name="action">実行するアクション</param>
        /// <param name="dispatcher">対象 Dispatcher（null の場合は即時実行）</param>
        /// <returns>実行完了を表すタスク</returns>
        internal static Task RunOnUiThreadAsync(Action action, System.Windows.Threading.Dispatcher? dispatcher)
        {
            if (dispatcher == null)
            {
                action();
                return Task.CompletedTask;
            }

            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            {
                return Task.CompletedTask;
            }

            if (dispatcher.CheckAccess())
            {
                action();
                return Task.CompletedTask;
            }

            return dispatcher.InvokeAsync(action).Task;
        }

        /// <summary>
        /// リソースを解放します
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        private void ApplyPlaybackList(IEnumerable<Track> tracks, string name, string subtitle, Track? startTrack = null)
        {
            if (PlayerControl != null)
            {
                PlayerControl.SetPlaybackList(tracks, name, subtitle, updateAudioService: false, startTrack: startTrack);
                return;
            }

            PlaybackListName = name;
            PlaybackListSubtitle = subtitle;
            PlaybackListTracks = new ObservableCollection<Track>(tracks);
        }

        private void OnAllSongsPlaybackRequested(IReadOnlyList<Track> tracks, Track? startTrack, string name, string subtitle)
        {
            ApplyPlaybackList(tracks, name, subtitle, startTrack);
        }

        private void EnqueueTracksAndNotify(IReadOnlyList<Track> tracks, bool playNext)
        {
            _audioApplicationService.EnqueueTracks(tracks, playNext);
            if (tracks == null || tracks.Count == 0)
            {
                return;
            }

            if (tracks.Count == 1)
            {
                string message = playNext
                    ? $"「{tracks[0].Title}」を次に再生に追加しました"
                    : $"「{tracks[0].Title}」を再生キューに追加しました";
                _toastService.ShowInfo(message);
            }
            else
            {
                string message = playNext
                    ? $"{tracks.Count} 曲を次に再生に追加しました"
                    : $"{tracks.Count} 曲を再生キューに追加しました";
                _toastService.ShowInfo(message);
            }
        }

        private void OnAllSongsEnqueueRequested(IReadOnlyList<Track> tracks, bool playNext)
        {
            EnqueueTracksAndNotify(tracks, playNext);
        }

        private void OnArtistsPlaybackRequested(IReadOnlyList<Track> tracks, Track? startTrack, string name, string subtitle)
        {
            ApplyPlaybackList(tracks, name, subtitle, startTrack);
        }

        private void OnArtistsEnqueueRequested(IReadOnlyList<Track> tracks, bool playNext)
        {
            EnqueueTracksAndNotify(tracks, playNext);
        }

        private void OnRecentPlaybackRequested(IReadOnlyList<Track> tracks, Track? startTrack, string name, string subtitle)
        {
            ApplyPlaybackList(tracks, name, subtitle, startTrack);
        }

        private void OnLibraryAlbumDetailRequested(Album album)
        {
            NavigateToAlbumDetail(album);
        }

        private void OnLibraryFolderScanRequested()
        {
            ScanFolderFromMenu();
        }

        private void OnAlbumDetailPlaybackRequested(IReadOnlyList<Track> tracks, Track? startTrack, string name, string subtitle)
        {
            ApplyPlaybackList(tracks, name, subtitle, startTrack);
        }

        private void OnAlbumDetailEnqueueRequested(IReadOnlyList<Track> tracks, bool playNext)
        {
            EnqueueTracksAndNotify(tracks, playNext);
        }

        private void OnAlbumDetailBackRequested()
        {
            CurrentViewType = ViewType.Albums;
        }

        private void ToggleAlbumViewSizeMode()
        {
            if (IsAlbumViewMaximized)
            {
                if (!HasCurrentTrack)
                {
                    return;
                }

                IsAlbumViewMaximized = false;
            }
            else
            {
                IsAlbumViewMaximized = true;
            }
        }

        /// <summary>
        /// 右側タブ下部拡張領域の表示タブ（歌詞 / ダッシュボード / タグ）を切り替えます
        /// </summary>
        /// <param name="tab">切り替え先タブ種別</param>
        public void SelectRightExtensionTab(RightExtensionPanelType tab)
        {
            if (tab == RightExtensionPanelType.None)
            {
                CloseRightExtensionPanel();
                return;
            }

            if (!HasRightExtensionTarget)
            {
                return;
            }

            if (!IsRightPanelOpen)
            {
                IsRightPanelOpen = true;
            }

            if (IsAlbumViewMaximized)
            {
                IsAlbumViewMaximized = false;
            }

            ActiveRightExtensionPanel = tab;
        }

        /// <summary>
        /// 指定楽曲を対象に右側タブ下部拡張領域へダッシュボードパネルを展開します
        /// </summary>
        /// <param name="targetTrack">対象楽曲（未指定時は現在再生中楽曲）</param>
        public void OpenTrackDashboard(Track? targetTrack = null)
        {
            Track? effectiveTrack = targetTrack ?? CurrentTrack;
            if (effectiveTrack == null)
            {
                return;
            }

            ListeningStats?.SetTargetTrack(effectiveTrack);
            OnPropertyChanged(nameof(HasRightExtensionTarget));

            if (!IsRightPanelOpen)
            {
                IsRightPanelOpen = true;
            }

            if (IsAlbumViewMaximized)
            {
                IsAlbumViewMaximized = false;
            }

            ActiveRightExtensionPanel = RightExtensionPanelType.Dashboard;
            RaiseRightExtensionCommandsCanExecuteChanged();
        }

        /// <summary>
        /// 指定楽曲を対象に右側タブ下部拡張領域へタグパネルを展開します
        /// </summary>
        /// <param name="targetTrack">対象楽曲（未指定時は現在再生中楽曲）</param>
        public void OpenTrackTags(Track? targetTrack = null)
        {
            Track? effectiveTrack = targetTrack ?? CurrentTrack;
            if (effectiveTrack == null)
            {
                return;
            }

            _selectedTagsTargetTrack = IsSameTrack(effectiveTrack, CurrentTrack) ? null : effectiveTrack;
            SmartTags?.SetTargetTrack(effectiveTrack);
            NotifyTagsTargetProperties();
            OnPropertyChanged(nameof(HasRightExtensionTarget));

            if (!IsRightPanelOpen)
            {
                IsRightPanelOpen = true;
            }

            if (IsAlbumViewMaximized)
            {
                IsAlbumViewMaximized = false;
            }

            ActiveRightExtensionPanel = RightExtensionPanelType.Tags;
        }

        /// <summary>
        /// タグパネルの表示対象を現在再生中の楽曲へ戻します
        /// </summary>
        public void ReturnTagsToPlayingTrack()
        {
            if (CurrentTrack == null)
            {
                return;
            }

            _selectedTagsTargetTrack = null;
            SmartTags?.ReturnToPlayingTrack();
            NotifyTagsTargetProperties();
        }

        private void CloseRightExtensionPanel()
        {
            ActiveRightExtensionPanel = RightExtensionPanelType.None;
            if (!IsAlbumViewMaximized)
            {
                IsAlbumViewMaximized = true;
            }
        }

        private void OnLyricsCloseRequested()
        {
            CloseRightExtensionPanel();
        }

        /// <summary>
        /// 指定楽曲を対象に右側タブ下部拡張領域へ LRC 自動生成パネルを展開します
        /// </summary>
        /// <param name="targetTrack">対象楽曲（未指定時は現在再生中楽曲）</param>
        public void OpenLrcGenerator(Track? targetTrack = null)
        {
            Track? effectiveTrack = targetTrack ?? CurrentTrack;
            if (effectiveTrack == null)
            {
                return;
            }

            LrcGenerator?.SetTargetTrack(effectiveTrack);
            OnPropertyChanged(nameof(HasRightExtensionTarget));

            if (!IsRightPanelOpen)
            {
                IsRightPanelOpen = true;
            }

            if (IsAlbumViewMaximized)
            {
                IsAlbumViewMaximized = false;
            }

            ActiveRightExtensionPanel = RightExtensionPanelType.LrcGenerator;
            RaiseRightExtensionCommandsCanExecuteChanged();
        }

        private void OnLrcGeneratorBackToLyricsRequested()
        {
            if (!HasRightExtensionTarget)
            {
                return;
            }

            if (IsAlbumViewMaximized)
            {
                IsAlbumViewMaximized = false;
            }

            ActiveRightExtensionPanel = RightExtensionPanelType.Lyrics;
        }

        private void OnLrcGeneratorCloseRequested()
        {
            CloseRightExtensionPanel();
        }

        private void NotifyRightExtensionTabPropertiesChanged()
        {
            OnPropertyChanged(nameof(IsLyricsTabSelected));
            OnPropertyChanged(nameof(IsDashboardTabSelected));
            OnPropertyChanged(nameof(IsTagsTabSelected));
            OnPropertyChanged(nameof(IsLyricsPanelVisible));
            OnPropertyChanged(nameof(IsLrcGeneratorPanelVisible));
            OnPropertyChanged(nameof(IsDashboardPanelVisible));
            OnPropertyChanged(nameof(IsTagsPanelVisible));
        }

        private void NotifyRightExtensionVisibilityChanged()
        {
            OnPropertyChanged(nameof(IsRightExtensionAreaVisible));
            OnPropertyChanged(nameof(IsLyricsViewVisible));
            OnPropertyChanged(nameof(IsLrcGeneratorViewVisible));
            OnPropertyChanged(nameof(IsDashboardViewVisible));
            OnPropertyChanged(nameof(IsTagsViewVisible));
            UpdateRightExtensionActiveViewStates();
        }

        private void NotifyTagsTargetProperties()
        {
            OnPropertyChanged(nameof(TagsTargetTrack));
            OnPropertyChanged(nameof(IsTagsShowingNonPlayingTrack));
            OnPropertyChanged(nameof(CanReturnTagsToPlayingTrack));
            OnPropertyChanged(nameof(TagsTargetTrackTitle));
            OnPropertyChanged(nameof(TagsTargetTrackArtist));
            RaiseRightExtensionCommandsCanExecuteChanged();
        }

        private void RaiseRightExtensionCommandsCanExecuteChanged()
        {
            RunOnUiThread(() =>
            {
                _toggleAlbumViewSizeModeCommand?.RaiseCanExecuteChanged();
                _selectRightExtensionTabCommand?.RaiseCanExecuteChanged();
                _returnTagsToPlayingTrackCommand?.RaiseCanExecuteChanged();
                CommandManager.InvalidateRequerySuggested();
            });
        }

        private void UpdateRightExtensionActiveViewStates()
        {
            if (Lyrics != null)
            {
                Lyrics.IsActiveView = IsLyricsViewVisible;
            }

            if (ListeningStats != null)
            {
                ListeningStats.IsActiveView = IsDashboardViewVisible;
            }

            if (SmartTags != null)
            {
                SmartTags.IsActiveView = IsTagsViewVisible;
            }
        }

        private void OnSmartTagsPlaybackRequested(IReadOnlyList<Track> tracks, Track? startTrack, string name, string subtitle)
        {
            ApplyPlaybackList(tracks, name, subtitle, startTrack);
        }

        private void OnSmartTagsPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (SmartTags == null)
            {
                return;
            }

            if (e.PropertyName is nameof(SmartTagsViewModel.TargetTrack)
                or nameof(SmartTagsViewModel.IsShowingNonPlayingTrack)
                or nameof(SmartTagsViewModel.CanReturnToPlayingTrack))
            {
                Track? syncedPinnedTrack = SmartTags.IsShowingNonPlayingTrack ? SmartTags.TargetTrack : null;
                if (!ReferenceEquals(_selectedTagsTargetTrack, syncedPinnedTrack))
                {
                    _selectedTagsTargetTrack = syncedPinnedTrack;
                    OnPropertyChanged(nameof(HasRightExtensionTarget));
                    NotifyTagsTargetProperties();
                }
            }
        }

        private static bool IsSameTrack(Track? a, Track? b)
        {
            if (ReferenceEquals(a, b))
            {
                return true;
            }

            if (a == null || b == null)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(a.FilePath) && !string.IsNullOrWhiteSpace(b.FilePath))
            {
                return string.Equals(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase);
            }

            return a.Id == b.Id;
        }

        private void OnRecentEnqueueRequested(IReadOnlyList<Track> tracks, bool playNext)
        {
            EnqueueTracksAndNotify(tracks, playNext);
        }

        private void OnLibraryStatsPlaybackRequested(IReadOnlyList<Track> tracks, Track? startTrack, string name, string subtitle)
        {
            ApplyPlaybackList(tracks, name, subtitle, startTrack);
        }

        private void OnLibraryStatsEnqueueRequested(IReadOnlyList<Track> tracks, bool playNext)
        {
            EnqueueTracksAndNotify(tracks, playNext);
        }

        private void OnLibraryStatsArtistNavigationRequested(string artistName)
        {
            if (Artists?.SelectArtistByName(artistName) == true)
            {
                CurrentViewType = ViewType.Artists;
            }
        }

        private void OnLibraryStatsAlbumNavigationRequested(Album album)
        {
            NavigateToAlbumDetail(album);
        }

        private List<CommandPaletteActionDescriptor> BuildCommandPaletteActions()
        {
            var actions = new List<CommandPaletteActionDescriptor>
            {
                new()
                {
                    Id = "cmd:refresh-workspace",
                    Title = "表示を最新の状態に更新（リフレッシュ）",
                    Subtitle = "表示 • お気に入り・プレイリスト・タグ・EQプリセット・履歴・統計を最新化",
                    ShortcutHint = "F5",
                    Keywords = "refresh reload sync 更新 リフレッシュ 最新 再読み込み 同期",
                    CanExecute = () => !IsRefreshing,
                    Execute = () =>
                    {
                        if (RefreshWorkspaceCommand.CanExecute(null))
                        {
                            RefreshWorkspaceCommand.Execute(null);
                        }
                    }
                },
                new()
                {
                    Id = "cmd:toggle-zen-mode",
                    Title = IsZenMode ? "フォーカスモード (Zen Mode) を終了" : "フォーカスモード (Zen Mode) を開始",
                    Subtitle = "レイアウト • 周辺ペインを格納して表示に集中 (Esc で復帰)",
                    ShortcutHint = IsZenMode ? "Esc" : string.Empty,
                    Keywords = "zen focus フォーカス 集中 モード レイアウト",
                    Execute = ToggleZenMode
                },
                new()
                {
                    Id = "cmd:preset-listening",
                    Title = "レイアウトプリセット: 鑑賞モード",
                    Subtitle = "レイアウト • 右側最大化パネル＋スペクトラム表示へ一括切替",
                    Keywords = "preset listening プリセット 鑑賞 音楽 レイアウト",
                    Execute = () => ApplyLayoutPreset(WorkspaceLayoutPreset.Listening)
                },
                new()
                {
                    Id = "cmd:preset-editing",
                    Title = "レイアウトプリセット: 歌詞・タグ編集モード",
                    Subtitle = "レイアウト • 左サイドバー固定＋右側拡張タブ表示へ一括切替",
                    Keywords = "preset editing lyrics tags プリセット 歌詞 タグ 編集 レイアウト",
                    Execute = () => ApplyLayoutPreset(WorkspaceLayoutPreset.Editing)
                },
                new()
                {
                    Id = "cmd:preset-default",
                    Title = "レイアウトプリセット: 初期状態にリセット",
                    Subtitle = "レイアウト • 全ペインを規定の初期配置へ復元",
                    Keywords = "preset default reset プリセット 初期 リセット レイアウト",
                    Execute = () => ApplyLayoutPreset(WorkspaceLayoutPreset.Default)
                },
                new()
                {
                    Id = "cmd:sidebar-mode-auto",
                    Title = "左サイドバー: 自動展開（ホバー時に展開）",
                    Subtitle = "レイアウト • 通常 50px、マウスホバーで 200px へ一時展開",
                    Keywords = "sidebar left auto hover サイドバー 左 自動展開 ホバー レイアウト",
                    Execute = () => SidebarMode = SidebarDisplayMode.AutoExpand
                },
                new()
                {
                    Id = "cmd:sidebar-mode-expanded",
                    Title = "左サイドバー: 常時展開（固定）",
                    Subtitle = "レイアウト • 左サイドバーを 200px で常時固定表示",
                    Keywords = "sidebar left pin expand サイドバー 左 固定 常時展開 レイアウト",
                    Execute = () => SidebarMode = SidebarDisplayMode.PinnedExpanded
                },
                new()
                {
                    Id = "cmd:sidebar-mode-collapsed",
                    Title = "左サイドバー: 常時閉（折りたたみ固定）",
                    Subtitle = "レイアウト • 左サイドバーを 50px で固定しホバー展開を無効化",
                    Keywords = "sidebar left pin collapse close サイドバー 左 常時閉 折りたたみ 固定 レイアウト",
                    Execute = () => SidebarMode = SidebarDisplayMode.PinnedCollapsed
                },
                new()
                {
                    Id = "cmd:toggle-right-panel",
                    Title = IsRightPanelOpen ? "右側情報パネルを閉じる" : "右側情報パネルを開く",
                    Subtitle = "レイアウト • アルバム情報・歌詞・タグパネルの表示を切替",
                    Keywords = "right panel pane サイドパネル 右パネル レイアウト",
                    Execute = () => IsRightPanelOpen = !IsRightPanelOpen
                },
                new()
                {
                    Id = "cmd:toggle-play-queue",
                    Title = IsPlayQueuePanelOpen ? "再生キューパネルを閉じる" : "再生キューパネルを開く",
                    Subtitle = "レイアウト • 再生リスト・履歴スライドパネルの表示を切替",
                    Keywords = "queue 再生キュー キュー リスト 履歴",
                    Execute = () => IsPlayQueuePanelOpen = !IsPlayQueuePanelOpen
                },
                new()
                {
                    Id = "cmd:toggle-spectrum",
                    Title = SpectrumAnalyzer?.IsSpectrumVisible == true ? "スペクトラムアナライザを閉じる" : "スペクトラムアナライザを開く",
                    Subtitle = "レイアウト • 下部スペクトラムドロワーの表示を切替",
                    Keywords = "spectrum analyzer スペクトラム 下部パネル ドロワー",
                    CanExecute = () => SpectrumAnalyzer != null,
                    Execute = () =>
                    {
                        if (SpectrumAnalyzer != null)
                        {
                            SpectrumAnalyzer.IsSpectrumVisible = !SpectrumAnalyzer.IsSpectrumVisible;
                        }
                    }
                },
                new()
                {
                    Id = "cmd:toggle-status-bar",
                    Title = IsStatusBarVisible ? "下部ステータスバーを非表示にする" : "下部ステータスバーを表示する",
                    Subtitle = "レイアウト • 画面最下端のステータスバー（フッター）の表示を切替",
                    Keywords = "status bar footer ステータスバー フッター 下部 レイアウト",
                    Execute = () => IsStatusBarVisible = !IsStatusBarVisible
                },
                new()
                {
                    Id = "cmd:toggle-theme",
                    Title = "テーマを切り替え (Dark / Light)",
                    Subtitle = "外観 • ダークテーマとライトテーマを即時切替",
                    Keywords = "theme dark light テーマ ダーク ライト 外観",
                    Execute = ToggleTheme
                },
                new()
                {
                    Id = "cmd:toggle-eq",
                    Title = Equalizer?.IsEqualizerEnabled == true ? "イコライザーを OFF (BYPASS) にする" : "イコライザーを ON にする",
                    Subtitle = "オーディオ • 10バンドイコライザーの有効／バイパスを切替",
                    Keywords = "eq equalizer bypass イコライザー バイパス",
                    CanExecute = () => Equalizer != null,
                    Execute = () =>
                    {
                        if (Equalizer != null)
                        {
                            Equalizer.IsEqualizerEnabled = !Equalizer.IsEqualizerEnabled;
                        }
                    }
                },
                new()
                {
                    Id = "cmd:play-pause",
                    Title = IsPlaying ? "再生を一時停止" : "再生を開始 / 再開",
                    Subtitle = "再生制御 • 再生と一時停止を切替",
                    Keywords = "play pause 再生 一時停止",
                    Execute = () =>
                    {
                        if (TogglePlayPauseCommand.CanExecute(null))
                        {
                            TogglePlayPauseCommand.Execute(null);
                        }
                    }
                },
                new()
                {
                    Id = "cmd:next-track",
                    Title = "次の曲へスキップ",
                    Subtitle = "再生制御 • 再生キューの次の楽曲へ移動",
                    Keywords = "next skip 次 曲",
                    Execute = () =>
                    {
                        if (NextCommand.CanExecute(null))
                        {
                            NextCommand.Execute(null);
                        }
                    }
                },
                new()
                {
                    Id = "cmd:prev-track",
                    Title = "前の曲へ戻る",
                    Subtitle = "再生制御 • 再生キューの前の楽曲へ移動",
                    Keywords = "previous prev back 前 曲",
                    Execute = () =>
                    {
                        if (PreviousCommand.CanExecute(null))
                        {
                            PreviousCommand.Execute(null);
                        }
                    }
                },
                new()
                {
                    Id = "cmd:toggle-mute",
                    Title = IsMuted ? "ミュートを解除" : "ミュートにする",
                    Subtitle = "再生制御 • 音声出力のミュート状態を切替",
                    Keywords = "mute volume ミュート 消音 音量",
                    Execute = () =>
                    {
                        if (ToggleMuteCommand.CanExecute(null))
                        {
                            ToggleMuteCommand.Execute(null);
                        }
                    }
                },
                new()
                {
                    Id = "cmd:toggle-shuffle",
                    Title = IsShuffleEnabled ? "シャッフル再生を OFF にする" : "シャッフル再生を ON にする",
                    Subtitle = "再生制御 • シャッフル再生モードを切替",
                    Keywords = "shuffle シャッフル ランダム",
                    Execute = () =>
                    {
                        if (ToggleShuffleCommand.CanExecute(null))
                        {
                            ToggleShuffleCommand.Execute(null);
                        }
                    }
                },
                new()
                {
                    Id = "cmd:toggle-repeat",
                    Title = "リピートモードを切り替え",
                    Subtitle = "再生制御 • リピート設定を切替",
                    Keywords = "repeat リピート 繰り返し",
                    Execute = () =>
                    {
                        if (ToggleRepeatCommand.CanExecute(null))
                        {
                            ToggleRepeatCommand.Execute(null);
                        }
                    }
                },
                new()
                {
                    Id = "cmd:mini-player",
                    Title = "ミニプレイヤーへ切り替え",
                    Subtitle = "ウィンドウ • コンパクトなミニプレイヤー表示へ移行",
                    Keywords = "mini player compact ミニプレイヤー 最小化",
                    Execute = () => SwitchToMiniPlayerRequested?.Invoke(this, EventArgs.Empty)
                },
                new()
                {
                    Id = "cmd:open-tags-search",
                    Title = "スマートタグ・スマートミックスを検索 (#)",
                    Subtitle = "タグ • タグ検索モードへ切り替え",
                    ShortcutHint = "#",
                    Keywords = "tag smart mix タグ スマートミックス",
                    Execute = () => CommandPalette.Open(CommandPaletteMode.Tag)
                },
                new()
                {
                    Id = "cmd:nav-all-songs",
                    Title = "画面移動: すべての曲",
                    Subtitle = "ナビゲーション • 全曲一覧ビューを表示",
                    Keywords = "all songs tracks すべての曲 全曲 画面",
                    Execute = () => SwitchViewCommand.Execute(ViewType.AllSongs)
                },
                new()
                {
                    Id = "cmd:nav-albums",
                    Title = "画面移動: アルバム一覧",
                    Subtitle = "ナビゲーション • アルバムグリッド／リストを表示",
                    Keywords = "albums library アルバム ライブラリ 画面",
                    Execute = () => SwitchViewCommand.Execute(ViewType.Albums)
                },
                new()
                {
                    Id = "cmd:nav-artists",
                    Title = "画面移動: アーティスト一覧",
                    Subtitle = "ナビゲーション • アーティスト別一覧を表示",
                    Keywords = "artists アーティスト 画面",
                    Execute = () => SwitchViewCommand.Execute(ViewType.Artists)
                },
                new()
                {
                    Id = "cmd:nav-folders",
                    Title = "画面移動: フォルダ",
                    Subtitle = "ナビゲーション • フォルダ構成ビューを表示",
                    Keywords = "folders フォルダ 画面",
                    Execute = () => SwitchViewCommand.Execute(ViewType.Folders)
                },
                new()
                {
                    Id = "cmd:nav-favorites",
                    Title = "画面移動: お気に入り",
                    Subtitle = "ナビゲーション • お気に入り楽曲一覧を表示",
                    Keywords = "favorites お気に入り 画面",
                    Execute = () => SwitchViewCommand.Execute(ViewType.Favorites)
                },
                new()
                {
                    Id = "cmd:nav-playlists",
                    Title = "画面移動: プレイリスト",
                    Subtitle = "ナビゲーション • プレイリスト一覧を表示",
                    Keywords = "playlists プレイリスト 画面",
                    Execute = () => SwitchViewCommand.Execute(ViewType.Playlists)
                },
                new()
                {
                    Id = "cmd:nav-recent",
                    Title = "画面移動: 最近再生した曲",
                    Subtitle = "ナビゲーション • 最近の再生履歴ビューを表示",
                    Keywords = "recent history 最近 履歴 画面",
                    Execute = () => SwitchViewCommand.Execute(ViewType.Recent)
                },
                new()
                {
                    Id = "cmd:nav-stats",
                    Title = "画面移動: リスニング統計",
                    Subtitle = "ナビゲーション • ライブラリ全体の統計ビューを表示",
                    Keywords = "stats statistics リスニング 統計 画面",
                    Execute = () => SwitchViewCommand.Execute(ViewType.ListeningStats)
                },
                new()
                {
                    Id = "cmd:nav-equalizer",
                    Title = "画面移動: イコライザー",
                    Subtitle = "ナビゲーション • 10バンドイコライザー設定画面を表示",
                    Keywords = "equalizer eq イコライザー 画面",
                    Execute = () => SwitchViewCommand.Execute(ViewType.Equalizer)
                },
                new()
                {
                    Id = "cmd:nav-device-sync",
                    Title = "画面移動: 機器転送",
                    Subtitle = "ナビゲーション • USB/MTP 機器転送画面を表示",
                    Keywords = "device sync mtp 機器 転送 同期 画面",
                    CanExecute = () => IsDeviceConnected,
                    Execute = () =>
                    {
                        if (SwitchToDeviceSyncCommand.CanExecute(null))
                        {
                            SwitchToDeviceSyncCommand.Execute(null);
                        }
                    }
                },
                new()
                {
                    Id = "cmd:open-settings",
                    Title = "設定を開く",
                    Subtitle = "アプリケーション設定ダイアログを表示",
                    Keywords = "settings preferences config 設定",
                    Execute = () => ShowSettings()
                },
                new()
                {
                    Id = "cmd:show-shortcuts",
                    Title = "キーボードショートカット一覧を表示",
                    Subtitle = "ヘルプ • カスタム割り当てと標準ショートカットを確認",
                    Keywords = "shortcut keymap hotkey cheatsheet ショートカット キー 一覧 ヘルプ",
                    Execute = ShowShortcutList
                },
                new()
                {
                    Id = "cmd:show-about",
                    Title = "バージョン情報・ライセンスを表示",
                    Subtitle = "ヘルプ • アプリバージョン・LICENSE・サードパーティ通知を表示",
                    Keywords = "about version license oss notices バージョン ライセンス 情報 ヘルプ",
                    Execute = ShowAboutDialog
                }
            };

            return actions;
        }

        private void PlayTrackFromPalette(Track track)
        {
            ArgumentNullException.ThrowIfNull(track);

            if (PlayTrackCommand.CanExecute(track))
            {
                PlayTrackCommand.Execute(track);
                return;
            }

            _audioService.PlayTrack(track);
        }

        private void SelectArtistFromPalette(string artistName)
        {
            if (string.IsNullOrWhiteSpace(artistName))
            {
                return;
            }

            CurrentViewType = ViewType.Artists;
            Artists?.SelectArtistByName(artistName);
        }

        private void OpenPlaylistFromPalette(UserPlaylist playlist)
        {
            ArgumentNullException.ThrowIfNull(playlist);
            CurrentViewType = ViewType.PlaylistTracks;
            if (Playlist != null)
            {
                _ = Playlist.SelectPlaylistAsync(playlist);
            }
        }

        private void ExecuteTagFromPalette(string tagName)
        {
            if (string.IsNullOrWhiteSpace(tagName))
            {
                return;
            }

            if (SmartTags?.PlaySmartMixForTag(tagName) == true)
            {
                return;
            }

            if (CurrentTrack != null)
            {
                OpenTrackTags(CurrentTrack);
            }
        }

        /// <summary>
        /// アンマネージドリソースおよびマネージドリソースを解放します
        /// </summary>
        /// <param name="disposing">マネージドリソースを破棄するかどうか</param>
        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                _disposed = true;
                if (disposing)
                {
                    Interlocked.Increment(ref _tabBackgroundLoadVersion);
                    StopDeviceSyncFallbackTimer();
                    if (_deviceSyncFallbackTimer != null)
                    {
                        _deviceSyncFallbackTimer.Tick -= OnDeviceSyncFallbackTimerTick;
                        _deviceSyncFallbackTimer = null;
                    }
                    CancelDeviceChangeDebounce();
                    try
                    {
                        _lifecycleCts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                    finally
                    {
                        _lifecycleCts.Dispose();
                    }
                    BreadcrumbBar?.Dispose();
                    StatusBar?.Dispose();
                    if (Playlist != null)
                    {
                        Playlist.PlaylistsChanged -= OnPlaylistsChanged;
                        Playlist.PlaylistDeleted -= OnPlaylistDeleted;
                        Playlist.PropertyChanged -= OnPlaylistViewModelPropertyChanged;
                        Playlist.IsPlaylistPinnedResolver = null;
                        Playlist.PinToggleRequested = null;
                    }
                    if (Library != null)
                    {
                        Library.AlbumDetailRequested -= OnLibraryAlbumDetailRequested;
                        Library.FolderScanRequested -= OnLibraryFolderScanRequested;
                    }
                    if (AlbumDetail != null)
                    {
                        AlbumDetail.PlaybackRequested -= OnAlbumDetailPlaybackRequested;
                        AlbumDetail.EnqueueRequested -= OnAlbumDetailEnqueueRequested;
                        AlbumDetail.BackRequested -= OnAlbumDetailBackRequested;
                        if (_ownsAlbumDetail)
                        {
                            AlbumDetail.Dispose();
                        }
                    }
                    if (AllSongs != null)
                    {
                        AllSongs.PlaybackRequested -= OnAllSongsPlaybackRequested;
                        AllSongs.EnqueueRequested -= OnAllSongsEnqueueRequested;
                        AllSongs.GenerateLrcRequested -= OpenLrcGenerator;
                        if (_ownsAllSongs)
                        {
                            AllSongs.Dispose();
                        }
                    }
                    if (Favorites != null)
                    {
                        Favorites.PlaybackRequested -= OnAllSongsPlaybackRequested;
                        Favorites.EnqueueRequested -= OnAllSongsEnqueueRequested;
                        Favorites.GenerateLrcRequested -= OpenLrcGenerator;
                        if (_ownsFavorites)
                        {
                            Favorites.Dispose();
                        }
                    }
                    if (Artists != null)
                    {
                        Artists.PlaybackRequested -= OnArtistsPlaybackRequested;
                        Artists.EnqueueRequested -= OnArtistsEnqueueRequested;
                        if (_ownsArtists)
                        {
                            Artists.Dispose();
                        }
                    }
                    if (Recent != null)
                    {
                        Recent.PlaybackRequested -= OnRecentPlaybackRequested;
                        Recent.EnqueueRequested -= OnRecentEnqueueRequested;
                        if (_ownsRecent)
                        {
                            Recent.Dispose();
                        }
                    }
                    if (Lyrics != null)
                    {
                        Lyrics.CloseRequested -= OnLyricsCloseRequested;
                        Lyrics.GenerateLrcRequested -= OpenLrcGenerator;
                        Lyrics.IsActiveView = false;
                        if (_ownsLyrics)
                        {
                            Lyrics.Dispose();
                        }
                    }
                    if (LrcGenerator != null)
                    {
                        LrcGenerator.BackToLyricsRequested -= OnLrcGeneratorBackToLyricsRequested;
                        LrcGenerator.CloseRequested -= OnLrcGeneratorCloseRequested;
                        if (_ownsLrcGenerator)
                        {
                            LrcGenerator.Dispose();
                        }
                    }
                    if (ListeningStats != null)
                    {
                        ListeningStats.IsActiveView = false;
                        if (_ownsListeningStats)
                        {
                            ListeningStats.Dispose();
                        }
                    }
                    if (SmartTags != null)
                    {
                        SmartTags.PlaybackRequested -= OnSmartTagsPlaybackRequested;
                        SmartTags.PropertyChanged -= OnSmartTagsPropertyChanged;
                        SmartTags.IsActiveView = false;
                        if (_ownsSmartTags)
                        {
                            SmartTags.Dispose();
                        }
                    }
                    if (LibraryStats != null)
                    {
                        LibraryStats.PlaybackRequested -= OnLibraryStatsPlaybackRequested;
                        LibraryStats.EnqueueRequested -= OnLibraryStatsEnqueueRequested;
                        LibraryStats.ArtistNavigationRequested -= OnLibraryStatsArtistNavigationRequested;
                        LibraryStats.AlbumNavigationRequested -= OnLibraryStatsAlbumNavigationRequested;
                        LibraryStats.IsActiveView = false;
                        if (_ownsLibraryStats)
                        {
                            LibraryStats.Dispose();
                        }
                    }
                    if (_ownsToastService)
                    {
                        _toastService.Dispose();
                    }
                    CommandPalette?.Dispose();
                    Folder?.Dispose();
                    DeviceBrowser?.Dispose();
                    _fallbackServiceProvider?.Dispose();
                    _fallbackServiceProvider = null;
                    if (!_audioServiceOwnedByFallbackProvider)
                    {
                        (_audioService as IDisposable)?.Dispose();
                    }
                }
            }
        }

        /// <summary>
        /// アルバム除去通知を受け取った際、ライブラリから実際に削除された曲のみを表示中プレイリストおよび再生一覧から除去します。
        /// アーティスト名やアルバム名の変更により旧アルバムが外れた場合でも、同一 TrackId の曲がライブラリに残存していれば表示を維持します。
        /// </summary>
        /// <param name="removedAlbum">一覧から外れたアルバム</param>
        /// <param name="remainingLibraryTracks">現在ライブラリに残存している全トラック</param>
        /// <param name="playlist">表示中プレイリストViewModel</param>
        /// <param name="playbackListTracks">再生トラック一覧</param>
        internal static void RemoveTracksNotInLibrary(
            Album removedAlbum,
            IEnumerable<Track>? remainingLibraryTracks,
            Presentation.ViewModels.PlaylistViewModel? playlist,
            ObservableCollection<Track> playbackListTracks)
        {
            if (removedAlbum == null)
            {
                return;
            }

            var remainingTrackIds = remainingLibraryTracks?.Select(t => t.Id).ToHashSet();
            foreach (var track in removedAlbum.Tracks)
            {
                if (remainingTrackIds != null && remainingTrackIds.Contains(track.Id))
                {
                    continue;
                }

                playlist?.RemoveDisplayedTrack(track);
                playbackListTracks.Remove(track);
            }
        }
    }
}
