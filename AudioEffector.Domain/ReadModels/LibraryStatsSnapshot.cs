using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.ReadModels;

/// <summary>
/// ライブラリ全体のリスニング統計・ランキング・推移・傾向をまとめた不変スナップショット
/// </summary>
public sealed class LibraryStatsSnapshot
{
    /// <summary>集計に適用された期間範囲</summary>
    public StatsDateRange DateRange { get; }

    /// <summary>KPI サマリ</summary>
    public LibraryStatsSummary Summary { get; }

    /// <summary>よく聴く曲ランキング（累計再生時間降順 → 再生回数降順）</summary>
    public IReadOnlyList<RankedTrackStat> TopTracks { get; }

    /// <summary>よく聴くアーティストランキング（累計再生時間降順 → 再生回数降順）</summary>
    public IReadOnlyList<RankedArtistStat> TopArtists { get; }

    /// <summary>よく聴くアルバムランキング（累計再生時間降順 → 再生回数降順）</summary>
    public IReadOnlyList<RankedAlbumStat> TopAlbums { get; }

    /// <summary>日別の再生推移データ一覧</summary>
    public IReadOnlyList<ListeningTrendPoint> DailyTrends { get; }

    /// <summary>月別の再生推移データ一覧</summary>
    public IReadOnlyList<ListeningTrendPoint> MonthlyTrends { get; }

    /// <summary>時間帯別・曜日別のリスニング傾向分布</summary>
    public ListeningHabitDistribution Habits { get; }

    /// <summary>集計対象期間内に 1 件以上の再生データが存在するかどうか</summary>
    public bool HasData => Summary.TotalPlayCount > 0;

    /// <summary>
    /// <see cref="LibraryStatsSnapshot"/> を初期化します
    /// </summary>
    /// <param name="dateRange">集計期間</param>
    /// <param name="summary">KPI サマリ</param>
    /// <param name="topTracks">よく聴く曲ランキング</param>
    /// <param name="topArtists">よく聴くアーティストランキング</param>
    /// <param name="topAlbums">よく聴くアルバムランキング</param>
    /// <param name="dailyTrends">日別推移</param>
    /// <param name="monthlyTrends">月別推移</param>
    /// <param name="habits">時間帯別・曜日別傾向</param>
    public LibraryStatsSnapshot(
        StatsDateRange dateRange,
        LibraryStatsSummary summary,
        IEnumerable<RankedTrackStat> topTracks,
        IEnumerable<RankedArtistStat> topArtists,
        IEnumerable<RankedAlbumStat> topAlbums,
        IEnumerable<ListeningTrendPoint> dailyTrends,
        IEnumerable<ListeningTrendPoint> monthlyTrends,
        ListeningHabitDistribution habits)
    {
        DateRange = dateRange ?? StatsDateRange.AllTime;
        Summary = summary ?? LibraryStatsSummary.Empty;
        TopTracks = (topTracks?.ToList() ?? new List<RankedTrackStat>()).AsReadOnly();
        TopArtists = (topArtists?.ToList() ?? new List<RankedArtistStat>()).AsReadOnly();
        TopAlbums = (topAlbums?.ToList() ?? new List<RankedAlbumStat>()).AsReadOnly();
        DailyTrends = (dailyTrends?.ToList() ?? new List<ListeningTrendPoint>()).AsReadOnly();
        MonthlyTrends = (monthlyTrends?.ToList() ?? new List<ListeningTrendPoint>()).AsReadOnly();
        Habits = habits ?? throw new ArgumentNullException(nameof(habits));
    }
}
