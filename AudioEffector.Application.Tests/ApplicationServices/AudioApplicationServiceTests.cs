using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using Moq;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// AudioApplicationServiceの再生制御、キュー管理、シーク、音量・ミュート、戦略遷移、イベント発行を検証するテストクラス
/// </summary>
public sealed class AudioApplicationServiceTests
{
    private static Track CreateTestTrack(string title = "Song A")
    {
        return new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create($@"C:\Music\{title}.mp3"),
            title: title,
            artist: "Artist",
            album: "Album",
            duration: TimeSpan.FromMinutes(3.5));
    }

    /// <summary>
    /// コンストラクタ引数にnullを指定した場合、ArgumentNullExceptionがスローされるかを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_必須引数null指定_ArgumentNullExceptionをスローすること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new AudioApplicationService(null!, mockTrackRepo.Object, mockEventBus.Object));
        Assert.Throws<ArgumentNullException>(() => new AudioApplicationService(mockEngine.Object, null!, mockEventBus.Object));
        Assert.Throws<ArgumentNullException>(() => new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, null!));
    }

    /// <summary>
    /// 登録済みのトラックIDを指定してPlayTrackAsyncを呼び出した際、曲がロード・再生され各イベントが発行されるかを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_登録済みトラックID指定_IAudioEngineに曲がロードされ再生とイベント発行が行われること()
    {
        // Arrange
        var track = CreateTestTrack("Track 1");
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetByIdAsync(track.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(track);

        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);

        // Act
        var result = await sut.PlayTrackAsync(track.Id);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(track, sut.CurrentTrack);
        mockEngine.Verify(e => e.LoadTrackAsync(track, It.IsAny<CancellationToken>()), Times.Once);
        mockEngine.Verify(e => e.PlayAsync(It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<TrackChangedEvent>(ev => ev.Track == track), It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<PlaybackStateChangedEvent>(ev => ev.State == PlaybackState.Playing), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// 未登録のトラックIDを指定してPlayTrackAsyncを呼び出した際、失敗Resultを返しエンジン再生やイベント発行が行われないことを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_未登録トラックID指定_失敗Resultを返しエンジン再生やイベント発行が行われないこと()
    {
        // Arrange
        var unknownId = TrackId.New();
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetByIdAsync(unknownId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Track?)null);

        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);

        // Act
        var result = await sut.PlayTrackAsync(unknownId);

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Null(sut.CurrentTrack);
        mockEngine.Verify(e => e.LoadTrackAsync(It.IsAny<Track>(), It.IsAny<CancellationToken>()), Times.Never);
        mockEngine.Verify(e => e.PlayAsync(It.IsAny<CancellationToken>()), Times.Never);
        mockEventBus.Verify(b => b.PublishAsync(It.IsAny<IApplicationEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// 複数トラックを指定してSetQueueAndPlayAsyncを呼び出した際、キューが設定され先頭インデックスの曲が再生されるかを検証します。
    /// </summary>
    [Fact]
    public async Task SetQueueAndPlayAsync_複数トラック指定_キューが設定され先頭インデックスの曲が再生されること()
    {
        // Arrange
        var t1 = CreateTestTrack("Song 1");
        var t2 = CreateTestTrack("Song 2");

        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);

        // Act
        await sut.SetQueueAndPlayAsync([t1, t2], startIndex: 1);

        // Assert
        Assert.Equal(2, sut.PlaybackQueue.Count);
        Assert.Equal(t2, sut.CurrentTrack);
        mockEngine.Verify(e => e.LoadTrackAsync(t2, It.IsAny<CancellationToken>()), Times.Once);
        mockEngine.Verify(e => e.PlayAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// 空コレクションを指定してSetQueueAndPlayAsyncを呼び出した際、キューがクリアされ再生が行われないことを検証します。
    /// </summary>
    [Fact]
    public async Task SetQueueAndPlayAsync_空コレクション指定_キューがクリアされ再生が行われないこと()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);

        // Act
        await sut.SetQueueAndPlayAsync([]);

        // Assert
        Assert.Empty(sut.PlaybackQueue);
        Assert.Null(sut.CurrentTrack);
        mockEngine.Verify(e => e.LoadTrackAsync(It.IsAny<Track>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// PauseAsync呼び出し時、IAudioEngineのPauseAsyncが実行され、Pausedイベントが発行されるかを検証します。
    /// </summary>
    [Fact]
    public async Task PauseAsync_呼び出し時_IAudioEngineのPauseAsyncが呼ばれPausedイベントが発行されること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);

        // Act
        await sut.PauseAsync();

        // Assert
        mockEngine.Verify(e => e.PauseAsync(It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<PlaybackStateChangedEvent>(ev => ev.State == PlaybackState.Paused), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// ResumeAsync呼び出し時、IAudioEngineのPlayAsyncが実行され、Playingイベントが発行されるかを検証します。
    /// </summary>
    [Fact]
    public async Task ResumeAsync_呼び出し時_IAudioEngineのPlayAsyncが呼ばれPlayingイベントが発行されること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);

        // Act
        await sut.ResumeAsync();

        // Assert
        mockEngine.Verify(e => e.PlayAsync(It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<PlaybackStateChangedEvent>(ev => ev.State == PlaybackState.Playing), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// StopAsync呼び出し時、IAudioEngineのStopAsyncが実行され、Stoppedイベントが発行されるかを検証します。
    /// </summary>
    [Fact]
    public async Task StopAsync_呼び出し時_IAudioEngineのStopAsyncが呼ばれStoppedイベントが発行されること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);

        // Act
        await sut.StopAsync();

        // Assert
        mockEngine.Verify(e => e.StopAsync(It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<PlaybackStateChangedEvent>(ev => ev.State == PlaybackState.Stopped), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// SeekAsync呼び出し時、指定位置へIAudioEngineのSeekAsyncが呼び出されるかを検証します。
    /// </summary>
    [Fact]
    public async Task SeekAsync_指定位置へシーク_IAudioEngineのSeekAsyncが呼ばれること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);
        var targetPos = TimeSpan.FromSeconds(45);

        // Act
        await sut.SeekAsync(targetPos);

        // Assert
        mockEngine.Verify(e => e.SeekAsync(targetPos, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// SetVolumeAsync呼び出し時、IAudioEngineに反映されVolumeChangedEventが発行されるかを検証します。
    /// </summary>
    [Fact]
    public async Task SetVolumeAsync_音量設定_IAudioEngineに反映されVolumeChangedEventが発行されること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);
        var volume = Volume.FromFloat(0.75f);

        // Act
        await sut.SetVolumeAsync(volume);

        // Assert
        Assert.Equal(volume, sut.CurrentVolume);
        mockEngine.Verify(e => e.SetVolumeAsync(0.75f, It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<VolumeChangedEvent>(ev => Math.Abs(ev.Volume - 0.75f) < 0.01f && !ev.IsMuted), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// SetMuteAsync呼び出し時、実効音量（ミュート時は0）がエンジンへ渡されVolumeChangedEventが発行されるかを検証します。
    /// </summary>
    [Fact]
    public async Task SetMuteAsync_ミュート切り替え_実効音量が反映されVolumeChangedEventが発行されること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);

        // 初期音量 0.8
        await sut.SetVolumeAsync(Volume.FromFloat(0.8f));

        // Act: ミュートON
        await sut.SetMuteAsync(true);

        // Assert
        Assert.True(sut.CurrentVolume.IsMuted);
        mockEngine.Verify(e => e.SetVolumeAsync(0.0f, It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<VolumeChangedEvent>(ev => ev.Volume == 0.0f && ev.IsMuted), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// 再生戦略に従ってNextTrackAsyncやPreviousTrackAsyncで順次遷移し、末尾到達時には停止することを検証します。
    /// </summary>
    [Fact]
    public async Task NextTrackAsyncおよびPreviousTrackAsync_再生戦略に従い遷移_次の曲が再生され末尾到達時は停止すること()
    {
        // Arrange
        var t1 = CreateTestTrack("Track 1");
        var t2 = CreateTestTrack("Track 2");

        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        // SequentialPlaybackStrategy（通常順次再生）を使用
        var strategy = new SequentialPlaybackStrategy();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object, strategy);

        await sut.SetQueueAndPlayAsync([t1, t2], startIndex: 0);
        Assert.Equal(t1, sut.CurrentTrack);

        // Act 1: 次のトラックへ
        bool hasNext = await sut.NextTrackAsync();

        // Assert 1
        Assert.True(hasNext);
        Assert.Equal(t2, sut.CurrentTrack);

        // Act 2: 末尾から次のトラックへ（Sequentialなのでnullを返し停止）
        bool hasEndNext = await sut.NextTrackAsync();

        // Assert 2
        Assert.False(hasEndNext);
        mockEngine.Verify(e => e.StopAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// CreateForAudioService に null を指定した場合、ArgumentNullException がスローされることを検証します。
    /// </summary>
    [Fact]
    public void CreateForAudioService_null指定_ArgumentNullExceptionをスローすること()
    {
        // Arrange & Act & Assert
        Assert.Throws<ArgumentNullException>(() => AudioApplicationService.CreateForAudioService(null!));
    }

    /// <summary>
    /// PlayTrack を IAudioService 委譲経路で呼び出した際、通常再生および先頭挿入再生が委譲されイベント発行されることを検証します。
    /// </summary>
    [Fact]
    public void PlayTrack_IAudioService委譲あり_通常再生と先頭挿入再生が委譲されイベント発行されること()
    {
        // Arrange
        var track1 = CreateTestTrack("Track 1");
        var track2 = CreateTestTrack("Track 2");
        var mockAudioService = new Mock<IAudioService>();
        var mockEventBus = new Mock<IEventBus>();
        mockEventBus.Setup(b => b.PublishAsync(It.IsAny<TrackChangedEvent>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        mockEventBus.Setup(b => b.PublishAsync(It.IsAny<PlaybackStateChangedEvent>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var sut = AudioApplicationService.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        var normalResult = sut.PlayTrack(track1);
        var insertResult = sut.PlayTrack(track2, insertAtBeginning: true);
        var nullResult = sut.PlayTrack(null!);

        // Assert
        Assert.True(normalResult.IsSuccess);
        Assert.True(insertResult.IsSuccess);
        Assert.True(nullResult.IsFailure);
        mockAudioService.Verify(a => a.PlayTrack(track1), Times.Once);
        mockAudioService.Verify(a => a.PlayTrack(track2, true), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<TrackChangedEvent>(ev => ev.Track == track1), It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<TrackChangedEvent>(ev => ev.Track == track2), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Track 指定の PlayTrackAsync で IAudioService の成否に応じた Result とイベント発行が行われることを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_Track指定かつIAudioService委譲あり_成否に応じたResultを返すこと()
    {
        // Arrange
        var okTrack = CreateTestTrack("OK");
        var ngTrack = CreateTestTrack("NG");
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.Setup(a => a.PlayTrackAsync(okTrack, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        mockAudioService.Setup(a => a.PlayTrackAsync(ngTrack, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var mockEventBus = new Mock<IEventBus>();
        var sut = AudioApplicationService.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        var okResult = await sut.PlayTrackAsync(okTrack);
        var ngResult = await sut.PlayTrackAsync(ngTrack);
        var nullResult = await sut.PlayTrackAsync((Track)null!);

        // Assert
        Assert.True(okResult.IsSuccess);
        Assert.True(ngResult.IsFailure);
        Assert.True(nullResult.IsFailure);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<TrackChangedEvent>(ev => ev.Track == okTrack), It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<TrackChangedEvent>(ev => ev.Track == ngTrack), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// SetPlaybackQueue および PlayCollection がキュー設定と開始曲再生を正しく委譲することを検証します。
    /// </summary>
    [Fact]
    public void PlayCollection_通常およびシャッフル指定_キュー設定と再生開始が行われ空リスト時は失敗Resultを返すこと()
    {
        // Arrange
        var t1 = CreateTestTrack("Song 1");
        var t2 = CreateTestTrack("Song 2");
        var t3 = CreateTestTrack("Song 3");
        var mockAudioService = new Mock<IAudioService>();
        var sut = AudioApplicationService.CreateForAudioService(mockAudioService.Object);

        // Act
        var normalResult = sut.PlayCollection([t1, t2, t3], startTrack: t2);
        var emptyResult = sut.PlayCollection([]);
        var nullQueueResult = sut.SetPlaybackQueue(null!);

        // Assert (通常再生)
        Assert.True(normalResult.IsSuccess);
        Assert.Equal(t2, normalResult.Value);
        Assert.True(emptyResult.IsFailure);
        Assert.True(nullQueueResult.IsFailure);
        mockAudioService.Verify(a => a.SetPlaylist(It.Is<List<Track>>(l => l.Count == 3), t2), Times.Once);
        mockAudioService.Verify(a => a.PlayTrack(t2), Times.Once);

        // Act (シャッフル再生)
        mockAudioService.Invocations.Clear();
        var shuffleResult = sut.PlayCollection([t1, t2, t3], shuffle: true, random: new Random(42));

        // Assert (シャッフル再生)
        Assert.True(shuffleResult.IsSuccess);
        Assert.Contains(shuffleResult.Value, new[] { t1, t2, t3 });
        mockAudioService.Verify(a => a.SetPlaylist(It.Is<List<Track>>(l => l.Count == 3), shuffleResult.Value), Times.Once);
        mockAudioService.Verify(a => a.PlayTrack(shuffleResult.Value), Times.Once);
    }

    /// <summary>
    /// PlayCollectionAsync が IAudioService.PlayPlaylistAsync へ委譲され、成功時にイベントを発行することを検証します。
    /// </summary>
    [Fact]
    public async Task PlayCollectionAsync_IAudioService委譲あり_PlayPlaylistAsyncが呼ばれイベント発行されること()
    {
        // Arrange
        var t1 = CreateTestTrack("Song 1");
        var t2 = CreateTestTrack("Song 2");
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService
            .Setup(a => a.PlayPlaylistAsync(It.IsAny<IReadOnlyList<Track>>(), t2, true, false, "MyAlbum", 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(t2);
        var mockEventBus = new Mock<IEventBus>();
        var sut = AudioApplicationService.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        var result = await sut.PlayCollectionAsync([t1, t2], startTrack: t2, shuffle: true, repeat: false, sourceName: "MyAlbum", startTrackIndex: 1);
        var emptyResult = await sut.PlayCollectionAsync([]);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(t2, result.Value);
        Assert.True(emptyResult.IsFailure);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<TrackChangedEvent>(ev => ev.Track == t2), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// TogglePlayPause および TogglePlayPauseAsync が再生状態に応じて一時停止・再開を切り替えることを検証します。
    /// </summary>
    [Fact]
    public async Task TogglePlayPauseおよびTogglePlayPauseAsync_IAudioService委譲あり_状態に応じて一時停止と再開が切り替わること()
    {
        // Arrange
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.SetupSequence(a => a.IsPlaying).Returns(true).Returns(true).Returns(false);
        mockAudioService.Setup(a => a.Pause()).Returns(true);
        mockAudioService.Setup(a => a.ResumeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var mockEventBus = new Mock<IEventBus>();
        var sut = AudioApplicationService.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        var syncResult = sut.TogglePlayPause();
        var pauseResult = await sut.TogglePlayPauseAsync();
        var resumeResult = await sut.TogglePlayPauseAsync();

        // Assert
        Assert.True(syncResult.IsSuccess);
        Assert.True(pauseResult.IsSuccess);
        Assert.True(resumeResult.IsSuccess);
        mockAudioService.Verify(a => a.TogglePlayPause(), Times.Once);
        mockAudioService.Verify(a => a.Pause(), Times.Once);
        mockAudioService.Verify(a => a.ResumeAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Stop、NextTrack、PreviousTrack、NextTrackAsync、PreviousTrackAsync が IAudioService へ正しく委譲されることを検証します。
    /// </summary>
    [Fact]
    public async Task Stopと前後スキップ_IAudioService委譲あり_対応するメソッドが呼ばれること()
    {
        // Arrange
        var track = CreateTestTrack("Next Track");
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.Setup(a => a.CurrentTrack).Returns(track);
        mockAudioService.SetupSequence(a => a.NextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NextTrackResult.Started)
            .ReturnsAsync(NextTrackResult.StoppedAtEnd);
        mockAudioService.Setup(a => a.PreviousAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var sut = AudioApplicationService.CreateForAudioService(mockAudioService.Object);

        // Act
        var stopResult = sut.Stop();
        var nextSync = sut.NextTrack();
        var prevSync = sut.PreviousTrack();
        bool nextStarted = await sut.NextTrackAsync();
        bool nextEnded = await sut.NextTrackAsync();
        bool prevMoved = await sut.PreviousTrackAsync();

        // Assert
        Assert.True(stopResult.IsSuccess);
        Assert.True(nextSync.IsSuccess);
        Assert.True(prevSync.IsSuccess);
        Assert.True(nextStarted);
        Assert.False(nextEnded);
        Assert.True(prevMoved);
        mockAudioService.Verify(a => a.Stop(false), Times.Once);
        mockAudioService.Verify(a => a.Next(), Times.Once);
        mockAudioService.Verify(a => a.Previous(), Times.Once);
    }

    /// <summary>
    /// SeekToPercentage・PauseForSeek・ResumeAfterSeek が IAudioService へ委譲され、NaN 指定時は失敗 Result を返すことを検証します。
    /// </summary>
    [Fact]
    public void SeekToPercentageとドラッグ操作_IAudioService委譲あり_正常時は委譲されNaN時は失敗Resultを返すこと()
    {
        // Arrange
        var mockAudioService = new Mock<IAudioService>();
        var sut = AudioApplicationService.CreateForAudioService(mockAudioService.Object);

        // Act
        var pauseResult = sut.PauseForSeek();
        var seekResult = sut.SeekToPercentage(0.45);
        var clampResult = sut.SeekToPercentage(1.5);
        var nanResult = sut.SeekToPercentage(double.NaN);
        var resumeResult = sut.ResumeAfterSeek();

        // Assert
        Assert.True(pauseResult.IsSuccess);
        Assert.True(seekResult.IsSuccess);
        Assert.True(clampResult.IsSuccess);
        Assert.True(nanResult.IsFailure);
        Assert.True(resumeResult.IsSuccess);
        mockAudioService.Verify(a => a.PauseForSeek(), Times.Once);
        mockAudioService.Verify(a => a.SeekTo(0.45), Times.Once);
        mockAudioService.Verify(a => a.SeekTo(1.0), Times.Once);
        mockAudioService.Verify(a => a.ResumeAfterSeek(), Times.Once);
    }

    /// <summary>
    /// SetVolume・SetMuted・ToggleMute が IAudioService へ委譲され、不正値では失敗 Result を返すことを検証します。
    /// </summary>
    [Fact]
    public void SetVolumeとSetMutedとToggleMute_IAudioService委譲あり_音量とミュートが委譲されること()
    {
        // Arrange
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.Setup(a => a.ToggleMute()).Returns(true);
        var sut = AudioApplicationService.CreateForAudioService(mockAudioService.Object);

        // Act
        var volResult = sut.SetVolume(0.65f);
        var nanVolResult = sut.SetVolume(float.NaN);
        var muteResult = sut.SetMuted(true);
        var toggleResult = sut.ToggleMute();

        // Assert
        Assert.True(volResult.IsSuccess);
        Assert.True(nanVolResult.IsFailure);
        Assert.True(muteResult.IsSuccess);
        Assert.True(toggleResult.IsSuccess);
        Assert.True(toggleResult.Value);
        mockAudioService.VerifySet(a => a.Volume = 0.65f, Times.Once);
        mockAudioService.Verify(a => a.SetMuted(true), Times.Once);
        mockAudioService.Verify(a => a.ToggleMute(), Times.Once);
    }

    /// <summary>
    /// リピート切替・シャッフル切替・シャッフル設定適用が IAudioService へ正しく委譲されることを検証します。
    /// </summary>
    [Fact]
    public void リピートとシャッフル設定操作_IAudioService委譲あり_モード切替と設定適用が行われること()
    {
        // Arrange
        var mockAudioService = new Mock<IAudioService>();
        bool repeatState = false;
        bool shuffleState = false;
        mockAudioService.SetupProperty(a => a.IsRepeatEnabled, repeatState);
        mockAudioService.SetupProperty(a => a.IsShuffleEnabled, shuffleState);
        var sut = AudioApplicationService.CreateForAudioService(mockAudioService.Object);
        var customSettings = new ShuffleSettings { ArtistAffinity = -0.8 };

        // Act
        var setRepeat = sut.SetRepeatEnabled(true);
        var toggleRepeat = sut.ToggleRepeat();
        var setShuffle = sut.SetShuffleEnabled(true);
        var toggleShuffle = sut.ToggleShuffle();
        var applySettings = sut.ApplyShuffleSettings(customSettings);

        // Assert
        Assert.True(setRepeat.IsSuccess);
        Assert.True(setRepeat.Value);
        Assert.True(toggleRepeat.IsSuccess);
        Assert.False(toggleRepeat.Value);
        Assert.True(setShuffle.IsSuccess);
        Assert.True(setShuffle.Value);
        Assert.True(toggleShuffle.IsSuccess);
        Assert.False(toggleShuffle.Value);
        Assert.True(applySettings.IsSuccess);
        mockAudioService.Verify(a => a.ApplyShuffleSettings(customSettings), Times.Once);
    }

    /// <summary>
    /// 予約キュー追加・削除・クリア・並び替えおよび全キュークリアが IAudioService へ正しく委譲され、不正引数時に失敗 Result を返すことを検証します。
    /// </summary>
    [Fact]
    public void キュー操作全般_IAudioService委譲あり_追加削除移動クリアが委譲され不正引数は失敗Resultを返すこと()
    {
        // Arrange
        var t1 = CreateTestTrack("Queue 1");
        var t2 = CreateTestTrack("Queue 2");
        var mockAudioService = new Mock<IAudioService>();
        var sut = AudioApplicationService.CreateForAudioService(mockAudioService.Object);

        // Act
        var playNextSingle = sut.EnqueuePlayNext(t1);
        var playLastSingle = sut.EnqueuePlayLast(t2);
        var playNextList = sut.EnqueuePlayNext([t1, t2]);
        var playLastList = sut.EnqueuePlayLast([t1, t2]);
        var emptyEnqueue = sut.EnqueueTracks([], playNext: true);
        var removeResult = sut.RemoveFromQueue(t1);
        var removeNull = sut.RemoveFromQueue(null!);
        var moveUser = sut.MoveUserQueueItem(0, 1);
        var moveUserInvalid = sut.MoveUserQueueItem(-1, 1);
        var moveAlbum = sut.MoveAlbumQueueItem(1, 0);
        var moveAlbumToUser = sut.MoveAlbumQueueItemToUserQueue(0, 2);
        var clearUser = sut.ClearUserQueue();
        var clearAll = sut.ClearQueue();

        // Assert
        Assert.True(playNextSingle.IsSuccess);
        Assert.True(playLastSingle.IsSuccess);
        Assert.True(playNextList.IsSuccess);
        Assert.True(playLastList.IsSuccess);
        Assert.True(emptyEnqueue.IsFailure);
        Assert.True(removeResult.IsSuccess);
        Assert.True(removeNull.IsFailure);
        Assert.True(moveUser.IsSuccess);
        Assert.True(moveUserInvalid.IsFailure);
        Assert.True(moveAlbum.IsSuccess);
        Assert.True(moveAlbumToUser.IsSuccess);
        Assert.True(clearUser.IsSuccess);
        Assert.True(clearAll.IsSuccess);
        mockAudioService.Verify(a => a.EnqueueTracks(It.Is<IReadOnlyList<Track>>(l => l.Count == 1 && l[0] == t1), true), Times.Once);
        mockAudioService.Verify(a => a.EnqueueTracks(It.Is<IReadOnlyList<Track>>(l => l.Count == 1 && l[0] == t2), false), Times.Once);
        mockAudioService.Verify(a => a.RemoveTrack(t1), Times.Once);
        mockAudioService.Verify(a => a.MoveUserQueueItem(0, 1), Times.Once);
        mockAudioService.Verify(a => a.MoveAlbumQueueItem(1, 0), Times.Once);
        mockAudioService.Verify(a => a.MoveAlbumQueueItemToUserQueue(0, 2), Times.Once);
        mockAudioService.Verify(a => a.ClearUserQueue(), Times.Once);
        mockAudioService.Verify(a => a.Stop(false), Times.Once);
        mockAudioService.Verify(a => a.SetPlaylist(It.Is<List<Track>>(l => l.Count == 0), null), Times.Once);
    }

    /// <summary>
    /// キュー空かつ再生対象未選択の停止状態で TogglePlayPause を呼び出した際、Playing イベントが誤発行されないことを検証します。
    /// </summary>
    [Fact]
    public void TogglePlayPause_キュー空かつ未選択の停止状態_PlaybackStateChangedEventが発行されないこと()
    {
        // Arrange
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.SetupGet(a => a.IsPlaying).Returns(false);
        mockAudioService.SetupGet(a => a.IsPaused).Returns(false);
        mockAudioService.SetupGet(a => a.CurrentTrack).Returns((Track?)null);
        mockAudioService.SetupGet(a => a.UserQueue).Returns(Array.Empty<Track>());
        mockAudioService.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());
        var mockEventBus = new Mock<IEventBus>();
        var sut = AudioApplicationService.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        var result = sut.TogglePlayPause();

        // Assert
        Assert.True(result.IsSuccess);
        mockAudioService.Verify(a => a.TogglePlayPause(), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.IsAny<PlaybackStateChangedEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// 停止状態でもキューに曲がある場合は TogglePlayPause により Playing イベントが発行されることを検証します。
    /// </summary>
    [Fact]
    public void TogglePlayPause_停止中でもキューあり時_Playingイベントが発行されること()
    {
        // Arrange
        var queuedTrack = CreateTestTrack("Queued Song");
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.SetupGet(a => a.IsPlaying).Returns(false);
        mockAudioService.SetupGet(a => a.IsPaused).Returns(false);
        mockAudioService.SetupGet(a => a.CurrentTrack).Returns((Track?)null);
        mockAudioService.SetupGet(a => a.UserQueue).Returns(new[] { queuedTrack });
        mockAudioService.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());
        var mockEventBus = new Mock<IEventBus>();
        mockEventBus.Setup(b => b.PublishAsync(It.IsAny<PlaybackStateChangedEvent>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var sut = AudioApplicationService.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        var result = sut.TogglePlayPause();

        // Assert
        Assert.True(result.IsSuccess);
        mockAudioService.Verify(a => a.TogglePlayPause(), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<PlaybackStateChangedEvent>(ev => ev.State == PlaybackState.Playing), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// DI 構成で IAudioEngine と IAudioService の両方が注入されている場合、SetVolumeAsync と SetMuteAsync が IAudioService のみへ単一委譲されることを検証します。
    /// </summary>
    [Fact]
    public async Task SetVolumeAsyncとSetMuteAsync_DI構成で両方注入時_IAudioServiceのみへ単一委譲されること()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.SetupProperty(a => a.Volume, 0.8f);
        var sut = new AudioApplicationService(
            mockEngine.Object,
            mockTrackRepo.Object,
            mockEventBus.Object,
            legacyAudioService: mockAudioService.Object);

        // Act
        await sut.SetVolumeAsync(Volume.FromFloat(0.6f));
        await sut.SetMuteAsync(true);
        await sut.SetMuteAsync(false);

        // Assert
        mockAudioService.VerifySet(a => a.Volume = 0.6f, Times.Once);
        mockAudioService.Verify(a => a.SetMuted(true), Times.Once);
        mockAudioService.Verify(a => a.SetMuted(false), Times.Once);
        mockEngine.Verify(e => e.SetVolumeAsync(It.IsAny<float>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// 別経路で IAudioService.Volume が変更された後に SetMuted(false) / SetMuteAsync(false) を呼んだ際、復元後の実音量で VolumeChangedEvent が発行されることを検証します。
    /// </summary>
    [Fact]
    public async Task SetMutedおよびSetMuteAsync_外部経路で音量変更後のミュート解除時_復元後の実音量でイベント発行されること()
    {
        // Arrange
        var mockAudioService = new Mock<IAudioService>();
        float currentVolume = 0.8f;
        bool isMuted = true;
        mockAudioService.SetupGet(a => a.Volume).Returns(() => isMuted ? 0.0f : currentVolume);
        mockAudioService.SetupGet(a => a.IsMuted).Returns(() => isMuted);
        mockAudioService.Setup(a => a.SetMuted(It.IsAny<bool>())).Callback<bool>(m => isMuted = m);
        var publishedEvents = new List<VolumeChangedEvent>();
        var mockEventBus = new Mock<IEventBus>();
        mockEventBus
            .Setup(b => b.PublishAsync(It.IsAny<VolumeChangedEvent>(), It.IsAny<CancellationToken>()))
            .Callback<VolumeChangedEvent, CancellationToken>((ev, _) => publishedEvents.Add(ev))
            .Returns(Task.CompletedTask);
        var sut = AudioApplicationService.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        sut.SetMuted(false);
        await sut.SetMuteAsync(true);
        currentVolume = 0.9f;
        await sut.SetMuteAsync(false);

        // Assert
        Assert.Equal(3, publishedEvents.Count);
        Assert.Equal(0.8f, publishedEvents[0].Volume, precision: 3);
        Assert.False(publishedEvents[0].IsMuted);
        Assert.Equal(0.0f, publishedEvents[1].Volume, precision: 3);
        Assert.True(publishedEvents[1].IsMuted);
        Assert.Equal(0.9f, publishedEvents[2].Volume, precision: 3);
        Assert.False(publishedEvents[2].IsMuted);
    }

    /// <summary>
    /// ミュート中に SetVolume(0.0f) を呼び出した際、IAudioService のミュート維持状態と一致した VolumeChangedEvent が発行されることを検証します。
    /// </summary>
    [Fact]
    public void SetVolume_ミュート中に0設定時_ミュート状態を維持したイベントが発行されること()
    {
        // Arrange
        var mockAudioService = new Mock<IAudioService>();
        bool isMuted = true;
        mockAudioService.SetupGet(a => a.IsMuted).Returns(() => isMuted);
        mockAudioService.SetupSet(a => a.Volume = It.IsAny<float>()).Callback<float>(v =>
        {
            if (v > 0.0f)
            {
                isMuted = false;
            }
        });
        var publishedEvents = new List<VolumeChangedEvent>();
        var mockEventBus = new Mock<IEventBus>();
        mockEventBus
            .Setup(b => b.PublishAsync(It.IsAny<VolumeChangedEvent>(), It.IsAny<CancellationToken>()))
            .Callback<VolumeChangedEvent, CancellationToken>((ev, _) => publishedEvents.Add(ev))
            .Returns(Task.CompletedTask);
        var sut = AudioApplicationService.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        sut.SetVolume(0.0f);
        sut.SetVolume(0.4f);

        // Assert
        Assert.Equal(2, publishedEvents.Count);
        Assert.Equal(0.0f, publishedEvents[0].Volume, precision: 3);
        Assert.True(publishedEvents[0].IsMuted);
        Assert.Equal(0.4f, publishedEvents[1].Volume, precision: 3);
        Assert.False(publishedEvents[1].IsMuted);
    }
}
