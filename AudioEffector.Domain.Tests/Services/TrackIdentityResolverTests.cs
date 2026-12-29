using System;
using System.Collections.Generic;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Services;

[Trait("Category", "Unit")]
public class TrackIdentityResolverTests
{
    private static readonly AudioContentHash HASH_A = AudioContentHash.From(new string('a', 64));
    private static readonly AudioContentHash HASH_B = AudioContentHash.From(new string('b', 64));

    /// <summary>
    /// Stage 1: FilePathが完全一致する場合、既存TrackIdが最優先で引き継がれることを検証します。
    /// </summary>
    [Fact]
    public void Resolve_Stage1_FilePath完全一致_既存TrackIdとAlbumIdを引き継ぐこと()
    {
        // Arrange
        var existingId = TrackId.New();
        var existingAlbumId = AlbumId.New();
        var existing = new Track(
            existingId,
            AudioPath.Create(@"C:\Music\song.mp3"),
            "Song",
            "Artist",
            "Album",
            TimeSpan.FromSeconds(180),
            albumId: existingAlbumId,
            contentHash: HASH_A);
        var candidate = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\song.mp3"),
            "Song (Retagged)",
            "Artist",
            "Album",
            TimeSpan.FromSeconds(180),
            contentHash: HASH_B);

        // Act
        var sut = TrackIdentityResolver.Resolve([existing], [candidate]);

