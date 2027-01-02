using System.Collections.Generic;
using System.Text.Json;
using AudioEffector.Presentation.Settings;
using Xunit;

namespace AudioEffector.Tests.Presentation.Settings;

/// <summary>
/// <see cref="UiSettings"/> および <see cref="ShortcutKeyConfig"/> の JSON シリアライズ後方互換性・正規化・複製を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class UiSettingsTests
{
    /// <summary>
    /// 旧形式の settings.json（キーコード・修飾キーの整数値表現）をデシリアライズおよび再シリアライズしても数値・意味ともに完全一致することを検証します。
    /// </summary>
    [Fact]
    public void JsonSerializer_旧形式のsettingsJsonを読み書きした場合_キーコードと修飾キーの数値表現が完全互換であること()
    {
        // Arrange（WPF Key.Space=18, Key.MediaStop=136 / ModifierKeys.Alt=1, Control=2, Shift=4 互換の整数値）
        const int expectedSpaceKey = 18;
        const int expectedCtrlShift = (int)(ShortcutModifiers.Control | ShortcutModifiers.Shift);
        const int expectedMediaStopKey = 136;
        const int expectedAlt = (int)ShortcutModifiers.Alt;

        string legacyJson = $$"""
        {
          "Theme": 0,
          "Volume": 0.75,
          "PlayPauseShortcut": { "Key": {{expectedSpaceKey}}, "Modifiers": {{expectedCtrlShift}} },
          "StopShortcut": { "Key": {{expectedMediaStopKey}}, "Modifiers": {{expectedAlt}} },
          "NextShortcut": { "Key": 0, "Modifiers": 0 }
        }
        """;

        // Act
        UiSettings? sut = JsonSerializer.Deserialize<UiSettings>(legacyJson);
        Assert.NotNull(sut);

        string reserializedJson = JsonSerializer.Serialize(sut);
        using JsonDocument doc = JsonDocument.Parse(reserializedJson);

        // Assert
        Assert.Equal(expectedSpaceKey, sut.PlayPauseShortcut.Key);
        Assert.Equal(ShortcutModifiers.Control | ShortcutModifiers.Shift, sut.PlayPauseShortcut.Modifiers);

        Assert.Equal(expectedMediaStopKey, sut.StopShortcut.Key);
        Assert.Equal(ShortcutModifiers.Alt, sut.StopShortcut.Modifiers);

        Assert.Equal(ShortcutKeyConfig.NoneKey, sut.NextShortcut.Key);
        Assert.Equal(ShortcutModifiers.None, sut.NextShortcut.Modifiers);

        JsonElement playPauseElement = doc.RootElement.GetProperty("PlayPauseShortcut");
        Assert.Equal(expectedSpaceKey, playPauseElement.GetProperty("Key").GetInt32());
        Assert.Equal(expectedCtrlShift, playPauseElement.GetProperty("Modifiers").GetInt32());

        JsonElement stopElement = doc.RootElement.GetProperty("StopShortcut");
        Assert.Equal(expectedMediaStopKey, stopElement.GetProperty("Key").GetInt32());
        Assert.Equal(expectedAlt, stopElement.GetProperty("Modifiers").GetInt32());
    }

    /// <summary>
    /// AlbumArtSize の既定値（Medium）、全 4 サイズの JSON ラウンドトリップ、および旧形式 JSON（キー欠落）からの後方互換デシリアライズを検証します。
    /// </summary>
    [Theory]
    [InlineData(AlbumArtGridSize.Small)]
    [InlineData(AlbumArtGridSize.Medium)]
    [InlineData(AlbumArtGridSize.Large)]
    [InlineData(AlbumArtGridSize.ExtraLarge)]
    public void AlbumArtSize_JSONシリアライズおよび旧形式デシリアライズ_既定値Mediumと全サイズ復元が正しく動作すること(AlbumArtGridSize expectedSize)
    {
        // Arrange
        var defaultSettings = new UiSettings();
        var sut = new UiSettings
        {
            AlbumArtSize = expectedSize
        };

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<UiSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<UiSettings>("{\"Theme\":0,\"Volume\":0.8}");

        // Assert
        Assert.Equal(AlbumArtGridSize.Medium, defaultSettings.AlbumArtSize);
        Assert.NotNull(restored);
        Assert.Equal(expectedSize, restored!.AlbumArtSize);
        Assert.NotNull(legacyRestored);
        Assert.Equal(AlbumArtGridSize.Medium, legacyRestored!.AlbumArtSize);
    }

    /// <summary>
    /// DefaultTabBackground および TabBackgrounds の既定値、JSON ラウンドトリップ、大文字小文字非依存検索、
    /// 旧形式 JSON（キー欠落・null 値・辞書内 null エントリ）からの後方互換読み込み、および異常値クランプを検証します。
    /// </summary>
    [Fact]
    public void TabBackgroundSettings_JSONシリアライズおよび旧形式デシリアライズ_後方互換性とクランプが正しく動作すること()
    {
        // Arrange
        var defaultSettings = new UiSettings();
        var sut = new UiSettings
        {
            DefaultTabBackground = new TabBackgroundConfig
            {
                BackgroundType = TabBackgroundType.AlbumArt,
                Opacity = 0.45,
                BlurRadius = 16.0
            },
            TabBackgrounds = new Dictionary<string, TabBackgroundConfig>
            {
                ["AllSongs"] = new TabBackgroundConfig
                {
                    BackgroundType = TabBackgroundType.CustomImage,
                    ImagePath = @"C:\Wallpapers\all_songs.png",
                    Opacity = 0.8,
                    BlurRadius = 8.0
                },
                ["FutureUnknownTab"] = new TabBackgroundConfig
                {
                    BackgroundType = TabBackgroundType.AlbumArt,
                    Opacity = 0.5,
                    BlurRadius = 10.0
                }
            }
        };

        const string legacyJson = """{"Theme":0,"Volume":0.8}""";
        const string nullFieldsJson = """{"DefaultTabBackground":null,"TabBackgrounds":null}""";
        const string outOfRangeJson = """
        {
          "DefaultTabBackground": { "BackgroundType": 99, "ImagePath": "   ", "Opacity": 5.0, "BlurRadius": -12.0 },
          "TabBackgrounds": {
            "Albums": { "BackgroundType": 1, "ImagePath": "C:\\bg.jpg", "Opacity": -0.2, "BlurRadius": 999.0 },
            "NullEntry": null
          }
        }
        """;

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<UiSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<UiSettings>(legacyJson);
        var nullRestored = JsonSerializer.Deserialize<UiSettings>(nullFieldsJson);
        var outOfRangeRestored = JsonSerializer.Deserialize<UiSettings>(outOfRangeJson);

        // Assert: 既定値
        Assert.NotNull(defaultSettings.DefaultTabBackground);
        Assert.Equal(TabBackgroundType.Default, defaultSettings.DefaultTabBackground.BackgroundType);
        Assert.NotNull(defaultSettings.TabBackgrounds);
        Assert.Empty(defaultSettings.TabBackgrounds);

        // Assert: ラウンドトリップ＆大文字小文字非依存・未知キー保持
        Assert.NotNull(restored);
        Assert.Equal(TabBackgroundType.AlbumArt, restored!.DefaultTabBackground.BackgroundType);
        Assert.Equal(0.45, restored.DefaultTabBackground.Opacity);
        Assert.Equal(16.0, restored.DefaultTabBackground.BlurRadius);
        Assert.True(restored.TabBackgrounds.TryGetValue("allsongs", out var allSongsBg));
        Assert.Equal(TabBackgroundType.CustomImage, allSongsBg!.BackgroundType);
        Assert.Equal(@"C:\Wallpapers\all_songs.png", allSongsBg.ImagePath);
        Assert.True(restored.TabBackgrounds.ContainsKey("FutureUnknownTab"));

        // Assert: 旧形式・null JSON 互換
        Assert.NotNull(legacyRestored);
        Assert.Equal(TabBackgroundType.Default, legacyRestored!.DefaultTabBackground.BackgroundType);
        Assert.Empty(legacyRestored.TabBackgrounds);

        Assert.NotNull(nullRestored);
        Assert.NotNull(nullRestored!.DefaultTabBackground);
        Assert.NotNull(nullRestored.TabBackgrounds);
        Assert.Empty(nullRestored.TabBackgrounds);

        // Assert: 異常値クランプ・null エントリ除外
        Assert.NotNull(outOfRangeRestored);
        Assert.Equal(TabBackgroundType.Default, outOfRangeRestored!.DefaultTabBackground.BackgroundType);
        Assert.Null(outOfRangeRestored.DefaultTabBackground.ImagePath);
        Assert.Equal(1.0, outOfRangeRestored.DefaultTabBackground.Opacity);
        Assert.Equal(0.0, outOfRangeRestored.DefaultTabBackground.BlurRadius);
        Assert.Single(outOfRangeRestored.TabBackgrounds);
        Assert.Equal(0.0, outOfRangeRestored.TabBackgrounds["Albums"].Opacity);
        Assert.Equal(50.0, outOfRangeRestored.TabBackgrounds["Albums"].BlurRadius);
    }

    /// <summary>
    /// SpectrumBackgroundOpacity の既定値（0.35）、範囲外・NaN/Infinity のクランプおよびフォールバック、
    /// JSON ラウンドトリップ、旧形式 JSON（キー欠落）からの後方互換復元を検証します。
    /// </summary>
    [Fact]
    public void SpectrumBackgroundOpacity_既定値と範囲クランプおよびJSON後方互換_正しく正規化および復元されること()
    {
        // Arrange
        var defaultSettings = new UiSettings();
        var sut = new UiSettings { SpectrumBackgroundOpacity = 0.72 };
        var underflow = new UiSettings { SpectrumBackgroundOpacity = -0.5 };
        var overflow = new UiSettings { SpectrumBackgroundOpacity = 1.8 };
        var nanSettings = new UiSettings { SpectrumBackgroundOpacity = double.NaN };
        var posInfSettings = new UiSettings { SpectrumBackgroundOpacity = double.PositiveInfinity };
        var negInfSettings = new UiSettings { SpectrumBackgroundOpacity = double.NegativeInfinity };

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<UiSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<UiSettings>("{\"Theme\":0,\"SpectrumDisplayMode\":\"Bars\"}");

        // Assert
        Assert.Equal(UiSettings.DefaultSpectrumBackgroundOpacity, defaultSettings.SpectrumBackgroundOpacity);
        Assert.Equal(0.0, underflow.SpectrumBackgroundOpacity);
        Assert.Equal(1.0, overflow.SpectrumBackgroundOpacity);
        Assert.Equal(UiSettings.DefaultSpectrumBackgroundOpacity, nanSettings.SpectrumBackgroundOpacity);
        Assert.Equal(UiSettings.DefaultSpectrumBackgroundOpacity, posInfSettings.SpectrumBackgroundOpacity);
        Assert.Equal(UiSettings.DefaultSpectrumBackgroundOpacity, negInfSettings.SpectrumBackgroundOpacity);

        Assert.NotNull(restored);
        Assert.Equal(0.72, restored!.SpectrumBackgroundOpacity, precision: 6);
        Assert.NotNull(legacyRestored);
        Assert.Equal(UiSettings.DefaultSpectrumBackgroundOpacity, legacyRestored!.SpectrumBackgroundOpacity, precision: 6);
    }

    /// <summary>
    /// IsSidebarPinned の既定値 false、true のシリアライズ／デシリアライズ、および旧形式 JSON（キー欠落）からの後方互換読み込みを検証します
    /// </summary>
    [Fact]
    public void IsSidebarPinned_JSONシリアライズおよび旧形式デシリアライズ_既定値falseとtrue復元が正しく動作すること()
    {
        // Arrange
        var defaultSettings = new UiSettings();
        var sut = new UiSettings
        {
            IsSidebarPinned = true
        };

        // Act
        string json = JsonSerializer.Serialize(sut);
        var restored = JsonSerializer.Deserialize<UiSettings>(json);
        var legacyRestored = JsonSerializer.Deserialize<UiSettings>("{\"Theme\":0,\"LeftColumnWidth\":300}");

        // Assert
        Assert.False(defaultSettings.IsSidebarPinned);
        Assert.NotNull(restored);
        Assert.True(restored!.IsSidebarPinned);
        Assert.NotNull(legacyRestored);
        Assert.False(legacyRestored!.IsSidebarPinned);
    }

    /// <summary>
    /// SidebarMode の既定値（AutoExpand）、3 状態（AutoExpand / PinnedExpanded / PinnedCollapsed）の JSON シリアライズ／デシリアライズ、
    /// および旧形式 JSON（SidebarMode 欠落かつ IsSidebarPinned=true）からの後方互換復元を検証します
    /// </summary>
    [Fact]
    public void SidebarMode_JSONシリアライズおよび旧形式後方互換_3状態復元とIsSidebarPinned同期が正しく動作すること()
    {
        // Arrange
        var defaultSettings = new UiSettings();
        var collapsedSettings = new UiSettings();
        collapsedSettings.SetSidebarMode(SidebarDisplayMode.PinnedCollapsed);
        var expandedSettings = new UiSettings();
        expandedSettings.SetSidebarMode(SidebarDisplayMode.PinnedExpanded);

        // Act
        string collapsedJson = JsonSerializer.Serialize(collapsedSettings);
        string expandedJson = JsonSerializer.Serialize(expandedSettings);
        var restoredCollapsed = JsonSerializer.Deserialize<UiSettings>(collapsedJson);
        var restoredExpanded = JsonSerializer.Deserialize<UiSettings>(expandedJson);
        var legacyPinnedTrue = JsonSerializer.Deserialize<UiSettings>("{\"IsSidebarPinned\":true}");
        var legacyPinnedFalse = JsonSerializer.Deserialize<UiSettings>("{\"IsSidebarPinned\":false}");
        var invalidMode = JsonSerializer.Deserialize<UiSettings>("{\"SidebarMode\":999,\"IsSidebarPinned\":true}");

        // Assert
        Assert.Equal(SidebarDisplayMode.AutoExpand, defaultSettings.GetEffectiveSidebarMode());
        Assert.NotNull(restoredCollapsed);
        Assert.Equal(SidebarDisplayMode.PinnedCollapsed, restoredCollapsed!.GetEffectiveSidebarMode());
        Assert.False(restoredCollapsed.IsSidebarPinned);

        Assert.NotNull(restoredExpanded);
        Assert.Equal(SidebarDisplayMode.PinnedExpanded, restoredExpanded!.GetEffectiveSidebarMode());
        Assert.True(restoredExpanded.IsSidebarPinned);

        Assert.NotNull(legacyPinnedTrue);
        Assert.Equal(SidebarDisplayMode.PinnedExpanded, legacyPinnedTrue!.GetEffectiveSidebarMode());

        Assert.NotNull(legacyPinnedFalse);
        Assert.Equal(SidebarDisplayMode.AutoExpand, legacyPinnedFalse!.GetEffectiveSidebarMode());

        Assert.NotNull(invalidMode);
        Assert.Equal(SidebarDisplayMode.PinnedExpanded, invalidMode!.GetEffectiveSidebarMode());
    }

    /// <summary>
    /// Clone が全 UI 設定およびネストオブジェクト（ショートカット・タブ背景）のディープコピーを返すことを検証します
    /// </summary>
    [Fact]
    public void Clone_複製後にネストオブジェクトを変更しても元インスタンスに影響しないこと()
    {
        // Arrange
        var sut = new UiSettings
        {
            Theme = ThemeType.Dark,
            PlayPauseShortcut = new ShortcutKeyConfig { Key = 18, Modifiers = ShortcutModifiers.Control },
            DefaultTabBackground = new TabBackgroundConfig { BackgroundType = TabBackgroundType.AlbumArt, Opacity = 0.5 },
            TabBackgrounds = new Dictionary<string, TabBackgroundConfig>
            {
                ["Albums"] = new TabBackgroundConfig { BackgroundType = TabBackgroundType.CustomImage, ImagePath = @"C:\a.png" }
            }
        };

        // Act
        UiSettings clone = sut.Clone();
        clone.Theme = ThemeType.Light;
        clone.PlayPauseShortcut.Key = 99;
        clone.DefaultTabBackground.Opacity = 0.9;
        clone.TabBackgrounds["Albums"].ImagePath = @"C:\b.png";

        // Assert
        Assert.Equal(ThemeType.Dark, sut.Theme);
        Assert.Equal(18, sut.PlayPauseShortcut.Key);
        Assert.Equal(0.5, sut.DefaultTabBackground.Opacity);
        Assert.Equal(@"C:\a.png", sut.TabBackgrounds["Albums"].ImagePath);
    }

    /// <summary>
    /// EnableGlobalShortcuts の既定値（false）、JSON シリアライズ／デシリアライズ互換性、および Clone 保持を検証します
    /// </summary>
    [Fact]
    public void EnableGlobalShortcuts_既定値とJSON往復およびClone_後方互換性と複製が正しく動作すること()
    {
        // Arrange
        var defaultSettings = new UiSettings();
        var enabledSettings = new UiSettings
        {
            EnableGlobalShortcuts = true
        };

        // Act
        string json = JsonSerializer.Serialize(enabledSettings);
        UiSettings? restored = JsonSerializer.Deserialize<UiSettings>(json);
        UiSettings? legacyRestored = JsonSerializer.Deserialize<UiSettings>("{\"Theme\":0}");
        UiSettings cloned = enabledSettings.Clone();
        cloned.EnableGlobalShortcuts = false;

        // Assert
        Assert.False(defaultSettings.EnableGlobalShortcuts);
        Assert.NotNull(restored);
        Assert.True(restored!.EnableGlobalShortcuts);
        Assert.NotNull(legacyRestored);
        Assert.False(legacyRestored!.EnableGlobalShortcuts);
        Assert.True(enabledSettings.EnableGlobalShortcuts);
    }

    /// <summary>
    /// IsSidebarPlaylistsExpanded および PinnedPlaylistIds の既定値、JSON 往復、異常値正規化、
    /// および Clone 時のディープコピーを検証します
    /// </summary>
    [Fact]
    public void SidebarPlaylistsSettings_JSON往復と異常値正規化およびClone_安全に復元および複製されること()
    {
        // Arrange
        const string id1 = "11111111-1111-1111-1111-111111111111";
        const string id2 = "22222222-2222-2222-2222-222222222222";
        var defaultSettings = new UiSettings();
        var sut = new UiSettings
        {
            IsSidebarPlaylistsExpanded = true,
            PinnedPlaylistIds = [id2, "  ", "", "not-a-guid", "00000000-0000-0000-0000-000000000000", id1, id2.ToUpperInvariant(), $" {id1} "]
        };
        const string legacyJson = """{"Theme":0,"IsSidebarPinned":true}""";
        const string nullJson = """{"PinnedPlaylistIds":null}""";

        // Act
        string json = JsonSerializer.Serialize(sut);
        UiSettings? restored = JsonSerializer.Deserialize<UiSettings>(json);
        UiSettings? legacyRestored = JsonSerializer.Deserialize<UiSettings>(legacyJson);
        UiSettings? nullRestored = JsonSerializer.Deserialize<UiSettings>(nullJson);
        UiSettings cloned = sut.Clone();
        cloned.PinnedPlaylistIds.Clear();

        // Assert: 既定値
        Assert.False(defaultSettings.IsSidebarPlaylistsExpanded);
        Assert.Empty(defaultSettings.PinnedPlaylistIds);

        // Assert: 正規化（順序保持・重複/空/不正値除去）
        Assert.Equal([id2, id1], sut.PinnedPlaylistIds);

        // Assert: JSON 往復
        Assert.NotNull(restored);
        Assert.True(restored!.IsSidebarPlaylistsExpanded);
        Assert.Equal([id2, id1], restored.PinnedPlaylistIds);

        // Assert: 旧形式・null JSON 後方互換
        Assert.NotNull(legacyRestored);
        Assert.False(legacyRestored!.IsSidebarPlaylistsExpanded);
        Assert.Empty(legacyRestored.PinnedPlaylistIds);
        Assert.NotNull(nullRestored);
        Assert.Empty(nullRestored!.PinnedPlaylistIds);

        // Assert: Clone 独立性
        Assert.Equal([id2, id1], sut.PinnedPlaylistIds);
    }
}
