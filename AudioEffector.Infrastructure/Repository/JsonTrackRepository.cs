using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Infrastructure.Repository;

/// <summary>
/// 楽曲情報をローカルJSONファイルおよびメモリキャッシュで管理するリポジトリ具象クラス。
/// スキャンキャッシュ差分検知用のファイル最終更新日時メタデータ（<see cref="ITrackScanCacheStore"/>）も同一ストア内で分離管理します。
/// </summary>
public class JsonTrackRepository : ITrackRepository, IAtomicTrackSyncStore, IDisposable
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };
    private readonly Func<string> _filePathResolver;
    private readonly IJsonFileLockHelper _fileLockHelper;
    private readonly Dictionary<TrackId, Track> _tracks = new();
    private readonly Dictionary<TrackId, DateTime> _trackLastWriteTimesUtc = new();
    private readonly Dictionary<TrackId, DateTime> _pendingLastWriteTimesUtc = new();
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private string? _lastLoadedFilePath;
    private FileMetadataSnapshot _lastLoadedMetadata = FileMetadataSnapshot.Missing;
    private bool _isLoaded;
    private bool _disposed;

    /// <summary>
    /// 指定されたJSONファイルパスでJsonTrackRepositoryを初期化します
    /// </summary>
    /// <param name="filePath">JSONファイル保存先パス（未指定時はAppData内のtracks.json）</param>
    /// <param name="fileLockHelper">プロセス間ファイルロックおよび原子的書き込みヘルパー（未指定時は既定実装）</param>
    public JsonTrackRepository(string? filePath = null, IJsonFileLockHelper? fileLockHelper = null)
    {
        _fileLockHelper = fileLockHelper ?? JsonFileLockHelper.Default;

        string resolvedFilePath;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string appDir = Path.Combine(appData, "AudioEffector");
            Directory.CreateDirectory(appDir);
            resolvedFilePath = Path.Combine(appDir, "tracks.json");
        }
        else
        {
            resolvedFilePath = filePath;
        }

        _filePathResolver = () => resolvedFilePath;
    }

    /// <summary>
    /// データディレクトリプロバイダを指定してJsonTrackRepositoryを初期化します（保存先変更へ動的追従）
    /// </summary>
    /// <param name="dataDirectoryProvider">データディレクトリ解決プロバイダ</param>
    /// <param name="fileLockHelper">プロセス間ファイルロックおよび原子的書き込みヘルパー（未指定時は既定実装）</param>
    public JsonTrackRepository(IDataDirectoryProvider dataDirectoryProvider, IJsonFileLockHelper? fileLockHelper = null)
    {
        ArgumentNullException.ThrowIfNull(dataDirectoryProvider);
        _fileLockHelper = fileLockHelper ?? JsonFileLockHelper.Default;
        _filePathResolver = () => dataDirectoryProvider.GetFilePath("tracks.json");
    }

    private bool IsCacheFresh(string filePath, FileMetadataSnapshot currentMetadata) =>
        _isLoaded
        && string.Equals(_lastLoadedFilePath, filePath, StringComparison.OrdinalIgnoreCase)
        && currentMetadata == _lastLoadedMetadata;

    private async Task EnsureLoadedAsync(string filePath, CancellationToken cancellationToken)
    {
        FileMetadataSnapshot currentMetadata = _fileLockHelper.GetFileMetadata(filePath);
        if (IsCacheFresh(filePath, currentMetadata))
        {
            return;
        }

        using IDisposable fileLock = await _fileLockHelper
            .AcquireLockAsync(filePath, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        await ReloadFromDiskCoreAsync(filePath, forceReload: false, cancellationToken).ConfigureAwait(false);
    }

    private async Task ReloadFromDiskCoreAsync(string filePath, bool forceReload, CancellationToken cancellationToken)
    {
        if (_lastLoadedFilePath is not null
            && !string.Equals(_lastLoadedFilePath, filePath, StringComparison.OrdinalIgnoreCase))
        {
            _pendingLastWriteTimesUtc.Clear();
        }

        FileMetadataSnapshot currentMetadata = _fileLockHelper.GetFileMetadata(filePath);
        if (!forceReload && IsCacheFresh(filePath, currentMetadata))
        {
            return;
        }

        if (!forceReload && !currentMetadata.Exists)
        {
            _tracks.Clear();
            _trackLastWriteTimesUtc.Clear();
            _lastLoadedFilePath = filePath;
            _lastLoadedMetadata = FileMetadataSnapshot.Missing;
            _isLoaded = true;
            return;
        }

        try
        {
            string json = await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
            var dtos = JsonSerializer.Deserialize<List<TrackDto>>(json) ?? throw new JsonException();
            var tracks = new List<Track>(dtos.Count);
            var loadedLastWriteTimesUtc = new Dictionary<TrackId, DateTime>(dtos.Count);
            var parsedAlbumIds = new List<AlbumId?>(dtos.Count);
            var validAlbumIdsByKey = new Dictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId>();
            bool needsMigrationPersist = false;
            foreach (var dto in dtos)
            {
                var parsedAlbumId = TrackDto.TryParseAlbumId(dto.AlbumId);
                parsedAlbumIds.Add(parsedAlbumId);
                if (!parsedAlbumId.HasValue)
                {
                    needsMigrationPersist = true;
                }

                var track = dto.ToEntity(parsedAlbumId);
                tracks.Add(track);

                DateTime? lastWriteUtc = TrackDto.TryCreateUtcDateTime(dto.FileLastWriteTimeUtcTicks);
                if (lastWriteUtc.HasValue)
                {
                    loadedLastWriteTimesUtc[track.Id] = lastWriteUtc.Value;
                }

                if (parsedAlbumId.HasValue)
                {
                    string artistKey = !string.IsNullOrWhiteSpace(track.AlbumArtist) ? track.AlbumArtist : track.Artist;
                    validAlbumIdsByKey.TryAdd(AlbumGroupingResolver.CreateGroupKey(track.Album, artistKey), parsedAlbumId.Value);
                }
            }

            AlbumGroupingResolver.ResolveAndApply(tracks, validAlbumIdsByKey);

            if (!needsMigrationPersist)
            {
                for (int i = 0; i < tracks.Count; i++)
                {
                    if (!parsedAlbumIds[i].HasValue || tracks[i].AlbumId != parsedAlbumIds[i]!.Value)
                    {
                        needsMigrationPersist = true;
                        break;
                    }
                }
            }

            if (needsMigrationPersist && tracks.Count > 0)
            {
                try
                {
                    var migratedDtos = tracks
                        .Select(t => TrackDto.FromEntity(
                            t,
                            loadedLastWriteTimesUtc.TryGetValue(t.Id, out DateTime writeUtc) ? writeUtc : null))
                        .ToList();
                    string migratedJson = JsonSerializer.Serialize(migratedDtos, _jsonOptions);
                    await _fileLockHelper.WriteAllTextAtomicAsync(filePath, migratedJson, cancellationToken).ConfigureAwait(false);
                    currentMetadata = _fileLockHelper.GetFileMetadata(filePath);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // 読み取り専用環境等で書き戻せない場合でもメモリ上の復元結果は維持する
                }
            }

            _tracks.Clear();
            _trackLastWriteTimesUtc.Clear();
            foreach (var track in tracks)
            {
                _tracks[track.Id] = track;
                if (loadedLastWriteTimesUtc.TryGetValue(track.Id, out DateTime writeUtc))
                {
                    _trackLastWriteTimesUtc[track.Id] = writeUtc;
                }
            }
        }
        catch (FileNotFoundException)
        {
            _tracks.Clear();
            _trackLastWriteTimesUtc.Clear();
            currentMetadata = FileMetadataSnapshot.Missing;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch when (!forceReload)
        {
            // 読み込みエラー時は空のまま開始
            _tracks.Clear();
            _trackLastWriteTimesUtc.Clear();
        }

        _lastLoadedFilePath = filePath;
        _lastLoadedMetadata = currentMetadata;
        _isLoaded = true;
    }

    private Dictionary<TrackId, DateTime> BuildCandidateLastWriteTimes(Dictionary<TrackId, Track> candidateTracks)
    {
        var result = new Dictionary<TrackId, DateTime>(candidateTracks.Count);
        foreach (TrackId trackId in candidateTracks.Keys)
        {
            if (_pendingLastWriteTimesUtc.TryGetValue(trackId, out DateTime pendingUtc))
            {
                result[trackId] = pendingUtc;
            }
            else if (_trackLastWriteTimesUtc.TryGetValue(trackId, out DateTime existingUtc))
            {
                result[trackId] = existingUtc;
            }
        }

        return result;
    }

    private async Task SaveCandidateTracksCoreAsync(
        string filePath,
        Dictionary<TrackId, Track> candidateTracks,
        Dictionary<TrackId, DateTime> candidateLastWriteTimesUtc,
        CancellationToken cancellationToken)
    {
        var candidateList = candidateTracks.Values.ToList();
        AlbumGroupingResolver.ResolveAndApply(candidateList);
        var dtos = candidateList
            .Select(t => TrackDto.FromEntity(
                t,
                candidateLastWriteTimesUtc.TryGetValue(t.Id, out DateTime writeUtc) ? writeUtc : null))
            .ToList();
        string json = JsonSerializer.Serialize(dtos, _jsonOptions);

        await _fileLockHelper.WriteAllTextAtomicAsync(filePath, json, cancellationToken).ConfigureAwait(false);

        // 原子的なファイル置換が成功した後にのみ、呼び出し元の可変インスタンスから独立したスナップショットでキャッシュを更新する
        _tracks.Clear();
        _trackLastWriteTimesUtc.Clear();
        foreach (var dto in dtos)
        {
            var snapshot = dto.ToEntity();
            _tracks[snapshot.Id] = snapshot;
            DateTime? writeUtc = TrackDto.TryCreateUtcDateTime(dto.FileLastWriteTimeUtcTicks);
            if (writeUtc.HasValue)
            {
                _trackLastWriteTimesUtc[snapshot.Id] = writeUtc.Value;
            }

            _pendingLastWriteTimesUtc.Remove(snapshot.Id);
        }

        _lastLoadedFilePath = filePath;
        _lastLoadedMetadata = _fileLockHelper.GetFileMetadata(filePath);
        _isLoaded = true;
    }

    private static bool AreTrackSnapshotsEquivalent(
        Dictionary<TrackId, Track> existing,
        Dictionary<TrackId, Track> candidate,
        Dictionary<TrackId, DateTime> existingLastWriteTimesUtc,
        Dictionary<TrackId, DateTime> candidateLastWriteTimesUtc)
    {
        if (existing.Count != candidate.Count)
        {
            return false;
        }

        foreach (var (id, cand) in candidate)
        {
            if (!existing.TryGetValue(id, out var orig))
            {
                return false;
            }

            long? origWriteTicks = existingLastWriteTimesUtc.TryGetValue(id, out DateTime origWriteUtc)
                ? origWriteUtc.ToUniversalTime().Ticks
                : null;
            long? candWriteTicks = candidateLastWriteTimesUtc.TryGetValue(id, out DateTime candWriteUtc)
                ? candWriteUtc.ToUniversalTime().Ticks
                : null;

            if (orig.AlbumId != cand.AlbumId
                || !string.Equals(orig.FilePath.Value, cand.FilePath.Value, StringComparison.Ordinal)
                || !string.Equals(orig.Title, cand.Title, StringComparison.Ordinal)
                || !string.Equals(orig.Artist, cand.Artist, StringComparison.Ordinal)
                || !string.Equals(orig.AlbumArtist, cand.AlbumArtist, StringComparison.Ordinal)
                || !string.Equals(orig.Album, cand.Album, StringComparison.Ordinal)
                || orig.Duration.Ticks != cand.Duration.Ticks
                || orig.Year != cand.Year
                || orig.TrackNumber != cand.TrackNumber
                || orig.Bitrate != cand.Bitrate
                || orig.SampleRate != cand.SampleRate
                || orig.BitsPerSample != cand.BitsPerSample
                || !string.Equals(orig.Format, cand.Format, StringComparison.Ordinal)
                || !string.Equals(orig.Genre, cand.Genre, StringComparison.Ordinal)
                || orig.IsFavorite != cand.IsFavorite
                || orig.IsLossless != cand.IsLossless
                || orig.IsHiRes != cand.IsHiRes
                || origWriteTicks != candWriteTicks
                || orig.FileSizeBytes != cand.FileSizeBytes
                || orig.ContentHash != cand.ContentHash
                || orig.IsAvailable != cand.IsAvailable)
            {
                return false;
            }
        }

        return true;
    }

    private static Track CloneTrack(Track source) => new(
        id: source.Id,
        filePath: source.FilePath,
        title: source.Title,
        artist: source.Artist,
        album: source.Album,
        duration: source.Duration,
        year: source.Year,
        trackNumber: source.TrackNumber,
        bitrate: source.Bitrate,
        sampleRate: source.SampleRate,
        bitsPerSample: source.BitsPerSample,
        format: source.Format,
        genre: source.Genre,
        isFavorite: source.IsFavorite,
        isLossless: source.IsLossless,
        isHiRes: source.IsHiRes,
        albumId: source.AlbumId,
        albumArtist: source.AlbumArtist,
        fileSizeBytes: source.FileSizeBytes,
        contentHash: source.ContentHash,
        isAvailable: source.IsAvailable);

    /// <summary>
    /// 指定されたIDのトラックを取得します
    /// </summary>
    /// <param name="id">トラックID</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>トラックエンティティ（存在しない場合はnull）</returns>
    public async Task<Track?> GetByIdAsync(TrackId id, CancellationToken cancellationToken = default)
    {
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            await EnsureLoadedAsync(filePath, cancellationToken).ConfigureAwait(false);
            return _tracks.TryGetValue(id, out var track) ? CloneTrack(track) : null;
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// 指定されたファイルパスのトラックを取得します
    /// </summary>
    /// <param name="filePath">音声ファイルパス</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>トラックエンティティ（存在しない場合はnull）</returns>
    public async Task<Track?> GetByPathAsync(AudioPath filePath, CancellationToken cancellationToken = default)
    {
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string targetFilePath = _filePathResolver();
            await EnsureLoadedAsync(targetFilePath, cancellationToken).ConfigureAwait(false);
            var matched = _tracks.Values.FirstOrDefault(t =>
                    t.IsAvailable && string.Equals(t.FilePath.Value, filePath.Value, StringComparison.OrdinalIgnoreCase))
                ?? _tracks.Values.FirstOrDefault(t =>
                    string.Equals(t.FilePath.Value, filePath.Value, StringComparison.OrdinalIgnoreCase));
            return matched is not null ? CloneTrack(matched) : null;
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// 登録されているすべてのトラック（オフライン含む全件）を取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>全トラックのリスト</returns>
    public async Task<IReadOnlyList<Track>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            await EnsureLoadedAsync(filePath, cancellationToken).ConfigureAwait(false);
            return _tracks.Values.Select(CloneTrack).ToList();
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// 現在ライブラリ上に実在する利用可能なトラックのみを取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>利用可能なトラックのリスト</returns>
    public async Task<IReadOnlyList<Track>> GetAvailableAsync(CancellationToken cancellationToken = default)
    {
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            await EnsureLoadedAsync(filePath, cancellationToken).ConfigureAwait(false);
            return _tracks.Values.Where(t => t.IsAvailable).Select(CloneTrack).ToList();
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// 永続化ファイルの整合性を検証したうえで登録トラック件数（オフライン含む全件）を取得します。
    /// ファイル未作成時は正常な空ライブラリとして 0 を返し、JSON 破損や読み込み異常時は例外を伝播させます。
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>登録されているトラック件数</returns>
    public async Task<int> GetVerifiedCountAsync(CancellationToken cancellationToken = default)
    {
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = await _fileLockHelper
                .AcquireLockAsync(filePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            await ReloadFromDiskCoreAsync(filePath, forceReload: true, cancellationToken).ConfigureAwait(false);
            return _tracks.Count;
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// 永続化ファイルの整合性を検証したうえで現在利用可能なトラック件数を取得します。
    /// ファイル未作成時は正常な空ライブラリとして 0 を返し、JSON 破損や読み込み異常時は例外を伝播させます。
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>現在利用可能なトラック件数</returns>
    public async Task<int> GetVerifiedAvailableCountAsync(CancellationToken cancellationToken = default)
    {
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = await _fileLockHelper
                .AcquireLockAsync(filePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            await ReloadFromDiskCoreAsync(filePath, forceReload: true, cancellationToken).ConfigureAwait(false);
            return _tracks.Values.Count(t => t.IsAvailable);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// キーワードで利用可能なトラックを検索します
    /// </summary>
    /// <param name="keyword">検索キーワード</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>一致したトラックのリスト</returns>
    public async Task<IReadOnlyList<Track>> SearchAsync(string keyword, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return await GetAvailableAsync(cancellationToken).ConfigureAwait(false);
        }

        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            await EnsureLoadedAsync(filePath, cancellationToken).ConfigureAwait(false);
            return _tracks.Values
                .Where(t => t.IsAvailable &&
                           (t.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                            t.Artist.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                            t.Album.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
                .Select(CloneTrack)
                .ToList();
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// トラックを保存または更新します
    /// </summary>
    /// <param name="track">保存対象のトラック</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task SaveAsync(Track track, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(track);

        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = await _fileLockHelper
                .AcquireLockAsync(filePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            await ReloadFromDiskCoreAsync(filePath, forceReload: true, cancellationToken).ConfigureAwait(false);
            var candidateTracks = new Dictionary<TrackId, Track>(_tracks)
            {
                [track.Id] = track,
            };
            await SaveCandidateTracksCoreAsync(
                filePath,
                candidateTracks,
                BuildCandidateLastWriteTimes(candidateTracks),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// 複数のトラックを一括で保存または更新します
    /// </summary>
    /// <param name="tracks">保存対象のトラックコレクション</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task SaveRangeAsync(IEnumerable<Track> tracks, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tracks);

        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = await _fileLockHelper
                .AcquireLockAsync(filePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            await ReloadFromDiskCoreAsync(filePath, forceReload: true, cancellationToken).ConfigureAwait(false);
            var candidateTracks = new Dictionary<TrackId, Track>(_tracks);
            foreach (var track in tracks)
            {
                candidateTracks[track.Id] = track;
            }

            await SaveCandidateTracksCoreAsync(
                filePath,
                candidateTracks,
                BuildCandidateLastWriteTimes(candidateTracks),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// 指定されたトラック群を既存レコードへ差分マージ（追加・更新）します。含まれない既存トラックは削除せず保持します
    /// </summary>
    /// <param name="tracks">追加または更新するトラックコレクション</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task UpsertRangeAsync(IEnumerable<Track> tracks, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tracks);

        var trackList = tracks.Where(t => t != null).ToList();
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = await _fileLockHelper
                .AcquireLockAsync(filePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            await ReloadFromDiskCoreAsync(filePath, forceReload: true, cancellationToken).ConfigureAwait(false);

            var candidateTracks = new Dictionary<TrackId, Track>(_tracks.Count + trackList.Count);
            foreach (var kvp in _tracks)
            {
                candidateTracks[kvp.Key] = CloneTrack(kvp.Value);
            }

            foreach (var track in trackList)
            {
                candidateTracks[track.Id] = CloneTrack(track);
            }

            var candidateLastWriteTimes = BuildCandidateLastWriteTimes(candidateTracks);
            FileMetadataSnapshot currentMetadata = _fileLockHelper.GetFileMetadata(filePath);
            if (currentMetadata.Exists
                && IsCacheFresh(filePath, currentMetadata)
                && AreTrackSnapshotsEquivalent(_tracks, candidateTracks, _trackLastWriteTimesUtc, candidateLastWriteTimes))
            {
                return;
            }

            await SaveCandidateTracksCoreAsync(filePath, candidateTracks, candidateLastWriteTimes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// スキャン結果の利用可能トラック一覧をリポジトリへ同期します。
    /// 一覧に含まれるトラックは利用可能（IsAvailable = true）として追加・更新し、
    /// 一覧に含まれない既存トラックは物理削除せず利用不可（IsAvailable = false）として保持します
    /// </summary>
    /// <param name="availableTracks">現在利用可能な確定済みトラックコレクション</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task SyncAvailabilityAsync(IEnumerable<Track> availableTracks, CancellationToken cancellationToken = default)
        => SyncAvailabilityCoreAsync(availableTracks, overrideLastWriteTimesUtc: null, cancellationToken);

    /// <summary>
    /// 利用可能トラック一覧とファイル最終更新日時（UTC）マップを単一の原子的操作で同期します。
    /// 差分がない場合は不要な再シリアライズおよび原子的ファイル書き込みをスキップします。
    /// </summary>
    /// <param name="availableTracks">現在利用可能な確定済みトラックコレクション</param>
    /// <param name="lastWriteTimesUtc">トラックIDごとの最終更新日時（UTC）マップ</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public Task SyncAvailabilityWithLastWriteTimesUtcAsync(
        IEnumerable<Track> availableTracks,
        IReadOnlyDictionary<TrackId, DateTime> lastWriteTimesUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lastWriteTimesUtc);
        return SyncAvailabilityCoreAsync(availableTracks, lastWriteTimesUtc, cancellationToken);
    }

    private async Task SyncAvailabilityCoreAsync(
        IEnumerable<Track> availableTracks,
        IReadOnlyDictionary<TrackId, DateTime>? overrideLastWriteTimesUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(availableTracks);

        var availableList = availableTracks.Where(t => t != null).ToList();
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = await _fileLockHelper
                .AcquireLockAsync(filePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            await ReloadFromDiskCoreAsync(filePath, forceReload: true, cancellationToken).ConfigureAwait(false);

            var candidateTracks = new Dictionary<TrackId, Track>(_tracks.Count + availableList.Count);
            foreach (var kvp in _tracks)
            {
                var offlineClone = CloneTrack(kvp.Value);
                offlineClone.MarkUnavailable();
                candidateTracks[kvp.Key] = offlineClone;
            }

            foreach (var track in availableList)
            {
                var availableClone = CloneTrack(track);
                availableClone.MarkAvailable();
                candidateTracks[track.Id] = availableClone;
            }

            var candidateLastWriteTimes = BuildCandidateLastWriteTimes(candidateTracks);
            if (overrideLastWriteTimesUtc is not null)
            {
                foreach (var (trackId, writeUtc) in overrideLastWriteTimesUtc)
                {
                    if (candidateTracks.ContainsKey(trackId))
                    {
                        candidateLastWriteTimes[trackId] = writeUtc.ToUniversalTime();
                    }
                }
            }

            FileMetadataSnapshot currentMetadata = _fileLockHelper.GetFileMetadata(filePath);
            if (currentMetadata.Exists
                && IsCacheFresh(filePath, currentMetadata)
                && AreTrackSnapshotsEquivalent(_tracks, candidateTracks, _trackLastWriteTimesUtc, candidateLastWriteTimes))
            {
                return;
            }

            await SaveCandidateTracksCoreAsync(filePath, candidateTracks, candidateLastWriteTimes, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// 指定されたIDのトラックを削除します
    /// </summary>
    /// <param name="id">削除対象のトラックID</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task DeleteAsync(TrackId id, CancellationToken cancellationToken = default)
    {
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            using IDisposable fileLock = await _fileLockHelper
                .AcquireLockAsync(filePath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            await ReloadFromDiskCoreAsync(filePath, forceReload: true, cancellationToken).ConfigureAwait(false);
            if (_tracks.ContainsKey(id))
            {
                var candidateTracks = new Dictionary<TrackId, Track>(_tracks);
                candidateTracks.Remove(id);
                _pendingLastWriteTimesUtc.Remove(id);
                await SaveCandidateTracksCoreAsync(
                    filePath,
                    candidateTracks,
                    BuildCandidateLastWriteTimes(candidateTracks),
                    cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// 永続化されている全トラックのファイル最終更新日時（UTC）マップを取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>トラックIDをキーとする最終更新日時（UTC）の読み取り専用マップ</returns>
    public async Task<IReadOnlyDictionary<TrackId, DateTime>> GetFileLastWriteTimesUtcAsync(
        CancellationToken cancellationToken = default)
    {
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string filePath = _filePathResolver();
            await EnsureLoadedAsync(filePath, cancellationToken).ConfigureAwait(false);
            return new Dictionary<TrackId, DateTime>(_trackLastWriteTimesUtc);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <summary>
    /// 指定されたトラックIDのファイル最終更新日時（UTC）をキャッシュメタデータとして保存します
    /// </summary>
    /// <param name="lastWriteTimesUtc">トラックIDごとの最終更新日時（UTC）マップ</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期タスク</returns>
    public async Task SaveFileLastWriteTimesUtcAsync(
        IReadOnlyDictionary<TrackId, DateTime> lastWriteTimesUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lastWriteTimesUtc);
        if (lastWriteTimesUtc.Count == 0)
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

            await ReloadFromDiskCoreAsync(filePath, forceReload: true, cancellationToken).ConfigureAwait(false);

            var candidateLastWriteTimes = new Dictionary<TrackId, DateTime>(_trackLastWriteTimesUtc);
            bool existingChanged = false;
            foreach (var (trackId, writeUtc) in lastWriteTimesUtc)
            {
                DateTime utc = writeUtc.ToUniversalTime();
                if (_tracks.ContainsKey(trackId))
                {
                    if (!candidateLastWriteTimes.TryGetValue(trackId, out DateTime currentUtc)
                        || currentUtc.ToUniversalTime().Ticks != utc.Ticks)
                    {
                        candidateLastWriteTimes[trackId] = utc;
                        existingChanged = true;
                    }
                }
                else
                {
                    _pendingLastWriteTimesUtc[trackId] = utc;
                }
            }

            if (!existingChanged || _tracks.Count == 0)
            {
                return;
            }

            var candidateTracks = new Dictionary<TrackId, Track>(_tracks.Count);
            foreach (var kvp in _tracks)
            {
                candidateTracks[kvp.Key] = CloneTrack(kvp.Value);
            }

            await SaveCandidateTracksCoreAsync(filePath, candidateTracks, candidateLastWriteTimes, cancellationToken).ConfigureAwait(false);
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

    private sealed class TrackDto
    {
        public Guid Id { get; set; }
        [JsonConverter(typeof(LenientAlbumIdJsonConverter))]
        public string? AlbumId { get; set; }
        public string FilePath { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string? AlbumArtist { get; set; }
        public string Album { get; set; } = string.Empty;
        public long DurationTicks { get; set; }
        public uint Year { get; set; }
        public uint TrackNumber { get; set; }
        public int Bitrate { get; set; }
        public int SampleRate { get; set; }
        public int BitsPerSample { get; set; }
        public string Format { get; set; } = string.Empty;
        public string Genre { get; set; } = string.Empty;
        public bool IsFavorite { get; set; }
        public bool IsLossless { get; set; }
        public bool IsHiRes { get; set; }
        [JsonConverter(typeof(LenientNullableInt64JsonConverter))]
        public long? FileLastWriteTimeUtcTicks { get; set; }
        [JsonConverter(typeof(LenientNullableInt64JsonConverter))]
        public long? FileSizeBytes { get; set; }
        public string? ContentHash { get; set; }
        public bool IsAvailable { get; set; } = true;

        public static TrackDto FromEntity(Track track, DateTime? fileLastWriteTimeUtc = null) => new()
        {
            Id = track.Id.Value,
            AlbumId = track.AlbumId.ToString(),
            FilePath = track.FilePath.Value,
            Title = track.Title,
            Artist = track.Artist,
            AlbumArtist = track.AlbumArtist,
            Album = track.Album,
            DurationTicks = track.Duration.Ticks,
            Year = track.Year,
            TrackNumber = track.TrackNumber,
            Bitrate = track.Bitrate,
            SampleRate = track.SampleRate,
            BitsPerSample = track.BitsPerSample,
            Format = track.Format,
            Genre = track.Genre,
            IsFavorite = track.IsFavorite,
            IsLossless = track.IsLossless,
            IsHiRes = track.IsHiRes,
            FileLastWriteTimeUtcTicks = fileLastWriteTimeUtc?.ToUniversalTime().Ticks,
            FileSizeBytes = track.FileSizeBytes,
            ContentHash = track.ContentHash?.Value,
            IsAvailable = track.IsAvailable
        };

        public Track ToEntity(AlbumId? parsedAlbumId = null) => new(
            id: TrackId.From(Id),
            filePath: AudioPath.FromNullable(FilePath),
            title: Title,
            artist: Artist,
            album: Album,
            duration: TimeSpan.FromTicks(DurationTicks),
            year: Year,
            trackNumber: TrackNumber,
            bitrate: Bitrate,
            sampleRate: SampleRate,
            bitsPerSample: BitsPerSample,
            format: Format,
            genre: Genre,
            isFavorite: IsFavorite,
            isLossless: IsLossless,
            isHiRes: IsHiRes,
            albumId: parsedAlbumId ?? TryParseAlbumId(AlbumId),
            albumArtist: AlbumArtist ?? string.Empty,
            fileSizeBytes: FileSizeBytes >= 0 ? FileSizeBytes : null,
            contentHash: AudioContentHash.TryParse(ContentHash),
            isAvailable: IsAvailable);

        public static DateTime? TryCreateUtcDateTime(long? ticks)
        {
            if (ticks.HasValue && ticks.Value >= DateTime.MinValue.Ticks && ticks.Value <= DateTime.MaxValue.Ticks)
            {
                return new DateTime(ticks.Value, DateTimeKind.Utc);
            }

            return null;
        }

        public static AlbumId? TryParseAlbumId(string? value)
        {
            if (Guid.TryParse(value, out var guid) && guid != Guid.Empty)
            {
                return Domain.ValueObjects.AlbumId.From(guid);
            }

            return null;
        }
    }

    private sealed class LenientAlbumIdJsonConverter : JsonConverter<string?>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                return reader.GetString();
            }

            if (reader.TokenType == JsonTokenType.Null)
            {
                return null;
            }

            // 数値・真偽値・オブジェクト・配列などの不正型はその項目のみ読み飛ばして自動補完へフォールバックする
            reader.Skip();
            return null;
        }

        public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
                return;
            }

            writer.WriteStringValue(value);
        }
    }

    private sealed class LenientNullableInt64JsonConverter : JsonConverter<long?>
    {
        public override long? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out long value))
            {
                return value;
            }

            if (reader.TokenType == JsonTokenType.Null)
            {
                return null;
            }

            // 文字列・真偽値・浮動小数・範囲外数値・オブジェクト・配列などの不正値はその項目のみ読み飛ばしてnullへフォールバックする
            reader.Skip();
            return null;
        }

        public override void Write(Utf8JsonWriter writer, long? value, JsonSerializerOptions options)
        {
            if (value.HasValue)
            {
                writer.WriteNumberValue(value.Value);
            }
            else
            {
                writer.WriteNullValue();
            }
        }
    }
}
