using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Infrastructure.Repository;

/// <summary>
/// お気に入り楽曲エントリ（<see cref="TrackId"/> および登録日時）をローカル JSON ファイル（favorites.json）およびメモリキャッシュで管理するリポジトリ具象クラス
/// </summary>
public class JsonFavoriteRepository : IFavoriteRepository, IDisposable
{
    private static readonly JsonSerializerOptions JSON_OPTIONS = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly Func<string> _filePathResolver;
    private readonly IJsonFileLockHelper _fileLockHelper;
    private readonly List<FavoriteTrackEntry> _entries = new();
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private string? _lastLoadedFilePath;
    private FileMetadataSnapshot _lastLoadedMetadata = FileMetadataSnapshot.Missing;
    private bool _isLoaded;
    private bool _disposed;

    private sealed class FavoriteTrackDto
    {
        public Guid TrackId { get; set; }
        public DateTime AddedAt { get; set; }

        public static FavoriteTrackDto FromEntity(FavoriteTrackEntry entity) => new()
        {
            TrackId = entity.TrackId.Value,
            AddedAt = entity.AddedAt
        };

        public FavoriteTrackEntry? ToEntity() =>
            TrackId == Guid.Empty
                ? null
                : new FavoriteTrackEntry(AudioEffector.Domain.ValueObjects.TrackId.From(TrackId), AddedAt);
    }

    /// <summary>
    /// 指定されたJSONファイルパスでJsonFavoriteRepositoryを初期化します
    /// </summary>
    /// <param name="filePath">JSONファイル保存先パス（未指定時はAppData内のfavorites.json）</param>
    /// <param name="fileLockHelper">プロセス間ファイルロックおよび原子的書き込みヘルパー（未指定時は既定実装）</param>
    public JsonFavoriteRepository(string? filePath = null, IJsonFileLockHelper? fileLockHelper = null)
    {
        _fileLockHelper = fileLockHelper ?? JsonFileLockHelper.Default;

        string resolvedFilePath;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string appDir = Path.Combine(appData, "AudioEffector");
            Directory.CreateDirectory(appDir);
            resolvedFilePath = Path.Combine(appDir, "favorites.json");
        }
        else
        {
            resolvedFilePath = filePath;
        }

