using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using Moq;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// SettingsApplicationServiceの設定読み込み、型シリアライズ保存、デフォルト値フォールバックを検証するテストクラス
/// </summary>
public sealed class SettingsApplicationServiceTests
{
    private sealed record WindowBounds(double Width, double Height);

    /// <summary>
    /// コンストラクタ引数にnullを指定した場合、ArgumentNullExceptionがスローされるかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void コンストラクタ_必須引数null指定_ArgumentNullExceptionをスローすること()
    {
        // Arrange, Act & Assert
        Assert.Throws<ArgumentNullException>(() => new SettingsApplicationService(null!, null, Mock.Of<IJsonFileLockHelper>()));
    }

    /// <summary>
    /// 未設定キーに対してGetSettingAsyncを呼び出した際、指定したデフォルト値が返るかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task GetSettingAsync_未設定キー_デフォルト値を返すこと()
    {
        // Arrange
        var mockRepo = new Mock<ISettingsRepository>();
        mockRepo.Setup(r => r.GetValueAsync("UnknownKey", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);

        using var sut = new SettingsApplicationService(mockRepo.Object, null, Mock.Of<IJsonFileLockHelper>());

        // Act
        var actual = await sut.GetSettingAsync("UnknownKey", 100);

        // Assert
        Assert.Equal(100, actual);
    }

    /// <summary>
    /// 文字列型の設定値が存在する場合、型変換を行わず文字列をそのまま返すかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task GetSettingAsync_文字列値設定済み_文字列をそのまま返すこと()
    {
        // Arrange
        var mockRepo = new Mock<ISettingsRepository>();
        mockRepo.Setup(r => r.GetValueAsync("AppTheme", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync("Dark");

        using var sut = new SettingsApplicationService(mockRepo.Object, null, Mock.Of<IJsonFileLockHelper>());

        // Act
        var actual = await sut.GetSettingAsync<string>("AppTheme");

        // Assert
        Assert.Equal("Dark", actual);
    }

    /// <summary>
    /// 複合オブジェクト型の設定値が存在する場合、JSONデシリアライズして正しく復元されるかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task GetSettingAsync_オブジェクト型設定済み_JSONデシリアライズして復元すること()
    {
        // Arrange
        var expectedBounds = new WindowBounds(1280.0, 720.0);
        string json = JsonSerializer.Serialize(expectedBounds);

        var mockRepo = new Mock<ISettingsRepository>();
        mockRepo.Setup(r => r.GetValueAsync("WindowBounds", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(json);

        using var sut = new SettingsApplicationService(mockRepo.Object, null, Mock.Of<IJsonFileLockHelper>());

        // Act
        var actual = await sut.GetSettingAsync<WindowBounds>("WindowBounds");

        // Assert
        Assert.NotNull(actual);
        Assert.Equal(expectedBounds.Width, actual.Width);
        Assert.Equal(expectedBounds.Height, actual.Height);
    }

    /// <summary>
    /// 文字列型の値を保存する際、そのままリポジトリのSetValueAsyncへ渡されるかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SaveSettingAsync_文字列値指定_そのままリポジトリのSetValueAsyncへ渡すこと()
    {
        // Arrange
        var mockRepo = new Mock<ISettingsRepository>();
        using var sut = new SettingsApplicationService(mockRepo.Object, null, Mock.Of<IJsonFileLockHelper>());

        // Act
        await sut.SaveSettingAsync("Language", "ja-JP");

        // Assert
        mockRepo.Verify(r => r.SetValueAsync("Language", "ja-JP", It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// オブジェクト型の値を保存する際、JSONシリアライズされてリポジトリのSetValueAsyncへ渡されるかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task SaveSettingAsync_オブジェクト型指定_JSONシリアライズしてSetValueAsyncへ渡すこと()
    {
        // Arrange
        var mockRepo = new Mock<ISettingsRepository>();
        using var sut = new SettingsApplicationService(mockRepo.Object, null, Mock.Of<IJsonFileLockHelper>());
        var bounds = new WindowBounds(1920.0, 1080.0);

        // Act
        await sut.SaveSettingAsync("WindowBounds", bounds);

        // Assert
        mockRepo.Verify(r => r.SetValueAsync(
            "WindowBounds",
            It.Is<string?>(s => s != null && s.Contains("1920")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// GetAllSettingsAsyncを呼び出した際、リポジトリの全設定ディクショナリが返るかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task GetAllSettingsAsync_呼び出し時_リポジトリの全設定ディクショナリを返すこと()
    {
        // Arrange
        var dict = new Dictionary<string, string>
        {
            ["Theme"] = "Dark",
            ["Volume"] = "80"
        };

        var mockRepo = new Mock<ISettingsRepository>();
        mockRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(dict);

        using var sut = new SettingsApplicationService(mockRepo.Object, null, Mock.Of<IJsonFileLockHelper>());

        // Act
        var actual = await sut.GetAllSettingsAsync();

        // Assert
        Assert.Equal(2, actual.Count);
        Assert.Equal("Dark", actual["Theme"]);
        Assert.Equal("80", actual["Volume"]);
    }

    /// <summary>
    /// LoadSettingsAsyncを連続呼び出しした際、ファイルロック取得は初回1回のみで2回目以降はメモリキャッシュから返却されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadSettingsAsync_システム設定とドメイン設定の連続呼び出し時_初回のみファイルロック取得し2回目以降はメモリキャッシュから返すこと()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            await sut.SaveSettingsAsync(AppSettings.Default.WithPlayback(p => p.WithVolume(0.75f)));
            await sut.SaveSystemSettingsAsync(SystemAppSettings.Default.WithLogLevel("Debug"));
            sut.InvalidateCache();
            lockHelper.ResetCounts();

            // Act
            SystemAppSettings firstSystem = await sut.LoadSystemSettingsAsync();
            AppSettings second = await sut.LoadSettingsAsync();
            AppSettings third = await sut.LoadSettingsAsync();

            // Assert
            Assert.Equal(1, lockHelper.AsyncLockCount);
            Assert.Equal("Debug", firstSystem.LogLevel);
            Assert.Equal(0.75f, second.Playback.Volume.Value);
            Assert.Equal(0.75f, third.Playback.Volume.Value);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// LoadSettingsAsyncを連続呼び出しした際、非同期ファイルロック取得は初回1回のみで2回目以降はメモリキャッシュから返却されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadSettingsAsync_連続呼び出し時_初回のみ非同期ファイルロック取得し2回目以降はメモリキャッシュから返すこと()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            await sut.SaveSettingsAsync(AppSettings.Default.WithPlayback(p => p.WithSampleRate(96000)));
            await sut.SaveSystemSettingsAsync(SystemAppSettings.Default.WithLogLevel("Debug"));
            sut.InvalidateCache();
            lockHelper.ResetCounts();

            // Act
            AppSettings first = await sut.LoadSettingsAsync();
            SystemAppSettings second = await sut.LoadSystemSettingsAsync();

            // Assert
            Assert.Equal(1, lockHelper.AsyncLockCount);
            Assert.Equal(96000, first.Playback.SampleRate);
            Assert.Equal("Debug", second.LogLevel);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// SaveSettings・UpdateSettings・Async版で保存した後、再度のディスク読み込みなしで最新値が返却されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task SaveAndUpdateSettings_保存成功後_ファイルロックなしで最新キャッシュ値を返すこと()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);

            // Act & Assert: SaveSettingsAsync / SaveSystemSettingsAsync
            await sut.SaveSettingsAsync(AppSettings.Default.WithPlayback(p => p.WithVolume(0.4f)));
            await sut.SaveSystemSettingsAsync(SystemAppSettings.Default.WithLogLevel("Warn"));
            lockHelper.ResetCounts();
            AppSettings afterSave = await sut.LoadSettingsAsync();
            SystemAppSettings afterSaveSystem = await sut.LoadSystemSettingsAsync();
            Assert.Equal(0, lockHelper.AsyncLockCount);
            Assert.Equal(0.4f, afterSave.Playback.Volume.Value);
            Assert.Equal("Warn", afterSaveSystem.LogLevel);

            // Act & Assert: UpdateSettingsAsync
            await sut.UpdateSettingsAsync(s => s.WithLibrary(lib => lib.WithLastLibraryPath(@"C:\Music\LibA")));
            lockHelper.ResetCounts();
            AppSettings afterUpdate = await sut.LoadSettingsAsync();
            Assert.Equal(0, lockHelper.AsyncLockCount);
            Assert.Equal(FolderPath.Create(@"C:\Music\LibA"), afterUpdate.Library.LastLibraryPath);

            // Act & Assert: UpdateSettingsAsync
            await sut.UpdateSettingsAsync(s => s.WithPlayback(p => p.WithEnableNormalize(true)));
            lockHelper.ResetCounts();
            AppSettings afterAsyncUpdate = await sut.LoadSettingsAsync();
            Assert.Equal(0, lockHelper.AsyncLockCount);
            Assert.True(afterAsyncUpdate.Playback.EnableNormalize);
            Assert.Equal(FolderPath.Create(@"C:\Music\LibA"), afterAsyncUpdate.Library.LastLibraryPath);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// LoadSettingsが返したAppSettingsのプロパティ・EqualizerDevicePresetMappings・DeviceDefaultTransferFoldersを変更しても内部キャッシュが汚染されないことを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadSettingsAsync_戻り値の各種プロパティを変更しても内部キャッシュが汚染されないこと()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);

            var initial = AppSettings.Default
                .WithPlayback(p => p.WithVolume(0.8f))
                .WithEqualizer(eq => eq.WithDevicePresetMappings(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["DAC-1"] = "Rock"
                }))
                .WithDeviceTransfer(t => t.WithDeviceDefaultTransferFolder("DEV-1", "/Music"));
            await sut.SaveSettingsAsync(initial);

            // Act: 取得したオブジェクトの不変コレクションへの破壊的変更は拒否されること
            AppSettings fetched = await sut.LoadSettingsAsync();
            Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)fetched.Equalizer.DevicePresetMappings)["DAC-1"] = "Mutated");
            Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)fetched.DeviceTransfer.DeviceDefaultTransferFolders)["DEV-1"] = "/Mutated");

            AppSettings clean = await sut.LoadSettingsAsync();

            // Assert
            Assert.Equal(0.8f, clean.Playback.Volume.Value);
            Assert.Single(clean.Equalizer.DevicePresetMappings);
            Assert.Equal("Rock", clean.Equalizer.DevicePresetMappings["DAC-1"]);
            Assert.Single(clean.DeviceTransfer.DeviceDefaultTransferFolders);
            Assert.Equal("/Music", clean.DeviceTransfer.DeviceDefaultTransferFolders["DEV-1"]);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// InvalidateCacheを呼び出した後、ディスク上で外部更新されたsettings.jsonの内容が再読み込みされることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task InvalidateCache_呼び出し後_外部変更されたsettingsJsonから最新値が再読込されること()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            await sut.SaveSystemSettingsAsync(SystemAppSettings.Default.WithLogLevel("Info"));
            Assert.Equal("Info", (await sut.LoadSystemSettingsAsync()).LogLevel);

            // 外部から settings.json を直接書き換える
            string settingsPath = Path.Combine(tempDir, "settings.json");
            string updatedJson = JsonSerializer.Serialize(new SettingsFileDto { LogLevel = "Warn" });
            File.WriteAllText(settingsPath, updatedJson);

            // Act
            sut.InvalidateCache();
            lockHelper.ResetCounts();
            SystemAppSettings reloaded = await sut.LoadSystemSettingsAsync();

            // Assert
            Assert.Equal(1, lockHelper.AsyncLockCount);
            Assert.Equal("Warn", reloaded.LogLevel);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// ファイル未変更状態でもInvalidateCacheを呼び出すと次回LoadSettingsAsyncで強制的に再読み込み（ファイルロック取得）されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task InvalidateCache_ファイル未変更時でも_次回LoadSettingsAsyncで再読込が実行されること()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            await sut.SaveSystemSettingsAsync(SystemAppSettings.Default.WithLogLevel("Info"));
            lockHelper.ResetCounts();

            Assert.Equal("Info", (await sut.LoadSystemSettingsAsync()).LogLevel);
            Assert.Equal(0, lockHelper.AsyncLockCount);

            // Act: ファイルを変更せずキャッシュのみ無効化
            sut.InvalidateCache();
            SystemAppSettings reloaded = await sut.LoadSystemSettingsAsync();

            // Assert
            Assert.Equal(1, lockHelper.AsyncLockCount);
            Assert.Equal("Info", reloaded.LogLevel);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// SaveSettingsAsyncで原子的書き込みがIOExceptionにより失敗した場合、既存のメモリキャッシュが破壊されないことを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task SaveSettingsAsync_書き込み失敗時_既存メモリキャッシュが書き換わらず維持されること()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            await sut.SaveSettingsAsync(AppSettings.Default.WithPlayback(p => p.WithVolume(0.6f)));
            await sut.SaveSystemSettingsAsync(SystemAppSettings.Default.WithLogLevel("Info"));

            // Act: 以降の書き込みを IOException で失敗させる
            lockHelper.WriteException = new IOException("Disk full");
            await sut.SaveSettingsAsync(AppSettings.Default.WithPlayback(p => p.WithVolume(0.9f)));
            await sut.SaveSystemSettingsAsync(SystemAppSettings.Default.WithLogLevel("Error"));

            // Assert: キャッシュは成功済み状態のまま維持されること
            lockHelper.ResetCounts();
            AppSettings current = await sut.LoadSettingsAsync();
            SystemAppSettings currentSystem = await sut.LoadSystemSettingsAsync();
            Assert.Equal(0, lockHelper.AsyncLockCount);
            Assert.Equal(0.6f, current.Playback.Volume.Value);
            Assert.Equal("Info", currentSystem.LogLevel);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// settings.json破損時に既定値へフォールバックし、破損状態をキャッシュ固定しないためファイル復旧後に正常値が読み込めることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadSettingsAsync_settingsJson破損時_既定値を返しつつキャッシュ固定せず復旧後に正常値を読み込めること()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            string settingsPath = Path.Combine(tempDir, "settings.json");
            File.WriteAllText(settingsPath, "{ broken json");

            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);

            // Act 1: 破損時は既定値フォールバック
            SystemAppSettings fallback = await sut.LoadSystemSettingsAsync();
            Assert.Equal("Info", fallback.LogLevel);

            // Act 2: ファイル復旧後に再読み込み（InvalidateCacheなしでも再取得できること）
            File.WriteAllText(settingsPath, JsonSerializer.Serialize(new SettingsFileDto { LogLevel = "Debug" }));
            SystemAppSettings recovered = await sut.LoadSystemSettingsAsync();

            // Assert
            Assert.Equal("Debug", recovered.LogLevel);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// 複数タスクからLoadSettingsAsyncおよびUpdateSettingsAsyncを同時実行しても例外・データ破損が発生しないことを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadAndUpdateSettingsAsync_マルチスレッド同時実行時_例外なく整合性を維持すること()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            await sut.SaveSettingsAsync(AppSettings.Default.WithPlayback(p => p.WithVolume(0.5f)));

            // Act
            Task[] tasks = Enumerable.Range(0, 12).Select(i => Task.Run(async () =>
            {
                for (int iter = 0; iter < 10; iter++)
                {
                    if (i % 3 == 0)
                    {
                        float nextVolume = 0.1f * ((iter % 9) + 1);
                        await sut.UpdateSettingsAsync(s => s.WithPlayback(p => p.WithVolume(nextVolume)));
                    }
                    else
                    {
                        AppSettings loaded = await sut.LoadSettingsAsync();
                        Assert.InRange(loaded.Playback.Volume.Value, 0.0f, 1.0f);
                    }
                }
            })).ToArray();

            await Task.WhenAll(tasks);

            // Assert
            AppSettings finalSettings = await sut.LoadSettingsAsync();
            Assert.InRange(finalSettings.Playback.Volume.Value, 0.0f, 1.0f);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// 旧 UI 設定キーを含む旧 settings.json を読み込んだ際に未知プロパティを安全に無視してドメイン設定のみを復元し、保存後もドメイン設定が保持されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadAndSaveSettingsAsync_旧settingsJson後方互換とドメイン設定永続化が動作すること()
    {
        // Arrange: 旧 UI 設定キーが混在する旧形式 JSON
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            string settingsPath = Path.Combine(tempDir, "settings.json");
            File.WriteAllText(settingsPath, "{\"Theme\":0,\"Volume\":0.6,\"SpectrumDisplayMode\":\"Spectrogram\"}");

            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);

            // Act 1: 旧 JSON 読み込み（未知の UI キーがあってもエラーなし・ドメイン設定を正常復元）
            AppSettings loaded = await sut.LoadSettingsAsync();

            // Assert 1
            Assert.Equal(0.6f, loaded.Playback.Volume.Value, precision: 3);
            Assert.True(loaded.Equalizer.IsEqualizerEnabled);
            Assert.Equal(44100, loaded.Playback.SampleRate);

            // Act 2: ドメイン設定を保存して別インスタンスで再読み込み
            await sut.UpdateSettingsAsync(s => s
                .WithEqualizer(eq => eq.WithIsEqualizerEnabled(false).WithPreampDb(-3.5f))
                .WithPlayback(p => p.WithSampleRate(96000)));

            using var reloadedSut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            AppSettings persisted = await reloadedSut.LoadSettingsAsync();

            // Assert 2
            Assert.False(persisted.Equalizer.IsEqualizerEnabled);
            Assert.Equal(-3.5f, persisted.Equalizer.PreampGain.Value, precision: 3);
            Assert.Equal(96000, persisted.Playback.SampleRate);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// QuickAccessFolders と RecentScannedFolders の永続化・再読み込み・キャッシュクローン独立性・旧 settings.json 後方互換を検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadAndSaveSettingsAsync_クイックアクセスと最近スキャン履歴が永続化されクローン独立性が保たれること()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            string settingsPath = Path.Combine(tempDir, "settings.json");
            File.WriteAllText(settingsPath, "{\"Theme\":0,\"LastLibraryPath\":\"C:\\\\Music\"}");

            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            DateTime scannedAt = new(2026, 12, 3, 10, 30, 0, DateTimeKind.Utc);

            // Act 1: 旧 JSON 読み込み
            AppSettings legacy = await sut.LoadSettingsAsync();

            // Assert 1
            Assert.Empty(legacy.Library.QuickAccessFolders);
            Assert.Empty(legacy.Library.RecentScannedFolders);

            // Act 2: 更新して保存
            await sut.UpdateSettingsAsync(s => s.WithLibrary(lib => lib
                .WithQuickAccessFolders(
                [
                    new QuickAccessFolderEntry("お気に入りFLAC", FolderPath.Create(@"D:\FLAC")),
                ])
                .WithRecentScannedFolders(
                [
                    new RecentScannedFolderEntry(FolderPath.Create(@"D:\FLAC"), scannedAt),
                ])));

            // キャッシュから返却されたインスタンスの不変コレクションは変更を拒否する
            AppSettings cachedCopy = await sut.LoadSettingsAsync();
            Assert.Throws<NotSupportedException>(() => ((IList<QuickAccessFolderEntry>)cachedCopy.Library.QuickAccessFolders).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<RecentScannedFolderEntry>)cachedCopy.Library.RecentScannedFolders).Clear());

            AppSettings secondCachedCopy = await sut.LoadSettingsAsync();

            // 別インスタンスでディスクから再読み込み
            using var reloadedSut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            AppSettings persisted = await reloadedSut.LoadSettingsAsync();

            // Assert 2
            Assert.Single(secondCachedCopy.Library.QuickAccessFolders);
            Assert.Equal("お気に入りFLAC", secondCachedCopy.Library.QuickAccessFolders[0].Name);
            Assert.Single(secondCachedCopy.Library.RecentScannedFolders);

            Assert.Single(persisted.Library.QuickAccessFolders);
            Assert.Equal("お気に入りFLAC", persisted.Library.QuickAccessFolders[0].Name);
            Assert.Equal(FolderPath.Create(@"D:\FLAC"), persisted.Library.QuickAccessFolders[0].Path);
            Assert.Single(persisted.Library.RecentScannedFolders);
            Assert.Equal(FolderPath.Create(@"D:\FLAC"), persisted.Library.RecentScannedFolders[0].Path);
            Assert.Equal(scannedAt, persisted.Library.RecentScannedFolders[0].LastScannedAtUtc);

            // 既存の JSON 文字列形式互換（Path がオブジェクトではなく文字列として出力されること）および計算プロパティ非出力を確認
            string rawSettingsJson = File.ReadAllText(Path.Combine(tempDir, "settings.json"));
            Assert.Contains("\"Path\": \"D:\\\\FLAC\"", rawSettingsJson, StringComparison.Ordinal);
            Assert.DoesNotContain("\"DisplayName\"", rawSettingsJson, StringComparison.Ordinal);
            Assert.DoesNotContain("\"FormattedLastScannedAt\"", rawSettingsJson, StringComparison.Ordinal);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// 既存の全 36 プロパティを含む旧フラット形式 settings.json の読み込み・保存・ラウンドトリップおよび
    /// ドメイン設定とシステム運用設定の独立更新（相互非干渉）が完全に後方互換であることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadAndSaveSettingsAsync_既存フラットJSON全項目読み込みとラウンドトリップおよびシステム設定分離が完全互換であること()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            string settingsPath = Path.Combine(tempDir, "settings.json");

            const string legacyFlatAllSettingsJson = """
            {
              "LastLibraryPath": "D:\\Music\\Library\\",
              "QuickAccessFolders": [
                { "Name": " HiRes ", "Path": "D:\\Music\\HiRes\\" }
              ],
              "RecentScannedFolders": [
                { "Path": "D:\\Music\\Jazz\\", "LastScannedAtUtc": "2026-12-03T10:30:00Z" }
              ],
              "DetectMetadataChangesOnRescan": true,
              "Volume": 0.65,
              "EnableNormalize": true,
              "AutoPlayNextAlbum": false,
              "AutoStart": true,
              "StartMinimized": true,
              "McpDefaultLaunchMode": 1,
              "SampleRate": 96000,
              "AudioBufferSizeMs": 200,
              "AudioOutputMode": 1,
              "FollowSourceSampleRate": true,
              "DsdOutputMode": 1,
              "LastUsedEffectPreset": "Rock",
              "IsEqualizerEnabled": false,
              "EqualizerPreampDb": -4.5,
              "EnableEqualizerAutoGain": false,
              "EnableEqualizerLimiter": false,
              "EnableEqualizerAutoSwitch": true,
              "EqualizerDevicePresetMappings": { "DAC-1": "Jazz" },
              "EqualizerTagPresetMappings": { "Night": "Vocal" },
              "EqualizerGenrePresetMappings": { "Rock": "Rock" },
              "DataDirectoryPath": "D:\\CloudSync\\AudioEffector",
              "LogLevel": "Debug",
              "LogDirectoryPath": "D:\\Logs\\AudioEffector",
              "ConvertMp4ToM4a": true,
              "ConvertFlacToMp3": true,
              "HasAcceptedLrcCopyrightGuideline": true,
              "LrcDefaultOffsetSeconds": -0.35,
              "TransferManualLrcFiles": true,
              "TransferTextAlignedLrcFiles": true,
              "TransferTranscribedLrcFiles": true,
              "DeviceDefaultTransferFolders": { "MTP:WALKMAN": "\\Internal\\Music" },
              "ShuffleSettings": {
                "Mode": 1,
                "ArtistAffinity": -0.5,
                "AlbumAffinity": 0.25,
                "YearAffinity": 0.75,
                "PlayCountBalance": -0.25
              }
            }
            """;

            File.WriteAllText(settingsPath, legacyFlatAllSettingsJson);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);

            // Act 1: 読み込み
            AppSettings domain = await sut.LoadSettingsAsync();
            SystemAppSettings system = await sut.LoadSystemSettingsAsync();

            // Assert 1: 全 36 項目が欠落なく復元されること
            Assert.Equal(FolderPath.Create(@"D:\Music\Library"), domain.Library.LastLibraryPath);
            Assert.Single(domain.Library.QuickAccessFolders);
            Assert.Equal("HiRes", domain.Library.QuickAccessFolders[0].Name);
            Assert.Single(domain.Library.RecentScannedFolders);
            Assert.True(domain.Library.DetectMetadataChangesOnRescan);

            Assert.Equal(0.65f, domain.Playback.Volume.Value, precision: 3);
            Assert.True(domain.Playback.EnableNormalize);
            Assert.False(domain.Playback.AutoPlayNextAlbum);
            Assert.Equal(96000, domain.Playback.SampleRate);
            Assert.Equal(200, domain.Playback.AudioBufferSizeMs);
            Assert.Equal(AudioOutputMode.WasapiExclusive, domain.Playback.AudioOutputMode);
            Assert.True(domain.Playback.FollowSourceSampleRate);
            Assert.Equal(DsdOutputMode.DoP, domain.Playback.DsdOutputMode);
            Assert.Equal(ShuffleMode.Probabilistic, domain.Playback.ShuffleSettings.Mode);
            Assert.Equal(-0.5, domain.Playback.ShuffleSettings.ArtistAffinity);

            Assert.Equal("Rock", domain.Equalizer.LastUsedEffectPreset);
            Assert.False(domain.Equalizer.IsEqualizerEnabled);
            Assert.Equal(-4.5f, domain.Equalizer.PreampGain.Value, precision: 3);
            Assert.False(domain.Equalizer.EnableAutoGain);
            Assert.False(domain.Equalizer.EnableLimiter);
            Assert.True(domain.Equalizer.EnableAutoSwitch);
            Assert.Equal("Jazz", domain.Equalizer.DevicePresetMappings["dac-1"]);
            Assert.Equal("Vocal", domain.Equalizer.TagPresetMappings["Night"]);
            Assert.False(domain.Equalizer.TagPresetMappings.ContainsKey("night"));
            Assert.Equal("Rock", domain.Equalizer.GenrePresetMappings["rock"]);

            Assert.True(domain.DeviceTransfer.ConvertMp4ToM4a);
            Assert.True(domain.DeviceTransfer.ConvertFlacToMp3);
            Assert.True(domain.DeviceTransfer.TransferManualLrcFiles);
            Assert.True(domain.DeviceTransfer.TransferTextAlignedLrcFiles);
            Assert.True(domain.DeviceTransfer.TransferTranscribedLrcFiles);
            Assert.Equal(@"\Internal\Music", domain.DeviceTransfer.DeviceDefaultTransferFolders["mtp:walkman"]);

            Assert.True(domain.LrcGeneration.HasAcceptedCopyrightGuideline);
            Assert.Equal(-0.35, domain.LrcGeneration.DefaultOffsetSeconds);

            Assert.True(system.AutoStart);
            Assert.True(system.StartMinimized);
            Assert.Equal(McpLaunchMode.Normal, system.McpDefaultLaunchMode);
            Assert.Equal(@"D:\CloudSync\AudioEffector", system.DataDirectoryPath);
            Assert.Equal("Debug", system.LogLevel);
            Assert.Equal(@"D:\Logs\AudioEffector", system.LogDirectoryPath);

            // Act 2: ドメイン設定のみ更新 → システム設定が保持されること、かつ出力 JSON がフラット形式であること
            await sut.UpdateSettingsAsync(s => s.WithPlayback(p => p.WithVolume(0.9f)));
            await sut.UpdateSystemSettingsAsync(s => s.WithLogLevel("Warn"));

            string savedJson = File.ReadAllText(settingsPath);
            using var reloadedSut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            AppSettings roundTrippedDomain = await reloadedSut.LoadSettingsAsync();
            SystemAppSettings roundTrippedSystem = await reloadedSut.LoadSystemSettingsAsync();

            // Assert 2: ラウンドトリップ整合性とフラット形式維持
            Assert.Contains("\"Volume\": 0.9", savedJson, StringComparison.Ordinal);
            Assert.Contains("\"EqualizerPreampDb\": -4.5", savedJson, StringComparison.Ordinal);
            Assert.Contains("\"LogLevel\": \"Warn\"", savedJson, StringComparison.Ordinal);
            Assert.Equal(0.9f, roundTrippedDomain.Playback.Volume.Value, precision: 3);
            Assert.Equal(domain.Equalizer, roundTrippedDomain.Equalizer);
            Assert.Equal(domain.Library, roundTrippedDomain.Library);
            Assert.Equal(domain.DeviceTransfer, roundTrippedDomain.DeviceTransfer);
            Assert.Equal(domain.LrcGeneration, roundTrippedDomain.LrcGeneration);
            Assert.Equal("Warn", roundTrippedSystem.LogLevel);
            Assert.Equal(system.DataDirectoryPath, roundTrippedSystem.DataDirectoryPath);
            Assert.Equal(system.McpDefaultLaunchMode, roundTrippedSystem.McpDefaultLaunchMode);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// <see cref="SystemAppSettings"/> の既定値・未定義 enum フォールバック・空白ログレベル正規化・不変更新を検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SystemAppSettings_既定値と正規化および不変更新が正しく動作すること()
    {
        // Arrange & Act
        var defaults = SystemAppSettings.Default;
        var invalid = new SystemAppSettings
        {
            LogLevel = "   ",
            McpDefaultLaunchMode = (McpLaunchMode)999,
        };
        var updated = defaults
            .WithDataDirectoryPath(@"D:\Data")
            .WithLogLevel("Error")
            .WithLogDirectoryPath(@"D:\Logs")
            .WithAutoStart(true)
            .WithStartMinimized(true)
            .WithMcpDefaultLaunchMode(McpLaunchMode.Normal);

        // Assert
        Assert.Null(defaults.DataDirectoryPath);
        Assert.Equal("Info", defaults.LogLevel);
        Assert.Null(defaults.LogDirectoryPath);
        Assert.False(defaults.AutoStart);
        Assert.False(defaults.StartMinimized);
        Assert.Equal(McpLaunchMode.MiniPlayer, defaults.McpDefaultLaunchMode);

        Assert.Equal("Info", invalid.LogLevel);
        Assert.Equal(McpLaunchMode.MiniPlayer, invalid.McpDefaultLaunchMode);

        Assert.Equal(@"D:\Data", updated.DataDirectoryPath);
        Assert.Equal("Error", updated.LogLevel);
        Assert.Equal(@"D:\Logs", updated.LogDirectoryPath);
        Assert.True(updated.AutoStart);
        Assert.True(updated.StartMinimized);
        Assert.Equal(McpLaunchMode.Normal, updated.McpDefaultLaunchMode);
    }

    /// <summary>
    /// 破損した settings.json（不正 JSON・0 バイト・非オブジェクト）が存在する状態で SaveSettingsAsync を実行した際、
    /// 正常な JSON で上書き回復され、別インスタンスからの再読込でも保存値が復元されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Theory]
    [InlineData("{ invalid json")]
    [InlineData("")]
    [InlineData("[]")]
    public async Task SaveSettingsAsync_破損settingsJson存在時_正常JSONで回復保存され再読込で復元されること(string corruptContent)
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            string settingsPath = Path.Combine(tempDir, "settings.json");
            await File.WriteAllTextAsync(settingsPath, corruptContent);

            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            AppSettings expected = AppSettings.Default.WithPlayback(p => p.WithSampleRate(96000).WithVolume(0.7f));

            // Act
            await sut.SaveSettingsAsync(expected);

            // Assert: 別インスタンスでディスクから再読込して復元を検証
            using var verifierSut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            AppSettings restored = await verifierSut.LoadSettingsAsync();
            Assert.Equal(96000, restored.Playback.SampleRate);
            Assert.Equal(0.7f, restored.Playback.Volume.Value, precision: 3);

            string rawJson = await File.ReadAllTextAsync(settingsPath);
            SettingsFileDocument parsed = SettingsFileDocument.Parse(rawJson);
            Assert.Equal(96000, parsed.ToDomainSettings().Playback.SampleRate);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// 破損した settings.json が存在する状態で UpdateSettingsAsync を実行した際、
    /// 既定値ベースで更新内容が正常な JSON へ回復保存され、再読込で復元されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task UpdateSettingsAsync_破損settingsJson存在時_既定値ベースで更新回復され再読込で復元されること()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            string settingsPath = Path.Combine(tempDir, "settings.json");
            await File.WriteAllTextAsync(settingsPath, "{ broken json");

            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);

