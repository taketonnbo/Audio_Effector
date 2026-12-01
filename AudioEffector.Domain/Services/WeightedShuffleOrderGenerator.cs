using System;
using System.Collections.Generic;
using AudioEffector.Domain.Entities;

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
        Dictionary<string, int>? playCounts = NormalizePlayCounts(context.PlayCounts);
        if (!HasAnyWeights(settings, playCounts))
        {
            return GenerateUniformOrder(context.Candidates);
        }

        var pool = new List<Track>(context.Candidates);
        int remainingCount = pool.Count;
        var result = new List<Track>(remainingCount);
        var recentWindow = BuildInitialRecentWindow(context);

        // サンプリング用バッファを再利用してアロケーションを最小化
        var sampleIndices = new int[Math.Min(MaxSampleSize, remainingCount)];
        var sampleWeights = new double[sampleIndices.Length];

        lock (_randomLock)
        {
            while (remainingCount > 0)
            {
                if (remainingCount == 1)
                {
                    result.Add(pool[0]);
                    break;
                }

                int chosenPoolIndex = SelectWeightedPoolIndexLocked(
                    pool,
                    remainingCount,
                    recentWindow,
                    settings,
                    playCounts,
                    sampleIndices,
                    sampleWeights);

                Track chosen = pool[chosenPoolIndex];
                result.Add(chosen);
                AppendToRecentWindow(recentWindow, chosen);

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
        Dictionary<string, int>? playCounts = NormalizePlayCounts(context.PlayCounts);
        if (!HasAnyWeights(settings, playCounts))
        {
            lock (_randomLock)
            {
                return pool[_random.Next(pool.Count)];
            }
        }

        var recentWindow = BuildInitialRecentWindow(context);
        int sampleCapacity = Math.Min(MaxSampleSize, pool.Count);
        var sampleIndices = new int[sampleCapacity];
        var sampleWeights = new double[sampleCapacity];

        lock (_randomLock)
        {
            int chosenPoolIndex = SelectWeightedPoolIndexLocked(
                pool,
                pool.Count,
                recentWindow,
                settings,
                playCounts,
                sampleIndices,
                sampleWeights);
            return pool[chosenPoolIndex];
        }
    }

    private static bool HasAnyWeights(ShuffleSettings settings, Dictionary<string, int>? playCounts) =>
        settings.ArtistAffinity != 0.0
        || settings.AlbumAffinity != 0.0
        || settings.YearAffinity != 0.0
        || (settings.PlayCountBalance != 0.0 && playCounts is { Count: > 0 });

    private static Dictionary<string, int>? NormalizePlayCounts(IReadOnlyDictionary<string, int>? playCounts)
    {
        if (playCounts == null || playCounts.Count == 0)
        {
            return null;
        }

        if (playCounts is Dictionary<string, int> dict && dict.Comparer.Equals(StringComparer.OrdinalIgnoreCase))
        {
            return dict;
        }

        var normalized = new Dictionary<string, int>(playCounts.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in playCounts)
        {
            if (!string.IsNullOrWhiteSpace(kvp.Key))
            {
                normalized[kvp.Key] = Math.Max(0, kvp.Value);
            }
        }

        return normalized;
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

    private static List<Track> BuildInitialRecentWindow(ShuffleContext context)
    {
        var window = new List<Track>(RecentWindowSize + 1);
        int historyCount = context.RecentHistory.Count;
        int startIndex = Math.Max(0, historyCount - RecentWindowSize);
        for (int i = startIndex; i < historyCount; i++)
        {
            Track track = context.RecentHistory[i];
            if (track != null)
            {
                window.Add(track);
            }
        }

        if (context.CurrentTrack != null)
        {
            if (window.Count == 0 || !IsSameTrack(window[^1], context.CurrentTrack))
            {
                AppendToRecentWindow(window, context.CurrentTrack);
            }
        }

        return window;
    }

    private static void AppendToRecentWindow(List<Track> window, Track track)
    {
        if (window.Count >= RecentWindowSize)
        {
            window.RemoveAt(0);
        }

        window.Add(track);
    }

    private int SelectWeightedPoolIndexLocked(
        List<Track> pool,
        int remainingCount,
        List<Track> recentWindow,
        ShuffleSettings settings,
        Dictionary<string, int>? playCounts,
        int[] sampleIndices,
        double[] sampleWeights)
    {
        int sampleCount;
        if (remainingCount <= MaxSampleSize)
        {
            sampleCount = remainingCount;
            for (int i = 0; i < sampleCount; i++)
            {
                sampleIndices[i] = i;
            }
        }
        else
        {
            // 部分 Fisher-Yates により重複なく MaxSampleSize 件を O(K) でサンプリング
            sampleCount = MaxSampleSize;
            for (int i = 0; i < sampleCount; i++)
            {
                int swapIdx = _random.Next(i, remainingCount);
                (pool[i], pool[swapIdx]) = (pool[swapIdx], pool[i]);
                sampleIndices[i] = i;
            }
        }

        // 再生回数バランス有効時はサンプル内の最大対数再生回数を算出
        double maxLogPlayCount = 0.0;
        if (settings.PlayCountBalance != 0.0 && playCounts != null)
        {
            for (int i = 0; i < sampleCount; i++)
            {
                double logPlay = Math.Log(1.0 + LookupPlayCount(pool[sampleIndices[i]], playCounts));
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
                pool[sampleIndices[i]],
                recentWindow,
                settings,
                playCounts,
                maxLogPlayCount);
            if (!double.IsFinite(weight) || weight <= 0.0)
            {
                weight = MinValidWeight;
            }

            sampleWeights[i] = weight;
            totalWeight += weight;
        }

        if (!double.IsFinite(totalWeight) || totalWeight <= 0.0)
        {
            return sampleIndices[_random.Next(sampleCount)];
        }

        double target = _random.NextDouble() * totalWeight;
        double cumulative = 0.0;
        for (int i = 0; i < sampleCount; i++)
        {
            cumulative += sampleWeights[i];
            if (target < cumulative)
            {
                return sampleIndices[i];
            }
        }

        return sampleIndices[sampleCount - 1];
    }

    private static double ComputeCandidateWeight(
        Track candidate,
        List<Track> recentWindow,
        ShuffleSettings settings,
        Dictionary<string, int>? playCounts,
        double maxLogPlayCount)
    {
        double weight = 1.0;

        if (recentWindow.Count > 0)
        {
            if (settings.ArtistAffinity != 0.0)
            {
                weight *= ComputeArtistWeight(candidate, recentWindow, settings.ArtistAffinity);
            }

            if (settings.AlbumAffinity != 0.0)
            {
                weight *= ComputeAlbumWeight(candidate, recentWindow, settings.AlbumAffinity);
            }

            if (settings.YearAffinity != 0.0)
            {
                weight *= ComputeYearWeight(candidate, recentWindow[^1], settings.YearAffinity);
            }
        }

        if (settings.PlayCountBalance != 0.0 && playCounts != null && maxLogPlayCount > 0.0)
        {
            weight *= ComputePlayCountWeight(candidate, playCounts, maxLogPlayCount, settings.PlayCountBalance);
        }

        return weight;
    }

    private static double ComputePlayCountWeight(
        Track candidate,
        Dictionary<string, int> playCounts,
        double maxLogPlayCount,
        double playCountBalance)
    {
        int playCount = LookupPlayCount(candidate, playCounts);
        double normalized = Math.Log(1.0 + playCount) / maxLogPlayCount;

        return playCountBalance > 0.0
            ? Math.Exp(PlayCountStrength * playCountBalance * normalized)
            : Math.Exp(PlayCountStrength * (-playCountBalance) * (1.0 - normalized));
    }

    private static int LookupPlayCount(Track track, Dictionary<string, int> playCounts)
    {
        if (string.IsNullOrEmpty(track.FilePath))
        {
            return 0;
        }

        return playCounts.TryGetValue(track.FilePath, out int count) && count > 0
            ? count
            : 0;
    }

    private static double ComputeArtistWeight(
        Track candidate,
        IReadOnlyList<Track> recentWindow,
        double artistAffinity)
    {
        string? candidateArtist = NormalizeArtistKey(candidate.Artist);
        if (candidateArtist == null)
        {
            return 1.0;
        }

        if (artistAffinity < 0.0)
        {
            int minDistance = FindMinArtistDistance(candidateArtist, recentWindow);
            if (minDistance > 0)
            {
                double recency = 1.0 / minDistance;
                return Math.Exp(-DispersionPenaltyStrength * (-artistAffinity) * recency);
            }

            return 1.0;
        }

        string? previousArtist = NormalizeArtistKey(recentWindow[^1].Artist);
        if (previousArtist != null
            && string.Equals(candidateArtist, previousArtist, StringComparison.OrdinalIgnoreCase))
        {
            return Math.Exp(ContinuityBonusStrength * artistAffinity);
        }

        return 1.0;
    }

    private static double ComputeAlbumWeight(
        Track candidate,
        IReadOnlyList<Track> recentWindow,
        double albumAffinity)
    {
        if (NormalizeAlbumKey(candidate.Album) == null)
        {
            return 1.0;
        }

        if (albumAffinity < 0.0)
        {
            int minDistance = FindMinAlbumDistance(candidate, recentWindow);
            if (minDistance > 0)
            {
                double recency = 1.0 / minDistance;
                return Math.Exp(-DispersionPenaltyStrength * (-albumAffinity) * recency);
            }

            return 1.0;
        }

        if (AreSameAlbum(candidate, recentWindow[^1]))
        {
            return Math.Exp(ContinuityBonusStrength * albumAffinity);
        }

        return 1.0;
    }

    private static double ComputeYearWeight(Track candidate, Track previousTrack, double yearAffinity)
    {
        if (candidate.Year == 0 || previousTrack.Year == 0)
        {
            return 1.0;
        }

        double deltaYears = Math.Abs((double)candidate.Year - previousTrack.Year);
        double proximity = Math.Exp(-deltaYears / YearDecayScale);

        return yearAffinity > 0.0
            ? Math.Exp(YearPositiveStrength * yearAffinity * proximity)
            : Math.Exp(-YearNegativeStrength * (-yearAffinity) * proximity);
    }

    private static int FindMinArtistDistance(string candidateArtist, IReadOnlyList<Track> recentWindow)
    {
        for (int i = recentWindow.Count - 1; i >= 0; i--)
        {
            string? recentArtist = NormalizeArtistKey(recentWindow[i].Artist);
            if (recentArtist != null
                && string.Equals(candidateArtist, recentArtist, StringComparison.OrdinalIgnoreCase))
            {
                return recentWindow.Count - i;
            }
        }

        return 0;
    }

    private static int FindMinAlbumDistance(Track candidate, IReadOnlyList<Track> recentWindow)
    {
        for (int i = recentWindow.Count - 1; i >= 0; i--)
        {
            if (AreSameAlbum(candidate, recentWindow[i]))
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

    private static bool AreSameAlbum(Track a, Track b)
    {
        string? albumA = NormalizeAlbumKey(a.Album);
        string? albumB = NormalizeAlbumKey(b.Album);
        if (albumA == null || albumB == null)
        {
            return false;
        }

        if (a.AlbumId != default && a.AlbumId == b.AlbumId)
        {
            return true;
        }

        if (!string.Equals(albumA, albumB, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string? artistA = NormalizeArtistKey(a.Artist);
        string? artistB = NormalizeArtistKey(b.Artist);
        return artistA == null
            || artistB == null
            || string.Equals(artistA, artistB, StringComparison.OrdinalIgnoreCase);
    }
}
