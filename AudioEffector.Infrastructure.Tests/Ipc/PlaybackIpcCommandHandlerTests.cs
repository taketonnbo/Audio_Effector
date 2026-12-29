using System.IO;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Audio;
using AudioEffector.Infrastructure.Ipc;
using Moq;

namespace AudioEffector.Infrastructure.Tests.Ipc;

[Trait("Category", "Integration")]
public sealed class PlaybackIpcCommandHandlerTests
{
    /// <summary>
    /// trackId 指定でリポジトリからトラックを解決し、IUiDispatcher 経由で IAudioService.PlayTrack を実行して成功応答を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_有効なtrackId指定時_UiDispatcher経由でPlayTrackを実行し再生結果を返す()
    {
        // Arrange
        var trackId = TrackId.New();
        var track = CreateTrack(trackId, @"C:\Music\Jazz\BlueNote.flac", "Blue Note Morning", "Miles Trio", "Midnight Sessions");

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetByIdAsync(trackId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(track);

        var libraryService = CreateLibraryService(trackRepo.Object);
        var audioService = new Mock<IAudioService>();
        audioService
            .Setup(a => a.PlayTrackAsync(track, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var recordingDispatcher = new RecordingUiDispatcher();

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            recordingDispatcher,
            fileExists: _ => true);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_PLAY_TRACK, TrackId: trackId.Value.ToString("D"));

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, response.PlaybackState);
        Assert.NotNull(response.Track);
        Assert.Equal(trackId.Value, response.Track.Id);
        Assert.Equal("Blue Note Morning", response.Track.Title);
        Assert.Equal("Miles Trio", response.Track.Artist);
        Assert.Equal("Midnight Sessions", response.Track.Album);
        Assert.Equal(225.5, response.Track.DurationSeconds);
        Assert.Equal("03:45", response.Track.DurationString);
        Assert.Equal(@"C:\Music\Jazz\BlueNote.flac", response.Track.FilePath);
        Assert.Equal(1, recordingDispatcher.InvokeCount);
        audioService.Verify(a => a.PlayTrackAsync(track, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// filePath 指定時にライブラリ未登録ファイルであっても LibraryApplicationService.GetTrackByPathAsync のメタデータ抽出経由で再生開始できることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_filePath指定でメタデータ解決成功時_PlayTrackを実行し成功応答を返す()
    {
        // Arrange
        const string filePath = @"C:\Music\New\Sample.flac";
        var extractedTrack = CreateTrack(TrackId.New(), filePath, "Sample Song", "New Artist", "Single");

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetByPathAsync(It.IsAny<AudioPath>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Track?)null);

        var metadataExtractor = new Mock<IMetadataExtractor>();
        metadataExtractor
            .Setup(m => m.ExtractMetadataAsync(It.Is<AudioPath>(p => p.Value == filePath), It.IsAny<CancellationToken>()))
            .ReturnsAsync(extractedTrack);

        var libraryService = CreateLibraryService(trackRepo.Object, metadataExtractor.Object);
        var audioService = new Mock<IAudioService>();
        audioService
            .Setup(a => a.PlayTrackAsync(extractedTrack, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var recordingDispatcher = new RecordingUiDispatcher();

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            recordingDispatcher,
            fileExists: p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));

        var request = new AppIpcRequest(AppIpcServer.COMMAND_PLAY_TRACK, FilePath: $"  {filePath}  ");

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, response.PlaybackState);
        Assert.NotNull(response.Track);
        Assert.Equal("Sample Song", response.Track.Title);
        Assert.Equal(1, recordingDispatcher.InvokeCount);
        audioService.Verify(a => a.PlayTrackAsync(extractedTrack, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// trackId と filePath の両方が未指定の場合に INVALID_PARAMETER を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_trackIdとfilePath両方未指定時_INVALID_PARAMETERを返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_PLAY_TRACK);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.INVALID_PARAMETER, response.ErrorCode);
        audioService.Verify(a => a.PlayTrack(It.IsAny<Track>()), Times.Never);
    }

    /// <summary>
    /// trackId が無効な GUID または空 GUID の場合に INVALID_PARAMETER を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task HandleAsync_不正なtrackId形式指定時_INVALID_PARAMETERを返す(string invalidTrackId)
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_PLAY_TRACK, TrackId: invalidTrackId);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.INVALID_PARAMETER, response.ErrorCode);
        audioService.Verify(a => a.PlayTrack(It.IsAny<Track>()), Times.Never);
    }

    /// <summary>
    /// 指定された trackId に一致するトラックがリポジトリに存在しない場合に NOT_FOUND を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_存在しないtrackId指定時_NOT_FOUNDを返す()
    {
        // Arrange
        var trackId = TrackId.New();
        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetByIdAsync(trackId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Track?)null);

