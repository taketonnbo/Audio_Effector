using System;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// 楽曲単位の累計リスニング統計および「最近再生した曲」表示用の再生日時を表すエンティティ
/// </summary>
public sealed class TrackListeningStat : Entity<TrackId>
{
    /// <summary>
    /// 楽曲の一意識別ID（<see cref="Entity{TId}.Id"/> への委譲プロパティ）
    /// </summary>
    public TrackId TrackId => Id;

    /// <summary>
    /// 累計再生回数（再生完了判定ベース）
    /// </summary>
    public int PlayCount { get; private set; }

    /// <summary>
    /// 累計再生時間（再生完了判定ベース）
    /// </summary>
    public TimeSpan TotalListeningDuration { get; private set; }

    /// <summary>
    /// 最終再生完了日時（未完了のみの場合は <see cref="DateTime.MinValue"/>）
    /// </summary>
    public DateTime LastPlayedAt { get; private set; }

    /// <summary>
    /// 「最近再生した曲」一覧に表示するための最新再生日時（一覧から除外・クリアされた場合は null）
    /// </summary>
    public DateTime? RecentPlayedAt { get; private set; }

    /// <summary>
    /// <see cref="TrackListeningStat"/> を初期化します
    /// </summary>
    /// <param name="trackId">楽曲ID</param>
    /// <param name="playCount">累計再生回数</param>
    /// <param name="totalListeningDuration">累計再生時間</param>
    /// <param name="lastPlayedAt">最終再生完了日時</param>
    /// <param name="recentPlayedAt">最近再生した曲一覧用の再生日時</param>
    public TrackListeningStat(
        TrackId trackId,
        int playCount = 0,
        TimeSpan totalListeningDuration = default,
        DateTime lastPlayedAt = default,
        DateTime? recentPlayedAt = null)
        : base(ValidateTrackId(trackId))
    {
        PlayCount = Math.Max(0, playCount);
        TotalListeningDuration = totalListeningDuration < TimeSpan.Zero ? TimeSpan.Zero : totalListeningDuration;
        LastPlayedAt = lastPlayedAt;
        RecentPlayedAt = recentPlayedAt;
    }

    private static TrackId ValidateTrackId(TrackId trackId)
    {
        if (trackId.Value == Guid.Empty)
        {
            throw new ArgumentException("TrackIdに空のGUIDを指定することはできません。", nameof(trackId));
        }

        return trackId;
    }

    /// <summary>
    /// <see cref="Track"/> エンティティから初期状態の統計エントリを生成します
    /// </summary>
    /// <param name="track">対象楽曲</param>
    /// <returns>生成された <see cref="TrackListeningStat"/></returns>
    public static TrackListeningStat FromTrack(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        return new TrackListeningStat(track.Id);
    }

    /// <summary>
    /// 再生完了イベントに基づき累計再生回数・累計再生時間・最終再生日時を更新します
    /// </summary>
    /// <param name="playedAt">再生完了日時</param>
    /// <param name="playedDuration">今回の再生時間</param>
    public void RecordPlaybackCompleted(DateTime playedAt, TimeSpan playedDuration)
    {
        PlayCount++;

        TimeSpan effectiveDuration = playedDuration > TimeSpan.Zero ? playedDuration : TimeSpan.Zero;
        TotalListeningDuration += effectiveDuration;

        if (playedAt > LastPlayedAt)
        {
            LastPlayedAt = playedAt;
        }

        if (!RecentPlayedAt.HasValue || playedAt > RecentPlayedAt.Value)
        {
            RecentPlayedAt = playedAt;
        }
    }

    /// <summary>
    /// 「最近再生した曲」一覧用の再生日時のみを更新します（累計統計は変更しません）
    /// </summary>
    /// <param name="playedAt">再生日時</param>
    public void RecordRecentPlayed(DateTime playedAt)
    {
        RecentPlayedAt = playedAt;
    }

    /// <summary>
    /// 「最近再生した曲」一覧用の再生日時をクリアします（累計統計は変更しません）
    /// </summary>
    public void ClearRecentPlayed()
    {
        RecentPlayedAt = null;
    }

    /// <summary>
    /// 最近再生履歴表示用の <see cref="RecentTrackEntry"/> へ変換します
    /// </summary>
    /// <returns>変換された <see cref="RecentTrackEntry"/>（<see cref="RecentPlayedAt"/> が未設定の場合は null）</returns>
    public RecentTrackEntry? ToRecentTrackEntry()
    {
        if (!RecentPlayedAt.HasValue)
        {
            return null;
        }

        return new RecentTrackEntry(TrackId, RecentPlayedAt.Value);
    }

    /// <summary>
    /// 本インスタンスの独立した複製を生成します
    /// </summary>
    /// <returns>複製された <see cref="TrackListeningStat"/></returns>
    public TrackListeningStat Clone()
    {
        return new TrackListeningStat(
            TrackId,
            PlayCount,
            TotalListeningDuration,
            LastPlayedAt,
            RecentPlayedAt);
    }
}
