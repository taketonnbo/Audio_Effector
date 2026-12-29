using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.ReadModels;

/// <summary>
/// 全楽曲の累計リスニング統計一覧と再生履歴記録一覧をまとめた不変の読み取り専用スナップショット
/// </summary>
public sealed class ListeningStatsSnapshot
{
    /// <summary>
    /// 空のスナップショットインスタンス
    /// </summary>
    public static ListeningStatsSnapshot Empty { get; } = new(
        Array.Empty<TrackListeningStat>(),
        Array.Empty<TrackPlayRecord>());

    /// <summary>
    /// 楽曲別の累計統計一覧（読み取り専用）
    /// </summary>
    public IReadOnlyList<TrackListeningStat> TrackStats { get; }

    /// <summary>
    /// 日時毎の再生履歴記録一覧（読み取り専用）
    /// </summary>
    public IReadOnlyList<TrackPlayRecord> PlayRecords { get; }

    /// <summary>
    /// 指定された楽曲統計一覧および再生履歴記録一覧で <see cref="ListeningStatsSnapshot"/> を初期化します
    /// </summary>
    /// <param name="trackStats">楽曲別の累計統計一覧</param>
    /// <param name="playRecords">日時毎の再生履歴記録一覧</param>
    public ListeningStatsSnapshot(
        IEnumerable<TrackListeningStat>? trackStats,
        IEnumerable<TrackPlayRecord>? playRecords)
    {
        TrackStats = (trackStats?.Where(stat => stat != null).ToList() ?? new List<TrackListeningStat>()).AsReadOnly();
        PlayRecords = (playRecords?.Where(record => record != null).ToList() ?? new List<TrackPlayRecord>()).AsReadOnly();
    }
}
