using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using AudioEffector.Application;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Repositories;
using AudioEffector.Infrastructure;
using AudioEffector.Infrastructure.Ipc;
using AudioEffector.Presentation;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.Views;
using Microsoft.Extensions.DependencyInjection;
using NLog;

namespace AudioEffector;

/// <summary>
/// App.xaml の相互作用ロジック
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "OnExit で単一インスタンス用 Mutex を明示的に解放・破棄するため")]
public partial class App : System.Windows.Application
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    /// <summary>
    /// 同一ユーザーセッション内での多重起動防止に使用する名前付き Mutex 名。
    /// </summary>
    internal const string SINGLE_INSTANCE_MUTEX_NAME = @"Local\AudioEffector.SingleInstance";

    private Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstanceMutex;
    private AppIpcServer? _ipcServer;

    /// <summary>
    /// DIサービスプロバイダー
    /// </summary>
    public static IServiceProvider? ServiceProvider { get; internal set; }

    /// <summary>
    /// MCP 連携用 Named Pipe IPC サーバーが稼働中かどうかを取得します
    /// </summary>
    public bool IsMcpIpcServerRunning => _ipcServer != null;

    /// <summary>
    /// MCP 連携用 Named Pipe IPC サーバーのパイプ名を取得します
    /// </summary>
    public string? McpIpcPipeName => _ipcServer?.PipeName;

#if DEBUG
    private AudioEffector.Presentation.Diagnostics.BindingErrorDebugListener? _bindingErrorListener;
#endif

    /// <summary>
    /// コンストラクタ。未処理の例外イベントハンドラを登録します
    /// </summary>
    public App()
    {
        Logger.Info("アプリケーションを起動しています...");
        this.DispatcherUnhandledException += App_DispatcherUnhandledException;
    }

    /// <summary>
    /// アプリケーション起動時の初期化処理
    /// </summary>
    /// <param name="e">起動イベント引数</param>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SINGLE_INSTANCE_MUTEX_NAME, out bool createdNew);
        if (!createdNew)
        {
            Logger.Info("Audio Effector はすでに起動しているため、新規インスタンスを終了します。");
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Shutdown(0);
            return;
        }

        _ownsSingleInstanceMutex = true;
        var startupOptions = AppStartupOptions.Parse(e.Args);

#if DEBUG
        _bindingErrorListener = AudioEffector.Presentation.Diagnostics.BindingErrorDebugListener.StartListening();
