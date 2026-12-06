using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Tests.TestDoubles;

/// <summary>
/// テスト用のインメモリ <see cref="IListeningStatsRepository"/> / <see cref="IRecentTrackRepository"/> 実装
/// </summary>
internal sealed class InMemoryListeningStatsRepository : IListeningStatsRepository, IRecentTrackRepository
{
    private readonly List<TrackListeningStat> _trackStats;
    private readonly List<TrackPlayRecord> _playRecords;

    /// <summary>
    /// 現在のスナップショットを取得します
    /// </summary>
    public ListeningStatsSnapshot CurrentSnapshot => new(_trackStats.Select(CopyStat), _playRecords);

    /// <summary>
    /// <see cref="InMemoryListeningStatsRepository"/> を初期化します
    /// </summary>
    /// <param name="initialData">初期スナップショット（省略時は空）</param>
    public InMemoryListeningStatsRepository(ListeningStatsSnapshot? initialData = null)
    {
        _trackStats = initialData?.TrackStats.Select(CopyStat).ToList() ?? new List<TrackListeningStat>();
        _playRecords = initialData?.PlayRecords.ToList() ?? new List<TrackPlayRecord>();
    }

    /// <inheritdoc />
    public Task<TrackListeningStat?> GetTrackStatAsync(
        TrackId trackId,
        CancellationToken cancellationToken = default)
    {
        TrackListeningStat? stat = _trackStats.FirstOrDefault(s => s.TrackId == trackId);
        return Task.FromResult(stat != null ? CopyStat(stat) : null);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TrackListeningStat>> GetAllTrackStatsAsync(
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<TrackListeningStat>>(_trackStats.Select(CopyStat).ToList());

    /// <inheritdoc />
    public Task<IReadOnlyList<TrackPlayRecord>> GetPlayRecordsAsync(
        StatsDateRange? range = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<TrackPlayRecord> result = range == null || range.IsUnbounded
            ? _playRecords.ToList()
            : _playRecords.Where(r => range.Contains(r.PlayedAt)).ToList();
        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public Task<TrackListeningStat> RecordPlaybackAsync(
        TrackId trackId,
        DateTime playedAt,
        TimeSpan playedDuration,
        CancellationToken cancellationToken = default)
    {
        TimeSpan effectiveDuration = playedDuration > TimeSpan.Zero ? playedDuration : TimeSpan.Zero;
        TrackListeningStat? existing = _trackStats.FirstOrDefault(s => s.TrackId == trackId);
        if (existing == null)
        {
            existing = new TrackListeningStat(trackId);
            _trackStats.Add(existing);
        }

        existing.RecordPlaybackCompleted(playedAt, effectiveDuration);
        _playRecords.Add(new TrackPlayRecord(playedAt, trackId, effectiveDuration));
        return Task.FromResult(CopyStat(existing));
    }

    /// <inheritdoc />
    public Task ClearAllAsync(CancellationToken cancellationToken = default)
    {
        _trackStats.Clear();
        _playRecords.Clear();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<RecentTrackEntry>> GetRecentAsync(
        int? maxCount = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(GetRecentEntries(maxCount));

    /// <inheritdoc />
    public Task<IReadOnlyList<RecentTrackEntry>> RecordPlayedAsync(
        TrackId trackId,
        DateTime playedAt,
        int? maxCount = null,
        CancellationToken cancellationToken = default)
    {
        TrackListeningStat? existing = _trackStats.FirstOrDefault(s => s.TrackId == trackId);
        if (existing == null)
        {
            _trackStats.Add(new TrackListeningStat(trackId, recentPlayedAt: playedAt));
        }
        else
        {
            existing.RecordRecentPlayed(playedAt);
        }

        return Task.FromResult(GetRecentEntries(maxCount));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<RecentTrackEntry>> RemoveAsync(
        TrackId trackId,
        CancellationToken cancellationToken = default)
    {
        TrackListeningStat? existing = _trackStats.FirstOrDefault(s => s.TrackId == trackId);
        existing?.ClearRecentPlayed();
        return Task.FromResult(GetRecentEntries());
    }

    /// <inheritdoc />
    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        foreach (TrackListeningStat stat in _trackStats)
        {
            stat.ClearRecentPlayed();
        }

        return Task.CompletedTask;
    }

    private IReadOnlyList<RecentTrackEntry> GetRecentEntries(int? maxCount = null)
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

    private static TrackListeningStat CopyStat(TrackListeningStat stat) =>
        new(stat.TrackId, stat.PlayCount, stat.TotalListeningDuration, stat.LastPlayedAt, stat.RecentPlayedAt);
}
