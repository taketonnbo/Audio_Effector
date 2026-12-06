using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Infrastructure.Repository;

/// <summary>
/// 楽曲別累計統計および日時毎の再生履歴をローカル JSON ファイル（ListeningStats.json）へ <see cref="TrackId"/> ベースで永続化するリポジトリ実装。
/// データディレクトリ動的変更追従、プロセス間ファイルロック、原子的書き込み、および <see cref="IRecentTrackRepository"/> 互換ビューを提供します。
/// </summary>
public sealed class JsonListeningStatsRepository : IListeningStatsRepository, IRecentTrackRepository
{
    /// <summary>
    /// 現行の永続化スキーマバージョン
    /// </summary>
    internal const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly Func<string> _filePathResolver;
    private readonly IJsonFileLockHelper _fileLockHelper;
    private readonly object _syncLock = new();
    private ListeningStatsStore _cachedStore = new();
    private string? _lastLoadedFilePath;
    private FileMetadataSnapshot _lastLoadedMetadata = FileMetadataSnapshot.Missing;
    private bool _isLoaded;

    private sealed class ListeningStatsFileDto
    {
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        public List<TrackListeningStatDto?>? TrackStats { get; set; }
        public List<TrackPlayEventDto?>? PlayEvents { get; set; }
    }

    private sealed class TrackListeningStatDto
    {
        public Guid TrackId { get; set; }
        public int PlayCount { get; set; }
        public double TotalListeningSeconds { get; set; }
        public DateTime LastPlayedAt { get; set; }
        public DateTime? RecentPlayedAt { get; set; }
    }

    private sealed class TrackPlayEventDto
    {
        public DateTime PlayedAt { get; set; }
        public Guid TrackId { get; set; }
        public double PlayedDurationSeconds { get; set; }
    }

    /// <summary>
    /// ListeningStats.json のインメモリ表現および永続化更新を担う Infrastructure 内部ストア。
    /// </summary>
    private sealed class ListeningStatsStore
    {
        private readonly List<TrackListeningStat> _trackStats;
        private readonly Dictionary<TrackId, TrackListeningStat> _trackStatIndex;
        private readonly List<TrackPlayRecord> _playRecords;

        public IReadOnlyList<TrackListeningStat> TrackStats => _trackStats;

        public IReadOnlyList<TrackPlayRecord> PlayRecords => _playRecords;

        public ListeningStatsStore()
            : this(new List<TrackListeningStat>(), new List<TrackPlayRecord>())
        {
        }

        public ListeningStatsStore(
            List<TrackListeningStat> trackStats,
            List<TrackPlayRecord> playRecords)
        {
            _trackStats = trackStats;
            _playRecords = playRecords;
            _trackStatIndex = new Dictionary<TrackId, TrackListeningStat>(trackStats.Count);
            foreach (TrackListeningStat stat in trackStats)
            {
                _trackStatIndex.TryAdd(stat.TrackId, stat);
            }
        }

        public TrackListeningStat? FindTrackStat(TrackId trackId)
        {
            if (trackId.Value == Guid.Empty)
            {
                return null;
            }

            return _trackStatIndex.TryGetValue(trackId, out TrackListeningStat? stat) ? stat : null;
        }

        public TrackListeningStat RecordPlayback(TrackId trackId, DateTime playedAt, TimeSpan playedDuration)
        {
            TimeSpan effectiveDuration = playedDuration > TimeSpan.Zero ? playedDuration : TimeSpan.Zero;
            TrackListeningStat? existing = FindTrackStat(trackId);
            if (existing == null)
            {
                existing = new TrackListeningStat(trackId);
                _trackStats.Add(existing);
                _trackStatIndex[trackId] = existing;
            }

            existing.RecordPlaybackCompleted(playedAt, effectiveDuration);
            _playRecords.Add(new TrackPlayRecord(playedAt, trackId, effectiveDuration));
            return existing;
        }

        public void RecordRecentPlayed(TrackId trackId, DateTime playedAt)
        {
            TrackListeningStat? existing = FindTrackStat(trackId);
            if (existing == null)
            {
                existing = new TrackListeningStat(trackId, recentPlayedAt: playedAt);
                _trackStats.Add(existing);
                _trackStatIndex[trackId] = existing;
            }
            else
            {
                existing.RecordRecentPlayed(playedAt);
            }
        }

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

        public void ClearAllRecentPlayed()
        {
            foreach (TrackListeningStat stat in _trackStats)
            {
                stat.ClearRecentPlayed();
            }
        }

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
    }

