using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Audio;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// <see cref="AudioService"/> のアルバム残り曲キューにおける最大 100 曲スライディングウィンドウ化、
/// 自動補充、および <see cref="IAudioService.RemainingAlbumQueueCount"/> の整合性を検証するテストクラス。
/// </summary>
[Trait("Category", "Unit")]
public sealed class AudioServiceSlidingWindowTests
{
    private static List<Track> CreateSampleTracks(string prefix, int count)
    {
        return Enumerable.Range(1, count)
            .Select(i => new Track
            {
                FilePath = $@"C:\Music\{prefix}{i}.mp3",
                Title = $"{prefix}{i}",
                Artist = $"Artist {(i % 10) + 1}",
                Album = $"Album {prefix}",
                TrackNumber = (uint)i,
                Duration = TimeSpan.FromMinutes(3),
            })
            .ToList();
    }

    /// <summary>
    /// 500〜5,000 曲の SetPlaylist 実行時に AlbumQueue が最大 100 件に制限され、
    /// RemainingAlbumQueueCount が全残り曲数を返し、PlaylistChanged にもウィンドウ上限適用済みリストが通知されることを検証します。
    /// </summary>
    /// <param name="totalCount">設定する総曲数。</param>
    [Theory]
    [InlineData(500)]
    [InlineData(5000)]
    public void SetPlaylist_大規模コレクション設定時_AlbumQueueは最大100件に制限されRemainingAlbumQueueCountが全残り曲数を返す(int totalCount)
    {
        // Arrange
        using var sut = new AudioService();
        List<Track> tracks = CreateSampleTracks("S", totalCount);
        List<Track>? notifiedPlaylist = null;
        sut.PlaylistChanged += p => notifiedPlaylist = p;

        // Act
        sut.SetPlaylist(tracks, tracks[0]);

        // Assert
        Assert.Equal(AudioService.AlbumQueueWindowSize, sut.AlbumQueue.Count);
        Assert.Equal(totalCount - 1, sut.RemainingAlbumQueueCount);
        Assert.NotNull(notifiedPlaylist);
        Assert.Equal(AudioService.AlbumQueueWindowSize, notifiedPlaylist!.Count);
        Assert.Equal("S2", sut.AlbumQueue[0].Title);
        Assert.Equal($"S{AudioService.AlbumQueueWindowSize + 1}", sut.AlbumQueue[^1].Title);
    }

    /// <summary>
    /// NextAsync で 1 曲ずつ消費するたびに未補充バックログから 1 曲補充されて 100 件上限が維持され、
    /// バックログ枯渇後は残数に応じて自然に減少することを検証します。
    /// </summary>
    [Fact]
    public async Task NextAsync_消費ごとに1曲自動補充され末尾到達後は残数に応じて減少する()
    {
        // Arrange
        using var sut = new AudioService();
        List<Track> tracks = CreateSampleTracks("T", 105); // T1再生中、残り104曲（ウィンドウ100 + バックログ4）
        sut.SetPlaylist(tracks, tracks[0]);

        Assert.Equal(100, sut.AlbumQueue.Count);
        Assert.Equal(104, sut.RemainingAlbumQueueCount);

        // Act & Assert: 最初の 4 回の消費では毎回 1 曲補充され 100 件を維持する
        for (int step = 1; step <= 4; step++)
        {
            await sut.NextAsync();
            Assert.Equal($"T{step + 1}", sut.CurrentTrack?.Title);
            Assert.Equal(100, sut.AlbumQueue.Count);
            Assert.Equal(104 - step, sut.RemainingAlbumQueueCount);
            Assert.Equal($"T{101 + step}", sut.AlbumQueue[^1].Title);
        }

        // Act & Assert: 5 回目の消費ではバックログ枯渇のため 99 件へ減少する
        await sut.NextAsync();
        Assert.Equal("T6", sut.CurrentTrack?.Title);
        Assert.Equal(99, sut.AlbumQueue.Count);
        Assert.Equal(99, sut.RemainingAlbumQueueCount);
        Assert.Equal("T105", sut.AlbumQueue[^1].Title);
    }