        _filePathResolver = () => resolvedFilePath;
    }

    /// <summary>
    /// データディレクトリプロバイダを指定してJsonFavoriteRepositoryを初期化します（保存先変更へ動的追従）
    /// </summary>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ</param>
    /// <param name="fileLockHelper">プロセス間ファイルロックおよび原子的書き込みヘルパー（未指定時は既定実装）</param>
    public JsonFavoriteRepository(IDataDirectoryProvider dataDirectoryProvider, IJsonFileLockHelper? fileLockHelper = null)
    {
        ArgumentNullException.ThrowIfNull(dataDirectoryProvider);
        _fileLockHelper = fileLockHelper ?? JsonFileLockHelper.Default;
        _filePathResolver = () => dataDirectoryProvider.GetFilePath("favorites.json");
    }

    private bool IsCacheFresh(string filePath, FileMetadataSnapshot currentMetadata) =>
        _isLoaded
        && string.Equals(_lastLoadedFilePath, filePath, StringComparison.OrdinalIgnoreCase)
        && currentMetadata == _lastLoadedMetadata;

    private async Task<bool> EnsureLoadedAsync(string filePath, CancellationToken cancellationToken)
    {
        FileMetadataSnapshot currentMetadata = _fileLockHelper.GetFileMetadata(filePath);
        if (IsCacheFresh(filePath, currentMetadata))
        {
            return true;
        }

        using IDisposable fileLock = await _fileLockHelper
            .AcquireLockAsync(filePath, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        return await ReloadFromDiskCoreAsync(filePath, forceReload: false, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> ReloadFromDiskCoreAsync(string filePath, bool forceReload, CancellationToken cancellationToken)
    {
        FileMetadataSnapshot currentMetadata = _fileLockHelper.GetFileMetadata(filePath);
        if (!forceReload && IsCacheFresh(filePath, currentMetadata))
        {
            return true;
        }

        if (!currentMetadata.Exists)
        {
            _entries.Clear();
            _lastLoadedFilePath = filePath;
            _lastLoadedMetadata = FileMetadataSnapshot.Missing;
            _isLoaded = true;
            return true;
        }

        try
        {
            string json = await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
            _entries.Clear();
            if (!string.IsNullOrWhiteSpace(json))
            {
                var dtos = JsonSerializer.Deserialize<List<FavoriteTrackDto?>>(json, JSON_OPTIONS);
                if (dtos != null)
                {
                    var seen = new HashSet<TrackId>();
                    foreach (var dto in dtos)
                    {
                        var entity = dto?.ToEntity();
                        if (entity != null && seen.Add(entity.TrackId))
                        {
                            _entries.Add(entity);
                        }
                    }
                }
            }

            _lastLoadedFilePath = filePath;
            _lastLoadedMetadata = currentMetadata;
            _isLoaded = true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (JsonException) when (!forceReload)
        {
            _entries.Clear();
            _lastLoadedFilePath = filePath;
            _lastLoadedMetadata = currentMetadata;
            _isLoaded = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _isLoaded = false;
            return false;
        }

        return true;
    }

    private async Task SaveToFileCoreAsync(string filePath, CancellationToken cancellationToken)
    {
        _isLoaded = false;
        var dtos = _entries.Select(FavoriteTrackDto.FromEntity).ToList();
        string json = JsonSerializer.Serialize(dtos, JSON_OPTIONS);

        await _fileLockHelper.WriteAllTextAtomicAsync(filePath, json, cancellationToken).ConfigureAwait(false);
        _lastLoadedFilePath = filePath;
        _lastLoadedMetadata = _fileLockHelper.GetFileMetadata(filePath);
        _isLoaded = true;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<FavoriteTrackEntry>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            if (!await EnsureLoadedAsync(filePath, cancellationToken).ConfigureAwait(false))
            {
                return Array.Empty<FavoriteTrackEntry>();
            }

            return _entries.ToList();
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <inheritdoc />
    public async Task AddAsync(TrackId trackId, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (trackId.Value == Guid.Empty)
        {
            throw new ArgumentException("TrackIdに空のGUIDを指定することはできません。", nameof(trackId));
        }

        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = await _fileLockHelper
                .AcquireLockAsync(filePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (!await ReloadFromDiskCoreAsync(filePath, forceReload: true, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            if (_entries.Any(existing => existing.TrackId == trackId))
            {
                return;
            }

            _entries.Add(new FavoriteTrackEntry(trackId, DateTime.Now));
            await SaveToFileCoreAsync(filePath, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <inheritdoc />
    public async Task RemoveAsync(TrackId trackId, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (trackId.Value == Guid.Empty)
        {
            return;
        }

        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = await _fileLockHelper
                .AcquireLockAsync(filePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (!await ReloadFromDiskCoreAsync(filePath, forceReload: true, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            int removedCount = _entries.RemoveAll(entry => entry.TrackId == trackId);
            if (removedCount > 0)
            {
                await SaveToFileCoreAsync(filePath, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <inheritdoc />
    public async Task SaveAllAsync(IReadOnlyList<FavoriteTrackEntry> entries, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(entries);

        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = await _fileLockHelper
                .AcquireLockAsync(filePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            _entries.Clear();
            var seen = new HashSet<TrackId>();
            foreach (var entry in entries)
            {
                if (entry != null && seen.Add(entry.TrackId))
                {
                    _entries.Add(entry);
                }
            }

            await SaveToFileCoreAsync(filePath, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> ContainsAsync(TrackId trackId, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (trackId.Value == Guid.Empty)
        {
            return false;
        }

        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            if (!await EnsureLoadedAsync(filePath, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            return _entries.Any(entry => entry.TrackId == trackId);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// リソースを解放します
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// アンマネージドリソースおよびマネージドリソースを解放します
    /// </summary>
    /// <param name="disposing">マネージドリソースを破棄するかどうか</param>
    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            if (disposing)
            {
                _semaphore.Dispose();
            }

            _disposed = true;
        }
    }
}
