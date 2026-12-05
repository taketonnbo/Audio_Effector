using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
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
    [Fact]
    public void コンストラクタ_必須引数null指定_ArgumentNullExceptionをスローすること()
    {
        // Arrange, Act & Assert
        Assert.Throws<ArgumentNullException>(() => new SettingsApplicationService(null!, null, Mock.Of<IJsonFileLockHelper>()));
    }

    /// <summary>
    /// 未設定キーに対してGetSettingAsyncを呼び出した際、指定したデフォルト値が返るかを検証します。
    /// </summary>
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
    /// LoadSettingsを連続呼び出しした際、ファイルロック取得は初回1回のみで2回目以降はメモリキャッシュから返却されることを検証します。
    /// </summary>
    [Fact]
    public void LoadSettings_連続呼び出し時_初回のみファイルロック取得し2回目以降はメモリキャッシュから返すこと()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            sut.SaveSettings(new AppSettings { Theme = ThemeType.Light, Volume = 0.75f });
            sut.InvalidateCache();
            lockHelper.ResetCounts();

            // Act
            AppSettings first = sut.LoadSettings();
            AppSettings second = sut.LoadSettings();
            AppSettings third = sut.LoadSettings();

            // Assert
            Assert.Equal(1, lockHelper.SyncLockCount);
            Assert.Equal(ThemeType.Light, first.Theme);
            Assert.Equal(0.75f, second.Volume);
            Assert.Equal(0.75f, third.Volume);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// LoadSettingsAsyncを連続呼び出しした際、非同期ファイルロック取得は初回1回のみで2回目以降はメモリキャッシュから返却されることを検証します。
    /// </summary>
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
            await sut.SaveSettingsAsync(new AppSettings { SampleRate = 96000, LogLevel = "Debug" });
            sut.InvalidateCache();
            lockHelper.ResetCounts();

            // Act
            AppSettings first = await sut.LoadSettingsAsync();
            AppSettings second = await sut.LoadSettingsAsync();

            // Assert
            Assert.Equal(1, lockHelper.AsyncLockCount);
            Assert.Equal(96000, first.SampleRate);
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

            // Act & Assert: SaveSettings
            sut.SaveSettings(new AppSettings { Volume = 0.4f, Theme = ThemeType.Dark });
            lockHelper.ResetCounts();
            AppSettings afterSave = sut.LoadSettings();
            Assert.Equal(0, lockHelper.SyncLockCount);
            Assert.Equal(0.4f, afterSave.Volume);
            Assert.Equal(ThemeType.Dark, afterSave.Theme);

            // Act & Assert: UpdateSettings
            sut.UpdateSettings(s => s.LastLibraryPath = @"C:\Music\LibA");
            lockHelper.ResetCounts();
            AppSettings afterUpdate = sut.LoadSettings();
            Assert.Equal(0, lockHelper.SyncLockCount);
            Assert.Equal(@"C:\Music\LibA", afterUpdate.LastLibraryPath);

            // Act & Assert: UpdateSettingsAsync
            await sut.UpdateSettingsAsync(s => s.EnableNormalize = true);
            lockHelper.ResetCounts();
            AppSettings afterAsyncUpdate = await sut.LoadSettingsAsync();
            Assert.Equal(0, lockHelper.AsyncLockCount);
            Assert.True(afterAsyncUpdate.EnableNormalize);
            Assert.Equal(@"C:\Music\LibA", afterAsyncUpdate.LastLibraryPath);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// LoadSettingsが返したAppSettingsのプロパティ・ShortcutKeyConfig・DeviceDefaultTransferFoldersを変更しても内部キャッシュが汚染されないことを検証します。
    /// </summary>
    [Fact]
    public void LoadSettings_戻り値の各種プロパティを変更しても内部キャッシュが汚染されないこと()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);

            var initial = new AppSettings
            {
                Volume = 0.8f,
                PlayPauseShortcut = new ShortcutKeyConfig { Key = 32, Modifiers = ShortcutModifiers.Control },
                DeviceDefaultTransferFolders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["DEV-1"] = "/Music"
                }
            };
            sut.SaveSettings(initial);

            // Act: 取得したオブジェクトおよび保存時に渡した元オブジェクトを破壊的に変更
            initial.Volume = 0.1f;
            initial.PlayPauseShortcut.Key = 99;
            initial.DeviceDefaultTransferFolders["DEV-1"] = "/MutatedFromInitial";

            AppSettings fetched = sut.LoadSettings();
            fetched.Volume = 0.2f;
            fetched.PlayPauseShortcut.Key = 77;
            fetched.PlayPauseShortcut.Modifiers = ShortcutModifiers.Alt;
            fetched.DeviceDefaultTransferFolders["DEV-1"] = "/MutatedFromFetched";
            fetched.DeviceDefaultTransferFolders["DEV-2"] = "/Extra";

            AppSettings clean = sut.LoadSettings();

            // Assert
            Assert.Equal(0.8f, clean.Volume);
            Assert.Equal(32, clean.PlayPauseShortcut.Key);
            Assert.Equal(ShortcutModifiers.Control, clean.PlayPauseShortcut.Modifiers);
            Assert.Single(clean.DeviceDefaultTransferFolders);
            Assert.Equal("/Music", clean.DeviceDefaultTransferFolders["DEV-1"]);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// InvalidateCacheを呼び出した後、ディスク上で外部更新されたsettings.jsonの内容が再読み込みされることを検証します。
    /// </summary>
    [Fact]
    public void InvalidateCache_呼び出し後_外部変更されたsettingsJsonから最新値が再読込されること()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            sut.SaveSettings(new AppSettings { LogLevel = "Info" });
            Assert.Equal("Info", sut.LoadSettings().LogLevel);

            // 外部から settings.json を直接書き換える
            string settingsPath = Path.Combine(tempDir, "settings.json");
            string updatedJson = JsonSerializer.Serialize(new AppSettings { LogLevel = "Warn" });
            File.WriteAllText(settingsPath, updatedJson);

            // Act
            sut.InvalidateCache();
            lockHelper.ResetCounts();
            AppSettings reloaded = sut.LoadSettings();

            // Assert
            Assert.Equal(1, lockHelper.SyncLockCount);
            Assert.Equal("Warn", reloaded.LogLevel);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// ファイル未変更状態でもInvalidateCacheを呼び出すと次回LoadSettingsで強制的に再読み込み（ファイルロック取得）されることを検証します。
    /// </summary>
    [Fact]
    public void InvalidateCache_ファイル未変更時でも_次回LoadSettingsで再読込が実行されること()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            sut.SaveSettings(new AppSettings { LogLevel = "Info" });
            lockHelper.ResetCounts();

            Assert.Equal("Info", sut.LoadSettings().LogLevel);
            Assert.Equal(0, lockHelper.SyncLockCount);

            // Act: ファイルを変更せずキャッシュのみ無効化
            sut.InvalidateCache();
            AppSettings reloaded = sut.LoadSettings();

            // Assert
            Assert.Equal(1, lockHelper.SyncLockCount);
            Assert.Equal("Info", reloaded.LogLevel);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// SaveSettingsで原子的書き込みがIOExceptionにより失敗した場合、既存のメモリキャッシュが破壊されないことを検証します。
    /// </summary>
    [Fact]
    public void SaveSettings_書き込み失敗時_既存メモリキャッシュが書き換わらず維持されること()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            sut.SaveSettings(new AppSettings { Volume = 0.6f, LogLevel = "Info" });

            // Act: 以降の書き込みを IOException で失敗させる
            lockHelper.WriteException = new IOException("Disk full");
            sut.SaveSettings(new AppSettings { Volume = 0.9f, LogLevel = "Error" });

            // Assert: キャッシュは成功済み状態のまま維持されること
            lockHelper.ResetCounts();
            AppSettings current = sut.LoadSettings();
            Assert.Equal(0, lockHelper.SyncLockCount);
            Assert.Equal(0.6f, current.Volume);
            Assert.Equal("Info", current.LogLevel);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// settings.json破損時に既定値へフォールバックし、破損状態をキャッシュ固定しないためファイル復旧後に正常値が読み込めることを検証します。
    /// </summary>
    [Fact]
    public void LoadSettings_settingsJson破損時_既定値を返しつつキャッシュ固定せず復旧後に正常値を読み込めること()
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
            AppSettings fallback = sut.LoadSettings();
            Assert.Equal(ThemeType.System, fallback.Theme);

            // Act 2: ファイル復旧後に再読み込み（InvalidateCacheなしでも再取得できること）
            File.WriteAllText(settingsPath, JsonSerializer.Serialize(new AppSettings { Theme = ThemeType.Light }));
            AppSettings recovered = sut.LoadSettings();

            // Assert
            Assert.Equal(ThemeType.Light, recovered.Theme);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// 複数スレッドからLoadSettingsおよびUpdateSettingsを同時実行しても例外・データ破損が発生しないことを検証します。
    /// </summary>
    [Fact]
    public async Task LoadAndUpdateSettings_マルチスレッド同時実行時_例外なく整合性を維持すること()
    {
        // Arrange
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            sut.SaveSettings(new AppSettings { Volume = 0.5f });

            // Act
            Task[] tasks = Enumerable.Range(0, 12).Select(i => Task.Run(() =>
            {
                for (int iter = 0; iter < 10; iter++)
                {
                    if (i % 3 == 0)
                    {
                        sut.UpdateSettings(s => s.Volume = 0.1f * ((iter % 9) + 1));
                    }
                    else
                    {
                        AppSettings loaded = sut.LoadSettings();
                        Assert.InRange(loaded.Volume, 0.0f, 1.0f);
                    }
                }
            })).ToArray();

            await Task.WhenAll(tasks);

            // Assert
            AppSettings finalSettings = sut.LoadSettings();
            Assert.InRange(finalSettings.Volume, 0.0f, 1.0f);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// スペクトラム表示設定キーが未定義の旧 settings.json を読み込んだ際に既定値で後方互換復元され、保存後の再読み込みで値が保持されることを検証します。
    /// </summary>
    [Fact]
    public void LoadAndSaveSettings_旧settingsJson後方互換とスペクトラム表示設定永続化が動作すること()
    {
        // Arrange: 新規スペクトラム設定キーを含まない旧形式 JSON
        string tempDir = CreateTempDir();
        try
        {
            using var lockHelper = new CountingFileLockHelper();
            var dataDirProvider = new StubDataDirectoryProvider(tempDir);
            string settingsPath = Path.Combine(tempDir, "settings.json");
            File.WriteAllText(settingsPath, "{\"Theme\":0,\"Volume\":0.6}");

            using var sut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);

            // Act 1: 旧 JSON 読み込み（エラーなし・既定値フォールバック）
            AppSettings loaded = sut.LoadSettings();

            // Assert 1
            Assert.Equal("Bars", loaded.SpectrumDisplayMode);
            Assert.True(loaded.ShowSpectrumPeakHold);
            Assert.True(loaded.ShowSpectrumDbGrid);
            Assert.True(loaded.ShowSpectrumHeaderTelemetry);
            Assert.True(loaded.ShowSpectrumLeftMeters);
            Assert.True(loaded.ShowSpectrumRightTelemetry);

            // Act 2: カスタマイズ値を保存して別インスタンスで再読み込み
            sut.UpdateSettings(s =>
            {
                s.SpectrumDisplayMode = "Spectrogram";
                s.ShowSpectrumPeakHold = false;
                s.ShowSpectrumDbGrid = false;
                s.ShowSpectrumHeaderTelemetry = false;
                s.ShowSpectrumLeftMeters = false;
                s.ShowSpectrumRightTelemetry = false;
            });

            using var reloadedSut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            AppSettings persisted = reloadedSut.LoadSettings();

            // Assert 2
            Assert.Equal("Spectrogram", persisted.SpectrumDisplayMode);
            Assert.False(persisted.ShowSpectrumPeakHold);
            Assert.False(persisted.ShowSpectrumDbGrid);
            Assert.False(persisted.ShowSpectrumHeaderTelemetry);
            Assert.False(persisted.ShowSpectrumLeftMeters);
            Assert.False(persisted.ShowSpectrumRightTelemetry);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// QuickAccessFolders と RecentScannedFolders の永続化・再読み込み・キャッシュクローン独立性・旧 settings.json 後方互換を検証します
    /// </summary>
    [Fact]
    public void LoadAndSaveSettings_クイックアクセスと最近スキャン履歴が永続化されクローン独立性が保たれること()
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
            AppSettings legacy = sut.LoadSettings();

            // Assert 1
            Assert.Empty(legacy.QuickAccessFolders);
            Assert.Empty(legacy.RecentScannedFolders);

            // Act 2: 更新して保存
            sut.UpdateSettings(s =>
            {
                s.QuickAccessFolders = new()
                {
                    new QuickAccessFolderEntry { Name = "お気に入りFLAC", Path = @"D:\FLAC" },
                };
                s.RecentScannedFolders = new()
                {
                    new RecentScannedFolderEntry { Path = @"D:\FLAC", LastScannedAtUtc = scannedAt },
                };
            });

            // キャッシュから返却されたインスタンスを破壊しても内部キャッシュへ波及しないことを確認
            AppSettings cachedCopy = sut.LoadSettings();
            cachedCopy.QuickAccessFolders[0].Name = "書き換え";
            cachedCopy.RecentScannedFolders.Clear();

            AppSettings secondCachedCopy = sut.LoadSettings();

            // 別インスタンスでディスクから再読み込み
            using var reloadedSut = new SettingsApplicationService(Mock.Of<ISettingsRepository>(), dataDirProvider, lockHelper);
            AppSettings persisted = reloadedSut.LoadSettings();

            // Assert 2
            Assert.Single(secondCachedCopy.QuickAccessFolders);
            Assert.Equal("お気に入りFLAC", secondCachedCopy.QuickAccessFolders[0].Name);
            Assert.Single(secondCachedCopy.RecentScannedFolders);

            Assert.Single(persisted.QuickAccessFolders);
            Assert.Equal("お気に入りFLAC", persisted.QuickAccessFolders[0].Name);
            Assert.Equal(@"D:\FLAC", persisted.QuickAccessFolders[0].Path);
            Assert.Single(persisted.RecentScannedFolders);
            Assert.Equal(@"D:\FLAC", persisted.RecentScannedFolders[0].Path);
            Assert.Equal(scannedAt, persisted.RecentScannedFolders[0].LastScannedAtUtc);

            // 計算プロパティ（DisplayName / FormattedLastScannedAt）が JSON へ出力されないことを確認
            string rawSettingsJson = File.ReadAllText(Path.Combine(tempDir, "settings.json"));
            Assert.DoesNotContain("\"DisplayName\"", rawSettingsJson, StringComparison.Ordinal);
            Assert.DoesNotContain("\"FormattedLastScannedAt\"", rawSettingsJson, StringComparison.Ordinal);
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
