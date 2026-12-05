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
/// DeviceSyncView の DataContext として直接バインドされます。
/// MainViewModel から分離されたデバイス同期ロジックの完全な実装を担当します。
/// </summary>
public class DeviceBrowserViewModel : ViewModelBase, IDisposable
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly Func<IReadOnlyList<AlbumItemViewModel>> _getAlbums;
    private readonly Action _onCheckDeviceAlbumsRequested;
    private readonly ISettingsService? _settingsService;
    private readonly IAudioTranscodeService _audioTranscodeService;
    private readonly ILrcParser? _lrcParser;
    private readonly Func<string, long> _getFileSizeBytes;
    private readonly Func<MainViewModel.DeviceViewModel, string, (bool HasInfo, long TotalBytes, long FreeBytes)> _readDeviceStorageSpace;
    private readonly Func<MainViewModel.DeviceViewModel, IMtpDeviceClient?> _resolveMtpClient;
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
    private Dictionary<string, string>? _defaultFoldersCache;
    private CancellationTokenSource? _checkDeviceAlbumsCts;
    private CancellationTokenSource? _storageRefreshCts;
    private CancellationTokenSource? _transferCts;
    private bool _suppressSelectionSummaryUpdates;
    private volatile bool _isDisposed;
    private volatile bool _suppressTransferResultNotification;
    private int _isSelectionSummaryPending;
    private bool _canTransferSelected;
    private string _transferDisabledHint = string.Empty;

    private static IReadOnlySet<string> SupportedAudioExtensions => AudioEffector.Domain.ValueObjects.AudioPath.SupportedExtensions;

    private static readonly HashSet<char> InvalidFileNameChars = new(Path.GetInvalidFileNameChars());

    private static readonly (bool ReplaceInvalidWithUnderscore, bool TrimTrailingDots, bool IsCanonical)[] DirectorySanitizeModes =
    {
        (true, true, true),   // 新規則: 禁止文字 _ 置換 + 末尾ピリオド除去（正規新配置）
        (false, true, false), // 互換: 旧禁止文字除去 + 末尾ピリオド除去
        (true, false, false), // 互換: 禁止文字 _ 置換 + 旧末尾ピリオド保持
        (false, false, false) // 互換: 旧禁止文字除去 + 旧末尾ピリオド保持
    };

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
                // Disconnect previous MTP device if applicable
                if (_selectedDevice?.Type == MainViewModel.DeviceType.MTP)
                {
                    var previousMtpClient = _resolveMtpClient(_selectedDevice);
                    if (previousMtpClient != null && previousMtpClient.IsConnected)
                    {
                        try { previousMtpClient.Disconnect(); } catch { }
                    }
                }

                _selectedDevice = value;
                OnPropertyChanged();

                if (_selectedDevice != null)
                {
                    DefaultFolderStatusMessage = string.Empty;

                    if (_selectedDevice.Type == MainViewModel.DeviceType.MTP)
                    {
                        var mtpClient = _resolveMtpClient(_selectedDevice);
                        if (mtpClient != null)
                        {
                            try
                            {
                                mtpClient.Connect();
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
        IFileSystemService? fileSystemService = null)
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
            fileSystemService: fileSystemService)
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
        IFileSystemService? fileSystemService = null)
    {
        _albumsRef = albumsRef ?? throw new ArgumentNullException(nameof(albumsRef));
        _getAlbums = getAlbums ?? throw new ArgumentNullException(nameof(getAlbums));
        _onCheckDeviceAlbumsRequested = onCheckDeviceAlbumsRequested ?? throw new ArgumentNullException(nameof(onCheckDeviceAlbumsRequested));
        _fileSystemService = fileSystemService
            ?? App.ServiceProvider?.GetService<IFileSystemService>()
            ?? DefaultFileSystemService.Instance;
        _getFileSizeBytes = getFileSizeBytes ?? DefaultGetFileSizeBytes;
        _readDeviceStorageSpace = readDeviceStorageSpace ?? ReadDeviceStorageSpace;
        _settingsService = settingsService;
        _audioTranscodeService = audioTranscodeService ?? PassthroughAudioTranscodeService.Instance;
        _lrcParser = lrcParser;
        _resolveMtpClient = resolveMtpClient ?? DefaultResolveMtpClient;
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
        if (IsTransferring) return; // 転送中の切断を防止

        RemovableDrives.Clear();

        // Add File System Drives
        // ファイルシステムドライブの追加
        var drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Removable).ToList();
        foreach (var drive in drives)
        {
            var deviceVm = new MainViewModel.DeviceViewModel
            {
                Name = drive.IsReady && !string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? $"{drive.VolumeLabel} ({drive.Name})"
                    : $"リムーバブルディスク ({drive.Name})",
                Type = MainViewModel.DeviceType.FileSystem,
                Drive = drive,
                RootPath = drive.RootDirectory.FullName
            };
            deviceVm.DeviceKey = ResolveDeviceKey(deviceVm);
            TryPopulateFileSystemStorage(deviceVm);
            RemovableDrives.Add(deviceVm);
        }

        // Add MTP Devices
        // MTPデバイスの追加
        try
        {
            var devices = MediaDevice.GetDevices();
            foreach (var device in devices)
            {
                var deviceVm = new MainViewModel.DeviceViewModel
                {
                    Name = device.FriendlyName,
                    Type = MainViewModel.DeviceType.MTP,
                    MtpDevice = device,
                    RootPath = @"\" // MTP root
                };
                deviceVm.DeviceKey = ResolveDeviceKey(deviceVm);
                RemovableDrives.Add(deviceVm);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error listing MTP devices: {ex.Message}");
        }

        SelectedDevice = RemovableDrives.FirstOrDefault();
    }

    /// <summary>
    /// 指定されたパスのディレクトリとファイルをロードし、デバイスディレクトリリストを更新します。
    /// </summary>
    /// <param name="path">ロード対象のディレクトリパス。</param>
    private void LoadDeviceDirectories(string path)
    {
        LoadDeviceDirectoriesCore(path);
        CheckDeviceAlbums();
        _ = RefreshSelectedDeviceStorageAsync();
    }

    /// <summary>
    /// 指定されたパスのディレクトリとファイルをデバイスディレクトリリストへ反映します（再走査は呼び出し元で制御します）。
    /// </summary>
    /// <param name="path">ロード対象のディレクトリパス。</param>
    /// <param name="showErrorMessage">読み込み失敗時にエラー通知ダイアログを表示する場合はtrue</param>
    private void LoadDeviceDirectoriesCore(string path, bool showErrorMessage = true)
    {
        try
        {
            DeviceDirectories.Clear();
            CurrentDevicePath = path;

            if (SelectedDevice == null) return;

            if (SelectedDevice.Type == MainViewModel.DeviceType.FileSystem)
            {
                if (_fileSystemService.DirectoryExists(path))
                {
                    // Add Directories
                    // ディレクトリの追加
                    var dirs = _fileSystemService.GetDirectories(path);
                    foreach (var dir in dirs)
                    {
                        DeviceDirectories.Add(new MainViewModel.DirectoryItem
                        {
                            Name = Path.GetFileName(dir),
                            FullPath = dir,
                            IsFolder = true
                        });
                    }

                    // Add Files
                    // ファイルの追加
                    var files = _fileSystemService.GetFiles(path);
                    foreach (var file in files)
                    {
                        DeviceDirectories.Add(new MainViewModel.DirectoryItem
                        {
                            Name = Path.GetFileName(file),
                            FullPath = file,
                            IsFolder = false
                        });
                    }
                }
            }
            else if (SelectedDevice.Type == MainViewModel.DeviceType.MTP)
            {
                var mtpClient = _resolveMtpClient(SelectedDevice);
                if (mtpClient != null && mtpClient.IsConnected)
                {
                    // Add Directories
                    var dirs = mtpClient.GetDirectories(path);
                    foreach (var dir in dirs)
                    {
                        DeviceDirectories.Add(new MainViewModel.DirectoryItem
                        {
                            Name = Path.GetFileName(dir),
                            FullPath = dir,
                            IsFolder = true
                        });
                    }

                    // Add Files
                    // ファイルの追加
                    var files = mtpClient.GetFiles(path);
                    foreach (var file in files)
                    {
                        DeviceDirectories.Add(new MainViewModel.DirectoryItem
                        {
                            Name = Path.GetFileName(file),
                            FullPath = file,
                            IsFolder = false
                        });
                    }
                }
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

    /// <summary>
    /// ライブラリ内のアルバム・楽曲がデバイス上の指定フォルダ配下に存在するかどうかを高速インデックス化して判定し、ステータスを更新します。
    /// </summary>
    private void CheckDeviceAlbums()
    {
        _ = CheckDeviceAlbumsAsync();
    }

    /// <summary>
    /// 指定フォルダ配下の既存音声ファイルを非同期でインデックス化し、曲単位・アルバム単位の IsOnDevice 状態を更新します。
    /// </summary>
    /// <param name="externalCancellationToken">外部キャンセルトークン</param>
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
            bool recursive = !IsDeviceRootPath(selectedDevice, currentPath);
            var knownTargetFolders = recursive ? null : CollectKnownTrackFolderTargets(albums.Select(a => a.Model).ToList());

            var index = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();

                if (selectedDevice.Type == MainViewModel.DeviceType.FileSystem)
                {
                    return BuildFileSystemAudioIndex(currentPath, recursive, knownTargetFolders, _fileSystemService, ct);
                }

                if (selectedDevice.Type == MainViewModel.DeviceType.MTP)
                {
                    var mtpClient = _resolveMtpClient(selectedDevice);
                    if (mtpClient != null && mtpClient.IsConnected)
                    {
                        return BuildMtpAudioIndex(mtpClient, currentPath, recursive, knownTargetFolders, ct);
                    }
                }

                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }, ct);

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
    /// <returns>正規化された重複判定キー（空文字の場合は判定不可）</returns>
    internal static string NormalizeTrackDuplicateKey(string? fileNameOrPath)
    {
        if (string.IsNullOrWhiteSpace(fileNameOrPath))
        {
            return string.Empty;
        }

        string? nameWithoutExt = Path.GetFileNameWithoutExtension(fileNameOrPath);
        return string.IsNullOrWhiteSpace(nameWithoutExt) ? string.Empty : nameWithoutExt.Trim();
    }

    /// <summary>
    /// 指定ルートパスからの相対パスと拡張子除去済みファイル名を組み合わせた重複判定キーを生成します。
    /// </summary>
    /// <param name="rootPath">走査基準フォルダパス</param>
    /// <param name="fullFilePath">デバイス上のフルファイルパス</param>
    /// <returns>正規化された相対パス基準キー（例: Artist\Album\01_Song または 01_Song）</returns>
    internal static string BuildDeviceRelativeDuplicateKey(string rootPath, string fullFilePath)
    {
        string fileKey = NormalizeTrackDuplicateKey(fullFilePath);
        if (string.IsNullOrEmpty(fileKey))
        {
            return string.Empty;
        }

        string normalizedRoot = (rootPath ?? string.Empty).Replace('/', '\\').TrimEnd('\\');
        string normalizedFull = (fullFilePath ?? string.Empty).Replace('/', '\\');
        string relativeDir = string.Empty;

        int lastSep = normalizedFull.LastIndexOf('\\');
        if (lastSep >= 0)
        {
            string fullDir = normalizedFull.Substring(0, lastSep).TrimEnd('\\');
            if (string.IsNullOrEmpty(normalizedRoot))
            {
                relativeDir = fullDir.TrimStart('\\');
            }
            else if (fullDir.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
                && (fullDir.Length == normalizedRoot.Length || fullDir[normalizedRoot.Length] == '\\'))
            {
                relativeDir = fullDir.Substring(normalizedRoot.Length).TrimStart('\\');
            }
        }

        return string.IsNullOrEmpty(relativeDir) ? fileKey : $"{relativeDir}\\{fileKey}";
    }

    /// <summary>
    /// トラックの転送先階層（代表Artist\Album\ファイル名）に対応する重複判定キーを生成します。
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="representativeArtist">所属アルバムの代表アーティスト名（省略時は Track.AlbumArtist 優先、未設定時は Track.Artist を使用）</param>
    /// <param name="representativeAlbum">所属アルバム名（省略時は Track.Album を使用）</param>
    /// <returns>相対パス基準の重複判定キー（ファイル名が空の場合は空文字）</returns>
    internal static string BuildExpectedTrackRelativeKey(
        Track track,
        string? representativeArtist = null,
        string? representativeAlbum = null)
    {
        string fileKey = NormalizeTrackDuplicateKey(track.FilePath);
        if (string.IsNullOrEmpty(fileKey))
        {
            return string.Empty;
        }

        string effectiveArtist = ResolveEffectiveDestinationArtist(track, representativeArtist);
        string effectiveAlbum = ResolveEffectiveDestinationAlbum(track, representativeAlbum);
        string artist = SanitizeFileName(effectiveArtist);
        string album = SanitizeFileName(effectiveAlbum);
        return $"{artist}\\{album}\\{fileKey}";
    }

    /// <summary>
    /// トラックの正規化済み転送先キー（代表アーティスト配下・禁止文字 _ 置換）に加え、旧フォルダ名規則（禁止文字除去・末尾ピリオド保持）および旧配置（曲別アーティスト配下）の互換キーを列挙します。
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="representativeArtist">所属アルバムの代表アーティスト名（省略時は Track.AlbumArtist 優先、未設定時は Track.Artist を使用）</param>
    /// <param name="representativeAlbum">所属アルバム名（省略時は Track.Album を使用）</param>
    /// <returns>照合対象となる相対パス基準キー一覧</returns>
    internal static IReadOnlyList<string> BuildExpectedTrackRelativeKeys(
        Track track,
        string? representativeArtist = null,
        string? representativeAlbum = null)
    {
        string fileKey = NormalizeTrackDuplicateKey(track.FilePath);
        if (string.IsNullOrEmpty(fileKey))
        {
            return Array.Empty<string>();
        }

        var candidateDirs = BuildTrackCandidateDirectories(track, representativeArtist, representativeAlbum);
        var keys = new List<string>(candidateDirs.Count);
        foreach (var (artistFolder, albumFolder) in candidateDirs)
        {
            keys.Add($"{artistFolder}\\{albumFolder}\\{fileKey}");
        }

        return keys;
    }

    /// <summary>
    /// トラックの新配置（代表アーティスト配下・禁止文字 _ 置換）および互換配置（旧禁止文字除去・旧末尾ピリオド保持・旧曲別アーティスト配下）の候補フォルダ一覧を重複なく生成します。
    /// </summary>
    /// <param name="track">対象トラック</param>
    /// <param name="representativeArtist">所属アルバムの代表アーティスト名（省略可）</param>
    /// <param name="representativeAlbum">所属アルバム名（省略可）</param>
    /// <returns>候補となる (アーティストフォルダ名, アルバムフォルダ名) の一覧（先頭が正規の新配置）</returns>
    internal static IReadOnlyList<(string ArtistFolder, string AlbumFolder)> BuildTrackCandidateDirectories(
        Track track,
        string? representativeArtist = null,
        string? representativeAlbum = null)
    {
        var entries = BuildClassifiedTrackCandidateDirectories(track, representativeArtist, representativeAlbum);
        var result = new List<(string ArtistFolder, string AlbumFolder)>(entries.Count);
        foreach (var entry in entries)
        {
            result.Add((entry.ArtistFolder, entry.AlbumFolder));
        }

        return result;
    }

    private readonly record struct TrackCandidateDirectory(
        string ArtistFolder,
        string AlbumFolder,
        bool IsCanonical,
        bool IsLegacyPerformer)
    {
        public string DirectoryKey => $"{ArtistFolder}\\{AlbumFolder}";
    }

    private readonly record struct PrimaryDirectoryOwnerMaps(
        Dictionary<string, HashSet<Album>> CanonicalOwnersByDir,
        Dictionary<string, HashSet<Album>> RepresentativeOwnersByDir);

    private readonly record struct TrackDestinationMetadata(Album? OwnerAlbum, string RepresentativeArtist, string RepresentativeAlbum);

    private static List<TrackCandidateDirectory> BuildClassifiedTrackCandidateDirectories(
        Track track,
        string? representativeArtist,
        string? representativeAlbum)
    {
        var candidates = new List<TrackCandidateDirectory>(DirectorySanitizeModes.Length * 2);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddCandidate(string artistFolder, string albumFolder, bool isCanonical, bool isLegacyPerformer)
        {
            if (string.IsNullOrWhiteSpace(artistFolder) || string.IsNullOrWhiteSpace(albumFolder))
            {
                return;
            }

            string key = $"{artistFolder}\\{albumFolder}";
            if (seen.Add(key))
            {
                candidates.Add(new TrackCandidateDirectory(artistFolder, albumFolder, isCanonical, isLegacyPerformer));
            }
        }

        string effectiveArtist = ResolveEffectiveDestinationArtist(track, representativeArtist);
        string effectiveAlbum = ResolveEffectiveDestinationAlbum(track, representativeAlbum);

        // 1. 代表アーティスト配下（先頭が新規則の正規新配置、続いて旧禁止文字除去・旧末尾ピリオド保持互換）
        foreach (var (replaceWithUnderscore, trimTrailingDots, isCanonical) in DirectorySanitizeModes)
        {
            AddCandidate(
                SanitizeFileNameCore(effectiveArtist, replaceWithUnderscore, trimTrailingDots),
                SanitizeFileNameCore(effectiveAlbum, replaceWithUnderscore, trimTrailingDots),
                isCanonical: isCanonical,
                isLegacyPerformer: false);
        }

        // 2. 旧配置（曲別アーティスト配下・新旧サニタイズ互換）
        foreach (var (replaceWithUnderscore, trimTrailingDots, _) in DirectorySanitizeModes)
        {
            AddCandidate(
                SanitizeFileNameCore(track.Artist, replaceWithUnderscore, trimTrailingDots),
                SanitizeFileNameCore(track.Album, replaceWithUnderscore, trimTrailingDots),
                isCanonical: false,
                isLegacyPerformer: true);
        }

        return candidates;
    }

    private static PrimaryDirectoryOwnerMaps BuildPrimaryDirectoryOwnerMap(
        IReadOnlyList<Album> albums,
        IReadOnlyDictionary<AudioEffector.Domain.ValueObjects.TrackId, ResolvedAlbumIdentity>? fallbackIdentities)
    {
        var canonicalOwnersByDir = new Dictionary<string, HashSet<Album>>(StringComparer.OrdinalIgnoreCase);
        var representativeOwnersByDir = new Dictionary<string, HashSet<Album>>(StringComparer.OrdinalIgnoreCase);

        static void RegisterOwner(
            Dictionary<string, HashSet<Album>> map,
            string artistFolder,
            string albumFolder,
            Album ownerAlbum)
        {
            if (string.IsNullOrWhiteSpace(artistFolder) || string.IsNullOrWhiteSpace(albumFolder))
            {
                return;
            }

            string dirKey = $"{artistFolder}\\{albumFolder}";
            if (!map.TryGetValue(dirKey, out var owners))
            {
                owners = new HashSet<Album>(ReferenceEqualityComparer.Instance);
                map[dirKey] = owners;
            }

            owners.Add(ownerAlbum);
        }

        void RegisterAlbumModes(string repArtist, string repAlbum, Album ownerAlbum)
        {
            foreach (var (replaceWithUnderscore, trimTrailingDots, isCanonical) in DirectorySanitizeModes)
            {
                string artistFolder = SanitizeFileNameCore(repArtist, replaceWithUnderscore, trimTrailingDots);
                string albumFolder = SanitizeFileNameCore(repAlbum, replaceWithUnderscore, trimTrailingDots);
                if (isCanonical)
                {
                    RegisterOwner(canonicalOwnersByDir, artistFolder, albumFolder, ownerAlbum);
                }

                RegisterOwner(representativeOwnersByDir, artistFolder, albumFolder, ownerAlbum);
            }
        }

        foreach (var album in albums)
        {
            if (album.Tracks == null || album.Tracks.Count == 0)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(album.Artist) && !string.IsNullOrWhiteSpace(album.Title))
            {
                RegisterAlbumModes(album.Artist.Trim(), album.Title.Trim(), album);
                continue;
            }

            foreach (var track in album.Tracks)
            {
                string repArtist = ResolveAlbumRepresentativeArtist(album, track, fallbackIdentities);
                string repAlbum = ResolveEffectiveDestinationAlbum(track, album.Title);
                RegisterAlbumModes(repArtist, repAlbum, album);
            }
        }

        return new PrimaryDirectoryOwnerMaps(canonicalOwnersByDir, representativeOwnersByDir);
    }

    private static List<(string ArtistFolder, string AlbumFolder)> ResolveEffectiveCandidateDirectories(
        Track track,
        Album? ownerAlbum,
        string? representativeArtist,
        string? representativeAlbum,
        PrimaryDirectoryOwnerMaps? primaryDirOwners)
    {
        var classified = BuildClassifiedTrackCandidateDirectories(track, representativeArtist, representativeAlbum);
        var result = new List<(string ArtistFolder, string AlbumFolder)>(classified.Count);

        foreach (var candidate in classified)
        {
            if (!candidate.IsCanonical && primaryDirOwners.HasValue)
            {
                var maps = primaryDirOwners.Value;
                if (maps.CanonicalOwnersByDir.TryGetValue(candidate.DirectoryKey, out var canonicalOwners)
                    && IsOwnedByAnotherAlbum(canonicalOwners, ownerAlbum))
                {
                    // 別アルバムの正規新配置ディレクトリと衝突する互換候補は誤判定防止のため除外
                    continue;
                }

                if (candidate.IsLegacyPerformer
                    && maps.RepresentativeOwnersByDir.TryGetValue(candidate.DirectoryKey, out var repOwners)
                    && IsOwnedByAnotherAlbum(repOwners, ownerAlbum))
                {
                    // 別アルバムの代表アーティスト配置ディレクトリと衝突する旧曲別配置候補は誤判定防止のため除外
                    continue;
                }
            }

            result.Add((candidate.ArtistFolder, candidate.AlbumFolder));
        }

        return result;
    }

    private static bool IsOwnedByAnotherAlbum(HashSet<Album> owners, Album? currentAlbum)
    {
        if (currentAlbum == null)
        {
            return owners.Count > 0;
        }

        foreach (var owner in owners)
        {
            if (!ReferenceEquals(owner, currentAlbum))
            {
                return true;
            }
        }

        return false;
    }

    private static string ResolveEffectiveDestinationArtist(Track track, string? representativeArtist)
    {
        if (!string.IsNullOrWhiteSpace(representativeArtist))
        {
            return representativeArtist.Trim();
        }

        if (!string.IsNullOrWhiteSpace(track.AlbumArtist))
        {
            return track.AlbumArtist.Trim();
        }

        return track.Artist;
    }

    private static string ResolveEffectiveDestinationAlbum(Track track, string? representativeAlbum)
    {
        if (!string.IsNullOrWhiteSpace(representativeAlbum))
        {
            return representativeAlbum.Trim();
        }

        return track.Album;
    }

    private static string ResolveAlbumRepresentativeArtist(
        Album album,
        Track track,
        IReadOnlyDictionary<AudioEffector.Domain.ValueObjects.TrackId, ResolvedAlbumIdentity>? fallbackIdentities)
    {
        if (!string.IsNullOrWhiteSpace(album.Artist))
        {
            return album.Artist.Trim();
        }

        if (fallbackIdentities != null && fallbackIdentities.TryGetValue(track.Id, out var identity) && !string.IsNullOrWhiteSpace(identity.AlbumArtist))
        {
            return identity.AlbumArtist;
        }

        return ResolveEffectiveDestinationArtist(track, representativeArtist: null);
    }

    private static IReadOnlyDictionary<AudioEffector.Domain.ValueObjects.TrackId, ResolvedAlbumIdentity>? BuildFallbackAlbumIdentitiesIfNeeded(
        IReadOnlyList<Album> albums)
    {
        List<Track>? tracksNeedingResolution = null;
        foreach (var album in albums)
        {
            if (string.IsNullOrWhiteSpace(album.Artist) && album.Tracks != null && album.Tracks.Count > 0)
            {
                tracksNeedingResolution ??= new List<Track>();
                tracksNeedingResolution.AddRange(album.Tracks);
            }
        }

        return tracksNeedingResolution != null ? AlbumGroupingResolver.Resolve(tracksNeedingResolution) : null;
    }

    private static Dictionary<Track, TrackDestinationMetadata> BuildTrackDestinationMetadataMap(
        IReadOnlyList<Album> albums,
        IReadOnlyList<Track> tracksToTransfer,
        IReadOnlyDictionary<AudioEffector.Domain.ValueObjects.TrackId, ResolvedAlbumIdentity>? fallbackIdentities)
    {
        var byReference = new Dictionary<Track, TrackDestinationMetadata>(ReferenceEqualityComparer.Instance);
        var byTrackId = new Dictionary<AudioEffector.Domain.ValueObjects.TrackId, TrackDestinationMetadata>();
        var byFilePath = new Dictionary<string, TrackDestinationMetadata>(StringComparer.OrdinalIgnoreCase);

        foreach (var album in albums)
        {
            if (album.Tracks == null)
            {
                continue;
            }

            foreach (var track in album.Tracks)
            {
                string repArtist = ResolveAlbumRepresentativeArtist(album, track, fallbackIdentities);
                string repAlbum = ResolveEffectiveDestinationAlbum(track, album.Title);
                var metadata = new TrackDestinationMetadata(album, repArtist, repAlbum);
                byReference.TryAdd(track, metadata);
                byTrackId.TryAdd(track.Id, metadata);
                if (!string.IsNullOrWhiteSpace(track.FilePath))
                {
                    byFilePath.TryAdd(track.FilePath, metadata);
                }
            }
        }

        var result = new Dictionary<Track, TrackDestinationMetadata>(ReferenceEqualityComparer.Instance);
        List<Track>? unmappedTracks = null;
        foreach (var track in tracksToTransfer)
        {
            if (byReference.TryGetValue(track, out var metadata)
                || byTrackId.TryGetValue(track.Id, out metadata)
                || (!string.IsNullOrWhiteSpace(track.FilePath) && byFilePath.TryGetValue(track.FilePath, out metadata)))
            {
                result.TryAdd(track, metadata);
            }
            else
            {
                unmappedTracks ??= new List<Track>();
                unmappedTracks.Add(track);
            }
        }

        if (unmappedTracks != null)
        {
            var resolved = AlbumGroupingResolver.Resolve(unmappedTracks);
            foreach (var track in unmappedTracks)
            {
                string repArtist = resolved.TryGetValue(track.Id, out var identity) && !string.IsNullOrWhiteSpace(identity.AlbumArtist)
                    ? identity.AlbumArtist
                    : ResolveEffectiveDestinationArtist(track, representativeArtist: null);
                result.TryAdd(track, new TrackDestinationMetadata(null, repArtist, track.Album));
            }
        }

        return result;
    }

    /// <summary>
    /// PCライブラリ内の楽曲から、転送先となり得る既知の「アーティストフォルダ -> アルバムフォルダ集合」マップを構築します。
    /// 機器ルート選択時に全階層再帰走査を避けつつ既知の転送先（代表アーティスト新配置および曲別アーティスト旧配置）のみを照合するために使用します。
    /// </summary>
    /// <param name="albums">対象アルバム一覧</param>
    /// <returns>アーティストフォルダ名をキー、配下の候補アルバムフォルダ名集合を値とするマップ</returns>
    internal static Dictionary<string, HashSet<string>> CollectKnownTrackFolderTargets(IReadOnlyList<Album> albums)
    {
        var targets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var fallbackIdentities = BuildFallbackAlbumIdentitiesIfNeeded(albums);
        var primaryDirOwners = BuildPrimaryDirectoryOwnerMap(albums, fallbackIdentities);

        static void AddTarget(Dictionary<string, HashSet<string>> map, string artistFolder, string albumFolder)
        {
            if (string.IsNullOrWhiteSpace(artistFolder) || string.IsNullOrWhiteSpace(albumFolder))
            {
                return;
            }

            if (!map.TryGetValue(artistFolder, out var albumFolders))
            {
                albumFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                map[artistFolder] = albumFolders;
            }

            albumFolders.Add(albumFolder);
        }

        foreach (var album in albums)
        {
            if (album.Tracks == null)
            {
                continue;
            }

            foreach (var track in album.Tracks)
            {
                string repArtist = ResolveAlbumRepresentativeArtist(album, track, fallbackIdentities);
                string repAlbum = ResolveEffectiveDestinationAlbum(track, album.Title);
                foreach (var (artistFolder, albumFolder) in ResolveEffectiveCandidateDirectories(track, album, repArtist, repAlbum, primaryDirOwners))
                {
                    AddTarget(targets, artistFolder, albumFolder);
                }
            }
        }

        return targets;
    }

    /// <summary>
    /// 指定パスがデバイスのルートディレクトリ直下であるかを判定します。
    /// ルート直下での不要な全階層再帰スキャンを防止するために使用します。
    /// </summary>
    /// <param name="device">対象デバイス</param>
    /// <param name="path">判定対象のディレクトリパス</param>
    /// <returns>ルートディレクトリ直下の場合はtrue、それ以外はfalse</returns>
    internal static bool IsDeviceRootPath(MainViewModel.DeviceViewModel device, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        string normalizedPath = path.Trim().TrimEnd('\\', '/');
        if (device.Type == MainViewModel.DeviceType.MTP)
        {
            return string.IsNullOrEmpty(normalizedPath);
        }

        string normalizedRoot = (device.RootPath ?? string.Empty).Trim().TrimEnd('\\', '/');
        return string.Equals(normalizedPath, normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// ファイルシステム上の指定フォルダ配下にある音声ファイルの重複判定インデックスを構築します。
    /// </summary>
    /// <param name="rootPath">走査対象のルートパス</param>
    /// <param name="recursive">サブフォルダを再帰走査する場合はtrue</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>正規化された重複判定キーのセット</returns>
    internal static HashSet<string> BuildFileSystemAudioIndex(
        string rootPath,
        bool recursive,
        CancellationToken cancellationToken = default)
        => BuildFileSystemAudioIndex(rootPath, recursive, knownTargetFolders: null, cancellationToken);

    /// <summary>
    /// ファイルシステム上の指定フォルダ配下にある音声ファイルの重複判定インデックスを構築します。
    /// </summary>
    /// <param name="rootPath">走査対象のルートパス</param>
    /// <param name="recursive">サブフォルダを再帰走査する場合はtrue</param>
    /// <param name="knownTargetFolders">非再帰走査（ルート選択時）に限定照合する既知のアーティスト／アルバムフォルダマップ（省略時は直下のみ）</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>正規化された重複判定キーのセット</returns>
    internal static HashSet<string> BuildFileSystemAudioIndex(
        string rootPath,
        bool recursive,
        IReadOnlyDictionary<string, HashSet<string>>? knownTargetFolders,
        CancellationToken cancellationToken = default)
        => BuildFileSystemAudioIndex(rootPath, recursive, knownTargetFolders, fileSystemService: null, cancellationToken);

    /// <summary>
    /// ファイルシステム上の指定フォルダ配下にある音声ファイルの重複判定インデックスを構築します（ファイルシステムサービス差し替え対応）。
    /// </summary>
    /// <param name="rootPath">走査対象のルートパス</param>
    /// <param name="recursive">サブフォルダを再帰走査する場合はtrue</param>
    /// <param name="knownTargetFolders">非再帰走査（ルート選択時）に限定照合する既知のアーティスト／アルバムフォルダマップ（省略時は直下のみ）</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス（任意）</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>正規化された重複判定キーのセット</returns>
    internal static HashSet<string> BuildFileSystemAudioIndex(
        string rootPath,
        bool recursive,
        IReadOnlyDictionary<string, HashSet<string>>? knownTargetFolders,
        IFileSystemService? fileSystemService,
        CancellationToken cancellationToken = default)
    {
        var fs = fileSystemService ?? DefaultFileSystemService.Instance;
        var index = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(rootPath) || !fs.DirectoryExists(rootPath))
        {
            return index;
        }

        if (!recursive)
        {
            IndexFileSystemDirectoryFiles(rootPath, rootPath, index, fs, cancellationToken);
            if (knownTargetFolders != null && knownTargetFolders.Count > 0)
            {
                IndexKnownFileSystemTargetFolders(rootPath, knownTargetFolders, index, fs, cancellationToken);
            }

            return index;
        }

        var pendingDirs = new Stack<string>();
        pendingDirs.Push(rootPath);

        while (pendingDirs.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string dir = pendingDirs.Pop();

            IndexFileSystemDirectoryFiles(rootPath, dir, index, fs, cancellationToken);

            try
            {
                foreach (var subDir in fs.EnumerateDirectories(dir))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    pendingDirs.Push(subDir);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error enumerating subdirectories in {dir}: {ex.Message}");
            }
        }

        return index;
    }

    private static void IndexFileSystemDirectoryFiles(
        string rootPath,
        string dir,
        HashSet<string> index,
        IFileSystemService fs,
        CancellationToken cancellationToken)
    {
        try
        {
            foreach (var file in fs.EnumerateFiles(dir))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string ext = Path.GetExtension(file);
                if (!SupportedAudioExtensions.Contains(ext))
                {
                    continue;
                }

                string key = BuildDeviceRelativeDuplicateKey(rootPath, file);
                if (!string.IsNullOrEmpty(key))
                {
                    index.Add(key);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error enumerating files in {dir}: {ex.Message}");
        }
    }

    private static void IndexKnownFileSystemTargetFolders(
        string rootPath,
        IReadOnlyDictionary<string, HashSet<string>> knownTargetFolders,
        HashSet<string> index,
        IFileSystemService fs,
        CancellationToken cancellationToken)
    {
        try
        {
            foreach (var artistDir in fs.EnumerateDirectories(rootPath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string artistFolderName = GetDirectoryLeafName(artistDir);
                if (!knownTargetFolders.TryGetValue(artistFolderName, out var expectedAlbums))
                {
                    continue;
                }

                try
                {
                    foreach (var albumDir in fs.EnumerateDirectories(artistDir))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string albumFolderName = GetDirectoryLeafName(albumDir);
                        if (!expectedAlbums.Contains(albumFolderName))
                        {
                            continue;
                        }

                        IndexFileSystemDirectoryFiles(rootPath, albumDir, index, fs, cancellationToken);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error enumerating known artist directory {artistDir}: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error enumerating root directories in {rootPath}: {ex.Message}");
        }
    }

    /// <summary>
    /// MTP デバイスの指定フォルダ配下にある音声ファイルの重複判定インデックスを構築します。
    /// </summary>
    /// <param name="mtpDevice">接続済みのMTPデバイス</param>
    /// <param name="rootPath">走査対象のルートパス</param>
    /// <param name="recursive">サブフォルダを再帰走査する場合はtrue</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>正規化された重複判定キーのセット</returns>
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
    /// 抽象化された MTP デバイスクライアントを用いて、指定フォルダ配下の音声ファイル重複判定インデックスを構築します。
    /// </summary>
    /// <param name="mtpClient">接続済みのMTPデバイスクライアント</param>
    /// <param name="rootPath">走査対象のルートパス</param>
    /// <param name="recursive">サブフォルダを再帰走査する場合はtrue</param>
    /// <param name="knownTargetFolders">非再帰走査（ルート選択時）に限定照合する既知のアーティスト／アルバムフォルダマップ（省略時は直下のみ）</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>正規化された重複判定キーのセット</returns>
    internal static HashSet<string> BuildMtpAudioIndex(
        IMtpDeviceClient mtpClient,
        string rootPath,
        bool recursive,
        IReadOnlyDictionary<string, HashSet<string>>? knownTargetFolders = null,
        CancellationToken cancellationToken = default)
    {
        var index = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (mtpClient == null || !mtpClient.IsConnected || string.IsNullOrWhiteSpace(rootPath))
        {
            return index;
        }

        if (!recursive)
        {
            IndexMtpDirectoryFiles(mtpClient, rootPath, rootPath, index, cancellationToken);
            if (knownTargetFolders != null && knownTargetFolders.Count > 0)
            {
                IndexKnownMtpTargetFolders(mtpClient, rootPath, knownTargetFolders, index, cancellationToken);
            }

            return index;
        }

        var pendingDirs = new Stack<string>();
        pendingDirs.Push(rootPath);

        while (pendingDirs.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string dir = pendingDirs.Pop();

            IndexMtpDirectoryFiles(mtpClient, rootPath, dir, index, cancellationToken);

            try
            {
                foreach (var subDir in mtpClient.GetDirectories(dir))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    pendingDirs.Push(subDir);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error enumerating MTP subdirectories in {dir}: {ex.Message}");
            }
        }

        return index;
    }

    private static void IndexMtpDirectoryFiles(
        IMtpDeviceClient mtpClient,
        string rootPath,
        string dir,
        HashSet<string> index,
        CancellationToken cancellationToken)
    {
        try
        {
            foreach (var file in mtpClient.GetFiles(dir))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string ext = Path.GetExtension(file);
                if (!SupportedAudioExtensions.Contains(ext))
                {
                    continue;
                }

                string key = BuildDeviceRelativeDuplicateKey(rootPath, file);
                if (!string.IsNullOrEmpty(key))
                {
                    index.Add(key);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error enumerating MTP files in {dir}: {ex.Message}");
        }
    }

    private static void IndexKnownMtpTargetFolders(
        IMtpDeviceClient mtpClient,
        string rootPath,
        IReadOnlyDictionary<string, HashSet<string>> knownTargetFolders,
        HashSet<string> index,
        CancellationToken cancellationToken)
    {
        try
        {
            foreach (var artistDir in mtpClient.GetDirectories(rootPath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string artistFolderName = GetDirectoryLeafName(artistDir);
                if (!knownTargetFolders.TryGetValue(artistFolderName, out var expectedAlbums))
                {
                    continue;
                }

                try
                {
                    foreach (var albumDir in mtpClient.GetDirectories(artistDir))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string albumFolderName = GetDirectoryLeafName(albumDir);
                        if (!expectedAlbums.Contains(albumFolderName))
                        {
                            continue;
                        }

                        IndexMtpDirectoryFiles(mtpClient, rootPath, albumDir, index, cancellationToken);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error enumerating known MTP artist directory {artistDir}: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error enumerating MTP root directories in {rootPath}: {ex.Message}");
        }
    }

    private static string GetDirectoryLeafName(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return string.Empty;
        }

        string trimmed = directoryPath.TrimEnd('\\', '/');
        return Path.GetFileName(trimmed);
    }

    /// <summary>
    /// 構築したデバイスファイルインデックスを用いて、各トラック・アルバムの IsOnDevice 状態を一括反映します。
    /// </summary>
    /// <param name="albums">状態更新対象のアルバム一覧</param>
    /// <param name="deviceFileKeys">デバイス上の正規化済み相対パス／ファイル名キーセット</param>
    internal static void ApplyDeviceTrackIndex(IReadOnlyList<AlbumItemViewModel> albums, IReadOnlySet<string> deviceFileKeys)
    {
        var domainAlbums = albums.Select(a => a.Model).ToList();
        var fallbackIdentities = BuildFallbackAlbumIdentitiesIfNeeded(domainAlbums);
        var primaryDirOwners = BuildPrimaryDirectoryOwnerMap(domainAlbums, fallbackIdentities);

        foreach (var albumItem in albums)
        {
            var album = albumItem.Model;
            albumItem.ApplyTracksOnDeviceState(track =>
            {
                string fileKey = NormalizeTrackDuplicateKey(track.FilePath);
                if (string.IsNullOrEmpty(fileKey))
                {
                    return false;
                }

                string repArtist = ResolveAlbumRepresentativeArtist(album, track, fallbackIdentities);
                string repAlbum = ResolveEffectiveDestinationAlbum(track, album.Title);
                foreach (var (artistFolder, albumFolder) in ResolveEffectiveCandidateDirectories(track, album, repArtist, repAlbum, primaryDirOwners))
                {
                    string relativeKey = $"{artistFolder}\\{albumFolder}\\{fileKey}";
                    if (deviceFileKeys.Contains(relativeKey))
                    {
                        return true;
                    }
                }

                // 指定フォルダ直下にフラット配置された既存音声ファイルとの照合フォールバック
                return deviceFileKeys.Contains(fileKey);
            });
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
    /// <param name="externalCancellationToken">外部キャンセルトークン</param>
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
            var (hasInfo, totalBytes, freeBytes) = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                return _readDeviceStorageSpace(device, currentPath);
            }, ct);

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

                if (hasInfo)
                {
                    device.UpdateStorageSpace(totalBytes, freeBytes);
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

        // STA の UI スレッド（または STA 単体テストスレッド）に紐づく稼働中 Dispatcher のみを対象とする。
        // スレッドプール（MTA）上で BitmapImage 等の DispatcherObject 生成により暗黙作成された非ポンプ Dispatcher や、
        // 別スレッドの Application.Current.Dispatcher への誤ディスパッチを防止する。
        Dispatcher? dispatcher = !Thread.CurrentThread.IsThreadPoolThread
            && Thread.CurrentThread.GetApartmentState() == ApartmentState.STA
            ? Dispatcher.FromThread(Thread.CurrentThread)
            : null;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            UpdateSelectionSummary();
            return;
        }

        // 同一フレーム内の複数回 CollectionChanged / PropertyChanged を 1 回の集計へコアレッシングする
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

    private static (bool HasInfo, long TotalBytes, long FreeBytes) ReadDeviceStorageSpace(
        MainViewModel.DeviceViewModel device,
        string currentPath)
    {
        if (device.Type == MainViewModel.DeviceType.FileSystem && device.Drive != null)
        {
            try
            {
                if (device.Drive.IsReady && device.Drive.TotalSize > 0)
                {
                    return (true, device.Drive.TotalSize, device.Drive.AvailableFreeSpace);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error reading filesystem drive space: {ex.Message}");
            }

            return (false, 0L, 0L);
        }

        if (device.Type == MainViewModel.DeviceType.MTP && device.MtpDevice != null && device.MtpDevice.IsConnected)
        {
            try
            {
                var drives = device.MtpDevice.GetDrives();
                if (drives != null && drives.Length > 0)
                {
                    var normalizedPath = (currentPath ?? string.Empty).Replace('/', '\\').TrimStart('\\');
                    var matchedDrive = !string.IsNullOrEmpty(normalizedPath)
                        ? drives.FirstOrDefault(d =>
                            !string.IsNullOrWhiteSpace(d.Name) &&
                            normalizedPath.StartsWith(d.Name.Trim('\\'), StringComparison.OrdinalIgnoreCase))
                        : null;

                    if (matchedDrive != null && matchedDrive.TotalSize > 0)
                    {
                        return (true, matchedDrive.TotalSize, matchedDrive.AvailableFreeSpace);
                    }

                    long total = 0L;
                    long free = 0L;
                    foreach (var d in drives)
                    {
                        if (d.TotalSize > 0)
                        {
                            total += d.TotalSize;
                            free += Math.Max(0L, d.AvailableFreeSpace);
                        }
                    }

                    if (total > 0)
                    {
                        return (true, total, free);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error reading MTP storage info: {ex.Message}");
            }
        }

        return (false, 0L, 0L);
    }

    private static void TryPopulateFileSystemStorage(MainViewModel.DeviceViewModel deviceVm)
    {
        var (hasInfo, totalBytes, freeBytes) = ReadDeviceStorageSpace(deviceVm, deviceVm.RootPath);
        if (hasInfo)
        {
            deviceVm.UpdateStorageSpace(totalBytes, freeBytes);
        }
        else
        {
            deviceVm.ClearStorageSpace();
        }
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

        string targetPath = CurrentDevicePath;
        EnsureDefaultFoldersCacheLoaded()[deviceKey] = targetPath;
        _settingsService?.UpdateSettings(settings =>
        {
            settings.DeviceDefaultTransferFolders[deviceKey] = targetPath;
        });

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

        EnsureDefaultFoldersCacheLoaded().Remove(deviceKey);
        _settingsService?.UpdateSettings(settings =>
        {
            settings.DeviceDefaultTransferFolders.Remove(deviceKey);
        });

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
    /// <param name="fellBackToRoot">登録済みフォルダが存在せずルートへフォールバックした場合はtrue</param>
    /// <returns>初期遷移先ディレクトリパス</returns>
    internal string ResolveInitialDirectoryPath(
        MainViewModel.DeviceViewModel device,
        string fallbackRootPath,
        Func<string, bool> directoryExists,
        out bool fellBackToRoot)
    {
        fellBackToRoot = false;
        string savedPath = GetSavedDefaultFolder(device);
        if (string.IsNullOrWhiteSpace(savedPath))
        {
            return fallbackRootPath;
        }

        try
        {
            if (directoryExists(savedPath))
            {
                return savedPath;
            }
        }
        catch
        {
            // 存在確認に失敗した場合は安全にルートへフォールバック
        }

        fellBackToRoot = true;
        return fallbackRootPath;
    }

    private Dictionary<string, string> EnsureDefaultFoldersCacheLoaded()
    {
        if (_defaultFoldersCache != null)
        {
            return _defaultFoldersCache;
        }

        var loaded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (_settingsService != null)
        {
            try
            {
                var settings = _settingsService.LoadSettings();
                foreach (var kv in settings.DeviceDefaultTransferFolders)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                    {
                        loaded[kv.Key] = kv.Value;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading default device folder: {ex.Message}");
            }
        }

        _defaultFoldersCache = loaded;
        return _defaultFoldersCache;
    }

    private string GetSavedDefaultFolder(MainViewModel.DeviceViewModel? device)
    {
        if (device == null || _settingsService == null)
        {
            return string.Empty;
        }

        string deviceKey = ResolveDeviceKey(device);
        if (string.IsNullOrEmpty(deviceKey))
        {
            return string.Empty;
        }

        var cache = EnsureDefaultFoldersCacheLoaded();
        return cache.TryGetValue(deviceKey, out var savedPath) && !string.IsNullOrWhiteSpace(savedPath)
            ? savedPath
            : string.Empty;
    }

    private void UpdateDefaultFolderState()
    {
        string savedPath = GetSavedDefaultFolder(SelectedDevice);
        CurrentDeviceDefaultFolderPath = savedPath;
        IsCurrentFolderDefault = !string.IsNullOrEmpty(savedPath)
            && !string.IsNullOrEmpty(CurrentDevicePath)
            && PathsEqualNormalized(savedPath, CurrentDevicePath);
    }

    private static bool PathsEqualNormalized(string path1, string path2)
    {
        string norm1 = NormalizeComparableDevicePath(path1);
        string norm2 = NormalizeComparableDevicePath(path2);
        return string.Equals(norm1, norm2, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeComparableDevicePath(string path)
    {
        string normalized = path.Trim().Replace('/', '\\');
        if (normalized == @"\")
        {
            return @"\";
        }

        return normalized.TrimEnd('\\');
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

            if (SelectedDevice.Type == MainViewModel.DeviceType.FileSystem)
            {
                var parentPath = _fileSystemService.GetParentDirectory(CurrentDevicePath);
                if (parentPath != null)
                {
                    DefaultFolderStatusMessage = string.Empty;
                    LoadDeviceDirectories(parentPath);
                }
            }
            else if (SelectedDevice.Type == MainViewModel.DeviceType.MTP)
            {
                if (CurrentDevicePath == @"\" || CurrentDevicePath == "/") return;

                var parentPath = Path.GetDirectoryName(CurrentDevicePath);
                if (string.IsNullOrEmpty(parentPath)) parentPath = @"\";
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
    /// 転送先フォルダ名に使用できるよう無効文字をアンダースコア（_）へ置換し、末尾のピリオド・空白を除去して正規化します。
    /// 他ツールの一般的な転送フォルダ命名規則および Windows ファイルシステムの末尾ピリオド暗黙除去仕様と保存・照合規則を一致させます。
    /// </summary>
    /// <param name="name">元のアーティスト名またはアルバム名</param>
    /// <returns>安全なフォルダ名（空になる場合は "Unknown"）</returns>
    internal static string SanitizeFileName(string? name)
        => SanitizeFileNameCore(name, replaceInvalidWithUnderscore: true, trimTrailingDots: true);

    /// <summary>
    /// 指定されたサニタイズモード（無効文字の _ 置換または旧除去、末尾ピリオド除去有無）に従ってフォルダ名を正規化します。
    /// </summary>
    /// <param name="name">元のアーティスト名またはアルバム名</param>
    /// <param name="replaceInvalidWithUnderscore">無効文字をアンダースコアへ置換する場合はtrue、旧仕様通り除去する場合はfalse</param>
    /// <param name="trimTrailingDots">末尾ピリオド・空白を除去する場合はtrue、旧仕様通り保持する場合はfalse</param>
    /// <returns>正規化後のフォルダ名（有効文字が残らない場合は "Unknown"）</returns>
    internal static string SanitizeFileNameCore(string? name, bool replaceInvalidWithUnderscore, bool trimTrailingDots)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Unknown";
        }

        string trimmedInput = name.Trim();
        const int STACK_ALLOC_THRESHOLD = 256;
        Span<char> buffer = trimmedInput.Length <= STACK_ALLOC_THRESHOLD
            ? stackalloc char[trimmedInput.Length]
            : new char[trimmedInput.Length];

        int writeIndex = 0;
        if (replaceInvalidWithUnderscore)
        {
            for (int i = 0; i < trimmedInput.Length; i++)
            {
                char c = trimmedInput[i];
                buffer[writeIndex++] = InvalidFileNameChars.Contains(c) ? '_' : c;
            }
        }
        else
        {
            for (int i = 0; i < trimmedInput.Length; i++)
            {
                char c = trimmedInput[i];
                if (!InvalidFileNameChars.Contains(c))
                {
                    buffer[writeIndex++] = c;
                }
            }
        }

        string cleaned = new string(buffer.Slice(0, writeIndex).Trim());

        string withoutTrailingDots = TrimTrailingDotsAndWhitespace(cleaned);
        if (string.IsNullOrEmpty(withoutTrailingDots))
        {
            return "Unknown";
        }

        return trimTrailingDots ? withoutTrailingDots : cleaned;
    }

    private static string TrimTrailingDotsAndWhitespace(string value)
    {
        int end = value.Length;
        while (end > 0 && (value[end - 1] == '.' || char.IsWhiteSpace(value[end - 1])))
        {
            end--;
        }

        return end == value.Length ? value : value.Substring(0, end);
    }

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
    /// 指定された転送先パスがデバイスのルートパス配下（または一致）であるかをディレクトリ境界を考慮して判定します。
    /// </summary>
    /// <param name="destinationFolder">検証対象の転送先フォルダパス</param>
    /// <param name="rootPath">デバイスのルートパス</param>
    /// <returns>ルートパス配下または一致する場合は true</returns>
    internal static bool IsDestinationWithinRootPath(string destinationFolder, string? rootPath)
    {
        if (string.IsNullOrWhiteSpace(destinationFolder) || string.IsNullOrWhiteSpace(rootPath))
        {
            return false;
        }

        string normalizedDestination = Path.TrimEndingDirectorySeparator(destinationFolder.Trim());
        string normalizedRoot = Path.TrimEndingDirectorySeparator(rootPath.Trim());
        if (string.Equals(normalizedDestination, normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (normalizedRoot.EndsWith(Path.DirectorySeparatorChar) || normalizedRoot.EndsWith(Path.AltDirectorySeparatorChar))
        {
            return normalizedDestination.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
        }

        return normalizedDestination.Length > normalizedRoot.Length
            && normalizedDestination.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
            && (normalizedDestination[normalizedRoot.Length] == Path.DirectorySeparatorChar
                || normalizedDestination[normalizedRoot.Length] == Path.AltDirectorySeparatorChar);
    }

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
            var mtpClient = _resolveMtpClient(SelectedDevice);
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

    /// <summary>
    /// 選択されたアルバムまたはトラックを、現在選択されているデバイスへ転送します。
    /// </summary>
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

        IMtpDeviceClient? mtpClient = null;
        if (SelectedDevice.Type == MainViewModel.DeviceType.MTP)
        {
            mtpClient = _resolveMtpClient(SelectedDevice);
            if (mtpClient == null || !mtpClient.IsConnected)
            {
                NotifyTransferGuardStateChanged();
                return;
            }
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

            if (SelectedDevice.Type == MainViewModel.DeviceType.FileSystem)
            {
                resultSummary = await TransferTracksToFileSystemAsync(
                    tracksToTransfer,
                    destinationFolder,
                    transcodeOptions,
                    progress: null,
                    lrcTransferOptions: lrcTransferOptions,
                    detailProgress: detailProgress,
                    cancellationToken: transferCts.Token);
            }
            else if (SelectedDevice.Type == MainViewModel.DeviceType.MTP)
            {
                if (mtpClient == null || !mtpClient.IsConnected)
                {
                    throw new InvalidOperationException("MTP device is not connected.");
                }

                resultSummary = await TransferTracksToMtpAsync(
                    mtpClient,
                    tracksToTransfer,
                    destinationFolder,
                    transcodeOptions,
                    progress: null,
                    lrcTransferOptions: lrcTransferOptions,
                    detailProgress: detailProgress,
                    cancellationToken: transferCts.Token);
            }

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
    /// MTP デバイスへトラック群を転送します（設定に応じて形式変換・一時ファイル後始末・新規転送トラックへの .lrc 同梱転送・1 曲単位エラー個別ハンドリング・キャンセル対応を実施。重複スキップ時は .lrc も転送しません）。
    /// </summary>
    /// <param name="mtpClient">接続済みのMTPデバイスクライアント</param>
    /// <param name="tracksToTransfer">転送対象トラック一覧</param>
    /// <param name="destinationFolder">転送先フォルダパス</param>
    /// <param name="transcodeOptions">音声フォーマット変換オプション</param>
    /// <param name="progress">進捗通知（0〜100）</param>
    /// <param name="lrcTransferOptions">種別別 `.lrc` 歌詞ファイル同梱オプション（省略時は現在の設定から取得）</param>
    /// <param name="detailProgress">詳細進捗通知（件数・ファイル名・処理フェーズ）</param>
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

        var effectiveLrcOptions = lrcTransferOptions ?? GetCurrentLrcTransferOptions();
        var albumsSnapshot = _getAlbums().Select(a => a.Model).ToList();
        var fallbackIdentities = BuildFallbackAlbumIdentitiesIfNeeded(albumsSnapshot);
        var primaryDirOwners = BuildPrimaryDirectoryOwnerMap(albumsSnapshot, fallbackIdentities);
        var destinationMetadataByTrack = BuildTrackDestinationMetadataMap(albumsSnapshot, tracksToTransfer, fallbackIdentities);

        return Task.Run(async () =>
        {
            var directoryFileKeysCache = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var failedItems = new List<TransferFailedItem>();
            int total = tracksToTransfer.Count;
            int processed = 0;
            int successCount = 0;
            int skippedCount = 0;
            bool wasCancelled = false;
            bool wasAbortedByFatalError = false;
            string? fatalErrorMessage = null;

            foreach (var track in tracksToTransfer)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    wasCancelled = true;
                    break;
                }

                string sourceFileName = track.FilePath.FileName;
                string displayTitle = !string.IsNullOrWhiteSpace(track.Title) ? track.Title : sourceFileName;
                int currentDisplayIndex = processed + 1;

                if (string.IsNullOrWhiteSpace(track.FilePath) || !_fileSystemService.FileExists(track.FilePath))
                {
                    Logger.Warn($"転送元ファイルが見つからないためスキップします: {track.FilePath}");
                    failedItems.Add(new TransferFailedItem(displayTitle, sourceFileName, "元の楽曲ファイルが見つかりません。"));
                    processed++;
                    double missingPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                    progress?.Report(missingPercent);
                    detailProgress?.Report(new TransferProgressInfo(processed, total, missingPercent, sourceFileName, "エラー（ファイル不在）"));
                    continue;
                }

                string? destPathForCleanup = null;
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var metadata = destinationMetadataByTrack.TryGetValue(track, out var resolvedMeta)
                        ? resolvedMeta
                        : new TrackDestinationMetadata(null, ResolveEffectiveDestinationArtist(track, representativeArtist: null), track.Album);
                    var candidateDirs = ResolveEffectiveCandidateDirectories(
                        track,
                        metadata.OwnerAlbum,
                        metadata.RepresentativeArtist,
                        metadata.RepresentativeAlbum,
                        primaryDirOwners);
                    var (artist, album) = candidateDirs[0];

                    string targetFileName = _audioTranscodeService.ResolveTargetFileName(track.FilePath, transcodeOptions);
                    string expectedFileKey = NormalizeTrackDuplicateKey(track.FilePath);

                    string artistDir = Path.Combine(destinationFolder, artist);
                    string targetDir = Path.Combine(artistDir, album);
                    string destPath = Path.Combine(targetDir, targetFileName);

                    // 拡張子違い（変換前後）を含め、新配置または旧配置に同一音声ファイルが既に存在する場合はスキップ（.lrc も同梱しない）
                    bool fileExists = CheckMtpTrackAlreadyExists(
                        mtpClient,
                        destinationFolder,
                        candidateDirs,
                        expectedFileKey,
                        directoryFileKeysCache);

                    if (fileExists)
                    {
                        skippedCount++;
                        processed++;
                        double skipPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                        progress?.Report(skipPercent);
                        detailProgress?.Report(new TransferProgressInfo(processed, total, skipPercent, targetFileName, "スキップ中..."));
                        continue;
                    }

                    if (!mtpClient.DirectoryExists(artistDir))
                    {
                        mtpClient.CreateDirectory(artistDir);
                    }

                    if (!mtpClient.DirectoryExists(targetDir))
                    {
                        mtpClient.CreateDirectory(targetDir);
                    }

                    double preTrackPercent = total > 0 ? (double)processed / total * 100.0 : 0.0;
                    if (_audioTranscodeService.NeedsTranscode(track.FilePath, transcodeOptions))
                    {
                        string transcodePhase = ResolveTranscodePhaseText(track.FilePath);
                        detailProgress?.Report(new TransferProgressInfo(currentDisplayIndex, total, preTrackPercent, sourceFileName, transcodePhase));
                    }

                    using var prepared = await _audioTranscodeService.PrepareForTransferAsync(track.FilePath, transcodeOptions, cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();

                    detailProgress?.Report(new TransferProgressInfo(currentDisplayIndex, total, preTrackPercent, targetFileName, "コピー中..."));
                    destPathForCleanup = destPath;
                    mtpClient.UploadFile(prepared.OutputFilePath, destPath);
                    if (cancellationToken.IsCancellationRequested)
                    {
                        TryCleanupIncompleteMtpFile(mtpClient, destPath);
                        wasCancelled = true;
                        break;
                    }

                    destPathForCleanup = null;

                    if (!string.IsNullOrEmpty(expectedFileKey) && directoryFileKeysCache.TryGetValue(targetDir, out var cachedKeys))
                    {
                        cachedKeys.Add(expectedFileKey);
                    }

                    successCount++;
                    processed++;
                    double donePercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                    progress?.Report(donePercent);
                    detailProgress?.Report(new TransferProgressInfo(processed, total, donePercent, targetFileName, "コピー中..."));

                    TryTransferCompanionLrcToMtp(mtpClient, track.FilePath, destPath, effectiveLrcOptions, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    if (!string.IsNullOrEmpty(destPathForCleanup))
                    {
                        TryCleanupIncompleteMtpFile(mtpClient, destPathForCleanup);
                    }

                    wasCancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    if (!string.IsNullOrEmpty(destPathForCleanup))
                    {
                        TryCleanupIncompleteMtpFile(mtpClient, destPathForCleanup);
                    }

                    Logger.Error(ex, "MTP デバイスへのトラック転送に失敗しました: {0}", track.FilePath);
                    failedItems.Add(new TransferFailedItem(displayTitle, sourceFileName, ex.Message));
                    processed++;
                    double errPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                    progress?.Report(errPercent);
                    detailProgress?.Report(new TransferProgressInfo(processed, total, errPercent, sourceFileName, "エラー"));

                    if (IsFatalMtpTransferException(mtpClient, ex))
                    {
                        wasAbortedByFatalError = true;
                        fatalErrorMessage = $"MTP デバイスとの通信が切断されたため転送を中断しました: {ex.Message}";
                        break;
                    }
                }
            }

            return new TransferResultSummary(
                successCount: successCount,
                skippedCount: skippedCount,
                failedItems: failedItems,
                wasCancelled: wasCancelled,
                wasAbortedByFatalError: wasAbortedByFatalError,
                fatalErrorMessage: fatalErrorMessage);
        });
    }

    private static bool CheckMtpTrackAlreadyExists(
        IMtpDeviceClient mtpClient,
        string destinationFolder,
        IReadOnlyList<(string ArtistFolder, string AlbumFolder)> candidateDirs,
        string expectedFileKey,
        Dictionary<string, HashSet<string>> directoryFileKeysCache)
    {
        if (string.IsNullOrEmpty(expectedFileKey))
        {
            return false;
        }

        foreach (var (artistFolder, albumFolder) in candidateDirs)
        {
            string dir = Path.Combine(destinationFolder, artistFolder, albumFolder);
            if (!directoryFileKeysCache.TryGetValue(dir, out var fileKeys))
            {
                fileKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    if (mtpClient.DirectoryExists(dir))
                    {
                        foreach (var file in mtpClient.GetFiles(dir))
                        {
                            string ext = Path.GetExtension(file);
                            if (!SupportedAudioExtensions.Contains(ext))
                            {
                                continue;
                            }

                            string key = NormalizeTrackDuplicateKey(file);
                            if (!string.IsNullOrEmpty(key))
                            {
                                fileKeys.Add(key);
                            }
                        }
                    }
                }
                catch
                {
                    // 単一候補の確認失敗時は他候補チェックを継続
                }

                directoryFileKeysCache[dir] = fileKeys;
            }

            if (fileKeys.Contains(expectedFileKey))
            {
                return true;
            }
        }

        return false;
    }

    private bool CheckFileSystemTrackAlreadyExists(
        string destinationFolder,
        IReadOnlyList<(string ArtistFolder, string AlbumFolder)> candidateDirs,
        string expectedFileKey,
        Dictionary<string, HashSet<string>> directoryFileKeysCache)
    {
        if (string.IsNullOrEmpty(expectedFileKey))
        {
            return false;
        }

        foreach (var (artistFolder, albumFolder) in candidateDirs)
        {
            string dir = Path.Combine(destinationFolder, artistFolder, albumFolder);
            if (!directoryFileKeysCache.TryGetValue(dir, out var fileKeys))
            {
                fileKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    if (_fileSystemService.DirectoryExists(dir))
                    {
                        foreach (var file in _fileSystemService.EnumerateFiles(dir))
                        {
                            string ext = Path.GetExtension(file);
                            if (!SupportedAudioExtensions.Contains(ext))
                            {
                                continue;
                            }

                            string key = NormalizeTrackDuplicateKey(file);
                            if (!string.IsNullOrEmpty(key))
                            {
                                fileKeys.Add(key);
                            }
                        }
                    }
                }
                catch
                {
                    // 単一候補の確認失敗時は他候補チェックを継続
                }

                directoryFileKeysCache[dir] = fileKeys;
            }

            if (fileKeys.Contains(expectedFileKey))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 現在の設定から音声フォーマット変換オプションを取得します。
    /// </summary>
    /// <returns>音声フォーマット変換オプション</returns>
    internal AudioTranscodeOptions GetCurrentTranscodeOptions()
    {
        if (_settingsService == null)
        {
            return new AudioTranscodeOptions();
        }

        try
        {
            var settings = _settingsService.LoadSettings();
            return new AudioTranscodeOptions
            {
                ConvertMp4ToM4a = settings.ConvertMp4ToM4a,
                ConvertFlacToMp3 = settings.ConvertFlacToMp3
            };
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error loading transcode settings: {ex.Message}");
            return new AudioTranscodeOptions();
        }
    }

    /// <summary>
    /// 現在の設定から `.lrc` 歌詞ファイル同梱転送オプションを取得します。
    /// </summary>
    /// <returns>種別別 `.lrc` 同梱転送オプション</returns>
    internal LrcTransferOptions GetCurrentLrcTransferOptions()
    {
        if (_settingsService == null)
        {
            return new LrcTransferOptions();
        }

        try
        {
            var settings = _settingsService.LoadSettings();
            return LrcTransferOptions.FromSettings(settings);
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "LRC 同梱転送設定の読み込みに失敗したため、既定値（すべて無効）を使用します。");
            return new LrcTransferOptions();
        }
    }

    private void TryTransferCompanionLrcToMtp(
        IMtpDeviceClient mtpClient,
        string sourceAudioFilePath,
        string destinationAudioPath,
        LrcTransferOptions lrcTransferOptions,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CompanionLrcResolver.TryResolveCompanionLrcPath(
            sourceAudioFilePath,
            lrcTransferOptions,
            _lrcParser,
            out string lrcSourcePath,
            onWarning: (msg, ex) => Logger.Warn(ex, msg)))
        {
            return;
        }

        string lrcDestPath = Path.ChangeExtension(destinationAudioPath, ".lrc");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (mtpClient.FileExists(lrcDestPath))
            {
                mtpClient.DeleteFile(lrcDestPath);
            }

            mtpClient.UploadFile(lrcSourcePath, lrcDestPath);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 同梱 .lrc の転送失敗は音声ファイル本体の転送成功・後続トラックの転送を妨げない
            Logger.Warn(ex, "MTP デバイスへの同梱 LRC 転送に失敗しました: {0} -> {1}", lrcSourcePath, lrcDestPath);
        }
    }

    private void TryTransferCompanionLrcToFileSystem(
        string sourceAudioFilePath,
        string destinationAudioPath,
        LrcTransferOptions lrcTransferOptions,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CompanionLrcResolver.TryResolveCompanionLrcPath(
            sourceAudioFilePath,
            lrcTransferOptions,
            _lrcParser,
            out string lrcSourcePath,
            onWarning: (msg, ex) => Logger.Warn(ex, msg)))
        {
            return;
        }

        string lrcDestPath = Path.ChangeExtension(destinationAudioPath, ".lrc");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            _fileSystemService.CopyFile(lrcSourcePath, lrcDestPath, overwrite: true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 同梱 .lrc の転送失敗は音声ファイル本体の転送成功・後続トラックの転送を妨げない
            Logger.Warn(ex, "ファイルシステムデバイスへの同梱 LRC 転送に失敗しました: {0} -> {1}", lrcSourcePath, lrcDestPath);
        }
    }

    /// <summary>
    /// ファイルシステムデバイスへトラック群を転送します（設定に応じて形式変換・一時ファイル後始末・新規転送トラックへの .lrc 同梱転送・1 曲単位エラー個別ハンドリング・キャンセル対応を実施。重複スキップ時は .lrc も転送しません）。
    /// </summary>
    /// <param name="tracksToTransfer">転送対象トラック一覧</param>
    /// <param name="destinationFolder">転送先ルートフォルダ</param>
    /// <param name="transcodeOptions">音声フォーマット変換オプション</param>
    /// <param name="progress">進捗通知（0〜100）</param>
    /// <param name="lrcTransferOptions">種別別 `.lrc` 歌詞ファイル同梱オプション（省略時は現在の設定から取得）</param>
    /// <param name="detailProgress">詳細進捗通知（件数・ファイル名・処理フェーズ）</param>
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
        var effectiveLrcOptions = lrcTransferOptions ?? GetCurrentLrcTransferOptions();
        var albumsSnapshot = _getAlbums().Select(a => a.Model).ToList();
        var fallbackIdentities = BuildFallbackAlbumIdentitiesIfNeeded(albumsSnapshot);
        var primaryDirOwners = BuildPrimaryDirectoryOwnerMap(albumsSnapshot, fallbackIdentities);
        var destinationMetadataByTrack = BuildTrackDestinationMetadataMap(albumsSnapshot, tracksToTransfer, fallbackIdentities);

        return Task.Run(async () =>
        {
            var directoryFileKeysCache = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var failedItems = new List<TransferFailedItem>();
            int total = tracksToTransfer.Count;
            int processed = 0;
            int successCount = 0;
            int skippedCount = 0;
            bool wasCancelled = false;
            bool wasAbortedByFatalError = false;
            string? fatalErrorMessage = null;

            foreach (var track in tracksToTransfer)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    wasCancelled = true;
                    break;
                }

                string sourceFileName = track.FilePath.FileName;
                string displayTitle = !string.IsNullOrWhiteSpace(track.Title) ? track.Title : sourceFileName;
                int currentDisplayIndex = processed + 1;

                if (string.IsNullOrWhiteSpace(track.FilePath) || !_fileSystemService.FileExists(track.FilePath))
                {
                    Logger.Warn($"転送元ファイルが見つからないためスキップします: {track.FilePath}");
                    failedItems.Add(new TransferFailedItem(displayTitle, sourceFileName, "元の楽曲ファイルが見つかりません。"));
                    processed++;
                    double missingPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                    progress?.Report(missingPercent);
                    detailProgress?.Report(new TransferProgressInfo(processed, total, missingPercent, sourceFileName, "エラー（ファイル不在）"));
                    continue;
                }

                try
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var metadata = destinationMetadataByTrack.TryGetValue(track, out var resolvedMeta)
                        ? resolvedMeta
                        : new TrackDestinationMetadata(null, ResolveEffectiveDestinationArtist(track, representativeArtist: null), track.Album);
                    var candidateDirs = ResolveEffectiveCandidateDirectories(
                        track,
                        metadata.OwnerAlbum,
                        metadata.RepresentativeArtist,
                        metadata.RepresentativeAlbum,
                        primaryDirOwners);
                    var (artist, album) = candidateDirs[0];
                    string targetFileName = _audioTranscodeService.ResolveTargetFileName(track.FilePath, transcodeOptions);
                    string expectedFileKey = NormalizeTrackDuplicateKey(track.FilePath);

                    string targetDir = System.IO.Path.Combine(destinationFolder, artist, album);
                    string destPath = System.IO.Path.Combine(targetDir, targetFileName);

                    // 拡張子違い（変換前後）を含め、新配置または旧配置に同一音声ファイルが既に存在する場合はスキップ（#170 / #398 重複判定整合・.lrc も同梱しない）
                    if (CheckFileSystemTrackAlreadyExists(destinationFolder, candidateDirs, expectedFileKey, directoryFileKeysCache))
                    {
                        skippedCount++;
                        processed++;
                        double skipPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                        progress?.Report(skipPercent);
                        detailProgress?.Report(new TransferProgressInfo(processed, total, skipPercent, targetFileName, "スキップ中..."));
                        continue;
                    }

                    if (!_fileSystemService.DirectoryExists(targetDir))
                    {
                        _fileSystemService.CreateDirectory(targetDir);
                    }

                    double preTrackPercent = total > 0 ? (double)processed / total * 100.0 : 0.0;
                    if (_audioTranscodeService.NeedsTranscode(track.FilePath, transcodeOptions))
                    {
                        string transcodePhase = ResolveTranscodePhaseText(track.FilePath);
                        detailProgress?.Report(new TransferProgressInfo(currentDisplayIndex, total, preTrackPercent, sourceFileName, transcodePhase));
                    }

                    using var prepared = await _audioTranscodeService.PrepareForTransferAsync(track.FilePath, transcodeOptions, cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();

                    detailProgress?.Report(new TransferProgressInfo(currentDisplayIndex, total, preTrackPercent, targetFileName, "コピー中..."));
                    await CopyFileWithCancellationAsync(prepared.OutputFilePath, destPath, cancellationToken).ConfigureAwait(false);

                    if (!string.IsNullOrEmpty(expectedFileKey) && directoryFileKeysCache.TryGetValue(targetDir, out var cachedKeys))
                    {
                        cachedKeys.Add(expectedFileKey);
                    }

                    successCount++;
                    processed++;
                    double donePercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                    progress?.Report(donePercent);
                    detailProgress?.Report(new TransferProgressInfo(processed, total, donePercent, targetFileName, "コピー中..."));

                    TryTransferCompanionLrcToFileSystem(track.FilePath, destPath, effectiveLrcOptions, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    wasCancelled = true;
                    break;
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "ファイルシステムデバイスへのトラック転送に失敗しました: {0}", track.FilePath);
                    failedItems.Add(new TransferFailedItem(displayTitle, sourceFileName, ex.Message));
                    processed++;
                    double errPercent = total > 0 ? (double)processed / total * 100.0 : 100.0;
                    progress?.Report(errPercent);
                    detailProgress?.Report(new TransferProgressInfo(processed, total, errPercent, sourceFileName, "エラー"));

                    if (IsFatalFileSystemTransferException(destinationFolder, ex))
                    {
                        wasAbortedByFatalError = true;
                        fatalErrorMessage = $"転送先ドライブまたはフォルダにアクセスできなくなったため転送を中断しました: {ex.Message}";
                        break;
                    }
                }
            }

            return new TransferResultSummary(
                successCount: successCount,
                skippedCount: skippedCount,
                failedItems: failedItems,
                wasCancelled: wasCancelled,
                wasAbortedByFatalError: wasAbortedByFatalError,
                fatalErrorMessage: fatalErrorMessage);
        });
    }

    private async Task CopyFileWithCancellationAsync(
        string sourcePath,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        const int COPY_BUFFER_SIZE = 64 * 1024;
        var buffer = new byte[COPY_BUFFER_SIZE];
        bool destCreated = false;
        bool completed = false;

        try
        {
            await using var sourceStream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, COPY_BUFFER_SIZE, useAsync: true);
            await using var destStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, COPY_BUFFER_SIZE, useAsync: true);
            destCreated = true;

            int bytesRead;
            while ((bytesRead = await sourceStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await destStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
            }

            await destStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            completed = true;
        }
        finally
        {
            if (!completed && destCreated)
            {
                TryDeleteFileQuietly(destinationPath);
            }
        }
    }

    private void TryDeleteFileQuietly(string filePath)
    {
        try
        {
            if (_fileSystemService.FileExists(filePath))
            {
                _fileSystemService.DeleteFile(filePath);
            }
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "不完全な転送ファイルのクリーンアップに失敗しました: {0}", filePath);
        }
    }

    private static void TryCleanupIncompleteMtpFile(IMtpDeviceClient mtpClient, string destPath)
    {
        try
        {
            if (mtpClient.IsConnected && mtpClient.FileExists(destPath))
            {
                mtpClient.DeleteFile(destPath);
            }
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "MTP 不完全ファイルのクリーンアップに失敗しました: {0}", destPath);
        }
    }

    private static bool IsFatalMtpTransferException(IMtpDeviceClient mtpClient, Exception ex)
    {
        return !mtpClient.IsConnected || ex is System.Runtime.InteropServices.COMException;
    }

    private bool IsFatalFileSystemTransferException(string destinationFolder, Exception ex)
    {
        return ex is DriveNotFoundException || !_fileSystemService.DirectoryExists(destinationFolder);
    }

    private static string ResolveTranscodePhaseText(string? sourceFilePath)
    {
        string ext = Path.GetExtension(sourceFilePath ?? string.Empty);
        if (ext.Equals(".flac", StringComparison.OrdinalIgnoreCase))
        {
            return "変換中 (FLAC → MP3)...";
        }

        if (ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            return "変換中 (MP4 → M4A)...";
        }

        return "変換中...";
    }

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
    /// 選択中のアルバム・トラックから未転送（IsOnDevice == false）の転送対象トラック一覧を重複なく収集します。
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
            resolveMtpClient: _resolveMtpClient,
            dialogService: _dialogService,
            toastService: _toastService,
            fileSystemService: _fileSystemService);
        var dialog = new DeviceManagerDialog(dialogViewModel, _dialogService);
        var mainWindow = System.Windows.Application.Current?.MainWindow;
        if (mainWindow != null && mainWindow.IsVisible)
        {
            dialog.Owner = mainWindow;
        }

        dialog.ShowDialog();

        // 逆転送中に「中止して閉じる」を実行した直後は、バックグラウンドの MTP DownloadFile 等が
        // 完了・後始末を終えるまで待ってから同一デバイスへの再走査・空き容量更新を行う（UI スレッドは非ブロック）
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
        // デバイス管理ダイアログを閉じた後、ディレクトリ表示・重複状態・空き容量を最新化する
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
    /// 選択中デバイスから既定の MTP クライアントアダプターを解決します
    /// </summary>
    /// <param name="device">対象デバイス情報</param>
    /// <returns>MTP クライアント（非 MTP デバイス時は null）</returns>
    internal static IMtpDeviceClient? DefaultResolveMtpClient(MainViewModel.DeviceViewModel device)
        => device.MtpDevice != null ? new MediaDeviceClientAdapter(device.MtpDevice) : null;

    /// <summary>
    /// 転送対象トラック群・変換設定・接続機器の空き容量情報から、転送前確認・警告ダイアログ用の事前チェック結果を構築します。
    /// </summary>
    /// <param name="tracksToTransfer">転送対象の未転送トラック一覧</param>
    /// <param name="transcodeOptions">適用される音声フォーマット変換オプション</param>
    /// <returns>事前チェック結果</returns>
    internal TransferConfirmationRequest BuildTransferConfirmationRequest(
        IReadOnlyList<Track> tracksToTransfer,
        AudioTranscodeOptions transcodeOptions)
    {
        ArgumentNullException.ThrowIfNull(tracksToTransfer);
        ArgumentNullException.ThrowIfNull(transcodeOptions);

        long requiredBytes = 0L;
        int mp4ToM4aCount = 0;
        int flacToMp3Count = 0;
        int copyOnlyCount = 0;

        foreach (var track in tracksToTransfer)
        {
            string filePath = track.FilePath.Value;
            requiredBytes += GetCachedFileSizeBytes(filePath);

            string ext = Path.GetExtension(filePath);
            if (transcodeOptions.ConvertMp4ToM4a && ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                mp4ToM4aCount++;
            }
            else if (transcodeOptions.ConvertFlacToMp3 && ext.Equals(".flac", StringComparison.OrdinalIgnoreCase))
            {
                flacToMp3Count++;
            }
            else
            {
                copyOnlyCount++;
            }
        }

        bool hasStorageInfo = SelectedDevice?.HasStorageInfo == true;
        long freeSpaceBytes = hasStorageInfo ? SelectedDevice!.FreeSpaceBytes : 0L;

        return new TransferConfirmationRequest(
            totalTrackCount: tracksToTransfer.Count,
            requiredBytes: requiredBytes,
            hasStorageInfo: hasStorageInfo,
            freeSpaceBytes: freeSpaceBytes,
            mp4ToM4aCount: mp4ToM4aCount,
            flacToMp3Count: flacToMp3Count,
            copyOnlyCount: copyOnlyCount);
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
    /// 失敗・スキップ 0 件かつキャンセル／致命的エラー中断なしの完全成功時はトースト通知のみで完了とし、false を返します。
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
        /// <returns>存在する場合はtrue</returns>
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
        /// <returns>存在する場合はtrue</returns>
        bool FileExists(string path);

        /// <summary>
        /// デバイス上の指定ファイルを削除します。
        /// </summary>
        /// <param name="path">削除対象デバイスファイルパス</param>
        void DeleteFile(string path);

        /// <summary>
        /// ローカルファイルをデバイスへアップロードします。
        /// </summary>
        /// <param name="sourceFilePath">転送元ローカルファイルパス</param>
        /// <param name="destinationFilePath">転送先デバイスファイルパス</param>
        void UploadFile(string sourceFilePath, string destinationFilePath);

        /// <summary>
        /// デバイス上の指定ファイルを出力ストリームへダウンロードします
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

        public void UploadFile(string sourceFilePath, string destinationFilePath) => _device.UploadFile(sourceFilePath, destinationFilePath);

        public void DownloadFile(string sourceFilePath, Stream outputStream) => _device.DownloadFile(sourceFilePath, outputStream);
    }

    private sealed class PassthroughAudioTranscodeService : IAudioTranscodeService
    {
        public static readonly PassthroughAudioTranscodeService Instance = new();

        public bool NeedsTranscode(string sourceFilePath, AudioTranscodeOptions options) => false;

        public string ResolveTargetFileName(string sourceFilePath, AudioTranscodeOptions options)
            => Path.GetFileName(sourceFilePath ?? string.Empty);

        public Task<TranscodedAudioResult> PrepareForTransferAsync(
            string sourceFilePath,
            AudioTranscodeOptions options,
            CancellationToken cancellationToken = default)
            => Task.FromResult(TranscodedAudioResult.Passthrough(sourceFilePath));
    }
}
