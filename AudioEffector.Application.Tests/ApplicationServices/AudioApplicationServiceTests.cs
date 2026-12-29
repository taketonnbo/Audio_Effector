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
[Trait("Category", "Unit")]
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
        var result = await sut.PlayTrackAsync(PlayTrackRequest.FromTrackId(track.Id));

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
        var result = await sut.PlayTrackAsync(PlayTrackRequest.FromTrackId(unknownId));

        // Assert
        Assert.False(result.IsSuccess);
        Assert.Null(sut.CurrentTrack);
        mockEngine.Verify(e => e.LoadTrackAsync(It.IsAny<Track>(), It.IsAny<CancellationToken>()), Times.Never);
        mockEngine.Verify(e => e.PlayAsync(It.IsAny<CancellationToken>()), Times.Never);
        mockEventBus.Verify(b => b.PublishAsync(It.IsAny<IApplicationEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// 複数トラックを指定してPlayCollectionAsyncを呼び出した際、キューが設定され開始インデックスの曲が再生されるかを検証します。
    /// </summary>
    [Fact]
    public async Task PlayCollectionAsync_複数トラック指定_キューが設定され指定インデックスの曲が再生されること()
    {
        // Arrange
        var t1 = CreateTestTrack("Song 1");
        var t2 = CreateTestTrack("Song 2");

        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);

        // Act
        var result = await sut.PlayCollectionAsync([t1, t2], startTrackIndex: 1);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(2, sut.PlaybackQueue.Count);
        Assert.Equal(t2, sut.CurrentTrack);
        mockEngine.Verify(e => e.LoadTrackAsync(t2, It.IsAny<CancellationToken>()), Times.Once);
        mockEngine.Verify(e => e.PlayAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// 空コレクションを指定してPlayCollectionAsyncを呼び出した際、失敗Resultを返し再生が行われないことを検証します。
    /// </summary>
    [Fact]
    public async Task PlayCollectionAsync_空コレクション指定_失敗Resultを返し再生が行われないこと()
    {
        // Arrange
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);

        // Act
        var result = await sut.PlayCollectionAsync([]);

        // Assert
        Assert.True(result.IsFailure);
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
        var result = await sut.SeekAsync(SeekRequest.FromPosition(targetPos));

        // Assert
        Assert.True(result.IsSuccess);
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

        await sut.PlayCollectionAsync([t1, t2], startTrackIndex: 0);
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
    /// AudioApplicationServiceFactory.CreateForAudioService に null を指定した場合、ArgumentNullException がスローされることを検証します。
    /// </summary>
    [Fact]
    public void CreateForAudioService_null指定_ArgumentNullExceptionをスローすること()
    {
        // Arrange & Act & Assert
        Assert.Throws<ArgumentNullException>(() => AudioApplicationServiceFactory.CreateForAudioService(null!));
    }

    /// <summary>
    /// PlayTrackAsync を IAudioService 委譲経路および先頭挿入指定で呼び出した際、再生委譲とイベント発行が行われることを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_IAudioService委譲あり_通常再生と先頭挿入再生が委譲されイベント発行されること()
    {
        // Arrange
        var track1 = CreateTestTrack("Track 1");
        var track2 = CreateTestTrack("Track 2");
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.Setup(a => a.PlayTrackAsync(It.IsAny<Track>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var mockEventBus = new Mock<IEventBus>();
        mockEventBus.Setup(b => b.PublishAsync(It.IsAny<TrackChangedEvent>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        mockEventBus.Setup(b => b.PublishAsync(It.IsAny<PlaybackStateChangedEvent>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        var normalResult = await sut.PlayTrackAsync(PlayTrackRequest.FromTrack(track1));
        var insertResult = await sut.PlayTrackAsync(PlayTrackRequest.FromTrack(track2, insertAtBeginning: true));
        var nullResult = await sut.PlayTrackAsync((PlayTrackRequest)null!);

        // Assert
        Assert.True(normalResult.IsSuccess);
        Assert.True(insertResult.IsSuccess);
        Assert.True(nullResult.IsFailure);
        mockAudioService.Verify(a => a.PlayTrackAsync(track1, It.IsAny<CancellationToken>()), Times.Once);
        mockAudioService.Verify(a => a.PlayTrackAsync(track2, It.IsAny<CancellationToken>()), Times.Once);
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
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        var okResult = await sut.PlayTrackAsync(PlayTrackRequest.FromTrack(okTrack));
        var ngResult = await sut.PlayTrackAsync(PlayTrackRequest.FromTrack(ngTrack));
        var nullResult = await sut.PlayTrackAsync(PlayTrackRequest.FromTrack(null));

        // Assert
        Assert.True(okResult.IsSuccess);
        Assert.True(ngResult.IsFailure);
        Assert.True(nullResult.IsFailure);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<TrackChangedEvent>(ev => ev.Track == okTrack), It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<TrackChangedEvent>(ev => ev.Track == ngTrack), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// IAudioEngine 経路で InsertAtBeginning: true を指定した PlayTrackAsync が先頭へ挿入して再生することを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_先頭挿入指定かつIAudioEngine経路_キュー先頭に挿入して再生すること()
    {
        // Arrange
        var t1 = CreateTestTrack("Song 1");
        var t2 = CreateTestTrack("Song 2");
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);
        await sut.PlayCollectionAsync([t1], startTrackIndex: 0);

        // Act
        var result = await sut.PlayTrackAsync(PlayTrackRequest.FromTrack(t2, insertAtBeginning: true));

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(2, sut.PlaybackQueue.Count);
        Assert.Equal(t2, sut.PlaybackQueue[0]);
        Assert.Equal(t2, sut.CurrentTrack);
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
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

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
    /// TogglePlayPauseAsync が再生状態に応じて一時停止・再開を切り替えることを検証します。
    /// </summary>
    [Fact]
    public async Task TogglePlayPauseAsync_IAudioService委譲あり_状態に応じて一時停止と再開が切り替わること()
    {
        // Arrange
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.SetupSequence(a => a.IsPlaying).Returns(true).Returns(false);
        mockAudioService.Setup(a => a.Pause()).Returns(true);
        mockAudioService.Setup(a => a.ResumeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var mockEventBus = new Mock<IEventBus>();
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        var pauseResult = await sut.TogglePlayPauseAsync();
        var resumeResult = await sut.TogglePlayPauseAsync();

        // Assert
        Assert.True(pauseResult.IsSuccess);
        Assert.True(resumeResult.IsSuccess);
        mockAudioService.Verify(a => a.Pause(), Times.Once);
        mockAudioService.Verify(a => a.ResumeAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// StopAsync、NextTrackAsync、PreviousTrackAsync が IAudioService へ正しく委譲されることを検証します。
    /// </summary>
    [Fact]
    public async Task StopAsyncと前後スキップ_IAudioService委譲あり_対応するメソッドが呼ばれること()
    {
        // Arrange
        var track = CreateTestTrack("Next Track");
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.Setup(a => a.CurrentTrack).Returns(track);
        mockAudioService.SetupSequence(a => a.NextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(NextTrackResult.Started)
            .ReturnsAsync(NextTrackResult.StoppedAtEnd);
        mockAudioService.Setup(a => a.PreviousAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object);

        // Act
        await sut.StopAsync();
        bool nextStarted = await sut.NextTrackAsync();
        bool nextEnded = await sut.NextTrackAsync();
        bool prevMoved = await sut.PreviousTrackAsync();

        // Assert
        Assert.True(nextStarted);
        Assert.False(nextEnded);
        Assert.True(prevMoved);
        mockAudioService.Verify(a => a.Stop(false), Times.Once);
        mockAudioService.Verify(a => a.NextAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        mockAudioService.Verify(a => a.PreviousAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// PreviousTrackAsync が IAudioService.PreviousAsync の結果に応じて遷移先トラックのイベント発行または false 返却を行うことを検証します。
    /// </summary>
    [Fact]
    public async Task PreviousTrackAsync_IAudioService委譲あり_空キュー時はfalseを返し遷移成功時はイベント発行すること()
    {
        // Arrange
        var previousTrack = CreateTestTrack("Previous Track");
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.SetupSequence(a => a.PreviousAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .ReturnsAsync(true);
        mockAudioService.SetupGet(a => a.CurrentTrack).Returns(previousTrack);

        var eventBus = new Mock<IEventBus>();
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object, eventBus: eventBus.Object);

        // Act
        bool whenEmpty = await sut.PreviousTrackAsync();
        bool whenMoved = await sut.PreviousTrackAsync();

        // Assert
        Assert.False(whenEmpty);
        Assert.True(whenMoved);
        eventBus.Verify(
            e => e.PublishAsync(
                It.Is<TrackChangedEvent>(ev => ev.Track != null && ev.Track.Id == previousTrack.Id),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>
    /// SeekAsync が割合・時間指定で IAudioService へ委譲され、NaN や null 指定時は失敗 Result を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task SeekAsync_IAudioService委譲あり_割合と時間指定が委譲され不正入力時は失敗Resultを返すこと()
    {
        // Arrange
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.SetupGet(a => a.TotalTime).Returns(TimeSpan.FromSeconds(100));
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object);

        // Act
        var ratioResult = await sut.SeekAsync(SeekRequest.FromRatio(0.45));
        var clampResult = await sut.SeekAsync(SeekRequest.FromRatio(1.5));
        var posResult = await sut.SeekAsync(SeekRequest.FromPosition(TimeSpan.FromSeconds(25)));
        var nanResult = await sut.SeekAsync(SeekRequest.FromRatio(double.NaN));
        var nullResult = await sut.SeekAsync((SeekRequest)null!);

        // Assert
        Assert.True(ratioResult.IsSuccess);
        Assert.True(clampResult.IsSuccess);
        Assert.True(posResult.IsSuccess);
        Assert.True(nanResult.IsFailure);
        Assert.True(nullResult.IsFailure);
        mockAudioService.Verify(a => a.SeekTo(0.45), Times.Once);
        mockAudioService.Verify(a => a.SeekTo(1.0), Times.Once);
        mockAudioService.Verify(a => a.SeekTo(0.25), Times.Once);
    }

    /// <summary>
    /// SetVolumeAsync・SetMuteAsync が IAudioService へ委譲されることを検証します。
    /// </summary>
    [Fact]
    public async Task SetVolumeAsyncとSetMuteAsync_IAudioService委譲あり_音量とミュートが委譲されること()
    {
        // Arrange
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.SetupProperty(a => a.Volume, 0.5f);
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object);

        // Act
        await sut.SetVolumeAsync(Volume.FromFloat(0.65f));
        await sut.SetMuteAsync(true);

        // Assert
        mockAudioService.VerifySet(a => a.Volume = 0.65f, Times.Once);
        mockAudioService.Verify(a => a.SetMuted(true), Times.Once);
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
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object);
        var customSettings = new ShuffleSettings { ArtistAffinity = -0.8 };

        // Act
        var setRepeatTrue = sut.SetRepeatEnabled(true);
        var setRepeatFalse = sut.SetRepeatEnabled(false);
        var setShuffleTrue = sut.SetShuffleEnabled(true);
        var setShuffleFalse = sut.SetShuffleEnabled(false);
        var applySettings = sut.ApplyShuffleSettings(customSettings);
        var applyDefault = sut.ApplyShuffleSettings(null);

        // Assert
        Assert.True(setRepeatTrue.IsSuccess);
        Assert.True(setRepeatTrue.Value);
        Assert.True(setRepeatFalse.IsSuccess);
        Assert.False(setRepeatFalse.Value);
        Assert.True(setShuffleTrue.IsSuccess);
        Assert.True(setShuffleTrue.Value);
        Assert.True(setShuffleFalse.IsSuccess);
        Assert.False(setShuffleFalse.Value);
        Assert.True(applySettings.IsSuccess);
        Assert.True(applyDefault.IsSuccess);
        mockAudioService.Verify(a => a.ApplyShuffleSettings(customSettings), Times.Once);
        mockAudioService.Verify(a => a.ApplyShuffleSettings(ShuffleSettings.Default), Times.Once);
    }

    /// <summary>
    /// 確率抽選シャッフル有効中に SetRepeatEnabled(false) を呼び出しても強制リピート ON（true）が維持され、
    /// 一巡保証モード復帰またはシャッフル OFF 後は false へ切り替えられることを検証します（CN-PQ-010）。
    /// </summary>
    [Fact]
    public void 確率抽選シャッフル有効中_SetRepeatEnabledでOFFが抑止され解除後は自由切替できること()
    {
        // Arrange (IAudioService 非委譲モード)
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sutDirect = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);
        sutDirect.ApplyShuffleSettings(new ShuffleSettings { Mode = ShuffleMode.Probabilistic });
        sutDirect.SetShuffleEnabled(true);

        // Act & Assert (非委譲モード)
        Assert.True(sutDirect.IsRepeatEnabled);
        var blockedResult = sutDirect.SetRepeatEnabled(false);
        Assert.True(blockedResult.IsSuccess);
        Assert.True(blockedResult.Value);
        Assert.True(sutDirect.IsRepeatEnabled);

        // 一巡保証へ戻せば OFF 切替可能
        sutDirect.ApplyShuffleSettings(new ShuffleSettings { Mode = ShuffleMode.FullCycle });
        var allowedAfterFullCycle = sutDirect.SetRepeatEnabled(false);
        Assert.True(allowedAfterFullCycle.IsSuccess);
        Assert.False(allowedAfterFullCycle.Value);
        Assert.False(sutDirect.IsRepeatEnabled);

        // Arrange (IAudioService 委譲モード)
        var mockAudioService = new Mock<IAudioService>();
        var currentSettings = new ShuffleSettings { Mode = ShuffleMode.Probabilistic };
        mockAudioService.SetupProperty(a => a.IsShuffleEnabled, true);
        mockAudioService.SetupProperty(a => a.IsRepeatEnabled, true);
        mockAudioService.SetupGet(a => a.ShuffleSettings).Returns(() => currentSettings);
        mockAudioService.Setup(a => a.ApplyShuffleSettings(It.IsAny<ShuffleSettings?>()))
            .Callback<ShuffleSettings?>(s => currentSettings = s ?? ShuffleSettings.Default);
        var sutDelegated = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object);

        // Act & Assert (委譲モード)
        var delegatedBlocked = sutDelegated.SetRepeatEnabled(false);
        Assert.True(delegatedBlocked.IsSuccess);
        Assert.True(delegatedBlocked.Value);
        Assert.True(mockAudioService.Object.IsRepeatEnabled);

        sutDelegated.SetShuffleEnabled(false);
        var delegatedAllowed = sutDelegated.SetRepeatEnabled(false);
        Assert.True(delegatedAllowed.IsSuccess);
        Assert.False(delegatedAllowed.Value);
        Assert.False(mockAudioService.Object.IsRepeatEnabled);
    }

    /// <summary>
    /// 予約キュー追加・削除・クリア・並び替えおよび全キュークリアが IAudioService へ正しく委譲され、不正引数時に失敗 Result を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task キュー操作全般_IAudioService委譲あり_追加削除移動クリアが委譲され不正引数は失敗Resultを返すこと()
    {
        // Arrange
        var t1 = CreateTestTrack("Queue 1");
        var t2 = CreateTestTrack("Queue 2");
        var mockAudioService = new Mock<IAudioService>();
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object);

        // Act
        var playNextSingle = sut.EnqueueTracks([t1], playNext: true);
        var playLastSingle = sut.EnqueueTracks([t2], playNext: false);
        var playNextList = sut.EnqueueTracks([t1, t2], playNext: true);
        var playLastList = sut.EnqueueTracks([t1, t2], playNext: false);
        var emptyEnqueue = sut.EnqueueTracks([], playNext: true);
        var removeResult = sut.RemoveFromQueue(t1);
        var removeNull = sut.RemoveFromQueue(null!);
        var moveUser = sut.MoveUserQueueItem(0, 1);
        var moveUserInvalid = sut.MoveUserQueueItem(-1, 1);
        var moveAlbum = sut.MoveAlbumQueueItem(1, 0);
        var moveAlbumToUser = sut.MoveAlbumQueueItemToUserQueue(0, 2);
        var clearUser = sut.ClearUserQueue();
        var clearAll = await sut.ClearQueueAsync();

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
        mockAudioService.Verify(a => a.ClearQueue(), Times.Once);
        mockAudioService.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
        mockAudioService.Verify(a => a.SetPlaylist(It.IsAny<List<Track>>(), It.IsAny<Track?>()), Times.Never);
    }

    /// <summary>
    /// IAudioService 委譲経路で ClearQueueAsync を実行した際、再生を停止せず Stopped イベントも発行せずに ClearQueue のみを委譲することを検証します。
    /// </summary>
    [Fact]
    public async Task ClearQueueAsync_IAudioService委譲あり_再生停止やStoppedイベントを発火せずClearQueueのみ委譲する()
    {
        // Arrange
        var playingTrack = CreateTestTrack("Playing");
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.SetupGet(a => a.CurrentTrack).Returns(playingTrack);
        mockAudioService.SetupGet(a => a.IsPlaying).Returns(true);
        var mockEventBus = new Mock<IEventBus>();
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        var result = await sut.ClearQueueAsync();

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Same(playingTrack, sut.CurrentTrack);
        Assert.Equal(PlaybackState.Playing, sut.CurrentState);
        mockAudioService.Verify(a => a.ClearQueue(), Times.Once);
        mockAudioService.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
        mockAudioService.Verify(a => a.SetPlaylist(It.IsAny<List<Track>>(), It.IsAny<Track?>()), Times.Never);
        mockEventBus.Verify(
            e => e.PublishAsync(It.IsAny<PlaybackStateChangedEvent>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    /// <summary>
    /// IAudioEngine 直接経路で ClearQueueAsync を実行した際、現在再生中楽曲と再生状態を維持したままキューのみをクリアすることを検証します。
    /// </summary>
    [Fact]
    public async Task ClearQueueAsync_IAudioEngine経路_現在再生中楽曲と再生状態を維持したままキューのみクリアする()
    {
        // Arrange
        var track1 = CreateTestTrack("Playing");
        var track2 = CreateTestTrack("Queued");
        var mockEngine = new Mock<IAudioEngine>();
        mockEngine.SetupGet(e => e.CurrentState).Returns(PlaybackState.Playing);
        var mockRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockRepo.Object, mockEventBus.Object);
        await sut.PlayCollectionAsync([track1, track2]);
        mockEventBus.Invocations.Clear();

        // Act
        var result = await sut.ClearQueueAsync();

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Empty(sut.PlaybackQueue);
        Assert.Same(track1, sut.CurrentTrack);
        Assert.Equal(PlaybackState.Playing, sut.CurrentState);
        mockEngine.Verify(e => e.StopAsync(It.IsAny<CancellationToken>()), Times.Never);
        mockEventBus.Verify(
            e => e.PublishAsync(It.IsAny<PlaybackStateChangedEvent>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    /// <summary>
    /// キュー空かつ再生対象未選択の停止状態で TogglePlayPauseAsync を呼び出した際、失敗 Result を返し Playing イベントが発行されないことを検証します。
    /// </summary>
    [Fact]
    public async Task TogglePlayPauseAsync_キュー空かつ未選択の停止状態_PlaybackStateChangedEventが発行されないこと()
    {
        // Arrange
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.SetupGet(a => a.IsPlaying).Returns(false);
        mockAudioService.Setup(a => a.ResumeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var mockEventBus = new Mock<IEventBus>();
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        var result = await sut.TogglePlayPauseAsync();

        // Assert
        Assert.True(result.IsFailure);
        mockAudioService.Verify(a => a.ResumeAsync(It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.IsAny<PlaybackStateChangedEvent>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// 停止状態でも再開可能な場合に TogglePlayPauseAsync により Playing イベントが発行されることを検証します。
    /// </summary>
    [Fact]
    public async Task TogglePlayPauseAsync_停止中でも再生再開可能時_Playingイベントが発行されること()
    {
        // Arrange
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.SetupGet(a => a.IsPlaying).Returns(false);
        mockAudioService.Setup(a => a.ResumeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var mockEventBus = new Mock<IEventBus>();
        mockEventBus.Setup(b => b.PublishAsync(It.IsAny<PlaybackStateChangedEvent>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        var result = await sut.TogglePlayPauseAsync();

        // Assert
        Assert.True(result.IsSuccess);
        mockAudioService.Verify(a => a.ResumeAsync(It.IsAny<CancellationToken>()), Times.Once);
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
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        await sut.SetMuteAsync(false);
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
    /// ミュート中に SetVolumeAsync(0.0f) を呼び出した際、IAudioService のミュート維持状態と一致した VolumeChangedEvent が発行されることを検証します。
    /// </summary>
    [Fact]
    public async Task SetVolumeAsync_ミュート中に0設定時_ミュート状態を維持したイベントが発行されること()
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
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        await sut.SetVolumeAsync(Volume.FromFloat(0.0f));
        await sut.SetVolumeAsync(Volume.FromFloat(0.4f));

        // Assert
        Assert.Equal(2, publishedEvents.Count);
        Assert.Equal(0.0f, publishedEvents[0].Volume, precision: 3);
        Assert.True(publishedEvents[0].IsMuted);
        Assert.Equal(0.4f, publishedEvents[1].Volume, precision: 3);
        Assert.False(publishedEvents[1].IsMuted);
    }

    /// <summary>
    /// PauseAsync および ResumeAsync が IAudioService 委譲経路で正しく委譲されイベント発行されることを検証します。
    /// </summary>
    [Fact]
    public async Task PauseAsyncおよびResumeAsync_IAudioService委譲あり_委譲とイベント発行が行われること()
    {
        // Arrange
        var mockAudioService = new Mock<IAudioService>();
        mockAudioService.Setup(a => a.Pause()).Returns(true);
        mockAudioService.Setup(a => a.ResumeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var mockEventBus = new Mock<IEventBus>();
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        await sut.PauseAsync();
        await sut.ResumeAsync();

        // Assert
        mockAudioService.Verify(a => a.Pause(), Times.Once);
        mockAudioService.Verify(a => a.ResumeAsync(It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<PlaybackStateChangedEvent>(ev => ev.State == PlaybackState.Paused), It.IsAny<CancellationToken>()), Times.Once);
        mockEventBus.Verify(b => b.PublishAsync(It.Is<PlaybackStateChangedEvent>(ev => ev.State == PlaybackState.Playing), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// internal な SetPlaybackOrderStrategy で再生順序戦略を切り替えられ、null 指定時は ArgumentNullException となることを検証します。
    /// </summary>
    [Fact]
    public async Task SetPlaybackOrderStrategy_internal呼び出し時_戦略が切り替わりnull指定時はArgumentNullExceptionをスローすること()
    {
        // Arrange
        var t1 = CreateTestTrack("Track 1");
        var t2 = CreateTestTrack("Track 2");
        var mockEngine = new Mock<IAudioEngine>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new AudioApplicationService(mockEngine.Object, mockTrackRepo.Object, mockEventBus.Object);
        await sut.PlayCollectionAsync([t1, t2], startTrackIndex: 1);

        // Act & Assert (null guard)
        Assert.Throws<ArgumentNullException>(() => sut.SetPlaybackOrderStrategy(null!));

        // Act (RepeatPlaybackStrategy へ差し替え -> 末尾から先頭へ循環)
        sut.SetPlaybackOrderStrategy(new RepeatPlaybackStrategy());
        bool moved = await sut.NextTrackAsync();

        // Assert
        Assert.True(moved);
        Assert.Equal(t1, sut.CurrentTrack);
    }

    /// <summary>
    /// トラックリポジトリ未設定（Factory 経路）で TrackId を指定して PlayTrackAsync を呼んだ際、失敗 Result を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task PlayTrackAsync_TrackRepository未初期化でTrackId指定時_失敗Resultを返すこと()
    {
        // Arrange
        var mockAudioService = new Mock<IAudioService>();
        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object);

        // Act
        var result = await sut.PlayTrackAsync(PlayTrackRequest.FromTrackId(TrackId.New()));

        // Assert
        Assert.True(result.IsFailure);
        mockAudioService.Verify(a => a.PlayTrackAsync(It.IsAny<Track>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// リピート OFF の末尾停止時（StoppedAtEnd）に、停止イベントが発行され、
    /// 再生状態が Stopped・再生キューが空でありながら CurrentTrack が最後の楽曲のまま保持されることを検証します（CN-PQ-012）。
    /// </summary>
    [Fact]
    public async Task NextTrackAsync_リピートOFF末尾停止時_停止イベントが発行されキューが空かつCurrentTrackが最後の楽曲のまま保持されること()
    {
        // Arrange
        var lastTrack = CreateTestTrack("Final Track");
        var mockAudioService = new Mock<IAudioService>();
        var mockEventBus = new Mock<IEventBus>();
        mockAudioService.Setup(a => a.NextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(NextTrackResult.StoppedAtEnd);
        mockAudioService.SetupGet(a => a.IsPlaying).Returns(false);
        mockAudioService.SetupGet(a => a.IsPaused).Returns(false);
        mockAudioService.SetupGet(a => a.CurrentTrack).Returns(lastTrack);
        mockAudioService.SetupGet(a => a.UserQueue).Returns(Array.Empty<Track>());
        mockAudioService.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var sut = AudioApplicationServiceFactory.CreateForAudioService(mockAudioService.Object, mockEventBus.Object);

        // Act
        bool moved = await sut.NextTrackAsync();

        // Assert
        Assert.False(moved);
        Assert.Equal(PlaybackState.Stopped, sut.CurrentState);
        Assert.Empty(sut.PlaybackQueue);
        Assert.Same(lastTrack, sut.CurrentTrack);
        mockEventBus.Verify(
            b => b.PublishAsync(
                It.Is<PlaybackStateChangedEvent>(ev => ev.State == PlaybackState.Stopped),
                It.IsAny<CancellationToken>()),
            Times.Once);
        mockEventBus.Verify(
            b => b.PublishAsync(It.IsAny<TrackChangedEvent>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