#endif

        var services = new ServiceCollection();

        // 4層構造のDIサービス登録
        services.AddInfrastructureServices();
        services.AddApplicationServices();
        services.AddPresentationServices();

        ServiceProvider = services.BuildServiceProvider();

        // テーマ設定・ログ出力設定・データ保存先ディレクトリの適用（各 ViewModel 解決前に確定させる）
        // ※settings.json および ui_settings.json は既定ディレクトリ固定のため、UpdateDataDirectory 実行前に解決・読み込みする
        var settingsService = ServiceProvider.GetRequiredService<ISettingsService>();
        var systemSettings = SettingsSyncRunner.LoadSystemSettings(settingsService);
        var uiSettingsService = ServiceProvider.GetRequiredService<IUiSettingsService>();
        var uiSettings = uiSettingsService.LoadSettings();

        var logConfigurationManager = ServiceProvider.GetRequiredService<ILogConfigurationManager>();
        var logApplyResult = logConfigurationManager.ApplyConfiguration(systemSettings.LogLevel, systemSettings.LogDirectoryPath);
        if (logApplyResult.UsedFallbackDirectory && !string.IsNullOrWhiteSpace(logApplyResult.WarningMessage))
        {
            Logger.Warn(logApplyResult.WarningMessage);
        }

        if (logApplyResult.Succeeded)
        {
            Logger.Info("ログ構成を適用しました（Level={0}）。", logApplyResult.AppliedLogLevel);
        }
        else if (!string.IsNullOrWhiteSpace(logApplyResult.WarningMessage))
        {
            Logger.Warn("ログ構成の適用に失敗しました（{0}）。", logApplyResult.WarningMessage);
        }

        if (!string.IsNullOrWhiteSpace(systemSettings.DataDirectoryPath))
        {
            var dataDirectoryProvider = ServiceProvider.GetRequiredService<IDataDirectoryProvider>();
            try
            {
                dataDirectoryProvider.UpdateDataDirectory(systemSettings.DataDirectoryPath);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                Logger.Warn(ex, "設定されたデータ保存先ディレクトリ ({0}) を利用できないため、既定ディレクトリへフォールバックします。", systemSettings.DataDirectoryPath);
            }
        }

        AudioEffector.Presentation.Themes.ThemeManager.ApplyTheme(uiSettings.Theme);
        AudioEffector.Presentation.AttachedProperties.AlbumArtLoader.ConfigureDiskCache(
            ServiceProvider.GetRequiredService<IAlbumArtDiskCache>());

        // メインウィンドウの初期化と表示（DIコンテナ経由で解決）
        var mainWindow = ServiceProvider.GetRequiredService<MainWindow>();
        this.MainWindow = mainWindow;
        if (startupOptions.StartInMiniPlayer)
        {
            Logger.Info("ミニプレイヤーモード（--mini-player）で起動します。");
            mainWindow.StartInMiniPlayerMode();
        }
        else if (startupOptions.ForceNormalWindow)
        {
            Logger.Info("通常ウィンドウモード（--normal）で起動します。");
            mainWindow.StartInNormalMode();
        }
        else
        {
            mainWindow.Show();
        }

        // MCP サーバとの Named Pipe IPC 待受を開始
        var ipcCommandHandler = new PlaybackIpcCommandHandler(
            ServiceProvider.GetRequiredService<ITrackRepository>(),
            ServiceProvider.GetRequiredService<LibraryApplicationService>(),
            ServiceProvider.GetRequiredService<IAudioService>(),
            ServiceProvider.GetRequiredService<IUiDispatcher>(),
            ServiceProvider.GetRequiredService<PlaylistApplicationService>(),
            ServiceProvider.GetRequiredService<EqualizerApplicationService>(),
            onFavoriteSynced: (track, isFavorite) =>
            {
                if (mainWindow.DataContext is AudioEffector.Presentation.ViewModels.MainViewModel vm)
                {
                    vm.Library?.ReloadFavoritesFromRepository();
                    vm.Favorites?.NotifyFavoritesChanged();
                }
            },
            onPlaylistsSynced: () =>
            {
                if (mainWindow.DataContext is AudioEffector.Presentation.ViewModels.MainViewModel vm && vm.Playlist is not null)
                {
                    _ = SyncPlaylistsFromIpcAsync(vm);
                }
            },
            onEqualizerPresetsSynced: () =>
            {
                if (mainWindow.DataContext is AudioEffector.Presentation.ViewModels.MainViewModel vm && vm.Equalizer is not null)
                {
                    _ = SyncEqualizerPresetsFromIpcAsync(vm);
                }
            },
            onSmartTagsSynced: () =>
            {
                if (mainWindow.DataContext is AudioEffector.Presentation.ViewModels.MainViewModel vm)
                {
                    SyncSmartTagsFromIpc(vm);
                }
            });
        _ipcServer = new AppIpcServer(ipcCommandHandler);
        _ipcServer.Start();
        if (mainWindow.DataContext is AudioEffector.Presentation.ViewModels.MainViewModel startedMainViewModel)
        {
            startedMainViewModel.StatusBar.RefreshMcpStatus();
        }
    }

    /// <summary>
    /// アプリケーション終了時のリソース解放処理
    /// </summary>
    /// <param name="e">終了イベント引数</param>
    protected override void OnExit(ExitEventArgs e)
    {
        Logger.Info("アプリケーションを終了します。");
        ServiceProvider?.GetService<AudioEffector.Presentation.ViewModels.SpectrumAnalyzerViewModel>()?.Dispose();
        ServiceProvider?.GetService<IToastService>()?.Dispose();
        _ipcServer?.Dispose();
        _ipcServer = null;
        ReleaseSingleInstanceMutex();
        LogManager.Shutdown();
#if DEBUG
        _bindingErrorListener?.Dispose();
        _bindingErrorListener = null;
#endif
        base.OnExit(e);
    }

    private void ReleaseSingleInstanceMutex()
    {
        if (_singleInstanceMutex == null)
        {
            return;
        }

        if (_ownsSingleInstanceMutex)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // 終了時のスレッド差分等による例外は安全に無視する
            }

            _ownsSingleInstanceMutex = false;
        }

        _singleInstanceMutex.Dispose();
        _singleInstanceMutex = null;
    }

    private static async Task SyncPlaylistsFromIpcAsync(AudioEffector.Presentation.ViewModels.MainViewModel vm)
    {
        if (vm.Playlist is null)
        {
            return;
        }

        try
        {
            await vm.Playlist.SyncPlaylistsFromRepositoryAsync();
            if (vm.CurrentViewType == AudioEffector.Presentation.ViewModels.ViewType.PlaylistTracks
                && vm.Playlist.SelectedPlaylist is null)
            {
                vm.CurrentViewType = AudioEffector.Presentation.ViewModels.ViewType.Playlists;
            }
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "MCP IPC 通知によるプレイリスト画面の自動同期に失敗しました。");
        }
    }

    private static async Task SyncEqualizerPresetsFromIpcAsync(AudioEffector.Presentation.ViewModels.MainViewModel vm)
    {
        if (vm.Equalizer is null)
        {
            return;
        }

        try
        {
            await vm.Equalizer.SyncPresetsFromRepositoryAsync();
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "MCP IPC 通知によるイコライザープリセット一覧の自動同期に失敗しました。");
        }
    }

    private static void SyncSmartTagsFromIpc(AudioEffector.Presentation.ViewModels.MainViewModel vm)
    {
        try
        {
            vm.SmartTags?.SyncFromRepository();
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "MCP IPC 通知によるスマートタグ画面の自動同期に失敗しました。");
        }
    }

    /// <summary>
    /// 未処理例外ダイアログに表示する日本語メッセージ・タイトル・詳細情報を構築します
    /// </summary>
    /// <param name="exception">発生した例外</param>
    /// <returns>メッセージ本文・タイトル・詳細情報（例外型・メッセージ・スタックトレース）のタプル</returns>
    internal static (string Message, string Title, string Details) BuildUnhandledExceptionDialogContent(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        string message = UserFacingErrorMessageResolver.ResolveUnhandledExceptionMessage(exception);
        const string title = "予期しないエラー";
        string details = exception.ToString();
        return (message, title, details);
    }

    /// <summary>
    /// アプリケーション全体で発生した未処理の例外を処理します
    /// </summary>
    /// <param name="sender">イベントのソース</param>
    /// <param name="e">例外イベントのデータ</param>
    private void App_DispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        Logger.Fatal(e.Exception, "未処理の例外が発生しました。");
        var (message, title, details) = BuildUnhandledExceptionDialogContent(e.Exception);
        try
        {
            IDialogService dialogService = ServiceProvider?.GetService<IDialogService>() ?? new DialogService();
            dialogService.ShowError(message, title, details);
        }
        catch (Exception dialogException)
        {
            Logger.Error(dialogException, "共通エラーダイアログの表示に失敗しました。");
        }

        e.Handled = true;
    }
}
