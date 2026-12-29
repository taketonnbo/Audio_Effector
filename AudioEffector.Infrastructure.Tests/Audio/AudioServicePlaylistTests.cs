using System;
using System.Collections.Generic;
using System.Linq;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Domain.Enums;
using AudioEffector.Infrastructure.Audio;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Audio;

/// <summary>
/// <see cref="AudioService"/> のプレイリスト管理、シャッフル有効化/無効化時のイベント発火および順序連動を検証するテストクラス。
/// </summary>
[Trait("Category", "Unit")]
public sealed class AudioServicePlaylistTests
{
    private static List<Track> CreateSampleTracks(int count)
    {
        return Enumerable.Range(1, count)
            .Select(i => new Track
            {
                FilePath = $@"C:\Music\song{i}.mp3",
                Title = $"Song {i}",
                Artist = "Artist",
                Album = "Album",
                TrackNumber = (uint)i,
                Duration = TimeSpan.FromMinutes(3)
            })
            .ToList();
    }

    /// <summary>
    /// IsShuffleEnabledをtrueにした際、PlaylistChangedが発火し、未再生キュー（AlbumQueue）が更新されることを検証します。
    /// （新仕様: 現在再生中曲はキューに含まれない）
    /// </summary>
    [Fact]
    public void IsShuffleEnabled_True設定時_PlaylistChangedが発火されシャッフルリストが通知される()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(10);
        sut.SetPlaylist(tracks);

        List<Track>? receivedPlaylist = null;
        int eventCallCount = 0;
        sut.PlaylistChanged += p =>
        {
            receivedPlaylist = p;
            eventCallCount++;
        };

        // Act
        sut.IsShuffleEnabled = true;

