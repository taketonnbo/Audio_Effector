using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using AudioEffector.Domain.Entities.DataTransfer;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Entities.DataTransfer;

/// <summary>
/// <see cref="DeviceAlbum"/> ドメインエンティティの純粋性・カプセル化操作・等価性に関する単体テスト
/// </summary>
[Trait("Category", "Unit")]
public sealed class DeviceAlbumTests
{
    /// <summary>
    /// DeviceAlbum が INotifyPropertyChanged および ObservableCollection を保持しないことを検証します。
    /// </summary>
    [Fact]
    public void DeviceAlbum_型定義_WPFバインディング依存を持たないこと()
    {
        // Arrange
        var tracksProp = typeof(DeviceAlbum).GetProperty(nameof(DeviceAlbum.Tracks));

        // Assert
        Assert.False(typeof(INotifyPropertyChanged).IsAssignableFrom(typeof(DeviceAlbum)));
        Assert.NotNull(tracksProp);
        Assert.Equal(typeof(IReadOnlyList<DeviceTrack>), tracksProp!.PropertyType);
        Assert.False(typeof(ObservableCollection<DeviceTrack>).IsAssignableFrom(tracksProp.PropertyType));
    }

    /// <summary>
    /// コンストラクタで初期値正規化および初期トラック登録が行われることを検証します。
    /// </summary>
    [Fact]
    public void Constructor_空文字と初期トラック指定時_正規化されトラックが保持されること()
    {
        // Arrange
        var track = new DeviceTrack("01.mp3", "Artist", "Album", @"\Music\01.mp3");

        // Act
        var album = new DeviceAlbum("  ", "", @"\Music\Album", new[] { track });

        // Assert
        Assert.Equal("Unknown Album", album.Title);
        Assert.Equal("Unknown Artist", album.Artist);
        Assert.Equal(DevicePath.Create(@"\Music\Album"), album.Path);
        Assert.Equal(typeof(DevicePath), typeof(DeviceAlbum).GetProperty(nameof(DeviceAlbum.Path))?.PropertyType);
        Assert.Single(album.Tracks);
        Assert.Same(track, album.Tracks[0]);
    }

    /// <summary>
    /// AddTrack・RemoveTrack・ReplaceTracks・UpdateArtist のドメイン操作が正しく動作することを検証します。
    /// </summary>
    [Fact]
    public void DomainMethods_追加削除置換アーティスト更新_状態が正しく遷移すること()
    {
        // Arrange
        var album = new DeviceAlbum("Album A", "Artist A", @"\Music\Artist A\Album A");
        var t1 = new DeviceTrack("01.mp3", "Artist A", "Album A", @"\Music\Artist A\Album A\01.mp3");
        var t2 = new DeviceTrack("02.mp3", "Artist A", "Album A", @"\Music\Artist A\Album A\02.mp3");

        // Act & Assert: Add
        album.AddTrack(t1);
        album.AddTrack(t2);
        Assert.Equal(new[] { t1, t2 }, album.Tracks.ToArray());

        // Act & Assert: ReplaceTracks（順序入れ替え）
        album.ReplaceTracks(new[] { t2, t1 });
        Assert.Equal(new[] { t2, t1 }, album.Tracks.ToArray());

        // Act & Assert: RemoveTrack
        Assert.True(album.RemoveTrack(t2));
        Assert.False(album.RemoveTrack(t2));
        Assert.Single(album.Tracks);
        Assert.Same(t1, album.Tracks[0]);

        // Act & Assert: UpdateArtist
        album.UpdateArtist("Various Artists");
        Assert.Equal("Various Artists", album.Artist);

        album.UpdateArtist("   ");
        Assert.Equal("Unknown Artist", album.Artist);
    }

