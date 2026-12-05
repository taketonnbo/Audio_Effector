using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Services;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Views;
using MediaDevices;
using Microsoft.Extensions.DependencyInjection;
using NLog;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 外部デバイスのブラウズ・楽曲転送機能を管理するViewModel。
/// DeviceSyncView の DataContext として直接バインドされ、業務処理は <see cref="DataTransferApplicationService"/> へ委譲します。
/// </summary>
public class DeviceBrowserViewModel : ViewModelBase, IDisposable
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly Func<IReadOnlyList<AlbumItemViewModel>> _getAlbums;
    private readonly Action _onCheckDeviceAlbumsRequested;
    private readonly ISettingsService? _settingsService;
    private readonly DataTransferApplicationService _dataTransferService;
    private readonly Func<string, long> _getFileSizeBytes;
    private readonly Func<MainViewModel.DeviceViewModel, string, (bool HasInfo, long TotalBytes, long FreeBytes)>? _customReadDeviceStorageSpace;
    private readonly Func<MainViewModel.DeviceViewModel, IMtpDeviceClient?>? _customResolveMtpClient;
    private readonly IDialogService _dialogService;
    private readonly IToastService? _toastService;
    private readonly IFileSystemService _fileSystemService;
    private readonly Action<string, string> _showMessage;
    private readonly Func<TransferConfirmationRequest, bool> _confirmTransfer;
    private readonly Action<TransferResultSummary> _showTransferResult;
    private readonly Action<string>? _onLibraryImportCompleted;
    private readonly Dictionary<string, long> _fileSizeCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<AlbumItemViewModel> _subscribedAlbums = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TrackItemViewModel> _subscribedTracks = new(ReferenceEqualityComparer.Instance);
    private readonly ExplicitRelayCommand _transferSelectedCommand;
    private readonly ExplicitRelayCommand _cancelTransferCommand;
    private CancellationTokenSource? _checkDeviceAlbumsCts;
    private CancellationTokenSource? _storageRefreshCts;
    private CancellationTokenSource? _transferCts;
    private bool _suppressSelectionSummaryUpdates;
    private volatile bool _isDisposed;
    private volatile bool _suppressTransferResultNotification;
    private int _isSelectionSummaryPending;
    private bool _canTransferSelected;
    private string _transferDisabledHint = string.Empty;

    /// <summary>
    /// 使用中のデータ転送アプリケーションサービスを取得します（テスト検証用）
    /// </summary>
    internal DataTransferApplicationService DataTransferService => _dataTransferService;

    /// <summary>
    /// 接続されている外部デバイス一覧を取得または設定します
    /// </summary>
    public ObservableCollection<MainViewModel.DeviceViewModel> RemovableDrives { get; set; } = new ObservableCollection<MainViewModel.DeviceViewModel>();

    /// <summary>
    /// 接続中の外部デバイスが 1 台以上存在するかどうかを取得します
    /// </summary>
    public bool HasConnectedDevices => RemovableDrives.Count > 0;

    private int _selectedAlbumCount;
    /// <summary>
    /// 転送対象として選択されているアルバム数を取得します
    /// </summary>
    public int SelectedAlbumCount
    {
        get => _selectedAlbumCount;
        private set => SetProperty(ref _selectedAlbumCount, value);
    }

    private int _selectedTrackCount;
    /// <summary>
    /// 転送対象として選択されている未転送トラック数を取得します
    /// </summary>
    public int SelectedTrackCount
    {
        get => _selectedTrackCount;
        private set => SetProperty(ref _selectedTrackCount, value);
    }

    private long _selectedTotalBytes;
    /// <summary>
    /// 転送対象として選択されている楽曲の合計ファイルサイズ（バイト）を取得します
    /// </summary>
    public long SelectedTotalBytes
    {
        get => _selectedTotalBytes;
        private set => SetProperty(ref _selectedTotalBytes, value);
    }

    private bool _isInsufficientSpace;
    /// <summary>
    /// 選択中楽曲の合計サイズが接続機器の空き容量を超過しているかどうかを取得します
    /// </summary>
    public bool IsInsufficientSpace
    {
        get => _isInsufficientSpace;
        private set => SetProperty(ref _isInsufficientSpace, value);
    }

    private string _selectedSizeSummaryText = "選択中: 0 曲";
    /// <summary>
    /// 選択中楽曲の件数・合計サイズ・空き容量判定のサマリ文字列を取得します
    /// </summary>
    public string SelectedSizeSummaryText
    {
        get => _selectedSizeSummaryText;
        private set => SetProperty(ref _selectedSizeSummaryText, value);
    }

    private bool _isCurrentFolderDefault;
    /// <summary>
    /// 現在表示中のフォルダが選択中機器の既定転送先フォルダとして登録されているかどうかを取得します
    /// </summary>
    public bool IsCurrentFolderDefault
    {
        get => _isCurrentFolderDefault;
        private set => SetProperty(ref _isCurrentFolderDefault, value);
    }

    private string _currentDeviceDefaultFolderPath = string.Empty;
    /// <summary>
    /// 選択中機器に登録されている既定転送先フォルダパス（未登録時は空文字）を取得します
    /// </summary>
    public string CurrentDeviceDefaultFolderPath
    {
        get => _currentDeviceDefaultFolderPath;
        private set
        {
            if (SetProperty(ref _currentDeviceDefaultFolderPath, value))
            {
                OnPropertyChanged(nameof(HasDefaultFolderForSelectedDevice));
            }
        }
    }

    /// <summary>
    /// 選択中機器に既定転送先フォルダが登録されているかどうかを取得します
    /// </summary>
    public bool HasDefaultFolderForSelectedDevice => !string.IsNullOrEmpty(_currentDeviceDefaultFolderPath);

    private string _defaultFolderStatusMessage = string.Empty;
    /// <summary>
    /// 既定フォルダ自動遷移時のフォールバック通知メッセージを取得します
    /// </summary>
    public string DefaultFolderStatusMessage
    {
        get => _defaultFolderStatusMessage;
        private set
        {
            if (SetProperty(ref _defaultFolderStatusMessage, value))
            {
                OnPropertyChanged(nameof(HasDefaultFolderStatusMessage));
            }
        }
    }

    /// <summary>
    /// 既定フォルダに関するステータス通知メッセージが存在するかどうかを取得します
    /// </summary>
    public bool HasDefaultFolderStatusMessage => !string.IsNullOrEmpty(_defaultFolderStatusMessage);

    private MainViewModel.DeviceViewModel? _selectedDevice;

    /// <summary>
    /// 現在選択されている同期対象デバイス。
    /// 変更時にデバイスへの接続や初期ディレクトリ読み込みを行います。
    /// </summary>
    public MainViewModel.DeviceViewModel? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            if (_selectedDevice != value)
            {
                if (_selectedDevice?.Type == MainViewModel.DeviceType.MTP)
                {
                    var previousClient = DeviceStorageClientBridge.ResolveClient(_dataTransferService, _selectedDevice, _customResolveMtpClient, _fileSystemService);
                    _dataTransferService.DisconnectDevice(previousClient);
                }

                _selectedDevice = value;
                OnPropertyChanged();

                if (_selectedDevice != null)
                {
                    DefaultFolderStatusMessage = string.Empty;

                    if (_selectedDevice.Type == MainViewModel.DeviceType.MTP)
                    {
                        var mtpClient = DeviceStorageClientBridge.ResolveClient(_dataTransferService, _selectedDevice, _customResolveMtpClient, _fileSystemService);
                        if (mtpClient != null)
                        {
                            try
                            {
                                _dataTransferService.ConnectDevice(mtpClient);
                                string initialPath = ResolveInitialDirectoryPath(
                                    _selectedDevice,
                                    @"\",
                                    p =>
                                    {
                                        try { return mtpClient.DirectoryExists(p); }
                                        catch { return false; }
                                    },
                                    out bool fellBack);
                                if (fellBack)
                                {
                                    DefaultFolderStatusMessage = "記憶していた既定フォルダが見つからないため、ルートフォルダを表示しました。";
                                }

                                LoadDeviceDirectories(initialPath);
                            }
                            catch (Exception ex)
                            {
                                DeviceDirectories.Clear();
                                CurrentDevicePath = string.Empty;
                                UpdateDefaultFolderState();
                                CheckDeviceAlbums();
                                _showMessage($"デバイスへの接続に失敗しました: {ex.Message}", "接続エラー");
                            }
                        }
                    }
                    else if (_selectedDevice.Type == MainViewModel.DeviceType.FileSystem)
                    {
                        string rootPath = _selectedDevice.Drive?.RootDirectory.FullName ?? _selectedDevice.RootPath;
                        if (!string.IsNullOrEmpty(rootPath))
                        {
                            string initialPath = ResolveInitialDirectoryPath(
                                _selectedDevice,
                                rootPath,
                                p =>
                                {
                                    try { return _fileSystemService.DirectoryExists(p); }
                                    catch { return false; }
                                },
                                out bool fellBack);
                            if (fellBack)
                            {
                                DefaultFolderStatusMessage = "記憶していた既定フォルダが見つからないため、ルートフォルダを表示しました。";
                            }

                            LoadDeviceDirectories(initialPath);
                        }
                    }

                    UpdateDefaultFolderState();
                    _ = RefreshSelectedDeviceStorageAsync();
                }
                else
                {
                    CancelPendingStorageRefresh();
                    DefaultFolderStatusMessage = string.Empty;
                    DeviceDirectories.Clear();
                    CurrentDevicePath = string.Empty;
                    UpdateDefaultFolderState();
                    CheckDeviceAlbums();
                    UpdateSelectionSummary();
                }

                NotifyTransferGuardStateChanged();
            }
        }
    }

    private double _transferProgress;
    /// <summary>
    /// ファイル転送の進捗状況（0-100）
    /// </summary>
    public double TransferProgress
    {
        get => _transferProgress;
        set
        {
            if (SetProperty(ref _transferProgress, value))
            {
                OnPropertyChanged(nameof(TransferProgressCountText));
            }
        }
    }

    private int _transferCurrentCount;
    /// <summary>
    /// 現在転送処理中または完了済みの曲数を取得します
    /// </summary>
    public int TransferCurrentCount
    {
        get => _transferCurrentCount;
        private set
        {
            if (SetProperty(ref _transferCurrentCount, value))
            {
                OnPropertyChanged(nameof(TransferProgressCountText));
            }
        }
    }

    private int _transferTotalCount;
    /// <summary>
    /// 転送対象の総曲数を取得します
    /// </summary>
    public int TransferTotalCount
    {
        get => _transferTotalCount;
        private set
        {
            if (SetProperty(ref _transferTotalCount, value))
            {
                OnPropertyChanged(nameof(TransferProgressCountText));
            }
        }
    }

    private string _currentTransferFileName = string.Empty;
    /// <summary>
    /// 現在転送処理中の楽曲ファイル名を取得します
    /// </summary>
    public string CurrentTransferFileName
    {
        get => _currentTransferFileName;
        private set => SetProperty(ref _currentTransferFileName, value);
    }

    private string _transferPhaseText = string.Empty;
    /// <summary>
    /// 現在の転送処理フェーズテキストを取得します
    /// </summary>
    public string TransferPhaseText
    {
        get => _transferPhaseText;
        private set => SetProperty(ref _transferPhaseText, value);
    }

    private bool _isCancelling;
    /// <summary>
    /// 転送キャンセル処理中かどうかを取得します（二重押下防止用）
    /// </summary>
    public bool IsCancelling
    {
        get => _isCancelling;
        private set
        {
            if (SetProperty(ref _isCancelling, value))
            {
                InvalidateCommandRequery();
            }
        }
    }

    /// <summary>
    /// 転送進捗の件数およびパーセント表示文字列を取得します
    /// </summary>
    public string TransferProgressCountText => TransferTotalCount > 0
        ? $"{TransferCurrentCount} / {TransferTotalCount} 曲 ({TransferProgress:0}%)"
        : $"{TransferProgress:0}%";

    private bool _isTransferring;
    /// <summary>
    /// ファイル転送中かどうか
    /// </summary>
    public bool IsTransferring
    {
        get => _isTransferring;
        set
        {
            if (SetProperty(ref _isTransferring, value))
            {
                InvalidateCommandRequery();
            }
        }
    }

    /// <summary>
    /// デバイス内のディレクトリアイテム一覧を取得または設定します
    /// </summary>
    public ObservableCollection<MainViewModel.DirectoryItem> DeviceDirectories { get; set; } = new ObservableCollection<MainViewModel.DirectoryItem>();

    private string _currentDevicePath = string.Empty;
    /// <summary>
    /// 現在デバイス上で表示しているパス
    /// </summary>
    public string CurrentDevicePath
    {
        get => _currentDevicePath;
        set
        {
            if (_currentDevicePath != value)
            {
                _currentDevicePath = value;
                OnPropertyChanged();
                UpdateDefaultFolderState();
                NotifyTransferGuardStateChanged();
            }
        }
    }

    private MainViewModel.DirectoryItem? _selectedDeviceDirectory;

    /// <summary>
    /// 選択されているディレクトリアイテムを取得または設定します
    /// </summary>
    public MainViewModel.DirectoryItem? SelectedDeviceDirectory
    {
        get => _selectedDeviceDirectory;
        set
        {
            _selectedDeviceDirectory = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// 選択済み楽曲の転送を実行可能かどうかを取得します
    /// </summary>
    public bool CanTransferSelected => _canTransferSelected;

    /// <summary>
    /// 転送ボタン無効時の理由を示すインラインヒント文言を取得します（転送可能または転送中は空文字）
    /// </summary>
    public string TransferDisabledHint => _transferDisabledHint;

    /// <summary>
    /// 転送ボタン無効時に表示するツールチップ文言を取得します（不要時は null）
    /// </summary>
    public string? TransferDisabledToolTip => string.IsNullOrEmpty(_transferDisabledHint) ? null : _transferDisabledHint;

    /// <summary>
    /// 転送ボタン無効理由のインラインヒントを表示するかどうかを取得します
    /// </summary>
    public bool HasTransferDisabledHint => !string.IsNullOrEmpty(_transferDisabledHint);

    /// <summary>
    /// 選択された楽曲を外部デバイスへ転送するコマンドを取得します
    /// </summary>
    public ICommand TransferSelectedCommand { get; }

    /// <summary>
    /// 実行中の楽曲転送を安全に中止するコマンドを取得します
    /// </summary>
    public ICommand CancelTransferCommand { get; }

    /// <summary>
    /// 接続中の外部ドライブ一覧を再検出するコマンドを取得します
    /// </summary>
    public ICommand RefreshDrivesCommand { get; }

    /// <summary>
    /// デバイス内の指定ディレクトリへ移動するコマンドを取得します
    /// </summary>
    public ICommand NavigateDirectoryCommand { get; }

    /// <summary>
    /// デバイス内の親ディレクトリへ移動するコマンドを取得します
    /// </summary>
    public ICommand NavigateUpCommand { get; }

    /// <summary>
    /// ディレクトリ一覧を再読み込みするコマンドを取得します
    /// </summary>
    public ICommand RefreshDirectoryCommand { get; }

    /// <summary>
    /// 外部デバイス管理ダイアログを表示するコマンドを取得します
    /// </summary>
    public ICommand ShowDeviceManagerCommand { get; }

    /// <summary>
    /// 現在表示中のフォルダを選択中機器の既定転送先フォルダとして保存するコマンドを取得します
    /// </summary>
    public ICommand SetDefaultFolderCommand { get; }

    /// <summary>
    /// 選択中機器の既定転送先フォルダ設定を解除するコマンドを取得します
    /// </summary>
    public ICommand ClearDefaultFolderCommand { get; }

    /// <summary>
    /// 現在表示中のフォルダに対する既定転送先フォルダ設定の登録／解除を切り替えるコマンドを取得します
    /// </summary>
    public ICommand ToggleDefaultFolderCommand { get; }

    /// <summary>
    /// PCアルバム一覧（LibraryViewModelから委譲されたAlbumItemsへの読み取り専用参照）
    /// </summary>
    public ObservableCollection<AlbumItemViewModel> Albums => _albumsRef;
    private readonly ObservableCollection<AlbumItemViewModel> _albumsRef;

    /// <summary>
    /// DeviceBrowserViewModelのインスタンスを初期化します
    /// </summary>
    /// <param name="albumsRef">MainViewModelのAlbumsコレクションへの直接参照</param>
    /// <param name="getAlbums">PCアルバム一覧を取得するコールバック</param>
    /// <param name="onCheckDeviceAlbumsRequested">デバイスアルバムチェック要求コールバック</param>
    /// <param name="getFileSizeBytes">トラックのファイルサイズ取得関数（テスト差し替え用、省略時はFileInfoを使用）</param>
    /// <param name="readDeviceStorageSpace">接続機器の容量取得関数（テスト差し替え用、省略時は実ストレージ読取を使用）</param>
    /// <param name="settingsService">アプリケーション設定永続化サービス（既定フォルダ記憶・形式変換・LRC同梱設定用）</param>
    /// <param name="audioTranscodeService">転送時の音声フォーマット変換サービス（省略時は変換なしのパススルー動作）</param>
    /// <param name="lrcParser">`.lrc` 生成元種別判別に使用するパーサー（省略時は LRC 同梱無効）</param>
    /// <param name="onLibraryImportCompleted">機器からの逆転送完了時に PC ライブラリ再反映を要求するコールバック（引数は保存先フォルダパス）</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス（任意）</param>
    /// <param name="dataTransferService">データ転送アプリケーションサービス（任意）</param>
    public DeviceBrowserViewModel(
        ObservableCollection<AlbumItemViewModel> albumsRef,
        Func<IReadOnlyList<AlbumItemViewModel>> getAlbums,
        Action onCheckDeviceAlbumsRequested,
        Func<string, long>? getFileSizeBytes = null,
        Func<MainViewModel.DeviceViewModel, string, (bool HasInfo, long TotalBytes, long FreeBytes)>? readDeviceStorageSpace = null,
        ISettingsService? settingsService = null,
        IAudioTranscodeService? audioTranscodeService = null,
        ILrcParser? lrcParser = null,
        Action<string>? onLibraryImportCompleted = null,
        IDialogService? dialogService = null,
        IToastService? toastService = null,
        IFileSystemService? fileSystemService = null,
        DataTransferApplicationService? dataTransferService = null)
        : this(
            albumsRef,
            getAlbums,
            onCheckDeviceAlbumsRequested,
            getFileSizeBytes,
            readDeviceStorageSpace,
            settingsService,
            audioTranscodeService,
            resolveMtpClient: null,
            showMessage: null,
            lrcParser: lrcParser,
            confirmTransfer: null,
            showTransferResult: null,
            onLibraryImportCompleted: onLibraryImportCompleted,
            dialogService: dialogService,
            toastService: toastService,
            fileSystemService: fileSystemService,
            dataTransferService: dataTransferService)
    {
    }

    /// <summary>
    /// テスト差し替え用の MTP クライアント解決・メッセージ通知デリゲートを含む内部コンストラクタ
    /// </summary>
    /// <param name="albumsRef">MainViewModelのAlbumsコレクションへの直接参照</param>
    /// <param name="getAlbums">PCアルバム一覧を取得するコールバック</param>
    /// <param name="onCheckDeviceAlbumsRequested">デバイスアルバムチェック要求コールバック</param>
    /// <param name="getFileSizeBytes">トラックのファイルサイズ取得関数</param>
    /// <param name="readDeviceStorageSpace">接続機器の容量取得関数</param>
    /// <param name="settingsService">アプリケーション設定永続化サービス</param>
    /// <param name="audioTranscodeService">転送時の音声フォーマット変換サービス</param>
    /// <param name="resolveMtpClient">MTPデバイスクライアント解決関数</param>
    /// <param name="showMessage">ユーザー通知メッセージ表示関数</param>
    /// <param name="lrcParser">`.lrc` 生成元種別判別に使用するパーサー（省略時は LRC 同梱無効）</param>
    /// <param name="confirmTransfer">転送開始前の確認・警告ダイアログ表示関数（省略時は既定のダイアログを使用）</param>
    /// <param name="showTransferResult">転送結果サマリダイアログ表示関数（省略時は既定のダイアログまたは showMessage へ委譲）</param>
    /// <param name="onLibraryImportCompleted">機器からの逆転送完了時に PC ライブラリ再反映を要求するコールバック</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス（任意）</param>
    /// <param name="dataTransferService">データ転送アプリケーションサービス（任意）</param>
    internal DeviceBrowserViewModel(
        ObservableCollection<AlbumItemViewModel> albumsRef,
        Func<IReadOnlyList<AlbumItemViewModel>> getAlbums,
        Action onCheckDeviceAlbumsRequested,
        Func<string, long>? getFileSizeBytes,
        Func<MainViewModel.DeviceViewModel, string, (bool HasInfo, long TotalBytes, long FreeBytes)>? readDeviceStorageSpace,
        ISettingsService? settingsService,
        IAudioTranscodeService? audioTranscodeService,
        Func<MainViewModel.DeviceViewModel, IMtpDeviceClient?>? resolveMtpClient,
        Action<string, string>? showMessage,
        ILrcParser? lrcParser = null,
        Func<TransferConfirmationRequest, bool>? confirmTransfer = null,
        Action<TransferResultSummary>? showTransferResult = null,
        Action<string>? onLibraryImportCompleted = null,
        IDialogService? dialogService = null,
        IToastService? toastService = null,
        IFileSystemService? fileSystemService = null,
        DataTransferApplicationService? dataTransferService = null)
    {
        _albumsRef = albumsRef ?? throw new ArgumentNullException(nameof(albumsRef));
        _getAlbums = getAlbums ?? throw new ArgumentNullException(nameof(getAlbums));
        _onCheckDeviceAlbumsRequested = onCheckDeviceAlbumsRequested ?? throw new ArgumentNullException(nameof(onCheckDeviceAlbumsRequested));
        _fileSystemService = fileSystemService
            ?? App.ServiceProvider?.GetService<IFileSystemService>()
            ?? DefaultFileSystemService.Instance;
        _getFileSizeBytes = getFileSizeBytes ?? DefaultGetFileSizeBytes;
        _customReadDeviceStorageSpace = readDeviceStorageSpace;
        _settingsService = settingsService;
        _dataTransferService = dataTransferService
            ?? TryResolveSharedDataTransferService(settingsService, audioTranscodeService, lrcParser, fileSystemService)
            ?? DeviceStorageClientBridge.CreateService(
                audioTranscodeService: audioTranscodeService,
                settingsService: settingsService,
                lrcParser: lrcParser,
                fileSystemService: _fileSystemService,
                gateway: App.ServiceProvider?.GetService<IDeviceStorageGateway>());
        _customResolveMtpClient = resolveMtpClient;
        _dialogService = dialogService
            ?? App.ServiceProvider?.GetService<IDialogService>()
            ?? new DialogService();
        _toastService = toastService ?? App.ServiceProvider?.GetService<IToastService>();
        _showMessage = showMessage ?? DefaultShowMessage;
        _confirmTransfer = confirmTransfer ?? DefaultConfirmTransfer;
        _onLibraryImportCompleted = onLibraryImportCompleted;
        _showTransferResult = showTransferResult ?? (showMessage != null
            ? summary =>
            {
                bool hasErrors = summary.HasFailedItems || summary.WasAbortedByFatalError;
                string caption = hasErrors ? "Error" : "Success";
                string message = hasErrors
                    ? $"{summary.StatusDescription}\n{string.Join("\n", summary.FailedItems.Select(f => $"{f.TrackTitle}: {f.ErrorReason}"))}"
                    : summary.StatusDescription;
                showMessage(message, caption);
            }
            : DefaultShowTransferResult);

        RemovableDrives.CollectionChanged += OnRemovableDrivesCollectionChanged;
        _albumsRef.CollectionChanged += OnAlbumsCollectionChanged;
        SyncAlbumSubscriptions(_albumsRef);
        UpdateSelectionSummary();

        RefreshDrivesCommand = new RelayCommand(o => RefreshDrives());
        _transferSelectedCommand = new ExplicitRelayCommand(TransferSelected, () => CanTransferSelected);
        TransferSelectedCommand = _transferSelectedCommand;
        _cancelTransferCommand = new ExplicitRelayCommand(() => CancelTransfer(), () => IsTransferring && !IsCancelling);
        CancelTransferCommand = _cancelTransferCommand;
        NavigateDirectoryCommand = new RelayCommand(o => NavigateDirectory(o as MainViewModel.DirectoryItem));
        NavigateUpCommand = new RelayCommand(o => NavigateUp());
        RefreshDirectoryCommand = new RelayCommand(o => LoadDeviceDirectories(CurrentDevicePath));
        ShowDeviceManagerCommand = new RelayCommand(o => ShowDeviceManager());
        SetDefaultFolderCommand = new RelayCommand(o => SetCurrentFolderAsDefault());
        ClearDefaultFolderCommand = new RelayCommand(o => ClearDefaultFolderForSelectedDevice());
        ToggleDefaultFolderCommand = new RelayCommand(o => ToggleDefaultFolderForCurrentPath());
        NotifyTransferGuardStateChanged();
    }

    /// <summary>
    /// 接続されているリムーバブルドライブとMTPデバイスを検出し、リストを更新します。
    /// </summary>
    public void RefreshDrives()
    {
        if (IsTransferring) return;

        RemovableDrives.Clear();

        var connectedDevices = _dataTransferService.GetConnectedDevices();
        foreach (var descriptor in connectedDevices)
        {
            var deviceVm = new MainViewModel.DeviceViewModel
            {
                Name = descriptor.Name,
                DeviceKey = descriptor.DeviceKey,
                Type = DeviceStorageClientBridge.ToViewModelType(descriptor.Kind),
                Drive = descriptor.NativeHandle as DriveInfo,
                MtpDevice = descriptor.NativeHandle as MediaDevice,
                RootPath = descriptor.RootPath,
                Descriptor = descriptor
            };

            if (descriptor.StorageSpace.HasInfo)
            {
                deviceVm.UpdateStorageSpace(descriptor.StorageSpace.TotalBytes, descriptor.StorageSpace.FreeBytes);
            }
            else
            {
                deviceVm.ClearStorageSpace();
            }

            RemovableDrives.Add(deviceVm);
        }

        SelectedDevice = RemovableDrives.FirstOrDefault();
    }

    private void LoadDeviceDirectories(string path)
    {
        LoadDeviceDirectoriesCore(path);
        CheckDeviceAlbums();
        _ = RefreshSelectedDeviceStorageAsync();
    }

    private void LoadDeviceDirectoriesCore(string path, bool showErrorMessage = true)
    {
        try
        {
            DeviceDirectories.Clear();
            CurrentDevicePath = path;

            if (SelectedDevice == null) return;

            var client = DeviceStorageClientBridge.ResolveClient(_dataTransferService, SelectedDevice, _customResolveMtpClient, _fileSystemService);
            if (client == null) return;

            var entries = _dataTransferService.GetDirectoryEntries(client, path);
            foreach (var entry in entries)
            {
                DeviceDirectories.Add(new MainViewModel.DirectoryItem
                {
                    Name = entry.Name,
                    FullPath = entry.FullPath,
                    IsFolder = entry.IsFolder
                });
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error loading directories: {ex.Message}");
            if (showErrorMessage)
            {
                _showMessage($"フォルダの読み込みに失敗しました: {ex.Message}", "読み込みエラー");
            }
        }
    }

    private void CheckDeviceAlbums()
    {
        _ = CheckDeviceAlbumsAsync();
    }

    /// <summary>
    /// 指定フォルダ配下の既存音声ファイルを非同期でインデックス化し、曲単位・アルバム単位の IsOnDevice 状態を更新します。
    /// </summary>
    /// <param name="externalCancellationToken">外部キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    internal async Task CheckDeviceAlbumsAsync(CancellationToken externalCancellationToken = default)
    {
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalCancellationToken);
        var previousCts = Interlocked.Exchange(ref _checkDeviceAlbumsCts, linkedCts);
        if (previousCts != null)
        {
            try { previousCts.Cancel(); } catch (ObjectDisposedException) { }
            previousCts.Dispose();
        }

        var ct = linkedCts.Token;

        var selectedDevice = SelectedDevice;
        var currentPath = CurrentDevicePath;
        var albums = _getAlbums();

        if (selectedDevice == null || string.IsNullOrEmpty(currentPath))
        {
            RunOnUiThread(() =>
            {
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                ApplyDeviceTrackIndexWithBatchSummary(albums, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            });
            return;
        }

        try
        {
            var client = DeviceStorageClientBridge.ResolveClient(_dataTransferService, selectedDevice, _customResolveMtpClient, _fileSystemService);
            HashSet<string> index;
            if (client != null && client.IsConnected)
            {
                var domainAlbums = albums.Select(a => a.Model).ToList();
                index = await _dataTransferService.BuildDeviceAudioIndexAsync(
                    client,
                    DeviceStorageClientBridge.ToKind(selectedDevice.Type),
                    selectedDevice.RootPath,
                    currentPath,
                    domainAlbums,
                    ct);
            }
            else
            {
                index = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            if (ct.IsCancellationRequested)
            {
                return;
            }

            RunOnUiThread(() =>
            {
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                ApplyDeviceTrackIndexWithBatchSummary(albums, index);
            });
        }
        catch (OperationCanceledException)
        {
            // 新しいフォルダ遷移・再スキャンによりキャンセルされた場合は無視
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error checking device albums: {ex.Message}");
        }
    }

    /// <summary>
    /// 重複判定用にファイルパスまたはファイル名から拡張子を除去・正規化したキーを生成します。
    /// </summary>
    /// <param name="fileNameOrPath">ファイル名またはファイルパス</param>
    /// <returns>正規化された重複判定キー</returns>
    internal static string NormalizeTrackDuplicateKey(string? fileNameOrPath)
        => DeviceStorageClientBridge.StatelessService.NormalizeTrackDuplicateKey(fileNameOrPath);

    /// <summary>
    /// 指定ルートパスからの相対パスと拡張子除去済みファイル名を組み合わせた重複判定キーを生成します。
    /// </summary>
    /// <param name="rootPath">走査基準フォルダパス</param>
    /// <param name="fullFilePath">デバイス上のフルファイルパス</param>
    /// <returns>正規化された相対パス基準キー</returns>
    internal static string BuildDeviceRelativeDuplicateKey(string rootPath, string fullFilePath)
        => DeviceStorageClientBridge.StatelessService.BuildDeviceRelativeDuplicateKey(rootPath, fullFilePath);

    /// <summary>
    /// トラックの転送先階層に対応する重複判定キーを生成します。
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="representativeArtist">所属アルバムの代表アーティスト名</param>
    /// <param name="representativeAlbum">所属アルバム名</param>
    /// <returns>相対パス基準の重複判定キー</returns>
    internal static string BuildExpectedTrackRelativeKey(
        Track track,
        string? representativeArtist = null,
        string? representativeAlbum = null)
        => DeviceStorageClientBridge.StatelessService.BuildExpectedTrackRelativeKey(track, representativeArtist, representativeAlbum);

    /// <summary>
    /// トラックの正規化済み転送先キーおよび旧配置互換キーを列挙します。
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="representativeArtist">所属アルバムの代表アーティスト名</param>
    /// <param name="representativeAlbum">所属アルバム名</param>
    /// <returns>照合対象となる相対パス基準キー一覧</returns>
    internal static IReadOnlyList<string> BuildExpectedTrackRelativeKeys(
        Track track,
        string? representativeArtist = null,
        string? representativeAlbum = null)
        => DeviceStorageClientBridge.StatelessService.BuildExpectedTrackRelativeKeys(track, representativeArtist, representativeAlbum);

    /// <summary>
    /// トラックの新配置および互換配置の候補フォルダ一覧を生成します。
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="representativeArtist">所属アルバムの代表アーティスト名</param>
    /// <param name="representativeAlbum">所属アルバム名</param>
    /// <returns>候補フォルダ一覧</returns>
    internal static IReadOnlyList<(string ArtistFolder, string AlbumFolder)> BuildTrackCandidateDirectories(
        Track track,
        string? representativeArtist = null,
        string? representativeAlbum = null)
        => DeviceStorageClientBridge.StatelessService.BuildTrackCandidateDirectories(track, representativeArtist, representativeAlbum);

    /// <summary>
    /// PCライブラリ内の楽曲から既知の転送先フォルダマップを構築します。
    /// </summary>
    /// <param name="albums">対象アルバム一覧</param>
    /// <returns>既知フォルダマップ</returns>
    internal static Dictionary<string, HashSet<string>> CollectKnownTrackFolderTargets(IReadOnlyList<Album> albums)
        => DeviceStorageClientBridge.StatelessService.CollectKnownTrackFolderTargets(albums);

    /// <summary>
    /// 指定パスがデバイスのルートディレクトリ直下であるかを判定します。
    /// </summary>
    /// <param name="device">対象デバイス</param>
    /// <param name="path">判定対象パス</param>
    /// <returns>ルートディレクトリ直下の場合は true</returns>
    internal static bool IsDeviceRootPath(MainViewModel.DeviceViewModel device, string path)
        => DeviceStorageClientBridge.StatelessService.IsDeviceRootPath(
            DeviceStorageClientBridge.ToKind(device.Type),
            device.RootPath,
            path);

    /// <summary>
    /// ファイルシステム上の指定フォルダ配下にある音声ファイルの重複判定インデックスを構築します。
    /// </summary>
    /// <param name="rootPath">走査対象のルートパス</param>
    /// <param name="recursive">サブフォルダを再帰走査する場合は true</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>重複判定キーセット</returns>
    internal static HashSet<string> BuildFileSystemAudioIndex(
        string rootPath,
        bool recursive,
        CancellationToken cancellationToken = default)
        => BuildFileSystemAudioIndex(rootPath, recursive, knownTargetFolders: null, fileSystemService: null, cancellationToken);

    /// <summary>
    /// ファイルシステム上の指定フォルダ配下にある音声ファイルの重複判定インデックスを構築します。
    /// </summary>
    /// <param name="rootPath">走査対象のルートパス</param>
    /// <param name="recursive">サブフォルダを再帰走査する場合は true</param>
    /// <param name="knownTargetFolders">非再帰時の既知フォルダマップ</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>重複判定キーセット</returns>
    internal static HashSet<string> BuildFileSystemAudioIndex(
        string rootPath,
        bool recursive,
        IReadOnlyDictionary<string, HashSet<string>>? knownTargetFolders,
        CancellationToken cancellationToken = default)
        => BuildFileSystemAudioIndex(rootPath, recursive, knownTargetFolders, fileSystemService: null, cancellationToken);

    /// <summary>
    /// ファイルシステム上の指定フォルダ配下にある音声ファイルの重複判定インデックスを構築します。
    /// </summary>
    /// <param name="rootPath">走査対象のルートパス</param>
    /// <param name="recursive">サブフォルダを再帰走査する場合は true</param>
    /// <param name="knownTargetFolders">非再帰時の既知フォルダマップ</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>重複判定キーセット</returns>
    internal static HashSet<string> BuildFileSystemAudioIndex(
        string rootPath,
        bool recursive,
        IReadOnlyDictionary<string, HashSet<string>>? knownTargetFolders,
        IFileSystemService? fileSystemService,
        CancellationToken cancellationToken = default)
    {
        var fs = fileSystemService ?? DefaultFileSystemService.Instance;
        var tempService = DeviceStorageClientBridge.CreateService(null, null, null, fs);
        var client = tempService.CreateDeviceStorageClient(
            new ConnectedDeviceDescriptor(string.Empty, string.Empty, ConnectedDeviceKind.FileSystem, rootPath));
        return client != null
            ? tempService.BuildDeviceAudioIndex(client, rootPath, recursive, knownTargetFolders, cancellationToken)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// MTP デバイスの指定フォルダ配下にある音声ファイルの重複判定インデックスを構築します。
    /// </summary>
    /// <param name="mtpDevice">接続済みの MTP デバイス</param>
    /// <param name="rootPath">走査対象のルートパス</param>
    /// <param name="recursive">サブフォルダを再帰走査する場合は true</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>重複判定キーセット</returns>
    internal static HashSet<string> BuildMtpAudioIndex(
        MediaDevice mtpDevice,
        string rootPath,
        bool recursive,
        CancellationToken cancellationToken = default)
    {
        if (mtpDevice == null)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        return BuildMtpAudioIndex(new MediaDeviceClientAdapter(mtpDevice), rootPath, recursive, knownTargetFolders: null, cancellationToken);
    }

    /// <summary>
    /// 抽象化された MTP デバイスクライアントを用いて重複判定インデックスを構築します。
    /// </summary>
    /// <param name="mtpClient">接続済みの MTP デバイスクライアント</param>
    /// <param name="rootPath">走査対象のルートパス</param>
    /// <param name="recursive">サブフォルダを再帰走査する場合は true</param>
    /// <param name="knownTargetFolders">非再帰時の既知フォルダマップ</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>重複判定キーセット</returns>
    internal static HashSet<string> BuildMtpAudioIndex(
        IMtpDeviceClient mtpClient,
        string rootPath,
        bool recursive,
        IReadOnlyDictionary<string, HashSet<string>>? knownTargetFolders = null,
        CancellationToken cancellationToken = default)
    {
        if (mtpClient == null)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        var client = DeviceStorageClientBridge.WrapMtpClient(mtpClient, DefaultFileSystemService.Instance);
        return DeviceStorageClientBridge.StatelessService.BuildDeviceAudioIndex(
            client,
            rootPath,
            recursive,
            knownTargetFolders,
            cancellationToken);
    }

    /// <summary>
    /// 構築したデバイスファイルインデックスを用いて、各トラック・アルバムの IsOnDevice 状態を一括反映します。
    /// </summary>
    /// <param name="albums">状態更新対象のアルバム一覧</param>
    /// <param name="deviceFileKeys">デバイス上の重複判定キーセット</param>
    internal static void ApplyDeviceTrackIndex(IReadOnlyList<AlbumItemViewModel> albums, IReadOnlySet<string> deviceFileKeys)
    {
        var domainAlbums = albums.Select(a => a.Model).ToList();
        var onDeviceTracks = DeviceStorageClientBridge.StatelessService.EvaluateTracksOnDevice(domainAlbums, deviceFileKeys);

        foreach (var albumItem in albums)
        {
            albumItem.ApplyTracksOnDeviceState(track => onDeviceTracks.Contains(track));
        }
    }

    /// <summary>
    /// 進行中の非同期重複スキャン・容量取得をキャンセルし、保持しているイベント購読およびリソースを解放します。
    /// </summary>
    public void Dispose()
    {
        _isDisposed = true;
        _suppressTransferResultNotification = true;

        var cts = Interlocked.Exchange(ref _checkDeviceAlbumsCts, null);
        if (cts != null)
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
            cts.Dispose();
        }

        var storageCts = Interlocked.Exchange(ref _storageRefreshCts, null);
        if (storageCts != null)
        {
            try { storageCts.Cancel(); } catch (ObjectDisposedException) { }
            storageCts.Dispose();
        }

        var transferCts = Interlocked.Exchange(ref _transferCts, null);
        if (transferCts != null)
        {
            try { transferCts.Cancel(); } catch (ObjectDisposedException) { }
            transferCts.Dispose();
        }

        RemovableDrives.CollectionChanged -= OnRemovableDrivesCollectionChanged;
        _albumsRef.CollectionChanged -= OnAlbumsCollectionChanged;
        ClearAllAlbumSubscriptions();

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// 現在選択されている接続機器の空き容量・総容量を非同期で最新化します。
    /// </summary>
    /// <param name="externalCancellationToken">外部キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    internal async Task RefreshSelectedDeviceStorageAsync(CancellationToken externalCancellationToken = default)
    {
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalCancellationToken);
        var previousCts = Interlocked.Exchange(ref _storageRefreshCts, linkedCts);
        if (previousCts != null)
        {
            try { previousCts.Cancel(); } catch (ObjectDisposedException) { }
            previousCts.Dispose();
        }

        var ct = linkedCts.Token;
        var device = SelectedDevice;
        var currentPath = CurrentDevicePath;

        if (device == null)
        {
            RunOnUiThread(() =>
            {
                if (!ct.IsCancellationRequested)
                {
                    UpdateSelectionSummary();
                }
            });
            return;
        }

        try
        {
            DeviceStorageSpace space;
            if (_customReadDeviceStorageSpace != null)
            {
                var (hasInfo, totalBytes, freeBytes) = await Task.Run(() =>
                {
                    ct.ThrowIfCancellationRequested();
                    return _customReadDeviceStorageSpace(device, currentPath);
                }, ct);
                space = new DeviceStorageSpace(hasInfo, totalBytes, freeBytes);
            }
            else
            {
                var client = DeviceStorageClientBridge.ResolveClient(_dataTransferService, device, _customResolveMtpClient, _fileSystemService);
                space = client != null
                    ? await _dataTransferService.GetDeviceStorageSpaceAsync(client, currentPath, ct)
                    : DeviceStorageSpace.Empty;
            }

            if (ct.IsCancellationRequested)
            {
                return;
            }

            RunOnUiThread(() =>
            {
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                if (space.HasInfo)
                {
                    device.UpdateStorageSpace(space.TotalBytes, space.FreeBytes);
                }
                else
                {
                    device.ClearStorageSpace();
                }

                UpdateSelectionSummary();
            });
        }
        catch (OperationCanceledException)
        {
            // 新しい機器選択・更新によりキャンセルされた場合は無視
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error refreshing device storage info: {ex.Message}");
            RunOnUiThread(() =>
            {
                if (!ct.IsCancellationRequested)
                {
                    device.ClearStorageSpace();
                    UpdateSelectionSummary();
                }
            });
        }
    }

    /// <summary>
    /// 現在のアルバム／楽曲選択状態および接続機器の空き容量から、選択サマリ（件数・合計サイズ・容量不足判定）を再計算します。
    /// </summary>
    public void UpdateSelectionSummary()
    {
        var albums = _getAlbums();
        var seenTracks = new HashSet<Track>();

        int selectedAlbumCount = 0;
        int selectedTrackCount = 0;
        long totalBytes = 0L;

        foreach (var album in albums)
        {
            if (album.Tracks == null || album.Tracks.Count == 0)
            {
                continue;
            }

            bool albumSelected = album.IsSelected && !album.IsOnDevice;
            bool albumHasSelected = false;

            foreach (var track in album.Tracks)
            {
                if (!track.IsOnDevice && (albumSelected || track.IsSelected))
                {
                    albumHasSelected = true;
                    if (seenTracks.Add(track.Model))
                    {
                        selectedTrackCount++;
                        totalBytes += GetCachedFileSizeBytes(track.FilePath);
                    }
                }
            }

            if (albumHasSelected)
            {
                selectedAlbumCount++;
            }
        }

        bool hasStorageInfo = SelectedDevice?.HasStorageInfo == true;
        long freeBytes = SelectedDevice?.FreeSpaceBytes ?? 0L;
        bool isInsufficient = hasStorageInfo && totalBytes > freeBytes;

        SelectedAlbumCount = selectedAlbumCount;
        SelectedTrackCount = selectedTrackCount;
        SelectedTotalBytes = totalBytes;
        IsInsufficientSpace = isInsufficient;
        SelectedSizeSummaryText = FormatSelectionSummaryText(
            selectedAlbumCount,
            selectedTrackCount,
            totalBytes,
            hasStorageInfo,
            isInsufficient);
        NotifyTransferGuardStateChanged();
    }

    private void ScheduleSelectionSummaryUpdate()
    {
        if (_isDisposed)
        {
            return;
        }

        Dispatcher? dispatcher = !Thread.CurrentThread.IsThreadPoolThread
            && Thread.CurrentThread.GetApartmentState() == ApartmentState.STA
            ? Dispatcher.FromThread(Thread.CurrentThread)
            : null;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            UpdateSelectionSummary();
            return;
        }

        if (Interlocked.Exchange(ref _isSelectionSummaryPending, 1) == 0)
        {
            dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                Interlocked.Exchange(ref _isSelectionSummaryPending, 0);
                if (!_isDisposed && !_suppressSelectionSummaryUpdates)
                {
                    UpdateSelectionSummary();
                }
            }));
        }
    }

    /// <summary>
    /// 選択中楽曲の件数・合計サイズ・空き容量判定から表示用サマリテキストを生成します。
    /// </summary>
    /// <param name="albumCount">選択対象アルバム数</param>
    /// <param name="trackCount">選択対象トラック数</param>
    /// <param name="totalBytes">選択対象合計バイト数</param>
    /// <param name="hasStorageInfo">接続機器の容量情報が取得できているか</param>
    /// <param name="isInsufficientSpace">空き容量が不足しているか</param>
    /// <returns>表示用サマリテキスト</returns>
    internal static string FormatSelectionSummaryText(
        int albumCount,
        int trackCount,
        long totalBytes,
        bool hasStorageInfo,
        bool isInsufficientSpace)
    {
        if (trackCount <= 0)
        {
            return "選択中: 0 曲";
        }

        string formattedSize = MainViewModel.DeviceViewModel.FormatByteSize(totalBytes);
        if (!hasStorageInfo)
        {
            return $"選択中: {albumCount} アルバム, {trackCount} 曲 ({formattedSize})";
        }

        string capacityStatus = isInsufficientSpace ? "容量不足" : "空き十分";
        return $"選択中: {albumCount} アルバム, {trackCount} 曲 ({formattedSize} / {capacityStatus})";
    }

    private long DefaultGetFileSizeBytes(string filePath)
    {
        return _fileSystemService.GetFileLength(filePath);
    }

    private void CancelPendingStorageRefresh()
    {
        var storageCts = Interlocked.Exchange(ref _storageRefreshCts, null);
        if (storageCts != null)
        {
            try { storageCts.Cancel(); } catch (ObjectDisposedException) { }
            storageCts.Dispose();
        }
    }

    private void ApplyDeviceTrackIndexWithBatchSummary(IReadOnlyList<AlbumItemViewModel> albums, IReadOnlySet<string> index)
    {
        _suppressSelectionSummaryUpdates = true;
        try
        {
            ApplyDeviceTrackIndex(albums, index);
        }
        finally
        {
            _suppressSelectionSummaryUpdates = false;
        }

        UpdateSelectionSummary();
    }

    private long GetCachedFileSizeBytes(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return 0L;
        }

        if (_fileSizeCache.TryGetValue(filePath, out long cached))
        {
            return cached;
        }

        long size = Math.Max(0L, _getFileSizeBytes(filePath));
        _fileSizeCache[filePath] = size;
        return size;
    }

    private void OnRemovableDrivesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasConnectedDevices));
    }

    private void OnAlbumsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems != null)
        {
            foreach (var item in e.NewItems)
            {
                if (item is AlbumItemViewModel album)
                {
                    SubscribeAlbumAndTracks(album);
                }
            }
        }
        else if (e.Action == NotifyCollectionChangedAction.Remove && e.OldItems != null)
        {
            foreach (var item in e.OldItems)
            {
                if (item is AlbumItemViewModel album)
                {
                    UnsubscribeAlbumAndTracks(album);
                }
            }
        }
        else if (e.Action == NotifyCollectionChangedAction.Replace)
        {
            if (e.OldItems != null)
            {
                foreach (var item in e.OldItems)
                {
                    if (item is AlbumItemViewModel album)
                    {
                        UnsubscribeAlbumAndTracks(album);
                    }
                }
            }

            if (e.NewItems != null)
            {
                foreach (var item in e.NewItems)
                {
                    if (item is AlbumItemViewModel album)
                    {
                        SubscribeAlbumAndTracks(album);
                    }
                }
            }
        }
        else
        {
            _fileSizeCache.Clear();
            SyncAlbumSubscriptions(_albumsRef);
        }

        if (!_suppressSelectionSummaryUpdates)
        {
            ScheduleSelectionSummaryUpdate();
        }
    }

    private void SubscribeAlbumAndTracks(AlbumItemViewModel album)
    {
        if (_subscribedAlbums.Add(album))
        {
            album.PropertyChanged += OnAlbumSelectionPropertyChanged;
        }

        if (album.Tracks != null)
        {
            foreach (var track in album.Tracks)
            {
                if (_subscribedTracks.Add(track))
                {
                    track.PropertyChanged += OnTrackSelectionPropertyChanged;
                }
            }
        }
    }

    private void UnsubscribeAlbumAndTracks(AlbumItemViewModel album)
    {
        if (_subscribedAlbums.Remove(album))
        {
            album.PropertyChanged -= OnAlbumSelectionPropertyChanged;
        }

        if (album.Tracks != null)
        {
            foreach (var track in album.Tracks)
            {
                if (_subscribedTracks.Remove(track))
                {
                    track.PropertyChanged -= OnTrackSelectionPropertyChanged;
                }
            }
        }
    }

    private void SyncAlbumSubscriptions(IEnumerable<AlbumItemViewModel> currentAlbums)
    {
        var activeAlbums = new HashSet<AlbumItemViewModel>(currentAlbums, ReferenceEqualityComparer.Instance);
        foreach (var staleAlbum in _subscribedAlbums.Where(a => !activeAlbums.Contains(a)).ToList())
        {
            staleAlbum.PropertyChanged -= OnAlbumSelectionPropertyChanged;
            _subscribedAlbums.Remove(staleAlbum);
        }

        var activeTracks = new HashSet<TrackItemViewModel>(ReferenceEqualityComparer.Instance);
        foreach (var album in activeAlbums)
        {
            if (_subscribedAlbums.Add(album))
            {
                album.PropertyChanged += OnAlbumSelectionPropertyChanged;
            }

            if (album.Tracks != null)
            {
                foreach (var track in album.Tracks)
                {
                    activeTracks.Add(track);
                    if (_subscribedTracks.Add(track))
                    {
                        track.PropertyChanged += OnTrackSelectionPropertyChanged;
                    }
                }
            }
        }

        foreach (var staleTrack in _subscribedTracks.Where(t => !activeTracks.Contains(t)).ToList())
        {
            staleTrack.PropertyChanged -= OnTrackSelectionPropertyChanged;
            _subscribedTracks.Remove(staleTrack);
        }
    }

    private void ClearAllAlbumSubscriptions()
    {
        foreach (var album in _subscribedAlbums)
        {
            album.PropertyChanged -= OnAlbumSelectionPropertyChanged;
        }

        _subscribedAlbums.Clear();

        foreach (var track in _subscribedTracks)
        {
            track.PropertyChanged -= OnTrackSelectionPropertyChanged;
        }

        _subscribedTracks.Clear();
    }

    private void OnAlbumSelectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AlbumItemViewModel.Tracks))
        {
            SyncAlbumSubscriptions(_albumsRef);
            if (!_suppressSelectionSummaryUpdates)
            {
                ScheduleSelectionSummaryUpdate();
            }
        }
        else if (e.PropertyName == nameof(AlbumItemViewModel.IsSelected) || e.PropertyName == nameof(AlbumItemViewModel.IsOnDevice))
        {
            if (!_suppressSelectionSummaryUpdates)
            {
                ScheduleSelectionSummaryUpdate();
            }
        }
    }

    private void OnTrackSelectionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TrackItemViewModel.IsSelected) || e.PropertyName == nameof(TrackItemViewModel.IsOnDevice))
        {
            if (!_suppressSelectionSummaryUpdates)
            {
                ScheduleSelectionSummaryUpdate();
            }
        }
    }

    /// <summary>
    /// 接続機器を一意に識別するキー文字列を解決します。
    /// </summary>
    /// <param name="device">対象デバイス</param>
    /// <returns>永続化用の機器識別子（解決不可時は空文字）</returns>
    internal static string ResolveDeviceKey(MainViewModel.DeviceViewModel? device)
    {
        if (device == null)
        {
            return string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(device.DeviceKey))
        {
            return device.DeviceKey.Trim();
        }

        if (device.Type == MainViewModel.DeviceType.MTP)
        {
            string? deviceId = null;
            try { deviceId = device.MtpDevice?.DeviceId; } catch { }
            if (!string.IsNullOrWhiteSpace(deviceId))
            {
                return $"MTP:{deviceId.Trim()}";
            }

            string? friendlyName = null;
            try { friendlyName = device.MtpDevice?.FriendlyName; } catch { }
            string fallbackName = !string.IsNullOrWhiteSpace(friendlyName) ? friendlyName.Trim() : device.Name.Trim();
            return string.IsNullOrWhiteSpace(fallbackName) ? string.Empty : $"MTP:{fallbackName}";
        }

        string label = string.Empty;
        string root = device.RootPath?.Trim() ?? string.Empty;
        if (device.Drive != null)
        {
            try
            {
                root = device.Drive.RootDirectory.FullName;
                if (device.Drive.IsReady && !string.IsNullOrWhiteSpace(device.Drive.VolumeLabel))
                {
                    label = device.Drive.VolumeLabel.Trim();
                }
            }
            catch
            {
                // ドライブ未準備時はフォールバックキーを使用
            }
        }

        if (string.IsNullOrWhiteSpace(root))
        {
            root = device.Name.Trim();
        }

        if (string.IsNullOrWhiteSpace(root))
        {
            return string.Empty;
        }

        return string.IsNullOrEmpty(label) ? $"FS:{root}" : $"FS:{label}|{root}";
    }

    /// <summary>
    /// 現在表示中のフォルダを選択中機器の既定転送先フォルダとして保存します。
    /// </summary>
    public void SetCurrentFolderAsDefault()
    {
        if (SelectedDevice == null || string.IsNullOrWhiteSpace(CurrentDevicePath))
        {
            return;
        }

        string deviceKey = ResolveDeviceKey(SelectedDevice);
        if (string.IsNullOrEmpty(deviceKey))
        {
            return;
        }

        _dataTransferService.SetDefaultTransferFolder(deviceKey, CurrentDevicePath);
        DefaultFolderStatusMessage = string.Empty;
        UpdateDefaultFolderState();
    }

    /// <summary>
    /// 選択中機器の既定転送先フォルダ設定を解除します。
    /// </summary>
    public void ClearDefaultFolderForSelectedDevice()
    {
        if (SelectedDevice == null)
        {
            return;
        }

        string deviceKey = ResolveDeviceKey(SelectedDevice);
        if (string.IsNullOrEmpty(deviceKey))
        {
            return;
        }

        _dataTransferService.ClearDefaultTransferFolder(deviceKey);
        DefaultFolderStatusMessage = string.Empty;
        UpdateDefaultFolderState();
    }

    /// <summary>
    /// 現在表示中のフォルダが既定フォルダであれば解除し、そうでなければ既定フォルダとして登録します。
    /// </summary>
    public void ToggleDefaultFolderForCurrentPath()
    {
        if (IsCurrentFolderDefault)
        {
            ClearDefaultFolderForSelectedDevice();
        }
        else
        {
            SetCurrentFolderAsDefault();
        }
    }

    /// <summary>
    /// 選択中機器の登録済み既定フォルダ有無・存在確認に基づき、初期遷移先フォルダパスを決定します。
    /// </summary>
    /// <param name="device">対象デバイス</param>
    /// <param name="fallbackRootPath">フォールバック先のルートパス</param>
    /// <param name="directoryExists">対象パスが存在するかを返す判定関数</param>
    /// <param name="fellBackToRoot">登録済みフォルダが存在せずルートへフォールバックした場合は true</param>
    /// <returns>初期遷移先ディレクトリパス</returns>
    internal string ResolveInitialDirectoryPath(
        MainViewModel.DeviceViewModel device,
        string fallbackRootPath,
        Func<string, bool> directoryExists,
        out bool fellBackToRoot)
    {
        string deviceKey = ResolveDeviceKey(device);
        return _dataTransferService.ResolveInitialDirectoryPath(
            deviceKey,
            fallbackRootPath,
            directoryExists,
            out fellBackToRoot);
    }

    private void UpdateDefaultFolderState()
    {
        string deviceKey = ResolveDeviceKey(SelectedDevice);
        string savedPath = string.IsNullOrEmpty(deviceKey)
            ? string.Empty
            : _dataTransferService.GetDefaultTransferFolder(deviceKey);
        CurrentDeviceDefaultFolderPath = savedPath;
        IsCurrentFolderDefault = !string.IsNullOrEmpty(savedPath)
            && !string.IsNullOrEmpty(CurrentDevicePath)
            && _dataTransferService.AreDevicePathsEqual(savedPath, CurrentDevicePath);
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
        {
            if (dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                dispatcher.Invoke(action);
            }
        }
        else
        {
            action();
        }
    }

    private void NavigateDirectory(MainViewModel.DirectoryItem? dir)
    {
        if (dir == null || !dir.IsFolder) return;
        DefaultFolderStatusMessage = string.Empty;
        LoadDeviceDirectories(dir.FullPath);
    }

    private void NavigateUp()
    {
        try
        {
            if (string.IsNullOrEmpty(CurrentDevicePath) || SelectedDevice == null) return;

            string? parentPath = _dataTransferService.GetParentDirectoryPath(
                DeviceStorageClientBridge.ToKind(SelectedDevice.Type),
                CurrentDevicePath);
            if (!string.IsNullOrEmpty(parentPath))
            {
                DefaultFolderStatusMessage = string.Empty;
                LoadDeviceDirectories(parentPath);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error navigating up: {ex.Message}");
        }
    }

    /// <summary>
    /// 転送先フォルダ名に使用できるよう無効文字をアンダースコアへ置換し、末尾のピリオド・空白を除去して正規化します。
    /// </summary>
    /// <param name="name">元のアーティスト名またはアルバム名</param>
    /// <returns>安全なフォルダ名</returns>
    internal static string SanitizeFileName(string? name)
        => DeviceStorageClientBridge.StatelessService.SanitizeFolderName(name);

    /// <summary>
    /// 指定されたサニタイズモードに従ってフォルダ名を正規化します。
    /// </summary>
    /// <param name="name">元のアーティスト名またはアルバム名</param>
    /// <param name="replaceInvalidWithUnderscore">無効文字をアンダースコアへ置換する場合は true</param>
    /// <param name="trimTrailingDots">末尾ピリオド・空白を除去する場合は true</param>
    /// <returns>正規化後のフォルダ名</returns>
    internal static string SanitizeFileNameCore(string? name, bool replaceInvalidWithUnderscore, bool trimTrailingDots)
        => DeviceStorageClientBridge.StatelessService.SanitizeFolderName(name, replaceInvalidWithUnderscore, trimTrailingDots);

    /// <summary>
    /// 実行中の楽曲転送処理を安全にキャンセル要求します
    /// </summary>
    /// <param name="suppressResultDialog">アプリ終了時などキャンセル後の結果サマリ通知および再走査を抑止する場合は true</param>
    public void CancelTransfer(bool suppressResultDialog = false)
    {
        if (suppressResultDialog)
        {
            _suppressTransferResultNotification = true;
        }

        var cts = Volatile.Read(ref _transferCts);
        if (cts == null || !IsTransferring)
        {
            return;
        }

        if (!IsCancelling)
        {
            IsCancelling = true;
            TransferPhaseText = "キャンセル中...";
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void ApplyTransferProgress(TransferProgressInfo info)
    {
        RunOnUiThread(() =>
        {
            if (!IsTransferring)
            {
                return;
            }

            TransferCurrentCount = info.CurrentCount;
            TransferTotalCount = info.TotalCount;
            TransferProgress = info.Percent;
            CurrentTransferFileName = info.CurrentFileName;
            if (!IsCancelling)
            {
                TransferPhaseText = info.PhaseText;
            }
        });
    }

    /// <summary>
    /// 指定された転送先パスがデバイスのルートパス配下（または一致）であるかを判定します。
    /// </summary>
    /// <param name="destinationFolder">検証対象の転送先フォルダパス</param>
    /// <param name="rootPath">デバイスのルートパス</param>
    /// <returns>ルートパス配下または一致する場合は true</returns>
    internal static bool IsDestinationWithinRootPath(string destinationFolder, string? rootPath)
        => DeviceStorageClientBridge.StatelessService.IsDestinationWithinRootPath(destinationFolder, rootPath);

    private static bool HasAnyTransferTargetTrack(IReadOnlyList<AlbumItemViewModel> albums)
    {
        for (int i = 0; i < albums.Count; i++)
        {
            var album = albums[i];
            if (album.Tracks == null || album.Tracks.Count == 0)
            {
                continue;
            }

            bool albumSelected = album.IsSelected && !album.IsOnDevice;
            for (int j = 0; j < album.Tracks.Count; j++)
            {
                var track = album.Tracks[j];
                if (!track.IsOnDevice && (albumSelected || track.IsSelected))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private (bool CanTransfer, string Hint) GetTransferGuardState()
    {
        if (IsTransferring)
        {
            return (false, string.Empty);
        }

        if (SelectedDevice == null)
        {
            return (false, "転送先の接続機器を選択してください");
        }

        string destinationFolder = !string.IsNullOrEmpty(CurrentDevicePath) ? CurrentDevicePath : SelectedDevice.RootPath;
        if (SelectedDevice.Type == MainViewModel.DeviceType.FileSystem
            && !IsDestinationWithinRootPath(destinationFolder, SelectedDevice.RootPath))
        {
            return (false, "現在のフォルダは選択中のドライブ外のため転送できません");
        }

        if (SelectedDevice.Type == MainViewModel.DeviceType.MTP)
        {
            var mtpClient = DeviceStorageClientBridge.ResolveClient(_dataTransferService, SelectedDevice, _customResolveMtpClient, _fileSystemService);
            if (mtpClient == null || !mtpClient.IsConnected)
            {
                return (false, "選択中の MTP デバイスが接続されていません");
            }
        }

        if (SelectedTrackCount <= 0 && !HasAnyTransferTargetTrack(_getAlbums()))
        {
            return (false, "転送するアルバムまたは楽曲を選択してください");
        }

        return (true, string.Empty);
    }

    /// <summary>
    /// 転送ボタンの活性状態およびインラインヒント表示を再評価して UI へ通知します。
    /// </summary>
    public void RefreshTransferGuardState()
    {
        NotifyTransferGuardStateChanged();
    }

    private void NotifyTransferGuardStateChanged()
    {
        RunOnUiThread(() =>
        {
            var (canTransfer, hint) = GetTransferGuardState();
            bool canTransferChanged = _canTransferSelected != canTransfer;
            bool hintChanged = !string.Equals(_transferDisabledHint, hint, StringComparison.Ordinal);

            if (!canTransferChanged && !hintChanged)
            {
                return;
            }

            _canTransferSelected = canTransfer;
            _transferDisabledHint = hint;

            if (canTransferChanged)
            {
                OnPropertyChanged(nameof(CanTransferSelected));
                _transferSelectedCommand?.RaiseCanExecuteChanged();
            }

            if (hintChanged)
            {
                OnPropertyChanged(nameof(TransferDisabledHint));
                OnPropertyChanged(nameof(TransferDisabledToolTip));
                OnPropertyChanged(nameof(HasTransferDisabledHint));
            }
        });
    }

    private void InvalidateCommandRequery()
    {
        RunOnUiThread(() =>
        {
            _cancelTransferCommand?.RaiseCanExecuteChanged();
            NotifyTransferGuardStateChanged();
        });
    }

    private async void TransferSelected()
    {
        await TransferSelectedAsync();
    }

    /// <summary>
    /// 選択されたアルバムまたはトラックを現在選択されているデバイスへ転送し、再走査による状態反映完了後に結果サマリ通知を行います。
    /// </summary>
    /// <returns>非同期タスク</returns>
    internal async Task TransferSelectedAsync()
    {
        if (IsTransferring)
        {
            return;
        }

        if (SelectedDevice == null)
        {
            NotifyTransferGuardStateChanged();
            return;
        }

        string destinationFolder = !string.IsNullOrEmpty(CurrentDevicePath) ? CurrentDevicePath : SelectedDevice.RootPath;

        if (SelectedDevice.Type == MainViewModel.DeviceType.FileSystem
            && !IsDestinationWithinRootPath(destinationFolder, SelectedDevice.RootPath))
        {
            NotifyTransferGuardStateChanged();
            return;
        }

        IDeviceStorageClient? targetClient = DeviceStorageClientBridge.ResolveClient(
            _dataTransferService,
            SelectedDevice,
            _customResolveMtpClient,
            _fileSystemService);
        if (SelectedDevice.Type == MainViewModel.DeviceType.MTP
            && (targetClient == null || !targetClient.IsConnected))
        {
            NotifyTransferGuardStateChanged();
            return;
        }

        if (targetClient == null)
        {
            NotifyTransferGuardStateChanged();
            return;
        }

        var albums = _getAlbums();
        var tracksToTransfer = CollectTransferTargetTracks(albums);

        if (tracksToTransfer.Count == 0)
        {
            NotifyTransferGuardStateChanged();
            return;
        }

        var transcodeOptions = GetCurrentTranscodeOptions();
        var confirmationRequest = BuildTransferConfirmationRequest(tracksToTransfer, transcodeOptions);
        if (confirmationRequest.NeedsConfirmation && !_confirmTransfer(confirmationRequest))
        {
            return;
        }

        var transferCts = new CancellationTokenSource();
        var previousTransferCts = Interlocked.Exchange(ref _transferCts, transferCts);
        if (previousTransferCts != null)
        {
            try { previousTransferCts.Cancel(); } catch (ObjectDisposedException) { }
            previousTransferCts.Dispose();
        }

        _suppressTransferResultNotification = false;
        IsTransferring = true;
        IsCancelling = false;
        TransferProgress = 0;
        TransferCurrentCount = 0;
        TransferTotalCount = tracksToTransfer.Count;
        CurrentTransferFileName = string.Empty;
        TransferPhaseText = "転送を準備中...";

        TransferResultSummary? resultSummary = null;

        try
        {
            var detailProgress = new InlineProgress<TransferProgressInfo>(ApplyTransferProgress);
            var lrcTransferOptions = GetCurrentLrcTransferOptions();

            if (SelectedDevice.Type == MainViewModel.DeviceType.MTP && !targetClient.IsConnected)
            {
                throw new InvalidOperationException("MTP device is not connected.");
            }

            var albumsSnapshot = albums.Select(a => a.Model).ToList();
            resultSummary = await _dataTransferService.TransferTracksToDeviceAsync(
                targetClient,
                tracksToTransfer,
                albumsSnapshot,
                destinationFolder,
                transcodeOptions,
                lrcTransferOptions,
                progress: null,
                detailProgress: detailProgress,
                cancellationToken: transferCts.Token);

            if (_isDisposed || _suppressTransferResultNotification)
            {
                return;
            }

            try
            {
                LoadDeviceDirectoriesCore(destinationFolder, showErrorMessage: false);
                _ = RefreshSelectedDeviceStorageAsync();
                await CheckDeviceAlbumsAsync();
            }
            catch (Exception refreshEx)
            {
                Logger.Warn(refreshEx, "転送後のデバイス再走査に失敗しました。");
            }

            if (_isDisposed || _suppressTransferResultNotification)
            {
                return;
            }

            if (resultSummary != null)
            {
                _showTransferResult(resultSummary);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "転送処理で予期しないエラーが発生しました。");
            if (_isDisposed || _suppressTransferResultNotification)
            {
                return;
            }

            try
            {
                LoadDeviceDirectoriesCore(destinationFolder, showErrorMessage: false);
                _ = RefreshSelectedDeviceStorageAsync();
                await CheckDeviceAlbumsAsync();
            }
            catch
            {
                // 転送失敗後の再走査エラーは元の失敗通知を優先して握りつぶす
            }

            if (!_isDisposed && !_suppressTransferResultNotification)
            {
                _showMessage($"転送に失敗しました: {ex.Message}", "転送エラー");
            }
        }
        finally
        {
            if (ReferenceEquals(Interlocked.CompareExchange(ref _transferCts, null, transferCts), transferCts))
            {
                transferCts.Dispose();
            }

            IsTransferring = false;
            IsCancelling = false;
            TransferProgress = 0;
            TransferCurrentCount = 0;
            TransferTotalCount = 0;
            CurrentTransferFileName = string.Empty;
            TransferPhaseText = string.Empty;
        }
    }

    /// <summary>
    /// MTP デバイスへトラック群を転送します。
    /// </summary>
    /// <param name="mtpClient">接続済みの MTP デバイスクライアント</param>
    /// <param name="tracksToTransfer">転送対象トラック一覧</param>
    /// <param name="destinationFolder">転送先フォルダパス</param>
    /// <param name="transcodeOptions">音声フォーマット変換オプション</param>
    /// <param name="progress">進捗通知（0〜100）</param>
    /// <param name="lrcTransferOptions">種別別 `.lrc` 歌詞ファイル同梱オプション</param>
    /// <param name="detailProgress">詳細進捗通知</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>転送結果サマリ</returns>
    internal Task<TransferResultSummary> TransferTracksToMtpAsync(
        IMtpDeviceClient mtpClient,
        IReadOnlyList<Track> tracksToTransfer,
        string destinationFolder,
        AudioTranscodeOptions transcodeOptions,
        IProgress<double>? progress = null,
        LrcTransferOptions? lrcTransferOptions = null,
        IProgress<TransferProgressInfo>? detailProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mtpClient);
        var client = DeviceStorageClientBridge.WrapMtpClient(mtpClient, _fileSystemService);
        var albumsSnapshot = _getAlbums().Select(a => a.Model).ToList();
        return _dataTransferService.TransferTracksToDeviceAsync(
            client,
            tracksToTransfer,
            albumsSnapshot,
            destinationFolder,
            transcodeOptions,
            lrcTransferOptions,
            progress,
            detailProgress,
            cancellationToken);
    }

    /// <summary>
    /// ファイルシステムデバイスへトラック群を転送します。
    /// </summary>
    /// <param name="tracksToTransfer">転送対象トラック一覧</param>
    /// <param name="destinationFolder">転送先ルートフォルダ</param>
    /// <param name="transcodeOptions">音声フォーマット変換オプション</param>
    /// <param name="progress">進捗通知（0〜100）</param>
    /// <param name="lrcTransferOptions">種別別 `.lrc` 歌詞ファイル同梱オプション</param>
    /// <param name="detailProgress">詳細進捗通知</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>転送結果サマリ</returns>
    internal Task<TransferResultSummary> TransferTracksToFileSystemAsync(
        IReadOnlyList<Track> tracksToTransfer,
        string destinationFolder,
        AudioTranscodeOptions transcodeOptions,
        IProgress<double>? progress = null,
        LrcTransferOptions? lrcTransferOptions = null,
        IProgress<TransferProgressInfo>? detailProgress = null,
        CancellationToken cancellationToken = default)
    {
        var descriptor = SelectedDevice != null
            ? DeviceStorageClientBridge.ToDescriptor(SelectedDevice)
            : new ConnectedDeviceDescriptor(string.Empty, string.Empty, ConnectedDeviceKind.FileSystem, destinationFolder);
        var client = _dataTransferService.CreateDeviceStorageClient(descriptor)
            ?? throw new InvalidOperationException("ファイルシステムデバイス用クライアントを解決できませんでした。");
        var albumsSnapshot = _getAlbums().Select(a => a.Model).ToList();
        return _dataTransferService.TransferTracksToDeviceAsync(
            client,
            tracksToTransfer,
            albumsSnapshot,
            destinationFolder,
            transcodeOptions,
            lrcTransferOptions,
            progress,
            detailProgress,
            cancellationToken);
    }

    /// <summary>
    /// 現在の設定から音声フォーマット変換オプションを取得します。
    /// </summary>
    /// <returns>音声フォーマット変換オプション</returns>
    internal AudioTranscodeOptions GetCurrentTranscodeOptions()
        => _dataTransferService.GetCurrentTranscodeOptions();

    /// <summary>
    /// 現在の設定から `.lrc` 歌詞ファイル同梱転送オプションを取得します。
    /// </summary>
    /// <returns>種別別 `.lrc` 同梱転送オプション</returns>
    internal LrcTransferOptions GetCurrentLrcTransferOptions()
        => _dataTransferService.GetCurrentLrcTransferOptions();

    private sealed class InlineProgress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;

        public InlineProgress(Action<T> handler)
        {
            _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        }

        public void Report(T value) => _handler(value);
    }

    private sealed class ExplicitRelayCommand : ICommand
    {
        private readonly Action _execute;
        private readonly Func<bool> _canExecute;

        public ExplicitRelayCommand(Action execute, Func<bool> canExecute)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute ?? throw new ArgumentNullException(nameof(canExecute));
        }

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => _canExecute();

        public void Execute(object? parameter) => _execute();

        public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 選択中のアルバム・トラックから未転送の転送対象トラック一覧を重複なく収集します。
    /// </summary>
    /// <param name="albums">対象アルバム一覧</param>
    /// <returns>未転送の転送対象トラック一覧</returns>
    internal static List<Track> CollectTransferTargetTracks(IReadOnlyList<AlbumItemViewModel> albums)
    {
        var tracksToTransfer = new List<Track>();

        foreach (var album in albums.Where(a => a.IsSelected && !a.IsOnDevice))
        {
            foreach (var track in album.Tracks.Where(t => !t.IsOnDevice))
            {
                if (!tracksToTransfer.Contains(track.Model))
                {
                    tracksToTransfer.Add(track.Model);
                }
            }
        }

        foreach (var album in albums)
        {
            foreach (var track in album.Tracks.Where(t => t.IsSelected && !t.IsOnDevice))
            {
                if (!tracksToTransfer.Contains(track.Model))
                {
                    tracksToTransfer.Add(track.Model);
                }
            }
        }

        return tracksToTransfer;
    }

    private void ShowDeviceManager()
    {
        if (SelectedDevice == null) return;

        string basePath = !string.IsNullOrEmpty(CurrentDevicePath) ? CurrentDevicePath : SelectedDevice.RootPath;
        var albums = _getAlbums().Select(a => a.Model).ToList();
        using var dialogViewModel = new DeviceManagerViewModel(
            SelectedDevice,
            basePath,
            albums,
            settingsService: _settingsService,
            onLibraryRefreshRequested: _onLibraryImportCompleted,
            resolveMtpClient: _customResolveMtpClient,
            dialogService: _dialogService,
            toastService: _toastService,
            fileSystemService: _fileSystemService,
            dataTransferService: _dataTransferService);
        var dialog = new DeviceManagerDialog(dialogViewModel, _dialogService);
        var mainWindow = System.Windows.Application.Current?.MainWindow;
        if (mainWindow != null && mainWindow.IsVisible)
        {
            dialog.Owner = mainWindow;
        }

        dialog.ShowDialog();

        Task? pendingImportTask = dialogViewModel.ActiveImportTask;
        if (pendingImportTask != null && !pendingImportTask.IsCompleted)
        {
            _ = RefreshAfterDeviceManagerClosedAsync(pendingImportTask);
        }
        else
        {
            RefreshAfterDeviceManagerClosedCore();
        }
    }

    private async Task RefreshAfterDeviceManagerClosedAsync(Task pendingImportTask)
    {
        try
        {
            await pendingImportTask.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "デバイス管理ダイアログ閉鎖後の逆転送完了待機中に例外が発生しました。");
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
        {
            await dispatcher.InvokeAsync(RefreshAfterDeviceManagerClosedCore);
        }
        else if (dispatcher == null)
        {
            RefreshAfterDeviceManagerClosedCore();
        }
    }

    private void RefreshAfterDeviceManagerClosedCore()
    {
        if (!string.IsNullOrEmpty(CurrentDevicePath))
        {
            LoadDeviceDirectories(CurrentDevicePath);
        }
        else
        {
            CheckDeviceAlbums();
        }

        _ = RefreshSelectedDeviceStorageAsync();
    }

    /// <summary>
    /// 選択中デバイスから既定の MTP クライアントアダプターを解決します。
    /// </summary>
    /// <param name="device">対象デバイス情報</param>
    /// <returns>MTP クライアント（非 MTP デバイス時は null）</returns>
    internal static IMtpDeviceClient? DefaultResolveMtpClient(MainViewModel.DeviceViewModel device)
        => device.MtpDevice != null ? new MediaDeviceClientAdapter(device.MtpDevice) : null;

    /// <summary>
    /// 転送対象トラック群・変換設定・接続機器の空き容量情報から、転送前確認ダイアログ用の事前チェック結果を構築します。
    /// </summary>
    /// <param name="tracksToTransfer">転送対象の未転送トラック一覧</param>
    /// <param name="transcodeOptions">適用される音声フォーマット変換オプション</param>
    /// <returns>事前チェック結果</returns>
    internal TransferConfirmationRequest BuildTransferConfirmationRequest(
        IReadOnlyList<Track> tracksToTransfer,
        AudioTranscodeOptions transcodeOptions)
    {
        var storageSpace = SelectedDevice?.HasStorageInfo == true
            ? new DeviceStorageSpace(true, SelectedDevice.TotalSpaceBytes, SelectedDevice.FreeSpaceBytes)
            : DeviceStorageSpace.Empty;

        var precheck = _dataTransferService.BuildTransferPrecheckSummary(
            tracksToTransfer,
            transcodeOptions,
            storageSpace,
            GetCachedFileSizeBytes);

        return new TransferConfirmationRequest(
            totalTrackCount: precheck.TotalTrackCount,
            requiredBytes: precheck.RequiredBytes,
            hasStorageInfo: precheck.HasStorageInfo,
            freeSpaceBytes: precheck.FreeSpaceBytes,
            mp4ToM4aCount: precheck.Mp4ToM4aCount,
            flacToMp3Count: precheck.FlacToMp3Count,
            copyOnlyCount: precheck.CopyOnlyCount);
    }

    private static bool DefaultConfirmTransfer(TransferConfirmationRequest request)
    {
        bool confirmed = false;
        RunOnUiThread(() =>
        {
            var dialog = new TransferConfirmationDialog(request);
            var mainWindow = System.Windows.Application.Current?.MainWindow;
            if (mainWindow != null && mainWindow.IsVisible)
            {
                dialog.Owner = mainWindow;
            }

            dialog.ShowDialog();
            confirmed = dialog.IsConfirmed;
        });

        return confirmed;
    }

    /// <summary>
    /// 転送結果サマリに対してモーダル結果ダイアログを表示すべきかどうかを判定します。
    /// </summary>
    /// <param name="summary">転送結果サマリ</param>
    /// <returns>結果ダイアログを表示すべき場合は <see langword="true"/></returns>
    internal static bool ShouldShowTransferResultDialog(TransferResultSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return summary.WasCancelled
            || summary.WasAbortedByFatalError
            || summary.HasFailedItems
            || summary.SkippedCount > 0
            || summary.SuccessCount == 0;
    }

    private void DefaultShowTransferResult(TransferResultSummary summary)
    {
        if (!ShouldShowTransferResultDialog(summary) && _toastService != null)
        {
            _toastService.ShowSuccess($"{summary.SuccessCount} 曲の{summary.OperationLabel}が完了しました");
            return;
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return;
        }

        void ShowDialogCore()
        {
            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            {
                return;
            }

            var dialog = new TransferResultDialog(summary);
            var mainWindow = System.Windows.Application.Current?.MainWindow;
            if (mainWindow != null && mainWindow.IsVisible)
            {
                dialog.Owner = mainWindow;
            }

            dialog.ShowDialog();
        }

        if (dispatcher.CheckAccess())
        {
            ShowDialogCore();
        }
        else
        {
            dispatcher.Invoke(ShowDialogCore);
        }
    }

    private static DataTransferApplicationService? TryResolveSharedDataTransferService(
        ISettingsService? settingsService,
        IAudioTranscodeService? audioTranscodeService,
        ILrcParser? lrcParser,
        IFileSystemService? fileSystemService)
    {
        var sp = App.ServiceProvider;
        if (sp == null)
        {
            return null;
        }

        var shared = sp.GetService<DataTransferApplicationService>();
        if (shared == null)
        {
            return null;
        }

        if (settingsService != null && !ReferenceEquals(settingsService, sp.GetService<ISettingsService>()))
        {
            return null;
        }

        if (audioTranscodeService != null && !ReferenceEquals(audioTranscodeService, sp.GetService<IAudioTranscodeService>()))
        {
            return null;
        }

        if (lrcParser != null && !ReferenceEquals(lrcParser, sp.GetService<ILrcParser>()))
        {
            return null;
        }

        if (fileSystemService != null && !ReferenceEquals(fileSystemService, sp.GetService<IFileSystemService>()))
        {
            return null;
        }

        return shared;
    }

    private void DefaultShowMessage(string message, string caption)
    {
        if (string.IsNullOrWhiteSpace(caption))
        {
            _dialogService.ShowError(message, "エラー");
            return;
        }

        DialogIcon icon = caption.Contains("エラー", StringComparison.Ordinal)
            || caption.Contains("Error", StringComparison.OrdinalIgnoreCase)
            ? DialogIcon.Error
            : DialogIcon.Warning;
        _dialogService.ShowMessage(message, caption, DialogButtons.Ok, icon);
    }

    /// <summary>
    /// MTP デバイス操作を抽象化する内部クライアントインターフェース
    /// </summary>
    internal interface IMtpDeviceClient
    {
        /// <summary>
        /// デバイスへ接続済みかどうかを取得します。
        /// </summary>
        bool IsConnected { get; }

        /// <summary>
        /// デバイスへ接続します。
        /// </summary>
        void Connect();

        /// <summary>
        /// デバイスから切断します。
        /// </summary>
        void Disconnect();

        /// <summary>
        /// 指定ディレクトリが存在するかどうかを判定します。
        /// </summary>
        /// <param name="path">判定対象パス</param>
        /// <returns>存在する場合は true</returns>
        bool DirectoryExists(string path);

        /// <summary>
        /// 指定ディレクトリを作成します。
        /// </summary>
        /// <param name="path">作成対象パス</param>
        void CreateDirectory(string path);

        /// <summary>
        /// 指定ディレクトリ直下のサブディレクトリ一覧を取得します。
        /// </summary>
        /// <param name="path">走査対象パス</param>
        /// <returns>サブディレクトリパス一覧</returns>
        IEnumerable<string> GetDirectories(string path);

        /// <summary>
        /// 指定ディレクトリ直下のファイル一覧を取得します。
        /// </summary>
        /// <param name="path">走査対象パス</param>
        /// <returns>ファイルパス一覧</returns>
        IEnumerable<string> GetFiles(string path);

        /// <summary>
        /// 指定ファイルが存在するかどうかを判定します。
        /// </summary>
        /// <param name="path">判定対象ファイルパス</param>
        /// <returns>存在する場合は true</returns>
        bool FileExists(string path);

        /// <summary>
        /// デバイス上の指定ファイルを削除します。
        /// </summary>
        /// <param name="path">削除対象デバイスファイルパス</param>
        void DeleteFile(string path);

        /// <summary>
        /// デバイス上の指定ディレクトリを削除します。
        /// </summary>
        /// <param name="path">削除対象ディレクトリパス</param>
        /// <param name="recursive">配下を再帰削除する場合は <see langword="true"/></param>
        void DeleteDirectory(string path, bool recursive)
            => throw new NotSupportedException("この MTP クライアント実装はディレクトリ削除をサポートしていません。");

        /// <summary>
        /// ローカルファイルをデバイスへアップロードします。
        /// </summary>
        /// <param name="sourceFilePath">転送元ローカルファイルパス</param>
        /// <param name="destinationFilePath">転送先デバイスファイルパス</param>
        void UploadFile(string sourceFilePath, string destinationFilePath);

        /// <summary>
        /// デバイス上の指定ファイルを出力ストリームへダウンロードします。
        /// </summary>
        /// <param name="sourceFilePath">デバイス上の転送元ファイルパス</param>
        /// <param name="outputStream">書き込み先のローカルストリーム</param>
        void DownloadFile(string sourceFilePath, Stream outputStream);
    }

    private sealed class MediaDeviceClientAdapter : IMtpDeviceClient
    {
        private readonly MediaDevice _device;

        public MediaDeviceClientAdapter(MediaDevice device)
        {
            _device = device ?? throw new ArgumentNullException(nameof(device));
        }

        public bool IsConnected => _device.IsConnected;

        public void Connect() => _device.Connect();

        public void Disconnect() => _device.Disconnect();

        public bool DirectoryExists(string path) => _device.DirectoryExists(path);

        public void CreateDirectory(string path) => _device.CreateDirectory(path);

        public IEnumerable<string> GetDirectories(string path) => _device.GetDirectories(path);

        public IEnumerable<string> GetFiles(string path) => _device.GetFiles(path);

        public bool FileExists(string path) => _device.FileExists(path);

        public void DeleteFile(string path) => _device.DeleteFile(path);

        public void DeleteDirectory(string path, bool recursive) => _device.DeleteDirectory(path, recursive);

        public void UploadFile(string sourceFilePath, string destinationFilePath) => _device.UploadFile(sourceFilePath, destinationFilePath);

        public void DownloadFile(string sourceFilePath, Stream outputStream) => _device.DownloadFile(sourceFilePath, outputStream);
    }
}
