using System;
using System.Globalization;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// 「最近再生した曲」の1件分の再生履歴エントリを表す軽量なドメインモデル（<see cref="TrackId"/> と再生日時のみを保持）
/// </summary>
public sealed class RecentTrackEntry
{
    /// <summary>
    /// 再生された楽曲の一意ID
    /// </summary>
    public TrackId TrackId { get; }

    /// <summary>
    /// 再生日時（ローカル時刻）
    /// </summary>
    public DateTime PlayedAt { get; }

    /// <summary>
    /// 事前整形済みの再生日時表示文字列（yyyy/MM/dd HH:mm）
    /// </summary>
    public string PlayedAtDisplay { get; }

    /// <summary>
    /// <see cref="RecentTrackEntry"/> を初期化します
    /// </summary>
    /// <param name="trackId">再生されたトラックID</param>
    /// <param name="playedAt">再生日時</param>
    public RecentTrackEntry(TrackId trackId, DateTime playedAt)
    {
        if (trackId.Value == Guid.Empty)
        {
            throw new ArgumentException("TrackIdに空のGUIDを指定することはできません。", nameof(trackId));
        }

        TrackId = trackId;
        PlayedAt = playedAt;
        PlayedAtDisplay = playedAt.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);
    }
}
