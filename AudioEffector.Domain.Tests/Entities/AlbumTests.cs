using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Entities;

/// <summary>
/// AlbumエンティティのID・等価性・代表トラックパス取得などドメインロジックを検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class AlbumTests
{
    /// <summary>
    /// Album エンティティが INotifyPropertyChanged および UI 一時状態プロパティを持たず、Tracks が読み取り専用コレクションとしてカプセル化されていることを検証します。
    /// </summary>
    [Fact]
    public void Album_UI関心事が完全に分離されTracksが読み取り専用であること()
    {
        // Arrange
        var type = typeof(Album);

        // Act & Assert
        Assert.False(typeof(System.ComponentModel.INotifyPropertyChanged).IsAssignableFrom(type));
        Assert.Null(type.GetProperty("IsSelected"));
        Assert.Null(type.GetProperty("IsOnDevice"));
        Assert.Null(type.GetProperty("IsTracksExpanded"));
        Assert.Null(type.GetProperty("RepresentativeTrackFilePath"));

        var tracksProperty = type.GetProperty(nameof(Album.Tracks));
        Assert.NotNull(tracksProperty);
        Assert.Equal(typeof(IReadOnlyList<Track>), tracksProperty.PropertyType);
        Assert.Null(tracksProperty.SetMethod);
    }

    /// <summary>
    /// コンストラクタでIDを省略した場合、空でない一意のAlbumIdが自動採番されることを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_ID未指定時_空でない一意のAlbumIdが採番されること()
    {
        // Arrange & Act
        var sut1 = new Album("Discovery", "Daft Punk");
        var sut2 = new Album("Discovery", "Daft Punk");

        // Assert
        Assert.NotEqual(Guid.Empty, sut1.Id.Value);
        Assert.NotEqual(Guid.Empty, sut2.Id.Value);
        Assert.NotEqual(sut1.Id, sut2.Id);
    }

    /// <summary>
    /// コンストラクタで明示的にAlbumIdを指定した場合、その値が保持されTitleやArtistを変更してもIDが不変であることを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_明示的ID指定時_メタデータ変更後も指定されたAlbumIdが維持されること()
    {
        // Arrange
        var explicitId = AlbumId.New();
        var sut = new Album("Discovery", "Daft Punk", 2001, null, explicitId);

        // Act
        sut.UpdateMetadata("Discovery (Remastered)", "Daft Punk (JP)", 2021);

        // Assert
        Assert.Equal(explicitId, sut.Id);
        Assert.Equal("Discovery (Remastered)", sut.Title);
        Assert.Equal("Discovery (Remastered)", sut.Name);
        Assert.Equal("Daft Punk (JP)", sut.Artist);
        Assert.Equal(2021u, sut.Year);
    }

    /// <summary>
    /// AlbumのEqualsおよびGetHashCodeがIdの同一性に基づいて判定されることを検証します。
    /// </summary>
    [Fact]
    public void EqualsおよびGetHashCode_Id基準で同一性が判定されること()
    {
        // Arrange
        var sharedId = AlbumId.New();
        var album1 = new Album("Title A", "Artist A", id: sharedId);
        var album2 = new Album("Title B", "Artist B", id: sharedId);
        var album3 = new Album("Title A", "Artist A", id: AlbumId.New());

        // Act
        var set = new HashSet<Album> { album1, album2, album3 };

        // Assert
        Assert.True(album1.Equals(album2));
        Assert.Equal(album1.GetHashCode(), album2.GetHashCode());
        Assert.False(album1.Equals(album3));
        Assert.Equal(2, set.Count);
    }

    /// <summary>
    /// ReplaceTracks、AddTrack、RemoveTrack、ClearTracks により収録トラックおよび集計値（TrackCount / TotalFileSizeBytes）が正しく更新されることを検証します。
    /// </summary>
    [Fact]
    public void トラック操作メソッド_ReplaceTracksとAddTrackとRemoveTrackとClearTracks_正しく集計値が更新されること()
    {
        // Arrange
        var sut = new Album("Discovery", "Daft Punk");
        var track1 = new Track { Title = "Track 1", FileSizeBytes = 1_000L };
        var track2 = new Track { Title = "Track 2", FileSizeBytes = 2_000L };

        // Act 1: ReplaceTracks
        sut.ReplaceTracks([track1]);
        long afterReplace = sut.TotalFileSizeBytes;

        // Act 2: AddTrack
        sut.AddTrack(track2);
        long afterAdd = sut.TotalFileSizeBytes;

        // Act 3: RemoveTrack
        bool removed = sut.RemoveTrack(track1);
        long afterRemove = sut.TotalFileSizeBytes;

        // Act 4: ClearTracks
        sut.ClearTracks();

        // Assert
        Assert.Equal(1_000L, afterReplace);
        Assert.Equal(3_000L, afterAdd);
        Assert.True(removed);
        Assert.Equal(2_000L, afterRemove);
        Assert.Empty(sut.Tracks);
        Assert.Equal(0, sut.TrackCount);
        Assert.Equal(0L, sut.TotalFileSizeBytes);
    }

    /// <summary>
    /// TotalFileSizeBytes が FileSizeBytes が null のトラックを含んでいても例外なく合算し、空の場合は 0 を返すことを検証します。
    /// </summary>
    [Fact]
    public void TotalFileSizeBytes_nullトラック混在時と空アルバム時_安全に合算されること()
    {
        // Arrange
        var emptyAlbum = new Album("Empty", "Artist");
        var sut = new Album("Mixed", "Artist", 2024, new[]
        {
            new Track { Title = "Track 1", FileSizeBytes = 10_000_000L },
            new Track { Title = "Track 2", FileSizeBytes = null },
            new Track { Title = "Track 3", FileSizeBytes = 25_500_000L },
        });

        // Act
        long emptyTotal = emptyAlbum.TotalFileSizeBytes;
        long mixedTotal = sut.TotalFileSizeBytes;

        // Assert
        Assert.Equal(0L, emptyTotal);
        Assert.Equal(35_500_000L, mixedTotal);
    }

    /// <summary>
    /// Title・Name・Artist・Year に public set が存在せず、UpdateMetadata 経由でのみ正規化付き更新ができることを検証します。
    /// </summary>
    [Fact]
    public void カプセル化_メタデータプロパティにpublicセッターがなくUpdateMetadataで正規化されること()
    {
        // Arrange
        var type = typeof(Album);
        var sut = new Album("Initial", "Initial Artist", 2020);

        // Act
        sut.UpdateMetadata("   ", "  New Artist  ", 2026);

        // Assert
        Assert.Null(type.GetProperty(nameof(Album.Title))?.SetMethod);
        Assert.Null(type.GetProperty(nameof(Album.Name))?.SetMethod);
        Assert.Null(type.GetProperty(nameof(Album.Artist))?.SetMethod);
        Assert.Null(type.GetProperty(nameof(Album.Year))?.SetMethod);
        Assert.Equal("Unknown Album", sut.Title);
        Assert.Equal("Unknown Album", sut.Name);
        Assert.Equal("New Artist", sut.Artist);
        Assert.Equal(2026u, sut.Year);
    }

    /// <summary>
    /// コンストラクタ・AddTrack・ReplaceTracks で同一 TrackId の重複トラックが先勝ちで排除されることを検証します。
    /// </summary>
    [Fact]
    public void 重複トラック防止_コンストラクタとAddTrackとReplaceTracks_同一TrackIdの重複が排除されること()
    {
        // Arrange
        var sharedId = TrackId.New();
        var track1 = new Track(sharedId, AudioPath.Create(@"C:\Music\01.flac"), "Track 1", "Artist", "Album", TimeSpan.FromMinutes(3));
        var track1Duplicate = new Track(sharedId, AudioPath.Create(@"C:\Music\01_copy.flac"), "Track 1 Copy", "Artist", "Album", TimeSpan.FromMinutes(3));
        var track2 = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\02.flac"), "Track 2", "Artist", "Album", TimeSpan.FromMinutes(4));

        // Act 1: コンストラクタ
        var sut = new Album("Album A", "Artist A", 2026, [track1, track1Duplicate, track2]);

        // Assert 1
        Assert.Equal(2, sut.TrackCount);
        Assert.Same(track1, sut.Tracks[0]);
        Assert.Same(track2, sut.Tracks[1]);

        // Act 2: AddTrack（重複追加）
        sut.AddTrack(track1Duplicate);

        // Assert 2
        Assert.Equal(2, sut.TrackCount);

        // Act 3: ReplaceTracks（重複混在）
        sut.ReplaceTracks([track2, track1Duplicate, track2, track1]);

        // Assert 3
        Assert.Equal(2, sut.TrackCount);
        Assert.Same(track2, sut.Tracks[0]);
        Assert.Same(track1Duplicate, sut.Tracks[1]);
    }
}
