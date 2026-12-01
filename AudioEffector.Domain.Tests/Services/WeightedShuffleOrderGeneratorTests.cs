using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Services;
using Xunit;

namespace AudioEffector.Domain.Tests.Services;

/// <summary>
/// <see cref="WeightedShuffleOrderGenerator"/> および <see cref="ShuffleContext"/> の基本動作・決定論的再現性・境界条件を検証するテストクラス
/// </summary>
public sealed class WeightedShuffleOrderGeneratorTests
{
    private static List<Track> CreateSampleTracks(int count) =>
        Enumerable.Range(1, count)
            .Select(i => new Track
            {
                FilePath = $@"C:\Music\track{i}.mp3",
                Title = $"Track {i}",
                Artist = $"Artist {(i % 3) + 1}",
                Album = $"Album {(i % 2) + 1}",
                Year = (uint)(2000 + i),
                TrackNumber = (uint)i,
            })
            .ToList();

    /// <summary>
    /// 同一シードの Random を注入した場合、GenerateOrder が決定論的に同一順序を返し、全候補トラックを欠落・重複なく保持することを検証します。
    /// </summary>
    [Fact]
    public void GenerateOrder_同一シード指定時_決定論的に全トラックが欠落重複なく返ること()
    {
        // Arrange
        var tracks = CreateSampleTracks(12);
        var context = new ShuffleContext(tracks, new ShuffleSettings());
        var sut1 = new WeightedShuffleOrderGenerator(new Random(12345));
        var sut2 = new WeightedShuffleOrderGenerator(new Random(12345));

        // Act
        IReadOnlyList<Track> order1 = sut1.GenerateOrder(context);
        IReadOnlyList<Track> order2 = sut2.GenerateOrder(context);

        // Assert
        Assert.Equal(tracks.Count, order1.Count);
        Assert.Equal(order1.Select(t => t.FilePath), order2.Select(t => t.FilePath));
        Assert.Equal(
            tracks.Select(t => t.FilePath).OrderBy(p => p),
            order1.Select(t => t.FilePath).OrderBy(p => p));
    }

    /// <summary>
    /// 候補トラックが空または 1 曲の場合、GenerateOrder および SelectNextTrack が安全に処理されることを検証します。
    /// </summary>
    [Fact]
    public void GenerateOrderおよびSelectNextTrack_空リストおよび1曲リスト時_境界条件が安全に処理されること()
    {
        // Arrange
        var sut = new WeightedShuffleOrderGenerator(new Random(42));
        var emptyContext = new ShuffleContext(Array.Empty<Track>());
        var singleTrack = CreateSampleTracks(1);
        var singleContext = new ShuffleContext(singleTrack);

        // Act
        IReadOnlyList<Track> emptyOrder = sut.GenerateOrder(emptyContext);
        Track? emptyNext = sut.SelectNextTrack(emptyContext);
        IReadOnlyList<Track> singleOrder = sut.GenerateOrder(singleContext);
        Track? singleNext = sut.SelectNextTrack(singleContext);

        // Assert
        Assert.Empty(emptyOrder);
        Assert.Null(emptyNext);
        Assert.Single(singleOrder);
        Assert.Equal(singleTrack[0].FilePath, singleOrder[0].FilePath);
        Assert.NotNull(singleNext);
        Assert.Equal(singleTrack[0].FilePath, singleNext!.FilePath);
    }

    /// <summary>
    /// 複数候補に対して SelectNextTrack を呼び出した場合、候補内のトラックが選出され、同一シードで再現性があることを検証します。
    /// </summary>
    [Fact]
    public void SelectNextTrack_複数候補指定時_候補内トラックが決定論的に選出されること()
    {
        // Arrange
        var tracks = CreateSampleTracks(8);
        var context = new ShuffleContext(tracks);
        var sut1 = new WeightedShuffleOrderGenerator(new Random(9876));
        var sut2 = new WeightedShuffleOrderGenerator(new Random(9876));

        // Act
        Track? selected1 = sut1.SelectNextTrack(context);
        Track? selected2 = sut2.SelectNextTrack(context);

        // Assert
        Assert.NotNull(selected1);
        Assert.NotNull(selected2);
        Assert.Equal(selected1!.FilePath, selected2!.FilePath);
        Assert.Contains(tracks, t => t.FilePath == selected1.FilePath);
    }

    /// <summary>
    /// ShuffleContext の候補に null を渡した場合、ArgumentNullException が送出されることを検証します。
    /// </summary>
    [Fact]
    public void ShuffleContext_候補がnullの場合_ArgumentNullExceptionが送出されること()
    {
        // Arrange & Act & Assert
        Assert.Throws<ArgumentNullException>(() => new ShuffleContext(null!));
    }
}
