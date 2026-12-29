using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Settings;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Audio;
using System.Threading;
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
    /// 公開 UserQueue が最大 100 件に制限され、RemainingUserQueueCount が未補充バックログ含め全件（121曲）を返し、
    /// 100 曲境界を跨いで消費しても順序（アルバム残り曲 → 追加曲）が欠落・重複なく維持されることを検証します。
    /// </summary>
    [Fact]
    public async Task EnqueueTracks_100曲超キューで最後に再生実行時_100件上限と残数整合が保たれ順序通りに自動補充される()
    {
        // Arrange
        using var sut = new AudioService();
        List<Track> tracks = CreateSampleTracks("E", 120); // E1再生中、残り119曲
        sut.SetPlaylist(tracks, tracks[0]);
        List<Track> appended = CreateSampleTracks("Z", 2);
        List<Track>? notifiedPlaylist = null;
        sut.PlaylistChanged += p => notifiedPlaylist = p;

        // Act
        sut.EnqueueTracks(appended, playNext: false);

        // Assert: 公開ウィンドウ上限 100 件・実総曲数 121 件・アルバム残り曲は統合済み
        Assert.Empty(sut.AlbumQueue);
        Assert.Equal(0, sut.RemainingAlbumQueueCount);
        Assert.Equal(AudioService.UserQueueWindowSize, sut.UserQueue.Count);
        Assert.Equal(121, sut.RemainingUserQueueCount);
        Assert.NotNull(notifiedPlaylist);
        Assert.Equal(AudioService.UserQueueWindowSize, notifiedPlaylist!.Count);
        Assert.Equal("E2", sut.UserQueue[0].Title);
        Assert.Equal("E101", sut.UserQueue[^1].Title);

        // Act & Assert: 100 曲境界を跨いで全 121 曲を消費し順序と自動補充を検証する
        var expectedTitles = tracks.Skip(1).Select(t => t.Title).Concat(appended.Select(t => t.Title)).ToList();
        for (int i = 0; i < expectedTitles.Count; i++)
        {
            await sut.NextAsync();
            Assert.Equal(expectedTitles[i], sut.CurrentTrack?.Title);
            int expectedRemaining = expectedTitles.Count - 1 - i;
            Assert.Equal(expectedRemaining, sut.RemainingUserQueueCount);
            Assert.Equal(Math.Min(AudioService.UserQueueWindowSize, expectedRemaining), sut.UserQueue.Count);
        }
    }

    /// <summary>
    /// 大規模コレクション（1,500曲）再生中に既存予約がある状態で「最後に再生」（500曲）を実行した際、
    /// 公開 UserQueue が最大 100 件・PlaylistChanged 通知も 100 件に抑えられ、
    /// 既存予約 → アルバム残り曲 → 追加曲の順序が維持されることを検証します。
    /// </summary>
    [Fact]
    public async Task EnqueueTracks_大規模最後に再生時_既存予約から統合アルバム残り曲から追加曲の順序が維持されウィンドウ100件以内となる()
    {
        // Arrange
        using var sut = new AudioService();
        List<Track> albumTracks = CreateSampleTracks("A", 1500); // A1再生中、残り1499曲
        sut.SetPlaylist(albumTracks, albumTracks[0]);
        List<Track> existingReserved = CreateSampleTracks("U", 3);
        sut.EnqueueTracks(existingReserved, playNext: true);
        List<Track> appended = CreateSampleTracks("Z", 500);
        List<Track>? notifiedPlaylist = null;
        sut.PlaylistChanged += p => notifiedPlaylist = p;

        // Act
        sut.EnqueueTracks(appended, playNext: false);

        // Assert
        Assert.Empty(sut.AlbumQueue);
        Assert.Equal(0, sut.RemainingAlbumQueueCount);
        Assert.Equal(AudioService.UserQueueWindowSize, sut.UserQueue.Count);
        Assert.Equal(3 + 1499 + 500, sut.RemainingUserQueueCount);
        Assert.NotNull(notifiedPlaylist);
        Assert.Equal(AudioService.UserQueueWindowSize, notifiedPlaylist!.Count);
        Assert.Equal(["U1", "U2", "U3", "A2", "A3"], sut.UserQueue.Take(5).Select(t => t.Title).ToArray());
        Assert.Equal("A98", sut.UserQueue[^1].Title);

        // Act: 最初の 4 曲を消費して境界を跨ぐ先頭順序（既存予約 → アルバム残り曲）を確認する
        for (int i = 0; i < 4; i++)
        {
            await sut.NextAsync();
        }

        Assert.Equal("A2", sut.CurrentTrack?.Title);
        Assert.Equal("A3", sut.UserQueue[0].Title);
        Assert.Equal("A102", sut.UserQueue[^1].Title);
        Assert.Equal(3 + 1499 + 500 - 4, sut.RemainingUserQueueCount);
    }

    /// <summary>
    /// 「次に再生」（playNext: true）で 100 曲超の挿入、およびバックログ残余がある状態での単曲先頭挿入を行った際、
    /// 公開 UserQueue が最大 100 件に維持され、超過分がバックログ先頭へ退避されて消費時に順序通り再生されることを検証します。
    /// </summary>
    [Fact]
    public async Task EnqueueTracks_次に再生で100曲超挿入時_ウィンドウ100件を維持し超過分が先頭順で退避補充される()
    {
        // Arrange
        using var sut = new AudioService();
        List<Track> baseReserved = CreateSampleTracks("B", 10);
        sut.EnqueueTracks(baseReserved, playNext: false);
        List<Track> insertedLarge = CreateSampleTracks("N", 120);

        // Act 1: 120曲を先頭挿入（合計 130曲: ウィンドウ N1..N100、バックログ N101..N120, B1..B10）
        sut.EnqueueTracks(insertedLarge, playNext: true);

        // Assert 1
        Assert.Equal(AudioService.UserQueueWindowSize, sut.UserQueue.Count);
        Assert.Equal(130, sut.RemainingUserQueueCount);
        Assert.Equal("N1", sut.UserQueue[0].Title);
        Assert.Equal("N100", sut.UserQueue[^1].Title);

        // Act 2: 2曲消費してバックログ読み出しカーソルを進めた状態で単曲先頭挿入（カーソル巻き戻し退避経路）
        await sut.NextAsync(); // N1
        await sut.NextAsync(); // N2
        Assert.Equal(128, sut.RemainingUserQueueCount);
        Assert.Equal("N102", sut.UserQueue[^1].Title);

        var urgent = new Track { FilePath = @"C:\Music\Urgent.mp3", Title = "Urgent" };
        sut.EnqueueTracks([urgent], playNext: true);

        // Assert 2: Urgent が先頭に入り、N102 がバックログ先頭へ戻されるため残数 129・末尾 N101
        Assert.Equal(AudioService.UserQueueWindowSize, sut.UserQueue.Count);
        Assert.Equal(129, sut.RemainingUserQueueCount);
        Assert.Equal("Urgent", sut.UserQueue[0].Title);
        Assert.Equal("N3", sut.UserQueue[1].Title);
        Assert.Equal("N101", sut.UserQueue[^1].Title);

        // 100 曲目 → 101 曲目の境界確認のため残りをすべて消費して順序検証
        var expected = new List<string> { "Urgent" };
        expected.AddRange(Enumerable.Range(3, 118).Select(i => $"N{i}"));
        expected.AddRange(Enumerable.Range(1, 10).Select(i => $"B{i}"));
        for (int i = 0; i < expected.Count; i++)
        {
            await sut.NextAsync();
            Assert.Equal(expected[i], sut.CurrentTrack?.Title);
        }
    }

    /// <summary>
    /// 予約キューのウィンドウ内・バックログ内削除、予約クリア、全クリアが
    /// RemainingUserQueueCount と自動補充に正しく反映されることを検証します。
    /// </summary>
    [Fact]
    public void UserQueue_削除と予約クリアと全クリア時_バックログ含めて整合更新される()
    {
        // Arrange
        using var sut = new AudioService();
        List<Track> reserved = CreateSampleTracks("Q", 120);
        sut.EnqueueTracks(reserved, playNext: false);

        // Act 1: ウィンドウ内（Q1）削除 → Q101 が末尾補充
        sut.RemoveTrack(reserved[0]);
        Assert.Equal(100, sut.UserQueue.Count);
        Assert.Equal(119, sut.RemainingUserQueueCount);
        Assert.Equal("Q2", sut.UserQueue[0].Title);
        Assert.Equal("Q101", sut.UserQueue[^1].Title);

        // Act 2: バックログ内（Q110）削除 → ウィンドウ維持・残数 118
        sut.RemoveTrack(reserved[109]);
        Assert.Equal(100, sut.UserQueue.Count);
        Assert.Equal(118, sut.RemainingUserQueueCount);

        // Act 3: 予約クリア → ウィンドウもバックログも 0
        sut.ClearUserQueue();
        Assert.Empty(sut.UserQueue);
        Assert.Equal(0, sut.RemainingUserQueueCount);

        // Act 4: 再投入後の全クリア → ウィンドウもバックログも 0
        sut.EnqueueTracks(reserved, playNext: false);
        Assert.Equal(120, sut.RemainingUserQueueCount);
        sut.ClearQueue();
        Assert.Empty(sut.UserQueue);
        Assert.Equal(0, sut.RemainingUserQueueCount);
    }

    /// <summary>
    /// 予約キューが 100 曲満杯の状態でアルバム残り曲から先頭または末尾へ昇格移動した際、
    /// UserQueue が最大 100 件に維持され、超過分がバックログ先頭へ退避されることを検証します。
    /// </summary>
    [Fact]
    public async Task MoveAlbumQueueItemToUserQueue_予約キュー100曲満杯時_上限維持と退避順序整合が保たれる()
    {
        // Arrange
        using var sut = new AudioService();
        List<Track> albumTracks = CreateSampleTracks("A", 10);
        sut.SetPlaylist(albumTracks, albumTracks[0]); // A2..A10 が AlbumQueue
        List<Track> reserved = CreateSampleTracks("U", 105);
        sut.EnqueueTracks(reserved, playNext: true); // ウィンドウ U1..U100, バックログ U101..U105

        // Act 1: A2 を予約キュー先頭（index 0）へ昇格移動 → U100 がバックログ先頭へ退避される
        sut.MoveAlbumQueueItemToUserQueue(0, 0);
        Assert.Equal(AudioService.UserQueueWindowSize, sut.UserQueue.Count);
        Assert.Equal(106, sut.RemainingUserQueueCount);
        Assert.Equal("A2", sut.UserQueue[0].Title);
        Assert.Equal("U99", sut.UserQueue[^1].Title);

        // Act 2: A3 を予約キュー末尾（index 100）へ昇格移動 → A3 がバックログ先頭（U100 の前）へ退避される
        sut.MoveAlbumQueueItemToUserQueue(0, 100);
        Assert.Equal(AudioService.UserQueueWindowSize, sut.UserQueue.Count);
        Assert.Equal(107, sut.RemainingUserQueueCount);
        Assert.Equal("A2", sut.UserQueue[0].Title);
        Assert.Equal("U99", sut.UserQueue[^1].Title);

        // Assert: 100 曲消化して 101 曲目に A3、102 曲目に U100 が来ること
        for (int i = 0; i < 100; i++)
        {
            await sut.NextAsync();
        }

        await sut.NextAsync();
        Assert.Equal("A3", sut.CurrentTrack?.Title);
        await sut.NextAsync();
        Assert.Equal("U100", sut.CurrentTrack?.Title);
    }

    /// <summary>
    /// 予約キューのみが存在しバックログが残っている状態でウィンドウ末尾（100 曲目）を PlayTrack で直接再生しても、
    /// 最終曲と誤判定されずバックログ補充・次曲継続再生ができることを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrack_予約キューウィンドウ末尾曲の直接再生時_最終曲誤判定されず継続再生できる()
    {
        // Arrange
        using var sut = new AudioService();
        List<Track> reserved = CreateSampleTracks("P", 120);
        sut.EnqueueTracks(reserved, playNext: false);
        bool playlistEnded = false;
        sut.PlaylistEnded += (_, _) => playlistEnded = true;

        Track windowTailTrack = sut.UserQueue[^1]; // P100
        Assert.Equal("P100", windowTailTrack.Title);

        // Act 1: ウィンドウ末尾曲を直接再生
        sut.PlayTrack(windowTailTrack);

        // Assert 1: P100 が除去され、P101 が補充されて 100 件維持・残数 119
        Assert.Equal("P100", sut.CurrentTrack?.Title);
        Assert.Equal(AudioService.UserQueueWindowSize, sut.UserQueue.Count);
        Assert.Equal(119, sut.RemainingUserQueueCount);
        Assert.Equal("P101", sut.UserQueue[^1].Title);

        // Act 2: NextAsync で終了せず P1 へ継続遷移すること
        await sut.NextAsync();
        Assert.False(playlistEnded);
        Assert.Equal("P1", sut.CurrentTrack?.Title);
        Assert.Equal(118, sut.RemainingUserQueueCount);
    }

    /// <summary>
    /// 予約キューのウィンドウ内で並び替え（MoveUserQueueItem）を実行してもバックログと残数に不整合が起きないことを検証します。
    /// </summary>
    [Fact]
    public void MoveUserQueueItem_バックログ存在下で並び替え時_残数とバックログ順序が維持される()
    {
        // Arrange
        using var sut = new AudioService();
        List<Track> reserved = CreateSampleTracks("W", 110);
        sut.EnqueueTracks(reserved, playNext: false);

        // Act
        sut.MoveUserQueueItem(0, 2);

        // Assert
        Assert.Equal(AudioService.UserQueueWindowSize, sut.UserQueue.Count);
        Assert.Equal(110, sut.RemainingUserQueueCount);
        Assert.Equal(["W2", "W3", "W1"], sut.UserQueue.Take(3).Select(t => t.Title).ToArray());
    }

    /// <summary>
    /// シャッフル ON かつ複数曲追加・PlayCountBalance != 0.0 の状態で EnqueueTracks を実行した際、
    /// キャッシュ未ロードで GetAllTrackStatsAsync がブロック中でも呼び出し元スレッドが同期ブロックされず即座に完了することを検証します。
    /// </summary>
    [Fact]
    public async Task EnqueueTracks_シャッフルONかつPlayCountBalance有効時_再生回数読み込みで呼び出し元を同期ブロックしない()
    {
        // Arrange
        var statsGate = new TaskCompletionSource<IReadOnlyList<TrackListeningStat>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var startedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockingRepo = new BlockingListeningStatsRepository(statsGate.Task, startedTcs);
        var settingsStub = new FixedShuffleSettingsService(new ShuffleSettings { PlayCountBalance = 0.5 });
        using var sut = new AudioService(settingsService: settingsStub, listeningStatsRepository: blockingRepo);

        // 1 回目（IsShuffleEnabled = true）を一時失敗扱いにしてキャッシュ未ロード・シャッフルON状態を作る
        sut.IsShuffleEnabled = true;
        Assert.Equal(1, blockingRepo.CallCount);
        Assert.False(startedTcs.Task.IsCompleted);

        List<Track> tracks = CreateSampleTracks("K", 5);

        // Act: EnqueueTracks を呼び出す（2 回目の GetAllTrackStatsAsync が未完了でも即座に返ること）
        var enqueueTask = Task.Run(() => sut.EnqueueTracks(tracks, playNext: false));
        await enqueueTask.WaitAsync(TimeSpan.FromSeconds(2));
        bool bgStarted = await startedTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));

        // Cleanup
        statsGate.TrySetResult(Array.Empty<TrackListeningStat>());

        // Assert
        Assert.True(bgStarted);
        Assert.Equal(5, sut.RemainingUserQueueCount);
    }

    private sealed class BlockingListeningStatsRepository(
        Task<IReadOnlyList<TrackListeningStat>> pendingTask,
        TaskCompletionSource<bool> startedTcs) : IListeningStatsRepository
    {
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);

        public Task<TrackListeningStat?> GetTrackStatAsync(TrackId trackId, CancellationToken cancellationToken = default)
            => Task.FromResult<TrackListeningStat?>(null);

        public Task<IReadOnlyList<TrackListeningStat>> GetAllTrackStatsAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _callCount) == 1)
            {
                return Task.FromException<IReadOnlyList<TrackListeningStat>>(new InvalidOperationException("Initial load transient error"));
            }

            startedTcs.TrySetResult(true);
            return pendingTask;
        }

        public Task<IReadOnlyList<TrackPlayRecord>> GetPlayRecordsAsync(StatsDateRange? range = null, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<TrackPlayRecord>>(Array.Empty<TrackPlayRecord>());

        public Task<TrackListeningStat> RecordPlaybackAsync(TrackId trackId, DateTime playedAt, TimeSpan playedDuration, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task ClearAllAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FixedShuffleSettingsService(ShuffleSettings shuffleSettings) : ISettingsService
    {
        public Task<AppSettings> LoadSettingsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new AppSettings { Playback = new AudioPlaybackSettings { ShuffleSettings = shuffleSettings } });

        public Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task UpdateSettingsAsync(Func<AppSettings, AppSettings> updater, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<SystemAppSettings> LoadSystemSettingsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new SystemAppSettings());

        public Task SaveSystemSettingsAsync(SystemAppSettings settings, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task UpdateSystemSettingsAsync(Func<SystemAppSettings, SystemAppSettings> updater, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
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
