using System;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Entities;

/// <summary>
/// <see cref="TrackListeningStat"/>・<see cref="TrackPlayRecord"/>・<see cref="ListeningStatsSnapshot"/> のドメイン振る舞いを検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class TrackListeningStatTests
{
    /// <summary>
    /// 再生完了記録を複数回呼び出した際、累計再生回数・累計再生時間・最終再生日時・最近再生日時が正しく更新されることを検証します。
    /// </summary>
    [Fact]
    public void RecordPlaybackCompleted_複数回呼び出した場合_累計統計と最終再生日時が加算更新されること()
    {
        // Arrange
        var track = new Track
        {
            FilePath = @"C:\Music\ArtistA\Song1.flac",
            Title = "Song 1",
            Artist = "Artist A",
            Album = "Album A",
            Duration = TimeSpan.FromSeconds(180),
        };
        var sut = TrackListeningStat.FromTrack(track);
        var firstPlayedAt = new DateTime(2026, 11, 29, 10, 0, 0);
        var secondPlayedAt = new DateTime(2026, 11, 29, 11, 30, 0);

        // Act
        sut.RecordPlaybackCompleted(firstPlayedAt, TimeSpan.FromSeconds(180));
        sut.RecordPlaybackCompleted(secondPlayedAt, TimeSpan.FromSeconds(180));

        // Assert
        Assert.Equal(2, sut.PlayCount);
        Assert.Equal(TimeSpan.FromSeconds(360), sut.TotalListeningDuration);
        Assert.Equal(secondPlayedAt, sut.LastPlayedAt);
        Assert.Equal(secondPlayedAt, sut.RecentPlayedAt);
    }

    /// <summary>
    /// 最近再生日時のみを記録した場合、累計再生回数や累計再生時間に影響を与えずに RecentPlayedAt だけ更新されることを検証します。
    /// </summary>
    [Fact]
    public void RecordRecentPlayed_呼び出した場合_累計統計を変更せずRecentPlayedAtのみ更新されること()
    {
        // Arrange
        var track = new Track
        {
            FilePath = @"C:\Music\ArtistA\Song2.flac",
            Title = "Song 2",
            Artist = "Artist A",
            Album = "Album A",
            Duration = TimeSpan.FromSeconds(210),
        };
        var sut = TrackListeningStat.FromTrack(track);
        var playedAt = new DateTime(2026, 11, 29, 12, 0, 0);

        // Act
        sut.RecordRecentPlayed(playedAt);

        // Assert
        Assert.Equal(0, sut.PlayCount);
        Assert.Equal(TimeSpan.Zero, sut.TotalListeningDuration);
        Assert.Equal(DateTime.MinValue, sut.LastPlayedAt);
        Assert.Equal(playedAt, sut.RecentPlayedAt);
        RecentTrackEntry? recentEntry = sut.ToRecentTrackEntry();
        Assert.NotNull(recentEntry);
        Assert.Equal(track.Id, recentEntry!.TrackId);
        Assert.Equal(playedAt, recentEntry.PlayedAt);
    }

    /// <summary>
    /// TrackPlayRecord が値等価性と不正入力ガード（空GUID拒否・負の再生時間クランプ）を満たすことを検証します。
    /// </summary>
    [Fact]
    public void TrackPlayRecord_FromTrackおよび値等価性_正常生成と負の再生時間クランプと空GUID拒否が行われること()
    {
        // Arrange
        var track = new Track
        {
            FilePath = @"C:\Music\CaseTest.flac",
            Title = "CaseTest",
            Artist = "Artist",
            Album = "Album",
            Duration = TimeSpan.FromSeconds(200),
        };
        var playedAt = new DateTime(2026, 11, 29, 13, 0, 0);

        // Act
        var record1 = TrackPlayRecord.FromTrack(track, playedAt);
        var record2 = new TrackPlayRecord(playedAt, track.Id, TimeSpan.FromSeconds(200));
        var clamped = new TrackPlayRecord(playedAt, track.Id, TimeSpan.FromSeconds(-10));

        // Assert
        Assert.Equal(record1, record2);
        Assert.Equal(track.Id, record1.TrackId);
        Assert.Equal(TimeSpan.FromSeconds(200), record1.PlayedDuration);
        Assert.Equal(TimeSpan.Zero, clamped.PlayedDuration);
        Assert.Throws<ArgumentException>(() => new TrackPlayRecord(playedAt, default, TimeSpan.FromSeconds(60)));
    }

    /// <summary>
    /// ClearRecentPlayed を呼び出した場合、累計統計は保持したまま RecentPlayedAt のみが null になることを検証します。
    /// </summary>
    [Fact]
    public void ClearRecentPlayed_呼び出した場合_累計統計を保持したままRecentPlayedAtのみクリアされること()
    {
        // Arrange
        var trackId = AudioEffector.Domain.ValueObjects.TrackId.New();
        var playedAt = new DateTime(2026, 11, 29, 14, 0, 0);
        var sut = new TrackListeningStat(trackId);
        sut.RecordPlaybackCompleted(playedAt, TimeSpan.FromMinutes(3));

        // Act
        sut.ClearRecentPlayed();

        // Assert
        Assert.Equal(1, sut.PlayCount);
        Assert.Equal(TimeSpan.FromMinutes(3), sut.TotalListeningDuration);
        Assert.Equal(playedAt, sut.LastPlayedAt);
        Assert.Null(sut.RecentPlayedAt);
        Assert.Null(sut.ToRecentTrackEntry());
    }

    /// <summary>
    /// ListeningStatsSnapshot が読み取り専用の不変コレクションを公開し、Empty が空スナップショットを返すことを検証します。
    /// </summary>
    [Fact]
    public void ListeningStatsSnapshot_生成およびEmpty_公開コレクションが読み取り専用であること()
    {
        // Arrange
        var track1 = AudioEffector.Domain.ValueObjects.TrackId.New();
        var t1 = new DateTime(2026, 11, 29, 10, 0, 0);
        var stat = new TrackListeningStat(track1, playCount: 1, totalListeningDuration: TimeSpan.FromSeconds(180), lastPlayedAt: t1, recentPlayedAt: t1);
        var record = new TrackPlayRecord(t1, track1, TimeSpan.FromSeconds(180));

        // Act
        var sut = new ListeningStatsSnapshot([stat], [record]);

        // Assert
        Assert.Single(sut.TrackStats);
        Assert.Single(sut.PlayRecords);
        Assert.Equal(track1, sut.TrackStats[0].TrackId);
        Assert.Equal(record, sut.PlayRecords[0]);
        Assert.Empty(ListeningStatsSnapshot.Empty.TrackStats);
        Assert.Empty(ListeningStatsSnapshot.Empty.PlayRecords);
        Assert.Throws<NotSupportedException>(() => ((System.Collections.Generic.ICollection<TrackListeningStat>)sut.TrackStats).Clear());
        Assert.Throws<NotSupportedException>(() => ((System.Collections.Generic.ICollection<TrackPlayRecord>)sut.PlayRecords).Clear());
    }

    /// <summary>
    /// TrackListeningStat が Entity&lt;TrackId&gt; ベースの同一性判定・ハッシュコード一致を満たすことを検証します。
    /// </summary>
    [Fact]
    public void EqualsおよびGetHashCode_同一TrackIdの別インスタンス_等価かつ同一ハッシュとなること()
    {
        // Arrange
        var sharedId = AudioEffector.Domain.ValueObjects.TrackId.New();
        var original = new TrackListeningStat(sharedId, playCount: 3, totalListeningDuration: TimeSpan.FromMinutes(9));
        var sameIdSameState = new TrackListeningStat(sharedId, playCount: 3, totalListeningDuration: TimeSpan.FromMinutes(9));
        var differentCountSameId = new TrackListeningStat(sharedId, playCount: 10);
        var otherId = new TrackListeningStat(AudioEffector.Domain.ValueObjects.TrackId.New(), playCount: 3);

        // Act
        var set = new System.Collections.Generic.HashSet<TrackListeningStat> { original, sameIdSameState, differentCountSameId, otherId };

        // Assert
        Assert.Equal(sharedId, original.Id);
        Assert.Equal(sharedId, original.TrackId);
        Assert.True(original.Equals(sameIdSameState));
        Assert.True(original.Equals((object)sameIdSameState));
        Assert.True(original == sameIdSameState);
        Assert.False(original != sameIdSameState);
        Assert.Equal(original.GetHashCode(), sameIdSameState.GetHashCode());
        Assert.True(original.Equals(differentCountSameId));
        Assert.Equal(original.GetHashCode(), differentCountSameId.GetHashCode());
        Assert.False(original.Equals(otherId));
        Assert.False(original == otherId);
        Assert.True(original != otherId);
        Assert.Equal(2, set.Count);
    }
}
