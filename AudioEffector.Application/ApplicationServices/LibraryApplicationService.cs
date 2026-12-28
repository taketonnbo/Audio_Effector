using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Application.ApplicationServices;

/// <summary>
/// 楽曲ライブラリのフォルダスキャン、検索、アルバム集約、お気に入り管理を統括するアプリケーションサービス
/// </summary>
public class LibraryApplicationService
{
    /// <summary>
    /// ライブラリスキャン対象としてサポートする音声ファイル拡張子一覧（ドメイン層 AudioPath.SupportedExtensions へ一元化）
    /// </summary>
    public static IReadOnlySet<string> SupportedAudioExtensions => AudioPath.SupportedExtensions;

    /// <summary>
    /// ライブラリスキャン時にチャンク進捗通知を行う既定の楽曲件数
    /// </summary>
    public const int DefaultScanChunkSize = 50;

    private readonly ITrackRepository _trackRepository;
    private readonly IFavoriteRepository _favoriteRepository;
    private readonly IMetadataExtractor _metadataExtractor;
    private readonly IEventBus _eventBus;
    private readonly ITrackScanCacheStore? _trackScanCacheStore;
    private readonly IFileSystemService _fileSystemService;
    private readonly ITagRepository? _tagRepository;
    private readonly IAppLogger? _logger;

    /// <summary>
    /// LibraryApplicationServiceを初期化します
    /// </summary>
    /// <param name="trackRepository">トラックリポジトリ</param>
    /// <param name="favoriteRepository">お気に入りリポジトリ</param>
    /// <param name="metadataExtractor">メタデータ抽出器</param>
    /// <param name="eventBus">イベントバス</param>
    /// <param name="trackScanCacheStore">スキャンキャッシュ差分検知ストア（未指定時はリポジトリが実装していれば自動利用）</param>
    /// <param name="fileSystemService">ファイルシステム操作サービス（未指定時は既定実装）</param>
    /// <param name="tagRepository">カスタムタグリポジトリ（未指定時はタグハイドレーションをスキップ）</param>
    /// <param name="logger">アプリケーションロガー（任意。破損・0 バイトファイルスキップ時の警告記録に使用）</param>
    public LibraryApplicationService(
        ITrackRepository trackRepository,
        IFavoriteRepository favoriteRepository,
        IMetadataExtractor metadataExtractor,
        IEventBus eventBus,
        ITrackScanCacheStore? trackScanCacheStore = null,
        IFileSystemService? fileSystemService = null,
        ITagRepository? tagRepository = null,
        IAppLogger? logger = null)
    {
        _trackRepository = trackRepository ?? throw new ArgumentNullException(nameof(trackRepository));
        _favoriteRepository = favoriteRepository ?? throw new ArgumentNullException(nameof(favoriteRepository));
        _metadataExtractor = metadataExtractor ?? throw new ArgumentNullException(nameof(metadataExtractor));
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _trackScanCacheStore = trackScanCacheStore ?? (trackRepository as ITrackScanCacheStore);
        _fileSystemService = fileSystemService ?? DefaultFileSystemService.Instance;
        _tagRepository = tagRepository;
        _logger = logger;
    }

    /// <summary>
    /// お気に入りエントリ一覧をリポジトリから非同期で取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>お気に入りエントリの読み取り専用リスト</returns>
    internal async Task<IReadOnlyList<FavoriteTrackEntry>> GetFavoriteEntriesAsync(CancellationToken cancellationToken = default)
    {
        return await _favoriteRepository.GetAllAsync(cancellationToken).ConfigureAwait(false)
            ?? Array.Empty<FavoriteTrackEntry>();
    }

    /// <summary>
    /// お気に入りエントリと指定されたトラック一覧を <see cref="TrackId"/> 集合で突き合わせて <see cref="Track.IsFavorite"/> を反映します
    /// </summary>
    /// <param name="tracks">照合対象のトラック一覧</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>お気に入り登録順に並んだ一致トラック一覧</returns>
    internal async Task<IReadOnlyList<Track>> ReconcileFavoritesAsync(
        IReadOnlyList<Track> tracks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tracks);