        // Assert
        Assert.Single(sut);
        Assert.Equal(existingId, sut[0].ResolvedTrackId);
        Assert.Equal(existingAlbumId, sut[0].MatchedAlbumId);
        Assert.Equal(TrackIdentityMatchStage.FilePath, sut[0].MatchStage);
    }

    /// <summary>
    /// Stage 2: ファイル移動・リネーム後にAudioContentHashが一致する場合、既存TrackIdが維持されることを検証します。
    /// </summary>
    [Fact]
    public void Resolve_Stage2_ファイル移動後にAudioContentHash一致_既存TrackIdを維持すること()
    {
        // Arrange
        var existingId = TrackId.New();
        var existing = new Track(
            existingId,
            AudioPath.Create(@"C:\Music\old\track01.flac"),
            "Old Title",
            "Artist",
            "Album",
            TimeSpan.FromSeconds(240),
            contentHash: HASH_A,
            isAvailable: false);
        var movedCandidate = new Track(
            TrackId.New(),
            AudioPath.Create(@"D:\Archive\renamed.flac"),
            "New Title",
            "Artist",
            "Album",
            TimeSpan.FromSeconds(240),
            contentHash: HASH_A);

        // Act
        var sut = TrackIdentityResolver.Resolve([existing], [movedCandidate], _ => false);

        // Assert
        Assert.Single(sut);
        Assert.Equal(existingId, sut[0].ResolvedTrackId);
        Assert.Equal(TrackIdentityMatchStage.ContentHash, sut[0].MatchStage);
    }

    /// <summary>
    /// Stage 3: MP3からFLACへのフォーマット差し替え（ハッシュ不一致）でも有効メタデータと再生時間±5秒一致でTrackIdが引き継がれることを検証します。
    /// </summary>
    [Fact]
    public void Resolve_Stage3_MP3からFLAC差し替えでハッシュ変化_有効メタデータ一致で既存TrackIdを引き継ぐこと()
    {
        // Arrange
        var existingId = TrackId.New();
        var existing = new Track(
            existingId,
            AudioPath.Create(@"C:\Music\song.mp3"),
            "One More Time",
            "Daft Punk",
            "Discovery",
            TimeSpan.FromSeconds(320),
            trackNumber: 1,
            contentHash: HASH_A,
            isAvailable: false);
        var flacCandidate = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\HiRes\song.flac"),
            "One More Time",
            "Daft Punk",
            "Discovery",
            TimeSpan.FromSeconds(323), // +3秒（±5秒以内）
            trackNumber: 1,
            contentHash: HASH_B);

        // Act
        var sut = TrackIdentityResolver.Resolve([existing], [flacCandidate], _ => false);

        // Assert
        Assert.Single(sut);
        Assert.Equal(existingId, sut[0].ResolvedTrackId);
        Assert.Equal(TrackIdentityMatchStage.Metadata, sut[0].MatchStage);
    }

    /// <summary>
    /// Stage 4: タグ未設定曲の移動時、旧パスに別ファイルが現存しない場合はTitleとDuration±5秒一致でフォールバック引き継ぎされ、現存する場合は誤マッチ防止のため除外されることを検証します。
    /// </summary>
    [Fact]
    public void Resolve_Stage4_タグ未設定曲フォールバック_旧パス非現存時は引き継ぎ現存時は新規採番すること()
    {
        // Arrange
        var existingId = TrackId.New();
        var existing = new Track(
            existingId,
            AudioPath.Create(@"C:\Music\raw_demo.wav"),
            "raw_demo",
            "Unknown Artist",
            "Unknown Album",
            TimeSpan.FromSeconds(150),
            isAvailable: false);
        var movedCandidate = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\sub\raw_demo.wav"),
            "raw_demo",
            "Unknown Artist",
            "Unknown Album",
            TimeSpan.FromSeconds(152));

        // Act
        var whenOldMissing = TrackIdentityResolver.Resolve([existing], [movedCandidate], _ => false);
        var whenOldStillExists = TrackIdentityResolver.Resolve([existing], [movedCandidate], path => path == existing.FilePath);

        // Assert
        Assert.Equal(existingId, whenOldMissing[0].ResolvedTrackId);
        Assert.Equal(TrackIdentityMatchStage.UntaggedFallback, whenOldMissing[0].MatchStage);

        Assert.NotEqual(existingId, whenOldStillExists[0].ResolvedTrackId);
        Assert.Equal(TrackIdentityMatchStage.NewlyAssigned, whenOldStillExists[0].MatchStage);
    }

    /// <summary>
    /// 同一ファイルのコピーが複数存在する場合、排他割当により異なるTrackIdが付与され衝突しないことを検証します。
    /// </summary>
    [Fact]
    public void Resolve_同一ファイルのコピーが複数存在する場合_排他割当で異なるTrackIdが付与されること()
    {
        // Arrange
        var existingId = TrackId.New();
        var existing = new Track(
            existingId,
            AudioPath.Create(@"C:\Music\original.flac"),
            "Song",
            "Artist",
            "Album",
            TimeSpan.FromSeconds(200),
            contentHash: HASH_A);
        var candidateOriginal = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\original.flac"),
            "Song",
            "Artist",
            "Album",
            TimeSpan.FromSeconds(200),
            contentHash: HASH_A);
        var candidateCopy = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\copy\original_copy.flac"),
            "Song",
            "Artist",
            "Album",
            TimeSpan.FromSeconds(200),
            contentHash: HASH_A);

        // Act
        var sut = TrackIdentityResolver.Resolve([existing], [candidateOriginal, candidateCopy]);

        // Assert
        Assert.Equal(2, sut.Count);
        Assert.Equal(existingId, sut[0].ResolvedTrackId);
        Assert.Equal(TrackIdentityMatchStage.FilePath, sut[0].MatchStage);
        Assert.NotEqual(existingId, sut[1].ResolvedTrackId);
        Assert.Equal(TrackIdentityMatchStage.NewlyAssigned, sut[1].MatchStage);
    }

    /// <summary>
    /// 差分スキャンで既存トラックIDがpreClaimedIdsとして渡された場合、コピー追加曲が既存IDを横取りしないことを検証します。
    /// </summary>
    [Fact]
    public void Resolve_preClaimedIdsに既存IDが含まれる場合_コピー追加曲へ新規TrackIdを採番すること()
    {
        // Arrange
        var existingId = TrackId.New();
        var existing = new Track(
            existingId,
            AudioPath.Create(@"C:\Music\original.flac"),
            "Song",
            "Artist",
            "Album",
            TimeSpan.FromSeconds(200),
            contentHash: HASH_A);
        var candidateCopy = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\original_copy.flac"),
            "Song",
            "Artist",
            "Album",
            TimeSpan.FromSeconds(200),
            contentHash: HASH_A);
        var preClaimed = new HashSet<TrackId> { existingId };

        // Act
        var sut = TrackIdentityResolver.Resolve([existing], [candidateCopy], preClaimedIds: preClaimed);

        // Assert
        Assert.Single(sut);
        Assert.NotEqual(existingId, sut[0].ResolvedTrackId);
        Assert.Equal(TrackIdentityMatchStage.NewlyAssigned, sut[0].MatchStage);
    }
}
