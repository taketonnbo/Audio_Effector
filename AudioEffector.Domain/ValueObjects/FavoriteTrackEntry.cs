using System;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Domain.ValueObjects;

/// <summary>
/// お気に入り楽曲の永続化エントリを表す不変の値オブジェクト（<see cref="TrackId"/> による一意識別）
/// </summary>
public sealed record FavoriteTrackEntry
{
    /// <summary>
    /// 対象楽曲の一意ID
    /// </summary>
    public TrackId TrackId { get; }

    /// <summary>
    /// お気に入り登録日時
    /// </summary>
    public DateTime AddedAt { get; }

    /// <summary>
    /// <see cref="FavoriteTrackEntry"/> を初期化します
    /// </summary>
    /// <param name="trackId">対象楽曲のトラックID</param>
    /// <param name="addedAt">お気に入り登録日時（未指定時は現在時刻）</param>
    public FavoriteTrackEntry(TrackId trackId, DateTime addedAt = default)
    {
        if (trackId.Value == Guid.Empty)
        {
            throw new ArgumentException("TrackIdに空のGUIDを指定することはできません。", nameof(trackId));
        }

        TrackId = trackId;
        AddedAt = addedAt == default ? DateTime.Now : addedAt;
    }

    /// <summary>
    /// <see cref="Track"/> エンティティからお気に入りエントリを生成します
    /// </summary>
    /// <param name="track">変換元のトラック</param>
    /// <param name="addedAt">お気に入り登録日時（省略時は現在時刻）</param>
    /// <returns>生成されたお気に入りエントリ</returns>
    public static FavoriteTrackEntry FromTrack(Track track, DateTime? addedAt = null)
    {
        ArgumentNullException.ThrowIfNull(track);
        return new FavoriteTrackEntry(track.Id, addedAt ?? DateTime.Now);
    }
}
