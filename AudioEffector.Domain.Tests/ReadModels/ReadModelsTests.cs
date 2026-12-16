using System;
using System.Collections.Generic;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.ReadModels;

/// <summary>
/// <see cref="AudioEffector.Domain.ReadModels"/> 配下の集計読み取りモデルの不変性・値オブジェクト保持・値等価性を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class ReadModelsTests
{
    /// <summary>
    /// RankedTrackStat が AudioPath 値オブジェクトを保持し、境界値正規化と値等価性を満たすことを検証します。
    /// </summary>
    [Fact]
    public void RankedTrackStat_AudioPath保持と値等価性および境界値正規化が正しく機能すること()
    {
        // Arrange
        var trackId = TrackId.New();
        var playedAt = new DateTime(2026, 12, 6, 14, 0, 0);

        // Act
        var stat1 = new RankedTrackStat(0, trackId, AudioPath.Create(@"C:\Music\Song.flac"), "Song", "Artist", "Album", -5, TimeSpan.FromSeconds(-1), playedAt);
        var stat2 = new RankedTrackStat(1, trackId, AudioPath.Create(@"C:\Music\Song.flac"), "Song", "Artist", "Album", 0, TimeSpan.Zero, playedAt);

        // Assert
        Assert.Equal(1, stat1.Rank);
        Assert.Equal(AudioPath.Create(@"C:\Music\Song.flac"), stat1.FilePath);
        Assert.Equal(0, stat1.PlayCount);
        Assert.Equal(TimeSpan.Zero, stat1.TotalListeningDuration);
        Assert.Equal(stat1, stat2);
        Assert.Equal(stat1.GetHashCode(), stat2.GetHashCode());
    }

    /// <summary>
    /// LibraryStatsSnapshot と ListeningHabitDistribution の公開コレクションが外部から変更不可であることを検証します。
    /// </summary>
    [Fact]
    public void LibraryStatsSnapshotおよびListeningHabitDistribution_公開コレクションが読み取り専用であること()
    {
        // Arrange
        var habits = new ListeningHabitDistribution(
            [new ListeningHabitBucket(21, 5, TimeSpan.FromMinutes(15), true)],
            [new ListeningHabitBucket(0, 5, TimeSpan.FromMinutes(15), true)],
            peakHour: 21,
            peakHourPlayCount: 5,
            peakDayOfWeek: DayOfWeek.Monday,
            peakDayOfWeekPlayCount: 5);

        var snapshot = new LibraryStatsSnapshot(
            StatsDateRange.AllTime,
            LibraryStatsSummary.Empty,
            Array.Empty<RankedTrackStat>(),
            Array.Empty<RankedArtistStat>(),
            Array.Empty<RankedAlbumStat>(),
            Array.Empty<ListeningTrendPoint>(),
            Array.Empty<ListeningTrendPoint>(),
            habits);

        // Assert
        Assert.Throws<NotSupportedException>(() => ((ICollection<ListeningHabitBucket>)habits.HourlyBuckets).Clear());
        Assert.Throws<NotSupportedException>(() => ((ICollection<ListeningHabitBucket>)habits.DayOfWeekBuckets).Clear());
        Assert.Throws<NotSupportedException>(() => ((ICollection<RankedTrackStat>)snapshot.TopTracks).Clear());
        Assert.Throws<NotSupportedException>(() => ((ICollection<RankedArtistStat>)snapshot.TopArtists).Clear());
        Assert.Throws<NotSupportedException>(() => ((ICollection<RankedAlbumStat>)snapshot.TopAlbums).Clear());
        Assert.Throws<NotSupportedException>(() => ((ICollection<ListeningTrendPoint>)snapshot.DailyTrends).Clear());
        Assert.Throws<NotSupportedException>(() => ((ICollection<ListeningTrendPoint>)snapshot.MonthlyTrends).Clear());
    }

    /// <summary>
    /// TagSummary が ReadModels 名前空間で値等価性を満たすことを検証します。
    /// </summary>
    [Fact]
    public void TagSummary_同一タグ名と件数で値等価となること()
    {
        // Arrange & Act
        var t1 = new TagSummary("jazz", 12);
        var t2 = new TagSummary("jazz", 12);

        // Assert
        Assert.Equal(t1, t2);
        Assert.Equal(t1.GetHashCode(), t2.GetHashCode());
    }
}
