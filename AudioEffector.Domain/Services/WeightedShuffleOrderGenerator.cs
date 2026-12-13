using System;
using System.Collections.Generic;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;

namespace AudioEffector.Domain.Services;

/// <summary>
/// シャッフルカスタマイズ設定に応じた順序生成および単曲抽選を行う既定実装クラス
/// </summary>
public sealed class WeightedShuffleOrderGenerator : IShuffleOrderGenerator
{
    private const int RecentWindowSize = 5;
    private const int MaxSampleSize = 96;
    private const double DispersionPenaltyStrength = 6.0;
    private const double ContinuityBonusStrength = 3.5;
    private const double YearPositiveStrength = 3.0;
    private const double YearNegativeStrength = 3.5;
    private const double YearDecayScale = 10.0;
    private const double PlayCountStrength = 3.0;
    private const double MinValidWeight = 1e-12;

    private readonly Random _random;
    private readonly object _randomLock = new();

    private readonly struct TrackWeightInfo
    {
        public Track Track { get; }

        public int ArtistKeyId { get; }

        public int AlbumKeyId { get; }

        public AlbumId AlbumId { get; }

        public uint Year { get; }

        public double LogPlayCount { get; }

        public TrackWeightInfo(
            Track track,
            int artistKeyId,
            int albumKeyId,
            double logPlayCount)
        {
            Track = track;
            ArtistKeyId = artistKeyId;
            AlbumKeyId = albumKeyId;
            AlbumId = track.AlbumId;
            Year = track.Year;
            LogPlayCount = logPlayCount;
        }
    }

    /// <summary>
    /// 指定された乱数生成器で <see cref="WeightedShuffleOrderGenerator"/> を初期化します
    /// </summary>
    /// <param name="random">決定論的テスト用の乱数生成器（未指定時は新規生成）</param>
    public WeightedShuffleOrderGenerator(Random? random = null)
    {
        _random = random ?? new Random();
    }

    /// <inheritdoc />
    public IReadOnlyList<Track> GenerateOrder(ShuffleContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Candidates.Count == 0)
        {
            return Array.Empty<Track>();
        }

        if (context.Candidates.Count == 1)
        {
            return new List<Track>(1) { context.Candidates[0] };
        }

        ShuffleSettings settings = context.Settings;
        IReadOnlyDictionary<TrackId, int>? playCounts = NormalizePlayCounts(context.PlayCounts);
        if (!HasAnyWeights(settings, playCounts))
        {
            return GenerateUniformOrder(context.Candidates);
        }

