using System;
using System.Collections.Generic;
using System.Linq;

namespace AudioEffector.Domain.ReadModels;

/// <summary>
/// 時間帯別および曜日別のリスニング傾向分布を表す集計読み取りモデル
/// </summary>
public sealed class ListeningHabitDistribution
{
    /// <summary>時間帯別（0時〜23時）の分布バケット一覧</summary>
    public IReadOnlyList<ListeningHabitBucket> HourlyBuckets { get; }

    /// <summary>曜日別（月曜〜日曜）の分布バケット一覧</summary>
    public IReadOnlyList<ListeningHabitBucket> DayOfWeekBuckets { get; }

    /// <summary>最も再生回数が多いピーク時間帯（0〜23、データなし時は null）</summary>
    public int? PeakHour { get; }

    /// <summary>ピーク時間帯の再生回数</summary>
    public int PeakHourPlayCount { get; }

    /// <summary>最も再生回数が多いピーク曜日（データなし時は null）</summary>
    public DayOfWeek? PeakDayOfWeek { get; }

    /// <summary>ピーク曜日の再生回数</summary>
    public int PeakDayOfWeekPlayCount { get; }

    /// <summary>
    /// <see cref="ListeningHabitDistribution"/> を初期化します
    /// </summary>
    /// <param name="hourlyBuckets">時間帯別バケット一覧</param>
    /// <param name="dayOfWeekBuckets">曜日別バケット一覧</param>
    /// <param name="peakHour">ピーク時間帯</param>
    /// <param name="peakHourPlayCount">ピーク時間帯の再生回数</param>
    /// <param name="peakDayOfWeek">ピーク曜日</param>
    /// <param name="peakDayOfWeekPlayCount">ピーク曜日の再生回数</param>
    public ListeningHabitDistribution(
        IEnumerable<ListeningHabitBucket> hourlyBuckets,
        IEnumerable<ListeningHabitBucket> dayOfWeekBuckets,
        int? peakHour,
        int peakHourPlayCount,
        DayOfWeek? peakDayOfWeek,
        int peakDayOfWeekPlayCount)
    {
        HourlyBuckets = (hourlyBuckets?.ToList() ?? new List<ListeningHabitBucket>()).AsReadOnly();
        DayOfWeekBuckets = (dayOfWeekBuckets?.ToList() ?? new List<ListeningHabitBucket>()).AsReadOnly();
        PeakHour = peakHour;
        PeakHourPlayCount = Math.Max(0, peakHourPlayCount);
        PeakDayOfWeek = peakDayOfWeek;
        PeakDayOfWeekPlayCount = Math.Max(0, peakDayOfWeekPlayCount);
    }
}
