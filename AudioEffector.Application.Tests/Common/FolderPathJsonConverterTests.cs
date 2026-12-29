using System;
using System.Text.Json;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Application.Tests.Common;

/// <summary>
/// <see cref="FolderPathJsonConverter"/> および <see cref="SettingsFileDocument"/> による
/// 既存 <c>settings.json</c> 形式との後方互換性・往復シリアライズを検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class FolderPathJsonConverterTests
{
    /// <summary>
    /// 既存の文字列 Path 形式を持つ settings.json（ラップ形式および旧フラット形式）が正しくデシリアライズされ、
    /// 再シリアライズ時も文字列形式を維持することを検証します。
    /// </summary>
    [Fact]
    public void SettingsFileDocument_既存文字列Path形式のsettingsJsonを読み込み文字列形式で再出力できること()
    {
        // Arrange
        const string legacyFlatJson = """
        {
          "LastLibraryPath": "C:\\Music",
          "QuickAccessFolders": [
            { "Name": " ハイレゾ ", "Path": "D:\\Audio\\HiRes\\" }
          ],
          "RecentScannedFolders": [
            { "Path": "E:\\Library\\Jazz\\", "LastScannedAtUtc": "2026-12-03T10:30:00Z" }
          ],
          "ShuffleSettings": {
            "Mode": 1,
            "ArtistAffinity": -0.6,
            "AlbumAffinity": 0.4,
            "YearAffinity": 0.2,
            "PlayCountBalance": -0.3
          }
        }
        """;

        // Act
        SettingsFileDocument parsed = SettingsFileDocument.Parse(legacyFlatJson);
        string reserialized = JsonSerializer.Serialize(parsed, SettingsFileDocument.SerializerOptions);
        SettingsFileDocument roundTripped = SettingsFileDocument.Parse(reserialized);
        var parsedDomain = parsed.ToDomainSettings();
        var roundTrippedDomain = roundTripped.ToDomainSettings();

        // Assert
        Assert.Single(parsedDomain.Library.QuickAccessFolders);
        Assert.Equal("ハイレゾ", parsedDomain.Library.QuickAccessFolders[0].Name);
        Assert.Equal(FolderPath.Create(@"D:\Audio\HiRes"), parsedDomain.Library.QuickAccessFolders[0].Path);

        Assert.Single(parsedDomain.Library.RecentScannedFolders);
        Assert.Equal(FolderPath.Create(@"E:\Library\Jazz"), parsedDomain.Library.RecentScannedFolders[0].Path);

        Assert.Equal(ShuffleMode.Probabilistic, parsedDomain.Playback.ShuffleSettings.Mode);
        Assert.Equal(-0.6, parsedDomain.Playback.ShuffleSettings.ArtistAffinity);
        Assert.Equal(0.4, parsedDomain.Playback.ShuffleSettings.AlbumAffinity);

        Assert.Contains("\"Path\": \"D:\\\\Audio\\\\HiRes\"", reserialized, StringComparison.Ordinal);
        Assert.Contains("\"Path\": \"E:\\\\Library\\\\Jazz\"", reserialized, StringComparison.Ordinal);
        Assert.Equal(parsedDomain.Library.QuickAccessFolders[0], roundTrippedDomain.Library.QuickAccessFolders[0]);
        Assert.Equal(parsedDomain.Library.RecentScannedFolders[0], roundTrippedDomain.Library.RecentScannedFolders[0]);
        Assert.Equal(parsedDomain.Playback.ShuffleSettings, roundTrippedDomain.Playback.ShuffleSettings);
    }

    /// <summary>
    /// FolderPathJsonConverter が null およびオブジェクト形式（{"Value": "..."}）も安全に読み込めることを検証します。
    /// </summary>
    [Fact]
    public void FolderPathJsonConverter_nullおよびオブジェクト形式JSONを安全にデシリアライズできること()
    {
        // Arrange
        JsonSerializerOptions options = SettingsFileDocument.SerializerOptions;

        // Act
        FolderPath fromNull = JsonSerializer.Deserialize<FolderPath>("null", options);
        FolderPath fromObject = JsonSerializer.Deserialize<FolderPath>("{\"Value\":\"D:\\\\Music\\\\\"}", options);
        FolderPath fromString = JsonSerializer.Deserialize<FolderPath>("\"D:\\\\Music\\\\\"", options);

        // Assert
        Assert.True(fromNull.IsEmpty);
        Assert.Equal(FolderPath.Create(@"D:\Music"), fromObject);
        Assert.Equal(FolderPath.Create(@"D:\Music"), fromString);
    }
}
