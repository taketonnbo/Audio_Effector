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
        if (!HasAffinityWeights(settings))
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

        ShuffleSettings settings = context.Settings;
        if (!HasAffinityWeights(settings))
        {
            lock (_randomLock)
            {
                return context.Candidates[_random.Next(count)];
            }
        }

        var pool = new List<Track>(context.Candidates);
        var recentWindow = BuildInitialRecentWindow(context);
        int sampleCapacity = Math.Min(MaxSampleSize, count);
        var sampleIndices = new int[sampleCapacity];
        var sampleWeights = new double[sampleCapacity];

        lock (_randomLock)
        {
            int chosenPoolIndex = SelectWeightedPoolIndexLocked(
                pool,
                count,
                recentWindow,
                settings,
                sampleIndices,
                sampleWeights);
            return pool[chosenPoolIndex];
        }
    }

    private static bool HasAffinityWeights(ShuffleSettings settings) =>
        settings.ArtistAffinity != 0.0
        || settings.AlbumAffinity != 0.0
        || settings.YearAffinity != 0.0;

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
            if (window.Count == 0 || !ReferenceEquals(window[^1], context.CurrentTrack))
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
        IReadOnlyList<Track> recentWindow,
        ShuffleSettings settings,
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

        double totalWeight = 0.0;
        for (int i = 0; i < sampleCount; i++)
        {
            double weight = ComputeCandidateWeight(pool[sampleIndices[i]], recentWindow, settings);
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
        IReadOnlyList<Track> recentWindow,
        ShuffleSettings settings)
    {
        if (recentWindow.Count == 0)
        {
            return 1.0;
        }

        double weight = 1.0;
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

        return weight;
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

        if (a.AlbumId == b.AlbumId)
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
