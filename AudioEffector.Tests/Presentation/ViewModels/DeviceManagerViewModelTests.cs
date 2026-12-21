using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Ports;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Entities.DataTransfer;
using AudioEffector.Domain.Services;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// DeviceManagerViewModel のアルバム読込・削除・PC逆転送・ダイアログ連携の振る舞いを検証するテストクラス
/// </summary>
public sealed class DeviceManagerViewModelTests
{
    private static DataTransferApplicationService CreateDataTransferService(
        ISettingsService? settingsService = null,
        IFileSystemService? fileSystemService = null)
        => new(
            new Mock<IDeviceTransferGateway>().Object,
            settingsService: settingsService,
            fileSystemService: fileSystemService);

    private static DeviceManagerViewModel CreateSut(
        MainViewModel.DeviceViewModel device,
        string basePath,
        List<Album> pcAlbums,
        ISettingsService? settingsService = null,
        Action<string>? onLibraryRefreshRequested = null,
        Func<MainViewModel.DeviceViewModel, DeviceBrowserViewModel.IMtpDeviceClient?>? resolveMtpClient = null,
        Func<string?, string?>? selectDestinationFolder = null,
        Action<TransferResultSummary>? showImportResult = null,
        IDialogService? dialogService = null,
        IToastService? toastService = null,
        IFileSystemService? fileSystemService = null,
        DataTransferApplicationService? dataTransferService = null)
        => new(
            device,
            basePath,
            pcAlbums,
            settingsService,
            onLibraryRefreshRequested,
            resolveMtpClient,
            selectDestinationFolder,
            showImportResult,
            dialogService,
            toastService,
            fileSystemService,
            dataTransferService ?? CreateDataTransferService(settingsService, fileSystemService));

    /// <summary>
    /// ファイルシステム上の複数フォルダ結合アルバムをLoadAlbumsAsyncで読み込んだ際、全スキャン後に各アルバム内トラックが楽曲順へ整列されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadAlbumsAsync_ファイルシステム上の複数フォルダ結合アルバム読込時_楽曲順へ整列されること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_DeviceManager_{Guid.NewGuid():N}");
        string folderA = Path.Combine(tempRoot, "ArtistA", "SharedAlbum");
        string folderB = Path.Combine(tempRoot, "ArtistB", "SharedAlbum");
        Directory.CreateDirectory(folderA);
        Directory.CreateDirectory(folderB);

        try
        {
            File.WriteAllText(Path.Combine(folderA, "10-TrackJ.mp3"), string.Empty);
            File.WriteAllText(Path.Combine(folderA, "2-TrackB.mp3"), string.Empty);
            File.WriteAllText(Path.Combine(folderB, "1-TrackA.mp3"), string.Empty);
            File.WriteAllText(Path.Combine(folderB, "3-TrackC.mp3"), string.Empty);

            string rootDrive = Path.GetPathRoot(tempRoot) ?? @"C:\";
            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Test USB",
                Type = MainViewModel.DeviceType.FileSystem,
                Drive = new DriveInfo(rootDrive),
                RootPath = tempRoot
            };

            // Act
            using var sut = CreateSut(device, tempRoot, new List<Album>());
            await sut.InitialLoadTask;

            // Assert 1: 初回ロード時はディレクトリ階層のみ取得され未読み込み状態であること
            Assert.False(sut.IsLoading);
            var album = Assert.Single(sut.DeviceAlbums);
            Assert.Equal("SharedAlbum", album.Title);
            Assert.Equal("Various Artists", album.Artist);
            Assert.False(album.IsTracksLoaded);
            Assert.Empty(album.Tracks);

            // Act 2: アルバムを展開してオンデマンド読み込みを実行
            album.IsExpanded = true;
            Assert.NotNull(album.ActiveTrackLoadTask);
            await album.ActiveTrackLoadTask!;

            // Assert 2: 展開後に複数フォルダ結合アルバムの収録楽曲が楽曲順へ整列されること
            Assert.True(album.IsTracksLoaded);
            Assert.Equal(
                new[] { "1-TrackA.mp3", "2-TrackB.mp3", "3-TrackC.mp3", "10-TrackJ.mp3" },
                album.Tracks.Select(t => t.Title).ToArray());
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// ファイルシステム機器からアルバム単位で PC ライブラリフォルダ配下へ逆転送した際、
    /// 既存同名ファイルは上書きされずスキップされ、1 曲欠落エラー時も残り曲が継続取り込みされ、
    /// 結果サマリ通知および PC ライブラリ自動再反映コールバックが発火することを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ImportAlbumAsync_ファイルシステム機器からライブラリ配下へ逆転送時_重複スキップとエラー継続のうえライブラリ自動反映されること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_ReverseFs_{Guid.NewGuid():N}");
        string deviceRoot = Path.Combine(tempRoot, "Device");
        string deviceAlbumDir = Path.Combine(deviceRoot, "ArtistR", "AlbumR");
        string pcLibraryDir = Path.Combine(tempRoot, "PcLibrary");
        string destSubDir = Path.Combine(pcLibraryDir, "Imported");
        Directory.CreateDirectory(deviceAlbumDir);
        Directory.CreateDirectory(destSubDir);

        string existingSrc = Path.Combine(deviceAlbumDir, "01_Exist.mp3");
        string missingSrc = Path.Combine(deviceAlbumDir, "02_Missing.mp3");
        string newSrc = Path.Combine(deviceAlbumDir, "03_New.flac");
        File.WriteAllText(existingSrc, "device-version");
        File.WriteAllText(newSrc, "device-flac-bytes");

        // PC 側に既存同名ファイルを配置して上書き防止を検証
        string pcExistingDir = Path.Combine(destSubDir, "ArtistR", "AlbumR");
        Directory.CreateDirectory(pcExistingDir);
        string pcExistingFile = Path.Combine(pcExistingDir, "01_Exist.mp3");
        File.WriteAllText(pcExistingFile, "pc-original-content");

        var settingsService = new FakeImportSettingsService(pcLibraryDir);
        string? refreshedPath = null;
        TransferResultSummary? capturedSummary = null;

        try
        {
            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Test USB",
                Type = MainViewModel.DeviceType.FileSystem,
                RootPath = deviceRoot
            };

            using var sut = CreateSut(
                device,
                deviceRoot,
                new List<Album>(),
                settingsService: settingsService,
                onLibraryRefreshRequested: path => refreshedPath = path,
                resolveMtpClient: null,
                selectDestinationFolder: _ => destSubDir,
                showImportResult: summary => capturedSummary = summary);
            await sut.InitialLoadTask;

            var deviceAlbum = new DeviceAlbum("AlbumR", "ArtistR", deviceAlbumDir);
            deviceAlbum.AddTrack(new DeviceTrack("01_Exist.mp3", "ArtistR", "AlbumR", existingSrc));
            deviceAlbum.AddTrack(new DeviceTrack("02_Missing.mp3", "ArtistR", "AlbumR", missingSrc));
            deviceAlbum.AddTrack(new DeviceTrack("03_New.flac", "ArtistR", "AlbumR", newSrc));

            // Act
            var summary = await sut.ImportAlbumAsync(deviceAlbum);

