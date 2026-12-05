using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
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

    /// <inheritdoc />
    public ListeningStatsData Load()
    {
        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            FileMetadataSnapshot currentMetadata = _fileLockHelper.GetFileMetadata(filePath);
            if (IsCacheFresh(filePath, currentMetadata))
            {
                return _cachedData.Clone();
            }

            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            _cachedData = ReadDataFromFile(filePath);
            _lastLoadedFilePath = filePath;
            _lastLoadedMetadata = _fileLockHelper.GetFileMetadata(filePath);
            _isLoaded = true;
            return _cachedData.Clone();
        }
    }

    /// <inheritdoc />
    public void Save(ListeningStatsData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            WriteDataLocked(filePath, data);
        }
    }

    /// <inheritdoc />
    public ListeningStatsData Update(Action<ListeningStatsData> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            ListeningStatsData data = ReadDataFromFile(filePath);
            update(data);
            WriteDataLocked(filePath, data);
            return _cachedData.Clone();
        }
    }

    /// <inheritdoc />
    public void ClearAll()
    {
        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            WriteDataLocked(filePath, new ListeningStatsData());
        }
    }

    /// <inheritdoc />
    IReadOnlyList<RecentTrackEntry> IRecentTrackRepository.Load()
    {
        ListeningStatsData data = Load();
        return ExtractRecentEntries(data);
    }

    /// <inheritdoc />
    void IRecentTrackRepository.Save(IReadOnlyList<RecentTrackEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        Update(data => SyncRecentEntries(data, entries));
    }

    /// <inheritdoc />
    IReadOnlyList<RecentTrackEntry> IRecentTrackRepository.Update(Action<List<RecentTrackEntry>> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            ListeningStatsData data = ReadDataFromFile(filePath);
            List<RecentTrackEntry> entries = ExtractRecentEntries(data);
            update(entries);
            SyncRecentEntries(data, entries);
            WriteDataLocked(filePath, data);
            return entries;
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

    private static List<RecentTrackEntry> ExtractRecentEntries(ListeningStatsData data)
    {
        return data.TrackStats
            .Where(stat => stat.RecentPlayedAt.HasValue)
            .OrderByDescending(stat => stat.RecentPlayedAt!.Value)
            .Select(stat => stat.ToRecentTrackEntry()!)
            .ToList();
    }

    private static void SyncRecentEntries(ListeningStatsData data, IReadOnlyList<RecentTrackEntry> entries)
    {
        foreach (TrackListeningStat stat in data.TrackStats)
        {
            stat.RecentPlayedAt = null;
        }

        foreach (RecentTrackEntry entry in entries)
        {
            if (entry == null || entry.TrackId.Value == Guid.Empty)
            {
                continue;
            }

            TrackListeningStat? existing = data.FindTrackStat(entry.TrackId);
            if (existing == null)
            {
                existing = new TrackListeningStat(entry.TrackId, recentPlayedAt: entry.PlayedAt);
                data.TrackStats.Add(existing);
            }
            else if (!existing.RecentPlayedAt.HasValue || entry.PlayedAt > existing.RecentPlayedAt.Value)
            {
                existing.RecordRecentPlayed(entry.PlayedAt);
            }
        }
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
