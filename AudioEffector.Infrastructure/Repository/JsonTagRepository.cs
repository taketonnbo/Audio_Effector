using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Infrastructure.Repository;

/// <summary>
/// 楽曲単位（<see cref="TrackId"/> キー）のカスタムタグデータをローカル JSON ファイル（TrackTags.json）へ永続化するリポジトリ実装。
/// データディレクトリ動的変更追従、プロセス間ファイルロック、外部更新鮮度検知、および原子的書き込みを提供します。
/// </summary>
public sealed class JsonTagRepository : ITagRepository
{
    /// <summary>
    /// 現行の永続化スキーマバージョン
    /// </summary>
    internal const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly Func<string> _filePathResolver;
    private readonly IJsonFileLockHelper _fileLockHelper;
    private readonly object _syncLock = new();
    private TrackTagData _cachedData = new();
    private string? _lastLoadedFilePath;
    private FileMetadataSnapshot _lastLoadedMetadata = FileMetadataSnapshot.Missing;
    private bool _isLoaded;

    private sealed class TrackTagsFileDto
    {
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        public Dictionary<string, List<string?>?>? TrackTags { get; set; }
    }

    /// <summary>
    /// 指定された JSON ファイルパスで <see cref="JsonTagRepository"/> を初期化します
    /// </summary>
    /// <param name="filePath">保存先ファイルパス（未指定時は AppData 内の TrackTags.json）</param>
    /// <param name="fileLockHelper">プロセス間ファイルロックおよび原子的書き込みヘルパー（未指定時は既定実装）</param>
    public JsonTagRepository(
        string? filePath = null,
        IJsonFileLockHelper? fileLockHelper = null)
    {
        _fileLockHelper = fileLockHelper ?? JsonFileLockHelper.Default;

        string resolvedFilePath;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string appDir = Path.Combine(appData, "AudioEffector");
            resolvedFilePath = Path.Combine(appDir, "TrackTags.json");
        }
        else
        {
            resolvedFilePath = filePath;
        }

