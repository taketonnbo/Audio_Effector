using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using Xunit;

namespace AudioEffector.Domain.Tests.Entities;

/// <summary>
/// <see cref="AppSettings"/> の JSON シリアライズ後方互換性・正規化およびドメイン責務純粋性を検証するテストクラス
/// </summary>
public sealed class AppSettingsTests
{
    /// <summary>
    /// Domain 層の <see cref="AppSettings"/> にプレゼンテーション層（UI レイアウト・描画・ショートカット）設定プロパティが含まれないことを検証します。
    /// </summary>
    [Fact]
    public void AppSettings_Domain層にUIレイアウトや描画設定プロパティが存在しないこと()
    {
        var propertyNames = typeof(AppSettings).GetProperties().Select(p => p.Name).ToHashSet();

        string[] forbiddenUiProperties =
        [
            "Theme",
            "AlbumArtSize",
            "LeftColumnWidth",
            "IsSidebarPinned",
            "SidebarMode",
            "IsAlwaysOnTop",
            "IsBreadcrumbBarVisible",
            "IsStatusBarVisible",
            "EqualizerSelectedTab",
            "ShowEqualizerSpectrumOverlay",
            "MiniPlayerTopmostBehavior",
            "DisableMiniPlayerOnMinimize",
            "MiniPlayerDesignStyle",
            "MiniPlayerRotateAlbumArt",
            "MiniPlayerTop",
            "MiniPlayerLeft",
            "PlayPauseShortcut",
            "StopShortcut",
            "NextShortcut",
            "PreviousShortcut",
            "MuteShortcut",
            "VolumeUpShortcut",
            "VolumeDownShortcut",
            "DefaultTabBackground",
            "TabBackgrounds",
            "SpectrumDisplayMode",
            "ShowSpectrumPeakHold",
            "ShowSpectrumDbGrid",
            "ShowSpectrumHeaderTelemetry",
            "ShowSpectrumLeftMeters",
            "ShowSpectrumRightTelemetry",
            "SpectrumBackgroundOpacity"
        ];

        foreach (string forbidden in forbiddenUiProperties)
        {
            Assert.DoesNotContain(forbidden, propertyNames);
        }
    }

    /// <summary>
    /// 既定コンストラクタおよび null 代入時に DeviceDefaultTransferFolders が空辞書として安全に初期化されることを検証します。
    /// </summary>
    [Fact]
    public void DeviceDefaultTransferFolders_Null代入時_空の辞書へ安全に初期化されること()
    {
        // Arrange
        var sut = new AppSettings();

        // Act
        sut.DeviceDefaultTransferFolders = null!;

        // Assert
        Assert.NotNull(sut.DeviceDefaultTransferFolders);
        Assert.Empty(sut.DeviceDefaultTransferFolders);
    }

    /// <summary>
    /// DeviceDefaultTransferFolders が含まれる場合および旧形式JSON（キー欠落・null）から安全にデシリアライズできることを検証します。
    /// </summary>
    [Fact]
    public void DeviceDefaultTransferFolders_JSONシリアライズおよび旧形式デシリアライズ_互換性が維持されること()
    {
        // Arrange
        var sut = new AppSettings
        {
            DeviceDefaultTransferFolders = new Dictionary<string, string>
            {
                ["MTP:WALKMAN_01"] = @"\Internal\Music",
                ["FS:USB_DRIVE|E:\\"] = @"E:\Music"
            }
        };

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<AppSettings>("{\"Theme\":0,\"DeviceDefaultTransferFolders\":null}");

        // Assert
        Assert.NotNull(restored);
        Assert.Equal(@"\Internal\Music", restored!.DeviceDefaultTransferFolders["mtp:walkman_01"]);
        Assert.Equal(@"E:\Music", restored.DeviceDefaultTransferFolders["FS:USB_DRIVE|E:\\"]);

        Assert.NotNull(legacyRestored);
        Assert.NotNull(legacyRestored!.DeviceDefaultTransferFolders);
        Assert.Empty(legacyRestored.DeviceDefaultTransferFolders);
    }

