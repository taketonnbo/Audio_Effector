using System;
using System.IO;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities.DataTransfer;
using Moq;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// <see cref="DevicePathHelper"/> のパス解決・ルート境界判定・保存ファイル名正規化を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class DevicePathHelperTests
{
    /// <summary>
    /// IsDeviceRootPath が FileSystem および MTP のルートパスを正しく判定することを検証します。
    /// </summary>
    [Theory]
    [InlineData(ConnectedDeviceKind.FileSystem, @"E:\", @"E:\", true)]
    [InlineData(ConnectedDeviceKind.FileSystem, @"E:\", @"E:\Music", false)]
    [InlineData(ConnectedDeviceKind.Mtp, @"\", @"\", true)]
    [InlineData(ConnectedDeviceKind.Mtp, @"\", @"\Internal", false)]
    public void IsDeviceRootPath_接続種別とパス指定時_正しくルート判定すること(
        ConnectedDeviceKind kind,
        string rootPath,
        string targetPath,
        bool expected)
    {
        // Arrange & Act
        bool actual = DevicePathHelper.IsDeviceRootPath(kind, rootPath, targetPath);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// IsDestinationWithinRootPath および IsPathWithinDirectory が兄弟プレフィックス誤一致を防ぎつつ配下判定を行うことを検証します。
    /// </summary>
    [Fact]
    public void パス境界判定_配下パスと兄弟プレフィックスパス指定時_境界を正確に判定すること()
    {
        // Arrange
        string root = @"E:\Music";
        string child = @"E:\Music\Artist";
        string sibling = @"E:\Music2\Artist";

        // Act
        bool rootWithinRoot = DevicePathHelper.IsDestinationWithinRootPath(root, root);
        bool childWithinRoot = DevicePathHelper.IsDestinationWithinRootPath(child, root);
        bool siblingWithinRoot = DevicePathHelper.IsDestinationWithinRootPath(sibling, root);
        bool childWithinDir = DevicePathHelper.IsPathWithinDirectory(child, root);
        bool siblingWithinDir = DevicePathHelper.IsPathWithinDirectory(sibling, root);

        // Assert
        Assert.True(rootWithinRoot);
        Assert.True(childWithinRoot);
        Assert.False(siblingWithinRoot);
        Assert.True(childWithinDir);
        Assert.False(siblingWithinDir);
    }

    /// <summary>
    /// AreDevicePathsEqual が区切り文字や末尾スラッシュの差異を吸収して同一判定することを検証します。
    /// </summary>
    [Fact]
    public void AreDevicePathsEqual_スラッシュ差異と末尾区切り混在時_同一と判定すること()
    {
        // Arrange & Act
        bool sameSubdir = DevicePathHelper.AreDevicePathsEqual(@"\Internal/Music/", @"\Internal\Music");
        bool sameRoot = DevicePathHelper.AreDevicePathsEqual("/", @"\");
        bool different = DevicePathHelper.AreDevicePathsEqual(@"\Internal\Music", @"\Internal\Podcast");

        // Assert
        Assert.True(sameSubdir);
        Assert.True(sameRoot);
        Assert.False(different);
    }

    /// <summary>
    /// ResolveImportFileName がコロン含むファイル名のサニタイズおよび相対セグメント拒否を正しく行うことを検証します。
    /// </summary>
    [Fact]
    public void ResolveImportFileName_禁止文字含むパスや不正セグメント指定時_期待通り正規化または拒否すること()
    {
        // Arrange
        var validTrack = new DeviceTrack("01_Re:Zero.mp3", "Artist", "Album", @"\Music\Artist\Album\01_Re:Zero.mp3");
        var dotDotTrack = new DeviceTrack("..", "Artist", "Album", "..");

        // Act
        string validName = DevicePathHelper.ResolveImportFileName(validTrack);
        string rejectedName = DevicePathHelper.ResolveImportFileName(dotDotTrack);

        // Assert
        Assert.Equal("01_Re_Zero.mp3", validName);
        Assert.Equal(string.Empty, rejectedName);
    }

    /// <summary>
    /// IsDestinationWithinLibrary が設定サービス未指定時・ライブラリ設定あり時・不一致時に期待通りの真偽値を返すことを検証します。
    /// </summary>
    [Fact]
    public void IsDestinationWithinLibrary_ライブラリ設定状態別_期待通り判定すること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_LibPath_{Guid.NewGuid():N}");
        string libPath = Path.Combine(tempRoot, "Library");
        string subPath = Path.Combine(libPath, "Artist", "Album");
        string outsidePath = Path.Combine(tempRoot, "Library2");

        var mockSettings = new Mock<ISettingsService>();
        mockSettings.Setup(s => s.LoadSettingsAsync(System.Threading.CancellationToken.None)).ReturnsAsync(
            Domain.Entities.AppSettings.Default.WithLibrary(l => l.WithLastLibraryPath(Domain.ValueObjects.FolderPath.Create(libPath))));

        // Act
        bool whenNullSettings = DevicePathHelper.IsDestinationWithinLibrary(outsidePath, null);
        bool inside = DevicePathHelper.IsDestinationWithinLibrary(subPath, mockSettings.Object);
        bool outside = DevicePathHelper.IsDestinationWithinLibrary(outsidePath, mockSettings.Object);

        // Assert
        Assert.True(whenNullSettings);
        Assert.True(inside);
        Assert.False(outside);
    }
}
