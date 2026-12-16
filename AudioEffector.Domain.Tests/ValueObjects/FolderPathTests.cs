using System;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.ValueObjects;

/// <summary>
/// <see cref="FolderPath"/> 値オブジェクトの正規化・表示名抽出・配下判定を検証する単体テスト
/// </summary>
[Trait("Category", "Unit")]
public class FolderPathTests
{
    /// <summary>
    /// 有効なフォルダパスを指定した場合、前後空白および末尾区切り文字が正規化され FolderName が正しく抽出されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(@"  C:\Music\Rock\  ", @"C:\Music\Rock", "Rock")]
    [InlineData(@"C:\Music\Jazz/", @"C:\Music\Jazz", "Jazz")]
    [InlineData(@"C:\Music\Classic", @"C:\Music\Classic", "Classic")]
    public void Create_有効なフォルダパス_正規化済みパスとフォルダ名が取得できること(
        string rawPath,
        string expectedPath,
        string expectedFolderName)
    {
        // Arrange & Act
        var sut = FolderPath.Create(rawPath);

        // Assert
        Assert.False(sut.IsEmpty);
        Assert.Equal(expectedPath, sut.Value);
        Assert.Equal(expectedFolderName, sut.FolderName);
        Assert.Equal(expectedPath, sut.ToString());
    }

    /// <summary>
    /// ルートディレクトリおよびドライブ指定子のみの場合、ルート表記を維持して正規化されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(@"C:\", @"C:\", @"C:\")]
    [InlineData(@"C:", @"C:\", @"C:\")]
    public void Create_ルートパスおよびドライブ指定子_ルート表記が維持されること(
        string rawPath,
        string expectedPath,
        string expectedFolderName)
    {
        // Arrange & Act
        var sut = FolderPath.Create(rawPath);

        // Assert
        Assert.Equal(expectedPath, sut.Value);
        Assert.Equal(expectedFolderName, sut.FolderName);
    }

    /// <summary>
    /// 空文字・空白・null を指定した場合に Create は ArgumentException をスローし、TryCreate は null、FromNullable は Empty を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CreateおよびTryCreate_空または空白文字列_期待通りの検証結果を返すこと(string? invalidPath)
    {
        // Arrange & Act & Assert
        Assert.Throws<ArgumentException>(() => FolderPath.Create(invalidPath!));
        Assert.Null(FolderPath.TryCreate(invalidPath));

        var nullable = FolderPath.FromNullable(invalidPath);
        Assert.True(nullable.IsEmpty);
        Assert.Equal(string.Empty, nullable.Value);
        Assert.Equal(string.Empty, nullable.FolderName);
        Assert.Equal(string.Empty, nullable.ToNormalizedKey());
    }

    /// <summary>
    /// ToNormalizedKey が末尾区切り文字を除去した小文字キーを返すことを検証します。
    /// </summary>
    [Fact]
    public void ToNormalizedKey_大文字小文字混在パス_小文字正規化キーを返すこと()
    {
        // Arrange
        var sut1 = FolderPath.Create(@"C:\Music\MyAlbum\");
        var sut2 = FolderPath.Create(@"c:\music\myalbum");

        // Act
        string key1 = sut1.ToNormalizedKey();
        string key2 = sut2.ToNormalizedKey();

        // Assert
        Assert.Equal(@"c:\music\myalbum", key1);
        Assert.Equal(key1, key2);
    }

    /// <summary>
    /// Contains および ContainsPath がフォルダ配下を正しく判定し、兄弟プレフィックス（Music vs Music2）を誤一致させないことを検証します。
    /// </summary>
    [Theory]
    [InlineData(@"C:\Music", @"C:\Music\song.flac", true)]
    [InlineData(@"C:\Music\", @"c:\music\sub\song.mp3", true)]
    [InlineData(@"C:\Music", @"C:\Music2\song.flac", false)]
    [InlineData(@"C:\Music", @"D:\Music\song.flac", false)]
    public void Contains_配下ファイルおよび兄弟プレフィックス_境界を正確に判定すること(
        string rootFolder,
        string filePath,
        bool expected)
    {
        // Arrange
        var sut = FolderPath.Create(rootFolder);
        var audioPath = AudioPath.Create(filePath);

        // Act
        bool containsAudioPath = sut.Contains(audioPath);
        bool containsRawPath = sut.ContainsPath(filePath);

        // Assert
        Assert.Equal(expected, containsAudioPath);
        Assert.Equal(expected, containsRawPath);
        Assert.Equal(expected, audioPath.IsUnderFolder(sut));
    }
}