    /// <summary>
    /// HasAcceptedLrcCopyrightGuideline の既定値 false、true のシリアライズ／デシリアライズ、および旧形式 JSON（キー欠落）からの後方互換読み込みを検証します。
    /// </summary>
    [Fact]
    public void HasAcceptedLrcCopyrightGuideline_JSONシリアライズおよび旧形式デシリアライズ_既定値falseとtrue復元が正しく動作すること()
    {
        // Arrange
        var defaultSettings = new AppSettings();
        var sut = new AppSettings
        {
            HasAcceptedLrcCopyrightGuideline = true
        };

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<AppSettings>("{\"Theme\":0,\"Volume\":0.8}");

        // Assert
        Assert.False(defaultSettings.HasAcceptedLrcCopyrightGuideline);
        Assert.NotNull(restored);
        Assert.True(restored!.HasAcceptedLrcCopyrightGuideline);
        Assert.NotNull(legacyRestored);
        Assert.False(legacyRestored!.HasAcceptedLrcCopyrightGuideline);
    }

    /// <summary>
    /// DataDirectoryPath の既定値が null であり、JSON ラウンドトリップおよび旧形式 JSON（キー欠落）からのデシリアライズ互換性が保たれることを検証します。
    /// </summary>
    [Fact]
    public void DataDirectoryPath_JSONシリアライズおよび旧形式デシリアライズ_既定値nullと互換性が維持されること()
    {
        // Arrange
        var defaultSettings = new AppSettings();
        var sut = new AppSettings
        {
            DataDirectoryPath = @"D:\CloudSync\AudioEffector"
        };

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<AppSettings>("{\"Theme\":1}");

        // Assert
        Assert.Null(defaultSettings.DataDirectoryPath);
        Assert.NotNull(restored);
        Assert.Equal(@"D:\CloudSync\AudioEffector", restored!.DataDirectoryPath);
        Assert.NotNull(legacyRestored);
        Assert.Null(legacyRestored!.DataDirectoryPath);
    }

    /// <summary>
    /// LogLevel と LogDirectoryPath の既定値、JSON ラウンドトリップ、および旧形式 JSON（キー欠落）からのデシリアライズ互換性を検証します。
    /// </summary>
    [Fact]
    public void LogSettings_JSONシリアライズおよび旧形式デシリアライズ_既定値と互換性が維持されること()
    {
        // Arrange
        var defaultSettings = new AppSettings();
        var sut = new AppSettings
        {
            LogLevel = "Debug",
            LogDirectoryPath = @"D:\Logs\AudioEffector"
        };

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<AppSettings>("{\"Theme\":0}");

        // Assert
        Assert.Equal("Info", defaultSettings.LogLevel);
        Assert.Null(defaultSettings.LogDirectoryPath);
        Assert.NotNull(restored);
        Assert.Equal("Debug", restored!.LogLevel);
        Assert.Equal(@"D:\Logs\AudioEffector", restored.LogDirectoryPath);
        Assert.NotNull(legacyRestored);
        Assert.Equal("Info", legacyRestored!.LogLevel);
        Assert.Null(legacyRestored.LogDirectoryPath);
    }

    /// <summary>
    /// LRC 歌詞ファイル同梱転送設定 3 項目の既定値（false）、JSON ラウンドトリップ、および旧形式 JSON（キー欠落）からのデシリアライズ互換性を検証します。
    /// </summary>
    [Fact]
    public void LrcTransferSettings_JSONシリアライズおよび旧形式デシリアライズ_既定値falseと互換性が維持されること()
    {
        // Arrange
        var defaultSettings = new AppSettings();
        var sut = new AppSettings
        {
            TransferManualLrcFiles = true,
            TransferTextAlignedLrcFiles = true,
            TransferTranscribedLrcFiles = true
        };

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<AppSettings>("{\"Theme\":0,\"ConvertMp4ToM4a\":true}");

        // Assert
        Assert.False(defaultSettings.TransferManualLrcFiles);
        Assert.False(defaultSettings.TransferTextAlignedLrcFiles);
        Assert.False(defaultSettings.TransferTranscribedLrcFiles);

        Assert.NotNull(restored);
        Assert.True(restored!.TransferManualLrcFiles);
        Assert.True(restored.TransferTextAlignedLrcFiles);
        Assert.True(restored.TransferTranscribedLrcFiles);

        Assert.NotNull(legacyRestored);
        Assert.False(legacyRestored!.TransferManualLrcFiles);
        Assert.False(legacyRestored.TransferTextAlignedLrcFiles);
        Assert.False(legacyRestored.TransferTranscribedLrcFiles);
    }

