using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Infrastructure.Repository;
using AudioEffector.Presentation.Settings;
using Xunit;

namespace AudioEffector.Tests.Presentation.Settings;

/// <summary>
/// <see cref="UiSettingsService"/> の永続化・キャッシュ・並行排他・既存 <c>settings.json</c> からの自動後方互換移行を検証するテストクラス
/// </summary>
public sealed class UiSettingsServiceTests
{
    private static string CreateTempDir()
    {
        string path = Path.Combine(Path.GetTempPath(), $"AudioEffector_UiSettingsTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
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
            // 一時ファイル削除の失敗は無視
        }
    }

    /// <summary>
    /// テスト用のカスタムデータディレクトリプロバイダ
    /// </summary>
    private sealed class StubDataDirectoryProvider : IDataDirectoryProvider
    {
        public StubDataDirectoryProvider(string dataDirectory)
        {
            DataDirectory = dataDirectory;
            DefaultDataDirectory = dataDirectory;
        }

        public string DataDirectory { get; }
        public string DefaultDataDirectory { get; }
        public bool IsCustomDirectory => true;

        public event Action<string>? DataDirectoryChanged;

        public string GetFilePath(string fileName) => Path.Combine(DataDirectory, fileName);

        public void UpdateDataDirectory(string? customDirectoryPath)
        {
            if (customDirectoryPath is not null)
            {
                DataDirectoryChanged?.Invoke(customDirectoryPath);
            }
        }
    }

    /// <summary>
    /// ロック取得回数を計測するラップヘルパー
    /// </summary>
    private sealed class CountingFileLockHelper : IJsonFileLockHelper
    {
        private readonly JsonFileLockHelper _inner = new();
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
            return _inner.AcquireLock(filePath, timeout);
        }