    /// <summary>
    /// null 引数に対して ArgumentNullException がスローされることを検証します。
    /// </summary>
    [Fact]
    public void DomainMethods_null引数指定時_ArgumentNullExceptionがスローされること()
    {
        // Arrange
        var album = new DeviceAlbum("Album A", "Artist A", @"\Music\Album A");

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => album.AddTrack(null!));
        Assert.Throws<ArgumentNullException>(() => album.AddTracks(null!));
        Assert.Throws<ArgumentNullException>(() => album.RemoveTrack(null!));
        Assert.Throws<ArgumentNullException>(() => album.ReplaceTracks(null!));
        Assert.Throws<ArgumentNullException>(() => album.ReplaceTracks(new DeviceTrack[] { null! }));
    }

    /// <summary>
    /// フォルダパスの大文字小文字を区別せず等価性とハッシュコードが一致することを検証します。
    /// </summary>
    [Fact]
    public void EqualsAndGetHashCode_大文字小文字違いの同一パス_等価と判定されること()
    {
        // Arrange
        var left = new DeviceAlbum("Album A", "Artist A", @"E:\Music\Artist\Album");
        var right = new DeviceAlbum("Other", "Other", @"e:\music\artist\album");
        var other = new DeviceAlbum("Album A", "Artist A", @"E:\Music\Artist\Other");

        // Assert
        Assert.True(left.Equals(right));
        Assert.True(left.Equals((object)right));
        Assert.Equal(left.GetHashCode(), right.GetHashCode());
        Assert.False(left.Equals(other));
        Assert.False(left.Equals(null));
    }

    /// <summary>
    /// AddTrack および ReplaceTracks で大文字・小文字違いを含む同一 DevicePath のトラックが重複排除されることを検証します。
    /// </summary>
    [Fact]
    public void 重複トラック防止_AddTrackとReplaceTracks_大文字小文字違いの同一パスが排除されること()
    {
        // Arrange
        var album = new DeviceAlbum("Album A", "Artist A", @"\Music\Album A");
        var track1 = new DeviceTrack("01.mp3", "Artist A", "Album A", @"\Music\Album A\01.mp3");
        var track1Duplicate = new DeviceTrack("01.MP3", "Artist A", "Album A", @"\music\album a\01.MP3");
        var track2 = new DeviceTrack("02.mp3", "Artist A", "Album A", @"\Music\Album A\02.mp3");

        // Act 1: AddTrack
        album.AddTrack(track1);
        album.AddTrack(track1Duplicate);
        album.AddTrack(track2);

        // Assert 1
        Assert.Equal(2, album.Tracks.Count);
        Assert.Same(track1, album.Tracks[0]);
        Assert.Same(track2, album.Tracks[1]);

        // Act 2: ReplaceTracks
        album.ReplaceTracks([track2, track1Duplicate, track1]);

        // Assert 2
        Assert.Equal(2, album.Tracks.Count);
        Assert.Same(track2, album.Tracks[0]);
        Assert.Same(track1Duplicate, album.Tracks[1]);
    }

    /// <summary>
    /// FolderPaths および AddFolderPath が初期パスを保持し、複数フォルダ追加と大文字小文字重複排除・空パス検証を行うことを検証します。
    /// </summary>
    [Fact]
    public void FolderPaths_複数フォルダ追加と重複排除_空パス指定時はArgumentExceptionとなること()
    {
        // Arrange
        var album = new DeviceAlbum("Shared Album", "Artist A", @"\Music\Artist A\Shared Album", areTracksLoaded: false);

        // Act
        album.AddFolderPath(@"\Music\Artist B\Shared Album");
        album.AddFolderPath(@"\music\artist b\shared album");

        // Assert
        Assert.False(album.AreTracksLoaded);
        Assert.Equal(2, album.FolderPaths.Count);
        Assert.Equal(DevicePath.Create(@"\Music\Artist A\Shared Album"), album.FolderPaths[0]);
        Assert.Equal(DevicePath.Create(@"\Music\Artist B\Shared Album"), album.FolderPaths[1]);
        Assert.Throws<ArgumentException>(() => album.AddFolderPath(DevicePath.Empty));
    }

    /// <summary>
    /// 未読み込み状態の DeviceAlbum に対し MarkTracksLoaded または ReplaceTracks を呼ぶと AreTracksLoaded が true へ遷移することを検証します。
    /// </summary>
    [Fact]
    public void AreTracksLoaded_未読み込みからMarkTracksLoadedまたはReplaceTracksで読み込み済みへ遷移すること()
    {
        // Arrange
        var emptyAlbum = new DeviceAlbum("Empty Album", "Artist A", @"\Music\Artist A\Empty Album", areTracksLoaded: false);
        var loadedAlbum = new DeviceAlbum("Loaded Album", "Artist A", @"\Music\Artist A\Loaded Album", areTracksLoaded: false);

        // Act
        emptyAlbum.MarkTracksLoaded();
        loadedAlbum.ReplaceTracks(Array.Empty<DeviceTrack>());

        // Assert
        Assert.True(emptyAlbum.AreTracksLoaded);
        Assert.Empty(emptyAlbum.Tracks);
        Assert.True(loadedAlbum.AreTracksLoaded);
        Assert.Empty(loadedAlbum.Tracks);
    }
}
