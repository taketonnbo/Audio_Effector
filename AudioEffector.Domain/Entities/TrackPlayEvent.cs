using System;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// 1回分の楽曲再生完了イベント（日時毎の再生履歴）を表すエンティティ。
/// 期間別集計・日別/月別推移・時間帯/曜日別傾向の分析基盤として利用されます。
/// </summary>
public sealed class TrackPlayEvent
{
    /// <summary>
    /// 再生日時（ローカル時刻）
    /// </summary>
    public DateTime PlayedAt { get; }

    /// <summary>
    /// 楽曲の一意識別ID
    /// </summary>
    public TrackId TrackId { get; }

    /// <summary>
    /// 再生された時間
    /// </summary>
    public TimeSpan PlayedDuration { get; }

    /// <summary>
    /// <see cref="TrackPlayEvent"/> を初期化します
    /// </summary>
    /// <param name="playedAt">再生日時</param>
    /// <param name="trackId">楽曲ID</param>
    /// <param name="playedDuration">再生された時間</param>
    public TrackPlayEvent(
        DateTime playedAt,
        TrackId trackId,
        TimeSpan playedDuration)
    {
        if (trackId.Value == Guid.Empty)
        {
            throw new ArgumentException("TrackIdに空のGUIDを指定することはできません。", nameof(trackId));
        }

        PlayedAt = playedAt;
        TrackId = trackId;
        PlayedDuration = playedDuration < TimeSpan.Zero ? TimeSpan.Zero : playedDuration;
    }

    /// <summary>
    /// <see cref="Track"/> エンティティから再生イベントを生成します
    /// </summary>
    /// <param name="track">再生された楽曲</param>
    /// <param name="playedAt">再生日時</param>
    /// <param name="playedDuration">再生時間（未指定時は <see cref="Track.Duration"/>）</param>
    /// <returns>生成された <see cref="TrackPlayEvent"/></returns>
    public static TrackPlayEvent FromTrack(Track track, DateTime playedAt, TimeSpan? playedDuration = null)
    {
        ArgumentNullException.ThrowIfNull(track);
        TimeSpan duration = playedDuration ?? track.Duration;
        return new TrackPlayEvent(playedAt, track.Id, duration);
    }

    /// <summary>
    /// 本インスタンスの独立した複製を生成します
    /// </summary>
    /// <returns>複製された <see cref="TrackPlayEvent"/></returns>
    public TrackPlayEvent Clone()
    {
        return new TrackPlayEvent(PlayedAt, TrackId, PlayedDuration);
    }
}
