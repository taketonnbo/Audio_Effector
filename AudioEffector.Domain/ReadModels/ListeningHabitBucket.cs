using System;

namespace AudioEffector.Domain.ReadModels;

/// <summary>
/// 時間帯別・曜日別のリスニング傾向の 1 バケットを表す集計読み取りモデル
/// </summary>
public sealed record ListeningHabitBucket
{
    /// <summary>バケットキー（時間帯は 0〜23、曜日は月曜=0〜日曜=6）</summary>
    public int Key { get; }

    /// <summary>再生回数</summary>
    public int PlayCount { get; }

    /// <summary>累計再生時間</summary>
    public TimeSpan TotalListeningDuration { get; }

    /// <summary>最も再生回数が多いピークバケットかどうか</summary>
    public bool IsPeak { get; }

    /// <summary>
    /// <see cref="ListeningHabitBucket"/> を初期化します
    /// </summary>
    /// <param name="key">バケットキー</param>
    /// <param name="playCount">再生回数</param>
    /// <param name="totalListeningDuration">累計再生時間</param>
    /// <param name="isPeak">ピークバケットかどうか</param>
    public ListeningHabitBucket(
        int key,
        int playCount,
        TimeSpan totalListeningDuration,
        bool isPeak)
    {
        Key = key;
        PlayCount = Math.Max(0, playCount);
        TotalListeningDuration = totalListeningDuration < TimeSpan.Zero ? TimeSpan.Zero : totalListeningDuration;
        IsPeak = isPeak;
    }
}
