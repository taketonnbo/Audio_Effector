using System.Collections.Generic;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// ライブラリ全体リスニング統計の集計条件を表すクエリモデルです。
/// </summary>
/// <param name="PeriodFilter">期間プリセットフィルタ（<see cref="DateRange"/> 未指定時に使用、既定値: <see cref="StatsPeriodFilter.AllTime"/>）。</param>
/// <param name="DateRange">任意の集計期間範囲（指定時は <paramref name="PeriodFilter"/> より優先）。</param>
/// <param name="TopCount">各ランキングの最大件数（既定値: <see cref="LibraryStatsApplicationService.DefaultTopCount"/>）。</param>
/// <param name="LibraryTracks">最新メタデータ解決に利用するライブラリ楽曲一覧（任意）。</param>
public sealed record LibraryStatsQuery(
    StatsPeriodFilter? PeriodFilter = null,
    StatsDateRange? DateRange = null,
    int TopCount = LibraryStatsApplicationService.DefaultTopCount,
    IReadOnlyCollection<Track>? LibraryTracks = null);
