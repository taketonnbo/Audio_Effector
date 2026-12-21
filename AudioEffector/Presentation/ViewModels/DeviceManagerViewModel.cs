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
using AudioEffector.Domain.Entities.DataTransfer;
using AudioEffector.Presentation.Collections;
using AudioEffector.Presentation.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;

namespace AudioEffector.Presentation.ViewModels;

/// <summary>
/// 外部デバイスの楽曲・アルバム管理（一覧表示・削除・PC への逆転送インポート）を行うViewModel。
/// 業務処理は <see cref="DataTransferApplicationService"/> へ委譲します。
/// </summary>
public class DeviceManagerViewModel : ViewModelBase, IDisposable
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();
    private readonly DataTransferApplicationService _dataTransferService;
    private readonly ISettingsService? _settingsService;
    private readonly Action<string>? _onLibraryRefreshRequested;
    private readonly Func<MainViewModel.DeviceViewModel, DeviceBrowserViewModel.IMtpDeviceClient?>? _customResolveMtpClient;
    private readonly Func<string?, string?> _selectDestinationFolder;
    private readonly Action<TransferResultSummary> _showImportResult;
    private readonly IDialogService _dialogService;
    private readonly IToastService? _toastService;
    private readonly IFileSystemService _fileSystemService;
    private readonly ExplicitImportRelayCommand _cancelImportCommand;
    private readonly object _trackLoadSync = new();
    private readonly Dictionary<DeviceAlbumItemViewModel, Task> _inFlightTrackLoads = new();
    private MainViewModel.DeviceViewModel _currentDevice;
    private string _basePath;
    private List<Album> _pcAlbums;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _importCts;
    private Task? _activeImportTask;
    private volatile bool _isPreparingImport;
    private volatile bool _isDisposed;
    private volatile bool _suppressImportResultNotification;

    /// <summary>
    /// デバイス内のアルバム一覧を取得または設定します
    /// </summary>
    public BulkObservableCollection<DeviceAlbumItemViewModel> DeviceAlbums { get; set; } = new BulkObservableCollection<DeviceAlbumItemViewModel>();

    private bool _isLoading;

    /// <summary>
    /// アルバム読み込み中かどうかを示す値を取得または設定します
    /// </summary>
    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            _isLoading = value;
            OnPropertyChanged();
        }
    }

    private bool _isImporting;

    /// <summary>
    /// 接続機器から PC への逆転送（インポート）を実行中かどうかを取得または設定します
    /// </summary>
    public bool IsImporting
    {
        get => _isImporting;
        set
        {
            if (SetProperty(ref _isImporting, value))
            {
                NotifyImportCommandStateChanged();
            }
        }
    }

    private double _importProgress;

    /// <summary>
    /// 逆転送（インポート）の進捗率（0〜100）を取得または設定します
    /// </summary>
    public double ImportProgress
    {
        get => _importProgress;
        set
        {
            if (SetProperty(ref _importProgress, value))
            {
                OnPropertyChanged(nameof(ImportProgressCountText));
            }
        }
    }

    private int _importCurrentCount;

    /// <summary>
    /// 逆転送処理中または完了済みの曲数を取得します
    /// </summary>
    public int ImportCurrentCount
    {
        get => _importCurrentCount;
        private set
        {
            if (SetProperty(ref _importCurrentCount, value))
            {
                OnPropertyChanged(nameof(ImportProgressCountText));
            }
        }
    }

    private int _importTotalCount;

    /// <summary>
    /// 逆転送対象の総曲数を取得します
    /// </summary>
    public int ImportTotalCount
    {
        get => _importTotalCount;
        private set
        {
            if (SetProperty(ref _importTotalCount, value))
            {
                OnPropertyChanged(nameof(ImportProgressCountText));
            }
        }
    }

    private string _currentImportFileName = string.Empty;

    /// <summary>
    /// 現在逆転送処理中のファイル名を取得します
    /// </summary>
    public string CurrentImportFileName
    {
        get => _currentImportFileName;
        private set => SetProperty(ref _currentImportFileName, value);
    }

    private string _importPhaseText = string.Empty;

    /// <summary>
    /// 現在の逆転送フェーズテキストを取得します
    /// </summary>
    public string ImportPhaseText
    {
        get => _importPhaseText;
        private set => SetProperty(ref _importPhaseText, value);
    }

    private bool _isCancellingImport;

    /// <summary>
    /// 逆転送キャンセル処理中かどうかを取得します（二重押下防止用）
    /// </summary>
    public bool IsCancellingImport
    {
        get => _isCancellingImport;
        internal set
        {
            if (SetProperty(ref _isCancellingImport, value))
            {
                NotifyImportCommandStateChanged();
            }
        }
    }

    /// <summary>
    /// 逆転送の件数およびパーセント表示文字列を取得します
    /// </summary>
    public string ImportProgressCountText => ImportTotalCount > 0
        ? $"{ImportCurrentCount} / {ImportTotalCount} 曲 ({ImportProgress:0}%)"
        : $"{ImportProgress:0}%";

    /// <summary>
    /// トラック削除コマンドを取得します
    /// </summary>
    public ICommand DeleteTrackCommand { get; }

    /// <summary>
    /// アルバム削除コマンドを取得します
    /// </summary>
    public ICommand DeleteAlbumCommand { get; }

    /// <summary>
    /// アルバム単位で PC へ取り込む（逆転送）コマンドを取得します
    /// </summary>
    public ICommand ImportAlbumCommand { get; }

    /// <summary>
    /// 曲単位で PC へ取り込む（逆転送）コマンドを取得します
    /// </summary>
    public ICommand ImportTrackCommand { get; }

    /// <summary>
    /// 実行中の逆転送（インポート）を安全に中止するコマンドを取得します
    /// </summary>
    public ICommand CancelImportCommand { get; }

    /// <summary>
    /// コンストラクタで開始された初回アルバム読み込みタスクを取得します
    /// </summary>
    internal Task InitialLoadTask { get; }

    /// <summary>
    /// 現在実行中の逆転送バックグラウンドタスクを取得します（未実行時は null）
    /// </summary>
    internal Task? ActiveImportTask => Volatile.Read(ref _activeImportTask);

    /// <summary>
    /// デバイス情報、ベースパス、PC側アルバム一覧を指定してインスタンスを初期化します
    /// </summary>
    /// <param name="device">対象の外部デバイス情報</param>
    /// <param name="basePath">同期ベースパス</param>
    /// <param name="pcAlbums">PC側のアルバム一覧</param>
    /// <param name="settingsService">アプリケーション設定サービス（既定保存先・ライブラリフォルダ参照用）</param>
    /// <param name="onLibraryRefreshRequested">ライブラリフォルダ配下へ取り込み完了した際に再スキャンを要求するコールバック</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス（任意）</param>
    /// <param name="dataTransferService">データ転送アプリケーションサービス（任意）</param>
    public DeviceManagerViewModel(
        MainViewModel.DeviceViewModel device,
        string basePath,
        List<Album> pcAlbums,
        ISettingsService? settingsService = null,
        Action<string>? onLibraryRefreshRequested = null,
        IDialogService? dialogService = null,
        IToastService? toastService = null,
        IFileSystemService? fileSystemService = null,
        DataTransferApplicationService? dataTransferService = null)
        : this(
            device,
            basePath,
            pcAlbums,
            settingsService,
            onLibraryRefreshRequested,
            resolveMtpClient: null,
            selectDestinationFolder: null,
            showImportResult: null,
            dialogService: dialogService,
            toastService: toastService,
            fileSystemService: fileSystemService,
            dataTransferService: dataTransferService)
    {
    }

    /// <summary>
    /// テスト差し替え用の MTP クライアント・フォルダ選択・結果通知デリゲートを含む内部コンストラクタ
    /// </summary>
    /// <param name="device">対象の外部デバイス情報</param>
    /// <param name="basePath">同期ベースパス</param>
    /// <param name="pcAlbums">PC側のアルバム一覧</param>
    /// <param name="settingsService">アプリケーション設定サービス</param>
    /// <param name="onLibraryRefreshRequested">PC ライブラリ再スキャン要求コールバック</param>
    /// <param name="resolveMtpClient">MTP クライアント解決関数</param>
    /// <param name="selectDestinationFolder">保存先フォルダ選択関数</param>
    /// <param name="showImportResult">逆転送結果サマリ表示関数</param>
    /// <param name="dialogService">共通カスタムダイアログサービス（任意）</param>
    /// <param name="toastService">トースト通知サービス（任意）</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス（任意）</param>
    /// <param name="dataTransferService">データ転送アプリケーションサービス（任意）</param>
    internal DeviceManagerViewModel(
        MainViewModel.DeviceViewModel device,
        string basePath,
        List<Album> pcAlbums,
        ISettingsService? settingsService,
        Action<string>? onLibraryRefreshRequested,
        Func<MainViewModel.DeviceViewModel, DeviceBrowserViewModel.IMtpDeviceClient?>? resolveMtpClient,
        Func<string?, string?>? selectDestinationFolder = null,
        Action<TransferResultSummary>? showImportResult = null,
        IDialogService? dialogService = null,
        IToastService? toastService = null,
        IFileSystemService? fileSystemService = null,
        DataTransferApplicationService? dataTransferService = null)
    {
        _currentDevice = device;
        _basePath = basePath;
        _pcAlbums = pcAlbums;
        _settingsService = settingsService ?? App.ServiceProvider?.GetService<ISettingsService>();
        _onLibraryRefreshRequested = onLibraryRefreshRequested;
        _customResolveMtpClient = resolveMtpClient;
        _selectDestinationFolder = selectDestinationFolder ?? DefaultSelectDestinationFolder;
        _showImportResult = showImportResult ?? DefaultShowImportResult;
        _dialogService = dialogService
            ?? App.ServiceProvider?.GetService<IDialogService>()
            ?? new DialogService();
        _toastService = toastService ?? App.ServiceProvider?.GetService<IToastService>();
        _fileSystemService = fileSystemService
            ?? App.ServiceProvider?.GetService<IFileSystemService>()
            ?? DefaultFileSystemService.Instance;
        _dataTransferService = dataTransferService
            ?? App.ServiceProvider?.GetService<DataTransferApplicationService>()
            ?? throw new ArgumentNullException(
                nameof(dataTransferService),
                "DataTransferApplicationService は必須です。DI コンテナまたはコンストラクタ引数から注入してください。");

        DeleteTrackCommand = new RelayCommand(ExecuteDeleteTrack, _ => !IsImporting && !_isPreparingImport);
        DeleteAlbumCommand = new RelayCommand(ExecuteDeleteAlbum, _ => !IsImporting && !_isPreparingImport);
        ImportAlbumCommand = new RelayCommand(ExecuteImportAlbum, _ => !IsImporting && !_isPreparingImport);
        ImportTrackCommand = new RelayCommand(ExecuteImportTrack, _ => !IsImporting && !_isPreparingImport);
        _cancelImportCommand = new ExplicitImportRelayCommand(() => CancelImport(), () => IsImporting && !IsCancellingImport);
        CancelImportCommand = _cancelImportCommand;

        InitialLoadTask = LoadAlbumsAsync();
    }

    /// <summary>
    /// 接続デバイスからディレクトリ階層のみを軽量スキャンし、アルバム概要一覧を一括反映します。
    /// 各アルバムの収録楽曲は展開時または未展開インポート直前にオンデマンド取得されます。
    /// </summary>
    /// <returns>読み込み完了を表すタスク</returns>
    internal async Task LoadAlbumsAsync()
    {
        if (_currentDevice == null || _isDisposed) return;

        var loadCts = ResetLoadCancellationTokenSource();
        CancellationToken loadToken = loadCts.Token;

        IsLoading = true;
        DeviceAlbums.Clear();

        IReadOnlyList<DeviceAlbum> loadedAlbums = Array.Empty<DeviceAlbum>();

        try
        {
            Logger.Info($"LoadAlbumsAsync started. DeviceType: {_currentDevice.Type}, BasePath: {_basePath}");
            string? targetPath = ResolveScanTargetPath();

            if (!string.IsNullOrEmpty(targetPath))
            {
                var client = DeviceStorageClientBridge.ResolveClient(_dataTransferService, _currentDevice, _customResolveMtpClient, _fileSystemService);
                if (client != null)
                {
                    loadedAlbums = await _dataTransferService.ScanDeviceAlbumSummariesAsync(
                        client,
                        targetPath,
                        loadToken);
                }
            }
            else
            {
                Logger.Warn("Device not fully connected or recognized.");
            }
        }
        catch (OperationCanceledException)
        {
            if (!_isDisposed)
            {
                IsLoading = false;
            }

            return;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "デバイス内のアルバム読み込みに失敗しました。device={DeviceName}, basePath={BasePath}, hresult=0x{HResult:X8}", _currentDevice.Name, _basePath, ex.HResult);
            if (!_isDisposed)
            {
                bool isMtp = _currentDevice.Type == MainViewModel.DeviceType.MTP;
                string message = DeviceTransferErrorMessageResolver.ResolveErrorMessage(
                    ex,
                    "デバイス内のアルバム読み込みに失敗しました",
                    isMtpDevice: isMtp);
                _dialogService.ShowError(message, "読み込みエラー", ex.ToString());
            }
        }

        if (_isDisposed || loadToken.IsCancellationRequested)
        {
            if (!_isDisposed)
            {
                IsLoading = false;
            }

            return;
        }

        var albumViewModels = loadedAlbums
            .Select(album => new DeviceAlbumItemViewModel(album, EnsureAlbumTracksLoadedAsync))
            .ToList();
        DeviceAlbums.ReplaceAll(albumViewModels);

        IsLoading = false;
    }

    /// <summary>
    /// 指定されたアルバム ViewModel の収録楽曲が未読み込みであればオンデマンド取得します。
    /// 既に読み込み済みの場合はキャッシュを再利用し、同一アルバムへの同時読み込み要求は単一タスクへ統合します。
    /// </summary>
    /// <param name="albumItem">読み込み対象のアルバム ViewModel</param>
    /// <returns>読み込み完了を表すタスク</returns>
    internal Task EnsureAlbumTracksLoadedAsync(DeviceAlbumItemViewModel albumItem)
    {
        if (albumItem == null || albumItem.IsTracksLoaded || _isDisposed)
        {
            return Task.CompletedTask;
        }

        TaskCompletionSource<object?>? newLoadTcs = null;
        Task sharedTask;
        lock (_trackLoadSync)
        {
            if (albumItem.IsTracksLoaded || _isDisposed)
            {
                return Task.CompletedTask;
            }

            if (_inFlightTrackLoads.TryGetValue(albumItem, out var existingTask))
            {
                return existingTask;
            }

            newLoadTcs = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            sharedTask = newLoadTcs.Task;
            _inFlightTrackLoads[albumItem] = sharedTask;
        }

        _ = LoadAlbumTracksCoreAsync(albumItem, newLoadTcs);
        return sharedTask;
    }

    private async Task LoadAlbumTracksCoreAsync(DeviceAlbumItemViewModel albumItem, TaskCompletionSource<object?> completionSource)
    {
        CancellationToken loadToken = GetCurrentLoadToken();
        if (_isDisposed || loadToken.IsCancellationRequested)
        {
            RemoveInFlightTrackLoad(albumItem, completionSource.Task);
            completionSource.TrySetResult(null);
            return;
        }

        RunOnUiThread(() => albumItem.IsTracksLoading = true);

        try
        {
            var client = DeviceStorageClientBridge.ResolveClient(_dataTransferService, _currentDevice, _customResolveMtpClient, _fileSystemService);
            if (client != null)
            {
                await _dataTransferService.LoadDeviceAlbumTracksAsync(
                    client,
                    albumItem.Model,
                    _pcAlbums,
                    loadToken);

                if (!_isDisposed && !loadToken.IsCancellationRequested)
                {
                    RunOnUiThread(() => albumItem.SyncFromModel());
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ShowAlbumTracksLoadError(albumItem.Title, ex, "アルバムの収録楽曲読み込みに失敗しました");
        }
        finally
        {
            RemoveInFlightTrackLoad(albumItem, completionSource.Task);

            if (!_isDisposed)
            {
                RunOnUiThread(() => albumItem.IsTracksLoading = false);
            }

            completionSource.TrySetResult(null);
        }
    }

    private void ShowAlbumTracksLoadError(string albumTitle, Exception ex, string logPrefix)
    {
        Logger.Warn(
            ex,
            "{LogPrefix}。device={DeviceName}, album={AlbumTitle}, hresult=0x{HResult:X8}",
            logPrefix,
            _currentDevice.Name,
            albumTitle,
            ex.HResult);

        if (!_isDisposed)
        {
            bool isMtp = _currentDevice.Type == MainViewModel.DeviceType.MTP;
            string message = DeviceTransferErrorMessageResolver.ResolveErrorMessage(
                ex,
                $"アルバム '{albumTitle}' の楽曲読み込みに失敗しました",
                isMtpDevice: isMtp);
            _dialogService.ShowError(message, "読み込みエラー", ex.ToString());
        }
    }

    private void RemoveInFlightTrackLoad(DeviceAlbumItemViewModel albumItem, Task expectedTask)
    {
        lock (_trackLoadSync)
        {
            if (_inFlightTrackLoads.TryGetValue(albumItem, out var current) && ReferenceEquals(current, expectedTask))
            {
                _inFlightTrackLoads.Remove(albumItem);
            }
        }
    }

    private CancellationToken GetCurrentLoadToken()
    {
        if (_isDisposed)
        {
            return new CancellationToken(canceled: true);
        }

        var loadCts = Volatile.Read(ref _loadCts);
        if (loadCts == null)
        {
            return CancellationToken.None;
        }

        try
        {
            return loadCts.Token;
        }
        catch (ObjectDisposedException)
        {
            return new CancellationToken(canceled: true);
        }
    }

    private CancellationTokenSource ResetLoadCancellationTokenSource()
    {
        lock (_trackLoadSync)
        {
            _inFlightTrackLoads.Clear();
        }

        var nextCts = new CancellationTokenSource();
        var previousCts = Interlocked.Exchange(ref _loadCts, nextCts);
        if (previousCts != null)
        {
            try { previousCts.Cancel(); } catch (ObjectDisposedException) { }
            previousCts.Dispose();
        }

        return nextCts;
    }

    private string? ResolveScanTargetPath()
    {
        if (_currentDevice == null)
        {
            return null;
        }

        if (_currentDevice.Type == MainViewModel.DeviceType.FileSystem && _currentDevice.Drive != null)
        {
            return string.IsNullOrEmpty(_basePath) ? _currentDevice.Drive.RootDirectory.FullName : _basePath;
        }

        if (_currentDevice.Type == MainViewModel.DeviceType.FileSystem && !string.IsNullOrWhiteSpace(_basePath))
        {
            return _basePath;
        }

        if (_currentDevice.Type == MainViewModel.DeviceType.MTP
            && ((_currentDevice.MtpDevice != null && _currentDevice.MtpDevice.IsConnected) || _customResolveMtpClient != null))
        {
            return string.IsNullOrEmpty(_basePath) ? @"\" : _basePath;
        }

        return null;
    }

    private string? ResolveDeviceRootPath()
    {
        if (_currentDevice == null)
        {
            return !string.IsNullOrWhiteSpace(_basePath) ? _basePath : null;
        }

        if (!string.IsNullOrWhiteSpace(_currentDevice.RootPath))
        {
            return _currentDevice.RootPath;
        }

        if (_currentDevice.Type == MainViewModel.DeviceType.FileSystem && _currentDevice.Drive != null)
        {
            return _currentDevice.Drive.RootDirectory.FullName;
        }

        if (_currentDevice.Type == MainViewModel.DeviceType.MTP)
        {
            return @"\";
        }

        return !string.IsNullOrWhiteSpace(_basePath) ? _basePath : null;
    }

    private async void ExecuteDeleteTrack(object? parameter)
    {
        await ExecuteDeleteTrackAsync(parameter);
    }

    /// <summary>
    /// 指定されたデバイストラックを確認のうえ削除します
    /// </summary>
    /// <param name="parameter">削除対象の <see cref="DeviceTrackItemViewModel"/> または <see cref="DeviceTrack"/></param>
    /// <returns>削除処理の完了を表すタスク</returns>
    internal async Task ExecuteDeleteTrackAsync(object? parameter)
    {
        var trackItem = parameter as DeviceTrackItemViewModel;
        var track = trackItem?.Model ?? parameter as DeviceTrack;
        if (track == null)
        {
            return;
        }

        bool confirmed = _dialogService.ShowConfirmation(
            $"'{track.Title}' をデバイスから削除しますか？\nこの操作は元に戻せません。",
            "トラック削除の確認",
            DialogIcon.Warning,
            DialogButtons.YesNo,
            isDestructive: true);
        if (!confirmed)
        {
            return;
        }

        IsLoading = true;
        bool deleteSuccess = false;
        try
        {
            var client = DeviceStorageClientBridge.ResolveClient(_dataTransferService, _currentDevice, _customResolveMtpClient, _fileSystemService);
            if (client != null)
            {
                await _dataTransferService.DeleteDeviceContentAsync(
                    new DeviceContentDeleteRequest(
                        DeviceClient: client,
                        DeviceFilePath: track.Path,
                        DeviceRootPath: ResolveDeviceRootPath()));
            }

            deleteSuccess = true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "デバイス内ファイルの削除に失敗しました。device={DeviceName}, path={TrackPath}, hresult=0x{HResult:X8}", _currentDevice.Name, track.Path, ex.HResult);
            bool isMtp = _currentDevice.Type == MainViewModel.DeviceType.MTP;
            string message = DeviceTransferErrorMessageResolver.ResolveErrorMessage(
                ex,
                "ファイルの削除に失敗しました",
                isMtpDevice: isMtp);
            _dialogService.ShowError(message, "削除エラー", ex.ToString());
        }

        if (deleteSuccess)
        {
            foreach (var album in DeviceAlbums)
            {
                var targetTrackItem = trackItem != null && album.Tracks.Contains(trackItem)
                    ? trackItem
                    : album.Tracks.FirstOrDefault(t => t.Model.Equals(track));
                if (targetTrackItem != null && album.RemoveTrack(targetTrackItem))
                {
                    if (album.Tracks.Count == 0)
                    {
                        await ExecuteDeleteAlbum(album, skipConfirm: true);
                    }
                    break;
                }
            }
        }

        IsLoading = false;
    }

    private async void ExecuteDeleteAlbum(object? parameter)
    {
        await ExecuteDeleteAlbum(parameter, false);
    }

    /// <summary>
    /// 指定されたデバイスアルバムを確認のうえ削除します。
    /// </summary>
    /// <param name="parameter">削除対象の <see cref="DeviceAlbumItemViewModel"/> または <see cref="DeviceAlbum"/></param>
    /// <param name="skipConfirm">確認ダイアログを省略するかどうか</param>
    /// <returns>削除処理の完了を表すタスク</returns>
    internal async Task ExecuteDeleteAlbum(object? parameter, bool skipConfirm)
    {
        var albumItem = parameter as DeviceAlbumItemViewModel;
        var album = albumItem?.Model ?? parameter as DeviceAlbum;
        if (album == null)
        {
            return;
        }

        if (!skipConfirm)
        {
            bool confirmed = _dialogService.ShowConfirmation(
                $"アルバム '{album.Title}' 内のすべてのファイルをデバイスから削除しますか？\nこの操作は元に戻せません。",
                "アルバム削除の確認",
                DialogIcon.Warning,
                DialogButtons.YesNo,
                isDestructive: true);
            if (!confirmed) return;
        }

        IsLoading = true;
        bool deleteSuccess = false;
        try
        {
            var client = DeviceStorageClientBridge.ResolveClient(_dataTransferService, _currentDevice, _customResolveMtpClient, _fileSystemService);
            if (client != null)
            {
                await _dataTransferService.DeleteDeviceContentAsync(
                    new DeviceContentDeleteRequest(
                        DeviceClient: client,
                        Album: album,
                        DeviceRootPath: ResolveDeviceRootPath()));
            }

            deleteSuccess = true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "デバイス内アルバムの削除に失敗しました。device={DeviceName}, album={AlbumTitle}, hresult=0x{HResult:X8}", _currentDevice.Name, album.Title, ex.HResult);
            bool isMtp = _currentDevice.Type == MainViewModel.DeviceType.MTP;
            string message = DeviceTransferErrorMessageResolver.ResolveErrorMessage(
                ex,
                "アルバムの削除に失敗しました",
                isMtpDevice: isMtp);
            _dialogService.ShowError(message, "削除エラー", ex.ToString());
        }

        if (deleteSuccess)
        {
            var targetAlbumItem = albumItem ?? DeviceAlbums.FirstOrDefault(a => a.Model.Equals(album));
            if (targetAlbumItem != null)
            {
                DeviceAlbums.Remove(targetAlbumItem);
            }
        }

        IsLoading = false;
    }

    /// <summary>
    /// 進行中の逆転送（インポート）処理を安全にキャンセル要求します
    /// </summary>
    /// <param name="suppressResultDialog">ダイアログ終了時など完了後の結果サマリ通知・再スキャンを抑止する場合は true</param>
    public void CancelImport(bool suppressResultDialog = false)
    {
        if (suppressResultDialog)
        {
            _suppressImportResultNotification = true;
        }

        var cts = Volatile.Read(ref _importCts);
        if (cts == null || !IsImporting)
        {
            return;
        }

        if (!IsCancellingImport)
        {
            IsCancellingImport = true;
            ImportPhaseText = "キャンセル中...";
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// 進行中の逆転送をキャンセルし、保持しているリソースを解放します
    /// </summary>
    public void Dispose()
    {
        _isDisposed = true;
        _suppressImportResultNotification = true;

        var loadCts = Interlocked.Exchange(ref _loadCts, null);
        if (loadCts != null)
        {
            try { loadCts.Cancel(); } catch (ObjectDisposedException) { }
            loadCts.Dispose();
        }

        var cts = Interlocked.Exchange(ref _importCts, null);
        if (cts != null)
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
            cts.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    private async void ExecuteImportAlbum(object? parameter)
    {
        if (parameter is DeviceAlbumItemViewModel albumItem)
        {
            await ImportAlbumAsync(albumItem.Model);
        }
        else if (parameter is DeviceAlbum album)
        {
            await ImportAlbumAsync(album);
        }
    }

    private async void ExecuteImportTrack(object? parameter)
    {
        if (parameter is DeviceTrackItemViewModel trackItem)
        {
            await ImportTrackAsync(trackItem.Model);
        }
        else if (parameter is DeviceTrack track)
        {
            await ImportTrackAsync(track);
        }
    }

    /// <summary>
    /// 指定されたデバイスアルバム内の全楽曲を PC の指定フォルダへ逆転送（インポート）します
    /// </summary>
    /// <param name="album">取り込み対象のデバイスアルバム</param>
    /// <returns>逆転送結果サマリ（キャンセル・未実行時は null）</returns>
    internal async Task<TransferResultSummary?> ImportAlbumAsync(DeviceAlbum album)
    {
        if (album == null || IsImporting || IsLoading || _isPreparingImport || _isDisposed)
        {
            return null;
        }

        if (!album.AreTracksLoaded)
        {
            _isPreparingImport = true;
            NotifyImportCommandStateChanged();
            try
            {
                var albumItem = DeviceAlbums.FirstOrDefault(a => a.Model.Equals(album));
                if (albumItem != null)
                {
                    await EnsureAlbumTracksLoadedAsync(albumItem);
                }
                else
                {
                    var client = DeviceStorageClientBridge.ResolveClient(_dataTransferService, _currentDevice, _customResolveMtpClient, _fileSystemService);
                    if (client != null)
                    {
                        CancellationToken loadToken = GetCurrentLoadToken();
                        await _dataTransferService.LoadDeviceAlbumTracksAsync(client, album, _pcAlbums, loadToken);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                ShowAlbumTracksLoadError(album.Title, ex, "逆転送前のオンデマンド楽曲読み込みに失敗しました");
                return null;
            }
            finally
            {
                _isPreparingImport = false;
                NotifyImportCommandStateChanged();
            }
        }

        if (_isDisposed || album.Tracks.Count == 0)
        {
            return null;
        }

        var items = album.Tracks.Select(t => (Album: album, Track: t)).ToList();
        return await ExecuteImportItemsAsync(items);
    }

    /// <summary>
    /// 指定されたデバイストラック 1 曲を PC の指定フォルダへ逆転送（インポート）します
    /// </summary>
    /// <param name="track">取り込み対象のデバイストラック</param>
    /// <returns>逆転送結果サマリ（キャンセル・未実行時は null）</returns>
    internal async Task<TransferResultSummary?> ImportTrackAsync(DeviceTrack track)
    {
        if (track == null || IsImporting || IsLoading || _isPreparingImport || _isDisposed)
        {
            return null;
        }

        var ownerAlbum = DeviceAlbums.FirstOrDefault(a => a.Tracks.Any(t => t.Model.Equals(track)))?.Model;
        string albumDir = DevicePathHelper.GetParentDirectory(track.Path);
        string artistDir = DevicePathHelper.GetParentDirectory(albumDir);
        var fallbackAlbum = ownerAlbum ?? new DeviceAlbum(
            title: !string.IsNullOrWhiteSpace(track.Album) ? track.Album : Path.GetFileName(albumDir),
            artist: !string.IsNullOrWhiteSpace(track.Artist) ? track.Artist : Path.GetFileName(artistDir),
            path: albumDir);

        return await ExecuteImportItemsAsync(new[] { (Album: fallbackAlbum, Track: track) });
    }

    private async Task<TransferResultSummary?> ExecuteImportItemsAsync(IReadOnlyList<(DeviceAlbum Album, DeviceTrack Track)> items)
    {
        if (items.Count == 0 || _currentDevice == null || IsImporting)
        {
            return null;
        }

        string? initialFolder = DevicePathHelper.ResolveDefaultImportDirectory(_settingsService, _fileSystemService);
        string? destinationRoot = _selectDestinationFolder(initialFolder);
        if (string.IsNullOrWhiteSpace(destinationRoot))
        {
            return null;
        }

        var importCts = new CancellationTokenSource();
        var previousCts = Interlocked.Exchange(ref _importCts, importCts);
        if (previousCts != null)
        {
            try { previousCts.Cancel(); } catch (ObjectDisposedException) { }
            previousCts.Dispose();
        }

        _suppressImportResultNotification = false;
        IsImporting = true;
        IsCancellingImport = false;
        ImportProgress = 0;
        ImportCurrentCount = 0;
        ImportTotalCount = items.Count;
        CurrentImportFileName = string.Empty;
        ImportPhaseText = "取り込みを準備中...";

        TransferResultSummary? summary = null;
        Task<TransferResultSummary>? importTask = null;

        try
        {
            var detailProgress = new InlineImportProgress(ApplyImportProgress);
            importTask = ImportTracksToPcAsync(items, destinationRoot, detailProgress, importCts.Token);
            Volatile.Write(ref _activeImportTask, importTask);
            summary = await importTask;

            if (_isDisposed || _suppressImportResultNotification)
            {
                return summary;
            }

            if (summary.SuccessCount > 0 && _onLibraryRefreshRequested != null && DevicePathHelper.IsDestinationWithinLibrary(destinationRoot, _settingsService))
            {
                try
                {
                    _onLibraryRefreshRequested.Invoke(destinationRoot);
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, "逆転送完了後のライブラリ再反映呼び出しに失敗しました。");
                }
            }

            _showImportResult(summary);
            return summary;
        }
        finally
        {
            if (importTask != null)
            {
                _ = Interlocked.CompareExchange(ref _activeImportTask, null, importTask);
            }

            if (ReferenceEquals(Interlocked.CompareExchange(ref _importCts, null, importCts), importCts))
            {
                importCts.Dispose();
            }

            IsImporting = false;
            IsCancellingImport = false;
            ImportProgress = 0;
            ImportCurrentCount = 0;
            ImportTotalCount = 0;
            CurrentImportFileName = string.Empty;
            ImportPhaseText = string.Empty;
        }
    }

    /// <summary>
    /// デバイス上の楽曲一覧を PC 側の指定ルートフォルダ配下へ逆転送します
    /// </summary>
    /// <param name="items">取り込み対象の（アルバム, トラック）一覧</param>
    /// <param name="destinationRoot">PC 側の保存先ルートフォルダ</param>
    /// <param name="detailProgress">詳細進捗通知</param>
    /// <param name="cancellationToken">キャンセルトークン</param>
    /// <returns>逆転送結果サマリ</returns>
    internal Task<TransferResultSummary> ImportTracksToPcAsync(
        IReadOnlyList<(DeviceAlbum Album, DeviceTrack Track)> items,
        string destinationRoot,
        IProgress<TransferProgressInfo>? detailProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        var client = DeviceStorageClientBridge.ResolveClient(_dataTransferService, _currentDevice, _customResolveMtpClient, _fileSystemService);
        string? sourceRoot = !string.IsNullOrWhiteSpace(_basePath) ? _basePath : _currentDevice?.RootPath;
        return _dataTransferService.ImportTracksFromDeviceAsync(
            client,
            sourceRoot,
            items,
            destinationRoot,
            detailProgress,
            cancellationToken);
    }

    private void ApplyImportProgress(TransferProgressInfo info)
    {
        RunOnUiThread(() =>
        {
            if (!IsImporting)
            {
                return;
            }

            ImportCurrentCount = info.CurrentCount;
            ImportTotalCount = info.TotalCount;
            ImportProgress = info.Percent;
            CurrentImportFileName = info.CurrentFileName;
            if (!IsCancellingImport)
            {
                ImportPhaseText = info.PhaseText;
            }
        });
    }

    private void NotifyImportCommandStateChanged()
    {
        RunOnUiThread(() =>
        {
            _cancelImportCommand?.RaiseCanExecuteChanged();
            CommandManager.InvalidateRequerySuggested();
        });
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

    private string? DefaultSelectDestinationFolder(string? initialDirectory)
    {
        string? selectedPath = null;
        RunOnUiThread(() =>
        {
            var dialog = new OpenFolderDialog
            {
                Title = "PC への取り込み先フォルダを選択してください"
            };

            if (!string.IsNullOrWhiteSpace(initialDirectory) && _fileSystemService.DirectoryExists(initialDirectory))
            {
                dialog.InitialDirectory = initialDirectory;
            }

            if (dialog.ShowDialog() == true)
            {
                selectedPath = dialog.FolderName;
            }
        });

        return selectedPath;
    }

    private void DefaultShowImportResult(TransferResultSummary summary)
    {
        if (!DeviceBrowserViewModel.ShouldShowTransferResultDialog(summary) && _toastService != null)
        {
            _toastService.ShowSuccess($"{summary.SuccessCount} 曲の{summary.OperationLabel}が完了しました");
            return;
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return;
        }

        void ShowCore()
        {
            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            {
                return;
            }

            var dialog = new Views.TransferResultDialog(summary);
            var activeWindow = System.Windows.Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible)
                ?? System.Windows.Application.Current?.MainWindow;
            if (activeWindow != null && activeWindow.IsVisible)
            {
                dialog.Owner = activeWindow;
            }

            dialog.ShowDialog();
        }

        if (dispatcher.CheckAccess())
        {
            ShowCore();
        }
        else
        {
            dispatcher.Invoke(ShowCore);
        }
    }

    private sealed class InlineImportProgress : IProgress<TransferProgressInfo>
    {
        private readonly Action<TransferProgressInfo> _handler;

        public InlineImportProgress(Action<TransferProgressInfo> handler)
        {
            _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        }

        public void Report(TransferProgressInfo value) => _handler(value);
    }

    private sealed class ExplicitImportRelayCommand : ICommand
    {
        private readonly Action _execute;
        private readonly Func<bool> _canExecute;

        public ExplicitImportRelayCommand(Action execute, Func<bool> canExecute)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute ?? throw new ArgumentNullException(nameof(canExecute));
        }

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => _canExecute();

        public void Execute(object? parameter) => _execute();

        public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