            // Assert
            Assert.NotNull(summary);
            Assert.Same(summary, capturedSummary);
            Assert.Equal("取り込み", summary!.OperationLabel);
            Assert.Equal(1, summary.SuccessCount);
            Assert.Equal(1, summary.SkippedCount);
            Assert.Equal(1, summary.FailedCount);
            Assert.False(summary.WasCancelled);
            Assert.Equal("pc-original-content", File.ReadAllText(pcExistingFile));
            Assert.Equal("device-flac-bytes", File.ReadAllText(Path.Combine(pcExistingDir, "03_New.flac")));
            Assert.Equal(destSubDir, refreshedPath);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// 登録済み PC ライブラリフォルダ以外の保存先へ曲単位で逆転送した場合、
    /// ファイルは正しくコピーされる一方でライブラリ自動再反映コールバックは発火しないことを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ImportTrackAsync_ライブラリフォルダ外へ曲単位逆転送時_取り込み成功しライブラリ再反映は発火しないこと()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_ReverseSingle_{Guid.NewGuid():N}");
        string deviceRoot = Path.Combine(tempRoot, "Device");
        string deviceAlbumDir = Path.Combine(deviceRoot, "SoloArtist", "SoloAlbum");
        string pcLibraryDir = Path.Combine(tempRoot, "PcLibrary");
        string outsideDir = Path.Combine(tempRoot, "ExternalExport");
        Directory.CreateDirectory(deviceAlbumDir);
        Directory.CreateDirectory(pcLibraryDir);
        Directory.CreateDirectory(outsideDir);

        string trackSrc = Path.Combine(deviceAlbumDir, "01_Solo.mp3");
        File.WriteAllText(trackSrc, "solo-track-data");

        var settingsService = new FakeImportSettingsService(pcLibraryDir);
        int refreshCount = 0;

        try
        {
            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Test USB",
                Type = MainViewModel.DeviceType.FileSystem,
                RootPath = deviceRoot
            };

            using var sut = CreateSut(
                device,
                deviceRoot,
                new List<Album>(),
                settingsService: settingsService,
                onLibraryRefreshRequested: _ => refreshCount++,
                resolveMtpClient: null,
                selectDestinationFolder: _ => outsideDir,
                showImportResult: _ => { });
            await sut.InitialLoadTask;

            var album = new DeviceAlbum("SoloAlbum", "SoloArtist", deviceAlbumDir);
            var track = new DeviceTrack("01_Solo.mp3", "SoloArtist", "SoloAlbum", trackSrc);
            album.AddTrack(track);
            sut.DeviceAlbums.Add(new DeviceAlbumItemViewModel(album));

            // Act
            var summary = await sut.ImportTrackAsync(track);

            // Assert
            Assert.NotNull(summary);
            Assert.Equal(1, summary!.SuccessCount);
            Assert.Equal(0, summary.FailedCount);
            Assert.Equal("solo-track-data", File.ReadAllText(Path.Combine(outsideDir, "SoloArtist", "SoloAlbum", "01_Solo.mp3")));
            Assert.Equal(0, refreshCount);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// MTP デバイスからのアルバム逆転送中に 2 曲目のダウンロードでキャンセル要求した場合、
    /// 1 曲目は正常保存され、2 曲目の不完全ファイルは残らず WasCancelled=true のサマリが通知されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ImportAlbumAsync_MTP機器からの逆転送中にキャンセル時_不完全ファイルが残らずキャンセルサマリが通知されること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_ReverseMtpCancel_{Guid.NewGuid():N}");
        string destDir = Path.Combine(tempRoot, "Dest");
        Directory.CreateDirectory(destDir);

        using var secondStarted = new ManualResetEventSlim(false);
        using var allowSecondFinish = new ManualResetEventSlim(false);

        var fakeMtp = new FakeImportMtpClient();
        fakeMtp.Connect();
        fakeMtp.AddFile(@"\Music\ArtistM\AlbumM\01.mp3", "mtp-track-1");
        fakeMtp.AddFile(@"\Music\ArtistM\AlbumM\02.mp3", "mtp-track-2-partial");
        fakeMtp.OnDownloadFile = (src, stream) =>
        {
            if (src.EndsWith("02.mp3", StringComparison.OrdinalIgnoreCase))
            {
                byte[] partial = System.Text.Encoding.UTF8.GetBytes("partial");
                stream.Write(partial, 0, partial.Length);
                secondStarted.Set();
                allowSecondFinish.Wait(TimeSpan.FromSeconds(5));
            }
        };

        TransferResultSummary? capturedSummary = null;

        try
        {
            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Fake MTP",
                Type = MainViewModel.DeviceType.MTP,
                RootPath = @"\"
            };

            using var sut = CreateSut(
                device,
                @"\Music",
                new List<Album>(),
                settingsService: null,
                onLibraryRefreshRequested: null,
                resolveMtpClient: _ => fakeMtp,
                selectDestinationFolder: _ => destDir,
                showImportResult: summary => capturedSummary = summary);
            await sut.InitialLoadTask;

            var album = new DeviceAlbum("AlbumM", "ArtistM", @"\Music\ArtistM\AlbumM");
            album.AddTrack(new DeviceTrack("01.mp3", "ArtistM", "AlbumM", @"\Music\ArtistM\AlbumM\01.mp3"));
            album.AddTrack(new DeviceTrack("02.mp3", "ArtistM", "AlbumM", @"\Music\ArtistM\AlbumM\02.mp3"));

