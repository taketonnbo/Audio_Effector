using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Entities;

/// <summary>
/// リスニング統計全体の集約データモデル。
/// 楽曲別の累計統計と日時毎の再生イベント履歴を一元保持します。
/// </summary>
public sealed class ListeningStatsData
{
    private readonly List<TrackListeningStat> _trackStats;
    private readonly List<TrackPlayEvent> _playEvents;

    /// <summary>
    /// 楽曲別の累計統計一覧（読み取り専用）
    /// </summary>
    public IReadOnlyList<TrackListeningStat> TrackStats => _trackStats.AsReadOnly();

    /// <summary>
    /// 日時毎の再生履歴イベント一覧（読み取り専用）
    /// </summary>
    public IReadOnlyList<TrackPlayEvent> PlayEvents => _playEvents.AsReadOnly();

    /// <summary>
    /// 空の <see cref="ListeningStatsData"/> を初期化します
    /// </summary>
    public ListeningStatsData()
        : this(Array.Empty<TrackListeningStat>(), Array.Empty<TrackPlayEvent>())
    {
    }

    /// <summary>
    /// 指定された統計および再生イベント一覧で <see cref="ListeningStatsData"/> を初期化します
    /// </summary>
    /// <param name="trackStats">楽曲別の累計統計一覧</param>
    /// <param name="playEvents">日時毎の再生履歴イベント一覧</param>
    public ListeningStatsData(
        IEnumerable<TrackListeningStat>? trackStats,
        IEnumerable<TrackPlayEvent>? playEvents)
    {
        _trackStats = trackStats?.Where(stat => stat != null).Select(stat => stat.Clone()).ToList()
            ?? new List<TrackListeningStat>();
        _playEvents = playEvents?.Where(ev => ev != null).Select(ev => ev.Clone()).ToList()
            ?? new List<TrackPlayEvent>();
    }

    /// <summary>
    /// 楽曲IDに一致する楽曲統計エントリを検索します
    /// </summary>
    /// <param name="trackId">検索対象の楽曲ID</param>
    /// <returns>一致した <see cref="TrackListeningStat"/>（未登録の場合は null）</returns>
    public TrackListeningStat? FindTrackStat(TrackId trackId)
    {
        if (trackId.Value == Guid.Empty)
        {
            return null;
        }

        return _trackStats.FirstOrDefault(stat => stat.TrackId == trackId);
    }

    /// <summary>
    /// 指定された楽曲の再生完了を記録し、累計統計および再生イベント履歴を更新します
    /// </summary>
    /// <param name="trackId">再生完了した楽曲ID</param>
    /// <param name="playedAt">再生完了日時</param>
    /// <param name="playedDuration">今回の再生時間</param>
    /// <returns>更新後の楽曲統計</returns>
    public TrackListeningStat RecordPlayback(TrackId trackId, DateTime playedAt, TimeSpan playedDuration)
    {
        if (trackId.Value == Guid.Empty)
        {
            throw new ArgumentException("TrackIdに空のGUIDを指定することはできません。", nameof(trackId));
        }

        TimeSpan effectiveDuration = playedDuration > TimeSpan.Zero ? playedDuration : TimeSpan.Zero;
        TrackListeningStat? existing = FindTrackStat(trackId);
        if (existing == null)
        {
            existing = new TrackListeningStat(trackId);
            _trackStats.Add(existing);
        }

        existing.RecordPlaybackCompleted(playedAt, effectiveDuration);
        _playEvents.Add(new TrackPlayEvent(playedAt, trackId, effectiveDuration));
        return existing;
    }

    /// <summary>
    /// 指定された楽曲の「最近再生した曲」表示用の再生日時を記録します（累計統計は変更しません）
    /// </summary>
    /// <param name="trackId">再生された楽曲ID</param>
    /// <param name="playedAt">再生日時</param>
    /// <returns>更新後の楽曲統計</returns>
    public TrackListeningStat RecordRecentPlayed(TrackId trackId, DateTime playedAt)
    {
        if (trackId.Value == Guid.Empty)
        {
            throw new ArgumentException("TrackIdに空のGUIDを指定することはできません。", nameof(trackId));
        }

        TrackListeningStat? existing = FindTrackStat(trackId);
        if (existing == null)
        {
            existing = new TrackListeningStat(trackId, recentPlayedAt: playedAt);
            _trackStats.Add(existing);
        }
        else
        {
            existing.RecordRecentPlayed(playedAt);
        }

        return existing;
    }

    /// <summary>
    /// 指定された楽曲を「最近再生した曲」履歴から除外します（累計統計は保持します）
    /// </summary>
    /// <param name="trackId">対象楽曲のトラックID</param>
    /// <returns>該当統計が存在してクリアされた場合は true</returns>
    public bool ClearRecentPlayed(TrackId trackId)
    {
        TrackListeningStat? existing = FindTrackStat(trackId);
        if (existing == null || !existing.RecentPlayedAt.HasValue)
        {
            return false;
        }

        existing.ClearRecentPlayed();
        return true;
    }

    /// <summary>
    /// 全楽曲の「最近再生した曲」履歴をクリアします（累計統計および再生イベントは保持します）
    /// </summary>
    public void ClearAllRecentPlayed()
    {
        foreach (TrackListeningStat stat in _trackStats)
        {
            stat.ClearRecentPlayed();
        }
    }

    /// <summary>
    /// 「最近再生した曲」履歴エントリ一覧を再生日時降順で取得します
    /// </summary>
    /// <param name="maxCount">取得する最大件数（null の場合は全件）</param>
    /// <returns>新しい順に並んだ <see cref="RecentTrackEntry"/> 一覧</returns>
    public IReadOnlyList<RecentTrackEntry> GetRecentEntries(int? maxCount = null)
    {
        if (maxCount.HasValue && maxCount.Value <= 0)
        {
            return Array.Empty<RecentTrackEntry>();
        }

        IEnumerable<RecentTrackEntry> query = _trackStats
            .Where(stat => stat.RecentPlayedAt.HasValue)
            .OrderByDescending(stat => stat.RecentPlayedAt!.Value)
            .Select(stat => stat.ToRecentTrackEntry()!);

        if (maxCount.HasValue)
        {
            query = query.Take(maxCount.Value);
        }

        return query.ToList();
    }

    /// <summary>
    /// 本データのディープコピーを生成します
    /// </summary>
    /// <returns>独立した <see cref="ListeningStatsData"/> の複製</returns>
    public ListeningStatsData Clone()
    {
        return new ListeningStatsData(
            _trackStats.Select(stat => stat.Clone()),
            _playEvents.Select(ev => ev.Clone()));
    }
}