        var entries = await GetFavoriteEntriesAsync(cancellationToken).ConfigureAwait(false);
        return LibraryTrackStateHelper.ApplyFavorites(entries, tracks);
    }

    /// <summary>
    /// カスタムタグリポジトリから最新割り当てを取得し、指定されたトラック一覧の <see cref="Track.Tags"/> を同期（ハイドレーション）します
    /// </summary>
    /// <param name="tracks">同期対象のトラック一覧</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>非同期処理タスク</returns>
    internal async Task ReconcileTagsAsync(
        IEnumerable<Track> tracks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tracks);

        if (_tagRepository == null)
        {
            return;
        }

        IReadOnlyDictionary<TrackId, IReadOnlyList<TagName>> assignments = await _tagRepository
            .GetAllTagAssignmentsAsync(cancellationToken)
            .ConfigureAwait(false);
        LibraryTrackStateHelper.ApplyTags(assignments, tracks);
    }

    /// <summary>
    /// 指定されたフォルダから再帰的に音声ファイルをスキャンし、ライブラリに登録します（内部検証・互換用）
    /// </summary>
    /// <param name="folderPath">スキャン対象のフォルダパス</param>
    /// <param name="progress">進捗通知（0.0〜1.0）</param>
    /// <param name="chunkProgress">解析済み楽曲のチャンク単位段階通知（任意）</param>
    /// <param name="chunkSize">チャンク通知を行う楽曲件数（0 以下の場合は <see cref="DefaultScanChunkSize"/> を使用）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>スキャン・登録された全トラックのリスト</returns>
    internal async Task<IReadOnlyList<Track>> ScanFolderAsync(
        string folderPath,
        IProgress<double>? progress = null,
        IProgress<IReadOnlyList<Track>>? chunkProgress = null,
        int chunkSize = DefaultScanChunkSize,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !_fileSystemService.DirectoryExists(folderPath))
        {
            return Array.Empty<Track>();
        }

        var allFiles = _fileSystemService.EnumerateFiles(folderPath, "*.*", SearchOption.AllDirectories)
            .Where(f => SupportedAudioExtensions.Contains(Path.GetExtension(f)))
            .ToList();

        var existingTracks = await _trackRepository.GetAllAsync(cancellationToken).ConfigureAwait(false)
            ?? Array.Empty<Track>();
        var cachedLastWriteTimes = await GetPersistedFileLastWriteTimesUtcAsync(cancellationToken).ConfigureAwait(false);
        var existingByPath = new Dictionary<string, Track>(existingTracks.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var existing in existingTracks)
        {
            if (!existing.FilePath.IsEmpty)
            {
                existingByPath.TryAdd(existing.FilePath.Value, existing);
            }
        }

        int totalCount = allFiles.Count;
        int effectiveChunkSize = chunkSize > 0 ? chunkSize : DefaultScanChunkSize;
        var candidateTracks = new List<Track>(totalCount);
        var scannedWriteTimesByPath = new Dictionary<string, DateTime>(totalCount, StringComparer.OrdinalIgnoreCase);
        var pendingChunk = chunkProgress != null ? new List<Track>(Math.Min(effectiveChunkSize, Math.Max(1, totalCount))) : null;

        for (int i = 0; i < totalCount; i++)
        {
            if (cancellationToken.IsCancellationRequested) break;

            string file = allFiles[i];
            var audioPath = AudioPath.Create(file);
            Track? scannedTrack = null;

            // 0 バイトの空ファイルは取り込み対象から除外する（ローカル実ファイルは変更・削除しない）
            var (_, fileSize) = _fileSystemService.TryGetFileMetadata(file);
            if (fileSize.HasValue && fileSize.Value == 0)
            {
                LogSkippedEmptyFileWarning(file);
                progress?.Report((double)(i + 1) / totalCount);
                continue;
            }

            // 既存登録がありキャッシュメタデータ（更新日時・ファイルサイズ）が不変の場合は再解析をスキップ
            if (existingByPath.TryGetValue(file, out var existingTrack) &&
                cachedLastWriteTimes.TryGetValue(existingTrack.Id, out DateTime cachedWriteUtc) &&
                IsFileCacheValid(file, existingTrack, cachedWriteUtc))
            {
                existingTrack.MarkAvailable();
                candidateTracks.Add(existingTrack);
                scannedWriteTimesByPath[file] = cachedWriteUtc;
                scannedTrack = existingTrack;
            }
            else
            {
                var newTrack = await _metadataExtractor.ExtractMetadataAsync(audioPath, cancellationToken).ConfigureAwait(false);
                if (newTrack != null)
                {
                    DateTime? writeUtc = PopulateFileSizeAndReadLastWriteUtc(file, newTrack);
                    if (writeUtc.HasValue)
                    {
                        scannedWriteTimesByPath[file] = writeUtc.Value;
                    }

                    candidateTracks.Add(newTrack);
                    scannedTrack = newTrack;
                }
            }

            if (pendingChunk != null && scannedTrack != null && scannedTrack.IsAvailable)
            {
                pendingChunk.Add(scannedTrack);
                if (pendingChunk.Count >= effectiveChunkSize && !cancellationToken.IsCancellationRequested)
                {
                    chunkProgress!.Report(pendingChunk.ToArray());
                    pendingChunk.Clear();
                }
            }

            progress?.Report((double)(i + 1) / totalCount);
        }

        if (pendingChunk != null && pendingChunk.Count > 0 && !cancellationToken.IsCancellationRequested)
        {
            chunkProgress!.Report(pendingChunk.ToArray());
            pendingChunk.Clear();
        }

        var resolvedTracks = ResolveTrackIdentitiesCore(existingTracks, candidateTracks);
        await ReconcileFavoritesAsync(resolvedTracks, cancellationToken).ConfigureAwait(false);
        await ReconcileTagsAsync(resolvedTracks, cancellationToken).ConfigureAwait(false);
        await SyncAvailabilityAndScanCacheAsync(resolvedTracks, scannedWriteTimesByPath, cancellationToken).ConfigureAwait(false);
        return resolvedTracks;
    }

    /// <summary>
    /// 指定されたフォルダを 2 フェーズ高速ロード（Phase 1: キャッシュ即時復元、Phase 2: 並列差分スキャン・ID 解決・お気に入り照合・永続化同期）で同期します。
    /// UI スレッド非依存で実行され、Phase 1 復元結果は <paramref name="onPhase1Restored"/> コールバックで即時通知されます。
    /// </summary>
    /// <param name="request">スキャン・同期リクエストパラメータ</param>
    /// <param name="onPhase1Restored">Phase 1 キャッシュ復元完了時に呼ばれる非同期コールバック（任意）</param>
    /// <param name="progress">Phase 2 メタデータ抽出進捗（0.0〜1.0）通知（任意）</param>
    /// <param name="chunkProgress">Phase 2 で新規解析された楽曲のチャンク単位段階通知（任意）</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>Phase 1/2 の差分・キャッシュ・最終トラック情報を含む同期結果</returns>
    public async Task<LibraryFolderSyncPlan> LoadAndSyncFolderAsync(
        LibraryFolderSyncRequest request,
        Func<LibraryPhase1RestoredResult, Task>? onPhase1Restored = null,
        IProgress<double>? progress = null,
        IProgress<IReadOnlyList<Track>>? chunkProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.FolderPath) || !_fileSystemService.DirectoryExists(request.FolderPath))
        {
            return LibraryFolderSyncPlan.Empty;
        }

        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<Track> persistedTracks;
        IReadOnlyDictionary<TrackId, DateTime> persistedLastWriteTimesUtc;
        try
        {
            persistedTracks = await GetPersistedTracksAsync(cancellationToken).ConfigureAwait(false);
            persistedLastWriteTimesUtc = await GetPersistedFileLastWriteTimesUtcAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            persistedTracks = Array.Empty<Track>();
            persistedLastWriteTimesUtc = new Dictionary<TrackId, DateTime>();
        }

        cancellationToken.ThrowIfCancellationRequested();

        var persistedAlbumIdsByKey = new Dictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId>();
        var persistedResolved = AlbumGroupingResolver.Resolve(persistedTracks);
        foreach (var persistedTrack in persistedTracks)
        {
            if (persistedResolved.TryGetValue(persistedTrack.Id, out var identity))
            {
                persistedAlbumIdsByKey.TryAdd(
                    AlbumGroupingResolver.CreateGroupKey(persistedTrack.Album, identity.AlbumArtist),
                    persistedTrack.AlbumId);
            }
        }

        var existingTracksByPath = new Dictionary<string, Track>(request.CurrentTracks.Count, StringComparer.OrdinalIgnoreCase);
        var currentTracksSnapshot = new List<Track>(request.CurrentTracks.Count);
        foreach (var track in request.CurrentTracks)
        {
            if (track == null)
            {
                continue;
            }

            currentTracksSnapshot.Add(track);
            if (!string.IsNullOrWhiteSpace(track.FilePath))
            {
                existingTracksByPath.TryAdd(track.FilePath.Value, track);
            }
        }

        var previousWriteTimes = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        if (request.PreviousWriteTimesUtc != null)
        {
            foreach (var kvp in request.PreviousWriteTimesUtc)
            {
                previousWriteTimes[kvp.Key] = kvp.Value;
            }
        }

        var previousFileSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (request.PreviousFileSizes != null)
        {
            foreach (var kvp in request.PreviousFileSizes)
            {
                previousFileSizes[kvp.Key] = kvp.Value;
            }
        }

        var existingAlbumIdsSnapshot = new Dictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId>();
        if (request.ExistingAlbumIdsByKey != null)
        {
            foreach (var kvp in request.ExistingAlbumIdsByKey)
            {
                existingAlbumIdsSnapshot.TryAdd(kvp.Key, kvp.Value);
            }
        }

        // Phase 1: 初回ロード時は永続化キャッシュから即時復元
        bool restoredFromCache = false;
        var phase1RestoredTracks = new List<Track>();
        if (existingTracksByPath.Count == 0 && persistedTracks.Count > 0)
        {
            var seenPhase1Paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var persistedTrack in persistedTracks)
            {
                if (persistedTrack.IsAvailable &&
                    !string.IsNullOrWhiteSpace(persistedTrack.FilePath) &&
                    IsPathUnderFolder(persistedTrack.FilePath, request.FolderPath) &&
                    seenPhase1Paths.Add(persistedTrack.FilePath))
                {
                    phase1RestoredTracks.Add(persistedTrack);
                }
            }

            if (phase1RestoredTracks.Count > 0)
            {
                var phase1ResolvedIdentities = AlbumGroupingResolver.Resolve(phase1RestoredTracks, persistedAlbumIdsByKey);
                var phase1WriteTimes = new Dictionary<string, DateTime>(phase1RestoredTracks.Count, StringComparer.OrdinalIgnoreCase);
                var phase1FileSizes = new Dictionary<string, long>(phase1RestoredTracks.Count, StringComparer.OrdinalIgnoreCase);

                foreach (var cachedTrack in phase1RestoredTracks)
                {
                    if (existingTracksByPath.TryAdd(cachedTrack.FilePath.Value, cachedTrack))
                    {
                        currentTracksSnapshot.Add(cachedTrack);
                        if (persistedLastWriteTimesUtc.TryGetValue(cachedTrack.Id, out DateTime cachedWriteUtc))
                        {
                            DateTime utc = cachedWriteUtc.ToUniversalTime();
                            phase1WriteTimes[cachedTrack.FilePath.Value] = utc;
                            previousWriteTimes[cachedTrack.FilePath.Value] = utc;
                        }

                        if (cachedTrack.FileSizeBytes.HasValue)
                        {
                            phase1FileSizes[cachedTrack.FilePath.Value] = cachedTrack.FileSizeBytes.Value;
                            previousFileSizes[cachedTrack.FilePath.Value] = cachedTrack.FileSizeBytes.Value;
                        }
                    }

                    if (phase1ResolvedIdentities.TryGetValue(cachedTrack.Id, out var resolvedIdentity))
                    {
                        existingAlbumIdsSnapshot.TryAdd(
                            AlbumGroupingResolver.CreateGroupKey(cachedTrack.Album, resolvedIdentity.AlbumArtist),
                            resolvedIdentity.AlbumId);
                    }
                }

                if (request.ReconcileFavorites)
                {
                    await ReconcileFavoritesAsync(phase1RestoredTracks, cancellationToken).ConfigureAwait(false);
                }

                await ReconcileTagsAsync(phase1RestoredTracks, cancellationToken).ConfigureAwait(false);

                restoredFromCache = true;
                if (onPhase1Restored != null)
                {
                    var phase1Result = new LibraryPhase1RestoredResult(
                        phase1RestoredTracks,
                        phase1WriteTimes,
                        phase1FileSizes,
                        persistedAlbumIdsByKey,
                        phase1ResolvedIdentities);
                    await onPhase1Restored(phase1Result).ConfigureAwait(false);
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Phase 2: バックグラウンド並列差分スキャン
        List<string> files;
        try
        {
            IEnumerable<string> enumerated = request.FileEnumeratorOverride != null
                ? request.FileEnumeratorOverride(request.FolderPath)
                : _fileSystemService.EnumerateFiles(request.FolderPath, "*.*", SearchOption.AllDirectories);

            files = enumerated
                .Where(f => SupportedAudioExtensions.Contains(Path.GetExtension(f)))
                .ToList();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning(ex.Message);
            return new LibraryFolderSyncPlan
            {
                RestoredFromCache = restoredFromCache,
                EnumerationFailed = true,
                Phase1RestoredTracks = phase1RestoredTracks,
                PersistedAlbumIdsByKey = persistedAlbumIdsByKey,
                FinalTracks = currentTracksSnapshot
            };
        }

        cancellationToken.ThrowIfCancellationRequested();

        var diskFileSet = new HashSet<string>(files.Count, StringComparer.OrdinalIgnoreCase);
        var addedPaths = new List<string>();
        var modifiedPaths = new List<string>();
        var metadataBackfillPaths = new List<string>();
        var currentWriteTimes = new Dictionary<string, DateTime>(files.Count, StringComparer.OrdinalIgnoreCase);
        var currentFileSizes = new Dictionary<string, long?>(files.Count, StringComparer.OrdinalIgnoreCase);
        int skippedEmptyFileCount = 0;

        foreach (string file in files)
        {
            var (lastWriteUtc, fileSize) = _fileSystemService.TryGetFileMetadata(file);

            // 0 バイトの空ファイルは取り込み対象から除外し、既存登録済みの場合はオフライン化へ倒す（CN-LIB-INV-001）
            if (fileSize.HasValue && fileSize.Value == 0)
            {
                LogSkippedEmptyFileWarning(file);
                skippedEmptyFileCount++;
                continue;
            }

            diskFileSet.Add(file);
            currentWriteTimes[file] = lastWriteUtc;
            currentFileSizes[file] = fileSize;

            if (!existingTracksByPath.ContainsKey(file))
            {
                addedPaths.Add(file);
            }
            else
            {
                bool hasPrevWrite = previousWriteTimes.TryGetValue(file, out DateTime prevUtc) && prevUtc != DateTime.MinValue;
                bool hasPrevSize = previousFileSizes.TryGetValue(file, out long prevSize);
                bool missingCacheMeta = (!hasPrevWrite && lastWriteUtc != DateTime.MinValue)
                    || (!hasPrevSize && fileSize.HasValue);
                bool writeChanged = hasPrevWrite && prevUtc != lastWriteUtc;
                bool sizeChanged = hasPrevSize && fileSize.HasValue && prevSize != fileSize.Value;

                if (request.DetectMetadataChanges && (missingCacheMeta || writeChanged || sizeChanged))
                {
                    modifiedPaths.Add(file);
                }
                else if (missingCacheMeta)
                {
                    metadataBackfillPaths.Add(file);
                }
            }
        }

        var removedTracks = existingTracksByPath.Values
            .Where(t => !diskFileSet.Contains(t.FilePath))
            .ToList();

        cancellationToken.ThrowIfCancellationRequested();

        var pathsToParse = new List<string>(addedPaths.Count + modifiedPaths.Count);
        pathsToParse.AddRange(addedPaths);
        pathsToParse.AddRange(modifiedPaths);

        var parsedTracksByPath = new ConcurrentDictionary<string, Track>(StringComparer.OrdinalIgnoreCase);

        if (pathsToParse.Count > 0)
        {
            int totalToParse = pathsToParse.Count;
            int processedCount = 0;
            int effectiveChunkSize = request.ScanChunkSize > 0 ? request.ScanChunkSize : DefaultScanChunkSize;
            HashSet<string>? addedPathSet = chunkProgress != null && addedPaths.Count >= effectiveChunkSize
                ? new HashSet<string>(addedPaths, StringComparer.OrdinalIgnoreCase)
                : null;
            object chunkLock = new();
            List<Track>? chunkBuffer = addedPathSet != null
                ? new List<Track>(Math.Min(effectiveChunkSize, addedPaths.Count))
                : null;

            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Max(1, request.MaxDegreeOfParallelism),
                CancellationToken = cancellationToken
            };

            await Parallel.ForEachAsync(pathsToParse, parallelOptions, async (file, ct) =>
            {
                ct.ThrowIfCancellationRequested();

                Track? parsed;
                if (request.MetadataExtractorOverride != null)
                {
                    parsed = request.MetadataExtractorOverride(file);
                }
                else
                {
                    parsed = await _metadataExtractor
                        .ExtractMetadataAsync(AudioPath.Create(file), ct)
                        .ConfigureAwait(false);
                }

                parsed ??= CreateFallbackTrack(file);

                if (currentFileSizes.TryGetValue(file, out long? parsedSize) && parsedSize.HasValue)
                {
                    parsed.UpdateFileSize(parsedSize.Value);
                }

                parsedTracksByPath[file] = parsed;

                IReadOnlyList<Track>? chunkToReport = null;
                if (chunkBuffer != null && addedPathSet != null && parsed.IsAvailable && addedPathSet.Contains(file))
                {
                    lock (chunkLock)
                    {
                        if (!ct.IsCancellationRequested)
                        {
                            chunkBuffer.Add(parsed);
                            if (chunkBuffer.Count >= effectiveChunkSize)
                            {
                                chunkToReport = chunkBuffer.ToArray();
                                chunkBuffer.Clear();
                            }
                        }
                    }
                }

                if (chunkToReport != null && !ct.IsCancellationRequested)
                {
                    chunkProgress!.Report(chunkToReport);
                }

                int current = Interlocked.Increment(ref processedCount);
                progress?.Report((double)current / totalToParse);
            }).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            if (chunkBuffer != null && !cancellationToken.IsCancellationRequested)
            {
                IReadOnlyList<Track>? remainingChunk = null;
                lock (chunkLock)
                {
                    if (chunkBuffer.Count > 0)
                    {
                        remainingChunk = chunkBuffer.ToArray();
                        chunkBuffer.Clear();
                    }
                }

                if (remainingChunk != null)
                {
                    chunkProgress!.Report(remainingChunk);
                }
            }
        }
        else
        {
            progress?.Report(1.0);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var rawAddedTracks = new List<Track>(addedPaths.Count);
        foreach (string path in addedPaths)
        {
            if (parsedTracksByPath.TryGetValue(path, out var addedTrack))
            {
                rawAddedTracks.Add(addedTrack);
            }
        }

        List<Track> addedTracks;
        if (rawAddedTracks.Count > 0)
        {
            var removedIdSet = removedTracks.Count > 0
                ? removedTracks.Select(t => t.Id).ToHashSet()
                : null;
            var preClaimedIds = new HashSet<TrackId>(existingTracksByPath.Count);
            foreach (var existingTrack in existingTracksByPath.Values)
            {
                if (removedIdSet is null || !removedIdSet.Contains(existingTrack.Id))
                {
                    preClaimedIds.Add(existingTrack.Id);
                }
            }

            addedTracks = ResolveTrackIdentitiesCore(persistedTracks, rawAddedTracks, preClaimedIds);
        }
        else
        {
            addedTracks = [];
        }

        var modifiedTracksByPath = new Dictionary<string, Track>(modifiedPaths.Count, StringComparer.OrdinalIgnoreCase);
        foreach (string modPath in modifiedPaths)
        {
            if (parsedTracksByPath.TryGetValue(modPath, out var parsedTrack))
            {
                modifiedTracksByPath[modPath] = parsedTrack;
            }
        }

        bool hasDiff = removedTracks.Count > 0
            || addedTracks.Count > 0
            || modifiedTracksByPath.Count > 0
            || metadataBackfillPaths.Count > 0;

        var removedSet = removedTracks.Count > 0 ? new HashSet<Track>(removedTracks) : null;
        var finalTracks = new List<Track>(Math.Max(0, currentTracksSnapshot.Count - removedTracks.Count + addedTracks.Count));
        var persistTracks = new List<Track>(Math.Max(0, currentTracksSnapshot.Count - removedTracks.Count + addedTracks.Count));
        foreach (var track in currentTracksSnapshot)
        {
            if (removedSet != null && removedSet.Contains(track))
            {
                continue;
            }

            if (modifiedTracksByPath.TryGetValue(track.FilePath.Value, out var modifiedTrack))
            {
                var updatedForPersist = new Track(
                    id: track.Id,
                    filePath: track.FilePath,
                    title: modifiedTrack.Title,
                    artist: modifiedTrack.Artist,
                    album: modifiedTrack.Album,
                    duration: modifiedTrack.Duration,
                    year: modifiedTrack.Year,
                    trackNumber: modifiedTrack.TrackNumber,
                    bitrate: modifiedTrack.Bitrate,
                    sampleRate: modifiedTrack.SampleRate,
                    bitsPerSample: modifiedTrack.BitsPerSample,
                    format: modifiedTrack.Format,
                    genre: modifiedTrack.Genre,
                    isFavorite: track.IsFavorite,
                    isLossless: modifiedTrack.IsLossless,
                    isHiRes: modifiedTrack.IsHiRes,
                    albumId: track.AlbumId,
                    albumArtist: modifiedTrack.AlbumArtist,
                    fileSizeBytes: modifiedTrack.FileSizeBytes ?? track.FileSizeBytes,
                    contentHash: modifiedTrack.ContentHash ?? track.ContentHash,
                    isAvailable: true);
                finalTracks.Add(updatedForPersist);
                persistTracks.Add(updatedForPersist);
            }
            else
            {
                finalTracks.Add(track);
                persistTracks.Add(track);
            }
        }

        finalTracks.AddRange(addedTracks);
        persistTracks.AddRange(addedTracks);

        IReadOnlyDictionary<TrackId, ResolvedAlbumIdentity>? phase2PreResolvedIdentities = null;
        if (modifiedTracksByPath.Count == 0 && (removedTracks.Count > 0 || addedTracks.Count > 0 || (currentTracksSnapshot.Count > 0 && existingAlbumIdsSnapshot.Count == 0)))
        {
            var mergedAlbumIdsByKey = new Dictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId>(existingAlbumIdsSnapshot);
            foreach (var kvp in persistedAlbumIdsByKey)
            {
                mergedAlbumIdsByKey.TryAdd(kvp.Key, kvp.Value);
            }

            phase2PreResolvedIdentities = AlbumGroupingResolver.Resolve(finalTracks, mergedAlbumIdsByKey);
        }

        if (request.ReconcileFavorites && (!restoredFromCache || hasDiff))
        {
            await ReconcileFavoritesAsync(finalTracks, cancellationToken).ConfigureAwait(false);
        }

        if (!restoredFromCache || hasDiff)
        {
            await ReconcileTagsAsync(finalTracks, cancellationToken).ConfigureAwait(false);
        }

        if (request.AutoPersist && (!restoredFromCache || hasDiff) && !cancellationToken.IsCancellationRequested)
        {
            try
            {
                // バックフィル対象ファイルのサイズを永続化スナップショットへ反映
                foreach (var track in persistTracks)
                {
                    if (!track.FileSizeBytes.HasValue &&
                        currentFileSizes.TryGetValue(track.FilePath.Value, out long? size) &&
                        size.HasValue)
                    {
                        track.UpdateFileSize(size.Value);
                    }
                }

                var normalizedTracks = ResolveTrackIdentitiesCore(persistedTracks, persistTracks);
                await SyncAvailabilityAndScanCacheAsync(normalizedTracks, currentWriteTimes, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning(ex.Message);
            }
        }

        return new LibraryFolderSyncPlan
        {
            RestoredFromCache = restoredFromCache,
            EnumerationFailed = false,
            HasDiff = hasDiff,
            Phase1RestoredTracks = phase1RestoredTracks,
            RemovedTracks = removedTracks,
            AddedTracks = addedTracks,
            ModifiedTracksByPath = modifiedTracksByPath,
            MetadataBackfillPaths = metadataBackfillPaths,
            CurrentWriteTimesUtc = currentWriteTimes,
            CurrentFileSizes = currentFileSizes,
            PersistedAlbumIdsByKey = persistedAlbumIdsByKey,
            Phase2PreResolvedIdentities = phase2PreResolvedIdentities,
            FinalTracks = finalTracks,
            SkippedEmptyFileCount = skippedEmptyFileCount
        };
    }

    private static bool IsPathUnderFolder(string filePath, string rootFolder)
    {
        FolderPath? folder = FolderPath.TryCreate(rootFolder);
        return folder.HasValue && folder.Value.ContainsPath(filePath);
    }

    private static Track CreateFallbackTrack(string filePath)
    {
        var audioPath = AudioPath.Create(filePath);
        string format = AudioQualityClassifier.ResolveFormatName(audioPath.Value, Array.Empty<string>());
        return new Track(
            id: TrackId.New(),
            filePath: audioPath,
            title: audioPath.FileNameWithoutExtension,
            artist: "Unknown Artist",
            album: "Unknown Album",
            duration: TimeSpan.Zero,
            format: format);
    }

    private bool IsFileCacheValid(string filePath, Track existingTrack, DateTime cachedLastWriteTimeUtc)
    {
        if (!existingTrack.FileSizeBytes.HasValue)
        {
            return false;
        }

        var (lastWriteUtc, fileSize) = _fileSystemService.TryGetFileMetadata(filePath);
        if (lastWriteUtc == DateTime.MinValue || !fileSize.HasValue)
        {
            return false;
        }

        return lastWriteUtc == cachedLastWriteTimeUtc.ToUniversalTime()
            && fileSize.Value == existingTrack.FileSizeBytes.Value;
    }

    private DateTime? PopulateFileSizeAndReadLastWriteUtc(string filePath, Track track)
    {
        var (lastWriteUtc, fileSize) = _fileSystemService.TryGetFileMetadata(filePath);
        if (fileSize.HasValue)
        {
            track.UpdateFileSize(fileSize.Value);
        }

        return lastWriteUtc != DateTime.MinValue ? lastWriteUtc : null;
    }

    private async Task SyncAvailabilityAndScanCacheAsync(
        List<Track> resolvedTracks,
        IReadOnlyDictionary<string, DateTime>? fileLastWriteTimesUtcByPath,
        CancellationToken cancellationToken)
    {
        Dictionary<TrackId, DateTime>? writeTimesByTrackId = BuildWriteTimesByTrackId(resolvedTracks, fileLastWriteTimesUtcByPath);

        if (writeTimesByTrackId is not null
            && ReferenceEquals(_trackRepository, _trackScanCacheStore)
            && _trackScanCacheStore is IAtomicTrackSyncStore atomicStore)
        {
            await atomicStore
                .SyncAvailabilityWithLastWriteTimesUtcAsync(resolvedTracks, writeTimesByTrackId, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        // トラック本体を先に永続化し、成功後にキャッシュ更新日時を保存する（途中中断時も再解析側へ安全に倒れる）
        await _trackRepository.SyncAvailabilityAsync(resolvedTracks, cancellationToken).ConfigureAwait(false);

        if (_trackScanCacheStore is not null && writeTimesByTrackId is not null)
        {
            await _trackScanCacheStore
                .SaveFileLastWriteTimesUtcAsync(writeTimesByTrackId, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static Dictionary<TrackId, DateTime>? BuildWriteTimesByTrackId(
        List<Track> resolvedTracks,
        IReadOnlyDictionary<string, DateTime>? fileLastWriteTimesUtcByPath)
    {
        if (fileLastWriteTimesUtcByPath is null || fileLastWriteTimesUtcByPath.Count == 0)
        {
            return null;
        }

        var writeTimesByTrackId = new Dictionary<TrackId, DateTime>(resolvedTracks.Count);
        foreach (var track in resolvedTracks)
        {
            if (track != null &&
                !track.FilePath.IsEmpty &&
                fileLastWriteTimesUtcByPath.TryGetValue(track.FilePath.Value, out DateTime writeUtc) &&
                writeUtc != DateTime.MinValue)
            {
                writeTimesByTrackId[track.Id] = writeUtc.ToUniversalTime();
            }
        }

        return writeTimesByTrackId.Count > 0 ? writeTimesByTrackId : null;
    }

    /// <summary>
    /// リポジトリに永続化されている全トラック（キャッシュ復元用メタデータを含む）を取得します。
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>永続化済みトラック一覧。</returns>
    public async Task<IReadOnlyList<Track>> GetPersistedTracksAsync(CancellationToken cancellationToken = default)
    {
        return await _trackRepository.GetAllAsync(cancellationToken).ConfigureAwait(false)
            ?? Array.Empty<Track>();
    }

    /// <summary>
    /// スキャンキャッシュストアに永続化されている全トラックのファイル最終更新日時（UTC）マップを取得します。
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>トラックIDをキーとする最終更新日時（UTC）マップ（ストア未構成時は空マップ）。</returns>
    internal async Task<IReadOnlyDictionary<TrackId, DateTime>> GetPersistedFileLastWriteTimesUtcAsync(
        CancellationToken cancellationToken = default)
    {
        if (_trackScanCacheStore is null)
        {
            return new Dictionary<TrackId, DateTime>();
        }

        return await _trackScanCacheStore.GetFileLastWriteTimesUtcAsync(cancellationToken).ConfigureAwait(false)
            ?? new Dictionary<TrackId, DateTime>();
    }

    /// <summary>
    /// スキャン候補トラック群に対して、リポジトリ内の既存トラック（オフライン含む全件）を用いた多段照合を実行し、
    /// 永続的な <see cref="TrackId"/> および <see cref="AlbumId"/> を解決したトラック一覧を返します。
    /// </summary>
    /// <param name="candidates">スキャンで取得した候補トラック一覧。</param>
    /// <param name="preClaimedIds">差分スキャン対象外だが既に別パスで維持されている既存 TrackId 集合（任意）。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>同一性解決済みのトラック一覧。</returns>
    internal async Task<IReadOnlyList<Track>> ResolveTrackIdentitiesAsync(
        IReadOnlyList<Track> candidates,
        IReadOnlySet<TrackId>? preClaimedIds = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (candidates.Count == 0)
        {
            return Array.Empty<Track>();
        }

        var existingTracks = await _trackRepository.GetAllAsync(cancellationToken).ConfigureAwait(false)
            ?? Array.Empty<Track>();
        return ResolveTrackIdentitiesCore(existingTracks, candidates, preClaimedIds);
    }

    private List<Track> ResolveTrackIdentitiesCore(
        IReadOnlyList<Track> existingTracks,
        IReadOnlyList<Track> candidates,
        IReadOnlySet<TrackId>? preClaimedIds = null)
    {
        var validCandidates = new List<Track>(candidates.Count);
        foreach (var candidate in candidates)
        {
            if (candidate != null && !candidate.FilePath.IsEmpty)
            {
                validCandidates.Add(candidate);
            }
        }

        if (validCandidates.Count == 0)
        {
            return [];
        }

        var existingAlbumIdsByKey = new Dictionary<(string NormalizedAlbum, string NormalizedArtist), AlbumId>();
        var existingResolved = AlbumGroupingResolver.Resolve(existingTracks);
        foreach (var existingTrack in existingTracks)
        {
            if (existingResolved.TryGetValue(existingTrack.Id, out var identity))
            {
                existingAlbumIdsByKey.TryAdd(
                    AlbumGroupingResolver.CreateGroupKey(existingTrack.Album, identity.AlbumArtist),
                    existingTrack.AlbumId);
            }
        }

        var resolutions = TrackIdentityResolver.Resolve(existingTracks, validCandidates, _fileSystemService.FileExists, preClaimedIds);
        var normalizedTracks = new List<Track>(resolutions.Count);
        foreach (var resolution in resolutions)
        {
            normalizedTracks.Add(TrackIdentityResolver.ApplyResolution(resolution));
        }

        AlbumGroupingResolver.ResolveAndApply(normalizedTracks, existingAlbumIdsByKey);
        return normalizedTracks;
    }

    /// <summary>
    /// 現在のライブラリ楽曲一覧（追加・タグ更新・移動・フォルダ切替後）および任意のスキャンキャッシュ用ファイル更新日時をリポジトリへ同期します。
    /// 既存トラック（オフライン含む全件）との多段照合により同一楽曲の <see cref="TrackId"/> を維持し、
    /// 今回見つからなかった既存トラックは物理削除せず <see cref="Track.IsAvailable"/> = <see langword="false"/> として保持します。
    /// </summary>
    /// <param name="tracks">同期対象の確定済み楽曲一覧。</param>
    /// <param name="fileLastWriteTimesUtcByPath">ファイルパスごとの最終更新日時（UTC）マップ（任意）。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>非同期タスク。</returns>
    public async Task SyncLibraryTracksAsync(
        IReadOnlyList<Track> tracks,
        IReadOnlyDictionary<string, DateTime>? fileLastWriteTimesUtcByPath = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tracks);

        var existingTracks = await _trackRepository.GetAllAsync(cancellationToken).ConfigureAwait(false)
            ?? Array.Empty<Track>();
        var normalizedTracks = ResolveTrackIdentitiesCore(existingTracks, tracks);
        await SyncAvailabilityAndScanCacheAsync(normalizedTracks, fileLastWriteTimesUtcByPath, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// キーワード・メタデータフィルタ・お気に入り条件およびページネーションを指定してライブラリ内のトラックを検索します。
    /// お気に入りリポジトリとの最新照合（読み取り専用）を行い、各トラックの <see cref="Track.IsFavorite"/> を反映します。
    /// </summary>
    /// <param name="query">複合検索条件およびページネーション指定。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>一致総件数およびページ適用後のトラック一覧を含む検索結果。</returns>
    public async Task<TrackSearchResult> SearchTracksAsync(
        TrackSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.Limit < TrackSearchQuery.MIN_LIMIT || query.Limit > TrackSearchQuery.MAX_LIMIT)
        {
            throw new ArgumentOutOfRangeException(
                nameof(query),
                query.Limit,
                $"limit は {TrackSearchQuery.MIN_LIMIT}〜{TrackSearchQuery.MAX_LIMIT} の範囲で指定してください。");
        }

        if (query.Offset < TrackSearchQuery.DEFAULT_OFFSET)
        {
            throw new ArgumentOutOfRangeException(
                nameof(query),
                query.Offset,
                $"offset は {TrackSearchQuery.DEFAULT_OFFSET} 以上で指定してください。");
        }

        string? trimmedKeyword = string.IsNullOrWhiteSpace(query.Keyword) ? null : query.Keyword.Trim();
        string? trimmedArtist = string.IsNullOrWhiteSpace(query.Artist) ? null : query.Artist.Trim();
        string? trimmedAlbum = string.IsNullOrWhiteSpace(query.Album) ? null : query.Album.Trim();
        string? trimmedGenre = string.IsNullOrWhiteSpace(query.Genre) ? null : query.Genre.Trim();

        // 検索条件で候補集合を狭める前に利用可能な全曲でお気に入り照合を行い、メタデータ優先・パスフォールバックの対応先を一貫して確定させる
        IReadOnlyList<Track> allTracks = await _trackRepository.GetAvailableAsync(cancellationToken).ConfigureAwait(false);
        if (allTracks.Count == 0)
        {
            return new TrackSearchResult(Array.Empty<Track>(), 0, query.Offset, query.Limit);
        }

        // お気に入り永続化データ（favorites.json）を正本として最新の IsFavorite 状態をメモリ上で反映する（読み取り専用のため書き込みは行わない）
        var favoriteEntries = await GetFavoriteEntriesAsync(cancellationToken).ConfigureAwait(false);
        var matchedFavorites = LibraryTrackStateHelper.ApplyFavorites(favoriteEntries, allTracks);
        await ReconcileTagsAsync(allTracks, cancellationToken).ConfigureAwait(false);
        var favoriteTrackIds = matchedFavorites
            .Select(t => t.Id)
            .ToHashSet();

        IEnumerable<Track> filtered = allTracks;

        if (trimmedKeyword is not null)
        {
            filtered = filtered.Where(t =>
                t.Title.Contains(trimmedKeyword, StringComparison.OrdinalIgnoreCase) ||
                t.Artist.Contains(trimmedKeyword, StringComparison.OrdinalIgnoreCase) ||
                t.Album.Contains(trimmedKeyword, StringComparison.OrdinalIgnoreCase));
        }

        if (trimmedArtist is not null)
        {
            filtered = filtered.Where(t => t.Artist.Contains(trimmedArtist, StringComparison.OrdinalIgnoreCase));
        }

        if (trimmedAlbum is not null)
        {
            filtered = filtered.Where(t => t.Album.Contains(trimmedAlbum, StringComparison.OrdinalIgnoreCase));
        }

        if (trimmedGenre is not null)
        {
            filtered = filtered.Where(t => t.Genre.Contains(trimmedGenre, StringComparison.OrdinalIgnoreCase));
        }

        if (query.IsFavoriteOnly)
        {
            filtered = filtered.Where(t => favoriteTrackIds.Contains(t.Id));
        }

        var ordered = filtered
            .OrderBy(t => t.Artist, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.Album, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.TrackNumber)
            .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.Id.Value)
            .ToList();

        int totalCount = ordered.Count;
        var paged = ordered
            .Skip(query.Offset)
            .Take(query.Limit)
            .ToList();

        return new TrackSearchResult(paged, totalCount, query.Offset, query.Limit);
    }

    /// <summary>
    /// トラックIDからリポジトリ登録済みのトラックを取得します。
    /// </summary>
    /// <param name="trackId">対象トラックID。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>一致したトラック（存在しない場合は <see langword="null"/>）。</returns>
    public async Task<Track?> GetTrackByIdAsync(TrackId trackId, CancellationToken cancellationToken = default)
    {
        return await _trackRepository.GetByIdAsync(trackId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// ファイルパスからトラックを取得します。未登録時かつ <paramref name="includeUnregisteredFallback"/> が有効な場合はファイルのメタデータを読み込みます。
    /// </summary>
    /// <param name="filePath">対象オーディオファイルのパス</param>
    /// <param name="includeUnregisteredFallback">リポジトリ未登録時にディスクからメタデータを抽出する場合は <see langword="true"/></param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>取得したトラック。ファイルを解決できない場合は <see langword="null"/></returns>
    public async Task<Track?> GetTrackByPathAsync(
        string filePath,
        bool includeUnregisteredFallback = true,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return null;
        }

        var audioPath = AudioPath.Create(filePath);
        var track = await _trackRepository.GetByPathAsync(audioPath, cancellationToken).ConfigureAwait(false);
        if (track is not null || !includeUnregisteredFallback)
        {
            return track;
        }

        return await _metadataExtractor.ExtractMetadataAsync(audioPath, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// ライブラリ内のすべてのトラックからアルバムを集約して取得します
    /// </summary>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>アルバムのリスト</returns>
    public async Task<IReadOnlyList<Album>> GetAllAlbumsAsync(CancellationToken cancellationToken = default)
    {
        var tracks = await _trackRepository.GetAvailableAsync(cancellationToken).ConfigureAwait(false);
        await ReconcileFavoritesAsync(tracks, cancellationToken).ConfigureAwait(false);
        await ReconcileTagsAsync(tracks, cancellationToken).ConfigureAwait(false);
        return AggregateAlbums(tracks);
    }

    /// <summary>
    /// キーワード・アーティスト・ジャンル・リリース年およびページネーションを指定してライブラリ内のアルバムを検索します。
    /// お気に入りリポジトリとの最新照合（読み取り専用）を行い、収録トラックの <see cref="Track.IsFavorite"/> を反映します。
    /// </summary>
    /// <param name="query">複合検索条件およびページネーション指定。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>一致総件数およびページ適用後のアルバム一覧を含む検索結果。</returns>
    public async Task<AlbumSearchResult> SearchAlbumsAsync(
        AlbumSearchQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.Limit < AlbumSearchQuery.MIN_LIMIT || query.Limit > AlbumSearchQuery.MAX_LIMIT)
        {
            throw new ArgumentOutOfRangeException(
                nameof(query),
                query.Limit,
                $"limit は {AlbumSearchQuery.MIN_LIMIT}〜{AlbumSearchQuery.MAX_LIMIT} の範囲で指定してください。");
        }

        if (query.Offset < AlbumSearchQuery.DEFAULT_OFFSET)
        {
            throw new ArgumentOutOfRangeException(
                nameof(query),
                query.Offset,
                $"offset は {AlbumSearchQuery.DEFAULT_OFFSET} 以上で指定してください。");
        }

        if (query.Year.HasValue && query.Year.Value < AlbumSearchQuery.MIN_YEAR)
        {
            throw new ArgumentOutOfRangeException(
                nameof(query),
                query.Year.Value,
                $"year は {AlbumSearchQuery.MIN_YEAR} 以上で指定してください。");
        }

        string? trimmedKeyword = string.IsNullOrWhiteSpace(query.Keyword) ? null : query.Keyword.Trim();
        string? trimmedArtist = string.IsNullOrWhiteSpace(query.Artist) ? null : query.Artist.Trim();
        string? trimmedGenre = string.IsNullOrWhiteSpace(query.Genre) ? null : query.Genre.Trim();

        IReadOnlyList<Track> allTracks = await _trackRepository.GetAvailableAsync(cancellationToken).ConfigureAwait(false);
        if (allTracks.Count == 0)
        {
            return new AlbumSearchResult(Array.Empty<Album>(), 0, query.Offset, query.Limit);
        }

        // 収録トラック詳細を返す場合のみ、お気に入り永続化データ（favorites.json）を正本として全曲で読み取り専用照合を行う
        // 概要のみの取得時は favorites.json のロック・I/O から独立させる
        if (query.IncludeTracks)
        {
            var favoriteEntries = await GetFavoriteEntriesAsync(cancellationToken).ConfigureAwait(false);
            LibraryTrackStateHelper.ApplyFavorites(favoriteEntries, allTracks);
            await ReconcileTagsAsync(allTracks, cancellationToken).ConfigureAwait(false);
        }

        IEnumerable<Album> filtered = AggregateAlbums(allTracks);

        if (trimmedKeyword is not null)
        {
            filtered = filtered.Where(a =>
                a.Name.Contains(trimmedKeyword, StringComparison.OrdinalIgnoreCase) ||
                a.Artist.Contains(trimmedKeyword, StringComparison.OrdinalIgnoreCase));
        }

        if (trimmedArtist is not null)
        {
            filtered = filtered.Where(a => a.Artist.Contains(trimmedArtist, StringComparison.OrdinalIgnoreCase));
        }

        if (trimmedGenre is not null)
        {
            filtered = filtered.Where(a =>
                a.Tracks.Any(t => t.Genre.Contains(trimmedGenre, StringComparison.OrdinalIgnoreCase)));
        }

        if (query.Year.HasValue)
        {
            uint targetYear = (uint)query.Year.Value;
            filtered = filtered.Where(a => a.Year == targetYear);
        }

        var ordered = filtered
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.Artist, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.Id.Value)
            .ToList();

        int totalCount = ordered.Count;
        var paged = ordered
            .Skip(query.Offset)
            .Take(query.Limit)
            .ToList();

        return new AlbumSearchResult(paged, totalCount, query.Offset, query.Limit);
    }

    /// <summary>
    /// 指定されたアルバムIDに一致するアルバムを取得します。
    /// お気に入りリポジトリとの最新照合（読み取り専用）を行い、収録トラックの <see cref="Track.IsFavorite"/> を反映します。
    /// </summary>
    /// <param name="albumId">アルバムID</param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>一致したアルバム（存在しない場合はnull）</returns>
    public async Task<Album?> GetAlbumByIdAsync(AlbumId albumId, CancellationToken cancellationToken = default)
    {
        var tracks = await _trackRepository.GetAvailableAsync(cancellationToken).ConfigureAwait(false);
        if (tracks.Count == 0)
        {
            return null;
        }

        // お気に入り永続化データ（favorites.json）を正本として全曲で読み取り専用照合を行い、最新の IsFavorite を反映する
        var favoriteEntries = await GetFavoriteEntriesAsync(cancellationToken).ConfigureAwait(false);
        LibraryTrackStateHelper.ApplyFavorites(favoriteEntries, tracks);
        await ReconcileTagsAsync(tracks, cancellationToken).ConfigureAwait(false);
        var resolvedIdentities = AlbumGroupingResolver.ResolveAndApply(tracks);

        var matchingTracks = tracks
            .Where(t => t.AlbumId == albumId)
            .OrderBy(t => t.TrackNumber)
            .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.Id.Value)
            .ToList();

        if (matchingTracks.Count == 0)
        {
            return null;
        }

        var representative = matchingTracks[0];
        string albumArtist = resolvedIdentities.TryGetValue(representative.Id, out var identity)
            ? identity.AlbumArtist
            : representative.Artist;
        return new Album(
            name: representative.Album,
            artist: albumArtist,
            year: ResolveRepresentativeYear(matchingTracks),
            tracks: matchingTracks,
            id: albumId);
    }

    private static List<Album> AggregateAlbums(IReadOnlyList<Track> tracks)
    {
        var resolvedIdentities = AlbumGroupingResolver.ResolveAndApply(tracks);

        return tracks
            .GroupBy(t => t.AlbumId)
            .Select(g =>
            {
                var orderedTracks = g
                    .OrderBy(t => t.TrackNumber)
                    .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(t => t.Id.Value)
                    .ToList();
                var representative = orderedTracks[0];
                string albumArtist = resolvedIdentities.TryGetValue(representative.Id, out var identity)
                    ? identity.AlbumArtist
                    : representative.Artist;
                return new Album(
                    name: representative.Album,
                    artist: albumArtist,
                    year: ResolveRepresentativeYear(orderedTracks),
                    tracks: orderedTracks,
                    id: g.Key);
            })
            .ToList();
    }

    private static uint ResolveRepresentativeYear(IReadOnlyList<Track> tracks)
    {
        return tracks
            .Where(t => t.Year > 0)
            .GroupBy(t => t.Year)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key)
            .Select(g => g.Key)
            .FirstOrDefault();
    }

    /// <summary>
    /// 指定されたトラック ID のお気に入り状態を冪等に設定し、リポジトリへ永続化します。
    /// すでに期待する状態である場合はリポジトリへの書き込みを行わず <see langword="false"/> を返します。
    /// </summary>
    /// <param name="trackId">対象トラック ID。</param>
    /// <param name="isFavorite">設定するお気に入り状態（<see langword="true"/>: 登録 / <see langword="false"/>: 解除）。</param>
    /// <param name="cancellationToken">キャンセレーショントークン。</param>
    /// <returns>実際に状態が変化した場合は <see langword="true"/>、すでに期待状態だった場合または無効 ID の場合は <see langword="false"/>。</returns>
    public async Task<bool> SetFavoriteStateAsync(TrackId trackId, bool isFavorite, CancellationToken cancellationToken = default)
    {
        if (trackId.Value == Guid.Empty)
        {
            return false;
        }

        bool currentlyFavorite = await _favoriteRepository.ContainsAsync(trackId, cancellationToken).ConfigureAwait(false);
        bool changed = currentlyFavorite != isFavorite;

        if (changed)
        {
            if (isFavorite)
            {
                await _favoriteRepository.AddAsync(trackId, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await _favoriteRepository.RemoveAsync(trackId, cancellationToken).ConfigureAwait(false);
            }
        }

        return changed;
    }

    /// <summary>
    /// お気に入りに登録されているエントリ一覧およびトラック一覧を取得します。
    /// オフライン状態（<see cref="Track.IsAvailable"/> == <see langword="false"/>）の楽曲も含めて解決します（CN-LIB-INV-004）。
    /// </summary>
    /// <param name="includeTracks">ライブラリ内の永続化済み全トラック（オフライン状態を含む）との照合・解決結果を含める場合は <see langword="true"/>、エントリ一覧のみ取得する場合は <see langword="false"/></param>
    /// <param name="cancellationToken">キャンセレーショントークン</param>
    /// <returns>お気に入りトラック一覧および永続エントリ一覧を含む取得結果</returns>
    public async Task<LibraryFavoriteTracksResult> GetFavoritesAsync(
        bool includeTracks = true,
        CancellationToken cancellationToken = default)
    {
        var entries = await GetFavoriteEntriesAsync(cancellationToken).ConfigureAwait(false);
        if (!includeTracks)
        {
            return new LibraryFavoriteTracksResult(Array.Empty<Track>(), entries);
        }

        var allTracks = await GetPersistedTracksAsync(cancellationToken).ConfigureAwait(false);
        var matched = LibraryTrackStateHelper.ApplyFavorites(entries, allTracks);
        return new LibraryFavoriteTracksResult(matched, entries);
    }

    private void LogSkippedEmptyFileWarning(string filePath)
    {
        string safeFileName = Path.GetFileName(filePath);
        if (string.IsNullOrWhiteSpace(safeFileName))
        {
            safeFileName = "<unknown>";
        }

        _logger?.Warn($"0 バイトの破損または空の音声ファイルを検出したためスキャン対象からスキップしました (file={safeFileName})。");
    }
}
