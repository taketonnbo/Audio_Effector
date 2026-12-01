using System;
using System.Collections.Generic;
using AudioEffector.Domain.Entities;

namespace AudioEffector.Domain.Services;

/// <summary>
/// シャッフルカスタマイズ設定に応じた順序生成および単曲抽選を行う既定実装クラス
/// </summary>
public sealed class WeightedShuffleOrderGenerator : IShuffleOrderGenerator
{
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

        var result = new List<Track>(context.Candidates);
        if (result.Count == 1)
        {
            return result;
        }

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

    /// <inheritdoc />
    public Track? SelectNextTrack(ShuffleContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Candidates.Count == 0)
        {
            return null;
        }

        if (context.Candidates.Count == 1)
        {
            return context.Candidates[0];
        }

        int index;
        lock (_randomLock)
        {
            index = _random.Next(context.Candidates.Count);
        }

        return context.Candidates[index];
    }
}
