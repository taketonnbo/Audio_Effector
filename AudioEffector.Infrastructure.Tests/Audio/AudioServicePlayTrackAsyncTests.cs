using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Audio;
using Moq;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AudioEffector.Infrastructure.Tests.Audio;

[Trait("Category", "Integration")]
public sealed class AudioServicePlayTrackAsyncTests : IDisposable
{
    private readonly List<string> _tempFiles = [];

    public void Dispose()
    {
        foreach (string path in _tempFiles)
        {
            if (File.Exists(path))
            {
                try
                {
                    File.Delete(path);
                }
                catch (IOException)
                {
                    // テスト終了時のファイルハンドル解放遅延は無視する
                }
            }
        }
    }

    /// <summary>
    /// 予約キューに積まれた楽曲の再生開始前にトークンがキャンセルされた場合、予約キューと現在曲が維持され TrackChanged / PlaylistChanged が発火しないことを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_再生開始前キャンセル時_予約キューと現在曲が維持され通知されない()
    {
        // Arrange
        string wavPath = CreateSilentWavFile();
        var trackB = CreateTrack(wavPath, "Track B");
        using var cts = new CancellationTokenSource();

        var settingsService = new Mock<ISettingsService>();
        settingsService
            .Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                // デコード後・出力デバイス開始前に期限切れ（キャンセル）が発生した状況を再現する
                cts.Cancel();
                return new AppSettings();
            });

        using var sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService.Object, new CapturingOutputFactory());
        sut.EnqueueTracks([trackB], playNext: false);

        int trackChangedCount = 0;
        int playlistChangedCount = 0;
        sut.TrackChanged += _ => trackChangedCount++;
        sut.PlaylistChanged += _ => playlistChangedCount++;

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.PlayTrackAsync(trackB, cts.Token));
        Assert.Single(sut.UserQueue);
        Assert.Equal(trackB.FilePath, sut.UserQueue[0].FilePath);
        Assert.Equal(0, trackChangedCount);
        Assert.Equal(0, playlistChangedCount);
        Assert.False(sut.IsPlaying);
    }

    /// <summary>
    /// 先行の PlayTrackAsync が準備中に後続リクエストで上書きされた場合、先行リクエストは false で終了し後続リクエストの予約キューおよび現在曲状態を巻き戻さないことを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_準備中に後続要求が割り込んだ場合_後続状態を巻き戻さずfalseを返す()
    {
        // Arrange
        string wavPathB = CreateSilentWavFile();
        string wavPathC = CreateSilentWavFile();
        var trackB = CreateTrack(wavPathB, "Track B");
        var trackC = CreateTrack(wavPathC, "Track C");

        AudioService? sut = null;
        int loadCount = 0;
        var settingsService = new Mock<ISettingsService>();
        settingsService
            .Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                if (Interlocked.Increment(ref loadCount) == 1)
                {
                    // 先行リクエスト B の準備中に後続リクエスト C を開始する
                    sut!.PlayTrack(trackC);
                }

                return new AppSettings();
            });

        sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService.Object, new CapturingOutputFactory());
        using (sut)
        {
            sut.EnqueueTracks([trackB, trackC], playNext: false);

            var notifiedTracks = new List<Track?>();
            sut.TrackChanged += t => notifiedTracks.Add(t);

            // Act
            bool startedB = await sut.PlayTrackAsync(trackB);

            // Assert
            Assert.False(startedB);
            Assert.Single(sut.UserQueue);
            Assert.Equal(trackB.FilePath, sut.UserQueue[0].FilePath);
            Assert.Contains(notifiedTracks, t => t != null && string.Equals(t.FilePath, trackC.FilePath, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(notifiedTracks, t => t != null && string.Equals(t.FilePath, trackB.FilePath, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// 破損した音声ファイルを PlayTrackAsync で再生しようとした場合、false を返し予約キューの楽曲が失われないことを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_破損ファイル指定時_予約キューを保持したままfalseを返す()
    {
        // Arrange
        string corruptPath = Path.Combine(Path.GetTempPath(), $"AudioEffectorCorrupt_{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(corruptPath, [0x01, 0x02, 0x03, 0x04]);
        _tempFiles.Add(corruptPath);

        var corruptTrack = CreateTrack(corruptPath, "Corrupt Track");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());
        sut.EnqueueTracks([corruptTrack], playNext: false);

        int trackChangedCount = 0;
        sut.TrackChanged += _ => trackChangedCount++;

        // Act
        bool started = await sut.PlayTrackAsync(corruptTrack);

        // Assert
        Assert.False(started);
        Assert.Single(sut.UserQueue);
        Assert.Equal(corruptTrack.FilePath, sut.UserQueue[0].FilePath);
        Assert.Equal(0, trackChangedCount);
    }

    /// <summary>
    /// 楽曲 A の再生中に破損した楽曲 B を PlayTrackAsync に渡した場合、false を返しつつ A の再生デバイスが破棄されず再生継続することを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_A再生中に破損ファイルB指定時_Aの再生を停止せずfalseを返す()
    {
        // Arrange
        string wavPathA = CreateSilentWavFile(durationSeconds: 1.5);
        string corruptPathB = Path.Combine(Path.GetTempPath(), $"AudioEffectorCorruptB_{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(corruptPathB, [0x01, 0x02, 0x03, 0x04]);
        _tempFiles.Add(corruptPathB);

        var trackA = CreateTrack(wavPathA, "Track A");
        var trackB = CreateTrack(corruptPathB, "Corrupt B");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());

        bool startedA = await sut.PlayTrackAsync(trackA);
        Assert.True(startedA);
        Assert.True(sut.IsPlaying);

        // Act
        bool startedB = await sut.PlayTrackAsync(trackB);

        // Assert
        Assert.False(startedB);
        Assert.True(sut.IsPlaying);
    }

    /// <summary>
    /// A 再生中に予約曲 B の PlayTrackAsync がキャンセルされても、A の自然終了時に次曲 B へ正常に自動送りされることを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_後続要求Bキャンセル時_再生中Aの自然終了でBへ自動送りされる()
    {
        // Arrange
        string wavPathA = CreateSilentWavFile(durationSeconds: 0.3);
        string wavPathB = CreateSilentWavFile(durationSeconds: 0.5);
        var trackA = CreateTrack(wavPathA, "Track A");
        var trackB = CreateTrack(wavPathB, "Track B");
        using var cts = new CancellationTokenSource();

        int loadCall = 0;
        var settingsService = new Mock<ISettingsService>();
        settingsService
            .Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                // 2回目（B の準備）でキャンセルする
                if (Interlocked.Increment(ref loadCall) == 2)
                {
                    cts.Cancel();
                }

                return new AppSettings();
            });

        var outputFactory = new CapturingOutputFactory();
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService.Object, outputFactory);
        var nextTrackStarted = new TaskCompletionSource<Track>(TaskCreationOptions.RunContinuationsAsynchronously);
        sut.TrackChanged += t =>
        {
            if (t != null && string.Equals(t.FilePath, trackB.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                nextTrackStarted.TrySetResult(t);
            }
        };

        Assert.True(await sut.PlayTrackAsync(trackA));
        sut.EnqueueTracks([trackB], playNext: false);

        // Act
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.PlayTrackAsync(trackB, cts.Token));

        // Assert: A が自然終了すると B がキューから消費されて再生へ遷移する
        outputFactory.LastPlayer!.SimulateNaturalEnd();
        Track startedTrack = await nextTrackStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Same(trackB, startedTrack);
        Assert.Empty(sut.UserQueue);
    }

    /// <summary>
    /// PlayTrackAsync の準備中に Stop が呼ばれた場合、先行要求が無効化され後から再生が始まらないことを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_準備中にStop呼び出し時_再生を開始せずfalseを返す()
    {
        // Arrange
        string wavPath = CreateSilentWavFile();
        var track = CreateTrack(wavPath, "Track Stopped");

        AudioService? sut = null;
        var settingsService = new Mock<ISettingsService>();
        settingsService
            .Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                sut!.Stop();
                return new AppSettings();
            });

        sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService.Object, new CapturingOutputFactory());
        using (sut)
        {
            // Act
            bool started = await sut.PlayTrackAsync(track);

            // Assert
            Assert.False(started);
            Assert.False(sut.IsPlaying);
        }
    }

    /// <summary>
    /// PlayTrackAsync の準備中に Volume を 0 へ変更した場合、切り替え後の新しい VolumeSampleProvider へ最新音量 0 が反映されることを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_準備中にVolumeを0へ変更時_新プロバイダへ最新音量0が反映される()
    {
        // Arrange
        string wavPath = CreateSilentWavFile(durationSeconds: 1.0);
        var track = CreateTrack(wavPath, "Track Volume");

        AudioService? sut = null;
        var settingsService = new Mock<ISettingsService>();
        settingsService
            .Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                sut!.Volume = 0f;
                return new AppSettings();
            });

        sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService.Object, new CapturingOutputFactory());
        using (sut)
        {
            sut.Volume = 0.8f;

            // Act
            bool started = await sut.PlayTrackAsync(track);

            // Assert
            Assert.True(started);
            Assert.Equal(0f, sut.Volume);
            FieldInfo? providerField = typeof(AudioService).GetField("_masterVolumeProvider", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(providerField);
            var masterVolumeProvider = Assert.IsType<VolumeSampleProvider>(providerField.GetValue(sut));
            Assert.Equal(0f, masterVolumeProvider.Volume);
        }
    }

    /// <summary>
    /// PlayTrackAsync の確定後通知が IUiDispatcher 経由で配信され、配信直前に Stop が割り込んだ場合は古い TrackChanged が配信されないことを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_通知配信前にStopが割り込んだ場合_UiDispatcher経由で古い通知が抑制される()
    {
        // Arrange
        string wavPath = CreateSilentWavFile(durationSeconds: 1.0);
        var track = CreateTrack(wavPath, "Track Stale Notification");

        AudioService? sut = null;
        int invokeCount = 0;
        var dispatcher = new Mock<IUiDispatcher>();
        dispatcher
            .Setup(d => d.Invoke(It.IsAny<Action>()))
            .Callback<Action>(action =>
            {
                invokeCount++;
                // 確定後の UI 通知が実行される直前に Stop() が割り込んだ状況を再現する
                sut!.Stop();
                action();
            });

        sut = new AudioService(dispatcher.Object, CreateDefaultSettingsService(), new CapturingOutputFactory());
        using (sut)
        {
            var notifiedTracks = new List<Track?>();
            sut.TrackChanged += t => notifiedTracks.Add(t);

            // Act
            bool started = await sut.PlayTrackAsync(track);

            // Assert
            Assert.True(started);
            Assert.Equal(1, invokeCount);
            Assert.DoesNotContain(notifiedTracks, t => t != null && string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// PlayPlaylistAsync でシャッフル・リピートを指定して再生した場合、開始曲の再生・AlbumQueue 展開・ShuffleChanged / RepeatChanged イベント発火が行われることを検証します。
    /// </summary>
    [Fact]
    public async Task PlayPlaylistAsync_シャッフルとリピート指定時_キュー展開と設定変更イベントが発火される()
    {
        // Arrange
        var tracks = Enumerable.Range(1, 3)
            .Select(i => CreateTrack(CreateSilentWavFile(durationSeconds: 0.5), $"Track {i}"))
            .ToList();

        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());
        bool? notifiedShuffle = null;
        bool? notifiedRepeat = null;
        sut.ShuffleChanged += v => notifiedShuffle = v;
        sut.RepeatChanged += v => notifiedRepeat = v;

        // Act
        Track? started = await sut.PlayPlaylistAsync(tracks, startTrack: tracks[1], shuffle: true, repeat: true);

        // Assert
        Assert.NotNull(started);
        Assert.Equal(tracks[1].FilePath, started.FilePath);
        Assert.True(sut.IsPlaying);
        Assert.True(sut.IsShuffleEnabled);
        Assert.True(sut.IsRepeatEnabled);
        Assert.Equal(true, notifiedShuffle);
        Assert.Equal(true, notifiedRepeat);
        Assert.Equal(2, sut.AlbumQueue.Count);
        Assert.DoesNotContain(sut.AlbumQueue, t => string.Equals(t.FilePath, tracks[1].FilePath, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// PlayPlaylistAsync で shuffle=true かつ開始曲未指定の場合、コレクション内から開始曲が選出され残り曲が AlbumQueue に展開されることを検証します。
    /// </summary>
    [Fact]
    public async Task PlayPlaylistAsync_シャッフル有効かつ開始曲未指定時_コレクション内から開始曲が選出される()
    {
        // Arrange
        var tracks = Enumerable.Range(1, 3)
            .Select(i => CreateTrack(CreateSilentWavFile(durationSeconds: 0.5), $"Shuffle Track {i}"))
            .ToList();

        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());

        // Act
        Track? started = await sut.PlayPlaylistAsync(tracks, startTrack: null, shuffle: true, repeat: null);

        // Assert
        Assert.NotNull(started);
        Assert.Contains(tracks, t => string.Equals(t.FilePath, started.FilePath, StringComparison.OrdinalIgnoreCase));
        Assert.True(sut.IsShuffleEnabled);
        Assert.False(sut.IsRepeatEnabled);
        Assert.Equal(2, sut.AlbumQueue.Count);
        Assert.DoesNotContain(sut.AlbumQueue, t => string.Equals(t.FilePath, started.FilePath, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// PlayPlaylistAsync で shuffle / repeat 未指定（null）の場合、本体の現在のシャッフル・リピート設定がそのまま維持されることを検証します。
    /// </summary>
    [Fact]
    public async Task PlayPlaylistAsync_シャッフルとリピート未指定時_現在の本体設定を維持する()
    {
        // Arrange
        var tracks = Enumerable.Range(1, 2)
            .Select(i => CreateTrack(CreateSilentWavFile(durationSeconds: 0.5), $"Keep Track {i}"))
            .ToList();

        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());
        sut.IsShuffleEnabled = false;
        sut.IsRepeatEnabled = true;

        int shuffleEventCount = 0;
        int repeatEventCount = 0;
        sut.ShuffleChanged += _ => shuffleEventCount++;
        sut.RepeatChanged += _ => repeatEventCount++;

        // Act
        Track? started = await sut.PlayPlaylistAsync(tracks, startTrack: null, shuffle: null, repeat: null);

        // Assert
        Assert.NotNull(started);
        Assert.Equal(tracks[0].FilePath, started.FilePath);
        Assert.False(sut.IsShuffleEnabled);
        Assert.True(sut.IsRepeatEnabled);
        Assert.Equal(0, shuffleEventCount);
        Assert.Equal(0, repeatEventCount);
        Assert.Single(sut.AlbumQueue);
        Assert.Equal(tracks[1].FilePath, sut.AlbumQueue[0].FilePath);
    }

    /// <summary>
    /// IsShuffleEnabled / IsRepeatEnabled のプロパティ更新時に ShuffleChanged / RepeatChanged イベントが発火されることを検証します。
    /// </summary>
    [Fact]
    public void IsShuffleEnabledとIsRepeatEnabled_値変更時_変更通知イベントが発火される()
    {
        // Arrange
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());
        var shuffleValues = new List<bool>();
        var repeatValues = new List<bool>();
        sut.ShuffleChanged += v => shuffleValues.Add(v);
        sut.RepeatChanged += v => repeatValues.Add(v);

        // Act
        sut.IsShuffleEnabled = true;
        sut.IsShuffleEnabled = true; // 同値では再発火しない
        sut.IsRepeatEnabled = true;
        sut.IsRepeatEnabled = false;

        // Assert
        Assert.Equal([true], shuffleValues);
        Assert.Equal([true, false], repeatValues);
    }

    /// <summary>
    /// PlayPlaylistAsync の通知配信直前に Stop が割り込んだ場合でも、曲通知は抑制しつつ最新のシャッフル・リピート状態は UI へ同期通知されることを検証します。
    /// </summary>
    [Fact]
    public async Task PlayPlaylistAsync_通知配信前にStopが割り込んだ場合_曲通知は抑制しつつシャッフルとリピート最新状態は同期される()
    {
        // Arrange
        var track = CreateTrack(CreateSilentWavFile(durationSeconds: 0.5), "Stop Race Track");
        AudioService? sut = null;
        var dispatcher = new Mock<IUiDispatcher>();
        dispatcher
            .Setup(d => d.Invoke(It.IsAny<Action>()))
            .Callback<Action>(action =>
            {
                sut!.Stop();
                action();
            });

        sut = new AudioService(dispatcher.Object, CreateDefaultSettingsService(), new CapturingOutputFactory());
        using (sut)
        {
            var notifiedTracks = new List<Track?>();
            var notifiedShuffles = new List<bool>();
            var notifiedRepeats = new List<bool>();
            sut.TrackChanged += t => notifiedTracks.Add(t);
            sut.ShuffleChanged += v => notifiedShuffles.Add(v);
            sut.RepeatChanged += v => notifiedRepeats.Add(v);

            // Act
            Track? started = await sut.PlayPlaylistAsync([track], shuffle: true, repeat: true, sourceName: "Race Playlist");

            // Assert
            Assert.NotNull(started);
            Assert.True(sut.IsShuffleEnabled);
            Assert.True(sut.IsRepeatEnabled);
            Assert.Equal([true], notifiedShuffles);
            Assert.Equal([true], notifiedRepeats);
            Assert.DoesNotContain(notifiedTracks, t => t != null && string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// 同一トラックが重複する [A, B, A, C] のプレイリストを startTrackIndex=2・シャッフル無効で開始した場合、指定出現位置を保持し残り曲が [C] のみになることを検証します。
    /// </summary>
    [Fact]
    public async Task PlayPlaylistAsync_同一トラック重複リストでstartTrackIndex指定時_指定出現位置を保持し残り曲が後続のみになる()
    {
        // Arrange
        var trackA = CreateTrack(CreateSilentWavFile(durationSeconds: 0.5), "Track A");
        var trackB = CreateTrack(CreateSilentWavFile(durationSeconds: 0.5), "Track B");
        var trackC = CreateTrack(CreateSilentWavFile(durationSeconds: 0.5), "Track C");
        List<Track> playlist = [trackA, trackB, trackA, trackC];

        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());
        string? notifiedSourceName = null;
        sut.QueueSourceNameChanged += name => notifiedSourceName = name;

        // Act
        Track? started = await sut.PlayPlaylistAsync(
            playlist,
            startTrack: trackA,
            shuffle: false,
            repeat: false,
            sourceName: "Duplicate Playlist",
            startTrackIndex: 2);

        // Assert
        Assert.NotNull(started);
        Assert.Equal(trackA.FilePath, started.FilePath);
        Assert.Equal("Duplicate Playlist", notifiedSourceName);
        Assert.Single(sut.AlbumQueue);
        Assert.Equal(trackC.FilePath, sut.AlbumQueue[0].FilePath);
    }

    /// <summary>
    /// 先頭と末尾が同一曲のプレイリスト [A, B, A] を先頭からシャッフル・リピート無効で再生した場合、最初の A 終了で終了せず A → B → A と進行し最後の A で PlaylistEnded が発火することを検証します。
    /// </summary>
    [Fact]
    public async Task PlayPlaylistAsync_先頭と末尾が同一曲のリストで連続再生時_AからBを経て最後のAでPlaylistEndedが発火する()
    {
        // Arrange
        var trackA = CreateTrack(CreateSilentWavFile(durationSeconds: 1.0), "Track A");
        var trackB = CreateTrack(CreateSilentWavFile(durationSeconds: 1.0), "Track B");
        List<Track> playlist = [trackA, trackB, trackA];

        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());
        var notifiedTrackTitles = new List<string?>();
        int playlistEndedCount = 0;
        sut.TrackChanged += t => notifiedTrackTitles.Add(t?.Title);
        sut.PlaylistEnded += (_, _) => playlistEndedCount++;

        // Act & Assert 1: 先頭の A を再生開始し、残りキューが [B, A] であることを確認
        Track? started = await sut.PlayPlaylistAsync(playlist, startTrack: null, shuffle: false, repeat: false);
        Assert.NotNull(started);
        Assert.Equal(trackA.FilePath, started.FilePath);
        Assert.Equal([trackB.FilePath, trackA.FilePath], sut.AlbumQueue.Select(t => t.FilePath).ToArray());
        Assert.Equal(0, playlistEndedCount);

        // Act & Assert 2: 1 回目の Next() で B へ進み、PlaylistEnded は発火しない
        sut.Next();
        Assert.Equal(0, playlistEndedCount);
        Assert.Contains("Track B", notifiedTrackTitles);
        Assert.Equal([trackA.FilePath], sut.AlbumQueue.Select(t => t.FilePath).ToArray());

        // Act & Assert 3: 2 回目の Next() で末尾の A へ進み、残りキューが空になり、まだ PlaylistEnded は発火しない
        sut.Next();
        Assert.Equal(0, playlistEndedCount);
        Assert.Empty(sut.AlbumQueue);
        Assert.Equal(2, notifiedTrackTitles.Count(title => title == "Track A"));

        // Act & Assert 4: 3 回目の Next()（最後の A の終了）で PlaylistEnded が発火する
        sut.Next();
        Assert.Equal(1, playlistEndedCount);
    }

    /// <summary>
    /// [A, B, C] を先頭から開始した後に PlayTrackAsync(C) でキュー最終曲へ移動して Next() を実行した場合、残存する B へ進まず PlaylistEnded が発火することを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_キュー最終曲へ単曲遷移後にNext実行時_残存曲へ進まずPlaylistEndedが発火する()
    {
        // Arrange
        var trackA = CreateTrack(CreateSilentWavFile(durationSeconds: 1.0), "Track A");
        var trackB = CreateTrack(CreateSilentWavFile(durationSeconds: 1.0), "Track B");
        var trackC = CreateTrack(CreateSilentWavFile(durationSeconds: 1.0), "Track C");

        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());
        var notifiedTrackTitles = new List<string?>();
        int playlistEndedCount = 0;
        sut.TrackChanged += t => notifiedTrackTitles.Add(t?.Title);
        sut.PlaylistEnded += (_, _) => playlistEndedCount++;

        // Act 1: [A, B, C] を先頭から再生（リピート・シャッフル無効）
        Track? started = await sut.PlayPlaylistAsync([trackA, trackB, trackC], startTrack: null, shuffle: false, repeat: false);
        Assert.NotNull(started);
        Assert.Equal(trackA.FilePath, started.FilePath);

        // Act 2: 単曲再生で末尾曲 C へ移動
        bool jumpedToC = await sut.PlayTrackAsync(trackC);
        Assert.True(jumpedToC);
        notifiedTrackTitles.Clear();

        // Act 3: 末尾曲 C の終了（Next）
        sut.Next();

        // Assert: B の TrackChanged は届かず PlaylistEnded が発火する
        Assert.Equal(1, playlistEndedCount);
        Assert.DoesNotContain("Track B", notifiedTrackTitles);
    }

    /// <summary>
    /// 初期状態・再生開始後・一時停止後・Stop後の各遷移において CurrentTrack・IsPlaying・IsPaused が正確に反映されることを検証します。
    /// </summary>
    [Fact]
    public async Task CurrentTrackとIsPaused_再生と一時停止と停止の状態遷移_期待される状態を返す()
    {
        // Arrange
        string wavPath = CreateSilentWavFile(durationSeconds: 1.5);
        var track = CreateTrack(wavPath, "State Transition Track");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());

        // Assert (初期状態: 停止)
        Assert.Null(sut.CurrentTrack);
        Assert.False(sut.IsPlaying);
        Assert.False(sut.IsPaused);

        // Act 1: 再生開始
        bool started = await sut.PlayTrackAsync(track);

        // Assert 1: 再生中
        Assert.True(started);
        Assert.NotNull(sut.CurrentTrack);
        Assert.Equal(track.FilePath, sut.CurrentTrack.FilePath);
        Assert.True(sut.IsPlaying);
        Assert.False(sut.IsPaused);

        // Act 2: 一時停止（シーク用の一時停止 API を利用して同期的に一時停止状態へ遷移）
        sut.PauseForSeek();

        // Assert 2: 一時停止中
        Assert.NotNull(sut.CurrentTrack);
        Assert.Equal(track.FilePath, sut.CurrentTrack.FilePath);
        Assert.False(sut.IsPlaying);
        Assert.True(sut.IsPaused);

        // Act 3: 完全停止
        sut.Stop();

        // Assert 3: 停止・トラック未選択
        Assert.Null(sut.CurrentTrack);
        Assert.False(sut.IsPlaying);
        Assert.False(sut.IsPaused);
    }

    /// <summary>
    /// Pause および ResumeAsync が再生中・一時停止中・停止中の各状態で冪等に動作し、PlaybackStateChanged を適切に通知することを検証します。
    /// </summary>
    [Fact]
    public async Task PauseとResumeAsync_再生中一時停止中停止中の各状態_冪等に遷移し停止中Pauseはfalseを返す()
    {
        // Arrange
        string wavPath = CreateSilentWavFile(durationSeconds: 1.0);
        var track = CreateTrack(wavPath, "Pause Resume Track");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());

        var stateChanges = new List<bool>();
        sut.PlaybackStateChanged += isPlaying => stateChanges.Add(isPlaying);

        // Act & Assert 1: 完全停止中は Pause / ResumeAsync ともに false
        Assert.False(sut.Pause());
        Assert.False(await sut.ResumeAsync());

        // Act & Assert 2: 再生開始 → Pause → 冪等 Pause
        Assert.True(await sut.PlayTrackAsync(track));
        Assert.True(sut.IsPlaying);

        Assert.True(sut.Pause());
        Assert.False(sut.IsPlaying);
        Assert.True(sut.IsPaused);

        int countAfterPause = stateChanges.Count;
        Assert.True(sut.Pause());
        Assert.True(sut.IsPaused);
        Assert.Equal(countAfterPause, stateChanges.Count);

        // Act & Assert 3: ResumeAsync → 冪等 ResumeAsync
        Assert.True(await sut.ResumeAsync());
        Assert.True(sut.IsPlaying);
        Assert.False(sut.IsPaused);

        int countAfterResume = stateChanges.Count;
        Assert.True(await sut.ResumeAsync());
        Assert.True(sut.IsPlaying);
        Assert.Equal(countAfterResume, stateChanges.Count);

        sut.Stop();
    }

    /// <summary>
    /// NextAsync で予約キューに次曲がある場合は次曲の再生を開始して Started を返し、次曲がない場合は停止して StoppedAtEnd を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task NextAsync_次曲ありと次曲なし_次曲再生開始後に末尾で停止しStoppedAtEndを返す()
    {
        // Arrange
        string wavPath1 = CreateSilentWavFile(durationSeconds: 1.0);
        string wavPath2 = CreateSilentWavFile(durationSeconds: 1.0);
        var track1 = CreateTrack(wavPath1, "Track 1");
        var track2 = CreateTrack(wavPath2, "Track 2");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());

        Track? started = await sut.PlayPlaylistAsync([track1, track2], shuffle: false, repeat: false);
        Assert.NotNull(started);
        Assert.Equal(track1.FilePath, sut.CurrentTrack?.FilePath);

        // Act 1: 次曲あり
        NextTrackResult movedToSecond = await sut.NextAsync();

        // Assert 1: 2 曲目へ遷移して再生中
        Assert.Equal(NextTrackResult.Started, movedToSecond);
        Assert.True(sut.IsPlaying);
        Assert.Equal(track2.FilePath, sut.CurrentTrack?.FilePath);

        // Act 2: 次曲なし（末尾）
        NextTrackResult movedPastEnd = await sut.NextAsync();

        // Assert 2: 停止してキューは空となり、CurrentTrack は最後の楽曲のまま保持されること（CN-PQ-012）
        Assert.Equal(NextTrackResult.StoppedAtEnd, movedPastEnd);
        Assert.False(sut.IsPlaying);
        Assert.Empty(sut.UserQueue);
        Assert.Empty(sut.AlbumQueue);
        Assert.Equal(track2.FilePath, sut.CurrentTrack?.FilePath);

        // Act 3: 末尾停止状態から再生ボタンを押した（ResumeAsync）場合、保持されている最後の楽曲を再再生できること
        bool resumed = await sut.ResumeAsync();

        // Assert 3: 最後の楽曲が再再生状態へ遷移すること
        Assert.True(resumed);
        Assert.True(sut.IsPlaying);
        Assert.Equal(track2.FilePath, sut.CurrentTrack?.FilePath);
    }

    /// <summary>
    /// NextAsync でキュー末尾に到達した際、PlaylistEnded ハンドラ内で次アルバム再生が開始された場合は DelegatedToPlaylistEnded を返し新トラックを保持することを検証します。
    /// </summary>
    [Fact]
    public async Task NextAsync_PlaylistEndedハンドラで次アルバム再生開始時_DelegatedToPlaylistEndedを返し新トラックを保持する()
    {
        // Arrange
        string wavPath1 = CreateSilentWavFile(durationSeconds: 1.0);
        string wavPathNextAlbum = CreateSilentWavFile(durationSeconds: 1.0);
        var track1 = CreateTrack(wavPath1, "Album1 Last Track");
        var nextAlbumTrack = CreateTrack(wavPathNextAlbum, "Album2 First Track");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());

        Track? started = await sut.PlayPlaylistAsync([track1], shuffle: false, repeat: false);
        Assert.NotNull(started);

        sut.PlaylistEnded += (_, _) =>
        {
            sut.SetPlaylist([nextAlbumTrack], nextAlbumTrack);
            sut.PlayTrack(nextAlbumTrack);
        };

        // Act
        NextTrackResult result = await sut.NextAsync();

        // Assert
        Assert.Equal(NextTrackResult.DelegatedToPlaylistEnded, result);
        Assert.NotNull(sut.CurrentTrack);
        Assert.Equal(nextAlbumTrack.FilePath, sut.CurrentTrack.FilePath);

        sut.Stop();
    }

    /// <summary>
    /// NextAsync で次曲の音声ファイルが破損しているなど再生開始に失敗した場合、StoppedAtEnd ではなく Failed を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task NextAsync_次曲の再生開始失敗時_Failedを返す()
    {
        // Arrange
        string wavPath1 = CreateSilentWavFile(durationSeconds: 1.0);
        string corruptPath = Path.Combine(Path.GetTempPath(), $"AudioEffectorCorruptNext_{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(corruptPath, [0x01, 0x02, 0x03, 0x04]);
        _tempFiles.Add(corruptPath);

        var track1 = CreateTrack(wavPath1, "Track 1");
        var corruptTrack = CreateTrack(corruptPath, "Corrupt Next Track");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());

        Track? started = await sut.PlayPlaylistAsync([track1, corruptTrack], shuffle: false, repeat: false);
        Assert.NotNull(started);

        // Act
        NextTrackResult result = await sut.NextAsync();

        // Assert
        Assert.Equal(NextTrackResult.Failed, result);
        Assert.False(sut.IsPlaying);

        sut.Stop();
    }

    /// <summary>
    /// PreviousAsync が停止中（トラック未選択）では false を返し、再生中では現在曲の先頭から再再生して true を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task PreviousAsync_停止中と再生中_停止中はfalseを返し再生中はtrueを返す()
    {
        // Arrange
        string wavPath = CreateSilentWavFile(durationSeconds: 1.0);
        var track = CreateTrack(wavPath, "Previous Track");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());

        // Act & Assert 1: 停止中（トラック未選択）
        Assert.False(await sut.PreviousAsync());

        // Act & Assert 2: 再生中に PreviousAsync を実行
        Assert.True(await sut.PlayTrackAsync(track));
        bool result = await sut.PreviousAsync();

        Assert.True(result);
        Assert.True(sut.IsPlaying);
        Assert.Equal(track.FilePath, sut.CurrentTrack?.FilePath);

        sut.Stop();
    }

    /// <summary>
    /// 再生中の Volume 変更・SetMuted・ToggleMute・ミュート中音量変更および非有限値指定時に、
    /// _masterVolumeProvider へ対数カーブ変換後の実効ゲインが適用され、Volume ゲッターと VolumeChanged は UI 値（0.0〜1.0）契約を維持することを検証します。
    /// </summary>
    [Fact]
    public async Task Volumeとミュート制御_再生中の音量変更とミュート往復時_実効ゲインへ対数カーブが適用されUI音量契約を維持する()
    {
        // Arrange
        string wavPath = CreateConstantAmplitudeWavFile(amplitude: 0.5f, durationSeconds: 1.0);
        var track = CreateTrack(wavPath, "Logarithmic Volume Track");
        var capturingFactory = new CapturingOutputFactory();
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), capturingFactory);
        sut.SetEqualizerEnabled(false);

        var volumeEvents = new List<float>();
        var mutedEvents = new List<bool>();
        sut.VolumeChanged += v => volumeEvents.Add(v);
        sut.MutedChanged += m => mutedEvents.Add(m);

        // Act & Assert 1: 再生前に 50% を設定して再生開始すると対数ゲインが適用される
        sut.Volume = 0.5f;
        Assert.True(await sut.PlayTrackAsync(track));

        VolumeSampleProvider masterVolumeProvider = GetMasterVolumeProvider(sut);
        Assert.Equal(0.5f, sut.Volume);
        Assert.Equal(VolumeCurve.ToLinearGain(0.5f), masterVolumeProvider.Volume);
        Assert.InRange(ReadPeakAmplitude(capturingFactory.LastSourceProvider!), 0.5f * VolumeCurve.ToLinearGain(0.5f) - 0.002f, 0.5f * VolumeCurve.ToLinearGain(0.5f) + 0.002f);

        // Act & Assert 2: 5% 小音量へ変更するとリニア（0.05f）より大幅に小さい対数ゲインが適用され、UI 値は 0.05f のまま維持される
        sut.Volume = 0.05f;
        Assert.Equal(0.05f, sut.Volume);
        Assert.Equal(VolumeCurve.ToLinearGain(0.05f), masterVolumeProvider.Volume);
        Assert.True(masterVolumeProvider.Volume < 0.01f);

        // Act & Assert 3: 100% で厳密に 1.0f（0.0 dB）となる
        sut.Volume = 1.0f;
        Assert.Equal(1.0f, sut.Volume);
        Assert.Equal(1.0f, masterVolumeProvider.Volume);
        Assert.InRange(ReadPeakAmplitude(capturingFactory.LastSourceProvider!), 0.495f, 0.505f);

        // Act & Assert 4: SetMuted(true) で完全無音 0.0f、SetMuted(false) で直前の UI 音量と対数ゲインへ復元
        sut.Volume = 0.1f;
        sut.SetMuted(true);
        Assert.True(sut.IsMuted);
        Assert.Equal(0.0f, sut.Volume);
        Assert.Equal(0.0f, masterVolumeProvider.Volume);
        Assert.Equal(0.0f, ReadPeakAmplitude(capturingFactory.LastSourceProvider!));

        sut.SetMuted(false);
        Assert.False(sut.IsMuted);
        Assert.Equal(0.1f, sut.Volume);
        Assert.Equal(VolumeCurve.ToLinearGain(0.1f), masterVolumeProvider.Volume);

        // Act & Assert 5: ToggleMute() 往復でもミュート時 0.0f・解除時に対数ゲインへ復元
        Assert.True(sut.ToggleMute());
        Assert.Equal(0.0f, sut.Volume);
        Assert.Equal(0.0f, masterVolumeProvider.Volume);

        Assert.False(sut.ToggleMute());
        Assert.Equal(0.1f, sut.Volume);
        Assert.Equal(VolumeCurve.ToLinearGain(0.1f), masterVolumeProvider.Volume);

        // Act & Assert 6: ミュート中に正の音量を設定すると自動解除され対数ゲインが反映される
        sut.SetMuted(true);
        sut.Volume = 0.25f;
        Assert.False(sut.IsMuted);
        Assert.Equal(0.25f, sut.Volume);
        Assert.Equal(VolumeCurve.ToLinearGain(0.25f), masterVolumeProvider.Volume);

        // Act & Assert 7: 0% および NaN は安全に 0.0f へクランプされる
        sut.Volume = 0.0f;
        Assert.Equal(0.0f, sut.Volume);
        Assert.Equal(0.0f, masterVolumeProvider.Volume);

        sut.Volume = float.NaN;
        Assert.Equal(0.0f, sut.Volume);
        Assert.Equal(0.0f, masterVolumeProvider.Volume);

        // VolumeChanged イベントには UI 値（0.0〜1.0）が順序通り通知されている
        Assert.Equal([0.5f, 0.05f, 1.0f, 0.1f, 0.0f, 0.1f, 0.0f, 0.1f, 0.0f, 0.25f, 0.0f, 0.0f], volumeEvents);
        Assert.Equal([true, false, true, false, true, false], mutedEvents);

        sut.Stop();
    }

    /// <summary>
    /// PlayTrackAsync の準備中に Volume を中間値へ変更した場合、確定後の新しい VolumeSampleProvider へ対数カーブ変換後の実効ゲインが反映されることを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_準備中にVolumeを中間値へ変更時_新プロバイダへ対数カーブ実効ゲインが反映される()
    {
        // Arrange
        string wavPath = CreateSilentWavFile(durationSeconds: 1.0);
        var track = CreateTrack(wavPath, "Track Volume Mid");
        var capturingFactory = new CapturingOutputFactory();

        AudioService? sut = null;
        var settingsService = new Mock<ISettingsService>();
        settingsService
            .Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                sut!.Volume = 0.2f;
                return new AppSettings();
            });

        sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService.Object, capturingFactory);
        using (sut)
        {
            sut.Volume = 0.8f;

            // Act
            bool started = await sut.PlayTrackAsync(track);

            // Assert
            Assert.True(started);
            Assert.Equal(0.2f, sut.Volume);
            VolumeSampleProvider masterVolumeProvider = GetMasterVolumeProvider(sut);
            Assert.Equal(VolumeCurve.ToLinearGain(0.2f), masterVolumeProvider.Volume);
        }
    }

    /// <summary>
    /// 非トランザクション再生経路（PlayTrack / PlayTrackCoreAsync）でも、確定後の VolumeSampleProvider へ対数カーブ変換後の実効ゲインが反映されることを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrack_中間音量設定で再生開始時_新プロバイダへ対数カーブ実効ゲインが反映される()
    {
        // Arrange
        string wavPath = CreateSilentWavFile(durationSeconds: 1.0);
        var track = CreateTrack(wavPath, "PlayTrack Core Volume");
        var capturingFactory = new CapturingOutputFactory();
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), capturingFactory);
        sut.Volume = 0.3f;

        var playbackStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        sut.PlaybackStateChanged += isPlaying =>
        {
            if (isPlaying)
            {
                playbackStarted.TrySetResult(true);
            }
        };

        // Act
        sut.PlayTrack(track);
        await playbackStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Assert
        Assert.True(sut.IsPlaying);
        Assert.Equal(0.3f, sut.Volume);
        VolumeSampleProvider masterVolumeProvider = GetMasterVolumeProvider(sut);
        Assert.Equal(VolumeCurve.ToLinearGain(0.3f), masterVolumeProvider.Volume);

        sut.Stop();
    }

    private static VolumeSampleProvider GetMasterVolumeProvider(AudioService sut)
    {
        FieldInfo? providerField = typeof(AudioService).GetField("_masterVolumeProvider", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(providerField);
        return Assert.IsType<VolumeSampleProvider>(providerField.GetValue(sut));
    }

    private static float ReadPeakAmplitude(ISampleProvider sourceProvider)
    {
        float[] buffer = new float[2048];
        int read = sourceProvider.Read(buffer, 0, buffer.Length);
        Assert.True(read > 0);
        float peak = 0.0f;
        for (int i = 0; i < read; i++)
        {
            float abs = MathF.Abs(buffer[i]);
            if (abs > peak)
            {
                peak = abs;
            }
        }

        return peak;
    }

    private string CreateConstantAmplitudeWavFile(float amplitude, double durationSeconds = 0.5)
    {
        string path = Path.Combine(Path.GetTempPath(), $"AudioEffectorTone_{Guid.NewGuid():N}.wav");
        var format = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        using (var writer = new WaveFileWriter(path, format))
        {
            int sampleCount = (int)(format.SampleRate * format.Channels * durationSeconds);
            float[] samples = new float[sampleCount];
            Array.Fill(samples, amplitude);
            writer.WriteSamples(samples, 0, samples.Length);
        }

        _tempFiles.Add(path);
        return path;
    }

    /// <summary>
    /// 再生位置が3秒超のときにPreviousAsyncを実行すると、前曲へ遷移せず現在曲の先頭（0秒）へシークされtrueを返すことを検証します（CN-PLY-003）。
    /// </summary>
    [Fact]
    public async Task PreviousAsync_再生位置3秒超の場合_現在曲の先頭へシークされ曲切替が発生しない()
    {
        // Arrange
        string wav1 = CreateSilentWavFile(durationSeconds: 5.0);
        string wav2 = CreateSilentWavFile(durationSeconds: 5.0);
        var track1 = CreateTrack(wav1, "Track 1");
        var track2 = CreateTrack(wav2, "Track 2");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());

        var started = await sut.PlayPlaylistAsync([track1, track2], startTrack: track1, shuffle: false, repeat: false);
        Assert.NotNull(started);
        var nextResult = await sut.NextAsync();
        Assert.Equal(NextTrackResult.Started, nextResult);
        Assert.Equal(track2.FilePath, sut.CurrentTrack?.FilePath);

        // 再生位置を 3 秒超（5 秒の 80% = 4.0 秒）へシーク
        sut.SeekTo(0.8);
        Assert.True(sut.CurrentTime.TotalSeconds > 3.0);

        int trackChangedCount = 0;
        sut.TrackChanged += _ => trackChangedCount++;

        // Act
        bool moved = await sut.PreviousAsync();

        // Assert - 現在曲（track2）のまま先頭（0秒）へシークされること
        Assert.True(moved);
        Assert.Equal(track2.FilePath, sut.CurrentTrack?.FilePath);
        Assert.Equal(0, trackChangedCount);
        Assert.True(sut.CurrentTime.TotalSeconds <= 0.1);
    }

    /// <summary>
    /// 2曲目の再生位置が3秒以下のときにPreviousAsyncを実行すると、1曲目へ戻り再生が開始されることを検証します（CN-PLY-003）。
    /// </summary>
    [Fact]
    public async Task PreviousAsync_2曲目で再生位置3秒以下の場合_1曲目へ戻り再生開始される()
    {
        // Arrange
        string wav1 = CreateSilentWavFile(durationSeconds: 5.0);
        string wav2 = CreateSilentWavFile(durationSeconds: 5.0);
        var track1 = CreateTrack(wav1, "Track 1");
        var track2 = CreateTrack(wav2, "Track 2");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());

        var started = await sut.PlayPlaylistAsync([track1, track2], startTrack: track1, shuffle: false, repeat: false);
        Assert.NotNull(started);
        var nextResult = await sut.NextAsync();
        Assert.Equal(NextTrackResult.Started, nextResult);
        Assert.Equal(track2.FilePath, sut.CurrentTrack?.FilePath);

        // 再生位置を 3 秒以下（5 秒の 40% = 2.0 秒）へシーク
        sut.SeekTo(0.4);
        Assert.True(sut.CurrentTime.TotalSeconds <= 3.0);

        // Act
        bool moved = await sut.PreviousAsync();

        // Assert - 1曲目へ遷移して再生が開始され、2曲目が次曲キュー先頭へ戻っていること
        Assert.True(moved);
        Assert.Equal(track1.FilePath, sut.CurrentTrack?.FilePath);
        Assert.True(sut.IsPlaying);
        Assert.Single(sut.AlbumQueue);
        Assert.Equal(track2.FilePath, sut.AlbumQueue[0].FilePath);
    }

    /// <summary>
    /// 先頭曲かつリピートONで再生位置が3秒以下のときにPreviousAsyncを実行すると、末尾曲へ循環して再生開始されることを検証します（CN-PLY-003）。
    /// </summary>
    [Fact]
    public async Task PreviousAsync_先頭曲かつリピートONで再生位置3秒以下の場合_末尾曲へ循環し再生開始される()
    {
        // Arrange
        string wav1 = CreateSilentWavFile(durationSeconds: 5.0);
        string wav2 = CreateSilentWavFile(durationSeconds: 5.0);
        string wav3 = CreateSilentWavFile(durationSeconds: 5.0);
        var track1 = CreateTrack(wav1, "Track 1");
        var track2 = CreateTrack(wav2, "Track 2");
        var track3 = CreateTrack(wav3, "Track 3");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());

        var started = await sut.PlayPlaylistAsync([track1, track2, track3], startTrack: track1, shuffle: false, repeat: true);
        Assert.NotNull(started);
        Assert.True(sut.CurrentTime.TotalSeconds <= 3.0);

        // Act
        bool moved = await sut.PreviousAsync();

        // Assert - 末尾曲（track3）へ循環して再生開始され、残りキューが [track1, track2] となること
        Assert.True(moved);
        Assert.Equal(track3.FilePath, sut.CurrentTrack?.FilePath);
        Assert.True(sut.IsPlaying);
        Assert.Equal(2, sut.AlbumQueue.Count);
        Assert.Equal(track1.FilePath, sut.AlbumQueue[0].FilePath);
        Assert.Equal(track2.FilePath, sut.AlbumQueue[1].FilePath);
    }

    /// <summary>
    /// 先頭曲かつリピートOFFで再生位置が3秒以下のときにPreviousAsyncを実行すると、末尾曲へ循環せず現在曲が先頭から再再生されることを検証します（CN-PLY-003）。
    /// </summary>
    [Fact]
    public async Task PreviousAsync_先頭曲かつリピートOFFで再生位置3秒以下の場合_末尾曲へ循環せず現在曲が先頭から再再生される()
    {
        // Arrange
        string wav1 = CreateSilentWavFile(durationSeconds: 5.0);
        string wav2 = CreateSilentWavFile(durationSeconds: 5.0);
        string wav3 = CreateSilentWavFile(durationSeconds: 5.0);
        var track1 = CreateTrack(wav1, "Track 1");
        var track2 = CreateTrack(wav2, "Track 2");
        var track3 = CreateTrack(wav3, "Track 3");
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());

        var started = await sut.PlayPlaylistAsync([track1, track2, track3], startTrack: track1, shuffle: false, repeat: false);
        Assert.NotNull(started);

        // 再生位置を 3 秒以下（5 秒の 40% = 2.0 秒）へシーク
        sut.SeekTo(0.4);
        Assert.True(sut.CurrentTime.TotalSeconds > 1.0 && sut.CurrentTime.TotalSeconds <= 3.0);

        // Act
        bool moved = await sut.PreviousAsync();

        // Assert - 末尾曲へ循環せず track1 が先頭から再再生され、残りキューが [track2, track3] のまま維持されること
        Assert.True(moved);
        Assert.Equal(track1.FilePath, sut.CurrentTrack?.FilePath);
        Assert.True(sut.IsPlaying);
        Assert.True(sut.CurrentTime.TotalSeconds <= 0.1);
        Assert.Equal(2, sut.AlbumQueue.Count);
        Assert.Equal(track2.FilePath, sut.AlbumQueue[0].FilePath);
        Assert.Equal(track3.FilePath, sut.AlbumQueue[1].FilePath);
    }

    /// <summary>
    /// フォールバックが発生しない通常再生開始時には OutputStatusChanged は発火する一方、OutputFallbackOccurred は発火しないことを検証します（CN-PLY-009）。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_正常再生開始時_OutputFallbackOccurredは発火しない()
    {
        // Arrange
        string wavPath = CreateSilentWavFile();
        var track = CreateTrack(wavPath, "Normal Track");
        using var sut = new AudioService(new SynchronousUiDispatcher(), CreateDefaultSettingsService(), new CapturingOutputFactory());

        var statusMessages = new List<string>();
        var fallbackMessages = new List<string>();
        sut.OutputStatusChanged += message => statusMessages.Add(message);
        sut.OutputFallbackOccurred += message => fallbackMessages.Add(message);

        // Act
        bool started = await sut.PlayTrackAsync(track);

        // Assert
        Assert.True(started);
        Assert.Single(statusMessages);
        Assert.Equal("WASAPI 共有モード", statusMessages[0]);
        Assert.Empty(fallbackMessages);
    }

    /// <summary>
    /// WASAPI 排他モードの初期化失敗により WASAPI 共有モードへフォールバックした場合、OutputFallbackOccurred が分かりやすい日本語メッセージで 1 回発火することを検証します（CN-PLY-009）。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_WASAPI排他から共有へフォールバック時_OutputFallbackOccurredが日本語メッセージで発火する()
    {
        // Arrange
        string wavPath = CreateSilentWavFile();
        var track = CreateTrack(wavPath, "Exclusive Fallback Track");
        var factory = new AudioOutputFactory(
            wasapiSharedCreator: _ => new NullWavePlayer(),
            wasapiExclusiveCreator: _ => throw new InvalidOperationException("排他モード初期化に失敗"),
            waveOutCreator: _ => new NullWavePlayer());

        using var sut = new AudioService(new SynchronousUiDispatcher(), CreateDefaultSettingsService(), factory);
        sut.UpdateAudioOutputSettings(
            AudioEffector.Domain.Enums.AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: false,
            AudioEffector.Domain.Enums.DsdOutputMode.PcmConversion);

        var fallbackMessages = new List<string>();
        sut.OutputFallbackOccurred += message => fallbackMessages.Add(message);

        // Act
        bool started = await sut.PlayTrackAsync(track);

        // Assert
        Assert.True(started);
        Assert.Single(fallbackMessages);
        Assert.Contains("フォールバック出力中 (WASAPI 共有モード)", fallbackMessages[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// DoP 排他出力の初期化に失敗してリアルタイム PCM 変換へフォールバックした場合、OutputFallbackOccurred が DoP フォールバック理由を含む日本語メッセージで発火することを検証します（CN-PLY-009）。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_DoP排他失敗でPCM変換へフォールバック時_OutputFallbackOccurredが日本語メッセージで発火する()
    {
        // Arrange
        string dsfPath = CreateSyntheticDsfFile();
        var track = CreateTrack(dsfPath, "DoP Fallback Track");
        var factory = new AudioOutputFactory(
            wasapiSharedCreator: _ => new NullWavePlayer(),
            wasapiExclusiveCreator: _ => throw new InvalidOperationException("DoP 排他非対応"),
            waveOutCreator: _ => new NullWavePlayer());

        using var sut = new AudioService(new SynchronousUiDispatcher(), CreateDefaultSettingsService(), factory);
        sut.UpdateAudioOutputSettings(
            AudioEffector.Domain.Enums.AudioOutputMode.WasapiExclusive,
            followSourceSampleRate: true,
            AudioEffector.Domain.Enums.DsdOutputMode.DoP);

        var fallbackMessages = new List<string>();
        sut.OutputFallbackOccurred += message => fallbackMessages.Add(message);

        // Act
        bool started = await sut.PlayTrackAsync(track);

        // Assert
        Assert.True(started);
        Assert.False(sut.IsDoPActive);
        Assert.Single(fallbackMessages);
        Assert.Contains("DoP 非対応のため PCM 変換へフォールバックしました", fallbackMessages[0], StringComparison.Ordinal);
    }

    private sealed class SynchronousUiDispatcher : IUiDispatcher
    {
        public void Invoke(Action action) => action();

        public void BeginInvoke(Action action) => action();
    }

    private sealed class CapturingOutputFactory : IAudioOutputFactory
    {
        private readonly List<NullWavePlayer> _createdPlayers = [];

        public ISampleProvider? LastSourceProvider { get; private set; }

        public NullWavePlayer? LastPlayer => _createdPlayers.Count > 0 ? _createdPlayers[^1] : null;

        public AudioOutputCreationResult CreateAndInitOutputDevice(ISampleProvider sourceProvider, int latencyMs)
        {
            return CreateAndInitOutputDevice(sourceProvider, latencyMs, AudioEffector.Domain.Enums.AudioOutputMode.WasapiShared);
        }

        public AudioOutputCreationResult CreateAndInitOutputDevice(
            ISampleProvider sourceProvider,
            int latencyMs,
            AudioEffector.Domain.Enums.AudioOutputMode outputMode)
        {
            LastSourceProvider = sourceProvider;
            var player = new NullWavePlayer();
            _createdPlayers.Add(player);
            try
            {
                player.Init(sourceProvider.ToWaveProvider());
            }
            catch
            {
                player.Dispose();
                throw;
            }

            return new AudioOutputCreationResult(player, AudioOutputBackend.WasapiSharedEventSync, IsFallback: false);
        }
    }

    private sealed class NullWavePlayer : IWavePlayer
    {
        private IWaveProvider? _waveProvider;

        public float Volume { get; set; } = 1.0f;

        public NAudio.Wave.PlaybackState PlaybackState { get; private set; } = NAudio.Wave.PlaybackState.Stopped;

        public WaveFormat OutputWaveFormat { get; private set; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public void Init(IWaveProvider waveProvider)
        {
            _waveProvider = waveProvider;
            OutputWaveFormat = waveProvider.WaveFormat;
        }

        public void Play()
        {
            PlaybackState = NAudio.Wave.PlaybackState.Playing;
        }

        public void Pause()
        {
            PlaybackState = NAudio.Wave.PlaybackState.Paused;
        }

        public void Stop()
        {
            PlaybackState = NAudio.Wave.PlaybackState.Stopped;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs());
        }

        public void SimulateNaturalEnd()
        {
            if (_waveProvider != null)
            {
                byte[] buffer = new byte[8192];
                while (_waveProvider.Read(buffer, 0, buffer.Length) > 0)
                {
                }
            }

            PlaybackState = NAudio.Wave.PlaybackState.Stopped;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs());
        }

        public void Dispose()
        {
            PlaybackState = NAudio.Wave.PlaybackState.Stopped;
        }
    }

    private string CreateSilentWavFile(double durationSeconds = 0.5)
    {
        string path = Path.Combine(Path.GetTempPath(), $"AudioEffectorSilent_{Guid.NewGuid():N}.wav");
        var format = new WaveFormat(44100, 16, 2);
        using (var writer = new WaveFileWriter(path, format))
        {
            int byteCount = (int)(format.AverageBytesPerSecond * durationSeconds);
            byteCount -= byteCount % format.BlockAlign;
            byte[] silentBuffer = new byte[byteCount];
            writer.Write(silentBuffer, 0, silentBuffer.Length);
        }

        _tempFiles.Add(path);
        return path;
    }

    private string CreateSyntheticDsfFile()
    {
        string path = Path.Combine(Path.GetTempPath(), $"AudioEffectorDoP_{Guid.NewGuid():N}.dsf");
        const int channels = 2;
        const int blockSizePerChannel = 64;
        const int blocksCount = 4;
        long audioDataBytes = (long)blockSizePerChannel * channels * blocksCount;
        ulong sampleCountPerChannel = (ulong)blockSizePerChannel * blocksCount * 8UL;
        ulong dataChunkSize = 12UL + (ulong)audioDataBytes;
        ulong totalFileSize = 28UL + 52UL + dataChunkSize;

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true);

        bw.Write("DSD "u8.ToArray());
        bw.Write(28UL);
        bw.Write(totalFileSize);
        bw.Write(0UL);

        bw.Write("fmt "u8.ToArray());
        bw.Write(52UL);
        bw.Write(1U);
        bw.Write(0U);
        bw.Write(2U);
        bw.Write((uint)channels);
        bw.Write(2_822_400U);
        bw.Write(1U);
        bw.Write(sampleCountPerChannel);
        bw.Write((uint)blockSizePerChannel);
        bw.Write(0U);

        bw.Write("data"u8.ToArray());
        bw.Write(dataChunkSize);
        for (int b = 0; b < blocksCount; b++)
        {
            for (int ch = 0; ch < channels; ch++)
            {
                for (int i = 0; i < blockSizePerChannel; i++)
                {
                    bw.Write((byte)0x69);
                }
            }
        }

        bw.Flush();
        File.WriteAllBytes(path, ms.ToArray());
        _tempFiles.Add(path);
        return path;
    }

    private static ISettingsService CreateDefaultSettingsService()
    {
        var settingsService = new Mock<ISettingsService>();
        settingsService.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => new AppSettings());
        return settingsService.Object;
    }

    private static Track CreateTrack(string filePath, string title)
    {
        return new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(filePath),
            title: title,
            artist: "Test Artist",
            album: "Test Album",
            duration: TimeSpan.FromSeconds(0.5),
            year: 2026,
            trackNumber: 1,
            bitrate: 1411,
            sampleRate: 44100,
            bitsPerSample: 16,
            format: "WAV",
            genre: "Test");
    }

    /// <summary>
    /// PlayTrackAsync で正常に再生開始する際、IsPlaybackLoading が true から false へ遷移して PlaybackLoadingStateChanged が通知されることを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_正常再生開始時_IsPlaybackLoadingがTrueからFalseへ遷移して通知される()
    {
        // Arrange
        string wavPath = CreateSilentWavFile();
        var track = CreateTrack(wavPath, "Loading Track");
        var loadingHistory = new List<bool>();
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());
        sut.PlaybackLoadingStateChanged += isLoading => loadingHistory.Add(isLoading);

        // Act
        bool started = await sut.PlayTrackAsync(track);

        // Assert
        Assert.True(started);
        Assert.True(sut.IsPlaying);
        Assert.False(sut.IsPlaybackLoading);
        Assert.Equal([true, false], loadingHistory);
    }

    /// <summary>
    /// PlayTrackAsync の準備中にキャンセルが発生しても IsPlaybackLoading が false へ確実に復帰することを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_キャンセル発生時_IsPlaybackLoadingがFalseへ確実に復帰する()
    {
        // Arrange
        string wavPath = CreateSilentWavFile();
        var track = CreateTrack(wavPath, "Cancel Loading Track");
        using var cts = new CancellationTokenSource();
        var settingsService = new Mock<ISettingsService>();
        settingsService
            .Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                cts.Cancel();
                return new AppSettings();
            });

        var loadingHistory = new List<bool>();
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService.Object, new CapturingOutputFactory());
        sut.PlaybackLoadingStateChanged += isLoading => loadingHistory.Add(isLoading);

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.PlayTrackAsync(track, cts.Token));
        Assert.False(sut.IsPlaybackLoading);
        Assert.Equal([true, false], loadingHistory);
    }

    /// <summary>
    /// 存在しないファイル等で再生準備に失敗した場合でも IsPlaybackLoading が false へ確実に復帰することを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_ファイル不在による準備失敗時_IsPlaybackLoadingがFalseへ確実に復帰する()
    {
        // Arrange
        string missingPath = Path.Combine(Path.GetTempPath(), $"AudioEffectorMissing_{Guid.NewGuid():N}.wav");
        var track = CreateTrack(missingPath, "Missing Track");
        var loadingHistory = new List<bool>();
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());
        sut.PlaybackLoadingStateChanged += isLoading => loadingHistory.Add(isLoading);

        // Act
        bool started = await sut.PlayTrackAsync(track);

        // Assert
        Assert.False(started);
        Assert.False(sut.IsPlaying);
        Assert.False(sut.IsPlaybackLoading);
        Assert.Equal([true, false], loadingHistory);
    }

    /// <summary>
    /// 連続曲切替で先行要求 A が後続要求 B に追い越された場合、先行要求 A の終了によって IsPlaybackLoading が false へ上書きされず、
    /// 後続要求 B の完了後にのみ false へ復帰することを検証します（CN-PLY-014 / CN-PLY-INV-003）。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_連続曲切替で先行要求が追い越された場合_古い要求の完了でIsPlaybackLoadingがFalseへ上書きされない()
    {
        // Arrange
        string wavPathA = CreateSilentWavFile();
        string wavPathB = CreateSilentWavFile();
        var trackA = CreateTrack(wavPathA, "Track A");
        var trackB = CreateTrack(wavPathB, "Track B");

        using var firstEntered = new ManualResetEventSlim(false);
        using var allowFirstToFinish = new ManualResetEventSlim(false);
        using var secondEntered = new ManualResetEventSlim(false);
        using var allowSecondToFinish = new ManualResetEventSlim(false);

        int callCount = 0;
        var settingsService = new Mock<ISettingsService>();
        settingsService
            .Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                int current = Interlocked.Increment(ref callCount);
                if (current == 1)
                {
                    firstEntered.Set();
                    allowFirstToFinish.Wait(TimeSpan.FromSeconds(5));
                }
                else if (current == 2)
                {
                    secondEntered.Set();
                    allowSecondToFinish.Wait(TimeSpan.FromSeconds(5));
                }

                return new AppSettings();
            });

        using var sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService.Object, new CapturingOutputFactory());

        // Act: 要求 A を開始し、準備中に要求 B を割り込ませる
        Task<bool> taskA = sut.PlayTrackAsync(trackA);
        Assert.True(firstEntered.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(sut.IsPlaybackLoading);

        Task<bool> taskB = sut.PlayTrackAsync(trackB);
        Assert.True(secondEntered.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(sut.IsPlaybackLoading);

        // 先行要求 A を先に完了させても、後続要求 B が準備中のため IsPlaybackLoading は true を維持すること
        allowFirstToFinish.Set();
        bool startedA = await taskA;
        Assert.False(startedA);
        Assert.True(sut.IsPlaybackLoading);

        // 後続要求 B を完了させると IsPlaybackLoading が false へ復帰し、B が再生確定すること
        allowSecondToFinish.Set();
        bool startedB = await taskB;
        Assert.True(startedB);
        Assert.False(sut.IsPlaybackLoading);
        Assert.True(sut.IsPlaying);
        Assert.Equal(trackB.FilePath, sut.CurrentTrack?.FilePath);
    }

    /// <summary>
    /// 再生準備中に Stop を呼び出した場合、IsPlaybackLoading が即座に false へ解除され固着しないことを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_準備中にStop呼び出し時_IsPlaybackLoadingが即座にFalseへ解除される()
    {
        // Arrange
        string wavPath = CreateSilentWavFile();
        var track = CreateTrack(wavPath, "Stop During Loading");
        using var entered = new ManualResetEventSlim(false);
        using var allowFinish = new ManualResetEventSlim(false);

        var settingsService = new Mock<ISettingsService>();
        settingsService
            .Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                entered.Set();
                allowFinish.Wait(TimeSpan.FromSeconds(5));
                return new AppSettings();
            });

        using var sut = new AudioService(ImmediateUiDispatcher.Instance, settingsService.Object, new CapturingOutputFactory());

        // Act
        Task<bool> playTask = sut.PlayTrackAsync(track);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(sut.IsPlaybackLoading);

        sut.Stop();
        Assert.False(sut.IsPlaybackLoading);

        allowFinish.Set();
        bool started = await playTask;

        // Assert
        Assert.False(started);
        Assert.False(sut.IsPlaying);
        Assert.False(sut.IsPlaybackLoading);
    }

    /// <summary>
    /// PlaybackLoadingStateChanged(true) のイベント購読者が例外をスローした場合でも、
    /// finally の解除処理により IsPlaybackLoading が false へ確実に復帰して固着しないことを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_読み込み開始通知の購読者が例外をスローした場合_IsPlaybackLoadingがFalseへ確実に復帰する()
    {
        // Arrange
        string wavPath = CreateSilentWavFile();
        var track = CreateTrack(wavPath, "Subscriber Exception Track");
        var loadingHistory = new List<bool>();
        using var sut = new AudioService(ImmediateUiDispatcher.Instance, CreateDefaultSettingsService(), new CapturingOutputFactory());
        sut.PlaybackLoadingStateChanged += isLoading =>
        {
            loadingHistory.Add(isLoading);
            if (isLoading)
            {
                throw new InvalidOperationException("Simulated subscriber exception");
            }
        };

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.PlayTrackAsync(track));
        Assert.False(sut.IsPlaybackLoading);
        Assert.Equal([true, false], loadingHistory);
    }
}
