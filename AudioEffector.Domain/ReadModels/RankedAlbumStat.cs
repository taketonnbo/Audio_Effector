using System;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.ReadModels;

/// <summary>
/// よく聴くアルバムランキングの 1 項目を表す集計読み取りモデル
/// </summary>
public sealed record RankedAlbumStat
{
    /// <summary>順位（1 始まり）</summary>
    public int Rank { get; }

    /// <summary>アルバムタイトル</summary>
    public string AlbumTitle { get; }

    /// <summary>アーティスト名</summary>
    public string ArtistName { get; }

    /// <summary>再生回数</summary>
    public int PlayCount { get; }

    /// <summary>累計再生時間</summary>
    public TimeSpan TotalListeningDuration { get; }

    /// <summary>再生されたユニーク曲数</summary>
    public int UniqueTrackCount { get; }

    /// <summary>代表楽曲の一意識別ID</summary>
    public TrackId? RepresentativeTrackId { get; }

    /// <summary>
    /// <see cref="RankedAlbumStat"/> を初期化します
    /// </summary>
    /// <param name="rank">順位（1 始まり）</param>
    /// <param name="albumTitle">アルバムタイトル</param>
    /// <param name="artistName">アーティスト名</param>
    /// <param name="playCount">再生回数</param>
    /// <param name="totalListeningDuration">累計再生時間</param>
    /// <param name="uniqueTrackCount">ユニーク再生曲数</param>
    /// <param name="representativeTrackId">代表楽曲の一意識別ID</param>
    public RankedAlbumStat(
        int rank,
        string albumTitle,
        string artistName,
        int playCount,
        TimeSpan totalListeningDuration,
        int uniqueTrackCount,
        TrackId? representativeTrackId = null)
    {
        Rank = Math.Max(1, rank);
        AlbumTitle = albumTitle ?? string.Empty;
        ArtistName = artistName ?? string.Empty;
        PlayCount = Math.Max(0, playCount);
        TotalListeningDuration = totalListeningDuration < TimeSpan.Zero ? TimeSpan.Zero : totalListeningDuration;
        UniqueTrackCount = Math.Max(0, uniqueTrackCount);
        RepresentativeTrackId = representativeTrackId;
    }
}