            // Act
            var importTask = sut.ImportAlbumAsync(album);
            Assert.True(secondStarted.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(sut.CancelImportCommand.CanExecute(null));

            sut.CancelImportCommand.Execute(null);
            Assert.True(sut.IsCancellingImport);
            Assert.False(sut.CancelImportCommand.CanExecute(null));
            allowSecondFinish.Set();

            var summary = await importTask;

            // Assert
            Assert.NotNull(summary);
            Assert.Same(summary, capturedSummary);
            Assert.True(summary!.WasCancelled);
            Assert.Equal(1, summary.SuccessCount);
            Assert.Equal("mtp-track-1", File.ReadAllText(Path.Combine(destDir, "ArtistM", "AlbumM", "01.mp3")));
            Assert.False(File.Exists(Path.Combine(destDir, "ArtistM", "AlbumM", "02.mp3")));
            Assert.False(sut.IsImporting);
            Assert.False(sut.IsCancellingImport);
        }
        finally
        {
            allowSecondFinish.Set();
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// MTP 逆転送中にデバイス切断が発生した場合、回復不能エラーとして安全に中断され不完全ファイルが残らないことを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ImportTracksToPcAsync_MTP切断発生時_回復不能エラーで安全中断され不完全ファイルが残らないこと()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_ReverseMtpDisconnect_{Guid.NewGuid():N}");
        string destDir = Path.Combine(tempRoot, "Dest");
        Directory.CreateDirectory(destDir);

        var fakeMtp = new FakeImportMtpClient();
        fakeMtp.Connect();
        fakeMtp.AddFile(@"\Music\ArtistD\AlbumD\01.mp3", "track-1");
        fakeMtp.AddFile(@"\Music\ArtistD\AlbumD\02.mp3", "track-2");
        int downloadAttempts = 0;
        fakeMtp.OnDownloadFile = (_, _) =>
        {
            downloadAttempts++;
            fakeMtp.Disconnect();
            throw new IOException("MTP ケーブルが切断されました");
        };

        try
        {
            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Fake MTP",
                Type = MainViewModel.DeviceType.MTP,
                RootPath = @"\"
            };

            using var sut = CreateSut(
                device,
                @"\Music",
                new List<Album>(),
                settingsService: null,
                onLibraryRefreshRequested: null,
                resolveMtpClient: _ => fakeMtp,
                selectDestinationFolder: _ => destDir,
                showImportResult: _ => { });
            await sut.InitialLoadTask;

            var album = new DeviceAlbum("AlbumD", "ArtistD", @"\Music\ArtistD\AlbumD");
            var t1 = new DeviceTrack("01.mp3", "ArtistD", "AlbumD", @"\Music\ArtistD\AlbumD\01.mp3");
            var t2 = new DeviceTrack("02.mp3", "ArtistD", "AlbumD", @"\Music\ArtistD\AlbumD\02.mp3");

            // Act
            var summary = await sut.ImportTracksToPcAsync(new[] { (album, t1), (album, t2) }, destDir);

            // Assert
            Assert.True(summary.WasAbortedByFatalError);
            Assert.True(summary.HasFatalError);
            Assert.Equal(0, summary.SuccessCount);
            Assert.Equal(1, summary.FailedCount);
            Assert.Equal(1, downloadAttempts);
            Assert.False(File.Exists(Path.Combine(destDir, "ArtistD", "AlbumD", "01.mp3")));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// FileSystem 逆転送で転送元ルートが開始前に不在または途中で消失した場合、回復不能エラーとして安全中断されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ImportTracksToPcAsync_FileSystem転送元ルート不在時_回復不能エラーで安全中断されること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_ReverseFsDisconnect_{Guid.NewGuid():N}");
        string missingDeviceRoot = Path.Combine(tempRoot, "RemovedUsb");
        string activeDeviceRoot = Path.Combine(tempRoot, "ActiveUsb");
        string activeAlbumDir = Path.Combine(activeDeviceRoot, "ArtistX", "AlbumX");
        string destDir = Path.Combine(tempRoot, "Dest");
        Directory.CreateDirectory(activeAlbumDir);
        Directory.CreateDirectory(destDir);

        string track1Path = Path.Combine(activeAlbumDir, "01.mp3");
        string track2Path = Path.Combine(activeAlbumDir, "02.mp3");
        string track3Path = Path.Combine(activeAlbumDir, "03.mp3");
        File.WriteAllText(track1Path, "track1-data");
        File.WriteAllText(track2Path, "track2-data");
        File.WriteAllText(track3Path, "track3-data");

        try
        {
            // ケース 1: 開始前から転送元ルートが不在
            var missingDevice = new MainViewModel.DeviceViewModel
            {
                Name = "Removed USB",
                Type = MainViewModel.DeviceType.FileSystem,
                RootPath = missingDeviceRoot
            };
            using var missingSut = CreateSut(
                missingDevice,
                missingDeviceRoot,
                new List<Album>(),
                settingsService: null,
                onLibraryRefreshRequested: null,
                resolveMtpClient: null,
                selectDestinationFolder: _ => destDir,
                showImportResult: _ => { });
            await missingSut.InitialLoadTask;

            var missingAlbum = new DeviceAlbum("AlbumX", "ArtistX", Path.Combine(missingDeviceRoot, "ArtistX", "AlbumX"));
            var missingTrack = new DeviceTrack("01.mp3", "ArtistX", "AlbumX", Path.Combine(missingDeviceRoot, "ArtistX", "AlbumX", "01.mp3"));

            var preDisconnectedSummary = await missingSut.ImportTracksToPcAsync(new[] { (missingAlbum, missingTrack) }, destDir);
            Assert.True(preDisconnectedSummary.WasAbortedByFatalError);
            Assert.Equal(0, preDisconnectedSummary.SuccessCount);

            // ケース 2: 1 曲目完了後に転送元ルートが消失（USB 抜去相当）
            var activeDevice = new MainViewModel.DeviceViewModel
            {
                Name = "Active USB",
                Type = MainViewModel.DeviceType.FileSystem,
                RootPath = activeDeviceRoot
            };
            using var activeSut = CreateSut(
                activeDevice,
                activeDeviceRoot,
                new List<Album>(),
                settingsService: null,
                onLibraryRefreshRequested: null,
                resolveMtpClient: null,
                selectDestinationFolder: _ => destDir,
                showImportResult: _ => { });
            await activeSut.InitialLoadTask;

            var activeAlbum = new DeviceAlbum("AlbumX", "ArtistX", activeAlbumDir);
            var t1 = new DeviceTrack("01.mp3", "ArtistX", "AlbumX", track1Path);
            var t2 = new DeviceTrack("02.mp3", "ArtistX", "AlbumX", track2Path);
            var t3 = new DeviceTrack("03.mp3", "ArtistX", "AlbumX", track3Path);

            bool removedRoot = false;
            var disconnectProgress = new SyncTestProgress<TransferProgressInfo>(info =>
            {
                if (!removedRoot && info.CurrentCount == 1 && info.Percent > 0)
                {
                    removedRoot = true;
                    Directory.Delete(activeDeviceRoot, recursive: true);
                }
            });

            var midDisconnectedSummary = await activeSut.ImportTracksToPcAsync(
                new[] { (activeAlbum, t1), (activeAlbum, t2), (activeAlbum, t3) },
                destDir,
                disconnectProgress);

            Assert.True(midDisconnectedSummary.WasAbortedByFatalError);
            Assert.Equal(1, midDisconnectedSummary.SuccessCount);
            Assert.Equal(1, midDisconnectedSummary.FailedCount);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// FileSystem 逆転送の途中でキャンセルした場合、2 曲目の不完全ファイルが残らず WasCancelled=true で安全終了することを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ImportTracksToPcAsync_FileSystem逆転送途中キャンセル時_不完全ファイルが残らないこと()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_ReverseFsCancel_{Guid.NewGuid():N}");
        string deviceRoot = Path.Combine(tempRoot, "Device");
        string albumDir = Path.Combine(deviceRoot, "ArtistC", "AlbumC");
        string destDir = Path.Combine(tempRoot, "Dest");
        Directory.CreateDirectory(albumDir);
        Directory.CreateDirectory(destDir);

        string track1Path = Path.Combine(albumDir, "01.wav");
        string track2Path = Path.Combine(albumDir, "02.wav");
        File.WriteAllBytes(track1Path, new byte[64 * 1024]);
        File.WriteAllBytes(track2Path, new byte[512 * 1024]);

        try
        {
            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Test USB",
                Type = MainViewModel.DeviceType.FileSystem,
                RootPath = deviceRoot
            };
            using var sut = CreateSut(
                device,
                deviceRoot,
                new List<Album>(),
                settingsService: null,
                onLibraryRefreshRequested: null,
                resolveMtpClient: null,
                selectDestinationFolder: _ => destDir,
                showImportResult: _ => { });
            await sut.InitialLoadTask;

            var album = new DeviceAlbum("AlbumC", "ArtistC", albumDir);
            var t1 = new DeviceTrack("01.wav", "ArtistC", "AlbumC", track1Path);
            var t2 = new DeviceTrack("02.wav", "ArtistC", "AlbumC", track2Path);

            using var cts = new CancellationTokenSource();
            var progress = new SyncTestProgress<TransferProgressInfo>(info =>
            {
                if (info.CurrentFileName == "02.wav" && info.PhaseText == "取り込み中...")
                {
                    cts.Cancel();
                }
            });

            // Act
            var summary = await sut.ImportTracksToPcAsync(new[] { (album, t1), (album, t2) }, destDir, progress, cts.Token);

            // Assert
            Assert.True(summary.WasCancelled);
            Assert.Equal(1, summary.SuccessCount);
            Assert.True(File.Exists(Path.Combine(destDir, "ArtistC", "AlbumC", "01.wav")));
            Assert.False(File.Exists(Path.Combine(destDir, "ArtistC", "AlbumC", "02.wav")));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// CancelImport(suppressResultDialog: true) を呼び出した場合、結果通知およびライブラリ再反映が抑止され、
    /// ActiveImportTask で進行中バックグラウンドタスクの完了を追跡できることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task CancelImport_抑止フラグ有効時_結果通知とライブラリ再反映が抑止されActiveImportTaskで完了追跡できること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_ReverseSuppress_{Guid.NewGuid():N}");
        string pcLibraryDir = Path.Combine(tempRoot, "PcLibrary");
        Directory.CreateDirectory(pcLibraryDir);

        using var downloadStarted = new ManualResetEventSlim(false);
        using var allowDownloadFinish = new ManualResetEventSlim(false);

        var fakeMtp = new FakeImportMtpClient();
        fakeMtp.Connect();
        fakeMtp.AddFile(@"\Music\ArtistS\AlbumS\01.mp3", "track-1");
        fakeMtp.AddFile(@"\Music\ArtistS\AlbumS\02.mp3", "track-2");
        fakeMtp.OnDownloadFile = (src, _) =>
        {
            if (src.EndsWith("02.mp3", StringComparison.OrdinalIgnoreCase))
            {
                downloadStarted.Set();
                allowDownloadFinish.Wait(TimeSpan.FromSeconds(5));
            }
        };

        int resultDialogCalls = 0;
        int refreshCalls = 0;

        try
        {
            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Fake MTP",
                Type = MainViewModel.DeviceType.MTP,
                RootPath = @"\"
            };

            using var sut = CreateSut(
                device,
                @"\Music",
                new List<Album>(),
                settingsService: new FakeImportSettingsService(pcLibraryDir),
                onLibraryRefreshRequested: _ => refreshCalls++,
                resolveMtpClient: _ => fakeMtp,
                selectDestinationFolder: _ => pcLibraryDir,
                showImportResult: _ => resultDialogCalls++);
            await sut.InitialLoadTask;

            var album = new DeviceAlbum("AlbumS", "ArtistS", @"\Music\ArtistS\AlbumS");
            album.AddTrack(new DeviceTrack("01.mp3", "ArtistS", "AlbumS", @"\Music\ArtistS\AlbumS\01.mp3"));
            album.AddTrack(new DeviceTrack("02.mp3", "ArtistS", "AlbumS", @"\Music\ArtistS\AlbumS\02.mp3"));

            // Act
            var importTask = sut.ImportAlbumAsync(album);
            Assert.True(downloadStarted.Wait(TimeSpan.FromSeconds(5)));

            Task? trackedTask = sut.ActiveImportTask;
            Assert.NotNull(trackedTask);
            Assert.False(trackedTask!.IsCompleted);

            sut.CancelImport(suppressResultDialog: true);
            allowDownloadFinish.Set();

            var summary = await importTask;
            await trackedTask;

            // Assert
            Assert.NotNull(summary);
            Assert.True(summary!.WasCancelled);
            Assert.Equal(1, summary.SuccessCount);
            Assert.Equal(0, resultDialogCalls);
            Assert.Equal(0, refreshCalls);
            Assert.Null(sut.ActiveImportTask);
        }
        finally
        {
            allowDownloadFinish.Set();
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    private sealed class SyncTestProgress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;

        public SyncTestProgress(Action<T> handler) => _handler = handler;

        public void Report(T value) => _handler(value);
    }

    private sealed class FakeImportSettingsService : ISettingsService
    {
        private AppSettings _settings;
        private AudioEffector.Application.Settings.SystemAppSettings _systemSettings = AudioEffector.Application.Settings.SystemAppSettings.Default;

        public FakeImportSettingsService(string lastLibraryPath)
        {
            _settings = AppSettings.Default.WithLibrary(lib => lib.WithLastLibraryPath(lastLibraryPath));
        }

        public Task<AppSettings> LoadSettingsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(_settings);

        public Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            _settings = settings;
            return Task.CompletedTask;
        }

        public Task UpdateSettingsAsync(Func<AppSettings, AppSettings> update, CancellationToken cancellationToken = default)
        {
            _settings = update(_settings);
            return Task.CompletedTask;
        }

        public Task<AudioEffector.Application.Settings.SystemAppSettings> LoadSystemSettingsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(_systemSettings);

        public Task SaveSystemSettingsAsync(AudioEffector.Application.Settings.SystemAppSettings settings, CancellationToken cancellationToken = default)
        {
            _systemSettings = settings;
            return Task.CompletedTask;
        }

        public Task UpdateSystemSettingsAsync(Func<AudioEffector.Application.Settings.SystemAppSettings, AudioEffector.Application.Settings.SystemAppSettings> update, CancellationToken cancellationToken = default)
        {
            _systemSettings = update(_systemSettings);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeImportMtpClient : DeviceBrowserViewModel.IMtpDeviceClient
    {
        private readonly object _sync = new();
        private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
        private bool _isConnected;

        public Action<string, Stream>? OnDownloadFile { get; set; }

        public Func<string, IEnumerable<string>>? OnGetDirectories { get; set; }

        public Func<string, IEnumerable<string>>? OnGetFiles { get; set; }

        public bool IsConnected
        {
            get
            {
                lock (_sync)
                {
                    return _isConnected;
                }
            }
        }

        public void Connect()
        {
            lock (_sync)
            {
                _isConnected = true;
            }
        }

        public void Disconnect()
        {
            lock (_sync)
            {
                _isConnected = false;
            }
        }

        public void AddFile(string path, string content)
        {
            lock (_sync)
            {
                _files[path] = content;
            }
        }

        public bool DirectoryExists(string path) => true;

        public void CreateDirectory(string path)
        {
        }

        public IEnumerable<string> GetDirectories(string path)
            => OnGetDirectories != null ? OnGetDirectories(path) : Array.Empty<string>();

        public IEnumerable<string> GetFiles(string path)
            => OnGetFiles != null ? OnGetFiles(path) : Array.Empty<string>();

        public bool FileExists(string path)
        {
            lock (_sync)
            {
                return _files.ContainsKey(path);
            }
        }

        public void DeleteFile(string path)
        {
            lock (_sync)
            {
                _files.Remove(path);
            }
        }

        public void UploadFile(string sourceFilePath, string destinationFilePath)
        {
        }

        public void DownloadFile(string sourceFilePath, Stream outputStream)
        {
            OnDownloadFile?.Invoke(sourceFilePath, outputStream);
            string content;
            lock (_sync)
            {
                if (!_files.TryGetValue(sourceFilePath, out content!))
                {
                    throw new FileNotFoundException("MTP file not found.", sourceFilePath);
                }
            }

            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(content);
            outputStream.Write(bytes, 0, bytes.Length);
        }
    }

    /// <summary>
    /// トラック削除確認ダイアログで「いいえ」を選択した場合、日本語の破壊的操作確認が表示されファイルと一覧が保持されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ExecuteDeleteTrackAsync_確認ダイアログでいいえ選択時_ファイルも一覧も削除されないこと()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ae-devmgr-del-{Guid.NewGuid():N}");
        string albumDir = Path.Combine(tempRoot, "Artist", "Album");
        Directory.CreateDirectory(albumDir);
        string trackFile = Path.Combine(albumDir, "01.mp3");
        File.WriteAllText(trackFile, "dummy");

        try
        {
            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Test USB",
                Type = MainViewModel.DeviceType.FileSystem,
                RootPath = tempRoot
            };
            var dialogService = new FakeDialogService { ConfirmationResult = false };
            using var sut = CreateSut(device, tempRoot, new List<Album>(), dialogService: dialogService);
            await sut.InitialLoadTask;

            var track = new DeviceTrack("Track 1", "Artist", "Album", trackFile);
            var album = new DeviceAlbum("Album", "Artist", albumDir, new[] { track });
            var albumVm = new DeviceAlbumItemViewModel(album);
            sut.DeviceAlbums.Clear();
            sut.DeviceAlbums.Add(albumVm);

            // Act
            await sut.ExecuteDeleteTrackAsync(albumVm.Tracks[0]);

            // Assert
            Assert.True(File.Exists(trackFile));
            Assert.Single(albumVm.Tracks);
            Assert.Single(album.Tracks);
            var call = Assert.Single(dialogService.Calls);
            Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
            Assert.Equal("トラック削除の確認", call.Title);
            Assert.Contains("Track 1", call.Message);
            Assert.True(call.IsDestructive);
            Assert.Equal(DialogIcon.Warning, call.Icon);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// トラック削除確認ダイアログで「はい」を選択した場合、ファイルおよび一覧から削除されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ExecuteDeleteTrackAsync_確認ダイアログではい選択時_ファイルと一覧が削除されること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ae-devmgr-del-{Guid.NewGuid():N}");
        string albumDir = Path.Combine(tempRoot, "Artist", "Album");
        Directory.CreateDirectory(albumDir);
        string trackFile1 = Path.Combine(albumDir, "01.mp3");
        string trackFile2 = Path.Combine(albumDir, "02.mp3");
        File.WriteAllText(trackFile1, "dummy1");
        File.WriteAllText(trackFile2, "dummy2");

        try
        {
            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Test USB",
                Type = MainViewModel.DeviceType.FileSystem,
                RootPath = tempRoot
            };
            var dialogService = new FakeDialogService { ConfirmationResult = true };
            using var sut = CreateSut(device, tempRoot, new List<Album>(), dialogService: dialogService);
            await sut.InitialLoadTask;

            var track1 = new DeviceTrack("Track 1", "Artist", "Album", trackFile1);
            var track2 = new DeviceTrack("Track 2", "Artist", "Album", trackFile2);
            var album = new DeviceAlbum("Album", "Artist", albumDir, new[] { track1, track2 });
            var albumVm = new DeviceAlbumItemViewModel(album);
            sut.DeviceAlbums.Clear();
            sut.DeviceAlbums.Add(albumVm);

            // Act
            await sut.ExecuteDeleteTrackAsync(albumVm.Tracks[0]);

            // Assert
            Assert.False(File.Exists(trackFile1));
            Assert.True(File.Exists(trackFile2));
            Assert.Single(albumVm.Tracks);
            Assert.Single(album.Tracks);
            Assert.Single(dialogService.Calls);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// アルバム削除確認ダイアログで「いいえ」を選択した場合、日本語確認が表示されアルバムが削除されないことを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ExecuteDeleteAlbum_確認ダイアログでいいえ選択時_アルバムが削除されないこと()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ae-devmgr-albdel-{Guid.NewGuid():N}");
        string albumDir = Path.Combine(tempRoot, "Artist", "Album");
        Directory.CreateDirectory(albumDir);
        string trackFile = Path.Combine(albumDir, "01.mp3");
        File.WriteAllText(trackFile, "dummy");

        try
        {
            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Test USB",
                Type = MainViewModel.DeviceType.FileSystem,
                RootPath = tempRoot
            };
            var dialogService = new FakeDialogService { ConfirmationResult = false };
            using var sut = CreateSut(device, tempRoot, new List<Album>(), dialogService: dialogService);
            await sut.InitialLoadTask;

            var track = new DeviceTrack("Track 1", "Artist", "Target Album", trackFile);
            var album = new DeviceAlbum("Target Album", "Artist", albumDir, new[] { track });
            var albumVm = new DeviceAlbumItemViewModel(album);
            sut.DeviceAlbums.Clear();
            sut.DeviceAlbums.Add(albumVm);

            // Act
            await sut.ExecuteDeleteAlbum(albumVm, skipConfirm: false);

            // Assert
            Assert.True(Directory.Exists(albumDir));
            Assert.Single(sut.DeviceAlbums);
            var call = Assert.Single(dialogService.Calls);
            Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
            Assert.Equal("アルバム削除の確認", call.Title);
            Assert.Contains("Target Album", call.Message);
            Assert.True(call.IsDestructive);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// PC 逆転送が失敗・スキップ 0 件で完全成功した場合、結果ダイアログを開かず IToastService.ShowSuccess で通知されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ExecuteImportTrackAsync_完全成功かつIToastService注入時_Successトーストが発行されること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ae-devmgr-toast-{Guid.NewGuid():N}");
        string deviceDir = Path.Combine(tempRoot, "Device");
        string albumDir = Path.Combine(deviceDir, "Artist T", "Album T");
        string destDir = Path.Combine(tempRoot, "PC");
        Directory.CreateDirectory(albumDir);
        Directory.CreateDirectory(destDir);
        string trackFile = Path.Combine(albumDir, "01.mp3");
        File.WriteAllText(trackFile, "mp3-bytes");

        try
        {
            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Test USB",
                Type = MainViewModel.DeviceType.FileSystem,
                RootPath = deviceDir
            };
            using var toastService = new FakeToastService();
            using var sut = CreateSut(
                device,
                deviceDir,
                new List<Album>(),
                settingsService: null,
                onLibraryRefreshRequested: null,
                resolveMtpClient: null,
                selectDestinationFolder: _ => destDir,
                showImportResult: null,
                toastService: toastService);
            await sut.InitialLoadTask;

            var deviceAlbum = new DeviceAlbum("Album T", "Artist T", albumDir);
            deviceAlbum.AddTrack(new DeviceTrack("01.mp3", "Artist T", "Album T", trackFile));

            // Act
            TransferResultSummary? summary = await sut.ImportAlbumAsync(deviceAlbum);

            // Assert
            Assert.NotNull(summary);
            Assert.Equal(1, summary!.SuccessCount);
            Assert.Equal(0, summary.SkippedCount);
            Assert.Equal(0, summary.FailedCount);
            var toast = Assert.Single(toastService.Calls);
            Assert.Equal(ToastType.Success, toast.Type);
            Assert.Contains("1 曲", toast.Message);
            Assert.Contains("取り込みが完了しました", toast.Message);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// 起動時 LoadAlbumsAsync では GetFiles を呼び出さず、Expander 展開時にのみ対象アルバムの GetFiles が1回呼ばれ、
    /// 再展開時はキャッシュ再利用され、空フォルダ展開時は 0 曲として確定することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task LoadAlbumsAsync_展開時オンデマンド読込とキャッシュ再利用および空フォルダ確定が正しく機能すること()
    {
        // Arrange
        var getFilesCalls = new List<string>();
        var fakeMtp = new FakeImportMtpClient();
        fakeMtp.Connect();
        fakeMtp.OnGetDirectories = path => path switch
        {
            @"\Music" => new[] { @"\Music\ArtistA", @"\Music\ArtistB" },
            @"\Music\ArtistA" => new[] { @"\Music\ArtistA\AlbumOne" },
            @"\Music\ArtistB" => new[] { @"\Music\ArtistB\EmptyAlbum" },
            _ => Array.Empty<string>()
        };
        fakeMtp.OnGetFiles = path =>
        {
            getFilesCalls.Add(path);
            return path switch
            {
                @"\Music\ArtistA\AlbumOne" => new[]
                {
                    @"\Music\ArtistA\AlbumOne\10.mp3",
                    @"\Music\ArtistA\AlbumOne\2.mp3"
                },
                _ => Array.Empty<string>()
            };
        };

        var device = new MainViewModel.DeviceViewModel
        {
            Name = "Fake MTP",
            Type = MainViewModel.DeviceType.MTP,
            RootPath = @"\"
        };

        // Act 1: 初期読み込み
        using var sut = CreateSut(device, @"\Music", new List<Album>(), resolveMtpClient: _ => fakeMtp);
        await sut.InitialLoadTask;

        // Assert 1: 初期読み込みでは GetFiles が 0 回
        Assert.Empty(getFilesCalls);
        Assert.Equal(2, sut.DeviceAlbums.Count);
        var albumOne = Assert.Single(sut.DeviceAlbums, a => a.Title == "AlbumOne");
        var emptyAlbum = Assert.Single(sut.DeviceAlbums, a => a.Title == "EmptyAlbum");
        Assert.False(albumOne.IsTracksLoaded);
        Assert.False(emptyAlbum.IsTracksLoaded);

        // Act 2: AlbumOne を展開
        albumOne.IsExpanded = true;
        Assert.NotNull(albumOne.ActiveTrackLoadTask);
        await albumOne.ActiveTrackLoadTask!;

        // Assert 2: AlbumOne のみ GetFiles が 1 回呼ばれ自然順整列される
        Assert.Single(getFilesCalls);
        Assert.Equal(@"\Music\ArtistA\AlbumOne", getFilesCalls[0]);
        Assert.True(albumOne.IsTracksLoaded);
        Assert.Equal(new[] { "2.mp3", "10.mp3" }, albumOne.Tracks.Select(t => t.Title).ToArray());

        // Act 3: 閉じて再展開（キャッシュ再利用で GetFiles は増えない）
        albumOne.IsExpanded = false;
        albumOne.IsExpanded = true;
        await sut.EnsureAlbumTracksLoadedAsync(albumOne);
        Assert.Single(getFilesCalls);

        // Act 4: 空フォルダを展開
        emptyAlbum.IsExpanded = true;
        Assert.NotNull(emptyAlbum.ActiveTrackLoadTask);
        await emptyAlbum.ActiveTrackLoadTask!;

        // Assert 4: 空フォルダが 0 曲として確定
        Assert.Equal(2, getFilesCalls.Count);
        Assert.True(emptyAlbum.IsTracksLoaded);
        Assert.True(emptyAlbum.IsTracksEmpty);
        Assert.Equal("0 tracks", emptyAlbum.TrackCountText);
    }

    /// <summary>
    /// 未展開（未読み込み）のままアルバム削除を実行した場合でも、対象アルバムフォルダおよび
    /// 空になった親アーティストフォルダが安全に削除されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ExecuteDeleteAlbum_未展開アルバム削除時_アルバムフォルダと空の親アーティストフォルダが削除されること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ae-devmgr-lazy-del-{Guid.NewGuid():N}");
        string artistDir = Path.Combine(tempRoot, "SoloArtist");
        string albumDir = Path.Combine(artistDir, "UnexpandedAlbum");
        Directory.CreateDirectory(albumDir);
        File.WriteAllText(Path.Combine(albumDir, "01.mp3"), "audio-bytes");

        try
        {
            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Test USB",
                Type = MainViewModel.DeviceType.FileSystem,
                RootPath = tempRoot
            };
            var dialogService = new FakeDialogService { ConfirmationResult = true };
            using var sut = CreateSut(device, tempRoot, new List<Album>(), dialogService: dialogService);
            await sut.InitialLoadTask;

            var albumVm = Assert.Single(sut.DeviceAlbums);
            Assert.False(albumVm.IsTracksLoaded);
            Assert.Empty(albumVm.Tracks);

            // Act: 未展開のまま削除
            await sut.ExecuteDeleteAlbum(albumVm, skipConfirm: false);

            // Assert
            Assert.Empty(sut.DeviceAlbums);
            Assert.False(Directory.Exists(albumDir));
            Assert.False(Directory.Exists(artistDir));
            Assert.True(Directory.Exists(tempRoot));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// 未展開（未読み込み）のアルバムに対して PC 逆取り込み（ImportAlbumAsync）を実行した場合、
    /// 直前にオンデマンド読み込みが行われて正常にインポートされることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ImportAlbumAsync_未展開アルバム指定時_直前にオンデマンド読込して正常に逆取り込みされること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ae-devmgr-lazy-imp-{Guid.NewGuid():N}");
        string deviceRoot = Path.Combine(tempRoot, "Device");
        string albumDir = Path.Combine(deviceRoot, "LazyArtist", "LazyAlbum");
        string destDir = Path.Combine(tempRoot, "Dest");
        Directory.CreateDirectory(albumDir);
        Directory.CreateDirectory(destDir);
        File.WriteAllText(Path.Combine(albumDir, "01_Lazy.mp3"), "lazy-audio-1");
        File.WriteAllText(Path.Combine(albumDir, "02_Lazy.flac"), "lazy-audio-2");

        try
        {
            var device = new MainViewModel.DeviceViewModel
            {
                Name = "Test USB",
                Type = MainViewModel.DeviceType.FileSystem,
                RootPath = deviceRoot
            };
            TransferResultSummary? capturedSummary = null;
            using var sut = CreateSut(
                device,
                deviceRoot,
                new List<Album>(),
                selectDestinationFolder: _ => destDir,
                showImportResult: s => capturedSummary = s);
            await sut.InitialLoadTask;

            var albumVm = Assert.Single(sut.DeviceAlbums);
            Assert.False(albumVm.IsTracksLoaded);
            Assert.Empty(albumVm.Tracks);

            // Act: 未展開のまま逆取り込み実行
            var summary = await sut.ImportAlbumAsync(albumVm.Model);

            // Assert
            Assert.NotNull(summary);
            Assert.Same(summary, capturedSummary);
            Assert.True(albumVm.IsTracksLoaded);
            Assert.Equal(2, albumVm.Tracks.Count);
            Assert.Equal(2, summary!.SuccessCount);
            Assert.Equal(0, summary.FailedCount);
            Assert.Equal("lazy-audio-1", File.ReadAllText(Path.Combine(destDir, "LazyArtist", "LazyAlbum", "01_Lazy.mp3")));
            Assert.Equal("lazy-audio-2", File.ReadAllText(Path.Combine(destDir, "LazyArtist", "LazyAlbum", "02_Lazy.flac")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// アルバム展開時のオンデマンド読み込みで GetFiles() が失敗した場合、エラーダイアログが表示され
    /// IsTracksLoaded が false のまま維持され、再展開によりリトライ成功することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task LoadAlbumsAsync_展開時GetFiles失敗時にエラー通知され再展開でリトライ成功すること()
    {
        // Arrange
        bool shouldFail = true;
        var fakeMtp = new FakeImportMtpClient();
        fakeMtp.Connect();
        fakeMtp.OnGetDirectories = path => path switch
        {
            @"\Music" => new[] { @"\Music\ArtistR" },
            @"\Music\ArtistR" => new[] { @"\Music\ArtistR\RetryAlbum" },
            _ => Array.Empty<string>()
        };
        fakeMtp.OnGetFiles = path =>
        {
            if (shouldFail)
            {
                throw new IOException("MTP transient error");
            }

            return new[] { @"\Music\ArtistR\RetryAlbum\01_Recovered.mp3" };
        };

        var dialogService = new FakeDialogService();
        var device = new MainViewModel.DeviceViewModel
        {
            Name = "Fake MTP",
            Type = MainViewModel.DeviceType.MTP,
            RootPath = @"\"
        };

        using var sut = CreateSut(
            device,
            @"\Music",
            new List<Album>(),
            resolveMtpClient: _ => fakeMtp,
            dialogService: dialogService);
        await sut.InitialLoadTask;

        var albumVm = Assert.Single(sut.DeviceAlbums);

        // Act 1: 初回展開で失敗
        albumVm.IsExpanded = true;
        Assert.NotNull(albumVm.ActiveTrackLoadTask);
        await albumVm.ActiveTrackLoadTask!;

        // Assert 1: エラー通知され、未読み込み状態が維持される（0 tracks 確定しない）
        Assert.False(albumVm.IsTracksLoaded);
        Assert.False(albumVm.IsTracksLoading);
        Assert.Empty(albumVm.Tracks);
        var errorCall = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowError), errorCall.MethodName);

        // Act 2: 復旧後に閉じて再展開してリトライ
        shouldFail = false;
        albumVm.IsExpanded = false;
        albumVm.IsExpanded = true;
        Assert.NotNull(albumVm.ActiveTrackLoadTask);
        await albumVm.ActiveTrackLoadTask!;

        // Assert 2: 正常に読み込まれる
        Assert.True(albumVm.IsTracksLoaded);
        var track = Assert.Single(albumVm.Tracks);
        Assert.Equal("01_Recovered.mp3", track.Title);
    }

    /// <summary>
    /// クライアント一時未解決（client == null による同期完了経路）で展開読み込みが終了した場合でも
    /// 進行中タスク辞書に完了済みタスクが残留せず、復旧後の再展開で正常読み込みできることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task EnsureAlbumTracksLoadedAsync_クライアント解決失敗で同期終了しても再読込不能にならず復旧後に取得できること()
    {
        // Arrange
        bool returnNullClient = false;
        var fakeMtp = new FakeImportMtpClient();
        fakeMtp.Connect();
        fakeMtp.OnGetDirectories = path => path switch
        {
            @"\Music" => new[] { @"\Music\ArtistN" },
            @"\Music\ArtistN" => new[] { @"\Music\ArtistN\NullClientAlbum" },
            _ => Array.Empty<string>()
        };
        fakeMtp.OnGetFiles = _ => new[] { @"\Music\ArtistN\NullClientAlbum\01_Back.mp3" };

        var device = new MainViewModel.DeviceViewModel
        {
            Name = "Fake MTP",
            Type = MainViewModel.DeviceType.MTP,
            RootPath = @"\"
        };

        using var sut = CreateSut(
            device,
            @"\Music",
            new List<Album>(),
            resolveMtpClient: _ => returnNullClient ? null : fakeMtp);
        await sut.InitialLoadTask;

        var albumVm = Assert.Single(sut.DeviceAlbums);

        // Act 1: クライアント一時解決失敗（同期完了経路）
        returnNullClient = true;
        await sut.EnsureAlbumTracksLoadedAsync(albumVm);

        // Assert 1: 未読み込みのまま維持される
        Assert.False(albumVm.IsTracksLoaded);
        Assert.False(albumVm.IsTracksLoading);

        // Act 2: クライアント復旧後に再度読み込み要求（辞書に残留していなければ再実行される）
        returnNullClient = false;
        await sut.EnsureAlbumTracksLoadedAsync(albumVm);

        // Assert 2: 正常に楽曲が取得される
        Assert.True(albumVm.IsTracksLoaded);
        var track = Assert.Single(albumVm.Tracks);
        Assert.Equal("01_Back.mp3", track.Title);
    }

    /// <summary>
    /// ファイル削除およびアルバム削除で英語生例外が発生した際、ダイアログ本文に生英語が露出せず日本語メッセージが表示され、
    /// 折りたたみ詳細エリアに元の例外詳細が渡されることを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task DeleteTrackAndAlbum_英語生例外発生時_本文に生英語を露出せず日本語メッセージと詳細を渡すこと()
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = true };
        var fileSystemMock = new Mock<IFileSystemService>();
        fileSystemMock.Setup(fs => fs.DirectoryExists(It.IsAny<string?>())).Returns(true);
        fileSystemMock.Setup(fs => fs.FileExists(It.IsAny<string?>())).Returns(true);
        fileSystemMock.Setup(fs => fs.GetFiles(It.IsAny<string>())).Returns(Array.Empty<string>());
        fileSystemMock.Setup(fs => fs.GetDirectories(It.IsAny<string>())).Returns(Array.Empty<string>());
        fileSystemMock.Setup(fs => fs.DeleteFile(It.IsAny<string>()))
            .Throws(new UnauthorizedAccessException("Access to device file denied."));

        string rootDrive = Path.GetPathRoot(Path.GetTempPath()) ?? @"C:\";
        var device = new MainViewModel.DeviceViewModel
        {
            Name = "Test USB",
            Type = MainViewModel.DeviceType.FileSystem,
            Drive = new DriveInfo(rootDrive),
            RootPath = rootDrive,
        };

        var transferService = new DataTransferApplicationService(
            new Mock<AudioEffector.Application.Ports.IDeviceTransferGateway>().Object,
            fileSystemService: fileSystemMock.Object);

        using var sut = new DeviceManagerViewModel(
            device,
            rootDrive,
            pcAlbums: new List<Album>(),
            settingsService: null,
            onLibraryRefreshRequested: null,
            resolveMtpClient: null,
            selectDestinationFolder: null,
            showImportResult: null,
            dialogService: dialogService,
            fileSystemService: fileSystemMock.Object,
            dataTransferService: transferService);
        await sut.InitialLoadTask;

        // Act (ファイル削除失敗)
        dialogService.Calls.Clear();
        var track = new DeviceTrack("01.mp3", "Artist", "Album", Path.Combine(rootDrive, "01.mp3"));
        await sut.ExecuteDeleteTrackAsync(track);

        // Assert (ファイル削除失敗)
        var trackDeleteError = dialogService.Calls.Find(c => c.MethodName == nameof(IDialogService.ShowError));
        Assert.NotNull(trackDeleteError);
        Assert.Equal("削除エラー", trackDeleteError!.Title);
        Assert.Contains("ファイルの削除に失敗しました。", trackDeleteError.Message);
        Assert.DoesNotContain("Access to device file denied.", trackDeleteError.Message);
        Assert.NotNull(trackDeleteError.Details);
        Assert.Contains("Access to device file denied.", trackDeleteError.Details);

        // Act (アルバム削除失敗)
        dialogService.Calls.Clear();
        fileSystemMock.Setup(fs => fs.DeleteDirectory(It.IsAny<string>(), It.IsAny<bool>()))
            .Throws(new IOException("The device is not ready.", unchecked((int)0x80070015)));
        string albumDir = Path.Combine(rootDrive, "Artist", "Album");
        var albumTrack = new DeviceTrack("01.mp3", "Artist", "Album", Path.Combine(albumDir, "01.mp3"));
        var album = new DeviceAlbum("Album", "Artist", albumDir);
        album.AddTrack(albumTrack);
        await sut.ExecuteDeleteAlbum(album, skipConfirm: true);

        // Assert (アルバム削除失敗)
        var albumDeleteError = dialogService.Calls.Find(c => c.MethodName == nameof(IDialogService.ShowError));
        Assert.NotNull(albumDeleteError);
        Assert.Equal("削除エラー", albumDeleteError!.Title);
        Assert.Contains("アルバムの削除に失敗しました。", albumDeleteError.Message);
        Assert.DoesNotContain("The device is not ready.", albumDeleteError.Message);
        Assert.NotNull(albumDeleteError.Details);
        Assert.Contains("The device is not ready.", albumDeleteError.Details);
    }

    /// <summary>
    /// アルバム展開時のオンデマンド楽曲読み込みで英語 IO 例外または COM 例外が発生した際、
    /// ダイアログ本文に生例外文字列が露出せず日本語ラップメッセージが渡され、折りたたみ詳細へ元例外文字列が渡されることを検証します。
    /// </summary>
    /// <param name="isComException">COM 例外を発生させる場合は true</param>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EnsureAlbumTracksLoadedAsync_英語またはCOM例外発生時_生例外を露出せず日本語メッセージと詳細を渡すこと(bool isComException)
    {
        // Arrange
        string rawMessage = isComException ? "COM device link lost." : "Raw English I/O error.";
        var fakeMtp = new FakeImportMtpClient();
        fakeMtp.Connect();
        fakeMtp.OnGetDirectories = path => path switch
        {
            @"\Music" => new[] { @"\Music\ArtistE" },
            @"\Music\ArtistE" => new[] { @"\Music\ArtistE\ErrorAlbum" },
            _ => Array.Empty<string>()
        };
        fakeMtp.OnGetFiles = _ => throw CreateTestLoadException(isComException, rawMessage);

        var dialogService = new FakeDialogService();
        var device = new MainViewModel.DeviceViewModel
        {
            Name = "Fake MTP",
            Type = MainViewModel.DeviceType.MTP,
            RootPath = @"\"
        };

        using var sut = CreateSut(
            device,
            @"\Music",
            new List<Album>(),
            resolveMtpClient: _ => fakeMtp,
            dialogService: dialogService);
        await sut.InitialLoadTask;

        var albumVm = Assert.Single(sut.DeviceAlbums);

        // Act
        await sut.EnsureAlbumTracksLoadedAsync(albumVm);

        // Assert
        Assert.False(albumVm.IsTracksLoaded);
        var errorCall = Assert.Single(dialogService.Calls, c => c.MethodName == nameof(IDialogService.ShowError));
        Assert.Equal("読み込みエラー", errorCall.Title);
        Assert.Contains("アルバム 'ErrorAlbum' の楽曲読み込みに失敗しました。", errorCall.Message);
        Assert.Contains(
            isComException
                ? DeviceTransferErrorMessageResolver.MTP_DISCONNECTED_MESSAGE
                : DeviceTransferErrorMessageResolver.IO_ERROR_MESSAGE,
            errorCall.Message);
        Assert.DoesNotContain(rawMessage, errorCall.Message);
        Assert.NotNull(errorCall.Details);
        Assert.Contains(rawMessage, errorCall.Details);
    }

    /// <summary>
    /// 逆転送前のオンデマンド楽曲読み込み（一覧外未展開アルバム）で英語 IO 例外または COM 例外が発生した際、
    /// ダイアログ本文に生例外文字列が露出せず日本語ラップメッセージが渡され、折りたたみ詳細へ元例外文字列が渡されることを検証します。
    /// </summary>
    /// <param name="isComException">COM 例外を発生させる場合は true</param>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImportAlbumAsync_逆転送前オンデマンド読込で英語またはCOM例外発生時_生例外を露出せず日本語メッセージと詳細を渡すこと(bool isComException)
    {
        // Arrange
        string rawMessage = isComException ? "MTP session disconnected." : "Failed to enumerate MTP objects.";
        var fakeMtp = new FakeImportMtpClient();
        fakeMtp.Connect();
        fakeMtp.OnGetFiles = _ => throw CreateTestLoadException(isComException, rawMessage);

        var dialogService = new FakeDialogService();
        var device = new MainViewModel.DeviceViewModel
        {
            Name = "Fake MTP",
            Type = MainViewModel.DeviceType.MTP,
            RootPath = @"\"
        };

        using var sut = CreateSut(
            device,
            @"\Music",
            new List<Album>(),
            resolveMtpClient: _ => fakeMtp,
            dialogService: dialogService);
        await sut.InitialLoadTask;

        // DeviceAlbums に存在しない未展開アルバムを渡し、ImportAlbumAsync 内の直接読み込み catch 経路を通す
        var externalAlbum = new DeviceAlbum("ExternalAlbum", "ArtistE", @"\Music\ArtistE\ExternalAlbum", areTracksLoaded: false);

        // Act
        var summary = await sut.ImportAlbumAsync(externalAlbum);

        // Assert
        Assert.Null(summary);
        Assert.False(externalAlbum.AreTracksLoaded);
        var errorCall = Assert.Single(dialogService.Calls, c => c.MethodName == nameof(IDialogService.ShowError));
        Assert.Equal("読み込みエラー", errorCall.Title);
        Assert.Contains("アルバム 'ExternalAlbum' の楽曲読み込みに失敗しました。", errorCall.Message);
        Assert.Contains(
            isComException
                ? DeviceTransferErrorMessageResolver.MTP_DISCONNECTED_MESSAGE
                : DeviceTransferErrorMessageResolver.IO_ERROR_MESSAGE,
            errorCall.Message);
        Assert.DoesNotContain(rawMessage, errorCall.Message);
        Assert.NotNull(errorCall.Details);
        Assert.Contains(rawMessage, errorCall.Details);
    }

    private static Exception CreateTestLoadException(bool isComException, string rawMessage)
        => isComException
            ? (Exception)Activator.CreateInstance(typeof(COMException), rawMessage, unchecked((int)0x8007048F))!
            : new IOException(rawMessage);
}
