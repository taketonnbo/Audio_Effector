using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="FolderViewModel"/> のフォルダ選択、新規フォルダ指定スキャン、指定済みフォルダ再スキャン、
/// およびスキャン進捗・ステータス同期を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class FolderViewModelTests : IDisposable
{
    private readonly Mock<ISettingsService> _settingsServiceMock = new();
    private readonly Mock<ITrackRepository> _trackRepoMock = new();
    private readonly Mock<IFavoriteRepository> _favoriteRepoMock = new();
    private readonly Mock<IAudioService> _audioServiceMock = new();
    private readonly InMemoryEventBus _eventBus = new();
    private readonly LibraryApplicationService _libraryAppService;
    private AppSettings _settings;
    private readonly string _tempDir;

    public FolderViewModelTests()
    {
        _settings = AppSettings.Default;
        _settingsServiceMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => _settings = update(_settings))
            .Returns(Task.CompletedTask);
        _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _settings);

        _libraryAppService = new LibraryApplicationService(
            _trackRepoMock.Object,
            _favoriteRepoMock.Object,
            new TagLibMetadataExtractor(),
            _eventBus);

        _tempDir = Path.Combine(Path.GetTempPath(), "AudioEffectorTests_FolderVM", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // クリーンアップ失敗は無視
        }
    }

    /// <summary>
    /// コンストラクタ初期化時に、設定サービスの LastLibraryPath が CurrentFolderPath および DisplayFolderPath に反映されることを検証します
    /// </summary>
    [Fact]
    public void コンストラクタ_LastLibraryPathが設定済みの場合_CurrentFolderPathとDisplayFolderPathに反映されること()
    {
        // Arrange
        _settings = _settings.WithLibrary(lib => lib.WithLastLibraryPath(_tempDir));

        // Act
        using var sut = new FolderViewModel(_settingsServiceMock.Object, _ => { });

        // Assert
        Assert.Equal(_tempDir, sut.CurrentFolderPath);
        Assert.Equal(_tempDir, sut.DisplayFolderPath);
        Assert.True(sut.HasCurrentFolderPath);
    }

    /// <summary>
    /// LastLibraryPath が未設定の初期状態では HasCurrentFolderPath が false となり、DisplayFolderPath に未設定案内文言が表示されることを検証します
    /// </summary>
    [Fact]
    public void コンストラクタ_LastLibraryPathが未設定の場合_HasCurrentFolderPathがfalseとなり案内文言が表示されること()
    {
        // Arrange
        _settings = _settings.WithLibrary(lib => lib.WithLastLibraryPath((string?)null));

        // Act
        using var sut = new FolderViewModel(_settingsServiceMock.Object, _ => { });

        // Assert
        Assert.Equal(string.Empty, sut.CurrentFolderPath);
        Assert.False(sut.HasCurrentFolderPath);
        Assert.Contains("未設定", sut.DisplayFolderPath);
        Assert.False(sut.RescanCurrentFolderCommand.CanExecute(null));
    }

    /// <summary>
    /// SelectFolderCommand（SELECT FOLDER）実行時、選択されたパスが設定へ保存され CurrentFolderPath が更新されるが、スキャン自体は実行されないことを検証します
    /// </summary>
    [Fact]
    public void SelectFolderCommand_フォルダが選択された場合_設定保存とCurrentFolderPath更新のみ行われスキャンは実行されないこと()
    {
        // Arrange
        bool scanCalled = false;
        using var sut = new FolderViewModel(
            _settingsServiceMock.Object,
            _ => scanCalled = true,
            _ => _tempDir);

        // Act
        sut.SelectFolderCommand.Execute(null);

        // Assert
        Assert.False(scanCalled);
        Assert.Equal(_tempDir, sut.CurrentFolderPath);
        Assert.Equal(FolderPath.Create(_tempDir), _settings.Library.LastLibraryPath);
        _settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.False(string.IsNullOrWhiteSpace(sut.ScanStatusText));
    }

    /// <summary>
    /// フォルダ選択ダイアログがキャンセルされた場合、設定保存もスキャンも行われないことを検証します
    /// </summary>
    [Fact]
    public void SelectFolderCommandおよびScanNewFolderCommand_ダイアログがキャンセルされた場合_設定変更もスキャンも行われないこと()
    {
        // Arrange
        _settings = _settings.WithLibrary(lib => lib.WithLastLibraryPath(@"C:\Initial\Music"));
        bool scanCalled = false;
        using var sut = new FolderViewModel(
            _settingsServiceMock.Object,
            _ => scanCalled = true,
            _ => null);

        // Act
        sut.SelectFolderCommand.Execute(null);
        sut.ScanNewFolderCommand.Execute(null);

        // Assert
        Assert.False(scanCalled);
        Assert.Equal(@"C:\Initial\Music", sut.CurrentFolderPath);
        _settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// ScanNewFolderCommand（「フォルダを指定してスキャン」）実行時、選択されたパスが永続化され即時スキャンが実行されることを検証します
    /// </summary>
    [Fact]
    public void ScanNewFolderCommand_新しいフォルダが選択された場合_設定保存とCurrentFolderPath更新およびスキャン実行が行われること()
    {
        // Arrange
        string? scannedPath = null;
        using var sut = new FolderViewModel(
            _settingsServiceMock.Object,
            path => scannedPath = path,
            _ => _tempDir);

        // Act
        sut.ScanNewFolderCommand.Execute(null);

        // Assert
        Assert.Equal(_tempDir, sut.CurrentFolderPath);
        Assert.Equal(FolderPath.Create(_tempDir), _settings.Library.LastLibraryPath);
        Assert.Equal(_tempDir, scannedPath);
        _settingsServiceMock.Verify(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// RescanCurrentFolderCommand（「指定済みのフォルダをスキャン」）実行時、現在設定されているフォルダパスで再スキャンが実行されることを検証します
    /// </summary>
    [Fact]
    public void RescanCurrentFolderCommand_有効な指定済みフォルダが存在する場合_現在のパスで再スキャンが実行されること()
    {
        // Arrange
        _settings = _settings.WithLibrary(lib => lib.WithLastLibraryPath(_tempDir));
        string? scannedPath = null;
        using var sut = new FolderViewModel(
            _settingsServiceMock.Object,
            path => scannedPath = path);

        // Act
        bool canExecute = sut.RescanCurrentFolderCommand.CanExecute(null);
        sut.RescanCurrentFolderCommand.Execute(null);

        // Assert
        Assert.True(canExecute);
        Assert.Equal(_tempDir, scannedPath);
    }

    /// <summary>
    /// 指定済みフォルダがディスク上に存在しない場合、スキャンを実行せず警告ステータスメッセージを設定して安全に中断することを検証します
    /// </summary>
    [Fact]
    public void RescanCurrentFolderCommand_指定済みフォルダがディスク上に存在しない場合_スキャンを実行せず警告メッセージを表示すること()
    {
        // Arrange
        string nonExistentPath = Path.Combine(_tempDir, "DeletedSubFolder");
        _settings = _settings.WithLibrary(lib => lib.WithLastLibraryPath(nonExistentPath));
        bool scanCalled = false;
        using var sut = new FolderViewModel(
            _settingsServiceMock.Object,
            _ => scanCalled = true);

        // Act
        sut.RescanCurrentFolderCommand.Execute(null);

        // Assert
        Assert.False(scanCalled);
        Assert.Contains("見つかりません", sut.ScanStatusText);
    }

    /// <summary>
    /// LibraryViewModel と連携した際、スキャン実行で進捗と完了ステータスが FolderViewModel に同期されることを検証します
    /// </summary>
    [Fact]
    public async Task LibraryViewModel連携_スキャン完了時_進捗率と同期完了ステータステキストが更新されること()
    {
        // Arrange
        string file1 = Path.Combine(_tempDir, "song1.mp3");
        File.WriteAllText(file1, "dummy");
        _settings = _settings.WithLibrary(lib => lib.WithLastLibraryPath(_tempDir));

        using var libraryVm = new LibraryViewModel(
            _libraryAppService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: path => new Track
            {
                FilePath = path,
                Title = "Song 1",
                Artist = "Artist 1",
                Album = "Album 1"
            });

        using var sut = new FolderViewModel(_settingsServiceMock.Object, libraryVm);

        // Act
        await libraryVm.LoadLibraryAsync(_tempDir);

        // Assert
        Assert.False(sut.IsScanning);
        Assert.Equal(1.0, sut.ScanProgress);
        Assert.Equal(100, sut.ScanProgressPercent);
        Assert.Contains("同期完了", sut.ScanStatusText);
        Assert.Contains("+1", sut.ScanStatusText);
    }

    /// <summary>
    /// FolderView に FolderViewModel をバインドして描画した際、3つの操作ボタンとパス表示が正しく構成され、
    /// XAML データバインディングエラーが1件も発生しないことを検証します
    /// </summary>
    [Fact]
    public void FolderView描画_FolderViewModelバインド時_3ボタンとパス表示が構成されバインディングエラーが発生しないこと()
    {
        Exception? threadEx = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (System.Windows.Application.Current == null)
                {
                    _ = new System.Windows.Application();
                }

                // Arrange
                using var listener = new BindingErrorTraceListener();
                _settings = _settings.WithLibrary(lib => lib.WithLastLibraryPath(_tempDir));
                using var sut = new FolderViewModel(_settingsServiceMock.Object, _ => { });

                var view = new FolderView
                {
                    DataContext = sut,
                    Width = 800,
                    Height = 450
                };

                // Act
                view.Measure(new Size(800, 450));
                view.Arrange(new Rect(0, 0, 800, 450));
                view.UpdateLayout();

                var selectButton = Assert.IsType<Button>(view.FindName("SelectFolderButton"));
                var scanNewButton = Assert.IsType<Button>(view.FindName("ScanNewFolderButton"));
                var rescanButton = Assert.IsType<Button>(view.FindName("RescanCurrentFolderButton"));
                var pathTextBlock = Assert.IsType<TextBlock>(view.FindName("CurrentFolderPathTextBlock"));

                // Assert
                Assert.Equal("SELECT FOLDER", selectButton.Content);
                Assert.Equal("フォルダを指定してスキャン", scanNewButton.Content);
                Assert.Equal("指定済みのフォルダをスキャン", rescanButton.Content);
                Assert.Equal(_tempDir, pathTextBlock.Text);
                Assert.True(rescanButton.IsEnabled);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
            finally
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (threadEx != null)
        {
            throw threadEx;
        }
    }

    /// <summary>
    /// クイックアクセスフォルダの追加（命名対応）・名称変更・削除が設定へ永続化されコレクションへ反映されることを検証します
    /// </summary>
    [Fact]
    public void クイックアクセス操作_追加と名前変更と削除が正しく永続化されること()
    {
        // Arrange
        string folderA = Path.Combine(_tempDir, "HiRes");
        Directory.CreateDirectory(folderA);
        string? promptedName = "ハイレゾ音源";

        using var sut = new FolderViewModel(
            _settingsServiceMock.Object,
            _ => { },
            selectFolderDialog: _ => folderA,
            promptNameDialog: (_, _) => promptedName);

        // Act 1: 追加
        sut.AddQuickAccessFolderCommand.Execute(null);

        // Assert 1
        Assert.True(sut.HasQuickAccessFolders);
        Assert.Single(sut.QuickAccessFolders);
        Assert.Equal("ハイレゾ音源", sut.QuickAccessFolders[0].DisplayName);
        Assert.Equal(folderA, sut.QuickAccessFolders[0].Path);
        Assert.Single(_settings.Library.QuickAccessFolders);

        // Act 2: 名前変更
        promptedName = "FLACマスター";
        sut.RenameQuickAccessFolderCommand.Execute(sut.QuickAccessFolders[0]);

        // Assert 2
        Assert.Equal("FLACマスター", sut.QuickAccessFolders[0].DisplayName);
        Assert.Equal("FLACマスター", _settings.Library.QuickAccessFolders[0].Name);

        // Act 3: 削除
        sut.RemoveQuickAccessFolderCommand.Execute(sut.QuickAccessFolders[0]);

        // Assert 3
        Assert.False(sut.HasQuickAccessFolders);
        Assert.Empty(sut.QuickAccessFolders);
        Assert.Empty(_settings.Library.QuickAccessFolders);
    }

    /// <summary>
    /// クイックアクセス登録で名称入力がキャンセルされた場合は追加されず、空白入力時はフォルダ名へフォールバックすることを検証します
    /// </summary>
    [Fact]
    public void AddQuickAccessFolderCommand_キャンセル時は無変更で空白入力時はフォルダ名へフォールバックすること()
    {
        // Arrange
        string folderA = Path.Combine(_tempDir, "Soundtracks");
        Directory.CreateDirectory(folderA);
        string? promptedName = null;

        using var sut = new FolderViewModel(
            _settingsServiceMock.Object,
            _ => { },
            selectFolderDialog: _ => folderA,
            promptNameDialog: (_, _) => promptedName);

        // Act 1: キャンセル
        sut.AddQuickAccessFolderCommand.Execute(null);

        // Assert 1
        Assert.Empty(sut.QuickAccessFolders);

        // Act 2: 空白入力
        promptedName = "   ";
        sut.AddQuickAccessFolderCommand.Execute(null);

        // Assert 2
        Assert.Single(sut.QuickAccessFolders);
        Assert.Equal("Soundtracks", sut.QuickAccessFolders[0].DisplayName);
    }

    /// <summary>
    /// クイックアクセス項目からのスキャン実行で対象フォルダへ切り替わり、存在しないパスの場合は安全に中断されることを検証します
    /// </summary>
    [Fact]
    public void ScanQuickAccessFolderCommand_存在するフォルダは切替スキャンされ不在フォルダは安全中断されること()
    {
        // Arrange
        string existingDir = Path.Combine(_tempDir, "Jazz");
        string missingDir = Path.Combine(_tempDir, "MissingFolder");
        Directory.CreateDirectory(existingDir);

        _settings = _settings.WithLibrary(lib => lib.WithQuickAccessFolders(
        [
            new QuickAccessFolderEntry("ジャズ", FolderPath.FromNullable(existingDir)),
            new QuickAccessFolderEntry("削除済み", FolderPath.FromNullable(missingDir)),
        ]));

        string? scannedPath = null;
        using var sut = new FolderViewModel(
            _settingsServiceMock.Object,
            path => scannedPath = path);

        // Act 1: 存在するフォルダ
        sut.ScanQuickAccessFolderCommand.Execute(sut.QuickAccessFolders[0]);

        // Assert 1
        Assert.Equal(existingDir, scannedPath);
        Assert.Equal(existingDir, sut.CurrentFolderPath);
        Assert.True(sut.QuickAccessFolders[0].IsCurrent);
        Assert.Single(sut.RecentScannedFolders);

        // Act 2: 存在しないフォルダ
        scannedPath = null;
        sut.ScanQuickAccessFolderCommand.Execute(sut.QuickAccessFolders[1]);

        // Assert 2
        Assert.Null(scannedPath);
        Assert.Contains("見つかりません", sut.ScanStatusText);
    }

    /// <summary>
    /// 最近スキャンしたフォルダ履歴が重複先頭移動・上限件数制御・クイックアクセス登録・個別削除・確認付き全クリアに対応することを検証します
    /// </summary>
    [Fact]
    public void 最近スキャン履歴_自動記録と先頭移動とクイックアクセス登録およびクリアが正しく動作すること()
    {
        // Arrange
        string folder1 = Path.Combine(_tempDir, "AlbumA");
        string folder2 = Path.Combine(_tempDir, "AlbumB");
        Directory.CreateDirectory(folder1);
        Directory.CreateDirectory(folder2);

        string nextDialogPath = folder1;
        var dialogMock = new Mock<IDialogService>();
        dialogMock
            .Setup(d => d.ShowConfirmation(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DialogIcon>(),
                It.IsAny<DialogButtons>(),
                true))
            .Returns(true);

        using var sut = new FolderViewModel(
            _settingsServiceMock.Object,
            _ => { },
            selectFolderDialog: _ => nextDialogPath,
            promptNameDialog: (_, defaultName) => $"お気に入り_{defaultName}",
            dialogService: dialogMock.Object);

        // Act 1: 2フォルダを順にスキャン後、最初のフォルダを再スキャン
        sut.ScanNewFolderCommand.Execute(null);
        nextDialogPath = folder2;
        sut.ScanNewFolderCommand.Execute(null);
        sut.ScanRecentFolderCommand.Execute(sut.RecentScannedFolders[1]);

        // Assert 1: 重複せず folder1 が先頭へ移動
        Assert.Equal(2, sut.RecentScannedFolders.Count);
        Assert.Equal(folder1, sut.RecentScannedFolders[0].Path);
        Assert.Equal(folder2, sut.RecentScannedFolders[1].Path);

        // Act 2: 履歴項目からクイックアクセスへ登録
        sut.PinRecentFolderToQuickAccessCommand.Execute(sut.RecentScannedFolders[0]);

        // Assert 2
        Assert.Single(sut.QuickAccessFolders);
        Assert.Equal("お気に入り_AlbumA", sut.QuickAccessFolders[0].DisplayName);
        Assert.True(sut.RecentScannedFolders[0].IsPinned);

        // Act 3: 個別削除
        sut.RemoveRecentFolderCommand.Execute(sut.RecentScannedFolders[1]);
        Assert.Single(sut.RecentScannedFolders);

        // Act 4: 全クリア（確認ダイアログあり）
        sut.ClearRecentFoldersCommand.Execute(null);

        // Assert 4
        Assert.False(sut.HasRecentScannedFolders);
        Assert.Empty(sut.RecentScannedFolders);
        Assert.Empty(_settings.Library.RecentScannedFolders);
        dialogMock.Verify(d => d.ShowConfirmation(
            It.IsAny<string>(),
            It.IsAny<string>(),
            DialogIcon.Warning,
            DialogButtons.YesNo,
            true), Times.Once);
    }

    /// <summary>
    /// クイックアクセスおよび最近スキャンしたフォルダが登録された状態で FolderView を描画しても XAML バインディングエラーが発生しないことを検証します
    /// </summary>
    [Fact]
    public void FolderView描画_クイックアクセスと履歴ありバインド時_バインディングエラーが発生しないこと()
    {
        Exception? threadEx = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (System.Windows.Application.Current == null)
                {
                    _ = new System.Windows.Application
                    {
                        ShutdownMode = ShutdownMode.OnExplicitShutdown,
                    };
                }

                // Arrange
                using var listener = new BindingErrorTraceListener();
                _settings = _settings.WithLibrary(lib => lib
                    .WithLastLibraryPath(_tempDir)
                    .WithQuickAccessFolders(
                    [
                        new QuickAccessFolderEntry("ハイレゾ", FolderPath.FromNullable(_tempDir)),
                    ])
                    .WithRecentScannedFolders(
                    [
                        new RecentScannedFolderEntry(FolderPath.FromNullable(_tempDir), DateTime.UtcNow),
                    ]));

                using var sut = new FolderViewModel(_settingsServiceMock.Object, _ => { });
                var view = new FolderView
                {
                    DataContext = sut,
                    Width = 800,
                    Height = 720
                };

                // Act
                view.Measure(new Size(800, 720));
                view.Arrange(new Rect(0, 0, 800, 720));
                view.UpdateLayout();

                var quickAccessList = Assert.IsType<ItemsControl>(view.FindName("QuickAccessItemsControl"));
                var recentList = Assert.IsType<ItemsControl>(view.FindName("RecentScannedItemsControl"));

                // Assert
                Assert.Single(quickAccessList.Items);
                Assert.Single(recentList.Items);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
            finally
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (threadEx != null)
        {
            throw threadEx;
        }
    }

    /// <summary>
    /// 履歴クリア確認ダイアログでキャンセルされた場合、履歴が削除されず保持されることを検証します
    /// </summary>
    [Fact]
    public void ClearRecentFoldersCommand_確認ダイアログがキャンセルされた場合_履歴が保持されること()
    {
        // Arrange
        _settings = _settings.WithLibrary(lib => lib.WithRecentScannedFolders(
        [
            new RecentScannedFolderEntry(FolderPath.FromNullable(_tempDir), DateTime.UtcNow),
        ]));
        var dialogMock = new Mock<IDialogService>();
        dialogMock
            .Setup(d => d.ShowConfirmation(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DialogIcon>(),
                It.IsAny<DialogButtons>(),
                true))
            .Returns(false);

        using var sut = new FolderViewModel(
            _settingsServiceMock.Object,
            _ => { },
            dialogService: dialogMock.Object);

        // Act
        sut.ClearRecentFoldersCommand.Execute(null);

        // Assert
        Assert.True(sut.HasRecentScannedFolders);
        Assert.Single(sut.RecentScannedFolders);
        Assert.Single(_settings.Library.RecentScannedFolders);
    }

    /// <summary>
    /// クイックアクセス名称変更で空白のみが入力された場合、警告表示となり元の名称が維持されることを検証します
    /// </summary>
    [Fact]
    public void RenameQuickAccessFolderCommand_空白のみ入力された場合_元の名称が維持され警告メッセージが表示されること()
    {
        // Arrange
        _settings = _settings.WithLibrary(lib => lib.WithQuickAccessFolders(
        [
            new QuickAccessFolderEntry("元の名前", FolderPath.FromNullable(_tempDir)),
        ]));
        using var sut = new FolderViewModel(
            _settingsServiceMock.Object,
            _ => { },
            promptNameDialog: (_, _) => "   ");

        // Act
        sut.RenameQuickAccessFolderCommand.Execute(sut.QuickAccessFolders[0]);

        // Assert
        Assert.Equal("元の名前", sut.QuickAccessFolders[0].DisplayName);
        Assert.Equal("元の名前", _settings.Library.QuickAccessFolders[0].Name);
        Assert.Contains("空にできません", sut.ScanStatusText);
    }

    /// <summary>
    /// ViewModel 経由で上限件数（10件）を超えるフォルダを順次スキャンした場合、古い履歴が自動トリミングされることを検証します
    /// </summary>
    [Fact]
    public void ScanNewFolderCommand_上限件数を超えてスキャンした場合_最新10件のみ保持されること()
    {
        // Arrange
        string nextPath = string.Empty;
        using var sut = new FolderViewModel(
            _settingsServiceMock.Object,
            _ => { },
            selectFolderDialog: _ => nextPath);

        int totalFolders = LibrarySettings.MaxRecentScannedFolders + 3;

        // Act
        for (int i = 0; i < totalFolders; i++)
        {
            string dir = Path.Combine(_tempDir, $"Folder_{i:D2}");
            Directory.CreateDirectory(dir);
            nextPath = dir;
            sut.ScanNewFolderCommand.Execute(null);
        }

        // Assert
        Assert.Equal(LibrarySettings.MaxRecentScannedFolders, sut.RecentScannedFolders.Count);
        Assert.Equal(LibrarySettings.MaxRecentScannedFolders, _settings.Library.RecentScannedFolders.Count);
        Assert.EndsWith($"Folder_{totalFolders - 1:D2}", sut.RecentScannedFolders[0].Path);
        Assert.EndsWith("Folder_03", sut.RecentScannedFolders[^1].Path);
    }

    /// <summary>
    /// LibraryViewModel がスキャン中（IsLoading == true）の間、新規追加したスキャン・登録系コマンドの CanExecute が false になることを検証します
    /// </summary>
    [Fact]
    public async Task IsScanningがtrueの間_新規スキャンおよび登録系コマンドのCanExecuteがfalseになること()
    {
        // Arrange
        string file1 = Path.Combine(_tempDir, "slow_song.mp3");
        File.WriteAllText(file1, "dummy");
        _settings = _settings.WithLibrary(lib => lib
            .WithLastLibraryPath(_tempDir)
            .WithQuickAccessFolders(
            [
                new QuickAccessFolderEntry("テスト", FolderPath.FromNullable(_tempDir)),
            ])
            .WithRecentScannedFolders(
            [
                new RecentScannedFolderEntry(FolderPath.FromNullable(_tempDir), DateTime.UtcNow),
            ]));

        using var enteredLoadGate = new ManualResetEventSlim(false);
        using var releaseLoadGate = new ManualResetEventSlim(false);

        using var libraryVm = new LibraryViewModel(
            _libraryAppService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: path =>
            {
                enteredLoadGate.Set();
                releaseLoadGate.Wait(TimeSpan.FromSeconds(5));
                return new Track
                {
                    FilePath = path,
                    Title = "Slow Song",
                    Artist = "Artist",
                    Album = "Album",
                };
            });

        using var sut = new FolderViewModel(_settingsServiceMock.Object, libraryVm);

        // Act
        Task loadTask = libraryVm.LoadLibraryAsync(_tempDir);
        Assert.True(enteredLoadGate.Wait(TimeSpan.FromSeconds(5)));

        bool canAddQuickAccess = sut.AddQuickAccessFolderCommand.CanExecute(null);
        bool canPinCurrent = sut.PinCurrentFolderToQuickAccessCommand.CanExecute(null);
        bool canPinRecent = sut.PinRecentFolderToQuickAccessCommand.CanExecute(sut.RecentScannedFolders[0]);
        bool canScanQuickAccess = sut.ScanQuickAccessFolderCommand.CanExecute(sut.QuickAccessFolders[0]);
        bool canScanRecent = sut.ScanRecentFolderCommand.CanExecute(sut.RecentScannedFolders[0]);

        releaseLoadGate.Set();
        await loadTask;

        // Assert
        Assert.False(canAddQuickAccess);
        Assert.False(canPinCurrent);
        Assert.False(canPinRecent);
        Assert.False(canScanQuickAccess);
        Assert.False(canScanRecent);
        Assert.False(sut.IsScanning);
        Assert.True(sut.AddQuickAccessFolderCommand.CanExecute(null));
        Assert.True(sut.ScanQuickAccessFolderCommand.CanExecute(sut.QuickAccessFolders[0]));
        Assert.True(sut.ScanRecentFolderCommand.CanExecute(sut.RecentScannedFolders[0]));
    }

    /// <summary>
    /// カスタム IFileSystemService を注入して存在しないフォルダと判定させた場合、
    /// OS ファイルシステムへ直接アクセスせず再スキャンを抑止してエラー通知することを検証します。
    /// </summary>
    [Fact]
    public void RescanCurrentFolder_カスタムIFileSystemServiceでディレクトリ不在判定時_スキャンを実行しない()
    {
        // Arrange
        var settings = AppSettings.Default.WithLibrary(lib => lib.WithLastLibraryPath(_tempDir));
        _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(settings);
        var fileSystemMock = new Mock<IFileSystemService>();
        fileSystemMock.Setup(fs => fs.DirectoryExists(It.IsAny<string?>())).Returns(false);

        int callbackCount = 0;
        using var sut = new FolderViewModel(
            _settingsServiceMock.Object,
            _ => callbackCount++,
            fileSystemService: fileSystemMock.Object);

        // Act
        sut.RescanCurrentFolderCommand.Execute(null);

        // Assert
        Assert.Equal(0, callbackCount);
        Assert.Contains("見つかりません", sut.ScanStatusText);
        fileSystemMock.Verify(fs => fs.DirectoryExists(_tempDir), Times.AtLeastOnce);
    }
}
