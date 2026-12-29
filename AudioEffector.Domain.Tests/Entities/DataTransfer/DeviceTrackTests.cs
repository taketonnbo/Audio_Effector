using System;
using System.ComponentModel;
using AudioEffector.Domain.Entities.DataTransfer;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Entities.DataTransfer;

/// <summary>
/// <see cref="DeviceTrack"/> ドメインエンティティの純粋性・正規化・等価性に関する単体テスト
/// </summary>
[Trait("Category", "Unit")]
public sealed class DeviceTrackTests
{
    /// <summary>
    /// DeviceTrack が INotifyPropertyChanged を実装していないこと（WPF 依存分離）を検証します。
    /// </summary>
    [Fact]
    public void DeviceTrack_型定義_INotifyPropertyChangedを実装していないこと()
    {
        // Act & Assert
        Assert.False(typeof(INotifyPropertyChanged).IsAssignableFrom(typeof(DeviceTrack)));
    }

    /// <summary>
    /// コンストラクタで空白・未設定値や負のファイルサイズが正規化されることを検証します。
    /// </summary>
    [Fact]
    public void Constructor_空メタデータおよび負サイズ指定時_規定値とファイル名へ正規化されること()
    {
        // Act
        var track = new DeviceTrack("  ", "", " ", @"E:\Music\Artist\Album\01_Song.mp3", -100);

        // Assert
        Assert.Equal("01_Song.mp3", track.Title);
        Assert.Equal("Unknown Artist", track.Artist);
        Assert.Equal("Unknown Album", track.Album);
        Assert.Equal(DevicePath.Create(@"E:\Music\Artist\Album\01_Song.mp3"), track.Path);
        Assert.Equal(typeof(DevicePath), typeof(DeviceTrack).GetProperty(nameof(DeviceTrack.Path))?.PropertyType);
        Assert.Equal(0L, track.FileSizeBytes);
    }

    /// <summary>
    /// コンストラクタで有効なメタデータがトリミングされて保持されることを検証します。
    /// </summary>
    [Fact]
    public void Constructor_有効値指定時_トリミングして各プロパティが保持されること()
    {
        // Act
        var track = new DeviceTrack(" Song A ", " Artist A ", " Album A ", @"\Music\01.flac", 4096);

        // Assert
        Assert.Equal("Song A", track.Title);
        Assert.Equal("Artist A", track.Artist);
        Assert.Equal("Album A", track.Album);
        Assert.Equal(DevicePath.Create(@"\Music\01.flac"), track.Path);
        Assert.Equal(4096L, track.FileSizeBytes);
        Assert.Equal(@"Artist A - Song A (\Music\01.flac)", track.ToString());
    }

    /// <summary>
    /// パスの大文字小文字を区別せず等価性とハッシュコードが一致することを検証します。
    /// </summary>
    [Fact]
    public void EqualsAndGetHashCode_大文字小文字違いの同一パス_等価と判定されること()
    {
        // Arrange
        var left = new DeviceTrack("Song A", "Artist A", "Album A", @"E:\Music\01.mp3", 1024);
        var right = new DeviceTrack("Different", "Other", "Other", @"e:\music\01.MP3", 2048);
        var other = new DeviceTrack("Song A", "Artist A", "Album A", @"E:\Music\02.mp3", 1024);

        // Assert
        Assert.True(left.Equals(right));
        Assert.True(left.Equals((object)right));
        Assert.Equal(left.GetHashCode(), right.GetHashCode());
        Assert.False(left.Equals(other));
        Assert.False(left.Equals(null));
    }
}
