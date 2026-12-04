using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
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
        public int SchemaVersion { get; set; } = TrackTagData.CurrentSchemaVersion;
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

    /// <inheritdoc />
    public TrackTagData Load()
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
    public void Save(TrackTagData data)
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
    public TrackTagData Update(Action<TrackTagData> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        lock (_syncLock)
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = _fileLockHelper.AcquireLock(filePath);
            TrackTagData data = ReadDataFromFile(filePath);
            update(data);
            WriteDataLocked(filePath, data);
            return _cachedData.Clone();
        }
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

            var data = new TrackTagData
            {
                SchemaVersion = dto.SchemaVersion > 0 ? dto.SchemaVersion : TrackTagData.CurrentSchemaVersion,
            };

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
        var normalizedSnapshot = new TrackTagData
        {
            SchemaVersion = data.SchemaVersion > 0 ? data.SchemaVersion : TrackTagData.CurrentSchemaVersion,
        };

        foreach (KeyValuePair<TrackId, List<string>> entry in data.TrackTags)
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
            SchemaVersion = normalizedSnapshot.SchemaVersion,
            TrackTags = dtoTrackTags,
        };

        string json = JsonSerializer.Serialize(dto, JsonOptions);
        _fileLockHelper.WriteAllTextAtomic(filePath, json);

        _cachedData = normalizedSnapshot;
        _lastLoadedFilePath = filePath;
        _lastLoadedMetadata = _fileLockHelper.GetFileMetadata(filePath);
        _isLoaded = true;
    }
}