    /// <summary>
    /// 指定された JSON ファイルパスで <see cref="JsonListeningStatsRepository"/> を初期化します
    /// </summary>
    /// <param name="filePath">保存先ファイルパス（未指定時は AppData 内の ListeningStats.json）</param>
    /// <param name="fileLockHelper">プロセス間ファイルロックおよび原子的書き込みヘルパー（未指定時は既定実装）</param>
    public JsonListeningStatsRepository(
        string? filePath = null,
        IJsonFileLockHelper? fileLockHelper = null)
    {
        _fileLockHelper = fileLockHelper ?? JsonFileLockHelper.Default;

        string resolvedFilePath;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string appDir = Path.Combine(appData, "AudioEffector");
            resolvedFilePath = Path.Combine(appDir, "ListeningStats.json");
        }
        else
        {
            resolvedFilePath = filePath;
        }

        _filePathResolver = () => resolvedFilePath;
    }

    /// <summary>
    /// データディレクトリプロバイダを指定して <see cref="JsonListeningStatsRepository"/> を初期化します（保存先変更へ動的追従）
    /// </summary>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ</param>
    /// <param name="fileLockHelper">プロセス間ファイルロックおよび原子的書き込みヘルパー（未指定時は既定実装）</param>
    public JsonListeningStatsRepository(
        IDataDirectoryProvider dataDirectoryProvider,
        IJsonFileLockHelper? fileLockHelper = null)
    {
        ArgumentNullException.ThrowIfNull(dataDirectoryProvider);
        _fileLockHelper = fileLockHelper ?? JsonFileLockHelper.Default;
        _filePathResolver = () => dataDirectoryProvider.GetFilePath("ListeningStats.json");
    }

    private bool IsCacheFresh(string filePath, FileMetadataSnapshot currentMetadata) =>
        _isLoaded
        && string.Equals(_lastLoadedFilePath, filePath, StringComparison.OrdinalIgnoreCase)
        && currentMetadata == _lastLoadedMetadata;

    private ListeningStatsStore EnsureLoadedLocked()
    {
        string filePath = _filePathResolver();
        FileMetadataSnapshot currentMetadata = _fileLockHelper.GetFileMetadata(filePath);
        if (IsCacheFresh(filePath, currentMetadata))
        {
            return _cachedStore;
        }

        using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
        _cachedStore = ReadStoreFromFile(filePath);
        _lastLoadedFilePath = filePath;
        _lastLoadedMetadata = _fileLockHelper.GetFileMetadata(filePath);
        _isLoaded = true;
        return _cachedStore;
    }

    /// <inheritdoc />
    public Task<TrackListeningStat?> GetTrackStatAsync(
        TrackId trackId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (trackId.Value == Guid.Empty)
        {
            return Task.FromResult<TrackListeningStat?>(null);
        }

        lock (_syncLock)
        {
            ListeningStatsStore store = EnsureLoadedLocked();
            TrackListeningStat? stat = store.FindTrackStat(trackId);
            return Task.FromResult(stat != null ? CopyTrackStat(stat) : null);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TrackListeningStat>> GetAllTrackStatsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_syncLock)
        {
            ListeningStatsStore store = EnsureLoadedLocked();
            IReadOnlyList<TrackListeningStat> result = store.TrackStats.Select(CopyTrackStat).ToList();
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TrackPlayRecord>> GetPlayRecordsAsync(
        StatsDateRange? range = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_syncLock)
        {
            ListeningStatsStore store = EnsureLoadedLocked();
            IReadOnlyList<TrackPlayRecord> result = range == null || range.IsUnbounded
                ? store.PlayRecords.ToList()
                : store.PlayRecords.Where(record => range.Contains(record.PlayedAt)).ToList();
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<TrackListeningStat> RecordPlaybackAsync(
        TrackId trackId,
        DateTime playedAt,
        TimeSpan playedDuration,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (trackId.Value == Guid.Empty)
        {
            throw new ArgumentException("TrackIdに空のGUIDを指定することはできません。", nameof(trackId));
        }

        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            ListeningStatsStore store = ReadStoreFromFile(filePath);
            TrackListeningStat updated = store.RecordPlayback(trackId, playedAt, playedDuration);
            WriteStoreLocked(filePath, store);
            return Task.FromResult(CopyTrackStat(updated));
        }
    }

    /// <inheritdoc />
    public Task ClearAllAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            WriteStoreLocked(filePath, new ListeningStatsStore());
            return Task.CompletedTask;
        }
    }

    /// <inheritdoc />
    Task<IReadOnlyList<RecentTrackEntry>> IRecentTrackRepository.GetRecentAsync(
        int? maxCount,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_syncLock)
        {
            ListeningStatsStore store = EnsureLoadedLocked();
            return Task.FromResult(store.GetRecentEntries(maxCount));
        }
    }

    /// <inheritdoc />
    Task<IReadOnlyList<RecentTrackEntry>> IRecentTrackRepository.RecordPlayedAsync(
        TrackId trackId,
        DateTime playedAt,
        int? maxCount,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (trackId.Value == Guid.Empty)
        {
            throw new ArgumentException("TrackIdに空のGUIDを指定することはできません。", nameof(trackId));
        }

        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            ListeningStatsStore store = ReadStoreFromFile(filePath);
            store.RecordRecentPlayed(trackId, playedAt);
            WriteStoreLocked(filePath, store);
            return Task.FromResult(store.GetRecentEntries(maxCount));
        }
    }

    /// <inheritdoc />
    Task<IReadOnlyList<RecentTrackEntry>> IRecentTrackRepository.RemoveAsync(
        TrackId trackId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            ListeningStatsStore store = ReadStoreFromFile(filePath);
            if (store.ClearRecentPlayed(trackId))
            {
                WriteStoreLocked(filePath, store);
            }
            else
            {
                _cachedStore = store;
                _lastLoadedFilePath = filePath;
                _lastLoadedMetadata = _fileLockHelper.GetFileMetadata(filePath);
                _isLoaded = true;
            }

            return Task.FromResult(store.GetRecentEntries());
        }
    }

    /// <inheritdoc />
    Task IRecentTrackRepository.ClearAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            ListeningStatsStore store = ReadStoreFromFile(filePath);
            store.ClearAllRecentPlayed();
            WriteStoreLocked(filePath, store);
            return Task.CompletedTask;
        }
    }

    private static ListeningStatsStore ReadStoreFromFile(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return new ListeningStatsStore();
        }

        try
        {
            string json = File.ReadAllText(filePath);
            ListeningStatsFileDto? dto = JsonSerializer.Deserialize<ListeningStatsFileDto>(json);
            if (dto == null)
            {
                return new ListeningStatsStore();
            }

            var seenTrackIds = new HashSet<TrackId>();
            var statsList = new List<TrackListeningStat>(dto.TrackStats?.Count ?? 0);
            if (dto.TrackStats != null)
            {
                foreach (TrackListeningStatDto? item in dto.TrackStats)
                {
                    if (item == null || item.TrackId == Guid.Empty)
                    {
                        continue;
                    }

                    TrackId trackId = TrackId.From(item.TrackId);
                    if (!seenTrackIds.Add(trackId))
                    {
                        continue;
                    }

                    statsList.Add(new TrackListeningStat(
                        trackId,
                        Math.Max(0, item.PlayCount),
                        TimeSpan.FromSeconds(SanitizeNonNegative(item.TotalListeningSeconds)),
                        item.LastPlayedAt,
                        item.RecentPlayedAt));
                }
            }

            var recordsList = new List<TrackPlayRecord>(dto.PlayEvents?.Count ?? 0);
            if (dto.PlayEvents != null)
            {
                foreach (TrackPlayEventDto? item in dto.PlayEvents)
                {
                    if (item == null || item.TrackId == Guid.Empty)
                    {
                        continue;
                    }

                    recordsList.Add(new TrackPlayRecord(
                        item.PlayedAt,
                        TrackId.From(item.TrackId),
                        TimeSpan.FromSeconds(SanitizeNonNegative(item.PlayedDurationSeconds))));
                }
            }

            return new ListeningStatsStore(statsList, recordsList);
        }
        catch (Exception ex) when (ex is JsonException or OverflowException)
        {
            return new ListeningStatsStore();
        }
    }

    private void WriteStoreLocked(string filePath, ListeningStatsStore store)
    {
        var dto = new ListeningStatsFileDto
        {
            SchemaVersion = CurrentSchemaVersion,
            TrackStats = store.TrackStats.Select(stat => new TrackListeningStatDto
            {
                TrackId = stat.TrackId.Value,
                PlayCount = Math.Max(0, stat.PlayCount),
                TotalListeningSeconds = SanitizeNonNegative(stat.TotalListeningDuration.TotalSeconds),
                LastPlayedAt = stat.LastPlayedAt,
                RecentPlayedAt = stat.RecentPlayedAt,
            }).ToList<TrackListeningStatDto?>(),
            PlayEvents = store.PlayRecords.Select(record => new TrackPlayEventDto
            {
                PlayedAt = record.PlayedAt,
                TrackId = record.TrackId.Value,
                PlayedDurationSeconds = SanitizeNonNegative(record.PlayedDuration.TotalSeconds),
            }).ToList<TrackPlayEventDto?>(),
        };

        string json = JsonSerializer.Serialize(dto, JsonOptions);
        _fileLockHelper.WriteAllTextAtomic(filePath, json);

        _cachedStore = store;
        _lastLoadedFilePath = filePath;
        _lastLoadedMetadata = _fileLockHelper.GetFileMetadata(filePath);
        _isLoaded = true;
    }

    private static TrackListeningStat CopyTrackStat(TrackListeningStat stat) =>
        new(
            stat.TrackId,
            stat.PlayCount,
            stat.TotalListeningDuration,
            stat.LastPlayedAt,
            stat.RecentPlayedAt);

    private static double SanitizeNonNegative(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
        {
            return 0;
        }

        return seconds;
    }
}
