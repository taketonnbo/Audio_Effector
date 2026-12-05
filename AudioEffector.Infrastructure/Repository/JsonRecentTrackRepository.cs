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
/// 最近再生した曲の履歴（<see cref="TrackId"/> と再生日時）をローカル JSON ファイル（RecentTracks.json）へ永続化するリポジトリ実装
/// </summary>
public sealed class JsonRecentTrackRepository : IRecentTrackRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly Func<string> _filePathResolver;
    private readonly IJsonFileLockHelper _fileLockHelper;
    private readonly object _syncLock = new();
    private List<RecentTrackEntry> _cachedEntries = new();
    private string? _lastLoadedFilePath;
    private FileMetadataSnapshot _lastLoadedMetadata = FileMetadataSnapshot.Missing;
    private bool _isLoaded;

    private sealed class RecentTrackDto
    {
        public Guid TrackId { get; set; }
        public DateTime PlayedAt { get; set; }
    }

    /// <summary>
    /// 指定されたJSONファイルパスでJsonRecentTrackRepositoryを初期化します
    /// </summary>
    /// <param name="filePath">保存先ファイルパス（未指定時はAppData内のRecentTracks.json）</param>
    /// <param name="fileLockHelper">プロセス間ファイルロックおよび原子的書き込みヘルパー（未指定時は既定実装）</param>
    public JsonRecentTrackRepository(string? filePath = null, IJsonFileLockHelper? fileLockHelper = null)
    {
        _fileLockHelper = fileLockHelper ?? JsonFileLockHelper.Default;

        string resolvedFilePath;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string appDir = Path.Combine(appData, "AudioEffector");
            resolvedFilePath = Path.Combine(appDir, "RecentTracks.json");
        }
        else
        {
            resolvedFilePath = filePath;
        }

        _filePathResolver = () => resolvedFilePath;
    }

    /// <summary>
    /// データディレクトリプロバイダを指定してJsonRecentTrackRepositoryを初期化します（保存先変更へ動的追従）
    /// </summary>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ</param>
    /// <param name="fileLockHelper">プロセス間ファイルロックおよび原子的書き込みヘルパー（未指定時は既定実装）</param>
    public JsonRecentTrackRepository(IDataDirectoryProvider dataDirectoryProvider, IJsonFileLockHelper? fileLockHelper = null)
    {
        ArgumentNullException.ThrowIfNull(dataDirectoryProvider);
        _fileLockHelper = fileLockHelper ?? JsonFileLockHelper.Default;
        _filePathResolver = () => dataDirectoryProvider.GetFilePath("RecentTracks.json");
    }

    private bool IsCacheFresh(string filePath, FileMetadataSnapshot currentMetadata) =>
        _isLoaded
        && string.Equals(_lastLoadedFilePath, filePath, StringComparison.OrdinalIgnoreCase)
        && currentMetadata == _lastLoadedMetadata;

    /// <inheritdoc />
    public Task<IReadOnlyList<RecentTrackEntry>> GetRecentAsync(
        int? maxCount = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (maxCount.HasValue && maxCount.Value <= 0)
        {
            return Task.FromResult<IReadOnlyList<RecentTrackEntry>>(Array.Empty<RecentTrackEntry>());
        }

        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            FileMetadataSnapshot currentMetadata = _fileLockHelper.GetFileMetadata(filePath);
            if (!IsCacheFresh(filePath, currentMetadata))
            {
                using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
                try
                {
                    _cachedEntries = ReadEntries(filePath);
                }
                catch (Exception ex) when (ex is JsonException or OverflowException)
                {
                    _cachedEntries = new();
                }

                _lastLoadedFilePath = filePath;
                _lastLoadedMetadata = _fileLockHelper.GetFileMetadata(filePath);
                _isLoaded = true;
            }

            IReadOnlyList<RecentTrackEntry> result = maxCount.HasValue
                ? _cachedEntries.Take(maxCount.Value).ToList()
                : _cachedEntries.ToList();
            return Task.FromResult(result);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<RecentTrackEntry>> RecordPlayedAsync(
        TrackId trackId,
        DateTime playedAt,
        int? maxCount = null,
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
            using var fileLock = _fileLockHelper.AcquireLock(filePath);
            var entries = ReadEntriesSafe(filePath);
            entries.RemoveAll(e => e.TrackId == trackId);
            entries.Insert(0, new RecentTrackEntry(trackId, playedAt));

            if (maxCount.HasValue && maxCount.Value >= 0 && entries.Count > maxCount.Value)
            {
                entries.RemoveRange(maxCount.Value, entries.Count - maxCount.Value);
            }

            WriteEntries(filePath, entries);
            return Task.FromResult<IReadOnlyList<RecentTrackEntry>>(entries);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<RecentTrackEntry>> RemoveAsync(
        TrackId trackId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using var fileLock = _fileLockHelper.AcquireLock(filePath);
            var entries = ReadEntriesSafe(filePath);
            entries.RemoveAll(e => e.TrackId == trackId);
            WriteEntries(filePath, entries);
            return Task.FromResult<IReadOnlyList<RecentTrackEntry>>(entries);
        }
    }

    /// <inheritdoc />
    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using var fileLock = _fileLockHelper.AcquireLock(filePath);
            WriteEntries(filePath, Array.Empty<RecentTrackEntry>());
            return Task.CompletedTask;
        }
    }

    private static List<RecentTrackEntry> ReadEntriesSafe(string filePath)
    {
        try
        {
            return ReadEntries(filePath);
        }
        catch (Exception ex) when (ex is JsonException or OverflowException)
        {
            return new();
        }
    }

    private static List<RecentTrackEntry> ReadEntries(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return new();
        }

        string json = File.ReadAllText(filePath);
        var dtos = JsonSerializer.Deserialize<List<RecentTrackDto?>>(json);
        var result = new List<RecentTrackEntry>(dtos?.Count ?? 0);
        if (dtos != null)
        {
            foreach (var dto in dtos)
            {
                if (dto == null || dto.TrackId == Guid.Empty)
                {
                    continue;
                }

                result.Add(new RecentTrackEntry(TrackId.From(dto.TrackId), dto.PlayedAt));
            }
        }

        return result;
    }

    private void WriteEntries(string filePath, IReadOnlyList<RecentTrackEntry> entries)
    {
        var dtos = entries
            .Where(e => e != null && e.TrackId.Value != Guid.Empty)
            .Select(e => new RecentTrackDto
            {
                TrackId = e.TrackId.Value,
                PlayedAt = e.PlayedAt,
            })
            .ToList();

        string json = JsonSerializer.Serialize(dtos, JsonOptions);
        _fileLockHelper.WriteAllTextAtomic(filePath, json);

        _cachedEntries = entries.ToList();
        _lastLoadedFilePath = filePath;
        _lastLoadedMetadata = _fileLockHelper.GetFileMetadata(filePath);
        _isLoaded = true;
    }
}
