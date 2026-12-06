using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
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
    private TrackTagStore _cachedStore = new();
    private string? _lastLoadedFilePath;
    private FileMetadataSnapshot _lastLoadedMetadata = FileMetadataSnapshot.Missing;
    private bool _isLoaded;

    private sealed class TrackTagsFileDto
    {
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        public Dictionary<string, List<string?>?>? TrackTags { get; set; }
    }

    /// <summary>
    /// JSON ファイル全体の楽曲別タグ辞書キャッシュを管理する Infrastructure 層内部永続化ストア
    /// </summary>
    private sealed class TrackTagStore
    {
        private readonly Dictionary<TrackId, List<TagName>> _trackTags = new();

        public IEnumerable<KeyValuePair<TrackId, List<TagName>>> Entries => _trackTags;

        public TagName ResolveCanonicalTagName(TagName tag)
        {
            if (tag.IsEmpty)
            {
                return default;
            }

            foreach (List<TagName> tags in _trackTags.Values)
            {
                foreach (TagName existing in tags)
                {
                    if (existing == tag)
                    {
                        return existing;
                    }
                }
            }

            return tag;
        }

        public TagName[] GetTags(TrackId trackId)
        {
            if (trackId.Value == Guid.Empty)
            {
                return Array.Empty<TagName>();
            }

            if (_trackTags.TryGetValue(trackId, out List<TagName>? tags) && tags.Count > 0)
            {
                return tags.ToArray();
            }

            return Array.Empty<TagName>();
        }

        public ReadOnlyDictionary<TrackId, IReadOnlyList<TagName>> ToReadOnlySnapshot()
        {
            var snapshot = new Dictionary<TrackId, IReadOnlyList<TagName>>(_trackTags.Count);
            foreach (KeyValuePair<TrackId, List<TagName>> entry in _trackTags)
            {
                if (entry.Value.Count > 0)
                {
                    snapshot[entry.Key] = entry.Value.ToArray();
                }
            }

            return new ReadOnlyDictionary<TrackId, IReadOnlyList<TagName>>(snapshot);
        }

        public bool AddTag(TrackId trackId, TagName tag)
        {
            if (trackId.Value == Guid.Empty || tag.IsEmpty)
            {
                return false;
            }

            if (!_trackTags.TryGetValue(trackId, out List<TagName>? tags))
            {
                tags = new List<TagName>();
                _trackTags[trackId] = tags;
            }

            if (tags.Contains(tag))
            {
                return false;
            }

            tags.Add(tag);
            return true;
        }

        public int AddTagToTracks(IEnumerable<TrackId> trackIds, TagName tag)
        {
            if (tag.IsEmpty)
            {
                return 0;
            }

            TagName canonicalTag = ResolveCanonicalTagName(tag);
            int addedCount = 0;
            foreach (TrackId trackId in trackIds.Where(id => id.Value != Guid.Empty).Distinct())
            {
                if (AddTag(trackId, canonicalTag))
                {
                    addedCount++;
                }
            }

            return addedCount;
        }

        public bool RemoveTag(TrackId trackId, TagName tag)
        {
            if (trackId.Value == Guid.Empty || tag.IsEmpty)
            {
                return false;
            }

            if (!_trackTags.TryGetValue(trackId, out List<TagName>? tags))
            {
                return false;
            }

            if (!tags.Remove(tag))
            {
                return false;
            }

            if (tags.Count == 0)
            {
                _trackTags.Remove(trackId);
            }

            return true;
        }

        public int RemoveTagFromTracks(IEnumerable<TrackId> trackIds, TagName tag)
        {
            if (tag.IsEmpty)
            {
                return 0;
            }

            int removedCount = 0;
            foreach (TrackId trackId in trackIds.Where(id => id.Value != Guid.Empty).Distinct())
            {
                if (RemoveTag(trackId, tag))
                {
                    removedCount++;
                }
            }

            return removedCount;
        }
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

    private TrackTagStore EnsureLoadedLocked()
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
    public Task<IReadOnlyList<TagName>> GetTagsByTrackIdAsync(
        TrackId trackId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (trackId.Value == Guid.Empty)
        {
            return Task.FromResult<IReadOnlyList<TagName>>(Array.Empty<TagName>());
        }

        lock (_syncLock)
        {
            TrackTagStore store = EnsureLoadedLocked();
            return Task.FromResult<IReadOnlyList<TagName>>(store.GetTags(trackId));
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>>> GetAllTagAssignmentsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_syncLock)
        {
            TrackTagStore store = EnsureLoadedLocked();
            return Task.FromResult<IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>>>(store.ToReadOnlySnapshot());
        }
    }

    /// <inheritdoc />
    public Task<bool> AddTagAsync(
        TrackId trackId,
        TagName tag,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (trackId.Value == Guid.Empty || tag.IsEmpty)
        {
            return Task.FromResult(false);
        }

        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            TrackTagStore store = ReadStoreFromFile(filePath);
            TagName canonicalTag = store.ResolveCanonicalTagName(tag);
            bool added = store.AddTag(trackId, canonicalTag);
            if (added)
            {
                WriteStoreLocked(filePath, store);
            }
            else
            {
                UpdateCacheMetadataLocked(filePath, store);
            }

            return Task.FromResult(added);
        }
    }

    /// <inheritdoc />
    public Task<int> AddTagToTracksAsync(
        IEnumerable<TrackId> trackIds,
        TagName tag,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trackIds);
        cancellationToken.ThrowIfCancellationRequested();

        if (tag.IsEmpty)
        {
            return Task.FromResult(0);
        }

        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            TrackTagStore store = ReadStoreFromFile(filePath);
            int addedCount = store.AddTagToTracks(trackIds, tag);
            if (addedCount > 0)
            {
                WriteStoreLocked(filePath, store);
            }
            else
            {
                UpdateCacheMetadataLocked(filePath, store);
            }

            return Task.FromResult(addedCount);
        }
    }

    /// <inheritdoc />
    public Task<bool> RemoveTagAsync(
        TrackId trackId,
        TagName tag,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (trackId.Value == Guid.Empty || tag.IsEmpty)
        {
            return Task.FromResult(false);
        }

        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            TrackTagStore store = ReadStoreFromFile(filePath);
            bool removed = store.RemoveTag(trackId, tag);
            if (removed)
            {
                WriteStoreLocked(filePath, store);
            }
            else
            {
                UpdateCacheMetadataLocked(filePath, store);
            }

            return Task.FromResult(removed);
        }
    }

    /// <inheritdoc />
    public Task<int> RemoveTagFromTracksAsync(
        IEnumerable<TrackId> trackIds,
        TagName tag,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trackIds);
        cancellationToken.ThrowIfCancellationRequested();

        if (tag.IsEmpty)
        {
            return Task.FromResult(0);
        }

        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            TrackTagStore store = ReadStoreFromFile(filePath);
            int removedCount = store.RemoveTagFromTracks(trackIds, tag);
            if (removedCount > 0)
            {
                WriteStoreLocked(filePath, store);
            }
            else
            {
                UpdateCacheMetadataLocked(filePath, store);
            }

            return Task.FromResult(removedCount);
        }
    }

    private void UpdateCacheMetadataLocked(string filePath, TrackTagStore store)
    {
        _cachedStore = store;
        _lastLoadedFilePath = filePath;
        _lastLoadedMetadata = _fileLockHelper.GetFileMetadata(filePath);
        _isLoaded = true;
    }

    private static TrackTagStore ReadStoreFromFile(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return new TrackTagStore();
        }

        try
        {
            string json = File.ReadAllText(filePath);
            TrackTagsFileDto? dto = JsonSerializer.Deserialize<TrackTagsFileDto>(json);
            if (dto == null)
            {
                return new TrackTagStore();
            }

            var store = new TrackTagStore();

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
                        if (TagName.TryParse(rawTag, out TagName parsedTag))
                        {
                            store.AddTag(trackId, parsedTag);
                        }
                    }
                }
            }

            return store;
        }
        catch (Exception ex) when (ex is JsonException or OverflowException)
        {
            return new TrackTagStore();
        }
    }

    private void WriteStoreLocked(string filePath, TrackTagStore store)
    {
        var dtoTrackTags = new Dictionary<string, List<string?>?>(StringComparer.OrdinalIgnoreCase);
        var normalizedSnapshot = new TrackTagStore();

        foreach (KeyValuePair<TrackId, List<TagName>> entry in store.Entries)
        {
            if (entry.Key.Value == Guid.Empty || entry.Value.Count == 0)
            {
                continue;
            }

            var cleaned = new List<string?>();
            foreach (TagName tag in entry.Value)
            {
                if (!tag.IsEmpty && normalizedSnapshot.AddTag(entry.Key, tag))
                {
                    cleaned.Add(tag.Value);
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
