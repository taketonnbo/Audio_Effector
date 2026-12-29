using System;
using System.Collections.Generic;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Entities.DataTransfer;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Entities;

/// <summary>
/// <see cref="Entity{TId}"/> 基底クラスの同一性判定・演算子・ハッシュコード統一を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class EntityTests
{
    /// <summary>
    /// 主要なドメインエンティティがすべて <see cref="Entity{TId}"/> を継承していることを検証します。
    /// </summary>
    [Fact]
    public void 全ドメインエンティティ_Entity基底クラスを継承していること()
    {
        Assert.True(typeof(Entity<TrackId>).IsAssignableFrom(typeof(Track)));
        Assert.True(typeof(Entity<AlbumId>).IsAssignableFrom(typeof(Album)));
        Assert.True(typeof(Entity<PlaylistId>).IsAssignableFrom(typeof(UserPlaylist)));
        Assert.True(typeof(Entity<EqualizerPresetId>).IsAssignableFrom(typeof(EqualizerPreset)));
        Assert.True(typeof(Entity<TrackId>).IsAssignableFrom(typeof(TrackListeningStat)));
        Assert.True(typeof(Entity<DevicePath>).IsAssignableFrom(typeof(DeviceAlbum)));
        Assert.True(typeof(Entity<DevicePath>).IsAssignableFrom(typeof(DeviceTrack)));
    }

    /// <summary>
    /// 同一の識別子を持つ異種エンティティ同士（Track と TrackListeningStat、DeviceAlbum と DeviceTrack）が不等価と判定されることを検証します。
    /// </summary>
    [Fact]
    public void Entity_同一IDでも異なる具体型の場合_不等価と判定されること()
    {
        // Arrange
        var sharedTrackId = TrackId.New();
        Entity<TrackId> track = new Track(sharedTrackId, AudioPath.Create(@"C:\Music\01.flac"), "Song", "Artist", "Album", TimeSpan.FromMinutes(3));
        Entity<TrackId> stat = new TrackListeningStat(sharedTrackId);

        var sharedDevicePath = DevicePath.Create(@"E:\Music\Item");
        Entity<DevicePath> deviceAlbum = new DeviceAlbum("Album", "Artist", sharedDevicePath);
        Entity<DevicePath> deviceTrack = new DeviceTrack("Song", "Artist", "Album", sharedDevicePath);

        // Act & Assert
        Assert.False(track.Equals(stat));
        Assert.False(stat.Equals(track));
        Assert.False(track == stat);
        Assert.True(track != stat);

        Assert.False(deviceAlbum.Equals(deviceTrack));
        Assert.False(deviceTrack.Equals(deviceAlbum));
        Assert.False(deviceAlbum == deviceTrack);
        Assert.True(deviceAlbum != deviceTrack);
    }

    /// <summary>
    /// 演算子 == / != が null 比較および参照・ID 一致に対して一貫して動作することを検証します。
    /// </summary>
    [Fact]
    public void Entity演算子_nullおよび同一IDと異IDの比較_期待通りに判定されること()
    {
        // Arrange
        var sharedId = PlaylistId.New();
        UserPlaylist? left = new UserPlaylist(sharedId, "Playlist A");
        UserPlaylist? sameId = new UserPlaylist(sharedId, "Playlist B");
        UserPlaylist? differentId = new UserPlaylist(PlaylistId.New(), "Playlist A");
        UserPlaylist? nullPlaylist = null;
        UserPlaylist? anotherNull = null;

        // Act & Assert
        Assert.True(left == sameId);
        Assert.False(left != sameId);
        Assert.False(left == differentId);
        Assert.True(left != differentId);
        Assert.False(left == nullPlaylist);
        Assert.False(nullPlaylist == left);
        Assert.True(left != nullPlaylist);
        Assert.True(nullPlaylist == anotherNull);
        Assert.False(nullPlaylist != anotherNull);
    }

    /// <summary>
    /// 同一 ID を持つ別インスタンスが HashSet 上で重複排除されることを検証します。
    /// </summary>
    [Fact]
    public void Entity_HashSet格納時_同一IDの別インスタンスが重複排除されること()
    {
        // Arrange
        var presetId = EqualizerPresetId.New();
        var preset1 = EqualizerPreset.CreateFlat("Flat 1", presetId);
        var preset2 = EqualizerPreset.CreateFlat("Flat 2", presetId);

        // Act
        var set = new HashSet<EqualizerPreset> { preset1, preset2 };

        // Assert
        Assert.Single(set);
        Assert.Equal(preset1.GetHashCode(), preset2.GetHashCode());
    }
}