    /// <summary>
    /// RemoveTrack でウィンドウ内の曲および未補充バックログ内の曲を削除した際、
    /// ウィンドウ上限の自動補充と残り総曲数の減少が正しく行われることを検証します。
    /// </summary>
    [Fact]
    public void RemoveTrack_ウィンドウ内とバックログ内の削除で自動補充と残数更新が正しく動作する()
    {
        // Arrange
        using var sut = new AudioService();
        List<Track> tracks = CreateSampleTracks("R", 120); // R1再生中、残り119曲（ウィンドウR2..R101、バックログR102..R120）
        sut.SetPlaylist(tracks, tracks[0]);

        // Act 1: ウィンドウ内（R2）を削除 → R102 が末尾へ補充されて 100 件維持
        sut.RemoveTrack(tracks[1]);

        // Assert 1
        Assert.Equal(100, sut.AlbumQueue.Count);
        Assert.Equal(118, sut.RemainingAlbumQueueCount);
        Assert.Equal("R3", sut.AlbumQueue[0].Title);
        Assert.Equal("R102", sut.AlbumQueue[^1].Title);

        // Act 2: バックログ内（R110）を削除 → ウィンドウ 100 件維持、残り総曲数は 117 へ減少
        sut.RemoveTrack(tracks[109]);

        // Assert 2
        Assert.Equal(100, sut.AlbumQueue.Count);
        Assert.Equal(117, sut.RemainingAlbumQueueCount);
        Assert.DoesNotContain(sut.AlbumQueue, t => t.Title == "R110");
    }

    /// <summary>
    /// MoveAlbumQueueItemToUserQueue でウィンドウ内の曲を予約キューへ昇格移動した際、
    /// 未補充バックログから 1 曲自動補充され、かつ予約キュー優先消費（CN-PQ-INV-001）が維持されることを検証します。
    /// </summary>
    [Fact]
    public async Task MoveAlbumQueueItemToUserQueue_昇格移動時にバックログから1曲補充され予約キュー優先消費が維持される()
    {
        // Arrange
        using var sut = new AudioService();
        List<Track> tracks = CreateSampleTracks("M", 120); // M1再生中、残り119曲
        sut.SetPlaylist(tracks, tracks[0]);

        // Act: ウィンドウ先頭（M2）を予約キュー先頭へ昇格移動
        sut.MoveAlbumQueueItemToUserQueue(0, 0);

        // Assert: M2 が予約キューへ移動し、AlbumQueue は M102 が補充されて 100 件維持、残数は 118
        Assert.Single(sut.UserQueue);
        Assert.Equal("M2", sut.UserQueue[0].Title);
        Assert.Equal(100, sut.AlbumQueue.Count);
        Assert.Equal("M3", sut.AlbumQueue[0].Title);
        Assert.Equal("M102", sut.AlbumQueue[^1].Title);
        Assert.Equal(118, sut.RemainingAlbumQueueCount);

        // Act 2: 次曲遷移では予約キューの M2 が最優先消費され、AlbumQueue は減少しないこと
        await sut.NextAsync();
        Assert.Equal("M2", sut.CurrentTrack?.Title);
        Assert.Empty(sut.UserQueue);
        Assert.Equal(100, sut.AlbumQueue.Count);
        Assert.Equal(118, sut.RemainingAlbumQueueCount);
    }

    /// <summary>
    /// ウィンドウ末尾（100 曲目）を PlayTrack で直接再生しても、未補充バックログが残っている限り最終曲と誤判定されず、
    /// バックログから 1 曲補充されて次曲へ継続再生できることを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrack_ウィンドウ末尾曲の直接再生時_バックログ補充され次曲へ継続再生できる()
    {
        // Arrange
        using var sut = new AudioService();
        List<Track> tracks = CreateSampleTracks("P", 150); // P1再生中、ウィンドウP2..P101、バックログP102..P150
        sut.SetPlaylist(tracks, tracks[0]);
        bool playlistEnded = false;
        sut.PlaylistEnded += (_, _) => playlistEnded = true;

        Track windowTailTrack = sut.AlbumQueue[^1]; // P101
        Assert.Equal("P101", windowTailTrack.Title);

        // Act 1: ウィンドウ末尾曲を直接再生
        sut.PlayTrack(windowTailTrack);

        // Assert 1: P101 が除去され、P102 が補充されて 100 件維持・残数 148
        Assert.Equal("P101", sut.CurrentTrack?.Title);
        Assert.Equal(100, sut.AlbumQueue.Count);
        Assert.Equal(148, sut.RemainingAlbumQueueCount);
        Assert.Equal("P102", sut.AlbumQueue[^1].Title);

        // Act 2: NextAsync で最終曲終了扱いにならず P2 へ継続遷移すること
        await sut.NextAsync();
        Assert.False(playlistEnded);
        Assert.Equal("P2", sut.CurrentTrack?.Title);
        Assert.Equal(100, sut.AlbumQueue.Count);
        Assert.Equal(147, sut.RemainingAlbumQueueCount);
    }