    /// <summary>
    /// AutoPlayNextAlbum の既定値（true）、false/true の JSON ラウンドトリップ、および旧形式 JSON（キー欠落）からの後方互換デシリアライズを検証します。
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AutoPlayNextAlbum_JSONシリアライズおよび旧形式デシリアライズ_既定値trueと設定値復元が正しく動作すること(bool expectedValue)
    {
        // Arrange
        var defaultSettings = new AppSettings();
        var sut = new AppSettings
        {
            AutoPlayNextAlbum = expectedValue
        };

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<AppSettings>("{\"Theme\":0,\"Volume\":0.8}");

        // Assert
        Assert.True(defaultSettings.AutoPlayNextAlbum);
        Assert.NotNull(restored);
        Assert.Equal(expectedValue, restored!.AutoPlayNextAlbum);
        Assert.NotNull(legacyRestored);
        Assert.True(legacyRestored!.AutoPlayNextAlbum);
    }

    /// <summary>
    /// McpDefaultLaunchMode の既定値（MiniPlayer）、各モードの JSON ラウンドトリップ、
    /// 旧形式 JSON（キー欠落）からの後方互換デシリアライズ、および未定義 enum 値のフォールバックを検証します。
    /// </summary>
    [Theory]
    [InlineData(McpLaunchMode.MiniPlayer)]
    [InlineData(McpLaunchMode.Normal)]
    public void McpDefaultLaunchMode_JSONシリアライズおよび旧形式デシリアライズ_既定値MiniPlayerと設定値復元が正しく動作すること(McpLaunchMode expectedMode)
    {
        // Arrange
        var defaultSettings = new AppSettings();
        var sut = new AppSettings
        {
            McpDefaultLaunchMode = expectedMode
        };

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<AppSettings>("{\"Theme\":0,\"Volume\":0.8}");
        var invalidJsonRestored = JsonSerializer.Deserialize<AppSettings>("{\"McpDefaultLaunchMode\":999}");
        var invalidAssigned = new AppSettings
        {
            McpDefaultLaunchMode = (McpLaunchMode)999
        };

        // Assert
        Assert.Equal(McpLaunchMode.MiniPlayer, defaultSettings.McpDefaultLaunchMode);
        Assert.NotNull(restored);
        Assert.Equal(expectedMode, restored!.McpDefaultLaunchMode);
        Assert.NotNull(legacyRestored);
        Assert.Equal(McpLaunchMode.MiniPlayer, legacyRestored!.McpDefaultLaunchMode);
        Assert.NotNull(invalidJsonRestored);
        Assert.Equal(McpLaunchMode.MiniPlayer, invalidJsonRestored!.McpDefaultLaunchMode);
        Assert.Equal(McpLaunchMode.MiniPlayer, invalidAssigned.McpDefaultLaunchMode);
    }

    /// <summary>
    /// LrcDefaultOffsetSeconds の既定値（0.0）、JSON ラウンドトリップ、旧形式 JSON（キー欠落）からの後方互換デシリアライズ、
    /// および範囲外・NaN・Infinity に対する安全なクランプ正規化を検証します。
    /// </summary>
    [Theory]
    [InlineData(-10.0, -10.0)]
    [InlineData(-0.3, -0.3)]
    [InlineData(0.0, 0.0)]
    [InlineData(0.5, 0.5)]
    [InlineData(10.0, 10.0)]
    [InlineData(-99.5, -10.0)]
    [InlineData(99.5, 10.0)]
    [InlineData(0.256, 0.26)]
    public void LrcDefaultOffsetSeconds_JSONシリアライズおよび異常値代入時_既定値0とクランプ正規化が正しく動作すること(
        double inputOffset,
        double expectedOffset)
    {
        // Arrange
        var defaultSettings = new AppSettings();
        var sut = new AppSettings
        {
            LrcDefaultOffsetSeconds = inputOffset
        };

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<AppSettings>("{\"Theme\":0,\"Volume\":0.8}");
        var outOfRangeJsonRestored = JsonSerializer.Deserialize<AppSettings>("{\"LrcDefaultOffsetSeconds\":42.5}");
        var nanSettings = new AppSettings { LrcDefaultOffsetSeconds = double.NaN };
        var posInfSettings = new AppSettings { LrcDefaultOffsetSeconds = double.PositiveInfinity };
        var negInfSettings = new AppSettings { LrcDefaultOffsetSeconds = double.NegativeInfinity };

        // Assert
        Assert.Equal(0.0, defaultSettings.LrcDefaultOffsetSeconds);
        Assert.Equal(expectedOffset, sut.LrcDefaultOffsetSeconds);
        Assert.NotNull(restored);
        Assert.Equal(expectedOffset, restored!.LrcDefaultOffsetSeconds);
        Assert.NotNull(legacyRestored);
        Assert.Equal(0.0, legacyRestored!.LrcDefaultOffsetSeconds);
        Assert.NotNull(outOfRangeJsonRestored);
        Assert.Equal(AppSettings.MaxLrcDefaultOffsetSeconds, outOfRangeJsonRestored!.LrcDefaultOffsetSeconds);
        Assert.Equal(0.0, nanSettings.LrcDefaultOffsetSeconds);
        Assert.Equal(0.0, posInfSettings.LrcDefaultOffsetSeconds);
        Assert.Equal(0.0, negInfSettings.LrcDefaultOffsetSeconds);
    }