        public Task<IDisposable> AcquireLockAsync(string filePath, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _asyncLockCount);
            return _inner.AcquireLockAsync(filePath, timeout, cancellationToken);
        }

        public FileMetadataSnapshot GetFileMetadata(string filePath) => _inner.GetFileMetadata(filePath);

        public void WriteAllTextAtomic(string filePath, string content)
        {
            if (WriteException is not null)
            {
                throw WriteException;
            }

            _inner.WriteAllTextAtomic(filePath, content);
        }

        public Task WriteAllTextAtomicAsync(string filePath, string content, CancellationToken cancellationToken = default)
        {
            if (WriteException is not null)
            {
                throw WriteException;
            }

            return _inner.WriteAllTextAtomicAsync(filePath, content, cancellationToken);
        }
    }

    /// <summary>
    /// LoadSettings を連続呼び出しした際、ファイルロック取得は初回 1 回のみで 2 回目以降はメモリキャッシュから返却されることを検証します
    /// </summary>
    [Fact]
    public void LoadSettings_連続呼び出し時_初回のみファイルロック取得し2回目以降はキャッシュから返すこと()
    {
        string tempDir = CreateTempDir();
        try
        {
            var lockHelper = new CountingFileLockHelper();
            var provider = new StubDataDirectoryProvider(tempDir);
            var sut = new UiSettingsService(provider, lockHelper);
            sut.SaveSettings(new UiSettings { Theme = ThemeType.Light, LeftColumnWidth = 260 });
            sut.InvalidateCache();
            lockHelper.ResetCounts();

            UiSettings first = sut.LoadSettings();
            UiSettings second = sut.LoadSettings();

            Assert.Equal(1, lockHelper.SyncLockCount);
            Assert.Equal(ThemeType.Light, first.Theme);
            Assert.Equal(260, second.LeftColumnWidth);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// 戻り値のネストオブジェクトを変更しても内部キャッシュが汚染されないことを検証します
    /// </summary>
    [Fact]
    public void LoadSettings_戻り値のショートカットやタブ背景を変更しても内部キャッシュが汚染されないこと()
    {
        string tempDir = CreateTempDir();
        try
        {
            var lockHelper = new CountingFileLockHelper();
            var provider = new StubDataDirectoryProvider(tempDir);
            var sut = new UiSettingsService(provider, lockHelper);

            sut.SaveSettings(new UiSettings
            {
                PlayPauseShortcut = new ShortcutKeyConfig { Key = 32, Modifiers = ShortcutModifiers.Control },
                TabBackgrounds = new Dictionary<string, TabBackgroundConfig>
                {
                    ["Albums"] = new TabBackgroundConfig { BackgroundType = TabBackgroundType.AlbumArt, Opacity = 0.6 }
                }
            });

            UiSettings fetched = sut.LoadSettings();
            fetched.PlayPauseShortcut.Key = 99;
            fetched.PlayPauseShortcut.Modifiers = ShortcutModifiers.Alt;
            fetched.TabBackgrounds["Albums"].Opacity = 0.1;

            UiSettings clean = sut.LoadSettings();

            Assert.Equal(32, clean.PlayPauseShortcut.Key);
            Assert.Equal(ShortcutModifiers.Control, clean.PlayPauseShortcut.Modifiers);
            Assert.Equal(0.6, clean.TabBackgrounds["Albums"].Opacity);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// ui_settings.json 未存在時に既存の settings.json（SettingsFileDocument 形式）から UI 設定が自動移行・永続化されることを検証します
    /// </summary>
    [Fact]
    public void LoadSettings_uiSettings未存在かつ既存settingsJson存在時_UI設定が自動移行され永続化されること()
    {
        string tempDir = CreateTempDir();
        try
        {
            var lockHelper = new CountingFileLockHelper();
            var provider = new StubDataDirectoryProvider(tempDir);

            // 旧 SettingsFileDocument 形式の settings.json を配置
            string legacySettingsPath = Path.Combine(tempDir, "settings.json");
            string legacyJson = """
            {
              "Settings": {
                "Theme": 1,
                "AlbumArtSize": 3,
                "LeftColumnWidth": 240,
                "SidebarMode": 2,
                "IsAlwaysOnTop": true,
                "IsBreadcrumbBarVisible": false,
                "IsStatusBarVisible": false,
                "EqualizerSelectedTab": "Curve",
                "ShowEqualizerSpectrumOverlay": false,
                "MiniPlayerDesignStyle": 1,
                "MiniPlayerRotateAlbumArt": false,
                "MiniPlayerTop": 120.5,
                "MiniPlayerLeft": 340.5,
                "PlayPauseShortcut": { "Key": 18, "Modifiers": 2 },
                "SpectrumDisplayMode": "Spectrogram",
                "ShowSpectrumPeakHold": false,
                "SpectrumBackgroundOpacity": 0.7,
                "DefaultTabBackground": { "BackgroundType": 2, "Opacity": 0.5, "BlurRadius": 18.0 },
                "Volume": 0.85
              },
              "Values": {}
            }
            """;
            File.WriteAllText(legacySettingsPath, legacyJson);

            var sut = new UiSettingsService(provider, lockHelper);

            // Act
            UiSettings migrated = sut.LoadSettings();

            // Assert
            Assert.True(File.Exists(Path.Combine(tempDir, UiSettingsService.FileName)));
            Assert.Equal(ThemeType.Light, migrated.Theme);
            Assert.Equal(AlbumArtGridSize.ExtraLarge, migrated.AlbumArtSize);
            Assert.Equal(240, migrated.LeftColumnWidth);
            Assert.Equal(SidebarDisplayMode.PinnedCollapsed, migrated.GetEffectiveSidebarMode());
            Assert.True(migrated.IsAlwaysOnTop);
            Assert.False(migrated.IsBreadcrumbBarVisible);
            Assert.False(migrated.IsStatusBarVisible);
            Assert.Equal("Curve", migrated.EqualizerSelectedTab);
            Assert.False(migrated.ShowEqualizerSpectrumOverlay);
            Assert.Equal(MiniPlayerDesignStyle.SquareAlbumArt, migrated.MiniPlayerDesignStyle);
            Assert.False(migrated.MiniPlayerRotateAlbumArt);
            Assert.Equal(120.5, migrated.MiniPlayerTop);
            Assert.Equal(340.5, migrated.MiniPlayerLeft);
            Assert.Equal(18, migrated.PlayPauseShortcut.Key);
            Assert.Equal(ShortcutModifiers.Control, migrated.PlayPauseShortcut.Modifiers);
            Assert.Equal("Spectrogram", migrated.SpectrumDisplayMode);
            Assert.False(migrated.ShowSpectrumPeakHold);
            Assert.Equal(0.7, migrated.SpectrumBackgroundOpacity, precision: 6);
            Assert.Equal(TabBackgroundType.AlbumArt, migrated.DefaultTabBackground.BackgroundType);
            Assert.Equal(18.0, migrated.DefaultTabBackground.BlurRadius);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// 最古形式（ルート直下オブジェクト）の settings.json からも非同期読み込み時に UI 設定が自動移行されることを検証します
    /// </summary>
    [Fact]
    public async Task LoadSettingsAsync_ルート直下旧settingsJson存在時_UI設定が自動移行されること()
    {
        string tempDir = CreateTempDir();
        try
        {
            var lockHelper = new CountingFileLockHelper();
            var provider = new StubDataDirectoryProvider(tempDir);
            string legacySettingsPath = Path.Combine(tempDir, "settings.json");
            File.WriteAllText(legacySettingsPath, "{\"Theme\":0,\"IsSidebarPinned\":true,\"SpectrumDisplayMode\":\"MidSide\"}");

            var sut = new UiSettingsService(provider, lockHelper);
            UiSettings migrated = await sut.LoadSettingsAsync();

            Assert.Equal(ThemeType.Dark, migrated.Theme);
            Assert.Equal(SidebarDisplayMode.PinnedExpanded, migrated.GetEffectiveSidebarMode());
            Assert.Equal("MidSide", migrated.SpectrumDisplayMode);
            Assert.True(File.Exists(Path.Combine(tempDir, UiSettingsService.FileName)));
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>
    /// 複数スレッドから LoadSettings および UpdateSettings を同時実行しても例外や破損が発生しないことを検証します
    /// </summary>
    [Fact]
    public async Task LoadAndUpdateSettings_マルチスレッド同時実行時_例外なく整合性を維持すること()
    {
        string tempDir = CreateTempDir();
        try
        {
            var lockHelper = new CountingFileLockHelper();
            var provider = new StubDataDirectoryProvider(tempDir);
            var sut = new UiSettingsService(provider, lockHelper);
            sut.SaveSettings(new UiSettings { SpectrumBackgroundOpacity = 0.5 });

            Task[] tasks = Enumerable.Range(0, 12).Select(i => Task.Run(() =>
            {
                for (int iter = 0; iter < 10; iter++)
                {
                    if (i % 3 == 0)
                    {
                        sut.UpdateSettings(s => s.SpectrumBackgroundOpacity = 0.1 * ((iter % 9) + 1));
                    }
                    else
                    {
                        UiSettings loaded = sut.LoadSettings();
                        Assert.InRange(loaded.SpectrumBackgroundOpacity, 0.0, 1.0);
                    }
                }
            })).ToArray();

            await Task.WhenAll(tasks);

            UiSettings finalSettings = sut.LoadSettings();
            Assert.InRange(finalSettings.SpectrumBackgroundOpacity, 0.0, 1.0);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }
}
