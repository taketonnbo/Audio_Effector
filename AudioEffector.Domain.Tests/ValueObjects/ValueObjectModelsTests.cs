using System;
using System.Collections.Generic;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.ValueObjects;

/// <summary>
/// <see cref="TrackPlayRecord"/>・<see cref="QuickAccessFolderEntry"/>・<see cref="RecentScannedFolderEntry"/>・
/// <see cref="FavoriteTrackEntry"/>・<see cref="RecentTrackEntry"/>・<see cref="LyricsDocument"/>・<see cref="ShuffleSettings"/> の
/// 値等価性・不変性・正規化・境界値を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
public sealed class ValueObjectModelsTests
{
    /// <summary>
    /// TrackPlayRecord が値等価性・負の再生時間クランプ・空 TrackId 拒否・FromTrack 生成を満たすことを検証します。
    /// </summary>
    [Fact]
    public void TrackPlayRecord_値等価性と正規化および空TrackId拒否が正しく機能すること()
    {
        // Arrange
        var track = new Track
        {
            FilePath = @"C:\Music\Song.flac",
            Title = "Song",
            Duration = TimeSpan.FromSeconds(240),
        };
        var playedAt = new DateTime(2026, 12, 6, 10, 0, 0);

        // Act
        TrackPlayRecord r1 = TrackPlayRecord.FromTrack(track, playedAt);
        var r2 = new TrackPlayRecord(playedAt, track.Id, TimeSpan.FromSeconds(240));
        var negativeDuration = new TrackPlayRecord(playedAt, track.Id, TimeSpan.FromSeconds(-10));

        // Assert
        Assert.Equal(r1, r2);
        Assert.Equal(r1.GetHashCode(), r2.GetHashCode());
        Assert.Equal(TimeSpan.Zero, negativeDuration.PlayedDuration);
        Assert.Null(typeof(TrackPlayRecord).GetMethod("Clone"));
        Assert.Throws<ArgumentException>(() => new TrackPlayRecord(playedAt, TrackId.From(Guid.Empty), TimeSpan.FromSeconds(10)));
    }

    /// <summary>
    /// QuickAccessFolderEntry と RecentScannedFolderEntry が FolderPath 値オブジェクトを保持し値等価性・トリミング正規化を満たすことを検証します。
    /// </summary>
    [Fact]
    public void FolderEntries_FolderPath採用と値等価性および正規化が正しく機能すること()
    {
        // Arrange
        var scannedAt = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);

