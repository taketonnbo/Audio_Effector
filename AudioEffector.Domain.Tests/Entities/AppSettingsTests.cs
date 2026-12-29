using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Entities;

/// <summary>
/// 不変ルート設定モデル <see cref="AppSettings"/> および関心事別不変設定 VO 群の
/// 既定値・不変条件・正規化・コレクション保護・ドメイン責務純粋性を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class AppSettingsTests
{
    /// <summary>
    /// Domain 層の <see cref="AppSettings"/> にプレゼンテーション層（UI 設定）およびシステム運用設定プロパティが含まれないこと、
    /// ならびにミュータブルなコレクション型を公開しないことを検証します。
    /// </summary>
    [Fact]
    public void AppSettings_Domain層にUI設定およびシステム運用設定やミュータブルコレクションが存在しないこと()
    {
        var propertyNames = typeof(AppSettings)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .ToHashSet();

        string[] forbiddenProperties =
        [
            // UI 設定（#815 で Presentation 層へ分離済み）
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
            "SpectrumBackgroundOpacity",
            // システム運用設定（#871 で Application 層へ分離）
            "DataDirectoryPath",
            "LogLevel",
            "LogDirectoryPath",
            "AutoStart",
            "StartMinimized",
            "McpDefaultLaunchMode",
        ];

        foreach (string forbidden in forbiddenProperties)
        {
            Assert.DoesNotContain(forbidden, propertyNames);
        }

        // 5 つの関心事別不変設定 VO プロパティのみで構成されていること
        Assert.Equal(5, propertyNames.Count);
        Assert.Contains(nameof(AppSettings.Playback), propertyNames);
        Assert.Contains(nameof(AppSettings.Equalizer), propertyNames);
        Assert.Contains(nameof(AppSettings.Library), propertyNames);
        Assert.Contains(nameof(AppSettings.DeviceTransfer), propertyNames);
        Assert.Contains(nameof(AppSettings.LrcGeneration), propertyNames);

        // ルートおよび配下全 VO に public set（非 init）やミュータブル List<T> / Dictionary<K,V> が存在しないこと
        Type[] settingsTypes =
        [
            typeof(AppSettings),
            typeof(AudioPlaybackSettings),
            typeof(EqualizerSettings),
            typeof(LibrarySettings),
            typeof(DeviceTransferSettings),
            typeof(LrcGenerationSettings),
        ];

        foreach (Type settingsType in settingsTypes)
        {
            foreach (var prop in settingsType.GetProperties())
            {
                if (prop.SetMethod != null)
                {
                    // init-only セッターのみ許可（IsExternalInit モディファイアを確認）
                    bool isInitOnly = prop.SetMethod.ReturnParameter
                        .GetRequiredCustomModifiers()
                        .Any(m => m.FullName == "System.Runtime.CompilerServices.IsExternalInit");
                    Assert.True(isInitOnly, $"{settingsType.Name}.{prop.Name} にミュータブルな public set が残っています。");
                }

                if (prop.PropertyType.IsGenericType)
                {
                    Type genericDef = prop.PropertyType.GetGenericTypeDefinition();
                    Assert.NotEqual(typeof(List<>), genericDef);
                    Assert.NotEqual(typeof(Dictionary<,>), genericDef);
                }
            }
        }
    }

    /// <summary>
    /// <see cref="AudioPlaybackSettings"/> の既定値・VO 正規化・未定義 enum フォールバック・不変更新 API を検証します。
    /// </summary>
    [Fact]
    public void AudioPlaybackSettings_既定値と正規化および不変更新が正しく動作すること()
    {
        // Arrange
        var defaults = AudioPlaybackSettings.Default;

        // Act
        var invalid = new AudioPlaybackSettings
        {
            Volume = Volume.FromFloat(float.NaN),
            SampleRate = -100,
            AudioBufferSizeMs = 0,
            AudioOutputMode = (AudioOutputMode)999,
            DsdOutputMode = (DsdOutputMode)999,
            ShuffleSettings = null!,
        };

        var updated = defaults
            .WithVolume(0.75f)
            .WithSampleRate(96000)
            .WithAudioBufferSizeMs(200)
            .WithAudioOutputMode(AudioOutputMode.WasapiExclusive)
            .WithFollowSourceSampleRate(true)
            .WithDsdOutputMode(DsdOutputMode.DoP)
            .WithEnableNormalize(true)
            .WithAutoPlayNextAlbum(false)
            .WithShuffleSettings(new ShuffleSettings(ShuffleMode.Probabilistic, 0.5, -0.5, 0.25, -0.25));

        // Assert: 既定値
        Assert.Equal(1.0f, defaults.Volume.Value);
        Assert.Equal(44100, defaults.SampleRate);
        Assert.Equal(100, defaults.AudioBufferSizeMs);
        Assert.Equal(AudioOutputMode.WasapiShared, defaults.AudioOutputMode);
        Assert.False(defaults.FollowSourceSampleRate);
        Assert.Equal(DsdOutputMode.PcmConversion, defaults.DsdOutputMode);
        Assert.False(defaults.EnableNormalize);
        Assert.True(defaults.AutoPlayNextAlbum);
        Assert.True(defaults.ShuffleSettings.IsDefault);

        // Assert: 異常値フォールバック
        Assert.Equal(1.0f, invalid.Volume.Value);
        Assert.Equal(44100, invalid.SampleRate);
        Assert.Equal(100, invalid.AudioBufferSizeMs);
        Assert.Equal(AudioOutputMode.WasapiShared, invalid.AudioOutputMode);
        Assert.Equal(DsdOutputMode.PcmConversion, invalid.DsdOutputMode);
        Assert.True(invalid.ShuffleSettings.IsDefault);

        // Assert: 不変更新（元インスタンスは不変）
        Assert.Equal(1.0f, defaults.Volume.Value);
        Assert.Equal(0.75f, updated.Volume.Value);
        Assert.Equal(96000, updated.SampleRate);
        Assert.Equal(200, updated.AudioBufferSizeMs);
        Assert.Equal(AudioOutputMode.WasapiExclusive, updated.AudioOutputMode);
        Assert.True(updated.FollowSourceSampleRate);
        Assert.Equal(DsdOutputMode.DoP, updated.DsdOutputMode);
        Assert.True(updated.EnableNormalize);
        Assert.False(updated.AutoPlayNextAlbum);
        Assert.Equal(ShuffleMode.Probabilistic, updated.ShuffleSettings.Mode);
    }

    /// <summary>
    /// <see cref="EqualizerSettings"/> の既定値・プリアンプ Gain 正規化・マッピング辞書の読み取り専用保護と値等価性を検証します。
    /// </summary>
    [Fact]
    public void EqualizerSettings_プリアンプ正規化と読み取り専用マッピング保護および値等価性が機能すること()
    {
        // Arrange
        var sourceMap = new Dictionary<string, string>
        {
            [" DAC-1 "] = " Rock ",
            ["   "] = "Ignored",
            ["ValidKey"] = "   ",
        };

        // Act
        var sut = EqualizerSettings.Default
            .WithIsEqualizerEnabled(false)
            .WithLastUsedEffectPreset("Rock")
            .WithPreampDb(25.0f)
            .WithEnableAutoGain(false)
            .WithEnableLimiter(false)
            .WithEnableAutoSwitch(true)
            .WithDevicePresetMappings(sourceMap)
            .WithTagPresetMappings(new Dictionary<string, string> { ["Workout"] = "Bass Boost" })
            .WithGenrePresetMappings(new Dictionary<string, string> { ["Jazz"] = "Jazz" });

        // 元の辞書を後から破壊的に変更しても影響しないこと
        sourceMap["DAC-1"] = "Mutated";
        sourceMap["DAC-2"] = "Added";

        var sameValue = EqualizerSettings.Default
            .WithIsEqualizerEnabled(false)
            .WithLastUsedEffectPreset("Rock")
            .WithPreampGain(Gain.FromDecibels(12.0f))
            .WithEnableAutoGain(false)
            .WithEnableLimiter(false)
            .WithEnableAutoSwitch(true)
            .WithDevicePresetMappings(new Dictionary<string, string> { ["dac-1"] = "Rock" })
            .WithTagPresetMappings(new Dictionary<string, string> { ["Workout"] = "Bass Boost" })
            .WithGenrePresetMappings(new Dictionary<string, string> { ["jazz"] = "Jazz" });

        // Assert
        Assert.True(EqualizerSettings.Default.IsEqualizerEnabled);
        Assert.Equal(Gain.Zero, EqualizerSettings.Default.PreampGain);
        Assert.True(EqualizerSettings.Default.EnableAutoGain);
        Assert.True(EqualizerSettings.Default.EnableLimiter);
        Assert.False(EqualizerSettings.Default.EnableAutoSwitch);

        Assert.Equal(12.0f, sut.PreampGain.Value);
        Assert.Equal(0.0f, EqualizerSettings.NormalizePreampDb(float.NaN));
        Assert.Equal(0.0f, EqualizerSettings.NormalizePreampDb(float.PositiveInfinity));
        Assert.Equal(-12.0f, EqualizerSettings.NormalizePreampDb(-99.0f));
        Assert.Single(sut.DevicePresetMappings);
        Assert.Equal("Rock", sut.DevicePresetMappings["dac-1"]);
        Assert.Equal("Bass Boost", sut.TagPresetMappings["Workout"]);
        Assert.False(sut.TagPresetMappings.ContainsKey("WORKOUT"));
        Assert.Equal("Jazz", sut.GenrePresetMappings["JAZZ"]);

        // 読み取り専用コレクションとして変更を拒否すること
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)sut.DevicePresetMappings)["DAC-1"] = "X");

        // 値等価性
        Assert.Equal(sut, sameValue);
        Assert.Equal(sut.GetHashCode(), sameValue.GetHashCode());
    }

    /// <summary>
    /// <see cref="LibrarySettings"/> のパス VO 正規化・重複排除・上限 10 件保護・読み取り専用コレクション保護を検証します。
    /// </summary>
    [Fact]
    public void LibrarySettings_正規化と上限件数保護および読み取り専用コレクション保護が機能すること()
    {
        // Arrange
        var recentList = new List<RecentScannedFolderEntry>();
        for (int i = 0; i < LibrarySettings.MaxRecentScannedFolders + 3; i++)
        {
            recentList.Add(new RecentScannedFolderEntry(
                FolderPath.FromNullable($@"C:\Music\Folder{i}\"),
                new DateTime(2026, 12, 3, 10, i, 0, DateTimeKind.Utc)));
        }

        // 大文字小文字違いの重複パスを混在
        recentList.Insert(1, new RecentScannedFolderEntry(
            FolderPath.FromNullable(@"c:\music\folder0"),
            new DateTime(2026, 12, 3, 9, 0, 0, DateTimeKind.Utc)));

        var quickAccessSource = new List<QuickAccessFolderEntry>
        {
            new(" ハイレゾ音源 ", FolderPath.FromNullable(@"D:\Audio\HiRes\")),
            new("重複扱い", FolderPath.FromNullable(@"d:\audio\hires")),
            new("   ", FolderPath.FromNullable(@"E:\Library\Rock")),
            new("無効パス", FolderPath.FromNullable("   ")),
        };

        // Act
        var sut = LibrarySettings.Default
            .WithLastLibraryPath(@"C:\Music\Main\")
            .WithQuickAccessFolders(quickAccessSource)
            .WithRecentScannedFolders(recentList)
            .WithDetectMetadataChangesOnRescan(true);

        // 元リストを変更しても不変であること
        quickAccessSource.Clear();
        recentList.Clear();

        // Assert
        Assert.Null(LibrarySettings.Default.LastLibraryPath);
        Assert.Empty(LibrarySettings.Default.QuickAccessFolders);
        Assert.Empty(LibrarySettings.Default.RecentScannedFolders);

        Assert.Equal(FolderPath.Create(@"C:\Music\Main"), sut.LastLibraryPath);
        Assert.True(sut.DetectMetadataChangesOnRescan);
        Assert.Equal(2, sut.QuickAccessFolders.Count);
        Assert.Equal("ハイレゾ音源", sut.QuickAccessFolders[0].Name);
        Assert.Equal(FolderPath.Create(@"D:\Audio\HiRes"), sut.QuickAccessFolders[0].Path);
        Assert.Equal("Rock", sut.QuickAccessFolders[1].Name);
        Assert.Equal(FolderPath.Create(@"E:\Library\Rock"), sut.QuickAccessFolders[1].Path);

        Assert.Equal(LibrarySettings.MaxRecentScannedFolders, sut.RecentScannedFolders.Count);
        Assert.Equal(FolderPath.Create(@"C:\Music\Folder0"), sut.RecentScannedFolders[0].Path);
        Assert.Equal(FolderPath.Create(@"C:\Music\Folder1"), sut.RecentScannedFolders[1].Path);

        // 読み取り専用コレクションとして変更を拒否すること
        Assert.Throws<NotSupportedException>(() => ((IList<QuickAccessFolderEntry>)sut.QuickAccessFolders).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<RecentScannedFolderEntry>)sut.RecentScannedFolders).Clear());
    }

    /// <summary>
    /// <see cref="DeviceTransferSettings"/> の既定値・不変更新・機器別既定転送先辞書の読み取り専用保護を検証します。
    /// </summary>
    [Fact]
    public void DeviceTransferSettings_不変更新と機器別転送先辞書の追加削除および読み取り専用保護が機能すること()
    {
        // Arrange & Act
        var updated = DeviceTransferSettings.Default
            .WithConvertMp4ToM4a(true)
            .WithConvertFlacToMp3(true)
            .WithTransferManualLrcFiles(true)
            .WithTransferTextAlignedLrcFiles(true)
            .WithTransferTranscribedLrcFiles(true)
            .WithDeviceDefaultTransferFolder("MTP:WALKMAN_01", @"\Internal\Music")
            .WithDeviceDefaultTransferFolder("FS:USB_DRIVE|E:\\", @"E:\Music");

        var removed = updated.WithDeviceDefaultTransferFolder("mtp:walkman_01", null);

        // Assert
        Assert.False(DeviceTransferSettings.Default.ConvertMp4ToM4a);
        Assert.Empty(DeviceTransferSettings.Default.DeviceDefaultTransferFolders);

        Assert.True(updated.ConvertMp4ToM4a);
        Assert.True(updated.ConvertFlacToMp3);
        Assert.True(updated.TransferManualLrcFiles);
        Assert.True(updated.TransferTextAlignedLrcFiles);
        Assert.True(updated.TransferTranscribedLrcFiles);
        Assert.Equal(2, updated.DeviceDefaultTransferFolders.Count);
        Assert.Equal(@"\Internal\Music", updated.DeviceDefaultTransferFolders["mtp:walkman_01"]);
        Assert.Equal(@"E:\Music", updated.DeviceDefaultTransferFolders["FS:USB_DRIVE|E:\\"]);

        Assert.Single(removed.DeviceDefaultTransferFolders);
        Assert.False(removed.DeviceDefaultTransferFolders.ContainsKey("MTP:WALKMAN_01"));
        Assert.Throws<NotSupportedException>(() =>
            ((IDictionary<string, string>)updated.DeviceDefaultTransferFolders)["X"] = "Y");
    }

    /// <summary>
    /// <see cref="LrcGenerationSettings"/> の既定値・オフセットクランプ正規化・NaN/Infinity 保護を検証します。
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
    public void LrcGenerationSettings_オフセット正規化とガイドライン承諾状態が正しく動作すること(
        double inputOffset,
        double expectedOffset)
    {
        // Arrange & Act
        var defaults = LrcGenerationSettings.Default;
        var updated = defaults
            .WithHasAcceptedCopyrightGuideline(true)
            .WithDefaultOffsetSeconds(inputOffset);
        var nanSettings = defaults.WithDefaultOffsetSeconds(double.NaN);
        var posInfSettings = defaults.WithDefaultOffsetSeconds(double.PositiveInfinity);
        var negInfSettings = defaults.WithDefaultOffsetSeconds(double.NegativeInfinity);

        // Assert
        Assert.False(defaults.HasAcceptedCopyrightGuideline);
        Assert.Equal(0.0, defaults.DefaultOffsetSeconds);
        Assert.True(updated.HasAcceptedCopyrightGuideline);
        Assert.Equal(expectedOffset, updated.DefaultOffsetSeconds);
        Assert.Equal(0.0, nanSettings.DefaultOffsetSeconds);
        Assert.Equal(0.0, posInfSettings.DefaultOffsetSeconds);
        Assert.Equal(0.0, negInfSettings.DefaultOffsetSeconds);
    }

    /// <summary>
    /// <see cref="AppSettings"/> の不変更新メソッド（<c>With*</c>）が元インスタンスを変更せずに部分更新した新インスタンスを返すことを検証します。
    /// </summary>
    [Fact]
    public void AppSettings_Withメソッドによる部分更新_元インスタンスを変更せず新しい不変設定を返すこと()
    {
        // Arrange
        var original = AppSettings.Default;

        // Act
        var updated = original
            .WithPlayback(p => p.WithVolume(0.6f).WithSampleRate(96000))
            .WithEqualizer(eq => eq.WithIsEqualizerEnabled(false).WithPreampDb(-2.5f))
            .WithLibrary(lib => lib.WithLastLibraryPath(@"D:\Music"))
            .WithDeviceTransfer(t => t.WithConvertFlacToMp3(true))
            .WithLrcGeneration(lrc => lrc.WithHasAcceptedCopyrightGuideline(true).WithDefaultOffsetSeconds(0.4));

        // Assert
        Assert.Equal(1.0f, original.Playback.Volume.Value);
        Assert.True(original.Equalizer.IsEqualizerEnabled);
        Assert.Null(original.Library.LastLibraryPath);
        Assert.False(original.DeviceTransfer.ConvertFlacToMp3);
        Assert.False(original.LrcGeneration.HasAcceptedCopyrightGuideline);

        Assert.Equal(0.6f, updated.Playback.Volume.Value);
        Assert.Equal(96000, updated.Playback.SampleRate);
        Assert.False(updated.Equalizer.IsEqualizerEnabled);
        Assert.Equal(-2.5f, updated.Equalizer.PreampGain.Value);
        Assert.Equal(FolderPath.Create(@"D:\Music"), updated.Library.LastLibraryPath);
        Assert.True(updated.DeviceTransfer.ConvertFlacToMp3);
        Assert.True(updated.LrcGeneration.HasAcceptedCopyrightGuideline);
        Assert.Equal(0.4, updated.LrcGeneration.DefaultOffsetSeconds);
    }

    /// <summary>
    /// <see cref="AudioPlaybackSettings"/> の <c>OutputDeviceId</c> / <c>OutputDeviceName</c> の既定値（システム既定 = null）、
    /// 空白正規化、およびシステム既定へ戻した際の表示名クリアを検証します。
    /// </summary>
    [Fact]
    public void AudioPlaybackSettings_出力デバイス設定の既定値と正規化および不変更新が正しく動作すること()
    {
        // Arrange
        var defaults = AudioPlaybackSettings.Default;

        // Act
        var selected = defaults.WithOutputDevice("  {0.0.0.00000000}.{dac-01}  ", "  USB DAC  ");
        var backToDefault = selected.WithOutputDevice("   ", "Residual Name");
        var directWhitespace = new AudioPlaybackSettings
        {
            OutputDeviceId = "   ",
            OutputDeviceName = "\t",
        };

        // Assert
        Assert.Null(defaults.OutputDeviceId);
        Assert.Null(defaults.OutputDeviceName);
        Assert.Equal("{0.0.0.00000000}.{dac-01}", selected.OutputDeviceId);
        Assert.Equal("USB DAC", selected.OutputDeviceName);
        Assert.Null(backToDefault.OutputDeviceId);
        Assert.Null(backToDefault.OutputDeviceName);
        Assert.Null(directWhitespace.OutputDeviceId);
        Assert.Null(directWhitespace.OutputDeviceName);
    }
}
