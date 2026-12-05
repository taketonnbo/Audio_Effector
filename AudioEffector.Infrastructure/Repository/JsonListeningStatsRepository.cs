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
    private ListeningStatsData _cachedData = new();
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

    private ListeningStatsData EnsureLoadedLocked()
    {
        string filePath = _filePathResolver();
        FileMetadataSnapshot currentMetadata = _fileLockHelper.GetFileMetadata(filePath);
        if (IsCacheFresh(filePath, currentMetadata))
        {
            return _cachedData;
        }

        using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
        _cachedData = ReadDataFromFile(filePath);
        _lastLoadedFilePath = filePath;
        _lastLoadedMetadata = _fileLockHelper.GetFileMetadata(filePath);
        _isLoaded = true;
        return _cachedData;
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
            ListeningStatsData data = EnsureLoadedLocked();
            return Task.FromResult(data.FindTrackStat(trackId)?.Clone());
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TrackListeningStat>> GetAllTrackStatsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_syncLock)
        {
            ListeningStatsData data = EnsureLoadedLocked();
            IReadOnlyList<TrackListeningStat> result = data.TrackStats.Select(stat => stat.Clone()).ToList();
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TrackPlayEvent>> GetPlayEventsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_syncLock)
        {
            ListeningStatsData data = EnsureLoadedLocked();
            IReadOnlyList<TrackPlayEvent> result = data.PlayEvents.Select(ev => ev.Clone()).ToList();
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<ListeningStatsData> GetSnapshotAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_syncLock)
        {
            ListeningStatsData data = EnsureLoadedLocked();
            return Task.FromResult(data.Clone());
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
            ListeningStatsData data = ReadDataFromFile(filePath);
            TrackListeningStat updated = data.RecordPlayback(trackId, playedAt, playedDuration);
            WriteDataLocked(filePath, data);
            return Task.FromResult(updated.Clone());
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
            WriteDataLocked(filePath, new ListeningStatsData());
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
            ListeningStatsData data = EnsureLoadedLocked();
            return Task.FromResult(data.GetRecentEntries(maxCount));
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
            ListeningStatsData data = ReadDataFromFile(filePath);
            data.RecordRecentPlayed(trackId, playedAt);
            WriteDataLocked(filePath, data);
            return Task.FromResult(data.GetRecentEntries(maxCount));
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
            ListeningStatsData data = ReadDataFromFile(filePath);
            if (data.ClearRecentPlayed(trackId))
            {
                WriteDataLocked(filePath, data);
            }
            else
            {
                _cachedData = data.Clone();
                _lastLoadedFilePath = filePath;
                _lastLoadedMetadata = _fileLockHelper.GetFileMetadata(filePath);
                _isLoaded = true;
            }

            return Task.FromResult(data.GetRecentEntries());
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
            ListeningStatsData data = ReadDataFromFile(filePath);
            data.ClearAllRecentPlayed();
            WriteDataLocked(filePath, data);
            return Task.CompletedTask;
        }
    }

    private static ListeningStatsData ReadDataFromFile(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return new ListeningStatsData();
        }

        try
        {
            string json = File.ReadAllText(filePath);
            ListeningStatsFileDto? dto = JsonSerializer.Deserialize<ListeningStatsFileDto>(json);
            if (dto == null)
            {
                return new ListeningStatsData();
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

            var eventsList = new List<TrackPlayEvent>(dto.PlayEvents?.Count ?? 0);
            if (dto.PlayEvents != null)
            {
                foreach (TrackPlayEventDto? item in dto.PlayEvents)
                {
                    if (item == null || item.TrackId == Guid.Empty)
                    {
                        continue;
                    }

                    eventsList.Add(new TrackPlayEvent(
                        item.PlayedAt,
                        TrackId.From(item.TrackId),
                        TimeSpan.FromSeconds(SanitizeNonNegative(item.PlayedDurationSeconds))));
                }
            }

            return new ListeningStatsData(statsList, eventsList);
        }
        catch (Exception ex) when (ex is JsonException or OverflowException)
        {
            return new ListeningStatsData();
        }
    }

    private void WriteDataLocked(string filePath, ListeningStatsData data)
    {
        var dto = new ListeningStatsFileDto
        {
            SchemaVersion = CurrentSchemaVersion,
            TrackStats = data.TrackStats.Select(stat => new TrackListeningStatDto
            {
                TrackId = stat.TrackId.Value,
                PlayCount = Math.Max(0, stat.PlayCount),
                TotalListeningSeconds = SanitizeNonNegative(stat.TotalListeningDuration.TotalSeconds),
                LastPlayedAt = stat.LastPlayedAt,
                RecentPlayedAt = stat.RecentPlayedAt,
            }).ToList<TrackListeningStatDto?>(),
            PlayEvents = data.PlayEvents.Select(ev => new TrackPlayEventDto
            {
                PlayedAt = ev.PlayedAt,
                TrackId = ev.TrackId.Value,
                PlayedDurationSeconds = SanitizeNonNegative(ev.PlayedDuration.TotalSeconds),
            }).ToList<TrackPlayEventDto?>(),
        };

        string json = JsonSerializer.Serialize(dto, JsonOptions);
        _fileLockHelper.WriteAllTextAtomic(filePath, json);

        _cachedData = data.Clone();
        _lastLoadedFilePath = filePath;
        _lastLoadedMetadata = _fileLockHelper.GetFileMetadata(filePath);
        _isLoaded = true;
    }

    private static double SanitizeNonNegative(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
        {
            return 0;
        }

        return seconds;
    }
}