        // Assert
        Assert.True(sut.IsShuffleEnabled);
        Assert.Equal(1, eventCallCount);
        Assert.NotNull(receivedPlaylist);
        // 現在再生中(tracks[0])を除く残り9曲が含まれていること
        Assert.Equal(tracks.Count - 1, receivedPlaylist.Count);
        for (int i = 1; i < tracks.Count; i++)
        {
            Assert.Contains(receivedPlaylist, r => r.FilePath == tracks[i].FilePath);
        }
    }

    /// <summary>
    /// IsShuffleEnabledをfalseに戻した際、PlaylistChangedが発火し、元のアルバム順に復元されることを検証します。
    /// （新仕様: 現在再生中曲はキューに含まれない）
    /// </summary>
    [Fact]
    public void IsShuffleEnabled_False復帰時_PlaylistChangedが発火され元の追加順に復元される()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(10);
        sut.SetPlaylist(tracks);
        sut.IsShuffleEnabled = true;

        List<Track>? receivedPlaylist = null;
        sut.PlaylistChanged += p => receivedPlaylist = p;

        // Act
        sut.IsShuffleEnabled = false;

        // Assert
        Assert.False(sut.IsShuffleEnabled);
        Assert.NotNull(receivedPlaylist);
        // 現在再生中(tracks[0])を除く残り9曲が元の順序と完全に一致すること
        Assert.Equal(tracks.Count - 1, receivedPlaylist.Count);
        for (int i = 1; i < tracks.Count; i++)
        {
            Assert.Equal(tracks[i].FilePath, receivedPlaylist[i - 1].FilePath);
        }
    }

    /// <summary>
    /// キュー残り1曲を RemoveTrack で削除した際、現在再生中楽曲を維持したままキューが空になり、
    /// PlaybackStopped や TrackChanged が発火しないことを検証します。
    /// </summary>
    [Fact]
    public void RemoveTrack_キュー残り1曲を削除時_現在再生中楽曲を維持したままキューが空になる()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(2);
        sut.SetPlaylist(tracks, tracks[0]); // Song 1 再生中、AlbumQueue: [Song 2]

        List<Track>? receivedPlaylist = null;
        bool playbackStoppedCalled = false;
        bool trackChangedCalled = false;
        sut.PlaylistChanged += p => receivedPlaylist = p;
        sut.PlaybackStopped += () => playbackStoppedCalled = true;
        sut.TrackChanged += _ => trackChangedCalled = true;

        // Act
        sut.RemoveTrack(tracks[1]);

        // Assert
        Assert.Equal("Song 1", sut.CurrentTrack?.Title);
        Assert.Empty(sut.UserQueue);
        Assert.Empty(sut.AlbumQueue);
        Assert.Equal(0, sut.RemainingAlbumQueueCount);
        Assert.NotNull(receivedPlaylist);
        Assert.Empty(receivedPlaylist);
        Assert.False(playbackStoppedCalled);
        Assert.False(trackChangedCalled);
    }

    /// <summary>
    /// シャッフルON時にstartTrackを指定してSetPlaylistを呼んだ際、startTrackが即時再生され、キューには残り曲がシャッフルされて入ることを検証します。
    /// （新仕様: 現在再生中曲はキューに含まれない）
    /// </summary>
    [Fact]
    public void SetPlaylist_シャッフルON時にstartTrack指定時_startTrackが先頭に固定される()
    {
        // Arrange
        using var sut = new AudioService();
        sut.IsShuffleEnabled = true;
        var tracks = CreateSampleTracks(10);
        var targetStartTrack = tracks[4]; // 5曲目 (インデックス 4)

        Track? currentPlayingTrack = null;
        sut.TrackChanged += t => currentPlayingTrack = t;

        List<Track>? receivedPlaylist = null;
        sut.PlaylistChanged += p => receivedPlaylist = p;

        // Act
        sut.SetPlaylist(tracks, targetStartTrack);

        // Assert
        Assert.NotNull(currentPlayingTrack);
        Assert.Equal(targetStartTrack.FilePath, currentPlayingTrack.FilePath);
        Assert.NotNull(receivedPlaylist);
        // targetStartTrack を除く残り9曲がキューに入っていること
        Assert.Equal(tracks.Count - 1, receivedPlaylist.Count);
        Assert.DoesNotContain(receivedPlaylist, r => r.FilePath == targetStartTrack.FilePath);
        var remainingExpected = tracks.Where(t => t.FilePath != targetStartTrack.FilePath).ToList();
        Assert.All(remainingExpected, t => Assert.Contains(receivedPlaylist, r => r.FilePath == t.FilePath));
    }

    /// <summary>
    /// シャッフルOFF時にSetPlaylistを呼んだ際、1曲目が即時再生され、後続曲が順序通りキューに通知されることを検証します。
    /// （新仕様: 現在再生中曲はキューに含まれない）
    /// </summary>
    [Fact]
    public void SetPlaylist_シャッフルOFF時_元の順序で通知される()
    {
        // Arrange
        using var sut = new AudioService();
        sut.IsShuffleEnabled = false;
        var tracks = CreateSampleTracks(5);

        Track? currentPlayingTrack = null;
        sut.TrackChanged += t => currentPlayingTrack = t;

        List<Track>? receivedPlaylist = null;
        sut.PlaylistChanged += p => receivedPlaylist = p;

        // Act
        sut.SetPlaylist(tracks);

        // Assert
        Assert.NotNull(currentPlayingTrack);
        Assert.Equal(tracks[0].FilePath, currentPlayingTrack.FilePath);
        Assert.NotNull(receivedPlaylist);
        // 1曲目を除く4曲が順序通りキューに入っていること
        Assert.Equal(4, receivedPlaylist.Count);
        for (int i = 1; i < tracks.Count; i++)
        {
            Assert.Equal(tracks[i].FilePath, receivedPlaylist[i - 1].FilePath);
        }
    }

    /// <summary>
    /// シャッフル再生中に解除した場合、未再生の曲のみがキューに残り、再生済み曲は除外されアルバム順で復元されることを検証します。
    /// （新仕様: 現在再生中曲はキューに含まれない）
    /// </summary>
    [Fact]
    public void IsShuffleEnabled_再生中にシャッフル解除時_未再生曲のみがキューに残りアルバム順で復元される()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(6); // Song 1, Song 2, Song 3, Song 4, Song 5, Song 6
        sut.SetPlaylist(tracks);
        sut.IsShuffleEnabled = true;

        // シャッフル再生の模擬:
        // Song 4 を再生（履歴に入る、キューから除外）
        sut.PlayTrack(tracks[3]); // Song 4
        // 次に Song 2 を再生（現在再生中曲となりキューから除外）
        sut.PlayTrack(tracks[1]); // Song 2

        List<Track>? receivedPlaylist = null;
        sut.PlaylistChanged += p => receivedPlaylist = p;

        // Act - シャッフル解除
        sut.IsShuffleEnabled = false;

        // Assert
        Assert.NotNull(receivedPlaylist);
        // 仕様ルール:
        // 1. 現在再生中の曲（Song 2）はキューに含まれない
        // 2. 既に再生済みの Song 1, Song 4 はキューから除外
        // 3. 残る未再生曲（Song 3, 5, 6）がアルバム順で配置
        // 期待キュー: [Song 3, Song 5, Song 6]
        Assert.Equal(3, receivedPlaylist.Count);
        Assert.Equal("Song 3", receivedPlaylist[0].Title);
        Assert.Equal("Song 5", receivedPlaylist[1].Title);
        Assert.Equal("Song 6", receivedPlaylist[2].Title);
    }

    /// <summary>
    /// Previous呼び出し時、例外が発生せず安全に動作することを検証します。
    /// </summary>
    [Fact]
    public void Previous_実行時_例外が発生せず安全に動作する()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(3);
        sut.SetPlaylist(tracks);
        sut.IsShuffleEnabled = true;

        // Act & Assert - 例外が発生しないこと
        var ex = Record.Exception(() => sut.Previous());
        Assert.Null(ex);
    }

    /// <summary>
    /// リピート無効時に先頭曲でPreviousを連続実行した場合、負のインデックスとならず先頭に留まり例外が発生しないことを検証します。
    /// </summary>
    [Fact]
    public void Previous_リピート無効かつ先頭曲再生時_インデックスが負にならず先頭に留まり例外が発生しない()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(3);
        sut.SetPlaylist(tracks);
        sut.IsRepeatEnabled = false;

        Track? lastChangedTrack = null;
        sut.TrackChanged += t => lastChangedTrack = t;

        // Act - 先頭でPreviousを複数回実行
        var ex1 = Record.Exception(() => sut.Previous());
        var ex2 = Record.Exception(() => sut.Previous());

        // Assert
        Assert.Null(ex1);
        Assert.Null(ex2);
        Assert.NotNull(lastChangedTrack);
        Assert.Equal(tracks[0].FilePath, lastChangedTrack.FilePath);
    }

    /// <summary>
    /// リピート有効時に先頭曲でPreviousを実行した場合、末尾の曲へ循環し例外が発生しないことを検証します。
    /// </summary>
    [Fact]
    public void Previous_リピート有効かつ先頭曲再生時_末尾の曲へ循環し例外が発生しない()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(3);
        sut.SetPlaylist(tracks);
        sut.IsRepeatEnabled = true;

        Track? lastChangedTrack = null;
        sut.TrackChanged += t => lastChangedTrack = t;

        // Act - 先頭でPreviousを実行
        var ex = Record.Exception(() => sut.Previous());

        // Assert
        Assert.Null(ex);
        Assert.NotNull(lastChangedTrack);
        Assert.Equal(tracks[2].FilePath, lastChangedTrack.FilePath);
    }

    /// <summary>
    /// 2曲目以降へ進んだ後に再生位置3秒以下でPreviousを実行すると、前曲へ戻り戻り前の現在曲が次曲キュー先頭へ整合されることを検証します。
    /// </summary>
    [Fact]
    public void Previous_2曲目以降で再生位置3秒以下の場合_前曲へ戻り戻り前の現在曲が次曲キュー先頭へ整合される()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(3);
        sut.SetPlaylist(tracks);
        sut.IsRepeatEnabled = false;

        Track? lastChangedTrack = null;
        sut.TrackChanged += t => lastChangedTrack = t;

        // 1曲目 -> 2曲目 -> 3曲目へ進む
        sut.Next();
        Assert.Equal(tracks[1].FilePath, sut.CurrentTrack?.FilePath);
        sut.Next();
        Assert.Equal(tracks[2].FilePath, sut.CurrentTrack?.FilePath);

        // Act - 3曲目から2曲目へ戻る
        sut.Previous();

        // Assert - 2曲目へ戻り、次曲キュー先頭に3曲目が戻っていること
        Assert.Equal(tracks[1].FilePath, sut.CurrentTrack?.FilePath);
        Assert.Equal(tracks[1].FilePath, lastChangedTrack?.FilePath);
        Assert.Single(sut.AlbumQueue);
        Assert.Equal(tracks[2].FilePath, sut.AlbumQueue[0].FilePath);

        // Act - さらに2曲目から1曲目へ戻る
        sut.Previous();

        // Assert - 1曲目へ戻り、次曲キューが [2曲目, 3曲目] に復元されること
        Assert.Equal(tracks[0].FilePath, sut.CurrentTrack?.FilePath);
        Assert.Equal(2, sut.AlbumQueue.Count);
        Assert.Equal(tracks[1].FilePath, sut.AlbumQueue[0].FilePath);
        Assert.Equal(tracks[2].FilePath, sut.AlbumQueue[1].FilePath);

        // Act - 再度 Next を実行すると 2曲目へ進めること
        sut.Next();
        Assert.Equal(tracks[1].FilePath, sut.CurrentTrack?.FilePath);
    }

    /// <summary>
    /// 2曲目を開始曲としてプレイリスト設定した直後（履歴空）にPreviousを実行すると、コレクション前曲（1曲目）へ戻ることを検証します。
    /// </summary>
    [Fact]
    public void Previous_2曲目開始で履歴空かつ再生位置3秒以下の場合_コレクション前曲へ戻る()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(3);
        sut.SetPlaylist(tracks, startTrack: tracks[1]);
        sut.IsRepeatEnabled = false;

        // Act
        sut.Previous();

        // Assert - 1曲目へ戻り、アルバムキューに [2曲目, 3曲目] が設定されること
        Assert.Equal(tracks[0].FilePath, sut.CurrentTrack?.FilePath);
        Assert.Equal(2, sut.AlbumQueue.Count);
        Assert.Equal(tracks[1].FilePath, sut.AlbumQueue[0].FilePath);
        Assert.Equal(tracks[2].FilePath, sut.AlbumQueue[1].FilePath);
    }

    /// <summary>
    /// 予約キューから再生した曲で再生位置3秒以下のときにPreviousを実行すると、直前の履歴曲へ戻り予約曲が予約キュー先頭へ復元されることを検証します。
    /// </summary>
    [Fact]
    public void Previous_予約キュー曲再生中に再生位置3秒以下の場合_履歴前曲へ戻り予約曲が予約キュー先頭へ復元される()
    {
        // Arrange
        using var sut = new AudioService();
        var albumTracks = CreateSampleTracks(3);
        var queuedTrack = new Track
        {
            FilePath = @"C:\Music\queued.mp3",
            Title = "Queued Song",
            Artist = "Other Artist",
            Album = "Other Album",
            Duration = TimeSpan.FromMinutes(3)
        };
        sut.SetPlaylist(albumTracks);
        sut.EnqueueTracks(new[] { queuedTrack }, playNext: true);

        // 予約曲へ進む
        sut.Next();
        Assert.Equal(queuedTrack.FilePath, sut.CurrentTrack?.FilePath);
        Assert.Empty(sut.UserQueue);

        // Act - 前曲へ戻る
        sut.Previous();

        // Assert - 元の1曲目へ戻り、予約曲が UserQueue 先頭へ復元されること
        Assert.Equal(albumTracks[0].FilePath, sut.CurrentTrack?.FilePath);
        Assert.Single(sut.UserQueue);
        Assert.Equal(queuedTrack.FilePath, sut.UserQueue[0].FilePath);
    }

    /// <summary>
    /// シャッフル有効時にNextで進んだ後、Previousで履歴上の直前曲へ戻り再度のNextで元の曲へ進めることを検証します。
    /// </summary>
    [Fact]
    public void Previous_シャッフル有効時にNext後の3秒以下の場合_履歴上の直前曲へ戻り次曲整合が保たれる()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(5);
        sut.IsShuffleEnabled = true;
        sut.SetPlaylist(tracks, startTrack: tracks[0]);

        sut.Next();
        Track? secondPlayedTrack = sut.CurrentTrack;
        Assert.NotNull(secondPlayedTrack);
        Assert.NotEqual(tracks[0].FilePath, secondPlayedTrack!.FilePath);

        // Act - 履歴から直前曲（tracks[0]）へ戻る
        sut.Previous();

        // Assert - tracks[0] へ戻り、再度 Next で secondPlayedTrack へ進めること
        Assert.Equal(tracks[0].FilePath, sut.CurrentTrack?.FilePath);
        sut.Next();
        Assert.Equal(secondPlayedTrack.FilePath, sut.CurrentTrack?.FilePath);
    }

    /// <summary>
    /// キューおよび対象曲が空の状態でPreviousAsyncを実行した場合、例外を投げずfalseを返すことを検証します（CN-PLY-INV-002）。
    /// </summary>
    [Fact]
    public async Task PreviousAsync_空キューかつ対象曲なしの場合_例外なくfalseを返す()
    {
        // Arrange
        using var sut = new AudioService();

        // Act
        bool result = await sut.PreviousAsync();

        // Assert
        Assert.False(result);
        Assert.Null(sut.CurrentTrack);
        Assert.False(sut.IsPlaying);
    }

    /// <summary>
    /// リピートONで1周循環した直後に連続Previousを実行しても、アルバムキューに戻り先トラックが重複増殖しないことを検証します。
    /// </summary>
    [Fact]
    public void Previous_リピートONで1周循環後の連続Previous実行時_アルバムキューに重複増殖しない()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(3);
        sut.SetPlaylist(tracks);
        sut.IsRepeatEnabled = true;

        // T1 -> T2 -> T3 -> T1（リピート 1 周循環）
        sut.Next();
        sut.Next();
        sut.Next();
        Assert.Equal(tracks[0].FilePath, sut.CurrentTrack?.FilePath);

        // Act & Assert - 1 回目 Previous: T3 へ戻り、AlbumQueue は [T1, T2]（T3 が重複残留しない）
        sut.Previous();
        Assert.Equal(tracks[2].FilePath, sut.CurrentTrack?.FilePath);
        Assert.Equal(new[] { tracks[0].FilePath, tracks[1].FilePath }, sut.AlbumQueue.Select(t => t.FilePath).ToArray());

        // Act & Assert - 2 回目 Previous: T2 へ戻り、AlbumQueue は [T3, T1]（重複増殖しない）
        sut.Previous();
        Assert.Equal(tracks[1].FilePath, sut.CurrentTrack?.FilePath);
        Assert.Equal(new[] { tracks[2].FilePath, tracks[0].FilePath }, sut.AlbumQueue.Select(t => t.FilePath).ToArray());

        // Act & Assert - 3 回目 Previous: T1 へ戻り、AlbumQueue は [T2, T3]（重複増殖しない）
        sut.Previous();
        Assert.Equal(tracks[0].FilePath, sut.CurrentTrack?.FilePath);
        Assert.Equal(new[] { tracks[1].FilePath, tracks[2].FilePath }, sut.AlbumQueue.Select(t => t.FilePath).ToArray());
    }

    /// <summary>
    /// アルバム収録曲を予約キュー経由で再生した直後にPreviousを実行した場合、アルバムキューへ重複挿入されず予約キュー先頭へ復元されることを検証します。
    /// </summary>
    [Fact]
    public void Previous_アルバム収録曲を予約キュー経由で再生直後の場合_予約キュー先頭へ復元されアルバムキューに重複しない()
    {
        // Arrange
        using var sut = new AudioService();
        var albumTracks = CreateSampleTracks(3);
        var otherTrack = new Track
        {
            FilePath = @"C:\Music\other_user_queued.mp3",
            Title = "Other Queued Song",
            Artist = "Other Artist",
            Album = "Other Album",
            Duration = TimeSpan.FromMinutes(3)
        };
        sut.SetPlaylist(albumTracks);
        sut.EnqueueTracks(new[] { albumTracks[2], otherTrack }, playNext: true);

        // UserQueue からアルバム収録曲 T3 を再生
        sut.Next();
        Assert.Equal(albumTracks[2].FilePath, sut.CurrentTrack?.FilePath);
        Assert.Single(sut.UserQueue);
        Assert.Equal(otherTrack.FilePath, sut.UserQueue[0].FilePath);

        // Act - Previous で T1 へ戻る
        sut.Previous();

        // Assert - T3 が UserQueue 先頭へ復元され、AlbumQueue は [T2, T3] のまま重複しないこと
        Assert.Equal(albumTracks[0].FilePath, sut.CurrentTrack?.FilePath);
        Assert.Equal(new[] { albumTracks[2].FilePath, otherTrack.FilePath }, sut.UserQueue.Select(t => t.FilePath).ToArray());
        Assert.Equal(new[] { albumTracks[1].FilePath, albumTracks[2].FilePath }, sut.AlbumQueue.Select(t => t.FilePath).ToArray());

        // 次の Next で T3、その次で otherTrack が順序どおり再生されること
        sut.Next();
        Assert.Equal(albumTracks[2].FilePath, sut.CurrentTrack?.FilePath);
        sut.Next();
        Assert.Equal(otherTrack.FilePath, sut.CurrentTrack?.FilePath);
    }

    /// <summary>
    /// 再生履歴が上限200件を超過した場合に最古エントリが破棄され、直近200件の履歴が保持されることを検証します。
    /// </summary>
    [Fact]
    public void Previous_再生履歴上限200件超過時_最古エントリが破棄され直近200件が保持される()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(205);
        sut.SetPlaylist(tracks);
        sut.IsRepeatEnabled = false;

        // 204 回 Next を実行（履歴に 204 件積まれるが上限 200 件で最古 4 件 [tracks[0]..tracks[3]] が破棄される）
        for (int i = 0; i < 204; i++)
        {
            sut.Next();
        }
        Assert.Equal(tracks[204].FilePath, sut.CurrentTrack?.FilePath);

        var historyField = typeof(AudioService).GetField("_previousTrackHistory", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(historyField);
        var historyCollection = historyField!.GetValue(sut) as System.Collections.ICollection;
        Assert.NotNull(historyCollection);
        Assert.Equal(200, historyCollection!.Count);

        // Act - 200 回 Previous で履歴最古保持曲 tracks[4] まで遡れること
        for (int i = 0; i < 200; i++)
        {
            sut.Previous();
        }

        // Assert - 履歴 200 件を消化し tracks[4] に到達し、履歴が空になっていること
        Assert.Equal(tracks[4].FilePath, sut.CurrentTrack?.FilePath);
        Assert.Empty(historyCollection);
    }

    /// <summary>
    /// PreviousとNextが複数スレッドから高頻度で並行実行された際、レースコンディションによる例外が発生しないことを検証します。
    /// </summary>
    [Fact]
    public async Task PreviousとNext_複数スレッドから並行実行時_レースコンディションによる例外が発生しない()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(10);
        sut.SetPlaylist(tracks);
        sut.IsShuffleEnabled = true;

        // Act - 複数スレッドから並行してPrevious/Nextを連打
        var exceptions = new System.Collections.Concurrent.ConcurrentBag<Exception>();
        var tasks = Enumerable.Range(0, 10).Select(i => Task.Run(() =>
        {
            try
            {
                for (int j = 0; j < 20; j++)
                {
                    if (j % 2 == 0)
                    {
                        sut.Previous();
                    }
                    else
                    {
                        sut.Next();
                    }
                }
            }
            catch (Exception ex)
            {
                exceptions.Add(ex);
            }
        }));

        await Task.WhenAll(tasks);

        // Assert - スレッド競合による未処理例外が一切発生していないこと
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// StopおよびStopInternal実行時、例外が発生せず安全に停止処理が行われることを検証します。
    /// </summary>
    [Fact]
    public void Stop_連続実行時_例外が発生せず安全に停止する()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(3);
        sut.SetPlaylist(tracks);

        // Act & Assert
        var ex1 = Record.Exception(() => sut.Stop());
        var ex2 = Record.Exception(() => sut.Stop());
        Assert.Null(ex1);
        Assert.Null(ex2);
    }

    /// <summary>
    /// シャッフル再生中にアルバム単位で「次に再生」を実行した場合、アルバム内の曲順がランダムな状態で予約キュー（キュー先頭）にまとめて追加されることを検証します。
    /// （新仕様: 現在再生中曲はキューに含まれない）
    /// </summary>
    [Fact]
    public void EnqueueTracks_シャッフルON時にアルバム単位で次に再生_アルバムの曲がランダムな順序で現在曲直後にまとめて追加される()
    {
        // Arrange
        using var sut = new AudioService();
        var albumA = new List<Track>
        {
            new Track { FilePath = @"C:\Music\A1.mp3", Title = "A1" },
            new Track { FilePath = @"C:\Music\A2.mp3", Title = "A2" },
            new Track { FilePath = @"C:\Music\A3.mp3", Title = "A3" }
        };
        sut.SetPlaylist(albumA, albumA[0]);
        sut.IsShuffleEnabled = true;

        var albumB = new List<Track>
        {
            new Track { FilePath = @"C:\Music\B1.mp3", Title = "B1" },
            new Track { FilePath = @"C:\Music\B2.mp3", Title = "B2" },
            new Track { FilePath = @"C:\Music\B3.mp3", Title = "B3" },
            new Track { FilePath = @"C:\Music\B4.mp3", Title = "B4" },
            new Track { FilePath = @"C:\Music\B5.mp3", Title = "B5" }
        };

        List<Track>? receivedPlaylist = null;
        sut.PlaylistChanged += p => receivedPlaylist = p;

        // Act - アルバムBを「次に再生」
        sut.EnqueueTracks(albumB, playNext: true);

        // Assert
        Assert.NotNull(receivedPlaylist);
        // 現在再生中の A1 を除く 7曲（予約キュー5曲 + アルバムキュー2曲）
        Assert.Equal(7, receivedPlaylist.Count);

        // 先頭 0〜4 はアルバムBの曲群（B1〜B5）がシャッフルされて挿入されていること
        var insertedChunk = receivedPlaylist.Take(5).Select(t => t.Title).ToList();
        var expectedTitles = albumB.Select(t => t.Title).OrderBy(t => t).ToList();
        Assert.Equal(expectedTitles, insertedChunk.OrderBy(t => t).ToList());

        // インデックス 5, 6 は元の後続曲（A2, A3）であること
        var tailChunk = receivedPlaylist.Skip(5).Take(2).Select(t => t.Title).OrderBy(t => t).ToList();
        Assert.Equal(new[] { "A2", "A3" }, tailChunk);
    }

    /// <summary>
    /// 複数アルバム混在時（「次に再生」「最後に再生」後）にシャッフルを解除した場合、
    /// 予約キューに統合された未再生曲が保持され、再生中・再生済み曲が除外されていることを検証します。
    /// （新仕様: 「最後に再生」で予約キューへ統合、現在再生中曲はキューに含まれない）
    /// </summary>
    [Fact]
    public void IsShuffleEnabled_複数アルバム混在時にシャッフル解除_統合された未再生曲が保持され再生中曲は除外される()
    {
        // Arrange
        using var sut = new AudioService();
        var albumA = new List<Track>
        {
            new Track { FilePath = @"C:\Music\A1.mp3", Title = "A1" },
            new Track { FilePath = @"C:\Music\A2.mp3", Title = "A2" },
            new Track { FilePath = @"C:\Music\A3.mp3", Title = "A3" }
        };
        sut.SetPlaylist(albumA, albumA[0]);
        sut.IsShuffleEnabled = true;

        var albumB = new List<Track>
        {
            new Track { FilePath = @"C:\Music\B1.mp3", Title = "B1" },
            new Track { FilePath = @"C:\Music\B2.mp3", Title = "B2" },
            new Track { FilePath = @"C:\Music\B3.mp3", Title = "B3" }
        };
        sut.EnqueueTracks(albumB, playNext: true);

        var albumC = new List<Track>
        {
            new Track { FilePath = @"C:\Music\C1.mp3", Title = "C1" },
            new Track { FilePath = @"C:\Music\C2.mp3", Title = "C2" },
            new Track { FilePath = @"C:\Music\C3.mp3", Title = "C3" }
        };
        // 「最後に再生」を行うと予約キューとアルバム残りが統合され、albumCが末尾追加される
        sut.EnqueueTracks(albumC, playNext: false);

        // シャッフル再生の模擬:
        // 1. C2 を再生（キューから除外）
        sut.PlayTrack(albumC[1]); // C2
        // 2. B2 を現在再生中とする（キューから除外）
        sut.PlayTrack(albumB[1]); // B2

        List<Track>? receivedPlaylist = null;
        sut.PlaylistChanged += p => receivedPlaylist = p;

        // Act - シャッフル解除
        sut.IsShuffleEnabled = false;

        // Assert
        Assert.NotNull(receivedPlaylist);

        // 新仕様ルール:
        // 1. 再生中の B2 および 再生済みの A1, C2 はキューに含まれない
        // 2. 未再生曲（B1, B3, A2, A3, C1, C3）の計6曲がキューに残る
        Assert.Equal(6, receivedPlaylist.Count);
        Assert.DoesNotContain(receivedPlaylist, t => t.Title == "A1");
        Assert.DoesNotContain(receivedPlaylist, t => t.Title == "B2");
        Assert.DoesNotContain(receivedPlaylist, t => t.Title == "C2");
        Assert.Contains(receivedPlaylist, t => t.Title == "B1");
        Assert.Contains(receivedPlaylist, t => t.Title == "B3");
        Assert.Contains(receivedPlaylist, t => t.Title == "A2");
        Assert.Contains(receivedPlaylist, t => t.Title == "A3");
        Assert.Contains(receivedPlaylist, t => t.Title == "C1");
        Assert.Contains(receivedPlaylist, t => t.Title == "C3");
    }

    /// <summary>
    /// SetPlaylistに空リストを設定した際、再生が停止され、TrackChangedイベントにnullが通知されることを検証します。
    /// </summary>
    [Fact]
    public void SetPlaylist_空リスト設定時_再生が停止しTrackChangedにnullが通知される()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(3);
        sut.SetPlaylist(tracks);

        Track? receivedTrack = tracks[0];
        bool trackChangedFired = false;
        sut.TrackChanged += t =>
        {
            receivedTrack = t;
            trackChangedFired = true;
        };

        bool playbackStoppedFired = false;
        sut.PlaybackStopped += () => playbackStoppedFired = true;

        // Act - 空リストを設定（キュークリア相当）
        sut.SetPlaylist(new List<Track>());

        // Assert
        Assert.True(trackChangedFired);
        Assert.Null(receivedTrack);
        Assert.True(playbackStoppedFired);
        Assert.False(sut.IsPlaying);
    }

    /// <summary>
    /// キューが空の状態でStopを実行した際、TrackChangedイベントにnullが通知されることを検証します。
    /// </summary>
    [Fact]
    public void Stop_キューが空の状態で呼び出し時_TrackChangedにnullが通知される()
    {
        // Arrange
        using var sut = new AudioService();
        Track? receivedTrack = new Track { Title = "Dummy" };
        bool trackChangedFired = false;
        sut.TrackChanged += t =>
        {
            receivedTrack = t;
            trackChangedFired = true;
        };

        // Act
        sut.Stop();

        // Assert
        Assert.True(trackChangedFired);
        Assert.Null(receivedTrack);
    }

    /// <summary>
    /// アルバムの楽曲がシャッフル再生された後、シャッフルを解除した際に残りの未再生トラックがトラック番号昇順に復元されることを検証します。
    /// （新仕様: 現在再生中曲はキューに含まれない）
    /// </summary>
    [Fact]
    public void IsShuffleEnabled_シャッフル解除時_アルバムキューの未再生曲がトラック昇順に復元される()
    {
        // Arrange
        using var sut = new AudioService();
        var album = new List<Track>
        {
            new Track { FilePath = @"C:\Music\A1.mp3", Title = "A1", Album = "Album First", TrackNumber = 1 },
            new Track { FilePath = @"C:\Music\A2.mp3", Title = "A2", Album = "Album First", TrackNumber = 2 },
            new Track { FilePath = @"C:\Music\A3.mp3", Title = "A3", Album = "Album First", TrackNumber = 3 },
            new Track { FilePath = @"C:\Music\A4.mp3", Title = "A4", Album = "Album First", TrackNumber = 4 },
            new Track { FilePath = @"C:\Music\A5.mp3", Title = "A5", Album = "Album First", TrackNumber = 5 },
            new Track { FilePath = @"C:\Music\A6.mp3", Title = "A6", Album = "Album First", TrackNumber = 6 }
        };
        sut.SetPlaylist(album, album[0]); // A1 再生開始、AlbumQueue は A2〜A6 (5曲)
        sut.IsShuffleEnabled = true;

        Track? activeTrack = null;
        sut.TrackChanged += t => activeTrack = t;

        // シャッフル再生の模擬:
        // A4 を再生（現在再生中曲となり、キューから除外）
        sut.PlayTrack(album[3]); // A4

        List<Track>? receivedPlaylist = null;
        sut.PlaylistChanged += p => receivedPlaylist = p;

        // Act - シャッフル解除
        sut.IsShuffleEnabled = false;

        // Assert
        Assert.NotNull(receivedPlaylist);
        // 残り未再生曲は 4曲 (A2, A3, A5, A6)
        Assert.Equal(4, receivedPlaylist.Count);

        // トラック番号昇順（2, 3, 5, 6）に並ぶこと
        Assert.Equal("A2", receivedPlaylist[0].Title);
        Assert.Equal(2u, receivedPlaylist[0].TrackNumber);

        Assert.Equal("A3", receivedPlaylist[1].Title);
        Assert.Equal(3u, receivedPlaylist[1].TrackNumber);

        Assert.Equal("A5", receivedPlaylist[2].Title);
        Assert.Equal(5u, receivedPlaylist[2].TrackNumber);

        Assert.Equal("A6", receivedPlaylist[3].Title);
        Assert.Equal(6u, receivedPlaylist[3].TrackNumber);

        // 現在再生中の A4 が維持されていること
        Assert.Equal("A4", activeTrack?.Title);
    }

    /// <summary>
    /// RemoveTrackを呼び出した際、キューおよび元プレイリストから対象トラックが削除されることを検証します。
    /// （新仕様: 現在再生中曲を除く残りキューから削除）
    /// </summary>
    [Fact]
    public void RemoveTrack_指定トラックが正常に削除されPlaylistChangedが発火する()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(3); // tracks[0]再生、tracks[1], tracks[2]がキュー
        sut.SetPlaylist(tracks);

        List<Track>? receivedPlaylist = null;
        sut.PlaylistChanged += p => receivedPlaylist = p;

        // Act
        sut.RemoveTrack(tracks[1]);

        // Assert
        Assert.NotNull(receivedPlaylist);
        // tracks[1] 削除後は tracks[2] の 1曲のみ
        Assert.Single(receivedPlaylist);
        Assert.DoesNotContain(receivedPlaylist, t => t.FilePath == tracks[1].FilePath);
    }

    /// <summary>
    /// ApplyShuffleSettings で設定を更新した際、設定がクローン保持され、シャッフル有効中であれば AlbumQueue のみが再シャッフルされ UserQueue に干渉しないことを検証します。
    /// </summary>
    [Fact]
    public void ApplyShuffleSettings_シャッフル有効中に設定変更時_AlbumQueueのみ再シャッフルされUserQueueは維持されること()
    {
        // Arrange
        var generator = new ReverseShuffleOrderGenerator();
        using var sut = new AudioService(shuffleOrderGenerator: generator);
        var tracks = CreateSampleTracks(5); // tracks[0]再生、tracks[1..4]がAlbumQueue
        sut.SetPlaylist(tracks);
        var reservedTrack = new Track { FilePath = @"C:\Music\reserved.mp3", Title = "Reserved" };
        sut.EnqueueTracks(new[] { reservedTrack }, playNext: true);
        sut.IsShuffleEnabled = true;

        int generateCountBefore = generator.GenerateOrderCallCount;
        List<Track>? notifiedPlaylist = null;
        sut.PlaylistChanged += p => notifiedPlaylist = p;

        var newSettings = new ShuffleSettings
        {
            Mode = ShuffleMode.Probabilistic,
            ArtistAffinity = -0.5,
            PlayCountBalance = 0.7,
        };

        // Act
        sut.ApplyShuffleSettings(newSettings);
        ShuffleSettings modifiedSettings = newSettings.WithArtistAffinity(1.0); // 呼び出し側の派生変更が内部へ波及しないこと
        Assert.Equal(1.0, modifiedSettings.ArtistAffinity);

        // Assert（Probabilistic モード切替時は SelectNextTrack で AlbumQueue が再構成され、UserQueue は維持されること）
        Assert.Equal(-0.5, sut.ShuffleSettings.ArtistAffinity);
        Assert.Equal(0.7, sut.ShuffleSettings.PlayCountBalance);
        Assert.Equal(ShuffleMode.Probabilistic, sut.ShuffleSettings.Mode);
        Assert.True(generator.SelectNextTrackCallCount > 0);
        Assert.NotNull(notifiedPlaylist);
        Assert.Single(sut.UserQueue);
        Assert.Equal(reservedTrack.FilePath, sut.UserQueue[0].FilePath);
        Assert.Equal(reservedTrack.FilePath, notifiedPlaylist![0].FilePath);

        // FullCycle へ戻した際は GenerateOrder で AlbumQueue が再シャッフルされること
        sut.ApplyShuffleSettings(new ShuffleSettings { Mode = ShuffleMode.FullCycle, ArtistAffinity = -0.3 });
        Assert.Equal(generateCountBefore + 1, generator.GenerateOrderCallCount);
        Assert.Single(sut.UserQueue);
        Assert.Equal(reservedTrack.FilePath, sut.UserQueue[0].FilePath);
    }

    /// <summary>
    /// コンストラクタで ISettingsService を渡した場合、起動時に保存済みの ShuffleSettings が自動読み込み・適用されることを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_SettingsService指定時_初期ShuffleSettingsが自動適用されること()
    {
        // Arrange
        var initialSettings = AppSettings.Default.WithPlayback(p => p.WithShuffleSettings(new ShuffleSettings
        {
            Mode = ShuffleMode.Probabilistic,
            ArtistAffinity = -0.9,
            AlbumAffinity = 0.3,
            YearAffinity = -0.2,
            PlayCountBalance = 0.4,
        }));
        var settingsService = new StubSettingsService(initialSettings);

        // Act
        using var sut = new AudioService(settingsService: settingsService);

        // Assert
        Assert.Equal(initialSettings.Playback.ShuffleSettings, sut.ShuffleSettings);
    }

    /// <summary>
    /// ApplyShuffleSettings に null を渡した場合、設定が安全に既定値へリセットされることを検証します。
    /// </summary>
    [Fact]
    public void ApplyShuffleSettings_Null指定時_既定値へリセットされること()
    {
        // Arrange
        using var sut = new AudioService();
        sut.ApplyShuffleSettings(new ShuffleSettings
        {
            Mode = ShuffleMode.Probabilistic,
            ArtistAffinity = -0.7,
            PlayCountBalance = 0.5,
        });

        // Act
        sut.ApplyShuffleSettings(null);

        // Assert
        Assert.True(sut.ShuffleSettings.IsDefault);
        Assert.Equal(ShuffleMode.FullCycle, sut.ShuffleSettings.Mode);
        Assert.Equal(0.0, sut.ShuffleSettings.ArtistAffinity);
        Assert.Equal(0.0, sut.ShuffleSettings.PlayCountBalance);
    }

    /// <summary>
    /// Probabilistic モード有効時に先読みキューが展開され、UserQueue が最優先で維持されつつ
    /// 全曲リピートが自動強制 ON となり、OFF 要求を抑止して先読みキューが逐次補充され続けることを検証します（CN-PQ-010）。
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task Probabilisticモード_UserQueue維持とリピート有無による先読み補充および終了挙動が正しいこと()
    {
        // Arrange
        var generator = new AudioEffector.Domain.Services.WeightedShuffleOrderGenerator(new Random(42));
        using var sut = new AudioService(shuffleOrderGenerator: generator);
        var tracks = CreateSampleTracks(4);
        var reservedTrack = new Track { FilePath = @"C:\Music\reserved_prob.mp3", Title = "ReservedProb" };

        sut.ApplyShuffleSettings(new ShuffleSettings { Mode = ShuffleMode.Probabilistic });
        sut.IsShuffleEnabled = true;
        sut.SetPlaylist(tracks, tracks[0]);
        sut.EnqueueTracks(new[] { reservedTrack }, playNext: true);

        // Act & Assert: 強制リピート ON、UserQueue 維持、AlbumQueue 先読み展開
        Assert.True(sut.IsRepeatEnabled);
        Assert.Single(sut.UserQueue);
        Assert.Equal(reservedTrack.FilePath, sut.UserQueue[0].FilePath);
        Assert.Equal(tracks.Count, sut.AlbumQueue.Count);

        // NextAsync 1回目: 予約キューが優先消費されること（ファイル未存在のため Failed だがキューは消費される）
        await sut.NextAsync();
        Assert.Empty(sut.UserQueue);
        Assert.Equal(tracks.Count, sut.AlbumQueue.Count);

        // NextAsync 2回目: 強制リピート ON により AlbumQueue から消費後に自動補充され件数が維持されること
        await sut.NextAsync();
        Assert.Equal(tracks.Count, sut.AlbumQueue.Count);

        // 確率抽選＋シャッフル ON 中にリピート OFF を要求しても強制 ON が維持され、先読み消化後も PlaylistEnded にならず補充され続けること
        sut.IsRepeatEnabled = false;
        Assert.True(sut.IsRepeatEnabled);
        bool playlistEndedRaised = false;
        sut.PlaylistEnded += (_, _) => playlistEndedRaised = true;
        int initialCount = sut.AlbumQueue.Count;
        for (int i = 0; i <= initialCount + 2; i++)
        {
            await sut.NextAsync();
        }

        Assert.False(playlistEndedRaised);
        Assert.Equal(tracks.Count, sut.AlbumQueue.Count);
    }

    /// <summary>
    /// 確率抽選モード選択時およびシャッフル ON 切替時に全曲リピートが強制 ON へ遷移して RepeatChanged が通知され、
    /// 確率抽選＋シャッフル ON 中のリピート OFF 要求が抑止されることを検証します（CN-PQ-010）。
    /// </summary>
    [Fact]
    public void Probabilisticモード_シャッフルON中切替とOFF要求抑止でリピートが強制ON維持され通知されること()
    {
        // Arrange 1: リピート OFF・シャッフル ON（一巡保証）→ 確率抽選へ切替
        using var sut1 = new AudioService();
        var repeatEvents1 = new List<bool>();
        sut1.RepeatChanged += v => repeatEvents1.Add(v);
        sut1.IsShuffleEnabled = true;
        Assert.False(sut1.IsRepeatEnabled);

        // Act 1
        sut1.ApplyShuffleSettings(new ShuffleSettings { Mode = ShuffleMode.Probabilistic });

        // Assert 1
        Assert.True(sut1.IsRepeatEnabled);
        Assert.Equal([true], repeatEvents1);

        // Act 1b: リピート OFF 要求は抑止されイベントも発火しないこと
        sut1.IsRepeatEnabled = false;
        Assert.True(sut1.IsRepeatEnabled);
        Assert.Equal([true], repeatEvents1);

        // Arrange 2: リピート OFF・確率抽選（シャッフル OFF）→ シャッフル ON へ切替
        using var sut2 = new AudioService();
        var repeatEvents2 = new List<bool>();
        sut2.RepeatChanged += v => repeatEvents2.Add(v);
        sut2.ApplyShuffleSettings(new ShuffleSettings { Mode = ShuffleMode.Probabilistic });
        Assert.False(sut2.IsRepeatEnabled);
        Assert.Empty(repeatEvents2);

        // Act 2
        sut2.IsShuffleEnabled = true;

        // Assert 2
        Assert.True(sut2.IsRepeatEnabled);
        Assert.Equal([true], repeatEvents2);
    }

    /// <summary>
    /// 確率抽選モードから一巡保証モードへ戻した際やシャッフル OFF へ切り替えた際は、
    /// 従来どおりリピート ON/OFF を自由に切り替えられ、OFF 時はキュー末尾で PlaylistEnded が発火することを検証します（CN-PQ-010, CN-PQ-012）。
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task Probabilisticモード解除またはシャッフルOFF復帰時_リピートOFF切替とキュー終了が従来どおり動作すること()
    {
        // Arrange 1: 確率抽選 → 一巡保証へ戻す
        var generator = new AudioEffector.Domain.Services.WeightedShuffleOrderGenerator(new Random(77));
        using var sut = new AudioService(shuffleOrderGenerator: generator);
        var tracks = CreateSampleTracks(3);
        sut.ApplyShuffleSettings(new ShuffleSettings { Mode = ShuffleMode.Probabilistic });
        sut.IsShuffleEnabled = true;
        sut.SetPlaylist(tracks, tracks[0]);
        Assert.True(sut.IsRepeatEnabled);

        var repeatEvents = new List<bool>();
        sut.RepeatChanged += v => repeatEvents.Add(v);

        // Act 1: 一巡保証へ戻してリピート OFF
        sut.ApplyShuffleSettings(new ShuffleSettings { Mode = ShuffleMode.FullCycle });
        sut.IsRepeatEnabled = false;

        // Assert 1
        Assert.False(sut.IsRepeatEnabled);
        Assert.Equal([false], repeatEvents);

        bool playlistEndedRaised = false;
        sut.PlaylistEnded += (_, _) => playlistEndedRaised = true;
        int remaining = sut.AlbumQueue.Count;
        for (int i = 0; i <= remaining; i++)
        {
            await sut.NextAsync();
        }

        Assert.True(playlistEndedRaised);
        Assert.Empty(sut.AlbumQueue);

        // Arrange 2: 確率抽選＋シャッフル ON → シャッフル OFF へ戻す
        sut.ApplyShuffleSettings(new ShuffleSettings { Mode = ShuffleMode.Probabilistic });
        sut.IsShuffleEnabled = true;
        Assert.True(sut.IsRepeatEnabled);

        // Act 2
        sut.IsShuffleEnabled = false;
        sut.IsRepeatEnabled = false;

        // Assert 2
        Assert.False(sut.IsRepeatEnabled);
    }

    /// <summary>
    /// IListeningStatsRepository を注入した AudioService で PlayCountBalance を設定した場合、
    /// シャッフルコンテキストへ楽曲別再生回数マップが正しく渡されることを検証します。
    /// </summary>
    [Fact]
    public void AudioService_ListeningStatsRepository注入かつPlayCountBalance設定時_再生回数マップが生成基盤へ渡されること()
    {
        // Arrange
        var tracks = CreateSampleTracks(5);
        var capturingGenerator = new CapturingShuffleOrderGenerator();
        var statsData = new AudioEffector.Domain.ReadModels.ListeningStatsSnapshot(
            [
                new TrackListeningStat(
                    tracks[1].Id,
                    playCount: 25,
                    totalListeningDuration: TimeSpan.FromMinutes(75),
                    lastPlayedAt: DateTime.UtcNow),
                new TrackListeningStat(
                    tracks[2].Id,
                    playCount: 3,
                    totalListeningDuration: TimeSpan.FromMinutes(9),
                    lastPlayedAt: DateTime.UtcNow),
            ],
            Array.Empty<TrackPlayRecord>());
        var statsRepo = new StubListeningStatsRepository(statsData);
        using var sut = new AudioService(
            shuffleOrderGenerator: capturingGenerator,
            listeningStatsRepository: statsRepo);

        sut.ApplyShuffleSettings(new ShuffleSettings
        {
            Mode = ShuffleMode.FullCycle,
            PlayCountBalance = 0.8,
        });
        sut.IsShuffleEnabled = true;

        // Act
        sut.SetPlaylist(tracks, tracks[0]);

        // Assert
        Assert.NotNull(capturingGenerator.LastContext);
        Assert.NotNull(capturingGenerator.LastContext!.PlayCounts);
        Assert.Equal(25, capturingGenerator.LastContext.PlayCounts![tracks[1].Id]);
        Assert.Equal(3, capturingGenerator.LastContext.PlayCounts[tracks[2].Id]);
    }

    /// <summary>
    /// FullCycle 再生途中で ApplyShuffleSettings を呼び出しても、既に消費済みの既再生曲が AlbumQueue へ復活せず一巡保証が維持されることを検証します。
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task FullCycle再生途中_ApplyShuffleSettings実行時_既再生曲がAlbumQueueへ復活しないこと()
    {
        // Arrange
        var generator = new AudioEffector.Domain.Services.WeightedShuffleOrderGenerator(new Random(101));
        using var sut = new AudioService(shuffleOrderGenerator: generator);
        var tracks = CreateSampleTracks(6);
        sut.IsShuffleEnabled = true;
        sut.SetPlaylist(tracks, tracks[0]);

        // 1曲進めて既再生曲を発生させる
        Track firstQueued = sut.AlbumQueue[0];
        await sut.NextAsync();
        int remainingBeforeChange = sut.AlbumQueue.Count;

        // Act: FullCycle のまま別パラメータへ設定変更
        sut.ApplyShuffleSettings(new ShuffleSettings
        {
            Mode = ShuffleMode.FullCycle,
            ArtistAffinity = -0.8,
        });

        // Assert: 未再生件数が維持され、初期再生曲や既に消費した曲が復活していないこと
        Assert.Equal(remainingBeforeChange, sut.AlbumQueue.Count);
        Assert.DoesNotContain(sut.AlbumQueue, t => t.FilePath == tracks[0].FilePath);
        Assert.DoesNotContain(sut.AlbumQueue, t => t.FilePath == firstQueued.FilePath);
    }

    /// <summary>
    /// Probabilistic モードで重複を含む先読みキューを展開した後にシャッフル OFF へ戻した場合、
    /// AlbumQueue が重複のない元のアルバム順（現在曲の次以降）へ復元されることを検証します。
    /// </summary>
    [Fact]
    public void ProbabilisticモードからシャッフルOFF復帰時_重複のない元のアルバム順へ復元されること()
    {
        // Arrange: 同じトラックばかり返すジェネレータで重複を含む先読みキューを確実に再現
        var repeatingGenerator = new ConstantPickShuffleOrderGenerator(pickIndex: 2);
        using var sut = new AudioService(shuffleOrderGenerator: repeatingGenerator);
        var tracks = CreateSampleTracks(5); // song1..song5

        sut.ApplyShuffleSettings(new ShuffleSettings { Mode = ShuffleMode.Probabilistic });
        sut.IsShuffleEnabled = true;
        sut.SetPlaylist(tracks, tracks[1]); // song2 を再生中、song3 が重複した先読みキューになる
        Assert.All(sut.AlbumQueue, t => Assert.Equal(tracks[2].FilePath, t.FilePath));

        // Act: シャッフル OFF へ復帰
        sut.IsShuffleEnabled = false;

        // Assert: song2 の次以降（song3, song4, song5）が重複なく元順序で復元されること
        Assert.Equal(3, sut.AlbumQueue.Count);
        Assert.Equal(tracks[2].FilePath, sut.AlbumQueue[0].FilePath);
        Assert.Equal(tracks[3].FilePath, sut.AlbumQueue[1].FilePath);
        Assert.Equal(tracks[4].FilePath, sut.AlbumQueue[2].FilePath);
    }

    /// <summary>
    /// 起動直後（ApplyShuffleSettings 未呼び出し）の状態でシャッフル有効の SetPlaylist を実行した際、
    /// ISettingsService に永続化された Probabilistic 設定および PlayCountBalance が初回から反映されることを検証します。
    /// </summary>
    [Fact]
    public void 起動直後_SettingsServiceに永続化されたProbabilistic設定が初回シャッフルへ反映されること()
    {
        // Arrange
        var tracks = CreateSampleTracks(4);
        var persistedSettings = AppSettings.Default.WithPlayback(p => p.WithShuffleSettings(new ShuffleSettings
        {
            Mode = ShuffleMode.Probabilistic,
            PlayCountBalance = 0.9,
        }));
        var settingsService = new StubSettingsService(persistedSettings);
        var capturingGenerator = new CapturingShuffleOrderGenerator();
        var statsRepo = new StubListeningStatsRepository(new AudioEffector.Domain.ReadModels.ListeningStatsSnapshot(
            [
                new TrackListeningStat(
                    tracks[1].Id,
                    playCount: 40,
                    totalListeningDuration: TimeSpan.FromMinutes(120),
                    lastPlayedAt: DateTime.UtcNow),
            ],
            Array.Empty<TrackPlayRecord>()));

        using var sut = new AudioService(
            settingsService: settingsService,
            shuffleOrderGenerator: capturingGenerator,
            listeningStatsRepository: statsRepo);

        // Act: ApplyShuffleSettings を呼ばずに直接シャッフル ON → SetPlaylist
        sut.IsShuffleEnabled = true;
        sut.SetPlaylist(tracks, tracks[0]);

        // Assert
        Assert.NotNull(capturingGenerator.LastContext);
        Assert.Equal(ShuffleMode.Probabilistic, capturingGenerator.LastContext!.Settings.Mode);
        Assert.Equal(0.9, capturingGenerator.LastContext.Settings.PlayCountBalance);
        Assert.NotNull(capturingGenerator.LastContext.PlayCounts);
        Assert.Equal(40, capturingGenerator.LastContext.PlayCounts![tracks[1].Id]);
    }

    /// <summary>
    /// リピート OFF かつ次アルバム移行なしで最終曲が末尾終了した際、
    /// 再生状態が停止・再生キューが空となりつつ、現在再生中楽曲が最後の楽曲のまま保持され TrackChanged(null) が発火しないことを検証します（CN-PQ-012）。
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task NextAsync_リピートOFFかつ次アルバム移行なしで末尾終了時_停止しキューが空で現在再生中楽曲が最後の楽曲のまま保持されること()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(3);
        sut.IsRepeatEnabled = false;
        sut.SetPlaylist(tracks, tracks[0]);

        await sut.NextAsync(); // 2曲目へ
        await sut.NextAsync(); // 3曲目（最終曲）へ
        Assert.Equal(tracks[2].FilePath, sut.CurrentTrack?.FilePath);
        Assert.Empty(sut.AlbumQueue);
        Assert.Empty(sut.UserQueue);

        var trackChangedEvents = new List<Track?>();
        var playbackStateEvents = new List<bool>();
        bool playbackStoppedRaised = false;
        bool playlistEndedRaised = false;
        sut.TrackChanged += t => trackChangedEvents.Add(t);
        sut.PlaybackStateChanged += isPlaying => playbackStateEvents.Add(isPlaying);
        sut.PlaybackStopped += () => playbackStoppedRaised = true;
        sut.PlaylistEnded += (_, _) => playlistEndedRaised = true;

        // Act: 最終曲から末尾終了へ遷移
        var result = await sut.NextAsync();

        // Assert
        Assert.Equal(AudioEffector.Application.ApplicationServices.NextTrackResult.StoppedAtEnd, result);
        Assert.True(playlistEndedRaised);
        Assert.True(playbackStoppedRaised);
        Assert.Contains(false, playbackStateEvents);
        Assert.DoesNotContain(null, trackChangedEvents);
        Assert.False(sut.IsPlaying);
        Assert.False(sut.IsPaused);
        Assert.Empty(sut.UserQueue);
        Assert.Empty(sut.AlbumQueue);
        Assert.Equal(0, sut.RemainingAlbumQueueCount);
        Assert.NotNull(sut.CurrentTrack);
        Assert.Equal(tracks[2].FilePath, sut.CurrentTrack!.FilePath);
    }

    /// <summary>
    /// リピート OFF での末尾終了時に PlaylistEnded ハンドラが単曲の次アルバムを開始した場合、
    /// キューが空であっても新しい再生開始として検知され、停止イベントが抑止され DelegatedToPlaylistEnded が返ることを検証します（CN-PQ-012）。
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task NextAsync_リピートOFFでPlaylistEndedハンドラが単曲の次アルバムを開始した時_停止イベントを抑止しDelegatedToPlaylistEndedを返すこと()
    {
        // Arrange
        using var sut = new AudioService();
        var album1Tracks = CreateSampleTracks(2);
        var nextAlbumSingleTrack = new Track
        {
            FilePath = @"C:\Music\next_album_only.mp3",
            Title = "Next Album Single",
            Artist = "Next Artist",
            Album = "Next Album",
        };
        sut.IsRepeatEnabled = false;
        sut.SetPlaylist(album1Tracks, album1Tracks[1]);

        bool playbackStoppedRaised = false;
        var playbackStateEvents = new List<bool>();
        sut.PlaybackStopped += () => playbackStoppedRaised = true;
        sut.PlaybackStateChanged += isPlaying => playbackStateEvents.Add(isPlaying);
        sut.PlaylistEnded += (_, _) => sut.SetPlaylist([nextAlbumSingleTrack], nextAlbumSingleTrack);

        // Act
        var result = await sut.NextAsync();

        // Assert
        Assert.Equal(AudioEffector.Application.ApplicationServices.NextTrackResult.DelegatedToPlaylistEnded, result);
        Assert.False(playbackStoppedRaised);
        Assert.Empty(playbackStateEvents);
        Assert.NotNull(sut.CurrentTrack);
        Assert.Equal(nextAlbumSingleTrack.FilePath, sut.CurrentTrack!.FilePath);
        Assert.Empty(sut.UserQueue);
        Assert.Empty(sut.AlbumQueue);
        Assert.Equal(0, sut.RemainingAlbumQueueCount);
    }

    /// <summary>
    /// リピート ON 時に最終曲から次曲へ進んだ際、PlaylistEnded へ遷移せず元コレクション先頭へループ再生されることを検証します（CN-PQ-012）。
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task NextAsync_リピートONで末尾到達時_元コレクション先頭へループすること()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(3);
        sut.IsRepeatEnabled = true;
        sut.SetPlaylist(tracks, tracks[2]); // 最終曲

        bool playlistEndedRaised = false;
        sut.PlaylistEnded += (_, _) => playlistEndedRaised = true;

        // Act
        await sut.NextAsync();

        // Assert
        Assert.False(playlistEndedRaised);
        Assert.NotNull(sut.CurrentTrack);
        Assert.Equal(tracks[0].FilePath, sut.CurrentTrack!.FilePath);
        Assert.Equal(2, sut.AlbumQueue.Count);
        Assert.Equal(tracks[1].FilePath, sut.AlbumQueue[0].FilePath);
        Assert.Equal(tracks[2].FilePath, sut.AlbumQueue[1].FilePath);
    }

    /// <summary>
    /// リピート OFF での末尾終了停止後に再生（TogglePlayPause）を押した際、
    /// 保持されている最後の楽曲が対象として安全に再再生要求されることを検証します（CN-PQ-012）。
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task TogglePlayPause_リピートOFF末尾停止後に再実行時_保持された最後の楽曲が再再生対象となること()
    {
        // Arrange
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(2);
        sut.IsRepeatEnabled = false;
        sut.SetPlaylist(tracks, tracks[1]); // 最終曲

        var endResult = await sut.NextAsync();
        Assert.Equal(AudioEffector.Application.ApplicationServices.NextTrackResult.StoppedAtEnd, endResult);
        Assert.Equal(tracks[1].FilePath, sut.CurrentTrack?.FilePath);

        Track? replayedTrack = null;
        sut.TrackChanged += t => replayedTrack = t;

        // Act: 末尾停止状態から再生ボタンを押す
        sut.TogglePlayPause();

        // Assert: 残っている最後の楽曲で再再生が開始要求されること
        Assert.NotNull(replayedTrack);
        Assert.Equal(tracks[1].FilePath, replayedTrack!.FilePath);
        Assert.Equal(tracks[1].FilePath, sut.CurrentTrack?.FilePath);
    }

    /// <summary>
    /// 自然完奏経路（OnTrackEndedCore）によるリピート OFF 末尾停止時に PositionChanged(TimeSpan.Zero) が発火して最後の楽曲が保持され、
    /// 末尾停止後に旧 playbackId の遅延 OnTrackEndedCore 通知が到達してもイベントが二重発火しないことを検証します（CN-PQ-012）。
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task OnTrackEndedCore_リピートOFF末尾終了および遅延旧playbackId通知時_二重発火せずPositionChanged0と最終曲が保持されること()
    {
        // Arrange 1: 自然完奏経路（OnTrackEndedCore）での末尾停止 + 同一 playbackId の遅延再到達
        using var sut = new AudioService();
        var tracks = CreateSampleTracks(2);
        sut.IsRepeatEnabled = false;
        sut.SetPlaylist(tracks, tracks[1]); // 最終曲

        var playbackIdField = typeof(AudioService).GetField(
            "_currentPlaybackId",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var onTrackEndedCoreMethod = typeof(AudioService).GetMethod(
            "OnTrackEndedCore",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(playbackIdField);
        Assert.NotNull(onTrackEndedCoreMethod);

        Guid originalPlaybackId = Guid.NewGuid();
        playbackIdField!.SetValue(sut, originalPlaybackId);

        int playlistEndedCount = 0;
        int playbackStoppedCount = 0;
        int playbackStateFalseCount = 0;
        var positionEvents = new List<TimeSpan>();
        var trackChangedEvents = new List<Track?>();
        sut.PlaylistEnded += (_, _) => playlistEndedCount++;
        sut.PlaybackStopped += () => playbackStoppedCount++;
        sut.PlaybackStateChanged += isPlaying =>
        {
            if (!isPlaying) playbackStateFalseCount++;
        };
        sut.PositionChanged += pos => positionEvents.Add(pos);
        sut.TrackChanged += t => trackChangedEvents.Add(t);

        // Act 1: 自然完奏で末尾停止 → 直後に旧 playbackId の遅延通知が到達
        onTrackEndedCoreMethod!.Invoke(sut, [originalPlaybackId]);
        onTrackEndedCoreMethod.Invoke(sut, [originalPlaybackId]);

        // Assert 1: 停止イベント群は 1 回のみ発火し、PositionChanged(TimeSpan.Zero) 通知・最終曲保持・_currentPlaybackId 無効化が行われること
        Assert.Equal(1, playlistEndedCount);
        Assert.Equal(1, playbackStoppedCount);
        Assert.Equal(1, playbackStateFalseCount);
        Assert.Equal([TimeSpan.Zero], positionEvents);
        Assert.DoesNotContain(null, trackChangedEvents);
        Assert.Equal(tracks[1].FilePath, sut.CurrentTrack?.FilePath);
        Assert.Equal(Guid.Empty, (Guid)playbackIdField.GetValue(sut)!);

        // Arrange 2: 手動 NextAsync() で末尾停止した直後に旧 playbackId の遅延 OnTrackEndedCore が到達
        Guid manualPlaybackId = Guid.NewGuid();
        playbackIdField.SetValue(sut, manualPlaybackId);
        playlistEndedCount = 0;
        playbackStoppedCount = 0;
        playbackStateFalseCount = 0;
        positionEvents.Clear();

        // Act 2: 手動 NextAsync() で末尾停止 → 直後に旧 playbackId の遅延通知
        var manualResult = await sut.NextAsync();
        onTrackEndedCoreMethod.Invoke(sut, [manualPlaybackId]);

        // Assert 2: 遅延 OnTrackEndedCore が遮断され二重発火しないこと
        Assert.Equal(AudioEffector.Application.ApplicationServices.NextTrackResult.StoppedAtEnd, manualResult);
        Assert.Equal(1, playlistEndedCount);
        Assert.Equal(1, playbackStoppedCount);
        Assert.Equal(1, playbackStateFalseCount);
        Assert.Equal([TimeSpan.Zero], positionEvents);
        Assert.Equal(tracks[1].FilePath, sut.CurrentTrack?.FilePath);
    }

    private sealed class ConstantPickShuffleOrderGenerator : AudioEffector.Domain.Services.IShuffleOrderGenerator
    {
        private readonly int _pickIndex;

        public ConstantPickShuffleOrderGenerator(int pickIndex)
        {
            _pickIndex = pickIndex;
        }

        public IReadOnlyList<Track> GenerateOrder(AudioEffector.Domain.Services.ShuffleContext context) =>
            context.Candidates;

        public Track? SelectNextTrack(AudioEffector.Domain.Services.ShuffleContext context) =>
            context.Candidates.Count > _pickIndex
                ? context.Candidates[_pickIndex]
                : (context.Candidates.Count > 0 ? context.Candidates[0] : null);
    }

    private sealed class CapturingShuffleOrderGenerator : AudioEffector.Domain.Services.IShuffleOrderGenerator
    {
        public AudioEffector.Domain.Services.ShuffleContext? LastContext { get; private set; }

        public IReadOnlyList<Track> GenerateOrder(AudioEffector.Domain.Services.ShuffleContext context)
        {
            LastContext = context;
            return context.Candidates;
        }

        public Track? SelectNextTrack(AudioEffector.Domain.Services.ShuffleContext context)
        {
            LastContext = context;
            return context.Candidates.Count > 0 ? context.Candidates[0] : null;
        }
    }

    private sealed class StubListeningStatsRepository : AudioEffector.Domain.Repositories.IListeningStatsRepository
    {
        private readonly List<TrackListeningStat> _trackStats;
        private readonly List<TrackPlayRecord> _playRecords;

        public StubListeningStatsRepository(AudioEffector.Domain.ReadModels.ListeningStatsSnapshot data)
        {
            _trackStats = data.TrackStats.ToList();
            _playRecords = data.PlayRecords.ToList();
        }

        public Task<TrackListeningStat?> GetTrackStatAsync(AudioEffector.Domain.ValueObjects.TrackId trackId, CancellationToken cancellationToken = default)
            => Task.FromResult(_trackStats.FirstOrDefault(s => s.TrackId == trackId));

        public Task<IReadOnlyList<TrackListeningStat>> GetAllTrackStatsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<TrackListeningStat>>(_trackStats.ToList());

        public Task<IReadOnlyList<TrackPlayRecord>> GetPlayRecordsAsync(
            StatsDateRange? range = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<TrackPlayRecord>>(
                range == null || range.IsUnbounded
                    ? _playRecords.ToList()
                    : _playRecords.Where(r => range.Contains(r.PlayedAt)).ToList());

        public Task<TrackListeningStat> RecordPlaybackAsync(
            AudioEffector.Domain.ValueObjects.TrackId trackId,
            DateTime playedAt,
            TimeSpan playedDuration,
            CancellationToken cancellationToken = default)
        {
            TrackListeningStat? stat = _trackStats.FirstOrDefault(s => s.TrackId == trackId);
            if (stat == null)
            {
                stat = new TrackListeningStat(trackId);
                _trackStats.Add(stat);
            }

            stat.RecordPlaybackCompleted(playedAt, playedDuration);
            _playRecords.Add(new TrackPlayRecord(playedAt, trackId, playedDuration));
            return Task.FromResult(stat);
        }

        public Task ClearAllAsync(CancellationToken cancellationToken = default)
        {
            _trackStats.Clear();
            _playRecords.Clear();
            return Task.CompletedTask;
        }
    }

    private sealed class ReverseShuffleOrderGenerator : AudioEffector.Domain.Services.IShuffleOrderGenerator
    {
        public int GenerateOrderCallCount { get; private set; }

        public int SelectNextTrackCallCount { get; private set; }

        public IReadOnlyList<Track> GenerateOrder(AudioEffector.Domain.Services.ShuffleContext context)
        {
            GenerateOrderCallCount++;
            return context.Candidates.Reverse().ToList();
        }

        public Track? SelectNextTrack(AudioEffector.Domain.Services.ShuffleContext context)
        {
            SelectNextTrackCallCount++;
            return context.Candidates.Count > 0 ? context.Candidates[^1] : null;
        }
    }

    private sealed class StubSettingsService : AudioEffector.Application.ApplicationServices.ISettingsService
    {
        private AppSettings _settings;
        private AudioEffector.Application.Settings.SystemAppSettings _systemSettings = AudioEffector.Application.Settings.SystemAppSettings.Default;

        public StubSettingsService(AppSettings settings)
        {
            _settings = settings;
        }

        public System.Threading.Tasks.Task<AppSettings> LoadSettingsAsync(System.Threading.CancellationToken cancellationToken = default) =>
            System.Threading.Tasks.Task.FromResult(_settings);

        public System.Threading.Tasks.Task SaveSettingsAsync(AppSettings settings, System.Threading.CancellationToken cancellationToken = default)
        {
            _settings = settings;
            return System.Threading.Tasks.Task.CompletedTask;
        }

        public System.Threading.Tasks.Task UpdateSettingsAsync(Func<AppSettings, AppSettings> update, System.Threading.CancellationToken cancellationToken = default)
        {
            _settings = update(_settings);
            return System.Threading.Tasks.Task.CompletedTask;
        }

        public System.Threading.Tasks.Task<AudioEffector.Application.Settings.SystemAppSettings> LoadSystemSettingsAsync(System.Threading.CancellationToken cancellationToken = default) =>
            System.Threading.Tasks.Task.FromResult(_systemSettings);

        public System.Threading.Tasks.Task SaveSystemSettingsAsync(AudioEffector.Application.Settings.SystemAppSettings settings, System.Threading.CancellationToken cancellationToken = default)
        {
            _systemSettings = settings;
            return System.Threading.Tasks.Task.CompletedTask;
        }

        public System.Threading.Tasks.Task UpdateSystemSettingsAsync(Func<AudioEffector.Application.Settings.SystemAppSettings, AudioEffector.Application.Settings.SystemAppSettings> update, System.Threading.CancellationToken cancellationToken = default)
        {
            _systemSettings = update(_systemSettings);
            return System.Threading.Tasks.Task.CompletedTask;
        }

        public System.Threading.Tasks.Task<T?> GetSettingAsync<T>(string key, T? defaultValue = default, System.Threading.CancellationToken cancellationToken = default) =>
            System.Threading.Tasks.Task.FromResult(defaultValue);

        public System.Threading.Tasks.Task SaveSettingAsync<T>(string key, T value, System.Threading.CancellationToken cancellationToken = default) =>
            System.Threading.Tasks.Task.CompletedTask;

        public System.Threading.Tasks.Task<IReadOnlyDictionary<string, string>> GetAllSettingsAsync(System.Threading.CancellationToken cancellationToken = default) =>
            System.Threading.Tasks.Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
    }
}

