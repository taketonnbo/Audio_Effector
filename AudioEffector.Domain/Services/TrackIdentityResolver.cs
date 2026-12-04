using System;
using System.Collections.Generic;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Services;

/// <summary>
/// 既存登録済みトラック群（オフライン含む全件）とスキャン候補トラック群を多段照合し、
/// 1対1の排他割当で永続的な <see cref="TrackId"/> を解決するドメインサービス
/// </summary>
public static class TrackIdentityResolver
{
    /// <summary>
    /// フォーマット差し替え等による軽微な再生時間差を許容するしきい値（秒）
    /// </summary>
    public const double DURATION_TOLERANCE_SECONDS = 5.0;

    private const string UNKNOWN_ARTIST = "Unknown Artist";
    private const string UNKNOWN_ALBUM = "Unknown Album";

    private readonly record struct MetadataKey(string Title, string Artist, string Album);

    private sealed class MetadataKeyComparer : IEqualityComparer<MetadataKey>
    {
        public static readonly MetadataKeyComparer INSTANCE = new();

        public bool Equals(MetadataKey x, MetadataKey y) =>
            string.Equals(x.Title, y.Title, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.Artist, y.Artist, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.Album, y.Album, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(MetadataKey obj) => HashCode.Combine(
            StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Title),
            StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Artist),
            StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Album));
    }

    /// <summary>
    /// 既存登録済みトラック群とスキャン候補トラック群を 5 段階の優先順位で排他照合し、各候補の永続 <see cref="TrackId"/> を解決します。
    /// </summary>
    /// <param name="existingTracks">リポジトリに永続化されている既存トラック一覧（オフライン含む全件）</param>
    /// <param name="scannedCandidates">今回のスキャンで検出された候補トラック一覧</param>
    /// <param name="fileExistsChecker">旧パスに別ファイルが現存するかを判定するデリゲート（任意。未指定時はスキャン候補パス集合のみで判定）</param>
    /// <param name="preClaimedIds">今回の差分スキャン対象外だが既に別パスで維持されている既存 TrackId 集合（任意。コピー追加時の横取り防止用）</param>
    /// <returns>入力候補と同じ順序で並んだ同一性解決結果一覧</returns>
    public static IReadOnlyList<TrackIdentityResolution> Resolve(
        IReadOnlyList<Track> existingTracks,
        IReadOnlyList<Track> scannedCandidates,
        Func<string, bool>? fileExistsChecker = null,
        IReadOnlySet<TrackId>? preClaimedIds = null)
    {
        ArgumentNullException.ThrowIfNull(existingTracks);
        ArgumentNullException.ThrowIfNull(scannedCandidates);

        if (scannedCandidates.Count == 0)
        {
            return Array.Empty<TrackIdentityResolution>();
        }

        // 既存トラック群の事前インデックス構築
        var existingByPath = new Dictionary<string, List<Track>>(existingTracks.Count, StringComparer.OrdinalIgnoreCase);
        var existingByHash = new Dictionary<AudioContentHash, List<Track>>(existingTracks.Count);
        var existingByMetadata = new Dictionary<MetadataKey, List<Track>>(existingTracks.Count, MetadataKeyComparer.INSTANCE);
        var existingUntaggedByTitle = new Dictionary<string, List<Track>>(existingTracks.Count, StringComparer.OrdinalIgnoreCase);
        var allExistingIds = new HashSet<TrackId>(existingTracks.Count);

        foreach (Track existing in existingTracks)
        {
            if (existing is null)
            {
                continue;
            }

            allExistingIds.Add(existing.Id);

            string normalizedPath = NormalizeText(existing.FilePath);
            if (!string.IsNullOrEmpty(normalizedPath))
            {
                AddToIndex(existingByPath, normalizedPath, existing);
            }

            if (existing.ContentHash.HasValue)
            {
                AddToIndex(existingByHash, existing.ContentHash.Value, existing);
            }

            if (HasSufficientMetadata(existing))
            {
                var key = CreateMetadataKey(existing);
                AddToIndex(existingByMetadata, key, existing);
            }
            else
            {
                string normalizedTitle = NormalizeText(existing.Title);
                if (!string.IsNullOrEmpty(normalizedTitle))
                {
                    AddToIndex(existingUntaggedByTitle, normalizedTitle, existing);
                }
            }
        }

        var scannedPathSet = new HashSet<string>(scannedCandidates.Count, StringComparer.OrdinalIgnoreCase);
        foreach (Track candidate in scannedCandidates)
        {
            if (candidate is not null && !string.IsNullOrWhiteSpace(candidate.FilePath))
            {
                scannedPathSet.Add(NormalizeText(candidate.FilePath));
            }
        }

        var results = new TrackIdentityResolution?[scannedCandidates.Count];
        var claimedIds = preClaimedIds is not null
            ? new HashSet<TrackId>(preClaimedIds)
            : new HashSet<TrackId>(scannedCandidates.Count);

        // Stage 1: 既存 FilePath 完全一致
        for (int i = 0; i < scannedCandidates.Count; i++)
        {
            Track candidate = scannedCandidates[i];
            string normalizedPath = NormalizeText(candidate.FilePath);
            if (string.IsNullOrEmpty(normalizedPath) || !existingByPath.TryGetValue(normalizedPath, out var pathMatches))
            {
                continue;
            }

            Track? matched = SelectBestPathMatch(pathMatches, claimedIds);
            if (matched is not null)
            {
                claimedIds.Add(matched.Id);
                results[i] = new TrackIdentityResolution(candidate, matched.Id, matched.AlbumId, TrackIdentityMatchStage.FilePath);
            }
        }

        // Stage 2: AudioContentHash（音声コンテンツハッシュ）一致
        for (int i = 0; i < scannedCandidates.Count; i++)
        {
            if (results[i] is not null)
            {
                continue;
            }

            Track candidate = scannedCandidates[i];
            if (!candidate.ContentHash.HasValue || !existingByHash.TryGetValue(candidate.ContentHash.Value, out var hashMatches))
            {
                continue;
            }

            Track? matched = SelectBestHashMatch(candidate, hashMatches, claimedIds, scannedPathSet, fileExistsChecker);
            if (matched is not null)
            {
                claimedIds.Add(matched.Id);
                results[i] = new TrackIdentityResolution(candidate, matched.Id, matched.AlbumId, TrackIdentityMatchStage.ContentHash);
            }
        }

        // Stage 3: 有効メタデータ一致（Title + Artist + Album + TrackNumber 互換 + Duration ±5秒以内）
        for (int i = 0; i < scannedCandidates.Count; i++)
        {
            if (results[i] is not null)
            {
                continue;
            }

            Track candidate = scannedCandidates[i];
            if (!HasSufficientMetadata(candidate))
            {
                continue;
            }

            var key = CreateMetadataKey(candidate);
            if (!existingByMetadata.TryGetValue(key, out var metadataMatches))
            {
                continue;
            }

            Track? matched = SelectBestMetadataMatch(candidate, metadataMatches, claimedIds, scannedPathSet, fileExistsChecker);
            if (matched is not null)
            {
                claimedIds.Add(matched.Id);
                results[i] = new TrackIdentityResolution(candidate, matched.Id, matched.AlbumId, TrackIdentityMatchStage.Metadata);
            }
        }

        // Stage 4: タグ未設定曲フォールバック（Title + Duration ±5秒以内。旧パスに別ファイルが現存する場合は除外）
        for (int i = 0; i < scannedCandidates.Count; i++)
        {
            if (results[i] is not null)
            {
                continue;
            }

            Track candidate = scannedCandidates[i];
            if (HasSufficientMetadata(candidate))
            {
                continue;
            }

            string normalizedTitle = NormalizeText(candidate.Title);
            if (string.IsNullOrEmpty(normalizedTitle) || !existingUntaggedByTitle.TryGetValue(normalizedTitle, out var titleMatches))
            {
                continue;
            }

            Track? matched = SelectBestUntaggedMatch(candidate, titleMatches, claimedIds, scannedPathSet, fileExistsChecker);
            if (matched is not null)
            {
                claimedIds.Add(matched.Id);
                results[i] = new TrackIdentityResolution(candidate, matched.Id, matched.AlbumId, TrackIdentityMatchStage.UntaggedFallback);
            }
        }

        // Stage 5: いずれにも一致しない場合は新規 TrackId を割り当て（既存・既割当との衝突を完全防止）
        var finalResults = new List<TrackIdentityResolution>(scannedCandidates.Count);
        for (int i = 0; i < scannedCandidates.Count; i++)
        {
            if (results[i] is not null)
            {
                finalResults.Add(results[i]!);
                continue;
            }

            Track candidate = scannedCandidates[i];
            TrackId assignedId = (!allExistingIds.Contains(candidate.Id) && !claimedIds.Contains(candidate.Id))
                ? candidate.Id
                : TrackId.New();

            while (allExistingIds.Contains(assignedId) || claimedIds.Contains(assignedId))
            {
                assignedId = TrackId.New();
            }

            claimedIds.Add(assignedId);
            finalResults.Add(new TrackIdentityResolution(candidate, assignedId, null, TrackIdentityMatchStage.NewlyAssigned));
        }

        return finalResults;
    }

    /// <summary>
    /// 解決結果の <see cref="TrackId"/> および <see cref="AlbumId"/> を候補トラックへ適用したインスタンスを返します。
    /// </summary>
    /// <param name="resolution">同一性解決結果</param>
    /// <returns>解決済み ID と利用可能状態が反映されたトラックエンティティ</returns>
    public static Track ApplyResolution(TrackIdentityResolution resolution)
    {
        ArgumentNullException.ThrowIfNull(resolution);

        Track source = resolution.Candidate;
        AlbumId targetAlbumId = resolution.MatchedAlbumId ?? source.AlbumId;

        if (source.Id.Equals(resolution.ResolvedTrackId) && source.AlbumId.Equals(targetAlbumId))
        {
            source.MarkAvailable();
            return source;
        }

        return new Track(
            id: resolution.ResolvedTrackId,
            filePath: AudioPath.Create(source.FilePath),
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
            albumId: targetAlbumId,
            albumArtist: source.AlbumArtist,
            fileLastWriteTimeUtc: source.FileLastWriteTimeUtc,
            fileSizeBytes: source.FileSizeBytes,
            contentHash: source.ContentHash,
            isAvailable: true);
    }

    /// <summary>
    /// トラックがメタデータ照合（Stage 3）に十分なタグ情報を保持しているかを判定します。
    /// </summary>
    /// <param name="track">判定対象のトラック</param>
    /// <returns>Title・Artist・Album が有効値（Unknown 既定値以外）の場合は true</returns>
    public static bool HasSufficientMetadata(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);

        string title = NormalizeText(track.Title);
        string artist = NormalizeText(track.Artist);
        string album = NormalizeText(track.Album);

        if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(artist) || string.IsNullOrEmpty(album))
        {
            return false;
        }

        return !string.Equals(artist, UNKNOWN_ARTIST, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(album, UNKNOWN_ALBUM, StringComparison.OrdinalIgnoreCase);
    }

    private static Track? SelectBestPathMatch(List<Track> matches, HashSet<TrackId> claimedIds)
    {
        Track? best = null;
        foreach (Track existing in matches)
        {
            if (claimedIds.Contains(existing.Id))
            {
                continue;
            }

            if (best is null || (!best.IsAvailable && existing.IsAvailable))
            {
                best = existing;
            }
        }

        return best;
    }

    private static Track? SelectBestHashMatch(
        Track candidate,
        List<Track> matches,
        HashSet<TrackId> claimedIds,
        HashSet<string> scannedPathSet,
        Func<string, bool>? fileExistsChecker)
    {
        Track? best = null;
        int bestScore = int.MinValue;

        foreach (Track existing in matches)
        {
            if (claimedIds.Contains(existing.Id))
            {
                continue;
            }

            // 同一ファイルのコピーが複数ある場合、旧パスが既に消滅している既存レコードを優先して引き継ぐ
            bool oldPathOccupied = IsOldPathOccupied(existing.FilePath, scannedPathSet, fileExistsChecker);
            int score = oldPathOccupied ? 0 : 100;
            if (string.Equals(NormalizeText(existing.Title), NormalizeText(candidate.Title), StringComparison.OrdinalIgnoreCase))
            {
                score += 10;
            }

            if (IsDurationCompatible(candidate.Duration, existing.Duration))
            {
                score += 5;
            }

            if (best is null || score > bestScore)
            {
                best = existing;
                bestScore = score;
            }
        }

        return best;
    }

    private static Track? SelectBestMetadataMatch(
        Track candidate,
        List<Track> matches,
        HashSet<TrackId> claimedIds,
        HashSet<string> scannedPathSet,
        Func<string, bool>? fileExistsChecker)
    {
        Track? best = null;
        int bestRank = int.MaxValue;
        double bestDurationDiff = double.MaxValue;

        foreach (Track existing in matches)
        {
            if (claimedIds.Contains(existing.Id))
            {
                continue;
            }

            if (!IsTrackNumberCompatible(candidate.TrackNumber, existing.TrackNumber))
            {
                continue;
            }

            if (!IsDurationCompatible(candidate.Duration, existing.Duration))
            {
                continue;
            }

            bool exactTrackNumber = candidate.TrackNumber > 0 && candidate.TrackNumber == existing.TrackNumber;
            bool oldPathOccupied = IsOldPathOccupied(existing.FilePath, scannedPathSet, fileExistsChecker);
            int rank = (oldPathOccupied ? 10 : 0) + (exactTrackNumber ? 0 : 1);
            double durationDiff = Math.Abs(candidate.Duration.TotalSeconds - existing.Duration.TotalSeconds);

            if (best is null || rank < bestRank || (rank == bestRank && durationDiff < bestDurationDiff))
            {
                best = existing;
                bestRank = rank;
                bestDurationDiff = durationDiff;
            }
        }

        return best;
    }

    private static Track? SelectBestUntaggedMatch(
        Track candidate,
        List<Track> matches,
        HashSet<TrackId> claimedIds,
        HashSet<string> scannedPathSet,
        Func<string, bool>? fileExistsChecker)
    {
        Track? best = null;
        double bestDurationDiff = double.MaxValue;

        foreach (Track existing in matches)
        {
            if (claimedIds.Contains(existing.Id))
            {
                continue;
            }

            // 旧パスに別ファイルが現存している場合は誤マッチ防止のため除外
            if (IsOldPathOccupied(existing.FilePath, scannedPathSet, fileExistsChecker))
            {
                continue;
            }

            if (!IsDurationCompatible(candidate.Duration, existing.Duration))
            {
                continue;
            }

            double durationDiff = Math.Abs(candidate.Duration.TotalSeconds - existing.Duration.TotalSeconds);
            if (best is null || durationDiff < bestDurationDiff)
            {
                best = existing;
                bestDurationDiff = durationDiff;
            }
        }

        return best;
    }

    private static bool IsOldPathOccupied(
        string existingFilePath,
        HashSet<string> scannedPathSet,
        Func<string, bool>? fileExistsChecker)
    {
        string normalizedPath = NormalizeText(existingFilePath);
        if (string.IsNullOrEmpty(normalizedPath))
        {
            return false;
        }

        if (scannedPathSet.Contains(normalizedPath))
        {
            return true;
        }

        if (fileExistsChecker is not null)
        {
            try
            {
                return fileExistsChecker(existingFilePath);
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    private static bool IsTrackNumberCompatible(uint left, uint right) =>
        left == 0 || right == 0 || left == right;

    private static bool IsDurationCompatible(TimeSpan left, TimeSpan right)
    {
        double leftSeconds = left.TotalSeconds > 0 ? left.TotalSeconds : 0;
        double rightSeconds = right.TotalSeconds > 0 ? right.TotalSeconds : 0;

        if (leftSeconds <= 0 || rightSeconds <= 0)
        {
            return Math.Abs(leftSeconds - rightSeconds) <= DURATION_TOLERANCE_SECONDS;
        }

        return Math.Abs(leftSeconds - rightSeconds) <= DURATION_TOLERANCE_SECONDS;
    }

    private static MetadataKey CreateMetadataKey(Track track) => new(
        NormalizeText(track.Title),
        NormalizeText(track.Artist),
        NormalizeText(track.Album));

    private static string NormalizeText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

    private static void AddToIndex<TKey>(Dictionary<TKey, List<Track>> index, TKey key, Track track)
        where TKey : notnull
    {
        if (!index.TryGetValue(key, out List<Track>? list))
        {
            list = new List<Track>(1);
            index[key] = list;
        }

        list.Add(track);
    }
}

/// <summary>
/// 多段照合によって確定した楽曲同一性のマッチ段階
/// </summary>
public enum TrackIdentityMatchStage
{
    /// <summary>
    /// Stage 1: 既存 FilePath の完全一致
    /// </summary>
    FilePath,

    /// <summary>
    /// Stage 2: AudioContentHash（音声コンテンツハッシュ）の一致
    /// </summary>
    ContentHash,

    /// <summary>
    /// Stage 3: 有効メタデータ（Title + Artist + Album + TrackNumber 互換 + Duration ±5秒以内）の一致
    /// </summary>
    Metadata,

    /// <summary>
    /// Stage 4: タグ未設定曲フォールバック（Title + Duration ±5秒以内、旧パスに別ファイル非現存）の一致
    /// </summary>
    UntaggedFallback,

    /// <summary>
    /// Stage 5: いずれにも一致せず新規 TrackId を割り当て
    /// </summary>
    NewlyAssigned,
}

/// <summary>
/// 単一スキャン候補トラックに対する同一性解決結果
/// </summary>
/// <param name="Candidate">元のスキャン候補トラック</param>
/// <param name="ResolvedTrackId">解決された永続 TrackId</param>
/// <param name="MatchedAlbumId">既存トラックに一致した場合の既存 AlbumId（新規時は null）</param>
/// <param name="MatchStage">一致した照合段階</param>
public sealed record TrackIdentityResolution(
    Track Candidate,
    TrackId ResolvedTrackId,
    AlbumId? MatchedAlbumId,
    TrackIdentityMatchStage MatchStage);