            // Act
            await sut.UpdateSettingsAsync(s => s.WithPlayback(p => p.WithSampleRate(192000).WithAudioBufferSizeMs(200)));

            // Assert
            using var verifierSut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            AppSettings restored = await verifierSut.LoadSettingsAsync();
            Assert.Equal(192000, restored.Playback.SampleRate);
            Assert.Equal(200, restored.Playback.AudioBufferSizeMs);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// 破損した settings.json が存在する状態で SaveSystemSettingsAsync を実行した際、
    /// 正常な JSON で上書き回復され、再読込で保存値が復元されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Theory]
    [InlineData("{ invalid json")]
    [InlineData("")]
    public async Task SaveSystemSettingsAsync_破損settingsJson存在時_正常JSONで回復保存され再読込で復元されること(string corruptContent)
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            string settingsPath = Path.Combine(tempDir, "settings.json");
            await File.WriteAllTextAsync(settingsPath, corruptContent);

            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            SystemAppSettings expected = SystemAppSettings.Default
                .WithLogLevel("Debug")
                .WithMcpDefaultLaunchMode(McpLaunchMode.Normal);

            // Act
            await sut.SaveSystemSettingsAsync(expected);

            // Assert
            using var verifierSut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            SystemAppSettings restored = await verifierSut.LoadSystemSettingsAsync();
            Assert.Equal("Debug", restored.LogLevel);
            Assert.Equal(McpLaunchMode.Normal, restored.McpDefaultLaunchMode);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// 破損した settings.json が存在する状態で UpdateSystemSettingsAsync を実行した際、
    /// 既定値ベースで更新内容が正常な JSON へ回復保存され、再読込で復元されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task UpdateSystemSettingsAsync_破損settingsJson存在時_既定値ベースで更新回復され再読込で復元されること()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            string settingsPath = Path.Combine(tempDir, "settings.json");
            await File.WriteAllTextAsync(settingsPath, "{ broken json");

            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);

            // Act
            await sut.UpdateSystemSettingsAsync(s => s.WithLogLevel("Warn").WithStartMinimized(true));

            // Assert
            using var verifierSut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            SystemAppSettings restored = await verifierSut.LoadSystemSettingsAsync();
            Assert.Equal("Warn", restored.LogLevel);
            Assert.True(restored.StartMinimized);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    private static string CreateTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"SettingsCacheTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void CleanupDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // 一時フォルダ削除失敗は無視
        }
    }

    private sealed class StubDataDirectoryProvider : IDataDirectoryProvider
    {
        public StubDataDirectoryProvider(string dataDirectory)
        {
            DataDirectory = dataDirectory;
            DefaultDataDirectory = dataDirectory;
        }

        public string DataDirectory { get; private set; }
        public string DefaultDataDirectory { get; }
        public bool IsCustomDirectory => true;
        public event Action<string>? DataDirectoryChanged;
        public string GetFilePath(string fileName) => Path.Combine(DataDirectory, fileName);
        public void UpdateDataDirectory(string? customDirectoryPath)
        {
            if (!string.IsNullOrWhiteSpace(customDirectoryPath))
            {
                DataDirectory = customDirectoryPath;
                DataDirectoryChanged?.Invoke(DataDirectory);
            }
        }
    }

    private sealed class CountingFileLockHelper : IJsonFileLockHelper, IDisposable
    {
        private readonly SemaphoreSlim _semaphore = new(1, 1);
        private int _syncLockCount;
        private int _asyncLockCount;

        public int SyncLockCount => Volatile.Read(ref _syncLockCount);
        public int AsyncLockCount => Volatile.Read(ref _asyncLockCount);
        public Exception? WriteException { get; set; }

        public void ResetCounts()
        {
            Interlocked.Exchange(ref _syncLockCount, 0);
            Interlocked.Exchange(ref _asyncLockCount, 0);
        }

        public IDisposable AcquireLock(string filePath, TimeSpan? timeout = null)
        {
            Interlocked.Increment(ref _syncLockCount);
            _semaphore.Wait();
            return new SemaphoreReleaser(_semaphore);
        }

        public async Task<IDisposable> AcquireLockAsync(string filePath, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _asyncLockCount);
            await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new SemaphoreReleaser(_semaphore);
        }

        public void WriteAllTextAtomic(string filePath, string content)
        {
            if (WriteException is not null)
            {
                throw WriteException;
            }

            File.WriteAllText(filePath, content);
        }

        public Task WriteAllTextAtomicAsync(string filePath, string content, CancellationToken cancellationToken = default)
        {
            if (WriteException is not null)
            {
                return Task.FromException(WriteException);
            }

            return File.WriteAllTextAsync(filePath, content, cancellationToken);
        }

        public FileMetadataSnapshot GetFileMetadata(string filePath)
        {
            var info = new FileInfo(filePath);
            return info.Exists
                ? new FileMetadataSnapshot(true, info.LastWriteTimeUtc, info.Length)
                : FileMetadataSnapshot.Missing;
        }

        public void Dispose() => _semaphore.Dispose();

        private sealed class SemaphoreReleaser : IDisposable
        {
            private SemaphoreSlim? _sem;
            public SemaphoreReleaser(SemaphoreSlim sem) => _sem = sem;
            public void Dispose()
            {
                var s = Interlocked.Exchange(ref _sem, null);
                s?.Release();
            }
        }
    }
}