    /// <summary>
    /// AudioOutputMode・FollowSourceSampleRate・DsdOutputMode の既定値、JSON ラウンドトリップ、
    /// 旧設定 JSON（キー欠落）からの後方互換、および未定義列挙値のフォールバックを検証します。
    /// </summary>
    [Theory]
    [InlineData(AudioOutputMode.WasapiShared, false, DsdOutputMode.PcmConversion)]
    [InlineData(AudioOutputMode.WasapiExclusive, true, DsdOutputMode.DoP)]
    [InlineData(AudioOutputMode.WaveOut, true, DsdOutputMode.PcmConversion)]
    public void AudioOutputSettings_JSONシリアライズおよび旧形式デシリアライズ_既定値と後方互換が正しく動作すること(
        AudioOutputMode expectedOutputMode,
        bool expectedFollowSource,
        DsdOutputMode expectedDsdMode)
    {
        // Arrange
        var defaultSettings = new AppSettings();
        var sut = new AppSettings
        {
            AudioOutputMode = expectedOutputMode,
            FollowSourceSampleRate = expectedFollowSource,
            DsdOutputMode = expectedDsdMode
        };

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<AppSettings>("{\"Theme\":0,\"SampleRate\":44100}");
        var invalidRestored = JsonSerializer.Deserialize<AppSettings>("{\"AudioOutputMode\":999,\"DsdOutputMode\":999}");

        // Assert
        Assert.Equal(AudioOutputMode.WasapiShared, defaultSettings.AudioOutputMode);
        Assert.False(defaultSettings.FollowSourceSampleRate);
        Assert.Equal(DsdOutputMode.PcmConversion, defaultSettings.DsdOutputMode);

        Assert.NotNull(restored);
        Assert.Equal(expectedOutputMode, restored!.AudioOutputMode);
        Assert.Equal(expectedFollowSource, restored.FollowSourceSampleRate);
        Assert.Equal(expectedDsdMode, restored.DsdOutputMode);

        Assert.NotNull(legacyRestored);
        Assert.Equal(AudioOutputMode.WasapiShared, legacyRestored!.AudioOutputMode);
        Assert.False(legacyRestored.FollowSourceSampleRate);
        Assert.Equal(DsdOutputMode.PcmConversion, legacyRestored.DsdOutputMode);

        Assert.NotNull(invalidRestored);
        Assert.Equal(AudioOutputMode.WasapiShared, invalidRestored!.AudioOutputMode);
        Assert.Equal(DsdOutputMode.PcmConversion, invalidRestored.DsdOutputMode);
    }