    /// <summary>
    /// 一巡保証シャッフルで 150 曲を設定し全曲消化した際、常に 100 件上限を維持しつつ
    /// 重複・欠落なく全 150 曲が 1 回ずつ再生されることを検証します。
    /// </summary>
    [Fact]
    public async Task 一巡保証シャッフル_150曲の全曲消化時_100件上限を維持しつつ重複欠落なく全曲一巡する()
    {
        // Arrange
        var generator = new WeightedShuffleOrderGenerator(new Random(12345));
        using var sut = new AudioService(shuffleOrderGenerator: generator);
        List<Track> tracks = CreateSampleTracks("F", 150);
        sut.IsShuffleEnabled = true;
        sut.IsRepeatEnabled = false;
        sut.SetPlaylist(tracks, tracks[0]);

        var playedPaths = new List<string> { sut.CurrentTrack!.FilePath };
        Assert.Equal(100, sut.AlbumQueue.Count);
        Assert.Equal(149, sut.RemainingAlbumQueueCount);

        // Act: 全 149 曲を順次消化
        for (int i = 0; i < 149; i++)
        {
            await sut.NextAsync();
            Assert.NotNull(sut.CurrentTrack);
            playedPaths.Add(sut.CurrentTrack!.FilePath);

            int expectedRemaining = 148 - i;
            Assert.Equal(expectedRemaining, sut.RemainingAlbumQueueCount);
            Assert.Equal(Math.Min(AudioService.AlbumQueueWindowSize, expectedRemaining), sut.AlbumQueue.Count);
        }

        // Assert: 全 150 曲が重複・欠落なく 1 回ずつ再生されたこと
        Assert.Equal(150, playedPaths.Count);
        Assert.Equal(150, playedPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Empty(sut.AlbumQueue);
        Assert.Equal(0, sut.RemainingAlbumQueueCount);
    }

    /// <summary>
    /// 150 曲のシャッフル再生途中で予約キューが存在する状態からシャッフル OFF へ戻した際、
    /// 予約キューが保護され（CN-PQ-INV-002）、未再生曲全体（バックログ含む）が元順序へ復元されて先頭 100 件が展開されることを検証します。
    /// </summary>
    [Fact]
    public async Task IsShuffleEnabled_150曲シャッフル途中からのOFF復帰時_予約キュー保護と全未再生曲の元順序復元が行われる()
    {
        // Arrange
        var generator = new WeightedShuffleOrderGenerator(new Random(777));
        using var sut = new AudioService(shuffleOrderGenerator: generator);
        List<Track> tracks = CreateSampleTracks("O", 150);
        sut.SetPlaylist(tracks, tracks[0]);
        sut.IsShuffleEnabled = true;

        // 2 曲進めて既再生曲を発生させる
        await sut.NextAsync();
        await sut.NextAsync();

        var reserved = new Track { FilePath = @"C:\Music\Reserved.mp3", Title = "Reserved" };
        sut.EnqueueTracks([reserved], playNext: true);
        int remainingBeforeRestore = sut.RemainingAlbumQueueCount;
        Assert.Equal(147, remainingBeforeRestore);

        // Act: シャッフル OFF へ復帰
        sut.IsShuffleEnabled = false;

        // Assert: 予約キュー保護・100件ウィンドウ・残数一致・トラック番号昇順復元
        Assert.Single(sut.UserQueue);
        Assert.Equal(reserved.FilePath, sut.UserQueue[0].FilePath);
        Assert.Equal(100, sut.AlbumQueue.Count);
        Assert.Equal(remainingBeforeRestore, sut.RemainingAlbumQueueCount);
        for (int i = 1; i < sut.AlbumQueue.Count; i++)
        {
            Assert.True(sut.AlbumQueue[i - 1].TrackNumber < sut.AlbumQueue[i].TrackNumber);
        }
    }

    /// <summary>
    /// リピート ON で 120 曲の末尾まで再生した後に次曲へ進むと、元コレクション先頭から周回再展開され、
    /// 100 件上限と RemainingAlbumQueueCount が正しくリセットされることを検証します。
    /// </summary>
    [Fact]
    public async Task NextAsync_リピートONで120曲末尾到達時_周回再展開され100件上限と残数が維持される()
    {
        // Arrange
        using var sut = new AudioService();
        List<Track> tracks = CreateSampleTracks("L", 120);
        sut.IsRepeatEnabled = true;
        sut.SetPlaylist(tracks, tracks[0]);

        // Act: 119 回進めて末尾曲（L120）へ到達
        for (int i = 0; i < 119; i++)
        {
            await sut.NextAsync();
        }

        Assert.Equal("L120", sut.CurrentTrack?.Title);
        Assert.Empty(sut.AlbumQueue);
        Assert.Equal(0, sut.RemainingAlbumQueueCount);

        // Act: さらに 1 回進めて 2 周目へ周回
        await sut.NextAsync();

        // Assert
        Assert.Equal("L1", sut.CurrentTrack?.Title);
        Assert.Equal(100, sut.AlbumQueue.Count);
        Assert.Equal(119, sut.RemainingAlbumQueueCount);
        Assert.Equal("L2", sut.AlbumQueue[0].Title);
        Assert.Equal("L101", sut.AlbumQueue[^1].Title);
    }

    /// <summary>
    /// 100 曲超のアルバム再生中に「最後に再生」（playNext: false）を実行した際、
    /// ウィンドウ内だけでなく未補充バックログも含めた全残り曲が予約キューへ欠落なく統合されることを検証します。
    /// </summary>
    [Fact]
    public void EnqueueTracks_100曲超キューで最後に再生実行時_未補充バックログ含め全件が予約キューへ統合される()
    {
        // Arrange
        using var sut = new AudioService();
        List<Track> tracks = CreateSampleTracks("E", 120); // E1再生中、残り119曲
        sut.SetPlaylist(tracks, tracks[0]);
        List<Track> appended = CreateSampleTracks("Z", 2);

        // Act
        sut.EnqueueTracks(appended, playNext: false);

        // Assert
        Assert.Empty(sut.AlbumQueue);
        Assert.Equal(0, sut.RemainingAlbumQueueCount);
        Assert.Equal(121, sut.UserQueue.Count);
        Assert.Equal("E2", sut.UserQueue[0].Title);
        Assert.Equal("E120", sut.UserQueue[118].Title);
        Assert.Equal("Z1", sut.UserQueue[119].Title);
        Assert.Equal("Z2", sut.UserQueue[120].Title);
    }

    /// <summary>
    /// 確率抽選シャッフルモードで 150 曲を設定した際、既存の先読み上限（20 曲）と
    /// RemainingAlbumQueueCount が整合し、リピート ON 時の消費後に自動補充されることを検証します。
    /// </summary>
    [Fact]
    public async Task Probabilisticモード_150曲設定時_先読み上限とRemainingAlbumQueueCountが整合しリピートONで自動補充される()
    {
        // Arrange
        var generator = new WeightedShuffleOrderGenerator(new Random(2025));
        using var sut = new AudioService(shuffleOrderGenerator: generator);
        List<Track> tracks = CreateSampleTracks("B", 150);
        sut.ApplyShuffleSettings(new ShuffleSettings { Mode = ShuffleMode.Probabilistic });
        sut.IsShuffleEnabled = true;
        sut.IsRepeatEnabled = true;

        // Act
        sut.SetPlaylist(tracks, tracks[0]);

        // Assert: 先読み上限 20 件で展開され、RemainingAlbumQueueCount も 20 件で整合する
        Assert.Equal(20, sut.AlbumQueue.Count);
        Assert.Equal(20, sut.RemainingAlbumQueueCount);

        // Act 2: NextAsync 消費後も 20 件へ自動補充される
        await sut.NextAsync();
        Assert.Equal(20, sut.AlbumQueue.Count);
        Assert.Equal(20, sut.RemainingAlbumQueueCount);
    }
}