        bool usePlayCount = settings.PlayCountBalance != 0.0 && playCounts != null;
        IReadOnlyDictionary<TrackId, int>? effectivePlayCounts = usePlayCount ? playCounts : null;
        bool needKeyIds = settings.ArtistAffinity != 0.0 || settings.AlbumAffinity != 0.0;
        var artistIdMap = needKeyIds ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) : null;
        var albumIdMap = settings.AlbumAffinity != 0.0 ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) : null;

        int remainingCount = context.Candidates.Count;
        var pool = new TrackWeightInfo[remainingCount];
        for (int i = 0; i < remainingCount; i++)
        {
            pool[i] = CreateTrackWeightInfo(context.Candidates[i], effectivePlayCounts, artistIdMap, albumIdMap);
        }

        var result = new List<Track>(remainingCount);
        var recentWindow = BuildInitialRecentWindow(context, effectivePlayCounts, artistIdMap, albumIdMap);

        // サンプリング用バッファおよび距離別ペナルティ・ボーナス係数を事前計算してループ内コストを最小化
        var sampleWeights = new double[Math.Min(MaxSampleSize, remainingCount)];
        double[]? artistDispersionWeights = BuildDispersionWeightTable(settings.ArtistAffinity);
        double[]? albumDispersionWeights = BuildDispersionWeightTable(settings.AlbumAffinity);
        double artistContinuityBonus = settings.ArtistAffinity > 0.0
            ? Math.Exp(ContinuityBonusStrength * settings.ArtistAffinity)
            : 1.0;
        double albumContinuityBonus = settings.AlbumAffinity > 0.0
            ? Math.Exp(ContinuityBonusStrength * settings.AlbumAffinity)
            : 1.0;

        lock (_randomLock)
        {
            while (remainingCount > 0)
            {
                if (remainingCount == 1)
                {
                    result.Add(pool[0].Track);
                    break;
                }

                int chosenPoolIndex = SelectWeightedPoolIndexLocked(
                    pool,
                    remainingCount,
                    recentWindow,
                    settings,
                    usePlayCount,
                    sampleWeights,
                    artistDispersionWeights,
                    albumDispersionWeights,
                    artistContinuityBonus,
                    albumContinuityBonus);

                TrackWeightInfo chosen = pool[chosenPoolIndex];
                result.Add(chosen.Track);
                AppendToRecentWindow(recentWindow, in chosen);

                // O(1) でプールから除外（末尾要素と入れ替え）
                remainingCount--;
                pool[chosenPoolIndex] = pool[remainingCount];
            }
        }

        return result;
    }

    /// <inheritdoc />
    public Track? SelectNextTrack(ShuffleContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        int count = context.Candidates.Count;
        if (count == 0)
        {
            return null;
        }

        if (count == 1)
        {
            return context.Candidates[0];
        }

        // 母集団が 2 曲以上ある場合、直前再生曲（CurrentTrack）の即連続当選を回避する
        List<Track> pool = BuildSelectionPoolAvoidingImmediateRepeat(context.Candidates, context.CurrentTrack);
        if (pool.Count == 1)
        {
            return pool[0];
        }

        ShuffleSettings settings = context.Settings;
        IReadOnlyDictionary<TrackId, int>? playCounts = NormalizePlayCounts(context.PlayCounts);
        if (!HasAnyWeights(settings, playCounts))
        {
            lock (_randomLock)
            {
                return pool[_random.Next(pool.Count)];
            }
        }

        bool usePlayCount = settings.PlayCountBalance != 0.0 && playCounts != null;
        IReadOnlyDictionary<TrackId, int>? effectivePlayCounts = usePlayCount ? playCounts : null;
        bool needKeyIds = settings.ArtistAffinity != 0.0 || settings.AlbumAffinity != 0.0;
        var artistIdMap = needKeyIds ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) : null;
        var albumIdMap = settings.AlbumAffinity != 0.0 ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) : null;

        var recentWindow = BuildInitialRecentWindow(context, effectivePlayCounts, artistIdMap, albumIdMap);
        int sampleCapacity = Math.Min(MaxSampleSize, pool.Count);
        var sampled = new TrackWeightInfo[sampleCapacity];
        var sampleWeights = new double[sampleCapacity];
        double[]? artistDispersionWeights = BuildDispersionWeightTable(settings.ArtistAffinity);
        double[]? albumDispersionWeights = BuildDispersionWeightTable(settings.AlbumAffinity);
        double artistContinuityBonus = settings.ArtistAffinity > 0.0
            ? Math.Exp(ContinuityBonusStrength * settings.ArtistAffinity)
            : 1.0;
        double albumContinuityBonus = settings.AlbumAffinity > 0.0
            ? Math.Exp(ContinuityBonusStrength * settings.AlbumAffinity)
            : 1.0;

        lock (_randomLock)
        {
            if (pool.Count > MaxSampleSize)
            {
                for (int i = 0; i < sampleCapacity; i++)
                {
                    int swapIdx = _random.Next(i, pool.Count);
                    (pool[i], pool[swapIdx]) = (pool[swapIdx], pool[i]);
                }
            }

            for (int i = 0; i < sampleCapacity; i++)
            {
                sampled[i] = CreateTrackWeightInfo(pool[i], effectivePlayCounts, artistIdMap, albumIdMap);
            }

            int chosenSampleIndex = SelectWeightedSampleIndexLocked(
                sampled,
                sampleCapacity,
                recentWindow,
                settings,
                usePlayCount,
                sampleWeights,
                artistDispersionWeights,
                albumDispersionWeights,
                artistContinuityBonus,
                albumContinuityBonus);
            return sampled[chosenSampleIndex].Track;
        }
    }

    private static bool HasAnyWeights(ShuffleSettings settings, IReadOnlyDictionary<TrackId, int>? playCounts) =>
        settings.ArtistAffinity != 0.0
        || settings.AlbumAffinity != 0.0
        || settings.YearAffinity != 0.0
        || (settings.PlayCountBalance != 0.0 && playCounts is { Count: > 0 });

    private static IReadOnlyDictionary<TrackId, int>? NormalizePlayCounts(IReadOnlyDictionary<TrackId, int>? playCounts)
    {
        if (playCounts == null || playCounts.Count == 0)
        {
            return null;
        }

        return playCounts;
    }

    private static List<Track> BuildSelectionPoolAvoidingImmediateRepeat(
        IReadOnlyList<Track> candidates,
        Track? currentTrack)
    {
        if (currentTrack == null)
        {
            return new List<Track>(candidates);
        }

        var filtered = new List<Track>(candidates.Count);
        for (int i = 0; i < candidates.Count; i++)
        {
            Track candidate = candidates[i];
            if (!IsSameTrack(candidate, currentTrack))
            {
                filtered.Add(candidate);
            }
        }

        // 全候補が現在曲と同一だった場合のみ元候補へフォールバック
        return filtered.Count > 0 ? filtered : new List<Track>(candidates);
    }

    private static bool IsSameTrack(Track a, Track b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(a.FilePath) && !string.IsNullOrEmpty(b.FilePath))
        {
            return string.Equals(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase);
        }

        return a.Id.Equals(b.Id);
    }

    private List<Track> GenerateUniformOrder(IReadOnlyList<Track> candidates)
    {
        var result = new List<Track>(candidates);
        lock (_randomLock)
        {
            for (int i = result.Count - 1; i > 0; i--)
            {
                int j = _random.Next(i + 1);
                (result[i], result[j]) = (result[j], result[i]);
            }
        }

        return result;
    }

    private static TrackWeightInfo CreateTrackWeightInfo(
        Track track,
        IReadOnlyDictionary<TrackId, int>? playCounts,
        Dictionary<string, int>? artistIdMap,
        Dictionary<string, int>? albumIdMap)
    {
        int artistKeyId = artistIdMap != null
            ? GetOrAddNormalizedKeyId(NormalizeArtistKey(track.Artist), artistIdMap)
            : 0;
        int albumKeyId = albumIdMap != null
            ? GetOrAddNormalizedKeyId(NormalizeAlbumKey(track.Album), albumIdMap)
            : 0;
        double logPlayCount = playCounts != null
            ? Math.Log(1.0 + LookupPlayCount(track, playCounts))
            : 0.0;
        return new TrackWeightInfo(track, artistKeyId, albumKeyId, logPlayCount);
    }

    private static int GetOrAddNormalizedKeyId(string? normalizedKey, Dictionary<string, int> keyIdMap)
    {
        if (normalizedKey == null)
        {
            return 0;
        }

        if (keyIdMap.TryGetValue(normalizedKey, out int existingId))
        {
            return existingId;
        }

        int nextId = keyIdMap.Count + 1;
        keyIdMap[normalizedKey] = nextId;
        return nextId;
    }

    private static double[]? BuildDispersionWeightTable(double affinity)
    {
        if (affinity >= 0.0)
        {
            return null;
        }

        var table = new double[RecentWindowSize + 1];
        table[0] = 1.0;
        for (int distance = 1; distance <= RecentWindowSize; distance++)
        {
            double recency = 1.0 / distance;
            table[distance] = Math.Exp(-DispersionPenaltyStrength * (-affinity) * recency);
        }

        return table;
    }

    private static List<TrackWeightInfo> BuildInitialRecentWindow(
        ShuffleContext context,
        IReadOnlyDictionary<TrackId, int>? playCounts,
        Dictionary<string, int>? artistIdMap,
        Dictionary<string, int>? albumIdMap)
    {
        var window = new List<TrackWeightInfo>(RecentWindowSize + 1);
        int historyCount = context.RecentHistory.Count;
        int startIndex = Math.Max(0, historyCount - RecentWindowSize);
        for (int i = startIndex; i < historyCount; i++)
        {
            Track track = context.RecentHistory[i];
            if (track != null)
            {
                window.Add(CreateTrackWeightInfo(track, playCounts, artistIdMap, albumIdMap));
            }
        }

        if (context.CurrentTrack != null)
        {
            if (window.Count == 0 || !IsSameTrack(window[^1].Track, context.CurrentTrack))
            {
                TrackWeightInfo currentInfo = CreateTrackWeightInfo(context.CurrentTrack, playCounts, artistIdMap, albumIdMap);
                AppendToRecentWindow(window, in currentInfo);
            }
        }

        return window;
    }

    private static void AppendToRecentWindow(List<TrackWeightInfo> window, in TrackWeightInfo track)
    {
        if (window.Count >= RecentWindowSize)
        {
            window.RemoveAt(0);
        }

        window.Add(track);
    }

    private int SelectWeightedPoolIndexLocked(
        TrackWeightInfo[] pool,
        int remainingCount,
        List<TrackWeightInfo> recentWindow,
        ShuffleSettings settings,
        bool usePlayCount,
        double[] sampleWeights,
        double[]? artistDispersionWeights,
        double[]? albumDispersionWeights,
        double artistContinuityBonus,
        double albumContinuityBonus)
    {
        int sampleCount;
        if (remainingCount <= MaxSampleSize)
        {
            sampleCount = remainingCount;
        }
        else
        {
            // 部分 Fisher-Yates により重複なく MaxSampleSize 件を O(K) でサンプリング
            sampleCount = MaxSampleSize;
            for (int i = 0; i < sampleCount; i++)
            {
                int swapIdx = _random.Next(i, remainingCount);
                (pool[i], pool[swapIdx]) = (pool[swapIdx], pool[i]);
            }
        }

        return SelectWeightedSampleIndexLocked(
            pool,
            sampleCount,
            recentWindow,
            settings,
            usePlayCount,
            sampleWeights,
            artistDispersionWeights,
            albumDispersionWeights,
            artistContinuityBonus,
            albumContinuityBonus);
    }

    private int SelectWeightedSampleIndexLocked(
        TrackWeightInfo[] samples,
        int sampleCount,
        List<TrackWeightInfo> recentWindow,
        ShuffleSettings settings,
        bool usePlayCount,
        double[] sampleWeights,
        double[]? artistDispersionWeights,
        double[]? albumDispersionWeights,
        double artistContinuityBonus,
        double albumContinuityBonus)
    {
        // 再生回数バランス有効時はサンプル内の最大対数再生回数を算出
        double maxLogPlayCount = 0.0;
        if (usePlayCount)
        {
            for (int i = 0; i < sampleCount; i++)
            {
                double logPlay = samples[i].LogPlayCount;
                if (logPlay > maxLogPlayCount)
                {
                    maxLogPlayCount = logPlay;
                }
            }
        }

        double totalWeight = 0.0;
        for (int i = 0; i < sampleCount; i++)
        {
            double weight = ComputeCandidateWeight(
                in samples[i],
                recentWindow,
                settings,
                usePlayCount,
                maxLogPlayCount,
                artistDispersionWeights,
                albumDispersionWeights,
                artistContinuityBonus,
                albumContinuityBonus);
            if (!double.IsFinite(weight) || weight <= 0.0)
            {
                weight = MinValidWeight;
            }

            sampleWeights[i] = weight;
            totalWeight += weight;
        }

        if (!double.IsFinite(totalWeight) || totalWeight <= 0.0)
        {
            return _random.Next(sampleCount);
        }

        double target = _random.NextDouble() * totalWeight;
        double cumulative = 0.0;
        for (int i = 0; i < sampleCount; i++)
        {
            cumulative += sampleWeights[i];
            if (target < cumulative)
            {
                return i;
            }
        }

        return sampleCount - 1;
    }

    private static double ComputeCandidateWeight(
        in TrackWeightInfo candidate,
        List<TrackWeightInfo> recentWindow,
        ShuffleSettings settings,
        bool usePlayCount,
        double maxLogPlayCount,
        double[]? artistDispersionWeights,
        double[]? albumDispersionWeights,
        double artistContinuityBonus,
        double albumContinuityBonus)
    {
        double weight = 1.0;

        if (recentWindow.Count > 0)
        {
            if (settings.ArtistAffinity != 0.0)
            {
                weight *= ComputeArtistWeight(in candidate, recentWindow, artistDispersionWeights, artistContinuityBonus);
            }

            if (settings.AlbumAffinity != 0.0)
            {
                weight *= ComputeAlbumWeight(in candidate, recentWindow, albumDispersionWeights, albumContinuityBonus);
            }

            if (settings.YearAffinity != 0.0)
            {
                weight *= ComputeYearWeight(candidate.Year, recentWindow[^1].Year, settings.YearAffinity);
            }
        }

        if (usePlayCount && maxLogPlayCount > 0.0)
        {
            weight *= ComputePlayCountWeight(candidate.LogPlayCount, maxLogPlayCount, settings.PlayCountBalance);
        }

        return weight;
    }

    private static double ComputePlayCountWeight(
        double logPlayCount,
        double maxLogPlayCount,
        double playCountBalance)
    {
        double normalized = logPlayCount / maxLogPlayCount;

        return playCountBalance > 0.0
            ? Math.Exp(PlayCountStrength * playCountBalance * normalized)
            : Math.Exp(PlayCountStrength * (-playCountBalance) * (1.0 - normalized));
    }

    private static int LookupPlayCount(Track track, IReadOnlyDictionary<TrackId, int> playCounts)
    {
        if (track.Id.Value == Guid.Empty)
        {
            return 0;
        }

        return playCounts.TryGetValue(track.Id, out int count) && count > 0
            ? count
            : 0;
    }

    private static double ComputeArtistWeight(
        in TrackWeightInfo candidate,
        List<TrackWeightInfo> recentWindow,
        double[]? dispersionWeights,
        double continuityBonus)
    {
        int candidateArtistId = candidate.ArtistKeyId;
        if (candidateArtistId == 0)
        {
            return 1.0;
        }

        if (dispersionWeights != null)
        {
            int minDistance = FindMinArtistDistance(candidateArtistId, recentWindow);
            return dispersionWeights[minDistance];
        }

        int previousArtistId = recentWindow[^1].ArtistKeyId;
        return previousArtistId != 0 && candidateArtistId == previousArtistId
            ? continuityBonus
            : 1.0;
    }

    private static double ComputeAlbumWeight(
        in TrackWeightInfo candidate,
        List<TrackWeightInfo> recentWindow,
        double[]? dispersionWeights,
        double continuityBonus)
    {
        if (candidate.AlbumKeyId == 0)
        {
            return 1.0;
        }

        if (dispersionWeights != null)
        {
            int minDistance = FindMinAlbumDistance(in candidate, recentWindow);
            return dispersionWeights[minDistance];
        }

        return AreSameAlbum(in candidate, recentWindow[^1])
            ? continuityBonus
            : 1.0;
    }

    private static double ComputeYearWeight(uint candidateYear, uint previousYear, double yearAffinity)
    {
        if (candidateYear == 0 || previousYear == 0)
        {
            return 1.0;
        }

        double deltaYears = Math.Abs((double)candidateYear - previousYear);
        double proximity = Math.Exp(-deltaYears / YearDecayScale);

        return yearAffinity > 0.0
            ? Math.Exp(YearPositiveStrength * yearAffinity * proximity)
            : Math.Exp(-YearNegativeStrength * (-yearAffinity) * proximity);
    }

    private static int FindMinArtistDistance(int candidateArtistId, List<TrackWeightInfo> recentWindow)
    {
        for (int i = recentWindow.Count - 1; i >= 0; i--)
        {
            int recentArtistId = recentWindow[i].ArtistKeyId;
            if (recentArtistId != 0 && candidateArtistId == recentArtistId)
            {
                return recentWindow.Count - i;
            }
        }

        return 0;
    }

    private static int FindMinAlbumDistance(in TrackWeightInfo candidate, List<TrackWeightInfo> recentWindow)
    {
        for (int i = recentWindow.Count - 1; i >= 0; i--)
        {
            if (AreSameAlbum(in candidate, recentWindow[i]))
            {
                return recentWindow.Count - i;
            }
        }

        return 0;
    }

    private static string? NormalizeArtistKey(string? artist)
    {
        if (string.IsNullOrWhiteSpace(artist))
        {
            return null;
        }

        string trimmed = artist.Trim();
        return string.Equals(trimmed, "Unknown Artist", StringComparison.OrdinalIgnoreCase)
            ? null
            : trimmed;
    }

    private static string? NormalizeAlbumKey(string? album)
    {
        if (string.IsNullOrWhiteSpace(album))
        {
            return null;
        }

        string trimmed = album.Trim();
        return string.Equals(trimmed, "Unknown Album", StringComparison.OrdinalIgnoreCase)
            ? null
            : trimmed;
    }

    private static bool AreSameAlbum(in TrackWeightInfo a, in TrackWeightInfo b)
    {
        if (a.AlbumKeyId == 0 || b.AlbumKeyId == 0)
        {
            return false;
        }

        if (a.AlbumId != default && a.AlbumId == b.AlbumId)
        {
            return true;
        }

        if (a.AlbumKeyId != b.AlbumKeyId)
        {
            return false;
        }

        return a.ArtistKeyId == 0
            || b.ArtistKeyId == 0
            || a.ArtistKeyId == b.ArtistKeyId;
    }
}