        var audioService = new Mock<IAudioService>();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_PLAY_TRACK, TrackId: trackId.Value.ToString("D"));

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.NOT_FOUND, response.ErrorCode);
        audioService.Verify(a => a.PlayTrack(It.IsAny<Track>()), Times.Never);
    }

    /// <summary>
    /// trackId で解決されたトラックの音声ファイルがディスク上に存在しない場合に FILE_NOT_FOUND を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_trackIdの音声ファイル欠損時_FILE_NOT_FOUNDを返す()
    {
        // Arrange
        var trackId = TrackId.New();
        var track = CreateTrack(trackId, @"C:\Music\Missing.flac", "Missing", "Artist", "Album");

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetByIdAsync(trackId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(track);

        var audioService = new Mock<IAudioService>();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => false);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_PLAY_TRACK, TrackId: trackId.Value.ToString("D"));

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.FILE_NOT_FOUND, response.ErrorCode);
        audioService.Verify(a => a.PlayTrack(It.IsAny<Track>()), Times.Never);
    }

    /// <summary>
    /// filePath で指定された音声ファイルが存在しない場合に FILE_NOT_FOUND を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_存在しないfilePath指定時_FILE_NOT_FOUNDを返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => false);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_PLAY_TRACK, FilePath: @"C:\Music\DoesNotExist.mp3");

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.FILE_NOT_FOUND, response.ErrorCode);
        audioService.Verify(a => a.PlayTrack(It.IsAny<Track>()), Times.Never);
    }

    /// <summary>
    /// 未対応コマンドを受信した場合に UNSUPPORTED_COMMAND を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_未対応コマンド受信時_UNSUPPORTED_COMMANDを返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        var request = new AppIpcRequest("unknown_command");

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.UNSUPPORTED_COMMAND, response.ErrorCode);
    }

    /// <summary>
    /// AudioService.PlayTrackAsync が再生開始失敗（false）を返した場合に playing を返さず INTERNAL_ERROR を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_再生開始失敗時_INTERNAL_ERRORを返す()
    {
        // Arrange
        var trackId = TrackId.New();
        var track = CreateTrack(trackId, @"C:\Music\Corrupted.flac", "Corrupted", "Artist", "Album");

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetByIdAsync(trackId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(track);

        var audioService = new Mock<IAudioService>();
        audioService
            .Setup(a => a.PlayTrackAsync(track, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_PLAY_TRACK, TrackId: trackId.Value.ToString("D"));

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.INTERNAL_ERROR, response.ErrorCode);
        Assert.Null(response.PlaybackState);
    }

    /// <summary>
    /// 実体の AudioService へ破損した音声ファイルを渡した場合、デコード失敗を検知して INTERNAL_ERROR を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_破損音声ファイルを実体AudioServiceで再生時_INTERNAL_ERRORを返す()
    {
        // Arrange
        string tempFile = Path.Combine(Path.GetTempPath(), $"AudioEffectorCorrupt_{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(tempFile, [0x00, 0x01, 0x02, 0x03, 0xFF, 0xFE]);

        try
        {
            var trackId = TrackId.New();
            var track = CreateTrack(trackId, tempFile, "Broken", "Artist", "Album");

            var trackRepo = new Mock<ITrackRepository>();
            trackRepo
                .Setup(r => r.GetByIdAsync(trackId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(track);

            using var audioService = new AudioService(ImmediateUiDispatcher.Instance);
            var sut = new PlaybackIpcCommandHandler(
                trackRepo.Object,
                CreateLibraryService(trackRepo.Object),
                audioService,
                ImmediateUiDispatcher.Instance);

            var request = new AppIpcRequest(AppIpcServer.COMMAND_PLAY_TRACK, TrackId: trackId.Value.ToString("D"));

            // Act
            AppIpcResponse response = await sut.HandleAsync(request);

            // Assert
            Assert.False(response.Ok);
            Assert.Equal(AppIpcErrorCodes.INTERNAL_ERROR, response.ErrorCode);
            Assert.False(audioService.IsPlaying);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>
    /// UI スレッドの Invoke 待機中に要求の有効期限が切れた場合、再生を開始せず OperationCanceledException を送出することを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_Invoke待機中に期限超過時_再生を開始せずキャンセルされる()
    {
        // Arrange
        var trackId = TrackId.New();
        var track = CreateTrack(trackId, @"C:\Music\Late.flac", "Late", "Artist", "Album");

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetByIdAsync(trackId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(track);

        var audioService = new Mock<IAudioService>();
        DateTimeOffset now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset deadline = now.AddSeconds(3);

        var dispatcher = new Mock<IUiDispatcher>();
        dispatcher
            .Setup(d => d.Invoke(It.IsAny<Action>()))
            .Callback<Action>(action =>
            {
                // Invoke の順番待ち中に期限が超過した状態を模擬する
                now = deadline.AddMilliseconds(10);
                action();
            });

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            dispatcher.Object,
            fileExists: _ => true,
            utcNow: () => now);

        var request = new AppIpcRequest(
            AppIpcServer.COMMAND_PLAY_TRACK,
            TrackId: trackId.Value.ToString("D"),
            DeadlineUtc: deadline);

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.HandleAsync(request));
        audioService.Verify(a => a.PlayTrackAsync(It.IsAny<Track>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// 再生開始が確定した直後に有効期限が経過した場合でも、開始済み再生と整合させるため成功応答を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_再生開始確定直後に期限超過時_成功応答を返す()
    {
        // Arrange
        var trackId = TrackId.New();
        var track = CreateTrack(trackId, @"C:\Music\JustInTime.flac", "Just In Time", "Artist", "Album");

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetByIdAsync(trackId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(track);

        DateTimeOffset now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset deadline = now.AddSeconds(3);

        var audioService = new Mock<IAudioService>();
        audioService
            .Setup(a => a.PlayTrackAsync(track, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                now = deadline.AddMilliseconds(5);
                return Task.FromResult(true);
            });

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true,
            utcNow: () => now);

        var request = new AppIpcRequest(
            AppIpcServer.COMMAND_PLAY_TRACK,
            TrackId: trackId.Value.ToString("D"),
            DeadlineUtc: deadline);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, response.PlaybackState);
    }

    /// <summary>
    /// filePath に相対パスを指定した場合に INVALID_PARAMETER を返し再生を実行しないことを検証します。
    /// </summary>
    [Theory]
    [InlineData("song.wav")]
    [InlineData(@"music\song.flac")]
    public async Task HandleAsync_filePathに相対パス指定時_INVALID_PARAMETERを返す(string relativePath)
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_PLAY_TRACK, FilePath: relativePath);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.INVALID_PARAMETER, response.ErrorCode);
        audioService.Verify(a => a.PlayTrackAsync(It.IsAny<Track>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// play_album で albumId・shuffle・repeat を指定した場合、トラック番号順かつ存在するファイルのみを PlayPlaylistAsync へ渡しコレクション再生結果を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_play_albumでalbumId指定時_欠損ファイルをスキップしトラック番号順で再生開始する()
    {
        // Arrange
        var albumId = AlbumId.New();
        var track2 = CreateTrack(TrackId.New(), @"C:\Music\Alb\02.flac", "Track 02", "Miles Trio", "Midnight Sessions", trackNumber: 2, albumId: albumId);
        var track1 = CreateTrack(TrackId.New(), @"C:\Music\Alb\01.flac", "Track 01", "Miles Trio", "Midnight Sessions", trackNumber: 1, albumId: albumId);
        var missingTrack = CreateTrack(TrackId.New(), @"C:\Music\Alb\03_missing.flac", "Track 03", "Miles Trio", "Midnight Sessions", trackNumber: 3, albumId: albumId);

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([track2, missingTrack, track1]);

        var audioService = new Mock<IAudioService>();
        IReadOnlyList<Track>? capturedTracks = null;
        audioService
            .Setup(a => a.PlayPlaylistAsync(
                It.IsAny<IReadOnlyList<Track>>(),
                null,
                true,
                true,
                "Midnight Sessions",
                null,
                It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<Track>, Track?, bool?, bool?, string?, int?, CancellationToken>((tracks, _, _, _, _, _, _) => capturedTracks = tracks)
            .ReturnsAsync(track1);
        audioService.SetupGet(a => a.IsShuffleEnabled).Returns(true);
        audioService.SetupGet(a => a.IsRepeatEnabled).Returns(true);

        var recordingDispatcher = new RecordingUiDispatcher();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: p => !p.Contains("missing", StringComparison.OrdinalIgnoreCase));

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_PLAY_ALBUM,
            AlbumId: albumId.Value.ToString("D"),
            Shuffle: true,
            Repeat: true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.SOURCE_TYPE_ALBUM, response.SourceType);
        Assert.Equal(albumId.Value, response.SourceId);
        Assert.Equal("Midnight Sessions", response.SourceName);
        Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, response.PlaybackState);
        Assert.Equal(2, response.TotalTracks);
        Assert.True(response.IsShuffleEnabled);
        Assert.True(response.IsRepeatEnabled);
        Assert.NotNull(response.Track);
        Assert.Equal(track1.Id.Value, response.Track.Id);
        Assert.Equal(1, recordingDispatcher.InvokeCount);
        Assert.NotNull(capturedTracks);
        Assert.Equal([track1.Id, track2.Id], capturedTracks.Select(t => t.Id).ToArray());
    }

    /// <summary>
    /// play_album で albumName のみ指定し同名アルバムが複数アーティストに跨る場合、INVALID_PARAMETER（曖昧性エラー）を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_play_albumで同名アルバムが複数存在する場合_INVALID_PARAMETERを返す()
    {
        // Arrange
        var trackA = CreateTrack(TrackId.New(), @"C:\Music\A\01.flac", "Song A", "Artist A", "Greatest Hits", trackNumber: 1, albumId: AlbumId.New());
        var trackB = CreateTrack(TrackId.New(), @"C:\Music\B\01.flac", "Song B", "Artist B", "Greatest Hits", trackNumber: 1, albumId: AlbumId.New());

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([trackA, trackB]);

        var audioService = new Mock<IAudioService>();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_PLAY_ALBUM,
            AlbumName: "greatest hits");

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.INVALID_PARAMETER, response.ErrorCode);
        Assert.Equal(AppIpcErrorReasons.AMBIGUOUS_ALBUM, response.ErrorReason);
        Assert.Contains("artist", response.Error ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// play_album で albumName と artist および startTrackIndex を指定した場合、一意に特定されたアルバムの指定曲から再生開始されることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_play_albumでalbumNameとartistおよびstartTrackIndex指定時_一意に特定して開始曲から再生する()
    {
        // Arrange
        var albumIdA = AlbumId.New();
        var albumIdB = AlbumId.New();
        var trackA1 = CreateTrack(TrackId.New(), @"C:\Music\A\01.flac", "A1", "Artist A", "Greatest Hits", trackNumber: 1, albumId: albumIdA);
        var trackB1 = CreateTrack(TrackId.New(), @"C:\Music\B\01.flac", "B1", "Artist B", "Greatest Hits", trackNumber: 1, albumId: albumIdB);
        var trackB2 = CreateTrack(TrackId.New(), @"C:\Music\B\02.flac", "B2", "Artist B", "Greatest Hits", trackNumber: 2, albumId: albumIdB);

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([trackA1, trackB1, trackB2]);

        var audioService = new Mock<IAudioService>();
        audioService
            .Setup(a => a.PlayPlaylistAsync(
                It.IsAny<IReadOnlyList<Track>>(),
                trackB2,
                null,
                null,
                "Greatest Hits",
                1,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(trackB2);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_PLAY_ALBUM,
            AlbumName: "Greatest Hits",
            Artist: "artist b",
            StartTrackIndex: 1);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(albumIdB.Value, response.SourceId);
        Assert.Equal(trackB2.Id.Value, response.Track!.Id);
        Assert.Equal(2, response.TotalTracks);
    }

    /// <summary>
    /// play_playlist で playlistName を指定した場合、プレイリストの収録順を保ち欠損ファイルをスキップして再生開始することを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_play_playlistでplaylistName指定時_欠損ファイルをスキップして再生開始する()
    {
        // Arrange
        var track1 = CreateTrack(TrackId.New(), @"C:\Music\P\01.flac", "Drive 1", "Artist", "Album");
        var missingTrack = CreateTrack(TrackId.New(), @"C:\Music\P\missing.flac", "Drive Missing", "Artist", "Album");
        var track2 = CreateTrack(TrackId.New(), @"C:\Music\P\02.flac", "Drive 2", "Artist", "Album");

        var playlist = new UserPlaylist(PlaylistId.New(), "Drive Mix", [track2.Id, missingTrack.Id, track1.Id]);

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([track1, missingTrack, track2]);

        var playlistRepo = new Mock<IPlaylistRepository>();
        playlistRepo
            .Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([playlist]);

        var playlistService = new PlaylistApplicationService(playlistRepo.Object, trackRepo.Object, new Mock<IEventBus>().Object);
        var audioService = new Mock<IAudioService>();
        IReadOnlyList<Track>? capturedTracks = null;
        audioService
            .Setup(a => a.PlayPlaylistAsync(
                It.IsAny<IReadOnlyList<Track>>(),
                null,
                false,
                true,
                "Drive Mix",
                null,
                It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<Track>, Track?, bool?, bool?, string?, int?, CancellationToken>((tracks, _, _, _, _, _, _) => capturedTracks = tracks)
            .ReturnsAsync(track2);
        audioService.SetupGet(a => a.IsShuffleEnabled).Returns(false);
        audioService.SetupGet(a => a.IsRepeatEnabled).Returns(true);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: p => !p.Contains("missing", StringComparison.OrdinalIgnoreCase),
            playlistService: playlistService);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_PLAY_PLAYLIST,
            PlaylistName: "drive mix",
            Shuffle: false,
            Repeat: true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.SOURCE_TYPE_PLAYLIST, response.SourceType);
        Assert.Equal(playlist.Id.Value, response.SourceId);
        Assert.Equal("Drive Mix", response.SourceName);
        Assert.Equal(2, response.TotalTracks);
        Assert.False(response.IsShuffleEnabled);
        Assert.True(response.IsRepeatEnabled);
        Assert.Equal(track2.Id.Value, response.Track!.Id);
        Assert.NotNull(capturedTracks);
        Assert.Equal([track2.Id, track1.Id], capturedTracks.Select(t => t.Id).ToArray());
    }

    /// <summary>
    /// play_playlist で空のプレイリストを指定した場合に NOT_FOUND を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_play_playlistで空プレイリスト指定時_NOT_FOUNDを返す()
    {
        // Arrange
        var emptyPlaylist = new UserPlaylist(PlaylistId.New(), "Empty List");
        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());

        var playlistRepo = new Mock<IPlaylistRepository>();
        playlistRepo
            .Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([emptyPlaylist]);

        var playlistService = new PlaylistApplicationService(playlistRepo.Object, trackRepo.Object, new Mock<IEventBus>().Object);
        var audioService = new Mock<IAudioService>();

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true,
            playlistService: playlistService);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_PLAY_PLAYLIST,
            PlaylistId: emptyPlaylist.Id.Value.ToString("D"));

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.NOT_FOUND, response.ErrorCode);
    }

    /// <summary>
    /// play_album で Invoke 待機中に DeadlineUtc を超過した場合、再生を開始せず OperationCanceledException を送出することを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_play_albumでInvoke待機中に期限超過時_再生を開始せずキャンセルされる()
    {
        // Arrange
        var albumId = AlbumId.New();
        var track = CreateTrack(TrackId.New(), @"C:\Music\LateAlb\01.flac", "Late 1", "Artist", "Late Album", trackNumber: 1, albumId: albumId);

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([track]);

        var audioService = new Mock<IAudioService>();
        DateTimeOffset now = new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset deadline = now.AddSeconds(3);

        var dispatcher = new Mock<IUiDispatcher>();
        dispatcher
            .Setup(d => d.Invoke(It.IsAny<Action>()))
            .Callback<Action>(action =>
            {
                now = deadline.AddMilliseconds(10);
                action();
            });

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            dispatcher.Object,
            fileExists: _ => true,
            utcNow: () => now);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_PLAY_ALBUM,
            AlbumId: albumId.Value.ToString("D"),
            DeadlineUtc: deadline);

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.HandleAsync(request));
        audioService.Verify(
            a => a.PlayPlaylistAsync(
                It.IsAny<IReadOnlyList<Track>>(),
                It.IsAny<Track?>(),
                It.IsAny<bool?>(),
                It.IsAny<bool?>(),
                It.IsAny<string?>(),
                It.IsAny<int?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    /// <summary>
    /// get_playback_state 受信時、再生中の場合は UiDispatcher 経由で再生状態スナップショット（playing）を返し副作用を起こさないことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_get_playback_state再生中時_playingとトラック情報およびキュー件数を返す()
    {
        // Arrange
        var trackId = TrackId.New();
        var currentTrack = CreateTrack(trackId, @"C:\Music\Jazz\BlueNote.flac", "Blue Note Morning", "Miles Trio", "Midnight Sessions");
        var queuedTrack1 = CreateTrack(TrackId.New(), @"C:\Music\Jazz\Track2.flac", "Track 2", "Miles Trio", "Midnight Sessions");
        var queuedTrack2 = CreateTrack(TrackId.New(), @"C:\Music\Jazz\Track3.flac", "Track 3", "Miles Trio", "Midnight Sessions");

        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(true);
        audioService.SetupGet(a => a.IsPaused).Returns(false);
        audioService.SetupGet(a => a.CurrentTrack).Returns(currentTrack);
        audioService.SetupGet(a => a.CurrentTime).Returns(TimeSpan.FromSeconds(83.4567));
        audioService.SetupGet(a => a.TotalTime).Returns(TimeSpan.FromSeconds(225.5));
        audioService.SetupGet(a => a.Volume).Returns(0.75f);
        audioService.SetupGet(a => a.IsShuffleEnabled).Returns(true);
        audioService.SetupGet(a => a.IsRepeatEnabled).Returns(false);
        audioService.SetupGet(a => a.UserQueue).Returns([queuedTrack1]);
        audioService.SetupGet(a => a.AlbumQueue).Returns([queuedTrack1, queuedTrack2]);

        var recordingDispatcher = new RecordingUiDispatcher();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: _ => true);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_GET_PLAYBACK_STATE);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, response.PlaybackState);
        Assert.NotNull(response.Track);
        Assert.Equal(trackId.Value, response.Track.Id);
        Assert.Equal("Blue Note Morning", response.Track.Title);
        Assert.Equal(83.457, response.PositionSeconds);
        Assert.Equal("01:23", response.PositionString);
        Assert.Equal(225.5, response.DurationSeconds);
        Assert.Equal("03:45", response.DurationString);
        Assert.Equal(0.75, response.Volume);
        Assert.True(response.IsShuffleEnabled);
        Assert.False(response.IsRepeatEnabled);
        Assert.Equal(1, response.UserQueueCount);
        Assert.Equal(2, response.AlbumQueueCount);
        Assert.Equal(1, recordingDispatcher.InvokeCount);
        audioService.Verify(a => a.PlayTrack(It.IsAny<Track>()), Times.Never);
        audioService.Verify(a => a.TogglePlayPause(), Times.Never);
        audioService.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
    }

    /// <summary>
    /// get_playback_state 受信時、一時停止中の場合は paused とトラック情報・現在再生位置を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_get_playback_state一時停止中時_pausedとトラック情報を返す()
    {
        // Arrange
        var trackId = TrackId.New();
        var currentTrack = CreateTrack(trackId, @"C:\Music\Classic\Long.flac", "Symphony", "Orchestra", "Live");

        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(false);
        audioService.SetupGet(a => a.IsPaused).Returns(true);
        audioService.SetupGet(a => a.CurrentTrack).Returns(currentTrack);
        audioService.SetupGet(a => a.CurrentTime).Returns(new TimeSpan(1, 5, 9));
        audioService.SetupGet(a => a.TotalTime).Returns(new TimeSpan(1, 20, 0));
        audioService.SetupGet(a => a.Volume).Returns(0.5f);
        audioService.SetupGet(a => a.IsShuffleEnabled).Returns(false);
        audioService.SetupGet(a => a.IsRepeatEnabled).Returns(true);
        audioService.SetupGet(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioService.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_GET_PLAYBACK_STATE);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_PAUSED, response.PlaybackState);
        Assert.NotNull(response.Track);
        Assert.Equal(trackId.Value, response.Track.Id);
        Assert.Equal(3909.0, response.PositionSeconds);
        Assert.Equal("1:05:09", response.PositionString);
        Assert.Equal(4800.0, response.DurationSeconds);
        Assert.Equal("1:20:00", response.DurationString);
        Assert.Equal(0.5, response.Volume);
        Assert.False(response.IsShuffleEnabled);
        Assert.True(response.IsRepeatEnabled);
        Assert.Equal(0, response.UserQueueCount);
        Assert.Equal(0, response.AlbumQueueCount);
    }

    /// <summary>
    /// get_playback_state 受信時、停止中・トラック未選択の場合はエラーとせず stopped と track=null の正常応答を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_get_playback_state停止中時_stoppedとtrackNullの正常応答を返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(false);
        audioService.SetupGet(a => a.IsPaused).Returns(false);
        audioService.SetupGet(a => a.CurrentTrack).Returns((Track?)null);
        audioService.SetupGet(a => a.CurrentTime).Returns(TimeSpan.Zero);
        audioService.SetupGet(a => a.TotalTime).Returns(TimeSpan.Zero);
        audioService.SetupGet(a => a.Volume).Returns(0.8f);
        audioService.SetupGet(a => a.IsShuffleEnabled).Returns(false);
        audioService.SetupGet(a => a.IsRepeatEnabled).Returns(false);
        audioService.SetupGet(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioService.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_GET_PLAYBACK_STATE);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_STOPPED, response.PlaybackState);
        Assert.Null(response.Track);
        Assert.Equal(0.0, response.PositionSeconds);
        Assert.Equal("00:00", response.PositionString);
        Assert.Equal(0.0, response.DurationSeconds);
        Assert.Equal("00:00", response.DurationString);
        Assert.Equal(0.8, response.Volume);
        Assert.False(response.IsShuffleEnabled);
        Assert.False(response.IsRepeatEnabled);
        Assert.Equal(0, response.UserQueueCount);
        Assert.Equal(0, response.AlbumQueueCount);
    }

    /// <summary>
    /// get_playback_state で DeadlineUtc がすでに超過している場合、OperationCanceledException を送出することを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_get_playback_state期限超過時_OperationCanceledExceptionを送出する()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        DateTimeOffset now = new(2026, 11, 27, 12, 0, 5, TimeSpan.Zero);
        DateTimeOffset expiredDeadline = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true,
            utcNow: () => now);

        var request = new AppIpcRequest(
            AppIpcServer.COMMAND_GET_PLAYBACK_STATE,
            DeadlineUtc: expiredDeadline);

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.HandleAsync(request));
        audioService.VerifyGet(a => a.IsPlaying, Times.Never);
    }

    /// <summary>
    /// pause_playback を再生中に実行した場合、UiDispatcher 経由で Pause() を呼び出し paused 状態とトラック情報を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_pause_playback再生中時_Pauseを呼び出しpaused状態を返す()
    {
        // Arrange
        var track = CreateTrack(TrackId.New(), @"C:\Music\Jazz\BlueNote.flac", "Blue Note", "Miles Trio", "Midnight");
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(true);
        audioService.SetupGet(a => a.IsPaused).Returns(false);
        audioService.SetupGet(a => a.CurrentTrack).Returns(track);
        audioService.Setup(a => a.Pause()).Returns(true);
        var dispatcher = new RecordingUiDispatcher();

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            dispatcher,
            fileExists: _ => true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_PAUSE_PLAYBACK));

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_PAUSED, response.PlaybackState);
        Assert.NotNull(response.Track);
        Assert.Equal(track.Id.Value, response.Track.Id);
        Assert.Equal(1, dispatcher.InvokeCount);
        audioService.Verify(a => a.Pause(), Times.Once);
    }

    /// <summary>
    /// pause_playback をすでに一時停止中に実行した場合、Pause() を再実行せず冪等に paused 状態を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_pause_playback既に一時停止中時_冪等にpaused状態を返す()
    {
        // Arrange
        var track = CreateTrack(TrackId.New(), @"C:\Music\Jazz\BlueNote.flac", "Blue Note", "Miles Trio", "Midnight");
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(false);
        audioService.SetupGet(a => a.IsPaused).Returns(true);
        audioService.SetupGet(a => a.CurrentTrack).Returns(track);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_PAUSE_PLAYBACK));

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_PAUSED, response.PlaybackState);
        Assert.NotNull(response.Track);
        audioService.Verify(a => a.Pause(), Times.Never);
    }

    /// <summary>
    /// pause_playback を停止中（トラック未ロード）に実行した場合、NOT_FOUND および NO_ACTIVE_TRACK を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_pause_playback停止中時_NOT_FOUNDとNO_ACTIVE_TRACKを返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(false);
        audioService.SetupGet(a => a.IsPaused).Returns(false);
        audioService.SetupGet(a => a.CurrentTrack).Returns((Track?)null);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_PAUSE_PLAYBACK));

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.NOT_FOUND, response.ErrorCode);
        Assert.Equal(AppIpcErrorReasons.NO_ACTIVE_TRACK, response.ErrorReason);
    }

    /// <summary>
    /// resume_playback を一時停止中に実行した場合、ResumeAsync を呼び出し playing 状態とトラック情報を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_resume_playback一時停止中時_ResumeAsyncを呼び出しplaying状態を返す()
    {
        // Arrange
        var track = CreateTrack(TrackId.New(), @"C:\Music\Jazz\BlueNote.flac", "Blue Note", "Miles Trio", "Midnight");
        var trackRepo = new Mock<ITrackRepository>();
        bool isPlaying = false;
        bool isPaused = true;
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(() => isPlaying);
        audioService.SetupGet(a => a.IsPaused).Returns(() => isPaused);
        audioService.SetupGet(a => a.CurrentTrack).Returns(track);
        audioService.Setup(a => a.ResumeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            isPlaying = true;
            isPaused = false;
            return true;
        });

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_RESUME_PLAYBACK));

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, response.PlaybackState);
        Assert.NotNull(response.Track);
        Assert.Equal(track.Id.Value, response.Track.Id);
        audioService.Verify(a => a.ResumeAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// resume_playback をすでに再生中に実行した場合、冪等に playing 状態を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_resume_playback既に再生中時_冪等にplaying状態を返す()
    {
        // Arrange
        var track = CreateTrack(TrackId.New(), @"C:\Music\Jazz\BlueNote.flac", "Blue Note", "Miles Trio", "Midnight");
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(true);
        audioService.SetupGet(a => a.IsPaused).Returns(false);
        audioService.SetupGet(a => a.CurrentTrack).Returns(track);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_RESUME_PLAYBACK));

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, response.PlaybackState);
        Assert.NotNull(response.Track);
        audioService.Verify(a => a.ResumeAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// resume_playback をトラック未選択かつキュー空で実行した場合、NOT_FOUND と NO_ACTIVE_TRACK を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_resume_playback対象トラック未存在時_NOT_FOUNDとNO_ACTIVE_TRACKを返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(false);
        audioService.SetupGet(a => a.IsPaused).Returns(false);
        audioService.SetupGet(a => a.CurrentTrack).Returns((Track?)null);
        audioService.SetupGet(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioService.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_RESUME_PLAYBACK));

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.NOT_FOUND, response.ErrorCode);
        Assert.Equal(AppIpcErrorReasons.NO_ACTIVE_TRACK, response.ErrorReason);
    }

    /// <summary>
    /// stop_playback を再生中に実行した場合に Stop() を呼び出し、すでに停止中に実行した場合は冪等に stopped / track null を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task HandleAsync_stop_playback_再生中停止と停止中冪等が正しく動作する(bool isPlaying, int expectedStopCalls)
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(isPlaying);
        audioService.SetupGet(a => a.IsPaused).Returns(false);
        audioService.SetupGet(a => a.CurrentTrack).Returns(
            isPlaying ? CreateTrack(TrackId.New(), @"C:\Music\Jazz\BlueNote.flac", "Blue Note", "Miles Trio", "Midnight") : null);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_STOP_PLAYBACK));

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_STOPPED, response.PlaybackState);
        Assert.Null(response.Track);
        audioService.Verify(a => a.Stop(false), Times.Exactly(expectedStopCalls));
    }

    /// <summary>
    /// next_track で次曲へ遷移成功した場合は playing と新トラック情報を返し、次曲がない場合は stopped と track null を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(NextTrackResult.Started)]
    [InlineData(NextTrackResult.DelegatedToPlaylistEnded)]
    [InlineData(NextTrackResult.StoppedAtEnd)]
    public async Task HandleAsync_next_track_次曲ありや自動遷移や次曲なしで期待される状態とトラック情報を返す(NextTrackResult nextResult)
    {
        // Arrange
        bool hasTrack = nextResult != NextTrackResult.StoppedAtEnd;
        var nextTrack = CreateTrack(TrackId.New(), @"C:\Music\Jazz\NextSong.flac", "Next Song", "Miles Trio", "Midnight");
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.Setup(a => a.NextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(nextResult);
        audioService.SetupGet(a => a.IsPlaying).Returns(nextResult == NextTrackResult.Started);
        audioService.SetupGet(a => a.IsPaused).Returns(false);
        audioService.SetupGet(a => a.CurrentTrack).Returns(hasTrack ? nextTrack : null);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_NEXT_TRACK));

        // Assert
        Assert.True(response.Ok);
        if (hasTrack)
        {
            Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, response.PlaybackState);
            Assert.NotNull(response.Track);
            Assert.Equal(nextTrack.Id.Value, response.Track.Id);
        }
        else
        {
            Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_STOPPED, response.PlaybackState);
            Assert.Null(response.Track);
        }
    }

    /// <summary>
    /// next_track で次曲の再生開始に失敗（NextTrackResult.Failed）した場合、stopped として握り潰さず INTERNAL_ERROR を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_next_track次曲再生開始失敗時_INTERNAL_ERRORを返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.Setup(a => a.NextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(NextTrackResult.Failed);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_NEXT_TRACK));

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.INTERNAL_ERROR, response.ErrorCode);
    }

    /// <summary>
    /// previous_track でトラック再生中は PreviousAsync を呼び出し結果を返し、トラック未選択時は NOT_FOUND と NO_ACTIVE_TRACK を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_previous_track_再生中戻りとトラック未選択エラーが正しく動作する()
    {
        // Arrange 1: 再生中
        var track = CreateTrack(TrackId.New(), @"C:\Music\Jazz\PrevSong.flac", "Prev Song", "Miles Trio", "Midnight");
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(track);
        audioService.SetupGet(a => a.IsPlaying).Returns(true);
        audioService.SetupGet(a => a.IsPaused).Returns(false);
        audioService.Setup(a => a.PreviousAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        // Act 1
        AppIpcResponse successResponse = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_PREVIOUS_TRACK));

        // Assert 1
        Assert.True(successResponse.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, successResponse.PlaybackState);
        Assert.NotNull(successResponse.Track);
        Assert.Equal(track.Id.Value, successResponse.Track.Id);

        // Arrange 2: トラック未選択
        audioService.SetupGet(a => a.CurrentTrack).Returns((Track?)null);

        // Act 2
        AppIpcResponse errorResponse = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_PREVIOUS_TRACK));

        // Assert 2
        Assert.False(errorResponse.Ok);
        Assert.Equal(AppIpcErrorCodes.NOT_FOUND, errorResponse.ErrorCode);
        Assert.Equal(AppIpcErrorReasons.NO_ACTIVE_TRACK, errorResponse.ErrorReason);
    }

    /// <summary>
    /// 基本再生制御の 5 コマンドで DeadlineUtc が超過している場合、いずれも OperationCanceledException を送出することを検証します。
    /// </summary>
    [Theory]
    [InlineData(AppIpcServer.COMMAND_PAUSE_PLAYBACK)]
    [InlineData(AppIpcServer.COMMAND_RESUME_PLAYBACK)]
    [InlineData(AppIpcServer.COMMAND_STOP_PLAYBACK)]
    [InlineData(AppIpcServer.COMMAND_NEXT_TRACK)]
    [InlineData(AppIpcServer.COMMAND_PREVIOUS_TRACK)]
    public async Task HandleAsync_基本再生制御コマンド期限超過時_OperationCanceledExceptionを送出する(string command)
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        DateTimeOffset now = new(2026, 11, 27, 12, 0, 5, TimeSpan.Zero);
        DateTimeOffset expiredDeadline = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true,
            utcNow: () => now);

        var request = new AppIpcRequest(command, DeadlineUtc: expiredDeadline);

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.HandleAsync(request));
        audioService.Verify(a => a.Pause(), Times.Never);
        audioService.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
        audioService.Verify(a => a.ResumeAsync(It.IsAny<CancellationToken>()), Times.Never);
        audioService.Verify(a => a.NextAsync(It.IsAny<CancellationToken>()), Times.Never);
        audioService.Verify(a => a.PreviousAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// get_playback_queue コマンドで再生中トラック・予約キュー・アルバム残り曲キューが IUiDispatcher 経由で順序通りに取得され、副作用が生じないことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_get_playback_queue再生中かつ両キュー存在時_UiDispatcher経由で順序保持スナップショットを返す()
    {
        // Arrange
        var currentTrack = CreateTrack(TrackId.New(), @"C:\Music\01.flac", "Current Song", "Artist A", "Album A", 1);
        var userTrack1 = CreateTrack(TrackId.New(), @"C:\Music\u1.flac", "User Queue 1", "Artist U1", "Album U1", 1);
        var userTrack2 = CreateTrack(TrackId.New(), @"C:\Music\u2.flac", "User Queue 2", "Artist U2", "Album U2", 2);
        var albumTrack1 = CreateTrack(TrackId.New(), @"C:\Music\a1.flac", "Album Queue 1", "Artist A", "Album A", 2);
        var albumTrack2 = CreateTrack(TrackId.New(), @"C:\Music\a2.flac", "Album Queue 2", "Artist A", "Album A", 3);

        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(currentTrack);
        audioService.SetupGet(a => a.UserQueue).Returns(new List<Track> { userTrack1, userTrack2 });
        audioService.SetupGet(a => a.AlbumQueue).Returns(new List<Track> { albumTrack1, albumTrack2 });

        var recordingDispatcher = new RecordingUiDispatcher();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: _ => true);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_GET_PLAYBACK_QUEUE);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(1, recordingDispatcher.InvokeCount);
        Assert.NotNull(response.Track);
        Assert.Equal(currentTrack.Id.Value, response.Track.Id);
        Assert.Equal(2, response.UserQueueCount);
        Assert.Equal(2, response.AlbumQueueCount);
        Assert.NotNull(response.UserQueue);
        Assert.NotNull(response.AlbumQueue);
        Assert.Equal(new[] { userTrack1.Id.Value, userTrack2.Id.Value }, response.UserQueue.Select(t => t.Id).ToArray());
        Assert.Equal(new[] { albumTrack1.Id.Value, albumTrack2.Id.Value }, response.AlbumQueue.Select(t => t.Id).ToArray());
        audioService.Verify(a => a.PlayTrack(It.IsAny<Track>()), Times.Never);
        audioService.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
        audioService.Verify(a => a.ClearUserQueue(), Times.Never);
    }

    /// <summary>
    /// get_playback_queue コマンドでキューが空かつ停止中の場合、エラーとせず空配列と総件数 0 の正常応答を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_get_playback_queueキュー空かつ停止中時_空配列とnullの正常応答を返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns((Track?)null);
        audioService.SetupGet(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioService.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_GET_PLAYBACK_QUEUE);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Null(response.Track);
        Assert.Equal(0, response.UserQueueCount);
        Assert.Equal(0, response.AlbumQueueCount);
        Assert.NotNull(response.UserQueue);
        Assert.NotNull(response.AlbumQueue);
        Assert.Empty(response.UserQueue);
        Assert.Empty(response.AlbumQueue);
    }

    /// <summary>
    /// get_playback_queue コマンドで limit を指定した場合、総件数は全件数を保持しつつ各キュー配列が上限件数へ切り詰められることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_get_playback_queueでlimit指定時_総件数を維持しつつ各キュー配列を上限件数に切り詰める()
    {
        // Arrange
        var userTracks = Enumerable.Range(1, 3)
            .Select(i => CreateTrack(TrackId.New(), $@"C:\Music\u{i}.flac", $"User {i}", "Artist", "Album", (uint)i))
            .ToList();
        var albumTracks = Enumerable.Range(1, 4)
            .Select(i => CreateTrack(TrackId.New(), $@"C:\Music\a{i}.flac", $"Album {i}", "Artist", "Album", (uint)i))
            .ToList();

        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.UserQueue).Returns(userTracks);
        audioService.SetupGet(a => a.AlbumQueue).Returns(albumTracks);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_GET_PLAYBACK_QUEUE, Limit: 2);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(3, response.UserQueueCount);
        Assert.Equal(4, response.AlbumQueueCount);
        Assert.NotNull(response.UserQueue);
        Assert.NotNull(response.AlbumQueue);
        Assert.Equal(new[] { "User 1", "User 2" }, response.UserQueue.Select(t => t.Title).ToArray());
        Assert.Equal(new[] { "Album 1", "Album 2" }, response.AlbumQueue.Select(t => t.Title).ToArray());
    }

    /// <summary>
    /// get_playback_queue コマンドで 1〜200 の範囲外の limit を指定した場合に INVALID_PARAMETER を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(201)]
    public async Task HandleAsync_get_playback_queueで範囲外limit指定時_INVALID_PARAMETERを返す(int invalidLimit)
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        var recordingDispatcher = new RecordingUiDispatcher();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: _ => true);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_GET_PLAYBACK_QUEUE, Limit: invalidLimit);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.INVALID_PARAMETER, response.ErrorCode);
        Assert.Equal(0, recordingDispatcher.InvokeCount);
    }

    /// <summary>
    /// get_playback_queue コマンドで DeadlineUtc が超過している場合に OperationCanceledException を送出することを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_get_playback_queue期限超過時_OperationCanceledExceptionを送出する()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        DateTimeOffset now = new(2026, 11, 27, 12, 0, 5, TimeSpan.Zero);
        DateTimeOffset expiredDeadline = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        var recordingDispatcher = new RecordingUiDispatcher();

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: _ => true,
            utcNow: () => now);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_GET_PLAYBACK_QUEUE, DeadlineUtc: expiredDeadline);

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.HandleAsync(request));
        Assert.Equal(0, recordingDispatcher.InvokeCount);
    }

    /// <summary>
    /// enqueue_tracks コマンドで trackIds（複数曲）と playNext: true を指定した場合、IUiDispatcher 経由で IAudioService.EnqueueTracks(tracks, true) が実行され成功応答を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_enqueue_tracks_trackIds指定でplayNextTrue時_UiDispatcher経由でEnqueueTracksを実行し成功応答を返す()
    {
        // Arrange
        var trackId1 = TrackId.New();
        var trackId2 = TrackId.New();
        var track1 = CreateTrack(trackId1, @"C:\Music\Jazz\Track1.flac", "Track 1", "Artist A", "Album A", trackNumber: 1);
        var track2 = CreateTrack(trackId2, @"C:\Music\Jazz\Track2.flac", "Track 2", "Artist A", "Album A", trackNumber: 2);

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo.Setup(r => r.GetByIdAsync(trackId1, It.IsAny<CancellationToken>())).ReturnsAsync(track1);
        trackRepo.Setup(r => r.GetByIdAsync(trackId2, It.IsAny<CancellationToken>())).ReturnsAsync(track2);

        var userQueue = new List<Track>();
        var albumQueue = new List<Track> { CreateTrack(TrackId.New(), @"C:\Music\Jazz\AlbumRemain.flac", "Remain", "Artist A", "Album A", trackNumber: 3) };

        IReadOnlyList<Track>? enqueuedTracks = null;
        bool? enqueuedPlayNext = null;
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.UserQueue).Returns(() => userQueue);
        audioService.SetupGet(a => a.AlbumQueue).Returns(() => albumQueue);
        audioService
            .Setup(a => a.EnqueueTracks(It.IsAny<IReadOnlyList<Track>>(), It.IsAny<bool>()))
            .Callback<IReadOnlyList<Track>, bool>((tracks, playNext) =>
            {
                enqueuedTracks = tracks;
                enqueuedPlayNext = playNext;
                userQueue.InsertRange(0, tracks);
            });

        var recordingDispatcher = new RecordingUiDispatcher();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: _ => true);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_ENQUEUE_TRACKS,
            TrackIds: [trackId1.Value.ToString("D"), trackId2.Value.ToString("D")],
            PlayNext: true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.QUEUE_POSITION_NEXT, response.Position);
        Assert.Equal(2, response.AddedCount);
        Assert.Equal(2, response.UserQueueCount);
        Assert.Equal(1, response.AlbumQueueCount);
        Assert.NotNull(response.AddedTracks);
        Assert.Equal(new[] { trackId1.Value, trackId2.Value }, response.AddedTracks.Select(t => t.Id).ToArray());
        Assert.Equal(1, recordingDispatcher.InvokeCount);
        Assert.True(enqueuedPlayNext);
        Assert.NotNull(enqueuedTracks);
        Assert.Equal(2, enqueuedTracks.Count);
    }

    /// <summary>
    /// enqueue_tracks コマンドで filePaths と playNext: false を指定した場合、メタデータ解決してキュー末尾に追加し成功応答を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_enqueue_tracks_filePaths指定でplayNextFalse時_メタデータ解決してキュー末尾に追加する()
    {
        // Arrange
        const string filePath = @"C:\Music\Rock\LastSong.flac";
        var extractedTrack = CreateTrack(TrackId.New(), filePath, "Last Song", "Rock Band", "Rock Album");

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetByPathAsync(It.IsAny<AudioPath>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Track?)null);

        var metadataExtractor = new Mock<IMetadataExtractor>();
        metadataExtractor
            .Setup(m => m.ExtractMetadataAsync(It.Is<AudioPath>(p => p.Value == filePath), It.IsAny<CancellationToken>()))
            .ReturnsAsync(extractedTrack);

        var userQueue = new List<Track>();
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.UserQueue).Returns(() => userQueue);
        audioService.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());
        audioService
            .Setup(a => a.EnqueueTracks(It.IsAny<IReadOnlyList<Track>>(), false))
            .Callback<IReadOnlyList<Track>, bool>((tracks, _) => userQueue.AddRange(tracks));

        var recordingDispatcher = new RecordingUiDispatcher();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object, metadataExtractor.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_ENQUEUE_TRACKS,
            FilePaths: [$"  {filePath}  "],
            PlayNext: false);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.QUEUE_POSITION_LAST, response.Position);
        Assert.Equal(1, response.AddedCount);
        Assert.Equal(1, response.UserQueueCount);
        Assert.Equal(0, response.AlbumQueueCount);
        Assert.NotNull(response.AddedTracks);
        Assert.Equal("Last Song", Assert.Single(response.AddedTracks).Title);
        Assert.Equal(1, recordingDispatcher.InvokeCount);
        audioService.Verify(a => a.EnqueueTracks(It.Is<IReadOnlyList<Track>>(t => t.Count == 1 && t[0] == extractedTrack), false), Times.Once);
    }

    /// <summary>
    /// enqueue_tracks コマンドで albumId を指定した場合、アルバム収録曲がトラック番号順に解決されて EnqueueTracks へ渡されることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_enqueue_tracks_albumId指定時_トラック番号順でキューに追加する()
    {
        // Arrange
        var albumId = AlbumId.New();
        var track2 = CreateTrack(TrackId.New(), @"C:\Music\Jazz\02.flac", "Second", "Miles Trio", "Midnight Sessions", trackNumber: 2, albumId: albumId);
        var track1 = CreateTrack(TrackId.New(), @"C:\Music\Jazz\01.flac", "First", "Miles Trio", "Midnight Sessions", trackNumber: 1, albumId: albumId);

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { track2, track1 });

        IReadOnlyList<Track>? enqueuedTracks = null;
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.UserQueue).Returns(() => enqueuedTracks ?? Array.Empty<Track>());
        audioService.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());
        audioService
            .Setup(a => a.EnqueueTracks(It.IsAny<IReadOnlyList<Track>>(), true))
            .Callback<IReadOnlyList<Track>, bool>((tracks, _) => enqueuedTracks = tracks);

        var recordingDispatcher = new RecordingUiDispatcher();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: _ => true);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_ENQUEUE_TRACKS,
            AlbumId: albumId.Value.ToString("D"),
            PlayNext: true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(PlaybackIpcCommandHandler.QUEUE_POSITION_NEXT, response.Position);
        Assert.Equal(2, response.AddedCount);
        Assert.NotNull(response.AddedTracks);
        Assert.Equal(new[] { "First", "Second" }, response.AddedTracks.Select(t => t.Title).ToArray());
        Assert.NotNull(enqueuedTracks);
        Assert.Equal(new[] { "First", "Second" }, enqueuedTracks.Select(t => t.Title).ToArray());
    }

    /// <summary>
    /// enqueue_tracks コマンドで trackIds・filePaths・albumId がすべて未指定の場合に INVALID_PARAMETER を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_enqueue_tracks_対象全未指定時_INVALID_PARAMETERを返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        var recordingDispatcher = new RecordingUiDispatcher();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: _ => true);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_ENQUEUE_TRACKS, PlayNext: false);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.INVALID_PARAMETER, response.ErrorCode);
        Assert.Equal(0, recordingDispatcher.InvokeCount);
    }

    /// <summary>
    /// enqueue_tracks コマンドで存在しない trackId を指定した場合に NOT_FOUND を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_enqueue_tracks_存在しないtrackId指定時_NOT_FOUNDを返す()
    {
        // Arrange
        var missingId = TrackId.New();
        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetByIdAsync(missingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Track?)null);

        var audioService = new Mock<IAudioService>();
        var recordingDispatcher = new RecordingUiDispatcher();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: _ => true);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_ENQUEUE_TRACKS,
            TrackIds: [missingId.Value.ToString("D")],
            PlayNext: false);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.NOT_FOUND, response.ErrorCode);
        Assert.Equal(0, recordingDispatcher.InvokeCount);
    }

    /// <summary>
    /// enqueue_tracks コマンドで対象トラックの音声ファイルがディスク上に存在しない場合に FILE_NOT_FOUND を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_enqueue_tracks_音声ファイル欠損時_FILE_NOT_FOUNDを返す()
    {
        // Arrange
        var trackId = TrackId.New();
        var track = CreateTrack(trackId, @"C:\Music\Missing\Gone.flac", "Gone", "Artist", "Album");

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo
            .Setup(r => r.GetByIdAsync(trackId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(track);

        var audioService = new Mock<IAudioService>();
        var recordingDispatcher = new RecordingUiDispatcher();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: _ => false);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_ENQUEUE_TRACKS,
            TrackIds: [trackId.Value.ToString("D")],
            PlayNext: true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.FILE_NOT_FOUND, response.ErrorCode);
        Assert.Equal(0, recordingDispatcher.InvokeCount);
    }

    /// <summary>
    /// enqueue_tracks コマンドで DeadlineUtc が超過している場合に OperationCanceledException を送出することを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_enqueue_tracks_期限超過時_OperationCanceledExceptionを送出する()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        DateTimeOffset now = new(2026, 11, 27, 12, 0, 5, TimeSpan.Zero);
        DateTimeOffset expiredDeadline = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        var recordingDispatcher = new RecordingUiDispatcher();

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: _ => true,
            utcNow: () => now);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_ENQUEUE_TRACKS,
            TrackIds: [Guid.NewGuid().ToString("D")],
            PlayNext: false,
            DeadlineUtc: expiredDeadline);

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.HandleAsync(request));
        Assert.Equal(0, recordingDispatcher.InvokeCount);
    }

    /// <summary>
    /// get_equalizer_state コマンドで EqualizerApplicationService が注入されている場合、IUiDispatcher 経由で現在のイコライザー状態を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_get_equalizer_state正常時_UiDispatcher経由で現在のイコライザー状態を返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        EqualizerApplicationService eqService = CreateEqualizerService();
        await eqService.SetEnabledAsync(false);
        await eqService.SetPreampAsync(-3.0f);
        await eqService.SetLimiterEnabledAsync(false);

        var recordingDispatcher = new RecordingUiDispatcher();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: _ => true,
            equalizerService: eqService);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_GET_EQUALIZER_STATE);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(1, recordingDispatcher.InvokeCount);
        Assert.Equal("Flat", response.EqualizerPresetName);
        Assert.False(response.IsEqualizerCustom);
        Assert.False(response.IsEqualizerEnabled);
        Assert.Equal(-3.0f, response.EqualizerPreampDb);
        Assert.False(response.IsEqualizerLimiterEnabled);
        Assert.NotNull(response.EqualizerBands);
        Assert.Equal(10, response.EqualizerBands.Count);
    }

    /// <summary>
    /// EqualizerApplicationService 未注入時にイコライザー系コマンドを受信した場合、UNSUPPORTED_COMMAND を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_EqualizerService未注入時_UNSUPPORTED_COMMANDを返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true);

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_GET_EQUALIZER_STATE));

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.UNSUPPORTED_COMMAND, response.ErrorCode);
    }

    /// <summary>
    /// apply_equalizer_preset コマンドで存在する組み込みプリセット名を大文字小文字無視で指定した場合、EqualizerApplicationService へ適用され最新状態を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_apply_equalizer_preset有効名指定時_プリセット適用し最新状態を返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        var audioEngine = new Mock<IAudioEngine>();
        EqualizerApplicationService eqService = CreateEqualizerService(audioEngine.Object);

        var recordingDispatcher = new RecordingUiDispatcher();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: _ => true,
            equalizerService: eqService);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_APPLY_EQUALIZER_PRESET, PresetName: "jazz");

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal("Jazz", response.EqualizerPresetName);
        Assert.False(response.IsEqualizerCustom);
        Assert.Equal(3.0f, response.EqualizerBands![0].GainDb);
        audioEngine.Verify(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()), Times.Once);
        audioService.Verify(a => a.Stop(It.IsAny<bool>()), Times.Never);
    }

    /// <summary>
    /// apply_equalizer_preset コマンドで存在しないプリセット名を指定した場合、NOT_FOUND を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_apply_equalizer_preset未存在名指定時_NOT_FOUNDを返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        EqualizerApplicationService eqService = CreateEqualizerService();

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true,
            equalizerService: eqService);

        var request = new AppIpcRequest(AppIpcServer.COMMAND_APPLY_EQUALIZER_PRESET, PresetName: "UnknownPreset");

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.NOT_FOUND, response.ErrorCode);
    }

    /// <summary>
    /// set_equalizer_bands コマンドで 10 バンドゲイン・有効状態・プリアンプ・リミッターを一括設定した場合、全パラメータが適用され最新状態を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_set_equalizer_bands全パラメータ指定時_全設定を適用し最新状態を返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        var audioEngine = new Mock<IAudioEngine>();
        EqualizerApplicationService eqService = CreateEqualizerService(audioEngine.Object);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true,
            equalizerService: eqService);

        float[] gains = [5.0f, 4.0f, 2.0f, 0.0f, 0.0f, -1.0f, -2.0f, -3.0f, -4.0f, -5.0f];
        var request = new AppIpcRequest(
            AppIpcServer.COMMAND_SET_EQUALIZER_BANDS,
            BandGains: gains,
            IsEqualizerEnabled: true,
            PreampDb: -4.0f,
            IsLimiterEnabled: false);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal("Custom", response.EqualizerPresetName);
        Assert.True(response.IsEqualizerCustom);
        Assert.True(response.IsEqualizerEnabled);
        Assert.Equal(-4.0f, response.EqualizerPreampDb);
        Assert.False(response.IsEqualizerLimiterEnabled);
        Assert.Equal(5.0f, response.EqualizerBands![0].GainDb);
        Assert.Equal(-5.0f, response.EqualizerBands[9].GainDb);
    }

    /// <summary>
    /// set_equalizer_bands コマンドで単一バンド（bandIndex + bandGainDb）を指定した場合、他バンドを維持しつつ対象バンドのみ更新されることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_set_equalizer_bands単一バンド指定時_他バンドを維持し指定バンドのみ更新する()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        EqualizerApplicationService eqService = CreateEqualizerService();
        IReadOnlyList<EqualizerPreset> presets = await eqService.GetPresetsAsync();
        await eqService.ApplyPresetAsync(presets.First(p => p.Name == "Rock"));

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            ImmediateUiDispatcher.Instance,
            fileExists: _ => true,
            equalizerService: eqService);

        var request = new AppIpcRequest(
            AppIpcServer.COMMAND_SET_EQUALIZER_BANDS,
            BandIndex: 3,
            BandGainDb: 6.5f);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(4.0f, response.EqualizerBands![0].GainDb);
        Assert.Equal(6.5f, response.EqualizerBands[3].GainDb);
        Assert.Equal(4.5f, response.EqualizerBands[9].GainDb);
    }

    /// <summary>
    /// set_equalizer_bands コマンドで DeadlineUtc が超過している場合に OperationCanceledException を送出することを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_set_equalizer_bands期限超過時_OperationCanceledExceptionを送出する()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var audioService = new Mock<IAudioService>();
        EqualizerApplicationService eqService = CreateEqualizerService();
        DateTimeOffset now = new(2026, 11, 27, 12, 0, 5, TimeSpan.Zero);
        DateTimeOffset expiredDeadline = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        var recordingDispatcher = new RecordingUiDispatcher();

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            CreateLibraryService(trackRepo.Object),
            audioService.Object,
            recordingDispatcher,
            fileExists: _ => true,
            utcNow: () => now,
            equalizerService: eqService);

        var request = new AppIpcRequest(
            AppIpcServer.COMMAND_SET_EQUALIZER_BANDS,
            IsEqualizerEnabled: false,
            DeadlineUtc: expiredDeadline);

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.HandleAsync(request));
        Assert.Equal(0, recordingDispatcher.InvokeCount);
    }

    /// <summary>
    /// get_playback_state でミュート中の場合、IsMuted が true で返却されることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_GetPlaybackStateでミュート中時_IsMutedがTrueで返却される()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(false);
        audioService.SetupGet(a => a.IsPaused).Returns(false);
        audioService.SetupGet(a => a.Volume).Returns(0.0f);
        audioService.SetupGet(a => a.IsMuted).Returns(true);
        audioService.SetupGet(a => a.UserQueue).Returns(Array.Empty<Track>());
        audioService.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            ImmediateUiDispatcher.Instance);

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_GET_PLAYBACK_STATE));

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(true, response.IsMuted);
        Assert.Equal(0.0, response.Volume);
    }

    /// <summary>
    /// set_volume で絶対値指定および相対値指定（クランプ含む）を実行した際、実 AudioService へ反映されミュート中なら解除されることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_SetVolumeで絶対値および相対値指定時_クランプとミュート解除が正しく反映される()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        using var audioService = new AudioEffector.Infrastructure.Audio.AudioService();
        audioService.Volume = 0.6f;
        audioService.SetMuted(true);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService,
            ImmediateUiDispatcher.Instance);

        // Act 1: ミュート中に絶対値 0.35 を指定 → ミュート解除される
        AppIpcResponse res1 = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_SET_VOLUME, Volume: 0.35f));

        // Assert 1
        Assert.True(res1.Ok);
        Assert.Equal(0.35, res1.Volume!.Value, 3);
        Assert.Equal(0.0, res1.PreviousVolume!.Value, 3);
        Assert.False(res1.IsMuted!.Value);
        Assert.False(audioService.IsMuted);

        // Act 2: 相対値 +0.9 → 上限 1.0 にクランプ
        AppIpcResponse res2 = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_SET_VOLUME, VolumeDelta: 0.9f));

        // Assert 2
        Assert.True(res2.Ok);
        Assert.Equal(1.0, res2.Volume!.Value, 3);
        Assert.Equal(0.35, res2.PreviousVolume!.Value, 3);

        // Act 3: 相対値 -1.0 → 下限 0.0 にクランプ
        AppIpcResponse res3 = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_SET_VOLUME, VolumeDelta: -1.0f));

        // Assert 3
        Assert.True(res3.Ok);
        Assert.Equal(0.0, res3.Volume!.Value, 3);
        Assert.Equal(1.0, res3.PreviousVolume!.Value, 3);
    }

    /// <summary>
    /// set_volume でパラメータ未指定・両方同時指定・範囲外指定の場合に INVALID_PARAMETER を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(null, null)]
    [InlineData(0.5f, 0.1f)]
    [InlineData(-0.1f, null)]
    [InlineData(1.1f, null)]
    [InlineData(null, -1.1f)]
    [InlineData(null, 1.1f)]
    public async Task HandleAsync_SetVolumeで不正パラメータ時_INVALID_PARAMETERを返す(float? volume, float? delta)
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        var audioService = new Mock<IAudioService>();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            ImmediateUiDispatcher.Instance);

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(
            AppIpcServer.COMMAND_SET_VOLUME,
            Volume: volume,
            VolumeDelta: delta));

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.INVALID_PARAMETER, response.ErrorCode);
    }

    /// <summary>
    /// toggle_mute で省略時トグル・明示指定時の冪等設定・解除時のミュート前音量復元が正しく動作することを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_ToggleMute実行時_トグル冪等設定と音量復元が正しく動作する()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        using var audioService = new AudioEffector.Infrastructure.Audio.AudioService();
        audioService.Volume = 0.72f;

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService,
            ImmediateUiDispatcher.Instance);

        // Act 1: 省略時トグル（false → true）
        AppIpcResponse res1 = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_TOGGLE_MUTE));
        Assert.True(res1.Ok);
        Assert.True(res1.IsMuted!.Value);
        Assert.Equal(0.0, res1.Volume!.Value, 3);
        Assert.Equal(0.72, res1.PreviousVolume!.Value, 3);

        // Act 2: 明示的に muted: true（冪等）
        AppIpcResponse res2 = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_TOGGLE_MUTE, Muted: true));
        Assert.True(res2.Ok);
        Assert.True(res2.IsMuted!.Value);
        Assert.Equal(0.0, res2.Volume!.Value, 3);

        // Act 3: 明示的に muted: false（0.72 に復元）
        AppIpcResponse res3 = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_TOGGLE_MUTE, Muted: false));
        Assert.True(res3.Ok);
        Assert.False(res3.IsMuted!.Value);
        Assert.Equal(0.72, res3.Volume!.Value, 3);
        Assert.Equal(0.0, res3.PreviousVolume!.Value, 3);
    }

    /// <summary>
    /// seek_playback で秒数・割合・相対オフセット指定がそれぞれ 0〜総再生時間へクランプされて SeekTo が呼ばれることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_SeekPlaybackで秒数割合オフセット指定時_クランプされてSeekToが呼ばれる()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        Track activeTrack = CreateTrack(TrackId.New(), @"C:\Music\seek.flac", "Seek Song", "Artist", "Album");
        double? lastSeekedPercentage = null;
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(true);
        audioService.SetupGet(a => a.IsPaused).Returns(false);
        audioService.SetupGet(a => a.CurrentTrack).Returns(activeTrack);
        audioService.SetupGet(a => a.TotalTime).Returns(TimeSpan.FromSeconds(200));
        audioService.SetupGet(a => a.CurrentTime).Returns(TimeSpan.FromSeconds(50));
        audioService.Setup(a => a.SeekTo(It.IsAny<double>())).Callback<double>(p => lastSeekedPercentage = p);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            ImmediateUiDispatcher.Instance);

        // Act 1: positionSeconds = 80（40%）
        AppIpcResponse res1 = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_SEEK_PLAYBACK, PositionSeconds: 80.0));
        Assert.True(res1.Ok);
        Assert.Equal(80.0, res1.PositionSeconds!.Value, 3);
        Assert.Equal("01:20", res1.PositionString);
        Assert.Equal(0.4, res1.Percentage!.Value, 4);
        Assert.Equal(0.4, lastSeekedPercentage!.Value, 4);
        Assert.Equal(PlaybackIpcCommandHandler.PLAYBACK_STATE_PLAYING, res1.PlaybackState);

        // Act 2: percentage = 0.75（150 秒）
        AppIpcResponse res2 = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_SEEK_PLAYBACK, Percentage: 0.75));
        Assert.True(res2.Ok);
        Assert.Equal(150.0, res2.PositionSeconds!.Value, 3);
        Assert.Equal("02:30", res2.PositionString);
        Assert.Equal(0.75, lastSeekedPercentage!.Value, 4);

        // Act 3: offsetSeconds = -100（現在 50 秒 - 100 → 0 秒にクランプ）
        AppIpcResponse res3 = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_SEEK_PLAYBACK, OffsetSeconds: -100.0));
        Assert.True(res3.Ok);
        Assert.Equal(0.0, res3.PositionSeconds!.Value, 3);
        Assert.Equal("00:00", res3.PositionString);
        Assert.Equal(0.0, lastSeekedPercentage!.Value, 4);

        // Act 4: positionSeconds = 999（200 秒にクランプ）
        AppIpcResponse res4 = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_SEEK_PLAYBACK, PositionSeconds: 999.0));
        Assert.True(res4.Ok);
        Assert.Equal(200.0, res4.PositionSeconds!.Value, 3);
        Assert.Equal(1.0, lastSeekedPercentage!.Value, 4);
    }

    /// <summary>
    /// seek_playback で停止中（アクティブトラックなし）の場合に NOT_FOUND と NO_ACTIVE_TRACK を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_SeekPlaybackで停止中時_NOT_FOUNDとNO_ACTIVE_TRACKを返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(false);
        audioService.SetupGet(a => a.IsPaused).Returns(false);
        audioService.SetupGet(a => a.CurrentTrack).Returns((Track?)null);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            ImmediateUiDispatcher.Instance);

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(AppIpcServer.COMMAND_SEEK_PLAYBACK, PositionSeconds: 30.0));

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.NOT_FOUND, response.ErrorCode);
        Assert.Equal(AppIpcErrorReasons.NO_ACTIVE_TRACK, response.ErrorReason);
        audioService.Verify(a => a.SeekTo(It.IsAny<double>()), Times.Never);
    }

    /// <summary>
    /// seek_playback で不正なパラメータ指定時に INVALID_PARAMETER を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(null, null, null)]
    [InlineData(10.0, 0.5, null)]
    [InlineData(-1.0, null, null)]
    [InlineData(null, -0.1, null)]
    [InlineData(null, 1.1, null)]
    public async Task HandleAsync_SeekPlaybackで不正パラメータ時_INVALID_PARAMETERを返す(
        double? positionSeconds,
        double? percentage,
        double? offsetSeconds)
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        var audioService = new Mock<IAudioService>();
        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            ImmediateUiDispatcher.Instance);

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(
            AppIpcServer.COMMAND_SEEK_PLAYBACK,
            PositionSeconds: positionSeconds,
            Percentage: percentage,
            OffsetSeconds: offsetSeconds));

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.INVALID_PARAMETER, response.ErrorCode);
    }

    /// <summary>
    /// set_volume / toggle_mute / seek_playback で DeadlineUtc 超過時に OperationCanceledException をスローし UI ディスパッチャを呼ばないことを検証します。
    /// </summary>
    [Theory]
    [InlineData(AppIpcServer.COMMAND_SET_VOLUME)]
    [InlineData(AppIpcServer.COMMAND_TOGGLE_MUTE)]
    [InlineData(AppIpcServer.COMMAND_SEEK_PLAYBACK)]
    public async Task HandleAsync_音量ミュートシークでDeadlineUtc超過時_OperationCanceledExceptionをスローする(string command)
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        var audioService = new Mock<IAudioService>();
        var recordingDispatcher = new RecordingUiDispatcher();
        DateTimeOffset now = new(2026, 4, 15, 12, 0, 0, TimeSpan.Zero);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            recordingDispatcher,
            _ => true,
            () => now);

        AppIpcRequest request = command switch
        {
            AppIpcServer.COMMAND_SET_VOLUME => new AppIpcRequest(command, DeadlineUtc: now.AddSeconds(-1), Volume: 0.5f),
            AppIpcServer.COMMAND_TOGGLE_MUTE => new AppIpcRequest(command, DeadlineUtc: now.AddSeconds(-1), Muted: true),
            _ => new AppIpcRequest(command, DeadlineUtc: now.AddSeconds(-1), PositionSeconds: 10.0),
        };

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.HandleAsync(request));
        Assert.Equal(0, recordingDispatcher.InvokeCount);
    }

    /// <summary>
    /// set_favorite（現在トラック対象）で再生中トラックをお気に入り登録→冪等再登録→解除した際、永続化・UI スレッド同期・changed フラグが正しく動作することを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_set_favorite_現在トラック対象_登録と冪等再登録と解除がUI同期される()
    {
        // Arrange
        var track = CreateTrack(TrackId.New(), @"C:\Music\Jazz\Current.flac", "Current Song", "Miles Trio", "Midnight Sessions");
        bool storedFavorite = false;
        var favRepo = new Mock<IFavoriteRepository>();
        favRepo.Setup(r => r.ContainsAsync(track.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => storedFavorite);
        favRepo.Setup(r => r.AddAsync(track.Id, It.IsAny<CancellationToken>()))
            .Callback(() => storedFavorite = true)
            .Returns(Task.CompletedTask);
        favRepo.Setup(r => r.RemoveAsync(track.Id, It.IsAny<CancellationToken>()))
            .Callback(() => storedFavorite = false)
            .Returns(Task.CompletedTask);

        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = new LibraryApplicationService(
            trackRepo.Object,
            favRepo.Object,
            new Mock<IMetadataExtractor>().Object,
            new Mock<IEventBus>().Object);

        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(true);
        audioService.SetupGet(a => a.CurrentTrack).Returns(track);

        var recordingDispatcher = new RecordingUiDispatcher();
        var syncedHistory = new List<(Track Track, bool IsFavorite)>();

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            recordingDispatcher,
            onFavoriteSynced: (t, fav) => syncedHistory.Add((t, fav)));

        // Act
        AppIpcResponse addRes = await sut.HandleAsync(new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SET_FAVORITE,
            IsFavorite: true,
            TargetCurrentTrack: true));
        AppIpcResponse idemRes = await sut.HandleAsync(new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SET_FAVORITE,
            IsFavorite: true,
            TargetCurrentTrack: true));
        AppIpcResponse removeRes = await sut.HandleAsync(new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SET_FAVORITE,
            IsFavorite: false,
            TargetCurrentTrack: true));

        // Assert
        Assert.True(addRes.Ok);
        Assert.True(addRes.IsFavorite);
        Assert.True(addRes.Changed);
        Assert.Equal(track.Id.Value, addRes.Track!.Id);

        Assert.True(idemRes.Ok);
        Assert.True(idemRes.IsFavorite);
        Assert.False(idemRes.Changed);

        Assert.True(removeRes.Ok);
        Assert.False(removeRes.IsFavorite);
        Assert.True(removeRes.Changed);
        Assert.False(track.IsFavorite);

        Assert.True(recordingDispatcher.InvokeCount >= 6);
        Assert.Equal(3, syncedHistory.Count);
        favRepo.Verify(r => r.AddAsync(track.Id, It.IsAny<CancellationToken>()), Times.Once);
        favRepo.Verify(r => r.RemoveAsync(track.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// set_favorite（現在トラック対象）で一時停止中のトラックもお気に入り設定できることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_set_favorite_一時停止中トラック対象_お気に入り登録が成功する()
    {
        // Arrange
        var track = CreateTrack(TrackId.New(), @"C:\Music\Jazz\Paused.flac", "Paused Song", "Artist", "Album");
        var favRepo = new Mock<IFavoriteRepository>();
        favRepo.Setup(r => r.ContainsAsync(track.Id, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        favRepo.Setup(r => r.AddAsync(track.Id, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = new LibraryApplicationService(
            trackRepo.Object,
            favRepo.Object,
            new Mock<IMetadataExtractor>().Object,
            new Mock<IEventBus>().Object);

        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(false);
        audioService.SetupGet(a => a.IsPaused).Returns(true);
        audioService.SetupGet(a => a.CurrentTrack).Returns(track);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            new RecordingUiDispatcher());

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SET_FAVORITE,
            IsFavorite: true,
            TargetCurrentTrack: true));

        // Assert
        Assert.True(response.Ok);
        Assert.True(response.IsFavorite);
        Assert.True(response.Changed);
        Assert.True(track.IsFavorite);
    }

    /// <summary>
    /// set_favorite（現在トラック対象）で完全停止中の場合、NOT_FOUND（NO_ACTIVE_TRACK）エラーを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_set_favorite_完全停止中_NO_ACTIVE_TRACKエラーを返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.IsPlaying).Returns(false);
        audioService.SetupGet(a => a.IsPaused).Returns(false);
        audioService.SetupGet(a => a.CurrentTrack).Returns((Track?)null);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            new RecordingUiDispatcher());

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SET_FAVORITE,
            IsFavorite: true,
            TargetCurrentTrack: true));

        // Assert
        Assert.False(response.Ok);
        Assert.Equal(AppIpcErrorCodes.NOT_FOUND, response.ErrorCode);
        Assert.Equal(AppIpcErrorReasons.NO_ACTIVE_TRACK, response.ErrorReason);
    }

    /// <summary>
    /// set_favorite（trackId 指定）で登録した際、再生中トラックおよびキュー内の別インスタンスにも IsFavorite がリアルタイム同期されることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_set_favorite_trackId指定時_再生中とキュー内の同一トラックへIsFavoriteを同期する()
    {
        // Arrange
        var sharedId = TrackId.New();
        const string filePath = @"C:\Music\Jazz\Shared.flac";
        var repoTrack = CreateTrack(sharedId, filePath, "Shared Song", "Artist", "Album");
        var currentTrackInstance = CreateTrack(sharedId, filePath, "Shared Song", "Artist", "Album");
        var queuedTrackInstance = CreateTrack(sharedId, filePath, "Shared Song", "Artist", "Album");

        var trackRepo = new Mock<ITrackRepository>();
        trackRepo.Setup(r => r.GetByIdAsync(sharedId, It.IsAny<CancellationToken>())).ReturnsAsync(repoTrack);

        var favRepo = new Mock<IFavoriteRepository>();
        favRepo.Setup(r => r.ContainsAsync(repoTrack.Id, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        favRepo.Setup(r => r.AddAsync(repoTrack.Id, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var libraryService = new LibraryApplicationService(
            trackRepo.Object,
            favRepo.Object,
            new Mock<IMetadataExtractor>().Object,
            new Mock<IEventBus>().Object);

        var audioService = new Mock<IAudioService>();
        audioService.SetupGet(a => a.CurrentTrack).Returns(currentTrackInstance);
        audioService.SetupGet(a => a.UserQueue).Returns(new[] { queuedTrackInstance });
        audioService.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            new RecordingUiDispatcher());

        // Act
        AppIpcResponse response = await sut.HandleAsync(new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SET_FAVORITE,
            TrackId: sharedId.Value.ToString("D"),
            IsFavorite: true,
            TargetCurrentTrack: false));

        // Assert
        Assert.True(response.Ok);
        Assert.True(response.IsFavorite);
        Assert.True(response.Changed);
        Assert.True(repoTrack.IsFavorite);
        Assert.True(currentTrackInstance.IsFavorite);
        Assert.True(queuedTrackInstance.IsFavorite);
    }

    /// <summary>
    /// set_favorite で DeadlineUtc 超過時に OperationCanceledException をスローし UI ディスパッチャを呼ばないことを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_set_favorite_DeadlineUtc超過時_OperationCanceledExceptionをスローする()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        var audioService = new Mock<IAudioService>();
        var recordingDispatcher = new RecordingUiDispatcher();
        DateTimeOffset now = new(2026, 4, 15, 12, 0, 0, TimeSpan.Zero);

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            recordingDispatcher,
            _ => true,
            () => now);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SET_FAVORITE,
            DeadlineUtc: now.AddSeconds(-1),
            IsFavorite: true,
            TargetCurrentTrack: true);

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.HandleAsync(request));
        Assert.Equal(0, recordingDispatcher.InvokeCount);
    }

    /// <summary>
    /// sync_playlists コマンド受領時に UI スレッドディスパッチャー経由で onPlaylistsSynced コールバックが実行され、成功応答が返ることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_SyncPlaylists_UIスレッドでコールバックを実行し成功応答を返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        var audioService = new Mock<IAudioService>();
        var recordingDispatcher = new RecordingUiDispatcher();
        int syncCount = 0;

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            recordingDispatcher,
            onPlaylistsSynced: () => syncCount++);

        var request = new AppIpcRequest(Command: AppIpcServer.COMMAND_SYNC_PLAYLISTS);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(1, recordingDispatcher.InvokeCount);
        Assert.Equal(1, syncCount);
    }

    /// <summary>
    /// sync_playlists コマンドで要求期限を超過している場合、コールバックを呼ばずに OperationCanceledException をスローすることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_SyncPlaylists_要求期限超過時はコールバックを呼ばずOperationCanceledExceptionをスローする()
    {
        // Arrange
        DateTimeOffset now = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        var audioService = new Mock<IAudioService>();
        var recordingDispatcher = new RecordingUiDispatcher();
        int syncCount = 0;

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            recordingDispatcher,
            _ => true,
            () => now,
            onPlaylistsSynced: () => syncCount++);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SYNC_PLAYLISTS,
            DeadlineUtc: now.AddSeconds(-1));

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.HandleAsync(request));
        Assert.Equal(0, recordingDispatcher.InvokeCount);
        Assert.Equal(0, syncCount);
    }

    /// <summary>
    /// sync_equalizer_presets コマンド受領時に UI スレッドディスパッチャー経由で onEqualizerPresetsSynced コールバックが実行され、成功応答が返ることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_SyncEqualizerPresets_UIスレッドでコールバックを実行し成功応答を返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        var audioService = new Mock<IAudioService>();
        var recordingDispatcher = new RecordingUiDispatcher();
        int syncCount = 0;

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            recordingDispatcher,
            onEqualizerPresetsSynced: () => syncCount++);

        var request = new AppIpcRequest(Command: AppIpcServer.COMMAND_SYNC_EQUALIZER_PRESETS);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(1, recordingDispatcher.InvokeCount);
        Assert.Equal(1, syncCount);
    }

    /// <summary>
    /// sync_equalizer_presets コマンドで要求期限を超過している場合、コールバックを呼ばずに OperationCanceledException をスローすることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_SyncEqualizerPresets_要求期限超過時はコールバックを呼ばずOperationCanceledExceptionをスローする()
    {
        // Arrange
        DateTimeOffset now = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        var audioService = new Mock<IAudioService>();
        var recordingDispatcher = new RecordingUiDispatcher();
        int syncCount = 0;

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            recordingDispatcher,
            _ => true,
            () => now,
            onEqualizerPresetsSynced: () => syncCount++);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SYNC_EQUALIZER_PRESETS,
            DeadlineUtc: now.AddSeconds(-1));

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.HandleAsync(request));
        Assert.Equal(0, recordingDispatcher.InvokeCount);
        Assert.Equal(0, syncCount);
    }

    /// <summary>
    /// sync_smart_tags コマンド受領時に UI スレッドディスパッチャー経由で onSmartTagsSynced コールバックが実行され、成功応答が返ることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_SyncSmartTags_UIスレッドでコールバックを実行し成功応答を返す()
    {
        // Arrange
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        var audioService = new Mock<IAudioService>();
        var recordingDispatcher = new RecordingUiDispatcher();
        int syncCount = 0;

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            recordingDispatcher,
            onSmartTagsSynced: () => syncCount++);

        var request = new AppIpcRequest(Command: AppIpcServer.COMMAND_SYNC_SMART_TAGS);

        // Act
        AppIpcResponse response = await sut.HandleAsync(request);

        // Assert
        Assert.True(response.Ok);
        Assert.Equal(1, recordingDispatcher.InvokeCount);
        Assert.Equal(1, syncCount);
    }

    /// <summary>
    /// sync_smart_tags コマンドで要求期限を超過している場合、コールバックを呼ばずに OperationCanceledException をスローすることを検証します。
    /// </summary>
    [Fact]
    public async Task HandleAsync_SyncSmartTags_要求期限超過時はコールバックを呼ばずOperationCanceledExceptionをスローする()
    {
        // Arrange
        DateTimeOffset now = new(2026, 4, 1, 12, 0, 0, TimeSpan.Zero);
        var trackRepo = new Mock<ITrackRepository>();
        var libraryService = CreateLibraryService(trackRepo.Object);
        var audioService = new Mock<IAudioService>();
        var recordingDispatcher = new RecordingUiDispatcher();
        int syncCount = 0;

        var sut = new PlaybackIpcCommandHandler(
            trackRepo.Object,
            libraryService,
            audioService.Object,
            recordingDispatcher,
            _ => true,
            () => now,
            onSmartTagsSynced: () => syncCount++);

        var request = new AppIpcRequest(
            Command: AppIpcServer.COMMAND_SYNC_SMART_TAGS,
            DeadlineUtc: now.AddSeconds(-1));

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.HandleAsync(request));
        Assert.Equal(0, recordingDispatcher.InvokeCount);
        Assert.Equal(0, syncCount);
    }

    private static EqualizerApplicationService CreateEqualizerService(IAudioEngine? audioEngine = null)
    {
        IAudioEngine engine = audioEngine ?? new Mock<IAudioEngine>().Object;
        var settingsRepo = new Mock<ISettingsRepository>();
        var eventBus = new Mock<IEventBus>();
        return new EqualizerApplicationService(engine, settingsRepo.Object, eventBus.Object);
    }

    private static LibraryApplicationService CreateLibraryService(
        ITrackRepository trackRepository,
        IMetadataExtractor? metadataExtractor = null)
    {
        var favoriteRepo = new Mock<IFavoriteRepository>();
        var extractor = metadataExtractor ?? new Mock<IMetadataExtractor>().Object;
        var eventBus = new Mock<IEventBus>();
        return new LibraryApplicationService(trackRepository, favoriteRepo.Object, extractor, eventBus.Object);
    }

    private static Track CreateTrack(
        TrackId id,
        string filePath,
        string title,
        string artist,
        string album,
        uint trackNumber = 1,
        AlbumId? albumId = null)
    {
        return new Track(
            id: id,
            filePath: AudioPath.Create(filePath),
            title: title,
            artist: artist,
            album: album,
            duration: TimeSpan.FromSeconds(225.5),
            year: 2024,
            trackNumber: trackNumber,
            bitrate: 1411,
            sampleRate: 96000,
            bitsPerSample: 24,
            format: "FLAC",
            genre: "Jazz",
            albumId: albumId);
    }

    private sealed class RecordingUiDispatcher : IUiDispatcher
    {
        public int InvokeCount { get; private set; }

        public void Invoke(Action action)
        {
            InvokeCount++;
            action();
        }

        public void BeginInvoke(Action action)
        {
            action();
        }
    }
}
