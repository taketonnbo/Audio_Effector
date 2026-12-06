using System;

namespace AudioEffector.Domain.ReadModels;

/// <summary>
/// 日別・月別再生推移の 1 データ点を表す集計読み取りモデル
/// </summary>
public sealed record ListeningTrendPoint
{
    /// <summary>バケット開始日時</summary>
    public DateTime BucketStart { get; }

    /// <summary>再生回数</summary>
    public int PlayCount { get; }

    /// <summary>累計再生時間</summary>
    public TimeSpan TotalListeningDuration { get; }

    /// <summary>
    /// <see cref="ListeningTrendPoint"/> を初期化します
    /// </summary>
    /// <param name="bucketStart">バケット開始日時</param>
    /// <param name="playCount">再生回数</param>
    /// <param name="totalListeningDuration">累計再生時間</param>
    public ListeningTrendPoint(
        DateTime bucketStart,
        int playCount,
        TimeSpan totalListeningDuration)
    {
        BucketStart = bucketStart;
        PlayCount = Math.Max(0, playCount);
        TotalListeningDuration = totalListeningDuration < TimeSpan.Zero ? TimeSpan.Zero : totalListeningDuration;
    }
}