        _filePathResolver = () => resolvedFilePath;
    }

    /// <summary>
    /// データディレクトリプロバイダを指定して <see cref="JsonTagRepository"/> を初期化します（保存先変更へ動的追従）
    /// </summary>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ</param>
    /// <param name="fileLockHelper">プロセス間ファイルロックおよび原子的書き込みヘルパー（未指定時は既定実装）</param>
    public JsonTagRepository(
        IDataDirectoryProvider dataDirectoryProvider,
        IJsonFileLockHelper? fileLockHelper = null)
    {
        ArgumentNullException.ThrowIfNull(dataDirectoryProvider);
        _fileLockHelper = fileLockHelper ?? JsonFileLockHelper.Default;
        _filePathResolver = () => dataDirectoryProvider.GetFilePath("TrackTags.json");
    }

    private bool IsCacheFresh(string filePath, FileMetadataSnapshot currentMetadata) =>
        _isLoaded
        && string.Equals(_lastLoadedFilePath, filePath, StringComparison.OrdinalIgnoreCase)
        && currentMetadata == _lastLoadedMetadata;

    private TrackTagData EnsureLoadedLocked()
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
    public Task<IReadOnlyList<string>> GetTagsByTrackIdAsync(
        TrackId trackId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (trackId.Value == Guid.Empty)
        {
            return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        }

        lock (_syncLock)
        {
            TrackTagData data = EnsureLoadedLocked();
            return Task.FromResult(data.GetTags(trackId));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<TrackId, IReadOnlyList<string>>> GetAllTagAssignmentsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_syncLock)
        {
            TrackTagData data = EnsureLoadedLocked();
            return Task.FromResult(data.ToReadOnlySnapshot());
        }
    }

    /// <inheritdoc />
    public Task<bool> AddTagAsync(
        TrackId trackId,
        string tag,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (trackId.Value == Guid.Empty)
        {
            return Task.FromResult(false);
        }

        string normalized = TrackTagData.NormalizeTag(tag);
        if (string.IsNullOrEmpty(normalized))
        {
            return Task.FromResult(false);
        }

        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            TrackTagData data = ReadDataFromFile(filePath);
            string canonicalTag = data.ResolveCanonicalTagName(normalized);
            bool added = data.AddTag(trackId, canonicalTag);
            if (added)
            {
                WriteDataLocked(filePath, data);
            }
            else
            {
                UpdateCacheMetadataLocked(filePath, data);
            }

            return Task.FromResult(added);
        }
    }

    /// <inheritdoc />
    public Task<int> AddTagToTracksAsync(
        IEnumerable<TrackId> trackIds,
        string tag,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trackIds);
        cancellationToken.ThrowIfCancellationRequested();

        string normalized = TrackTagData.NormalizeTag(tag);
        if (string.IsNullOrEmpty(normalized))
        {
            return Task.FromResult(0);
        }

        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            TrackTagData data = ReadDataFromFile(filePath);
            int addedCount = data.AddTagToTracks(trackIds, normalized);
            if (addedCount > 0)
            {
                WriteDataLocked(filePath, data);
            }
            else
            {
                UpdateCacheMetadataLocked(filePath, data);
            }

            return Task.FromResult(addedCount);
        }
    }

    /// <inheritdoc />
    public Task<bool> RemoveTagAsync(
        TrackId trackId,
        string tag,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (trackId.Value == Guid.Empty)
        {
            return Task.FromResult(false);
        }

        string normalized = TrackTagData.NormalizeTag(tag);
        if (string.IsNullOrEmpty(normalized))
        {
            return Task.FromResult(false);
        }

        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            TrackTagData data = ReadDataFromFile(filePath);
            bool removed = data.RemoveTag(trackId, normalized);
            if (removed)
            {
                WriteDataLocked(filePath, data);
            }
            else
            {
                UpdateCacheMetadataLocked(filePath, data);
            }

            return Task.FromResult(removed);
        }
    }

    /// <inheritdoc />
    public Task<int> RemoveTagFromTracksAsync(
        IEnumerable<TrackId> trackIds,
        string tag,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trackIds);
        cancellationToken.ThrowIfCancellationRequested();

        string normalized = TrackTagData.NormalizeTag(tag);
        if (string.IsNullOrEmpty(normalized))
        {
            return Task.FromResult(0);
        }

        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            TrackTagData data = ReadDataFromFile(filePath);
            int removedCount = data.RemoveTagFromTracks(trackIds, normalized);
            if (removedCount > 0)
            {
                WriteDataLocked(filePath, data);
            }
            else
            {
                UpdateCacheMetadataLocked(filePath, data);
            }

            return Task.FromResult(removedCount);
        }
    }

    private void UpdateCacheMetadataLocked(string filePath, TrackTagData data)
    {
        _cachedData = data;
        _lastLoadedFilePath = filePath;
        _lastLoadedMetadata = _fileLockHelper.GetFileMetadata(filePath);
        _isLoaded = true;
    }

    private static TrackTagData ReadDataFromFile(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return new TrackTagData();
        }

        try
        {
            string json = File.ReadAllText(filePath);
            TrackTagsFileDto? dto = JsonSerializer.Deserialize<TrackTagsFileDto>(json);
            if (dto == null)
            {
                return new TrackTagData();
            }

            var data = new TrackTagData();

            if (dto.TrackTags != null)
            {
                foreach (KeyValuePair<string, List<string?>?> entry in dto.TrackTags)
                {
                    if (entry.Value == null ||
                        !Guid.TryParse(entry.Key, out Guid parsedGuid) ||
                        parsedGuid == Guid.Empty)
                    {
                        continue;
                    }

                    TrackId trackId = TrackId.From(parsedGuid);
                    foreach (string? rawTag in entry.Value)
                    {
                        data.AddTag(trackId, rawTag);
                    }
                }
            }

            return data;
        }
        catch (Exception ex) when (ex is JsonException or OverflowException)
        {
            return new TrackTagData();
        }
    }

    private void WriteDataLocked(string filePath, TrackTagData data)
    {
        var dtoTrackTags = new Dictionary<string, List<string?>?>(StringComparer.OrdinalIgnoreCase);
        var normalizedSnapshot = new TrackTagData();

        foreach (KeyValuePair<TrackId, IReadOnlyList<string>> entry in data.TrackTags)
        {
            if (entry.Key.Value == Guid.Empty || entry.Value == null || entry.Value.Count == 0)
            {
                continue;
            }

            var cleaned = new List<string?>();
            foreach (string rawTag in entry.Value)
            {
                string normalized = TrackTagData.NormalizeTag(rawTag);
                if (!string.IsNullOrEmpty(normalized) &&
                    !cleaned.Exists(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)))
                {
                    cleaned.Add(normalized);
                    normalizedSnapshot.AddTag(entry.Key, normalized);
                }
            }

            if (cleaned.Count > 0)
            {
                dtoTrackTags[entry.Key.ToString()] = cleaned;
            }
        }

        var dto = new TrackTagsFileDto
        {
            SchemaVersion = CurrentSchemaVersion,
            TrackTags = dtoTrackTags,
        };

        string json = JsonSerializer.Serialize(dto, JsonOptions);
        _fileLockHelper.WriteAllTextAtomic(filePath, json);

        UpdateCacheMetadataLocked(filePath, normalizedSnapshot);
    }
}
