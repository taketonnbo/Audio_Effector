using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Ipc;
using AudioEffector.Infrastructure.Repository;
using AudioEffector.McpServer.Dtos;
using AudioEffector.McpServer.Gateways;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AudioEffector.McpServer.Tests.Integration;

/// <summary>
/// 実 Named Pipe 上で <see cref="IpcPlaybackControlGateway"/>・<see cref="AppIpcServer"/>・
/// <see cref="PlaybackIpcCommandHandler"/> を直結し、再生状態取得・音量変更・シーク・一時停止／再開・
/// 異常リクエスト時の構造化エラー応答までを往復検証する結合テスト（IT-IPC-006）。
/// </summary>
[Trait("Category", "Integration")]
public sealed class NamedPipeIpcRoundTripIntegrationTests : IDisposable
{
    private static readonly TimeSpan ReadinessTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(25);

    private readonly string _tempDirectory;

    public NamedPipeIpcRoundTripIntegrationTests()
    {
        _tempDirectory = Path.Combine(
            Path.GetTempPath(),
            $"AudioEffector_IT_IPC_006_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDirectory);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }
        catch
        {
            // 一時ディレクトリ削除エラーは無視
        }
    }

    /// <summary>
    /// 実 Named Pipe 経由でステータス取得・音量変更・シーク・一時停止・再開・異常音量拒否までの一連コマンドが
    /// 正確に往復処理されることを検証します。
    /// </summary>
    [Fact]
    public async Task NamedPipe往復結合_再生状態取得と音量変更およびシークと不正入力拒否_期待通りの応答を返す()
    {
        // Arrange
        string pipeName = $"AudioEffector.Ipc.RoundTrip.{Guid.NewGuid():N}";
        var dataDirectoryProvider = new DataDirectoryProvider(_tempDirectory);
        var fileLockHelper = new JsonFileLockHelper();
        using var trackRepository = new JsonTrackRepository(dataDirectoryProvider, fileLockHelper);

        var sampleTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\RoundTrip.flac"),
            title: "RoundTripTrack",
            artist: "IpcArtist",
            album: "IpcAlbum",
            duration: TimeSpan.FromSeconds(240),
            year: 2026,
            trackNumber: 1,
            bitrate: 1000,
            sampleRate: 48000,
            bitsPerSample: 24,
            format: "FLAC",
            genre: "Electronic",
            isFavorite: false,
            isLossless: true,
            isHiRes: true);
        await trackRepository.SaveAsync(sampleTrack);

        float currentVolume = 0.5f;
        bool isPlaying = true;
        bool isPaused = false;
        TimeSpan currentPosition = TimeSpan.FromSeconds(30);

        var audioMock = new Mock<IAudioService>();
        audioMock.SetupGet(a => a.CurrentTrack).Returns(() => sampleTrack);
        audioMock.SetupGet(a => a.IsPlaying).Returns(() => isPlaying);
        audioMock.SetupGet(a => a.IsPaused).Returns(() => isPaused);
        audioMock.SetupGet(a => a.TotalTime).Returns(sampleTrack.Duration);
        audioMock.SetupGet(a => a.CurrentTime).Returns(() => currentPosition);
        audioMock.SetupGet(a => a.Volume).Returns(() => currentVolume);
        audioMock.SetupSet(a => a.Volume = It.IsAny<float>()).Callback<float>(v => currentVolume = v);
        audioMock.Setup(a => a.Pause()).Returns(() =>
        {
            isPlaying = false;
            isPaused = true;
            return true;
        });
        audioMock.Setup(a => a.ResumeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            isPlaying = true;
            isPaused = false;
            return true;
        });
        audioMock.Setup(a => a.SeekTo(It.IsAny<double>())).Callback<double>(pct =>
        {
            currentPosition = TimeSpan.FromSeconds(sampleTrack.Duration.TotalSeconds * pct);
        });

        using var favoriteRepository = new JsonFavoriteRepository(dataDirectoryProvider, fileLockHelper);
        var metadataMock = new Mock<IMetadataExtractor>();
        var eventBus = new InMemoryEventBus();
        var libraryService = new LibraryApplicationService(
            trackRepository,
            favoriteRepository,
            metadataMock.Object,
            eventBus);
        var uiDispatcher = new ImmediateUiDispatcher();
        var handler = new PlaybackIpcCommandHandler(
            trackRepository,
            libraryService,
            audioMock.Object,
            uiDispatcher);

        using var server = new AppIpcServer(pipeName, handler);
        server.Start();

        bool serverReady = await WaitForReadinessAsync(pipeName, ReadinessTimeout);
        Assert.True(serverReady, "テスト用 AppIpcServer の Named Pipe 待受開始がタイムアウトしました。");

        // CI 並列高負荷・カバレッジ計装下での Named Pipe 再接続遅延を吸収するため、connectTimeout に余裕を持たせる
        var sut = new IpcPlaybackControlGateway(
            pipeName,
            commandTimeout: TimeSpan.FromSeconds(15),
            connectTimeout: TimeSpan.FromSeconds(10),
            logger: NullLogger<IpcPlaybackControlGateway>.Instance);

        // Act
        PlaybackControlResult<PlaybackStateResponse> stateResult = await sut.GetPlaybackStateAsync();
        PlaybackControlResult<VolumeActionResponse> volumeResult = await sut.SetVolumeAsync(volume: 0.8f, delta: null);
        float volumeAfterSet = currentVolume;
        PlaybackControlResult<SeekPlaybackResponse> seekResult = await sut.SeekPlaybackAsync(positionSeconds: 90.0, percentage: null, offsetSeconds: null);
        TimeSpan positionAfterSeek = currentPosition;
        PlaybackControlResult<PlaybackActionResponse> pauseResult = await sut.PausePlaybackAsync();
        bool pausedAfterPause = isPaused;
        PlaybackControlResult<PlaybackActionResponse> resumeResult = await sut.ResumePlaybackAsync();
        bool playingAfterResume = isPlaying;
        bool pausedAfterResume = isPaused;
        PlaybackControlResult<VolumeActionResponse> invalidVolumeResult = await sut.SetVolumeAsync(volume: 1.5f, delta: null);

        // Assert
        Assert.True(stateResult.IsSuccess, stateResult.ErrorMessage);
        Assert.NotNull(stateResult.Value);
        Assert.Equal("playing", stateResult.Value.PlaybackState);
        Assert.Equal("RoundTripTrack", stateResult.Value.Track?.Title);

        Assert.True(volumeResult.IsSuccess, volumeResult.ErrorMessage);
        Assert.Equal(0.8f, volumeAfterSet, precision: 2);

        Assert.True(seekResult.IsSuccess, seekResult.ErrorMessage);
        Assert.Equal(90.0, positionAfterSeek.TotalSeconds, precision: 1);

        Assert.True(pauseResult.IsSuccess, pauseResult.ErrorMessage);
        Assert.True(pausedAfterPause);

        Assert.True(resumeResult.IsSuccess, resumeResult.ErrorMessage);
        Assert.True(playingAfterResume);
        Assert.False(pausedAfterResume);

        Assert.False(invalidVolumeResult.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(invalidVolumeResult.ErrorCode));
    }

    private static async Task<bool> WaitForReadinessAsync(string pipeName, TimeSpan timeout)
    {
        var probe = new NamedPipeIpcReadinessProbe(pipeName, ProbeTimeout);
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (await probe.IsReadyAsync(CancellationToken.None))
            {
                return true;
            }

            await Task.Delay(PollInterval);
        }

        return false;
    }
}
