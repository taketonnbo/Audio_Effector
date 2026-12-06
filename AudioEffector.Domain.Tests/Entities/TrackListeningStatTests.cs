using System;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Entities;

/// <summary>
/// <see cref="TrackListeningStat"/>・<see cref="TrackPlayRecord"/>・<see cref="ListeningStatsData"/> のドメイン振る舞いを検証するテストクラス
/// </summary>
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
    /// ListeningStatsData の FindTrackStat が大文字小文字を区別せず一致し、Clone が独立コピーを生成することを検証します。
    /// </summary>
    [Fact]
    public void ListeningStatsData_FindTrackStatおよびClone_大文字小文字非区別検索と独立複製が行われること()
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
        var stat = TrackListeningStat.FromTrack(track);
        var playedAt = new DateTime(2026, 11, 29, 13, 0, 0);
        stat.RecordPlaybackCompleted(playedAt, track.Duration);
        var playEvent = TrackPlayRecord.FromTrack(track, playedAt);
        var sut = new ListeningStatsData([stat], [playEvent]);

        // Act
        TrackListeningStat? found = sut.FindTrackStat(track.Id);
        ListeningStatsData cloned = sut.Clone();
        cloned.RecordPlayback(track.Id, playedAt.AddMinutes(5), TimeSpan.FromSeconds(180));

        // Assert
        Assert.NotNull(found);
        Assert.Equal(track.Id, found!.TrackId);
        Assert.Equal(1, found.PlayCount);
        Assert.Equal(1, sut.TrackStats[0].PlayCount);
        Assert.Equal(2, cloned.TrackStats[0].PlayCount);
        Assert.Equal(2, cloned.PlayEvents.Count);
        Assert.Single(sut.PlayEvents);
        Assert.Equal(playedAt, cloned.PlayEvents[0].PlayedAt);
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
    /// ListeningStatsData の集約メソッドで再生完了・最近再生・クリア・件数制限取得が一貫して機能することを検証します。
    /// </summary>
    [Fact]
    public void ListeningStatsData_集約メソッド経由操作_統計と履歴が一貫更新され公開コレクションは読み取り専用であること()
    {
        // Arrange
        var sut = new ListeningStatsData();
        var track1 = AudioEffector.Domain.ValueObjects.TrackId.New();
        var track2 = AudioEffector.Domain.ValueObjects.TrackId.New();
        var t1 = new DateTime(2026, 11, 29, 10, 0, 0);
        var t2 = new DateTime(2026, 11, 29, 11, 0, 0);

        // Act
        sut.RecordPlayback(track1, t1, TimeSpan.FromSeconds(180));
        sut.RecordRecentPlayed(track2, t2);
        var top1 = sut.GetRecentEntries(maxCount: 1);
        bool clearedTrack2 = sut.ClearRecentPlayed(track2);
        var afterClearTrack2 = sut.GetRecentEntries();
        sut.ClearAllRecentPlayed();

        // Assert
        Assert.Single(top1);
        Assert.Equal(track2, top1[0].TrackId);
        Assert.True(clearedTrack2);
        Assert.Single(afterClearTrack2);
        Assert.Equal(track1, afterClearTrack2[0].TrackId);
        Assert.Empty(sut.GetRecentEntries());
        Assert.Equal(1, sut.FindTrackStat(track1)!.PlayCount);
        Assert.Throws<NotSupportedException>(() => ((System.Collections.Generic.ICollection<TrackListeningStat>)sut.TrackStats).Clear());
        Assert.Throws<NotSupportedException>(() => ((System.Collections.Generic.ICollection<TrackPlayRecord>)sut.PlayEvents).Clear());
    }

    /// <summary>
    /// TrackListeningStat が Entity&lt;TrackId&gt; ベースの同一性判定・ハッシュコード一致（Clone 含む）を満たすことを検証します。
    /// </summary>
    [Fact]
    public void EqualsおよびGetHashCode_同一TrackIdの別インスタンスやClone後_等価かつ同一ハッシュとなること()
    {
        // Arrange
        var sharedId = AudioEffector.Domain.ValueObjects.TrackId.New();
        var original = new TrackListeningStat(sharedId, playCount: 3, totalListeningDuration: TimeSpan.FromMinutes(9));
        var cloned = original.Clone();
        var differentCountSameId = new TrackListeningStat(sharedId, playCount: 10);
        var otherId = new TrackListeningStat(AudioEffector.Domain.ValueObjects.TrackId.New(), playCount: 3);

        // Act
        var set = new System.Collections.Generic.HashSet<TrackListeningStat> { original, cloned, differentCountSameId, otherId };

        // Assert
        Assert.Equal(sharedId, original.Id);
        Assert.Equal(sharedId, original.TrackId);
        Assert.True(original.Equals(cloned));
        Assert.True(original.Equals((object)cloned));
        Assert.True(original == cloned);
        Assert.False(original != cloned);
        Assert.Equal(original.GetHashCode(), cloned.GetHashCode());
        Assert.True(original.Equals(differentCountSameId));
        Assert.Equal(original.GetHashCode(), differentCountSameId.GetHashCode());
        Assert.False(original.Equals(otherId));
        Assert.False(original == otherId);
        Assert.True(original != otherId);
        Assert.Equal(2, set.Count);
    }
}