    /// <summary>
    /// ShuffleSettings の JSON シリアライズ／デシリアライズ、旧形式 JSON（キー欠落・null）後方互換、および範囲外・未定義 enum の正規化を検証します。
    /// </summary>
    [Fact]
    public void ShuffleSettings_JSONシリアライズおよび旧形式デシリアライズ_互換性と正規化が正しく機能すること()
    {
        // Arrange
        var sut = new AppSettings
        {
            ShuffleSettings = new ShuffleSettings
            {
                Mode = ShuffleMode.Probabilistic,
                ArtistAffinity = -0.8,
                AlbumAffinity = 0.4,
                YearAffinity = 0.6,
                PlayCountBalance = -0.3,
            }
        };

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<AppSettings>("{\"Theme\":0,\"Volume\":0.8}");
        var nullRestored = JsonSerializer.Deserialize<AppSettings>("{\"ShuffleSettings\":null}");
        var outOfRangeRestored = JsonSerializer.Deserialize<AppSettings>(
            "{\"ShuffleSettings\":{\"Mode\":999,\"ArtistAffinity\":-9.0,\"AlbumAffinity\":5.5,\"YearAffinity\":-0.0,\"PlayCountBalance\":2.0}}");

        // Assert
        Assert.NotNull(restored);
        Assert.Equal(sut.ShuffleSettings, restored!.ShuffleSettings);

        Assert.NotNull(legacyRestored);
        Assert.True(legacyRestored!.ShuffleSettings.IsDefault);

        Assert.NotNull(nullRestored);
        Assert.True(nullRestored!.ShuffleSettings.IsDefault);

        Assert.NotNull(outOfRangeRestored);
        Assert.Equal(ShuffleMode.FullCycle, outOfRangeRestored!.ShuffleSettings.Mode);
        Assert.Equal(-1.0, outOfRangeRestored.ShuffleSettings.ArtistAffinity);
        Assert.Equal(1.0, outOfRangeRestored.ShuffleSettings.AlbumAffinity);
        Assert.Equal(0.0, outOfRangeRestored.ShuffleSettings.YearAffinity);
        Assert.Equal(1.0, outOfRangeRestored.ShuffleSettings.PlayCountBalance);
    }

    /// <summary>
    /// QuickAccessFolders および RecentScannedFolders の既定値、パス正規化・重複排除・上限件数制御、
    /// JSON ラウンドトリップ、および旧形式 JSON からの後方互換読み込みを検証します
    /// </summary>
    [Fact]
    public void QuickAccessおよびRecentScannedFolders_正規化とJSON往復および後方互換が正しく動作すること()
    {
        // Arrange
        var defaultSettings = new AppSettings();
        var recentList = new List<RecentScannedFolderEntry>();
        for (int i = 0; i < AppSettings.MaxRecentScannedFolders + 3; i++)
        {
            recentList.Add(new RecentScannedFolderEntry
            {
                Path = $@"C:\Music\Folder{i}\",
                LastScannedAtUtc = new DateTime(2026, 12, 3, 10, i, 0, DateTimeKind.Utc),
            });
        }
        // 大文字小文字違いの重複パスを混在
        recentList.Insert(1, new RecentScannedFolderEntry
        {
            Path = @"c:\music\folder0",
            LastScannedAtUtc = new DateTime(2026, 12, 3, 9, 0, 0, DateTimeKind.Utc),
        });

        var sut = new AppSettings
        {
            QuickAccessFolders = new List<QuickAccessFolderEntry>
            {
                new() { Name = " ハイレゾ音源 ", Path = @"D:\Audio\HiRes\" },
                new() { Name = "重複扱い", Path = @"d:\audio\hires" },
                new() { Name = "   ", Path = @"E:\Library\Rock" },
                new() { Name = "無効パス", Path = "   " },
            },
            RecentScannedFolders = recentList,
        };

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<AppSettings>("{\"Theme\":0,\"LastLibraryPath\":\"C:\\\\Music\"}");

        // Assert
        Assert.Empty(defaultSettings.QuickAccessFolders);
        Assert.Empty(defaultSettings.RecentScannedFolders);

        Assert.Equal(2, sut.QuickAccessFolders.Count);
        Assert.Equal("ハイレゾ音源", sut.QuickAccessFolders[0].Name);
        Assert.Equal(@"D:\Audio\HiRes", sut.QuickAccessFolders[0].Path);
        Assert.Equal("Rock", sut.QuickAccessFolders[1].Name);
        Assert.Equal(@"E:\Library\Rock", sut.QuickAccessFolders[1].Path);

        Assert.Equal(AppSettings.MaxRecentScannedFolders, sut.RecentScannedFolders.Count);
        Assert.Equal(@"C:\Music\Folder0", sut.RecentScannedFolders[0].Path);
        Assert.Equal(@"C:\Music\Folder1", sut.RecentScannedFolders[1].Path);

        Assert.NotNull(restored);
        Assert.Equal(2, restored!.QuickAccessFolders.Count);
        Assert.Equal("ハイレゾ音源", restored.QuickAccessFolders[0].Name);
        Assert.Equal(AppSettings.MaxRecentScannedFolders, restored.RecentScannedFolders.Count);

        Assert.NotNull(legacyRestored);
        Assert.Empty(legacyRestored!.QuickAccessFolders);
        Assert.Empty(legacyRestored.RecentScannedFolders);
    }
}