        // Act
        var q1 = new QuickAccessFolderEntry("  ハイレゾ  ", FolderPath.Create(@"D:\Audio\HiRes\"));
        var q2 = new QuickAccessFolderEntry("ハイレゾ", FolderPath.Create(@"D:\Audio\HiRes"));
        var r1 = new RecentScannedFolderEntry(FolderPath.Create(@"D:\Audio\HiRes\"), scannedAt);
        var r2 = new RecentScannedFolderEntry(FolderPath.Create(@"D:\Audio\HiRes"), scannedAt);

        // Assert
        Assert.Equal("ハイレゾ", q1.Name);
        Assert.Equal(FolderPath.Create(@"D:\Audio\HiRes"), q1.Path);
        Assert.Equal(q1, q2);
        Assert.Equal(q1.GetHashCode(), q2.GetHashCode());
        Assert.Null(typeof(QuickAccessFolderEntry).GetMethod("Clone"));

        Assert.Equal(r1, r2);
        Assert.Equal(r1.GetHashCode(), r2.GetHashCode());
        Assert.Null(typeof(RecentScannedFolderEntry).GetMethod("Clone"));
    }

    /// <summary>
    /// FavoriteTrackEntry と RecentTrackEntry が不変レコードとして値等価性および空 TrackId 拒否を満たすことを検証します。
    /// </summary>
    [Fact]
    public void FavoriteおよびRecentTrackEntry_値等価性と空TrackId拒否が正しく機能すること()
    {
        // Arrange
        var id = TrackId.New();
        var timestamp = new DateTime(2026, 12, 6, 15, 30, 0);

        // Act
        var fav1 = new FavoriteTrackEntry(id, timestamp);
        var fav2 = new FavoriteTrackEntry(id, timestamp);
        var rec1 = new RecentTrackEntry(id, timestamp);
        var rec2 = new RecentTrackEntry(id, timestamp);

        // Assert
        Assert.Equal(fav1, fav2);
        Assert.Equal(fav1.GetHashCode(), fav2.GetHashCode());
        Assert.Equal(rec1, rec2);
        Assert.Equal(rec1.GetHashCode(), rec2.GetHashCode());
        Assert.Throws<ArgumentException>(() => new FavoriteTrackEntry(TrackId.From(Guid.Empty), timestamp));
        Assert.Throws<ArgumentException>(() => new RecentTrackEntry(TrackId.From(Guid.Empty), timestamp));
    }

    /// <summary>
    /// LyricsDocument が歌詞行コレクションの内容を含む値等価性とハッシュコード一致を満たすことを検証します。
    /// </summary>
    [Fact]
    public void LyricsDocument_同一内容の別インスタンス生成時_値等価かつハッシュコードが一致すること()
    {
        // Arrange
        LyricLine[] lines1 = [new LyricLine(0, TimeSpan.FromSeconds(5), "Line 1"), new LyricLine(1, TimeSpan.FromSeconds(10), "Line 2")];
        LyricLine[] lines2 = [new LyricLine(0, TimeSpan.FromSeconds(5), "Line 1"), new LyricLine(1, TimeSpan.FromSeconds(10), "Line 2")];
        LyricLine[] linesDiff = [new LyricLine(0, TimeSpan.FromSeconds(5), "Line 1"), new LyricLine(1, TimeSpan.FromSeconds(10), "Different")];

        // Act
        var doc1 = new LyricsDocument(lines1, isSynced: true, title: " Title ", sourceType: LyricsSourceType.LrcFile, sourcePath: @" C:\a.lrc ");
        var doc2 = new LyricsDocument(lines2, isSynced: true, title: "Title", sourceType: LyricsSourceType.LrcFile, sourcePath: @"C:\a.lrc");
        var docDiff = new LyricsDocument(linesDiff, isSynced: true, title: "Title", sourceType: LyricsSourceType.LrcFile, sourcePath: @"C:\a.lrc");

        // Assert
        Assert.Equal(doc1, doc2);
        Assert.Equal(doc1.GetHashCode(), doc2.GetHashCode());
        Assert.NotEqual(doc1, docDiff);
        Assert.Equal(@"C:\a.lrc", doc1.SourcePath);
    }

    /// <summary>
    /// ShuffleSettings の全 With 系メソッドが不変に正規化済みインスタンスを返し、Clone / ResetToDefaults が廃止されていることを検証します。
    /// </summary>
    [Fact]
    public void ShuffleSettings_With系メソッドで不変更新および範囲正規化が行われること()
    {
        // Act
        ShuffleSettings updated = ShuffleSettings.Default
            .WithMode(ShuffleMode.Probabilistic)
            .WithArtistAffinity(2.5)
            .WithAlbumAffinity(-2.5)
            .WithYearAffinity(0.3)
            .WithPlayCountBalance(double.NaN);

        // Assert
        Assert.True(ShuffleSettings.Default.IsDefault);
        Assert.Equal(ShuffleMode.Probabilistic, updated.Mode);
        Assert.Equal(1.0, updated.ArtistAffinity);
        Assert.Equal(-1.0, updated.AlbumAffinity);
        Assert.Equal(0.3, updated.YearAffinity);
        Assert.Equal(0.0, updated.PlayCountBalance);
        Assert.Null(typeof(ShuffleSettings).GetMethod("Clone"));
        Assert.Null(typeof(ShuffleSettings).GetMethod("ResetToDefaults"));
    }
}
