using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using Xunit;

namespace AudioEffector.Domain.Tests.Services;

/// <summary>
/// <see cref="WeightedShuffleOrderGenerator"/> および <see cref="ShuffleContext"/> の基本動作・決定論的再現性・境界条件を検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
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

    /// <summary>
    /// ArtistAffinity の負値で同一アーティスト連続回数が減少し、正値で増加することを統計的に検証します。
    /// </summary>
    [Fact]
    public void GenerateOrder_ArtistAffinity設定時_負値で連続減少し正値で連続増加すること()
    {
        // Arrange: 5アーティスト × 各6曲 = 30曲
        var tracks = Enumerable.Range(0, 30)
            .Select(i => new Track
            {
                FilePath = $@"C:\Music\artist_{i % 5}_song_{i}.mp3",
                Title = $"Song {i}",
                Artist = $"Artist {i % 5}",
                Album = $"Album {i}",
                Year = 2020,
            })
            .ToList();

        // Act: 30試行の平均連続回数を比較
        double disperseAvg = MeasureAverageAdjacentMatches(
            tracks,
            new ShuffleSettings { ArtistAffinity = -1.0 },
            trials: 30,
            isMatch: (a, b) => string.Equals(a.Artist, b.Artist, StringComparison.OrdinalIgnoreCase));
        double neutralAvg = MeasureAverageAdjacentMatches(
            tracks,
            new ShuffleSettings { ArtistAffinity = 0.0 },
            trials: 30,
            isMatch: (a, b) => string.Equals(a.Artist, b.Artist, StringComparison.OrdinalIgnoreCase));
        double clusterAvg = MeasureAverageAdjacentMatches(
            tracks,
            new ShuffleSettings { ArtistAffinity = 1.0 },
            trials: 30,
            isMatch: (a, b) => string.Equals(a.Artist, b.Artist, StringComparison.OrdinalIgnoreCase));

        // Assert
        Assert.True(disperseAvg < neutralAvg, $"分散設定({disperseAvg:F2})は均等({neutralAvg:F2})より連続回数が少ないこと");
        Assert.True(clusterAvg > neutralAvg, $"連続設定({clusterAvg:F2})は均等({neutralAvg:F2})より連続回数が多いこと");
    }

    /// <summary>
    /// AlbumAffinity の負値で同一アルバム連続回数が減少し、正値で増加することを統計的に検証します。
    /// </summary>
    [Fact]
    public void GenerateOrder_AlbumAffinity設定時_負値で連続減少し正値で連続増加すること()
    {
        // Arrange: 5アルバム × 各6曲 = 30曲（アーティストは全て異ならせてアルバム軸のみを独立検証）
        var albumIds = Enumerable.Range(0, 5).Select(_ => AudioEffector.Domain.ValueObjects.AlbumId.New()).ToArray();
        var tracks = Enumerable.Range(0, 30)
            .Select(i => new Track
            {
                FilePath = $@"C:\Music\album_{i % 5}_song_{i}.mp3",
                Title = $"Song {i}",
                Artist = $"Artist {i}",
                Album = $"Album {i % 5}",
                AlbumId = albumIds[i % 5],
                Year = 2020,
            })
            .ToList();

        // Act
        double disperseAvg = MeasureAverageAdjacentMatches(
            tracks,
            new ShuffleSettings { AlbumAffinity = -1.0 },
            trials: 30,
            isMatch: (a, b) => a.AlbumId == b.AlbumId);
        double neutralAvg = MeasureAverageAdjacentMatches(
            tracks,
            new ShuffleSettings { AlbumAffinity = 0.0 },
            trials: 30,
            isMatch: (a, b) => a.AlbumId == b.AlbumId);
        double clusterAvg = MeasureAverageAdjacentMatches(
            tracks,
            new ShuffleSettings { AlbumAffinity = 1.0 },
            trials: 30,
            isMatch: (a, b) => a.AlbumId == b.AlbumId);

        // Assert
        Assert.True(disperseAvg < neutralAvg, $"分散設定({disperseAvg:F2})は均等({neutralAvg:F2})より連続回数が少ないこと");
        Assert.True(clusterAvg > neutralAvg, $"連続設定({clusterAvg:F2})は均等({neutralAvg:F2})より連続回数が多いこと");
    }

    /// <summary>
    /// YearAffinity の正値で隣接曲の平均年差が縮まり、負値で広がることを統計的に検証します（Year==0 混在含む）。
    /// </summary>
    [Fact]
    public void GenerateOrder_YearAffinity設定時_正値で平均年差が小さく負値で大きくなること()
    {
        // Arrange: 1970〜2025年 + Year==0（未設定）を混在
        var tracks = Enumerable.Range(0, 30)
            .Select(i => new Track
            {
                FilePath = $@"C:\Music\year_{i}.mp3",
                Title = $"Song {i}",
                Artist = $"Artist {i}",
                Album = $"Album {i}",
                Year = i < 24 ? (uint)(1970 + ((i % 6) * 10)) : 0u,
            })
            .ToList();

        // Act
        double nearAvgDiff = MeasureAverageYearDiff(tracks, new ShuffleSettings { YearAffinity = 1.0 }, trials: 30);
        double neutralAvgDiff = MeasureAverageYearDiff(tracks, new ShuffleSettings { YearAffinity = 0.0 }, trials: 30);
        double farAvgDiff = MeasureAverageYearDiff(tracks, new ShuffleSettings { YearAffinity = -1.0 }, trials: 30);

        // Assert
        Assert.True(nearAvgDiff < neutralAvgDiff, $"近接設定({nearAvgDiff:F2})は均等({neutralAvgDiff:F2})より平均年差が小さいこと");
        Assert.True(farAvgDiff > neutralAvgDiff, $"分散設定({farAvgDiff:F2})は均等({neutralAvgDiff:F2})より平均年差が大きいこと");
    }

    /// <summary>
    /// 3軸複合設定および全曲同一アーティスト・メタデータ欠損（Unknown / Year=0）でも例外なく全トラックが重複欠落なく返ることを検証します。
    /// </summary>
    [Fact]
    public void GenerateOrder_複合設定およびメタデータ欠損エッジケース時_全トラックが重複欠落なく返ること()
    {
        // Arrange
        var tracks = new List<Track>
        {
            new() { FilePath = @"C:\Music\e1.mp3", Title = "E1", Artist = "Unknown Artist", Album = "Unknown Album", Year = 0 },
            new() { FilePath = @"C:\Music\e2.mp3", Title = "E2", Artist = "", Album = "", Year = 0 },
            new() { FilePath = @"C:\Music\e3.mp3", Title = "E3", Artist = "SameArtist", Album = "SameAlbum", Year = 2000 },
            new() { FilePath = @"C:\Music\e4.mp3", Title = "E4", Artist = "SameArtist", Album = "SameAlbum", Year = 2000 },
            new() { FilePath = @"C:\Music\e5.mp3", Title = "E5", Artist = "SameArtist", Album = "SameAlbum", Year = 2000 },
        };
        var settings = new ShuffleSettings
        {
            ArtistAffinity = -1.0,
            AlbumAffinity = -1.0,
            YearAffinity = -1.0,
        };
        var sut = new WeightedShuffleOrderGenerator(new Random(2026));

        // Act
        IReadOnlyList<Track> result = sut.GenerateOrder(new ShuffleContext(tracks, settings, currentTrack: tracks[2]));

        // Assert
        Assert.Equal(tracks.Count, result.Count);
        Assert.Equal(
            tracks.Select(t => t.FilePath).OrderBy(p => p),
            result.Select(t => t.FilePath).OrderBy(p => p));
    }

    /// <summary>
    /// 5,000曲規模の大規模リストに対して連続性・分散設定ありで GenerateOrder を実行しても高速に完了し、全曲が欠落重複なく返ることを検証します。
    /// </summary>
    [Fact]
    public void GenerateOrder_5000曲規模の大規模リスト時_高速に完了し全トラックが重複欠落なく返ること()
    {
        // Arrange
        const int trackCount = 5000;
        var tracks = Enumerable.Range(0, trackCount)
            .Select(i => new Track
            {
                FilePath = $@"C:\Music\large_{i}.mp3",
                Title = $"Track {i}",
                Artist = $"Artist {i % 100}",
                Album = $"Album {i % 250}",
                Year = (uint)(1980 + (i % 45)),
            })
            .ToList();
        var settings = new ShuffleSettings
        {
            ArtistAffinity = -0.8,
            AlbumAffinity = -0.6,
            YearAffinity = 0.5,
        };

        // JIT コンパイルの初回コストを計測から分離するため小規模データでウォームアップする
        var warmupGenerator = new WeightedShuffleOrderGenerator(new Random(1));
        _ = warmupGenerator.GenerateOrder(new ShuffleContext(tracks.Take(128).ToList(), settings));

        var sut = new WeightedShuffleOrderGenerator(new Random(777));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        // Act
        IReadOnlyList<Track> result = sut.GenerateOrder(new ShuffleContext(tracks, settings));
        stopwatch.Stop();

        // Assert
        Assert.Equal(trackCount, result.Count);
        Assert.Equal(trackCount, result.Select(t => t.FilePath.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.True(stopwatch.ElapsedMilliseconds < 2000, $"5,000曲のシャッフル生成に {stopwatch.ElapsedMilliseconds}ms かかりました");
    }

    /// <summary>
    /// PlayCountBalance が正値の場合は高再生回数曲が前半に配置されやすく、負値の場合は未再生・低再生回数曲が前半に配置されやすいことを統計的に検証します。
    /// </summary>
    [Fact]
    public void GenerateOrder_PlayCountBalance設定時_正値で高再生回数優先かつ負値で未再生優先となること()
    {
        // Arrange: 高再生回数(50回) 10曲 + 未再生(0回) 10曲 = 20曲
        var tracks = Enumerable.Range(0, 20)
            .Select(i => new Track
            {
                FilePath = $@"C:\Music\pc_{i}.mp3",
                Title = $"Song {i}",
                Artist = $"Artist {i}",
                Album = $"Album {i}",
                Year = 2020,
            })
            .ToList();
        var playCounts = new Dictionary<TrackId, int>();
        for (int i = 0; i < 10; i++)
        {
            playCounts[tracks[i].Id] = 50;
        }

        // Act: 30試行で先頭5曲に含まれる高再生回数曲の平均数を比較
        double favorHighCount = MeasureTopKHighPlayCount(tracks, playCounts, new ShuffleSettings { PlayCountBalance = 1.0 }, topK: 5, trials: 30);
        double neutralCount = MeasureTopKHighPlayCount(tracks, playCounts, new ShuffleSettings { PlayCountBalance = 0.0 }, topK: 5, trials: 30);
        double favorLowCount = MeasureTopKHighPlayCount(tracks, playCounts, new ShuffleSettings { PlayCountBalance = -1.0 }, topK: 5, trials: 30);

        // Assert
        Assert.True(favorHighCount > neutralCount, $"ヘビロテ設定({favorHighCount:F2})は均等({neutralCount:F2})より高再生回数曲が上位に来ること");
        Assert.True(favorLowCount < neutralCount, $"発掘設定({favorLowCount:F2})は均等({neutralCount:F2})より未再生曲が上位に来ること");
    }

    /// <summary>
    /// SelectNextTrack が母集団 2 曲以上で直前同一曲の即連続を回避し、PlayCountBalance の重みに応じて選出頻度が変化することを検証します。
    /// </summary>
    [Fact]
    public void SelectNextTrack_母集団2曲以上時_同一曲即連続を回避しPlayCountBalanceが選出頻度に反映されること()
    {
        // Arrange
        var tracks = Enumerable.Range(0, 6)
            .Select(i => new Track
            {
                FilePath = $@"C:\Music\prob_{i}.mp3",
                Title = $"Track {i}",
                Artist = $"Artist {i}",
                Album = $"Album {i}",
                Year = 2020,
            })
            .ToList();
        var playCounts = new Dictionary<TrackId, int>
        {
            [tracks[0].Id] = 100,
            [tracks[1].Id] = 80,
        };

        var sutHigh = new WeightedShuffleOrderGenerator(new Random(3030));
        var sutLow = new WeightedShuffleOrderGenerator(new Random(3030));

        // Act: 120回連続抽選し、直前曲と同一曲が連続しないこと・高再生回数曲の出現回数を検証
        int highPicksInFavorHigh = 0;
        int highPicksInFavorLow = 0;
        Track currentHigh = tracks[2];
        Track currentLow = tracks[2];
        var highSettings = new ShuffleSettings { Mode = ShuffleMode.Probabilistic, PlayCountBalance = 1.0 };
        var lowSettings = new ShuffleSettings { Mode = ShuffleMode.Probabilistic, PlayCountBalance = -1.0 };

        for (int i = 0; i < 120; i++)
        {
            Track? nextHigh = sutHigh.SelectNextTrack(new ShuffleContext(tracks, highSettings, currentTrack: currentHigh, playCounts: playCounts));
            Assert.NotNull(nextHigh);
            Assert.NotEqual(currentHigh.FilePath, nextHigh!.FilePath);
            if (playCounts.ContainsKey(nextHigh.Id))
            {
                highPicksInFavorHigh++;
            }

            currentHigh = nextHigh;

            Track? nextLow = sutLow.SelectNextTrack(new ShuffleContext(tracks, lowSettings, currentTrack: currentLow, playCounts: playCounts));
            Assert.NotNull(nextLow);
            Assert.NotEqual(currentLow.FilePath, nextLow!.FilePath);
            if (playCounts.ContainsKey(nextLow.Id))
            {
                highPicksInFavorLow++;
            }

            currentLow = nextLow;
        }

        // Assert
        Assert.True(highPicksInFavorHigh > highPicksInFavorLow,
            $"ヘビロテ設定({highPicksInFavorHigh}回)は発掘設定({highPicksInFavorLow}回)より高再生回数曲の出現頻度が高いこと");
    }

    /// <summary>
    /// 年代差が事前計算テーブル上限（128年）を超えるトラック群でもフォールバック計算が正しく動作し、全トラックが重複欠落なく返ることを検証します。
    /// </summary>
    [Fact]
    public void GenerateOrder_年代差が事前計算上限を超える場合_正値で近接優先かつ全トラックが重複欠落なく返ること()
    {
        // Arrange: 1800年群（15曲）と 2020年群（15曲）で年代差 220年（> 128）を混在させる
        var tracks = Enumerable.Range(0, 30)
            .Select(i => new Track
            {
                FilePath = $@"C:\Music\wide_year_{i}.mp3",
                Title = $"Wide Year {i}",
                Artist = $"Artist {i}",
                Album = $"Album {i}",
                Year = i < 15 ? 1800u : 2020u,
            })
            .ToList();
        var sut = new WeightedShuffleOrderGenerator(new Random(7070));

        // Act
        IReadOnlyList<Track> singleOrder = sut.GenerateOrder(new ShuffleContext(tracks, new ShuffleSettings { YearAffinity = 1.0 }));
        double nearAvgDiff = MeasureAverageYearDiff(tracks, new ShuffleSettings { YearAffinity = 1.0 }, trials: 30);
        double neutralAvgDiff = MeasureAverageYearDiff(tracks, new ShuffleSettings { YearAffinity = 0.0 }, trials: 30);
        double farAvgDiff = MeasureAverageYearDiff(tracks, new ShuffleSettings { YearAffinity = -1.0 }, trials: 30);

        // Assert
        Assert.Equal(tracks.Count, singleOrder.Count);
        Assert.Equal(
            tracks.Select(t => t.FilePath).OrderBy(p => p),
            singleOrder.Select(t => t.FilePath).OrderBy(p => p));
        Assert.True(nearAvgDiff < neutralAvgDiff, $"近接設定({nearAvgDiff:F2})は均等({neutralAvgDiff:F2})より平均年差が小さいこと");
        Assert.True(farAvgDiff > neutralAvgDiff, $"分散設定({farAvgDiff:F2})は均等({neutralAvgDiff:F2})より平均年差が大きいこと");
    }

    /// <summary>
    /// 初期履歴（6件）・CurrentTrack・AlbumId 設定あり・Artist 欠損が混在する場合でも、分散設定が正しく作用し同一シードで決定論的に再現されることを検証します。
    /// </summary>
    [Fact]
    public void GenerateOrder_初期履歴とAlbumIdおよびArtist欠損が混在する場合_分散設定が正しく作用し決定論的に再現されること()
    {
        // Arrange
        var sharedAlbumId = AudioEffector.Domain.ValueObjects.AlbumId.New();
        var otherAlbumId = AudioEffector.Domain.ValueObjects.AlbumId.New();
        var tracks = Enumerable.Range(0, 24)
            .Select(i => new Track
            {
                FilePath = $@"C:\Music\mixed_{i}.mp3",
                Title = $"Mixed {i}",
                Artist = i % 4 == 0 ? string.Empty : $"Artist {i % 3}",
                Album = i % 2 == 0 ? "Shared Album" : $"Album {i % 6}",
                AlbumId = i % 3 == 0 ? sharedAlbumId : (i % 3 == 1 ? otherAlbumId : default),
                Year = (uint)(1990 + (i % 20)),
            })
            .ToList();
        var recentHistory = tracks.Take(6).ToList();
        Track currentTrack = tracks[6];
        var disperseSettings = new ShuffleSettings
        {
            ArtistAffinity = -0.9,
            AlbumAffinity = -0.9,
            YearAffinity = -0.5,
        };
        var neutralSettings = new ShuffleSettings();
        var context = new ShuffleContext(tracks, disperseSettings, currentTrack: currentTrack, recentHistory: recentHistory);
        var sut1 = new WeightedShuffleOrderGenerator(new Random(4242));
        var sut2 = new WeightedShuffleOrderGenerator(new Random(4242));

        // Act
        IReadOnlyList<Track> order1 = sut1.GenerateOrder(context);
        IReadOnlyList<Track> order2 = sut2.GenerateOrder(context);
        double disperseAlbumMatches = MeasureAverageAdjacentMatches(
            tracks,
            disperseSettings,
            trials: 30,
            isMatch: (a, b) =>
                (a.AlbumId != default && a.AlbumId == b.AlbumId)
                || (string.Equals(a.Album, b.Album, StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrEmpty(a.Artist)
                        || string.IsNullOrEmpty(b.Artist)
                        || string.Equals(a.Artist, b.Artist, StringComparison.OrdinalIgnoreCase))));
        double neutralAlbumMatches = MeasureAverageAdjacentMatches(
            tracks,
            neutralSettings,
            trials: 30,
            isMatch: (a, b) =>
                (a.AlbumId != default && a.AlbumId == b.AlbumId)
                || (string.Equals(a.Album, b.Album, StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrEmpty(a.Artist)
                        || string.IsNullOrEmpty(b.Artist)
                        || string.Equals(a.Artist, b.Artist, StringComparison.OrdinalIgnoreCase))));

        // Assert
        Assert.Equal(tracks.Count, order1.Count);
        Assert.Equal(order1.Select(t => t.FilePath), order2.Select(t => t.FilePath));
        Assert.Equal(
            tracks.Select(t => t.FilePath).OrderBy(p => p),
            order1.Select(t => t.FilePath).OrderBy(p => p));
        Assert.True(
            disperseAlbumMatches < neutralAlbumMatches,
            $"分散設定({disperseAlbumMatches:F2})は均等({neutralAlbumMatches:F2})より同一アルバム連続回数が少ないこと");
    }

    private static double MeasureTopKHighPlayCount(
        List<Track> tracks,
        Dictionary<TrackId, int> playCounts,
        ShuffleSettings settings,
        int topK,
        int trials)
    {
        int totalHighInTopK = 0;
        for (int t = 0; t < trials; t++)
        {
            var sut = new WeightedShuffleOrderGenerator(new Random(5000 + t));
            IReadOnlyList<Track> order = sut.GenerateOrder(new ShuffleContext(tracks, settings, playCounts: playCounts));
            Assert.Equal(tracks.Count, order.Count);
            for (int i = 0; i < Math.Min(topK, order.Count); i++)
            {
                if (playCounts.ContainsKey(order[i].Id))
                {
                    totalHighInTopK++;
                }
            }
        }

        return (double)totalHighInTopK / trials;
    }

    private static double MeasureAverageAdjacentMatches(
        List<Track> tracks,
        ShuffleSettings settings,
        int trials,
        Func<Track, Track, bool> isMatch)
    {
        int totalMatches = 0;
        for (int t = 0; t < trials; t++)
        {
            var sut = new WeightedShuffleOrderGenerator(new Random(1000 + t));
            IReadOnlyList<Track> order = sut.GenerateOrder(new ShuffleContext(tracks, settings));
            Assert.Equal(tracks.Count, order.Count);
            for (int i = 1; i < order.Count; i++)
            {
                if (isMatch(order[i - 1], order[i]))
                {
                    totalMatches++;
                }
            }
        }

        return (double)totalMatches / trials;
    }

    private static double MeasureAverageYearDiff(
        List<Track> tracks,
        ShuffleSettings settings,
        int trials)
    {
        double totalDiff = 0.0;
        int pairCount = 0;
        for (int t = 0; t < trials; t++)
        {
            var sut = new WeightedShuffleOrderGenerator(new Random(2000 + t));
            IReadOnlyList<Track> order = sut.GenerateOrder(new ShuffleContext(tracks, settings));
            Assert.Equal(tracks.Count, order.Count);
            Assert.Equal(tracks.Count, order.Select(track => track.FilePath.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            for (int i = 1; i < order.Count; i++)
            {
                if (order[i - 1].Year > 0 && order[i].Year > 0)
                {
                    totalDiff += Math.Abs((double)order[i].Year - order[i - 1].Year);
                    pairCount++;
                }
            }
        }

        return pairCount > 0 ? totalDiff / pairCount : 0.0;
    }
}
