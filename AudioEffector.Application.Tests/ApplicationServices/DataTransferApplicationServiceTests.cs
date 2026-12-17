using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Ports;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.Entities.DataTransfer;
using AudioEffector.Domain.ValueObjects;
using Moq;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// DataTransferApplicationServiceのデバイス接続確認、ファイル転送、進捗通知、削除を検証するテストクラス
/// </summary>
public sealed class DataTransferApplicationServiceTests
{
    private static Track CreateTestTrack(string title = "Song 1")
    {
        return new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create($@"C:\Music\{title}.mp3"),
            title: title,
            artist: "Artist",
            album: "Album",
            duration: TimeSpan.FromMinutes(3));
    }

    /// <summary>
    /// コンストラクタ引数にnullを指定した場合、ArgumentNullExceptionがスローされるかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void コンストラクタ_必須引数null指定_ArgumentNullExceptionをスローすること()
    {
        // Arrange, Act & Assert
        Assert.Throws<ArgumentNullException>(() => new DataTransferApplicationService(null!));
    }

    /// <summary>
    /// IsDeviceConnectedAsync呼び出し時に、IDeviceTransferGatewayの結果をそのまま返すかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task IsDeviceConnectedAsync_呼び出し時_IDeviceTransferGatewayの結果を返すこと()
    {
        // Arrange
        var mockRepo = new Mock<IDeviceTransferGateway>();
        mockRepo.Setup(r => r.IsDeviceConnectedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var sut = new DataTransferApplicationService(mockRepo.Object);

        // Act
        var actual = await sut.IsDeviceConnectedAsync();

        // Assert
        Assert.True(actual);
    }

    /// <summary>
    /// ScanDeviceAlbumsAsync（ゲートウェイ経路）呼び出し時に、リポジトリのアルバム・トラック一覧をそのまま返すかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ScanDeviceAlbumsAsync_ゲートウェイ経路呼び出し時_リポジトリのアルバムとトラックを返すこと()
    {
        // Arrange
        var tracks = new List<DeviceTrack>
        {
            new("DeviceSong", "DeviceArtist", "DeviceAlbum", @"E:\Music\DeviceSong.mp3", 1024)
        };
        var albums = new List<DeviceAlbum>
        {
            new("DeviceAlbum", "WALKMAN", @"E:\Music\DeviceAlbum")
        };

        var mockRepo = new Mock<IDeviceTransferGateway>();
        mockRepo.Setup(r => r.GetDeviceTracksAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(tracks);
        mockRepo.Setup(r => r.GetDeviceAlbumsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(albums);

        var sut = new DataTransferApplicationService(mockRepo.Object);

        // Act
        var actual = await sut.ScanDeviceAlbumsAsync();

        // Assert
        Assert.Single(actual.Tracks);
        Assert.Equal("DeviceSong", actual.Tracks[0].Title);
        Assert.Single(actual.Albums);
        Assert.Equal("DeviceAlbum", actual.Albums[0].Title);
    }

    /// <summary>
    /// 複数トラックを指定してTransferTracksAsyncを呼び出した際、順次転送が実行され成功件数が返るかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task TransferTracksAsync_複数トラック指定_順次転送が呼び出され成功件数を返すこと()
    {
        // Arrange
        var t1 = CreateTestTrack("Track1");
        var t2 = CreateTestTrack("Track2");
        var t3 = CreateTestTrack("Track3");

        var mockRepo = new Mock<IDeviceTransferGateway>();
        mockRepo.Setup(r => r.TransferTrackAsync(t1.FilePath, @"E:\Music", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        mockRepo.Setup(r => r.TransferTrackAsync(t2.FilePath, @"E:\Music", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false); // 2曲目は失敗
        mockRepo.Setup(r => r.TransferTrackAsync(t3.FilePath, @"E:\Music", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var sut = new DataTransferApplicationService(mockRepo.Object);

        // Act
        var summary = await sut.TransferTracksAsync(new DeviceTransferRequest([t1, t2, t3], @"E:\Music"));

        // Assert
        Assert.Equal(2, summary.SuccessCount);
        Assert.Equal(1, summary.FailedCount);
        mockRepo.Verify(r => r.TransferTrackAsync(It.IsAny<AudioPath>(), @"E:\Music", null, It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    /// <summary>
    /// 空コレクションを指定してTransferTracksAsyncを呼び出した際、転送を行わず0を返すかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task TransferTracksAsync_空コレクション指定_転送を実行せず0を返すこと()
    {
        // Arrange
        var mockRepo = new Mock<IDeviceTransferGateway>();
        var sut = new DataTransferApplicationService(mockRepo.Object);

        // Act
        var summary = await sut.TransferTracksAsync(new DeviceTransferRequest([], @"E:\Music"));

        // Assert
        Assert.Equal(0, summary.SuccessCount);
        Assert.Equal(0, summary.FailedCount);
        mockRepo.Verify(r => r.TransferTrackAsync(It.IsAny<AudioPath>(), It.IsAny<string>(), It.IsAny<IProgress<double>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// 転送中にIProgressに進捗率が通知されるかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task TransferTracksAsync_進捗通知_IProgressに進捗率が通知されること()
    {
        // Arrange
        var t1 = CreateTestTrack("T1");
        var t2 = CreateTestTrack("T2");

        var mockRepo = new Mock<IDeviceTransferGateway>();
        mockRepo.Setup(r => r.TransferTrackAsync(It.IsAny<AudioPath>(), It.IsAny<string>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var sut = new DataTransferApplicationService(mockRepo.Object);
        var progressList = new List<double>();
        var progress = new Progress<double>(val => progressList.Add(val));

        // Act
        // Progress<T>の非同期通知を確実に受けるため、SyncProgressラッパー等で検証
        var syncProgress = new Mock<IProgress<double>>();

        await sut.TransferTracksAsync(new DeviceTransferRequest([t1, t2], @"E:\Music", Progress: syncProgress.Object));

        // Assert: 1曲目（0.5）と2曲目（1.0）が通知されること
        syncProgress.Verify(p => p.Report(0.5), Times.Once);
        syncProgress.Verify(p => p.Report(1.0), Times.Once);
    }

    /// <summary>
    /// DeleteDeviceTrackAsyncを呼び出した際、リポジトリの削除メソッドが実行され結果を返すかを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task DeleteDeviceTrackAsync_指定パス_リポジトリの削除メソッドを呼び出し結果を返すこと()
    {
        // Arrange
        var mockRepo = new Mock<IDeviceTransferGateway>();
        mockRepo.Setup(r => r.DeleteDeviceTrackAsync(@"E:\Music\delete_me.mp3", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var sut = new DataTransferApplicationService(mockRepo.Object);

        // Act
        bool actual = await sut.DeleteDeviceContentAsync(new DeviceContentDeleteRequest(DeviceFilePath: @"E:\Music\delete_me.mp3"));

        // Assert
        Assert.True(actual);
        mockRepo.Verify(r => r.DeleteDeviceTrackAsync(@"E:\Music\delete_me.mp3", It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// ConvertMp4ToM4aが有効な場合、MP4トラックが変換サービス経由で一時M4Aファイルとして転送され、転送後に一時ファイルが自動削除されることを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task TransferTracksAsync_ConvertMp4ToM4a有効時_一時M4Aファイルが転送され転送後に削除されること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AE_AppTranscode_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string tempM4a = Path.Combine(tempDir, "Song.m4a");
        File.WriteAllText(tempM4a, "m4a-data");

        var mp4Track = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\Song.mp4"),
            title: "Song",
            artist: "Artist",
            album: "Album",
            duration: TimeSpan.FromMinutes(3));

        var mockRepo = new Mock<IDeviceTransferGateway>();
        mockRepo.Setup(r => r.TransferTrackAsync(It.Is<AudioPath>(p => p.Value == tempM4a), @"E:\Music", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var mockSettings = new Mock<ISettingsService>();
        mockSettings.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default.WithDeviceTransfer(t => t.WithConvertMp4ToM4a(true)));

        var mockTranscoder = new Mock<IAudioTranscodeService>();
        mockTranscoder.Setup(t => t.NeedsTranscode(mp4Track.FilePath, It.Is<AudioTranscodeOptions>(o => o.ConvertMp4ToM4a)))
            .Returns(true);
        using var transcodedResult = new TranscodedAudioResult(
            mp4Track.FilePath,
            tempM4a,
            "Song.m4a",
            wasTranscoded: true,
            temporaryDirectoryPath: tempDir);
        mockTranscoder.Setup(t => t.PrepareForTransferAsync(mp4Track.FilePath, It.Is<AudioTranscodeOptions>(o => o.ConvertMp4ToM4a), It.IsAny<CancellationToken>()))
            .ReturnsAsync(transcodedResult);

        var sut = new DataTransferApplicationService(mockRepo.Object, mockTranscoder.Object, mockSettings.Object);

        // Act
        var summary = await sut.TransferTracksAsync(new DeviceTransferRequest([mp4Track], @"E:\Music"));

        // Assert
        Assert.Equal(1, summary.SuccessCount);
        mockRepo.Verify(r => r.TransferTrackAsync(It.Is<AudioPath>(p => p.Value == tempM4a), @"E:\Music", null, It.IsAny<CancellationToken>()), Times.Once);
        Assert.False(File.Exists(tempM4a));
        Assert.False(Directory.Exists(tempDir));
    }

    /// <summary>
    /// ConvertMp4ToM4aが無効な場合、MP4トラックは変換サービスを介さず元パスのまま転送されることを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task TransferTracksAsync_ConvertMp4ToM4a無効時_変換せず元MP4ファイルが転送されること()
    {
        // Arrange
        var mp4Track = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\Song.mp4"),
            title: "Song",
            artist: "Artist",
            album: "Album",
            duration: TimeSpan.FromMinutes(3));

        var mockRepo = new Mock<IDeviceTransferGateway>();
        mockRepo.Setup(r => r.TransferTrackAsync(mp4Track.FilePath, @"E:\Music", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var mockSettings = new Mock<ISettingsService>();
        mockSettings.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default.WithDeviceTransfer(t => t.WithConvertMp4ToM4a(false)));

        var mockTranscoder = new Mock<IAudioTranscodeService>();
        mockTranscoder.Setup(t => t.NeedsTranscode(mp4Track.FilePath, It.Is<AudioTranscodeOptions>(o => !o.ConvertMp4ToM4a)))
            .Returns(false);

        var sut = new DataTransferApplicationService(mockRepo.Object, mockTranscoder.Object, mockSettings.Object);

        // Act
        var summary = await sut.TransferTracksAsync(new DeviceTransferRequest([mp4Track], @"E:\Music"));

        // Assert
        Assert.Equal(1, summary.SuccessCount);
        mockTranscoder.Verify(t => t.PrepareForTransferAsync(It.IsAny<string>(), It.IsAny<AudioTranscodeOptions>(), It.IsAny<CancellationToken>()), Times.Never);
        mockRepo.Verify(r => r.TransferTrackAsync(mp4Track.FilePath, @"E:\Music", null, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// ConvertFlacToMp3が有効な場合、FLACトラックが変換サービス経由で一時MP3ファイルとして転送され、転送後に一時ファイルが自動削除されることを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task TransferTracksAsync_ConvertFlacToMp3有効時_一時MP3ファイルが転送され転送後に削除されること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"AE_AppFlac_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string tempMp3 = Path.Combine(tempDir, "Lossless.mp3");
        File.WriteAllText(tempMp3, "mp3-data");

        var flacTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\Lossless.flac"),
            title: "Lossless",
            artist: "Artist",
            album: "Album",
            duration: TimeSpan.FromMinutes(4));

        var mockRepo = new Mock<IDeviceTransferGateway>();
        mockRepo.Setup(r => r.TransferTrackAsync(It.Is<AudioPath>(p => p.Value == tempMp3), @"E:\Music", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var mockSettings = new Mock<ISettingsService>();
        mockSettings.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default.WithDeviceTransfer(t => t.WithConvertFlacToMp3(true)));

        var mockTranscoder = new Mock<IAudioTranscodeService>();
        mockTranscoder.Setup(t => t.NeedsTranscode(flacTrack.FilePath, It.Is<AudioTranscodeOptions>(o => o.ConvertFlacToMp3)))
            .Returns(true);
        using var transcodedResult = new TranscodedAudioResult(
            flacTrack.FilePath,
            tempMp3,
            "Lossless.mp3",
            wasTranscoded: true,
            temporaryDirectoryPath: tempDir);
        mockTranscoder.Setup(t => t.PrepareForTransferAsync(flacTrack.FilePath, It.Is<AudioTranscodeOptions>(o => o.ConvertFlacToMp3), It.IsAny<CancellationToken>()))
            .ReturnsAsync(transcodedResult);

        var sut = new DataTransferApplicationService(mockRepo.Object, mockTranscoder.Object, mockSettings.Object);

        // Act
        var summary = await sut.TransferTracksAsync(new DeviceTransferRequest([flacTrack], @"E:\Music"));

        // Assert
        Assert.Equal(1, summary.SuccessCount);
        mockRepo.Verify(r => r.TransferTrackAsync(It.Is<AudioPath>(p => p.Value == tempMp3), @"E:\Music", null, It.IsAny<CancellationToken>()), Times.Once);
        Assert.False(File.Exists(tempMp3));
        Assert.False(Directory.Exists(tempDir));
    }

    /// <summary>
    /// LRC 同梱設定が有効な種別の .lrc のみが変換後ファイル名ベースで TransferCompanionFileAsync へ渡され、無効な種別はスキップされることを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task TransferTracksAsync_Lrc同梱設定有効時_該当種別のみ変換後同名ベースで同梱転送されること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_AppLrc_{Guid.NewGuid():N}");
        string sourceDir = Path.Combine(tempRoot, "Source");
        string transcodeDir = Path.Combine(tempRoot, "Transcoded");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(transcodeDir);

        string manualAudio = Path.Combine(sourceDir, "01_Manual.mp3");
        string manualLrc = Path.Combine(sourceDir, "01_Manual.lrc");
        string alignedAudio = Path.Combine(sourceDir, "02_Aligned.flac");
        string alignedLrc = Path.Combine(sourceDir, "02_Aligned.lrc");
        string transcribedAudio = Path.Combine(sourceDir, "03_Transcribed.mp3");
        string transcribedLrc = Path.Combine(sourceDir, "03_Transcribed.lrc");
        string transcodedMp3 = Path.Combine(transcodeDir, "02_Aligned.mp3");

        File.WriteAllText(manualAudio, "audio");
        File.WriteAllText(manualLrc, "[00:01.00]手動歌詞");
        File.WriteAllText(alignedAudio, "flac");
        File.WriteAllText(alignedLrc, "[re:Audio Effector (TextAlignment)]\n[00:01.00]テキスト生成");
        File.WriteAllText(transcribedAudio, "audio");
        File.WriteAllText(transcribedLrc, "[re:Audio Effector (AudioTranscription)]\n[00:01.00]文字起こし");
        File.WriteAllText(transcodedMp3, "mp3");

        try
        {
            var t1 = new Track(TrackId.New(), AudioPath.Create(manualAudio), "Manual", "Artist", "Album", TimeSpan.FromMinutes(3));
            var t2 = new Track(TrackId.New(), AudioPath.Create(alignedAudio), "Aligned", "Artist", "Album", TimeSpan.FromMinutes(3));
            var t3 = new Track(TrackId.New(), AudioPath.Create(transcribedAudio), "Transcribed", "Artist", "Album", TimeSpan.FromMinutes(3));

            var mockRepo = new Mock<IDeviceTransferGateway>();
            mockRepo.Setup(r => r.TransferTrackAsync(It.IsAny<AudioPath>(), @"E:\Music", null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            mockRepo.Setup(r => r.TransferCompanionFileAsync(It.IsAny<string>(), @"E:\Music", It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            var mockSettings = new Mock<ISettingsService>();
            mockSettings.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default.WithDeviceTransfer(t => t
                .WithConvertFlacToMp3(true)
                .WithTransferManualLrcFiles(true)
                .WithTransferTextAlignedLrcFiles(true)
                .WithTransferTranscribedLrcFiles(false)));

            var mockTranscoder = new Mock<IAudioTranscodeService>();
            mockTranscoder.Setup(t => t.NeedsTranscode(It.IsAny<string>(), It.IsAny<AudioTranscodeOptions>()))
                .Returns<string, AudioTranscodeOptions>((p, o) => o.ConvertFlacToMp3 && p.EndsWith(".flac", StringComparison.OrdinalIgnoreCase));
            using var transcodedResult = new TranscodedAudioResult(alignedAudio, transcodedMp3, "02_Aligned.mp3", wasTranscoded: true, temporaryDirectoryPath: transcodeDir);
            mockTranscoder.Setup(t => t.PrepareForTransferAsync(alignedAudio, It.IsAny<AudioTranscodeOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(transcodedResult);

            var mockParser = new Mock<AudioEffector.Domain.Services.ILrcParser>();
            mockParser.Setup(p => p.ClassifyOrigin(It.Is<string>(s => s.Contains("TextAlignment", StringComparison.Ordinal))))
                .Returns(LrcOriginType.AutoGeneratedTextAlignment);
            mockParser.Setup(p => p.ClassifyOrigin(It.Is<string>(s => s.Contains("AudioTranscription", StringComparison.Ordinal))))
                .Returns(LrcOriginType.AutoGeneratedAudioTranscription);
            mockParser.Setup(p => p.ClassifyOrigin(It.Is<string>(s => !s.Contains("TextAlignment", StringComparison.Ordinal) && !s.Contains("AudioTranscription", StringComparison.Ordinal))))
                .Returns(LrcOriginType.ManualOrExternal);

            var sut = new DataTransferApplicationService(mockRepo.Object, mockTranscoder.Object, mockSettings.Object, mockParser.Object);

            // Act
            var summary = await sut.TransferTracksAsync(new DeviceTransferRequest([t1, t2, t3], @"E:\Music"));

            // Assert
            Assert.Equal(3, summary.SuccessCount);
            mockRepo.Verify(r => r.TransferCompanionFileAsync(manualLrc, @"E:\Music", "01_Manual.lrc", It.IsAny<CancellationToken>()), Times.Once);
            mockRepo.Verify(r => r.TransferCompanionFileAsync(alignedLrc, @"E:\Music", "02_Aligned.lrc", It.IsAny<CancellationToken>()), Times.Once);
            mockRepo.Verify(r => r.TransferCompanionFileAsync(transcribedLrc, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// 同梱 .lrc の転送処理で例外が発生しても音声トラックの転送成功件数および後続トラック転送が妨げられないことを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task TransferTracksAsync_Lrc同梱転送で例外発生時_音声転送成功と後続トラック転送が継続されること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_AppLrcFail_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string audio1 = Path.Combine(tempRoot, "01.mp3");
        string lrc1 = Path.Combine(tempRoot, "01.lrc");
        string audio2 = Path.Combine(tempRoot, "02.mp3");
        File.WriteAllText(audio1, "a1");
        File.WriteAllText(lrc1, "[00:01.00]lyric");
        File.WriteAllText(audio2, "a2");

        try
        {
            var t1 = new Track(TrackId.New(), AudioPath.Create(audio1), "T1", "Artist", "Album", TimeSpan.FromMinutes(3));
            var t2 = new Track(TrackId.New(), AudioPath.Create(audio2), "T2", "Artist", "Album", TimeSpan.FromMinutes(3));

            var mockRepo = new Mock<IDeviceTransferGateway>();
            mockRepo.Setup(r => r.TransferTrackAsync(It.IsAny<AudioPath>(), @"E:\Music", null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            mockRepo.Setup(r => r.TransferCompanionFileAsync(lrc1, @"E:\Music", "01.lrc", It.IsAny<CancellationToken>()))
                .ThrowsAsync(new IOException("LRC 書き込み失敗"));

            var mockSettings = new Mock<ISettingsService>();
            mockSettings.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default.WithDeviceTransfer(t => t.WithTransferManualLrcFiles(true)));

            var mockParser = new Mock<AudioEffector.Domain.Services.ILrcParser>();
            mockParser.Setup(p => p.ClassifyOrigin(It.IsAny<string>())).Returns(LrcOriginType.ManualOrExternal);

            var sut = new DataTransferApplicationService(mockRepo.Object, null, mockSettings.Object, mockParser.Object);

            // Act
            var summary = await sut.TransferTracksAsync(new DeviceTransferRequest([t1, t2], @"E:\Music"));

            // Assert
            Assert.Equal(2, summary.SuccessCount);
            mockRepo.Verify(r => r.TransferTrackAsync(t2.FilePath, @"E:\Music", null, It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// ISettingsService.LoadSettings が例外送出または null を返却した場合でも、既定オプションへフォールバックして音声転送が継続されることを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task TransferTracksAsync_設定読み込み例外またはNull返却時_既定値へフォールバックし音声転送を継続すること()
    {
        // Arrange
        var track = CreateTestTrack("FallbackSong");
        var mockRepo = new Mock<IDeviceTransferGateway>();
        mockRepo.Setup(r => r.TransferTrackAsync(track.FilePath, @"E:\Music", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var throwingSettings = new Mock<ISettingsService>();
        throwingSettings.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("settings read failed"));

        var nullSettings = new Mock<ISettingsService>();
        nullSettings.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((AppSettings)null!);

        var sutThrow = new DataTransferApplicationService(mockRepo.Object, null, throwingSettings.Object);
        var sutNull = new DataTransferApplicationService(mockRepo.Object, null, nullSettings.Object);

        // Act
        var summaryFromThrow = await sutThrow.TransferTracksAsync(new DeviceTransferRequest([track], @"E:\Music"));
        var summaryFromNull = await sutNull.TransferTracksAsync(new DeviceTransferRequest([track], @"E:\Music"));

        // Assert
        Assert.Equal(1, summaryFromThrow.SuccessCount);
        Assert.Equal(1, summaryFromNull.SuccessCount);
        mockRepo.Verify(r => r.TransferCompanionFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// TransferTracksWithResultAsync において 1 曲目で例外が発生しても残りの曲の転送が継続され、
    /// 成功件数と失敗曲一覧がサマリへ正確に記録されることを検証します
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task TransferTracksWithResultAsync_1曲目で例外発生時_残り曲が継続転送され結果サマリに失敗理由が記録されること()
    {
        // Arrange
        var t1 = CreateTestTrack("FailTrack");
        var t2 = CreateTestTrack("SuccessTrack");

        var mockRepo = new Mock<IDeviceTransferGateway>();
        mockRepo.Setup(r => r.TransferTrackAsync(t1.FilePath, @"E:\Music", null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("ディスク書き込みエラー"));
        mockRepo.Setup(r => r.TransferTrackAsync(t2.FilePath, @"E:\Music", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var sut = new DataTransferApplicationService(mockRepo.Object);

        // Act
        var summary = await sut.TransferTracksAsync(new DeviceTransferRequest([t1, t2], @"E:\Music"));

        // Assert
        Assert.False(summary.WasCancelled);
        Assert.Equal(1, summary.SuccessCount);
        Assert.Equal(1, summary.FailedCount);
        Assert.Contains(summary.FailedItems, item => item.TrackTitle == "FailTrack" && item.ErrorReason.Contains("ディスク書き込みエラー"));
    }

    /// <summary>
    /// TransferTracksWithResultAsync の途中でキャンセルされた場合、WasCancelled が true で結果サマリが返却されることを検証します
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task TransferTracksWithResultAsync_途中キャンセル時_後続曲が処理されずWasCancelledがTrueになること()
    {
        // Arrange
        var t1 = CreateTestTrack("First");
        var t2 = CreateTestTrack("Second");
        using var cts = new CancellationTokenSource();

        var mockRepo = new Mock<IDeviceTransferGateway>();
        mockRepo.Setup(r => r.TransferTrackAsync(t1.FilePath, @"E:\Music", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                cts.Cancel();
                return true;
            });

        var sut = new DataTransferApplicationService(mockRepo.Object);

        // Act
        var summary = await sut.TransferTracksAsync(new DeviceTransferRequest([t1, t2], @"E:\Music"), cts.Token);

        // Assert
        Assert.True(summary.WasCancelled);
        Assert.Equal(0, summary.FailedCount);
        mockRepo.Verify(r => r.TransferTrackAsync(t2.FilePath, @"E:\Music", null, It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// GetConnectedDevices がゲートウェイ経由で接続デバイス一覧を返し、未設定時は空配列を返すことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void GetConnectedDevices_ゲートウェイ設定時と未設定時_接続デバイス一覧または空を返すこと()
    {
        // Arrange
        var mockRepo = new Mock<IDeviceTransferGateway>();
        var descriptor = new ConnectedDeviceDescriptor("FS:USB|E:\\", "USB (E:\\)", ConnectedDeviceKind.FileSystem, @"E:\");
        var mockGateway = new Mock<IDeviceStorageGateway>();
        mockGateway.Setup(g => g.GetConnectedDevices()).Returns(new[] { descriptor });

        var sutWithGateway = new DataTransferApplicationService(mockRepo.Object, deviceStorageGateway: mockGateway.Object);
        var sutWithoutGateway = new DataTransferApplicationService(mockRepo.Object);

        // Act
        var connected = sutWithGateway.GetConnectedDevices();
        var empty = sutWithoutGateway.GetConnectedDevices();

        // Assert
        Assert.Single(connected);
        Assert.Equal("FS:USB|E:\\", connected[0].DeviceKey);
        Assert.Empty(empty);
    }

    /// <summary>
    /// GetDirectoryEntries および GetParentDirectoryPath がディレクトリ・ファイル一覧取得と親階層解決を正しく行うことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void GetDirectoryEntriesおよびGetParentDirectoryPath_正常パス指定時_一覧と親パスを返すこと()
    {
        // Arrange
        var mockRepo = new Mock<IDeviceTransferGateway>();
        var mockClient = new Mock<IDeviceStorageClient>();
        mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
        mockClient.Setup(c => c.IsConnected).Returns(true);
        mockClient.Setup(c => c.GetDirectories(@"\Internal")).Returns(new[] { @"\Internal\Music" });
        mockClient.Setup(c => c.GetFiles(@"\Internal")).Returns(new[] { @"\Internal\readme.txt" });

        var sut = new DataTransferApplicationService(mockRepo.Object);

        // Act
        var entries = sut.GetDirectoryEntries(mockClient.Object, @"\Internal");
        var parentOfSub = DevicePathHelper.GetParentDirectoryPath(ConnectedDeviceKind.Mtp, @"\Internal\Music");
        var parentOfRoot = DevicePathHelper.GetParentDirectoryPath(ConnectedDeviceKind.Mtp, @"\");

        // Assert
        Assert.Equal(2, entries.Count);
        Assert.True(entries[0].IsFolder);
        Assert.Equal("Music", entries[0].Name);
        Assert.False(entries[1].IsFolder);
        Assert.Equal("readme.txt", entries[1].Name);
        Assert.Equal(@"\Internal", parentOfSub);
        Assert.Null(parentOfRoot);
    }

    /// <summary>
    /// 既定転送先フォルダの登録・取得・解除および存在しない既定フォルダからのルートフォールバックを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void 既定転送先フォルダ操作_登録取得解除と不在時フォールバック_期待通り動作すること()
    {
        // Arrange
        var settings = AppSettings.Default;
        var mockRepo = new Mock<IDeviceTransferGateway>();
        var mockSettings = new Mock<ISettingsService>();
        mockSettings.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => settings);
        mockSettings.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback<Func<AppSettings, AppSettings>, CancellationToken>((update, _) => settings = update(settings))
            .Returns(Task.CompletedTask);

        var sut = new DataTransferApplicationService(mockRepo.Object, settingsService: mockSettings.Object);

        // Act & Assert: 登録・取得
        sut.SetDefaultTransferFolder("MTP:WALKMAN", @"\Internal\Music");
        Assert.Equal(@"\Internal\Music", sut.GetDefaultTransferFolder("MTP:WALKMAN"));

        // 存在する場合は既定フォルダを返す
        string existing = DevicePathHelper.ResolveInitialDirectoryPath(sut.GetDefaultTransferFolder("MTP:WALKMAN"), @"\", _ => true, out bool fellBackExisting);
        Assert.Equal(@"\Internal\Music", existing);
        Assert.False(fellBackExisting);

        // 存在しない場合はルートへフォールバックする
        string fallback = DevicePathHelper.ResolveInitialDirectoryPath(sut.GetDefaultTransferFolder("MTP:WALKMAN"), @"\", _ => false, out bool fellBackMissing);
        Assert.Equal(@"\", fallback);
        Assert.True(fellBackMissing);

        // 解除後は空文字を返す
        sut.ClearDefaultTransferFolder("MTP:WALKMAN");
        Assert.Equal(string.Empty, sut.GetDefaultTransferFolder("MTP:WALKMAN"));
    }

    /// <summary>
    /// 外部から設定が変更・リセットされた場合でも、GetDefaultTransferFolder が古いキャッシュではなく最新の設定値を返すことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void GetDefaultTransferFolder_外部設定変更時_最新の設定値を返すこと()
    {
        // Arrange
        var currentSettings = AppSettings.Default.WithDeviceTransfer(t => t.WithDeviceDefaultTransferFolder("MTP:WALKMAN", @"\Internal\OldMusic"));
        var mockRepo = new Mock<IDeviceTransferGateway>();
        var mockSettings = new Mock<ISettingsService>();
        mockSettings.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => currentSettings);

        var sut = new DataTransferApplicationService(mockRepo.Object, settingsService: mockSettings.Object);

        // Act & Assert: 初回読み込み
        Assert.Equal(@"\Internal\OldMusic", sut.GetDefaultTransferFolder("MTP:WALKMAN"));

        // 外部で設定が差し替わった場合
        currentSettings = AppSettings.Default.WithDeviceTransfer(t => t.WithDeviceDefaultTransferFolder("MTP:WALKMAN", @"\Internal\NewMusic"));
        Assert.Equal(@"\Internal\NewMusic", sut.GetDefaultTransferFolder("MTP:WALKMAN"));

        // 外部でリセットされた場合
        currentSettings = AppSettings.Default;
        Assert.Equal(string.Empty, sut.GetDefaultTransferFolder("MTP:WALKMAN"));
    }

    /// <summary>
    /// BuildTransferPrecheckSummary が必要容量・空き容量不足・変換件数内訳を正確に集計することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void BuildTransferPrecheckSummary_複数形式トラックと空き容量指定時_内訳と容量不足を正確に算出すること()
    {
        // Arrange
        var mockRepo = new Mock<IDeviceTransferGateway>();
        var sut = new DataTransferApplicationService(mockRepo.Object);
        var tracks = new[]
        {
            new Track(TrackId.New(), AudioPath.Create(@"C:\Music\01.mp4"), "T1", "A", "Alb", TimeSpan.FromMinutes(3)),
            new Track(TrackId.New(), AudioPath.Create(@"C:\Music\02.flac"), "T2", "A", "Alb", TimeSpan.FromMinutes(3)),
            new Track(TrackId.New(), AudioPath.Create(@"C:\Music\03.mp3"), "T3", "A", "Alb", TimeSpan.FromMinutes(3))
        };
        var options = new AudioTranscodeOptions { ConvertMp4ToM4a = true, ConvertFlacToMp3 = true };
        var space = new DeviceStorageSpace(true, 10_000L, 2_000L);

        // Act
        var precheck = TransferPrecheckEvaluator.BuildSummary(tracks, options, space, _ => 1_000L);

        // Assert
        Assert.Equal(3, precheck.TotalTrackCount);
        Assert.Equal(3_000L, precheck.RequiredBytes);
        Assert.True(precheck.IsInsufficientSpace);
        Assert.Equal(1, precheck.Mp4ToM4aCount);
        Assert.Equal(1, precheck.FlacToMp3Count);
        Assert.Equal(1, precheck.CopyOnlyCount);
    }

    /// <summary>
    /// BuildDeviceAudioIndexAsync と EvaluateTracksOnDevice がデバイス既存曲を正確に判定することを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task BuildDeviceAudioIndexAsyncおよびEvaluateTracksOnDevice_既存曲存在時_該当トラックのみOnDeviceと判定すること()
    {
        // Arrange
        var mockRepo = new Mock<IDeviceTransferGateway>();
        var mockClient = new Mock<IDeviceStorageClient>();
        mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
        mockClient.Setup(c => c.IsConnected).Returns(true);
        mockClient.Setup(c => c.GetDirectories(@"\Music")).Returns(new[] { @"\Music\ArtistA" });
        mockClient.Setup(c => c.GetDirectories(@"\Music\ArtistA")).Returns(new[] { @"\Music\ArtistA\AlbumA" });
        mockClient.Setup(c => c.GetDirectories(@"\Music\ArtistA\AlbumA")).Returns(Array.Empty<string>());
        mockClient.Setup(c => c.GetFiles(@"\Music")).Returns(Array.Empty<string>());
        mockClient.Setup(c => c.GetFiles(@"\Music\ArtistA")).Returns(Array.Empty<string>());
        mockClient.Setup(c => c.GetFiles(@"\Music\ArtistA\AlbumA")).Returns(new[] { @"\Music\ArtistA\AlbumA\01_Song.mp3" });

        var existingTrack = new Track(TrackId.New(), AudioPath.Create(@"C:\Lib\01_Song.flac"), "Song1", "ArtistA", "AlbumA", TimeSpan.FromMinutes(3));
        var newTrack = new Track(TrackId.New(), AudioPath.Create(@"C:\Lib\02_New.flac"), "Song2", "ArtistA", "AlbumA", TimeSpan.FromMinutes(3));
        var album = new Album("AlbumA", "ArtistA", tracks: new[] { existingTrack, newTrack });

        var sut = new DataTransferApplicationService(mockRepo.Object);

        // Act
        var onDevice = await sut.EvaluateTracksOnDeviceAsync(mockClient.Object, ConnectedDeviceKind.Mtp, @"\", @"\Music", new[] { album });

        // Assert
        Assert.Contains(existingTrack, onDevice);
        Assert.DoesNotContain(newTrack, onDevice);
    }

    /// <summary>
    /// TransferTracksToDeviceAsync が重複スキップ・形式変換・LRC 同梱を正しく行うことを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task TransferTracksToDeviceAsync_重複スキップ変換LRC同梱時_期待通りに動作すること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_DeviceTransfer_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string srcExisting = Path.Combine(tempRoot, "01_Exist.mp3");
        string srcNew = Path.Combine(tempRoot, "02_New.flac");
        string srcNewLrc = Path.Combine(tempRoot, "02_New.lrc");
        string transcodedMp3 = Path.Combine(tempRoot, "02_New.mp3");
        File.WriteAllText(srcExisting, "a");
        File.WriteAllText(srcNew, "flac");
        File.WriteAllText(srcNewLrc, "[00:01.00]hello");
        File.WriteAllText(transcodedMp3, "mp3");

        try
        {
            var t1 = new Track(TrackId.New(), AudioPath.Create(srcExisting), "Exist", "Artist", "Album", TimeSpan.FromMinutes(3));
            var t2 = new Track(TrackId.New(), AudioPath.Create(srcNew), "New", "Artist", "Album", TimeSpan.FromMinutes(3));
            var album = new Album("Album", "Artist", tracks: new[] { t1, t2 });

            var uploaded = new List<(string Src, string Dest)>();
            var mockClient = new Mock<IDeviceStorageClient>();
            mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
            mockClient.Setup(c => c.IsConnected).Returns(true);
            mockClient.Setup(c => c.DirectoryExists(It.IsAny<string>())).Returns(true);
            mockClient.Setup(c => c.GetFiles(@"\Music\Artist\Album")).Returns(new[] { @"\Music\Artist\Album\01_Exist.mp3" });
            mockClient.Setup(c => c.UploadFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<string, string, CancellationToken>((s, d, _) => uploaded.Add((s, d)))
                .Returns(Task.CompletedTask);

            var mockTranscoder = new Mock<IAudioTranscodeService>();
            mockTranscoder.Setup(t => t.ResolveTargetFileName(srcExisting, It.IsAny<AudioTranscodeOptions>())).Returns("01_Exist.mp3");
            mockTranscoder.Setup(t => t.ResolveTargetFileName(srcNew, It.IsAny<AudioTranscodeOptions>())).Returns("02_New.mp3");
            mockTranscoder.Setup(t => t.NeedsTranscode(srcNew, It.IsAny<AudioTranscodeOptions>())).Returns(true);
            using var prepared = new TranscodedAudioResult(srcNew, transcodedMp3, "02_New.mp3", wasTranscoded: true);
            mockTranscoder.Setup(t => t.PrepareForTransferAsync(srcNew, It.IsAny<AudioTranscodeOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(prepared);

            var mockParser = new Mock<AudioEffector.Domain.Services.ILrcParser>();
            mockParser.Setup(p => p.ClassifyOrigin(It.IsAny<string>())).Returns(LrcOriginType.ManualOrExternal);

            var mockRepo = new Mock<IDeviceTransferGateway>();
            var sut = new DataTransferApplicationService(mockRepo.Object, mockTranscoder.Object, lrcParser: mockParser.Object);

            // Act
            var summary = await sut.TransferTracksAsync(
                new DeviceTransferRequest(
                    Tracks: new[] { t1, t2 },
                    DestinationFolder: @"\Music",
                    TargetDevice: mockClient.Object,
                    PcAlbums: new[] { album },
                    TranscodeOptions: new AudioTranscodeOptions { ConvertFlacToMp3 = true },
                    LrcTransferOptions: new LrcTransferOptions { TransferManualLrcFiles = true }));

            // Assert
            Assert.Equal(1, summary.SuccessCount);
            Assert.Equal(1, summary.SkippedCount);
            Assert.Equal(0, summary.FailedCount);
            Assert.Contains(uploaded, u => u.Src == transcodedMp3 && u.Dest == @"\Music\Artist\Album\02_New.mp3");
            Assert.Contains(uploaded, u => u.Src == srcNewLrc && u.Dest == @"\Music\Artist\Album\02_New.lrc");
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// TransferTracksToDeviceAsync で途中キャンセルが発生した場合、不完全ファイルが削除され WasCancelled が true になることを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task TransferTracksToDeviceAsync_途中キャンセル時_不完全ファイルを削除して中断すること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_DeviceCancel_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string src = Path.Combine(tempRoot, "01_Cancel.mp3");
        File.WriteAllText(src, "audio");

        try
        {
            using var cts = new CancellationTokenSource();
            var track = new Track(TrackId.New(), AudioPath.Create(src), "Cancel", "Artist", "Album", TimeSpan.FromMinutes(3));
            var album = new Album("Album", "Artist", tracks: new[] { track });

            var mockClient = new Mock<IDeviceStorageClient>();
            mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
            mockClient.Setup(c => c.IsConnected).Returns(true);
            mockClient.Setup(c => c.DirectoryExists(It.IsAny<string>())).Returns(true);
            mockClient.Setup(c => c.GetFiles(It.IsAny<string>())).Returns(Array.Empty<string>());
            mockClient.Setup(c => c.FileExists(@"\Music\Artist\Album\01_Cancel.mp3")).Returns(true);
            mockClient.Setup(c => c.UploadFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback(() => cts.Cancel())
                .Returns(Task.CompletedTask);

            var mockRepo = new Mock<IDeviceTransferGateway>();
            var sut = new DataTransferApplicationService(mockRepo.Object);

            // Act
            var summary = await sut.TransferTracksAsync(
                new DeviceTransferRequest(
                    Tracks: new[] { track },
                    DestinationFolder: @"\Music",
                    TargetDevice: mockClient.Object,
                    PcAlbums: new[] { album }),
                cancellationToken: cts.Token);

            // Assert
            Assert.True(summary.WasCancelled);
            Assert.Equal(0, summary.SuccessCount);
            mockClient.Verify(c => c.DeleteFile(@"\Music\Artist\Album\01_Cancel.mp3"), Times.Once);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// ScanDeviceAlbumsAsync と DeleteDeviceAlbumAsync がデバイス内アルバムを走査・整列し、削除時に空になった親アーティストフォルダも削除することを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ScanDeviceAlbumsAsyncおよびDeleteDeviceAlbumAsync_正常構成時_整列取得と空親フォルダ削除を行うこと()
    {
        // Arrange
        var mockRepo = new Mock<IDeviceTransferGateway>();
        var deletedDirs = new List<string>();
        var mockClient = new Mock<IDeviceStorageClient>();
        mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
        mockClient.Setup(c => c.IsConnected).Returns(true);
        mockClient.Setup(c => c.GetDirectories(@"\Music")).Returns(new[] { @"\Music\ArtistA" });
        mockClient.Setup(c => c.GetDirectories(@"\Music\ArtistA")).Returns(new[] { @"\Music\ArtistA\AlbumA" });
        mockClient.Setup(c => c.GetDirectories(@"\Music\ArtistA\AlbumA")).Returns(Array.Empty<string>());
        mockClient.Setup(c => c.GetFiles(@"\Music")).Returns(Array.Empty<string>());
        mockClient.Setup(c => c.GetFiles(@"\Music\ArtistA")).Returns(Array.Empty<string>());
        mockClient.Setup(c => c.GetFiles(@"\Music\ArtistA\AlbumA")).Returns(new[]
        {
            @"\Music\ArtistA\AlbumA\10_Last.mp3",
            @"\Music\ArtistA\AlbumA\2_Second.mp3"
        });
        mockClient.Setup(c => c.DeleteDirectory(It.IsAny<string>(), true))
            .Callback<string, bool>((p, _) =>
            {
                deletedDirs.Add(p);
                if (p == @"\Music\ArtistA\AlbumA")
                {
                    mockClient.Setup(x => x.GetDirectories(@"\Music\ArtistA")).Returns(Array.Empty<string>());
                }
            });

        var sut = new DataTransferApplicationService(mockRepo.Object);

        // Act
        var scanResult = await sut.ScanDeviceAlbumsAsync(new DeviceAlbumScanRequest(mockClient.Object, @"\Music"));
        var albums = scanResult.Albums;
        bool deleted = await sut.DeleteDeviceContentAsync(new DeviceContentDeleteRequest(DeviceClient: mockClient.Object, Album: albums[0]));

        // Assert
        Assert.True(deleted);
        Assert.Single(albums);
        Assert.Single(scanResult.Tracks, t => t.Title == "2_Second.mp3");
        Assert.Equal("AlbumA", albums[0].Title);
        Assert.Equal("2_Second.mp3", albums[0].Tracks[0].Title);
        Assert.Equal("10_Last.mp3", albums[0].Tracks[1].Title);
        Assert.Contains(@"\Music\ArtistA\AlbumA", deletedDirs);
        Assert.Contains(@"\Music\ArtistA", deletedDirs);
    }

    /// <summary>
    /// ImportTracksFromDeviceAsync が重複スキップ・安全なファイル名サニタイズ・正常ダウンロードを行うことを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ImportTracksFromDeviceAsync_重複既存ファイルと新規曲混在時_既存スキップと新規取り込みを行うこと()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_ImportTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string existingDir = Path.Combine(tempRoot, "Artist", "Album");
        Directory.CreateDirectory(existingDir);
        string existingDest = Path.Combine(existingDir, "01_Exist.mp3");
        File.WriteAllText(existingDest, "existing-content");

        try
        {
            var album = new DeviceAlbum("Album", "Artist", @"\Music\Artist\Album");
            var existingTrack = new DeviceTrack("01_Exist.mp3", "Artist", "Album", @"\Music\Artist\Album\01_Exist.mp3");
            var newTrack = new DeviceTrack("02_Re:Zero.mp3", "Artist", "Album", @"\Music\Artist\Album\02_Re:Zero.mp3");

            var mockClient = new Mock<IDeviceStorageClient>();
            mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
            mockClient.Setup(c => c.IsConnected).Returns(true);
            mockClient.Setup(c => c.DownloadFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<string, string, CancellationToken>((_, dest, _) => File.WriteAllText(dest, "downloaded"))
                .Returns(Task.CompletedTask);

            var mockRepo = new Mock<IDeviceTransferGateway>();
            var sut = new DataTransferApplicationService(mockRepo.Object);

            // Act
            var summary = await sut.ImportTracksFromDeviceAsync(
                mockClient.Object,
                @"\Music",
                new[] { (album, existingTrack), (album, newTrack) },
                tempRoot);

            // Assert
            Assert.Equal(1, summary.SuccessCount);
            Assert.Equal(1, summary.SkippedCount);
            Assert.Equal(0, summary.FailedCount);
            Assert.Equal("existing-content", File.ReadAllText(existingDest));
            Assert.True(File.Exists(Path.Combine(existingDir, "02_Re_Zero.mp3")));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// ScanDeviceAlbumSummariesAsync が GetFiles を一切呼び出さずにディレクトリ階層から
    /// アルバム一覧・Various Artists 統合・システムフォルダ除外を構築することを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task ScanDeviceAlbumSummariesAsync_GetFilesを呼ばずにアルバム概要とVariousArtists統合を構築すること()
    {
        // Arrange
        var mockClient = new Mock<IDeviceStorageClient>();
        mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
        mockClient.Setup(c => c.IsConnected).Returns(true);
        mockClient.Setup(c => c.GetDirectories(@"\Music")).Returns(new[]
        {
            @"\Music\Android",
            @"\Music\.hidden",
            @"\Music\ArtistA",
            @"\Music\ArtistB"
        });
        mockClient.Setup(c => c.GetDirectories(@"\Music\ArtistA")).Returns(new[]
        {
            @"\Music\ArtistA\SharedAlbum",
            @"\Music\ArtistA\SoloAlbum"
        });
        mockClient.Setup(c => c.GetDirectories(@"\Music\ArtistB")).Returns(new[]
        {
            @"\Music\ArtistB\SharedAlbum"
        });
        mockClient.Setup(c => c.GetDirectories(@"\Music\ArtistA\SharedAlbum")).Returns(Array.Empty<string>());
        mockClient.Setup(c => c.GetDirectories(@"\Music\ArtistA\SoloAlbum")).Returns(Array.Empty<string>());
        mockClient.Setup(c => c.GetDirectories(@"\Music\ArtistB\SharedAlbum")).Returns(Array.Empty<string>());

        var sut = new DataTransferApplicationService(new Mock<IDeviceTransferGateway>().Object);

        // Act
        var albums = await sut.ScanDeviceAlbumSummariesAsync(mockClient.Object, @"\Music");

        // Assert
        mockClient.Verify(c => c.GetFiles(It.IsAny<string>()), Times.Never);
        Assert.Equal(2, albums.Count);

        var solo = Assert.Single(albums, a => a.Title == "SoloAlbum");
        Assert.Equal("ArtistA", solo.Artist);
        Assert.False(solo.AreTracksLoaded);
        Assert.Empty(solo.Tracks);
        Assert.Single(solo.FolderPaths);

        var shared = Assert.Single(albums, a => a.Title == "SharedAlbum");
        Assert.Equal("Various Artists", shared.Artist);
        Assert.False(shared.AreTracksLoaded);
        Assert.Empty(shared.Tracks);
        Assert.Equal(2, shared.FolderPaths.Count);
        Assert.Contains(DevicePath.Create(@"\Music\ArtistA\SharedAlbum"), shared.FolderPaths);
        Assert.Contains(DevicePath.Create(@"\Music\ArtistB\SharedAlbum"), shared.FolderPaths);
    }

    /// <summary>
    /// LoadDeviceAlbumTracksAsync が対象アルバムの関連フォルダのみ GetFiles し、
    /// 対応音声ファイルの抽出・PC 側トラック番号優先＋自然順整列・空フォルダ 0 曲確定を行うことを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task LoadDeviceAlbumTracksAsync_複数フォルダ統合アルバムと空フォルダをオンデマンド読込し整列すること()
    {
        // Arrange
        var mockClient = new Mock<IDeviceStorageClient>();
        mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
        mockClient.Setup(c => c.IsConnected).Returns(true);
        mockClient.Setup(c => c.GetFiles(@"\Music\ArtistA\SharedAlbum")).Returns(new[]
        {
            @"\Music\ArtistA\SharedAlbum\10_Tenth.mp3",
            @"\Music\ArtistA\SharedAlbum\cover.jpg",
            @"\Music\ArtistA\SharedAlbum\2_Second.mp3"
        });
        mockClient.Setup(c => c.GetFiles(@"\Music\ArtistB\SharedAlbum")).Returns(new[]
        {
            @"\Music\ArtistB\SharedAlbum\1_First.flac"
        });
        mockClient.Setup(c => c.GetFiles(@"\Music\ArtistC\EmptyAlbum")).Returns(new[]
        {
            @"\Music\ArtistC\EmptyAlbum\readme.txt"
        });

        var sharedAlbum = new DeviceAlbum("SharedAlbum", "Various Artists", @"\Music\ArtistA\SharedAlbum", areTracksLoaded: false);
        sharedAlbum.AddFolderPath(@"\Music\ArtistB\SharedAlbum");
        var emptyAlbum = new DeviceAlbum("EmptyAlbum", "ArtistC", @"\Music\ArtistC\EmptyAlbum", areTracksLoaded: false);

        var sut = new DataTransferApplicationService(new Mock<IDeviceTransferGateway>().Object);

        // Act
        var sharedTracks = await sut.LoadDeviceAlbumTracksAsync(mockClient.Object, sharedAlbum);
        var emptyTracks = await sut.LoadDeviceAlbumTracksAsync(mockClient.Object, emptyAlbum);

        // Assert
        Assert.True(sharedAlbum.AreTracksLoaded);
        Assert.Equal(3, sharedTracks.Count);
        Assert.Equal(new[] { "1_First.flac", "2_Second.mp3", "10_Tenth.mp3" }, sharedTracks.Select(t => t.Title).ToArray());
        Assert.Equal("ArtistB", sharedTracks[0].Artist);
        Assert.Equal("ArtistA", sharedTracks[1].Artist);

        Assert.True(emptyAlbum.AreTracksLoaded);
        Assert.Empty(emptyTracks);
        Assert.Empty(emptyAlbum.Tracks);
    }

    /// <summary>
    /// DeleteDeviceContentAsync が未読み込み（Tracks 空）のアルバムでも FolderPaths から全アルバムフォルダと
    /// 空になった親アーティストフォルダを削除し、ルート境界外・パストラバーサル指定時は例外で拒否することを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task DeleteDeviceContentAsync_未展開アルバムの削除と境界外パスの拒否が正しく機能すること()
    {
        // Arrange
        var deletedDirs = new List<string>();
        var mockClient = new Mock<IDeviceStorageClient>();
        mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
        mockClient.Setup(c => c.IsConnected).Returns(true);
        mockClient.Setup(c => c.DeleteDirectory(It.IsAny<string>(), It.IsAny<bool>()))
            .Callback<string, bool>((path, _) => deletedDirs.Add(path));
        mockClient.Setup(c => c.GetDirectories(It.IsAny<string>())).Returns(Array.Empty<string>());
        mockClient.Setup(c => c.GetFiles(It.IsAny<string>())).Returns(Array.Empty<string>());

        var unloadedAlbum = new DeviceAlbum("SharedAlbum", "Various Artists", @"\Music\ArtistA\SharedAlbum", areTracksLoaded: false);
        unloadedAlbum.AddFolderPath(@"\Music\ArtistB\SharedAlbum");

        var sut = new DataTransferApplicationService(new Mock<IDeviceTransferGateway>().Object);

        // Act
        bool deleted = await sut.DeleteDeviceContentAsync(new DeviceContentDeleteRequest(
            DeviceClient: mockClient.Object,
            Album: unloadedAlbum,
            DeviceRootPath: @"\Music"));

        // Assert: 未展開でも全アルバムフォルダと空になった親アーティストフォルダが削除されること
        Assert.True(deleted);
        Assert.Contains(@"\Music\ArtistA\SharedAlbum", deletedDirs);
        Assert.Contains(@"\Music\ArtistA", deletedDirs);
        Assert.Contains(@"\Music\ArtistB\SharedAlbum", deletedDirs);
        Assert.Contains(@"\Music\ArtistB", deletedDirs);
        Assert.DoesNotContain(@"\Music", deletedDirs);

        // Assert: CN-DEV-INV-001 境界外・パストラバーサル指定時は削除拒否されること
        var outsideAlbum = new DeviceAlbum("Other", "Other", @"\Other\Artist\Album", areTracksLoaded: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.DeleteDeviceContentAsync(
            new DeviceContentDeleteRequest(DeviceClient: mockClient.Object, Album: outsideAlbum, DeviceRootPath: @"\Music")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.DeleteDeviceContentAsync(
            new DeviceContentDeleteRequest(DeviceClient: mockClient.Object, DeviceFilePath: @"\Music\..\Secret\file.mp3", DeviceRootPath: @"\Music")));
    }

    /// <summary>
    /// LoadDeviceAlbumTracksAsync で GetFiles() が例外を送出した場合、例外を握りつぶさず上位へ伝播し、
    /// AreTracksLoaded を false のまま維持して後続リトライで正常取得できることを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task LoadDeviceAlbumTracksAsync_GetFiles失敗時_例外が伝播しAreTracksLoadedがfalseのまま再試行できること()
    {
        // Arrange
        bool shouldFail = true;
        var mockClient = new Mock<IDeviceStorageClient>();
        mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
        mockClient.Setup(c => c.IsConnected).Returns(true);
        mockClient.Setup(c => c.GetFiles(@"\Music\ArtistA\AlbumA"))
            .Returns(() =>
            {
                if (shouldFail)
                {
                    throw new IOException("MTP communication failed");
                }

                return new[] { @"\Music\ArtistA\AlbumA\01.mp3" };
            });

        var album = new DeviceAlbum("AlbumA", "ArtistA", @"\Music\ArtistA\AlbumA", areTracksLoaded: false);
        var sut = new DataTransferApplicationService(new Mock<IDeviceTransferGateway>().Object);

        // Act & Assert 1: 失敗時は例外伝播し AreTracksLoaded は false のまま
        await Assert.ThrowsAsync<IOException>(() => sut.LoadDeviceAlbumTracksAsync(mockClient.Object, album));
        Assert.False(album.AreTracksLoaded);
        Assert.Empty(album.Tracks);

        // Act & Assert 2: 復旧後のリトライで正常読み込み・AreTracksLoaded == true
        shouldFail = false;
        var tracks = await sut.LoadDeviceAlbumTracksAsync(mockClient.Object, album);
        Assert.True(album.AreTracksLoaded);
        var track = Assert.Single(tracks);
        Assert.Equal("01.mp3", track.Title);
    }

    /// <summary>
    /// 複数フォルダを持つアルバムの削除で 2 件目以降に境界外パスが含まれる場合、
    /// 事前一括検証により 1 件目の正常フォルダも一切削除せずに拒否することを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task DeleteDeviceContentAsync_複数フォルダの2件目が境界外パスの場合_1件目も削除せず事前に拒否すること()
    {
        // Arrange
        var deletedDirs = new List<string>();
        var mockClient = new Mock<IDeviceStorageClient>();
        mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
        mockClient.Setup(c => c.IsConnected).Returns(true);
        mockClient.Setup(c => c.DeleteDirectory(It.IsAny<string>(), It.IsAny<bool>()))
            .Callback<string, bool>((path, _) => deletedDirs.Add(path));

        var mixedAlbum = new DeviceAlbum("SharedAlbum", "Various Artists", @"\Music\ArtistA\SharedAlbum", areTracksLoaded: false);
        mixedAlbum.AddFolderPath(@"\Outside\ArtistB\SharedAlbum");

        var sut = new DataTransferApplicationService(new Mock<IDeviceTransferGateway>().Object);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.DeleteDeviceContentAsync(
            new DeviceContentDeleteRequest(DeviceClient: mockClient.Object, Album: mixedAlbum, DeviceRootPath: @"\Music")));
        Assert.Empty(deletedDirs);
    }

    /// <summary>
    /// 転送・逆取り込みで英語生例外（COMException / IOException）が発生した際、
    /// FailedItems.ErrorReason および FatalErrorMessage に生英語が露出せず日本語メッセージが格納され、ロガーへ元例外が記録されることを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ImportAndTransfer_英語生例外発生時_失敗理由と致命的中断文言に生英語を露出せずロガーへ記録すること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_ImportErrTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var album = new DeviceAlbum("Album", "Artist", @"\Music\Artist\Album");
            var track = new DeviceTrack("01_Test.mp3", "Artist", "Album", @"\Music\Artist\Album\01_Test.mp3");

            var comEx = (Exception)Activator.CreateInstance(
                typeof(System.Runtime.InteropServices.COMException),
                "WPD_E_DEVICE_NOT_CONNECTED",
                unchecked((int)0x8007048F))!;
            var mockClient = new Mock<IDeviceStorageClient>();
            mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
            mockClient.Setup(c => c.IsConnected).Returns(true);
            mockClient.Setup(c => c.DownloadFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(comEx);
            mockClient.Setup(c => c.IsFatalTransferException(It.IsAny<string>(), comEx)).Returns(true);

            var mockLogger = new Mock<IAppLogger>();
            var mockRepo = new Mock<IDeviceTransferGateway>();
            var sut = new DataTransferApplicationService(mockRepo.Object, logger: mockLogger.Object);

            // Act
            var summary = await sut.ImportTracksFromDeviceAsync(
                mockClient.Object,
                @"\Music",
                new[] { (album, track) },
                tempRoot);

            // Assert
            Assert.True(summary.WasAbortedByFatalError);
            Assert.NotNull(summary.FatalErrorMessage);
            Assert.Contains("取り込みを中断しました。", summary.FatalErrorMessage);
            Assert.DoesNotContain("WPD_E_DEVICE_NOT_CONNECTED", summary.FatalErrorMessage);

            var failedItem = Assert.Single(summary.FailedItems);
            Assert.Equal(DeviceTransferErrorMessageResolver.MTP_DISCONNECTED_MESSAGE, failedItem.ErrorReason);
            Assert.DoesNotContain("WPD_E_DEVICE_NOT_CONNECTED", failedItem.ErrorReason);
            mockLogger.Verify(l => l.Error(It.IsAny<string>(), comEx), Times.Once);

            // Arrange (通常転送 PC -> MTP で COMException 発生)
            string localTrackPath = Path.Combine(tempRoot, "02_Upload.mp3");
            File.WriteAllText(localTrackPath, "audio-bytes");
            var localTrack = new Track
            {
                Title = "Upload Track",
                Artist = "Artist",
                Album = "Album",
                FilePath = localTrackPath,
            };

            mockClient.Setup(c => c.DirectoryExists(It.IsAny<string>())).Returns(true);
            mockClient.Setup(c => c.FileExists(It.IsAny<string>())).Returns(false);
            mockClient.Setup(c => c.UploadFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(comEx);

            // Act (通常転送)
            var transferSummary = await sut.TransferTracksAsync(
                new DeviceTransferRequest([localTrack], @"\Music", TargetDevice: mockClient.Object));

            // Assert (通常転送)
            Assert.True(transferSummary.WasAbortedByFatalError);
            Assert.NotNull(transferSummary.FatalErrorMessage);
            Assert.Contains("転送を中断しました。", transferSummary.FatalErrorMessage);
            Assert.DoesNotContain("WPD_E_DEVICE_NOT_CONNECTED", transferSummary.FatalErrorMessage);

            var transferFailedItem = Assert.Single(transferSummary.FailedItems);
            Assert.Equal(DeviceTransferErrorMessageResolver.MTP_DISCONNECTED_MESSAGE, transferFailedItem.ErrorReason);
            Assert.DoesNotContain("WPD_E_DEVICE_NOT_CONNECTED", transferFailedItem.ErrorReason);
            mockLogger.Verify(l => l.Error(It.IsAny<string>(), comEx), Times.Exactly(2));
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// MTP 通常転送中に Media Foundation 起因の COMException（0xC00Dxxxx、直接およびネスト）が音声変換で発生しても、
    /// 全体転送を中断せず該当曲のみ失敗記録して後続曲の転送を継続することを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task TransferTracksAsync_MTP変換でMediaFoundation起因COMException発生時_1曲失敗記録して後続曲の転送を継続すること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_MtpMfContinue_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            string track1Path = Path.Combine(tempRoot, "01_BrokenDirect.flac");
            string track2Path = Path.Combine(tempRoot, "02_BrokenNested.flac");
            string track3Path = Path.Combine(tempRoot, "03_Valid.mp3");
            File.WriteAllText(track1Path, "broken-flac-1");
            File.WriteAllText(track2Path, "broken-flac-2");
            File.WriteAllText(track3Path, "valid-mp3");

            var track1 = new Track { Title = "Broken Direct", Artist = "Artist", Album = "Album", FilePath = track1Path };
            var track2 = new Track { Title = "Broken Nested", Artist = "Artist", Album = "Album", FilePath = track2Path };
            var track3 = new Track { Title = "Valid Song", Artist = "Artist", Album = "Album", FilePath = track3Path };

            var mfDirect = (Exception)Activator.CreateInstance(
                typeof(System.Runtime.InteropServices.COMException),
                "MF_E_UNSUPPORTED_BYTESTREAM_TYPE",
                unchecked((int)0xC00D36B4))!;
            var mfNested = new InvalidOperationException(
                "Audio transcode failed",
                (Exception)Activator.CreateInstance(
                    typeof(System.Runtime.InteropServices.COMException),
                    "MF_E_INVALIDMEDIATYPE",
                    unchecked((int)0xC00D36B4))!);

            var uploadedDestinations = new List<string>();
            var mockClient = new Mock<IDeviceStorageClient>();
            mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
            mockClient.Setup(c => c.IsConnected).Returns(true);
            mockClient.Setup(c => c.DirectoryExists(It.IsAny<string>())).Returns(true);
            mockClient.Setup(c => c.FileExists(It.IsAny<string>())).Returns(false);
            mockClient.Setup(c => c.GetFiles(It.IsAny<string>())).Returns(Array.Empty<string>());
            mockClient.Setup(c => c.UploadFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<string, string, CancellationToken>((_, dest, _) => uploadedDestinations.Add(dest))
                .Returns(Task.CompletedTask);
            mockClient.Setup(c => c.IsFatalTransferException(It.IsAny<string>(), It.IsAny<Exception>()))
                .Returns<string, Exception>((_, ex) => !mockClient.Object.IsConnected || DeviceTransferErrorMessageResolver.IsDeviceDisconnectionException(ex));

            var mockTranscoder = new Mock<IAudioTranscodeService>();
            mockTranscoder.Setup(t => t.NeedsTranscode(It.IsAny<string>(), It.IsAny<AudioTranscodeOptions>()))
                .Returns<string, AudioTranscodeOptions>((p, _) => p.EndsWith(".flac", StringComparison.OrdinalIgnoreCase));
            mockTranscoder.Setup(t => t.ResolveTargetFileName(It.IsAny<string>(), It.IsAny<AudioTranscodeOptions>()))
                .Returns<string, AudioTranscodeOptions>((p, _) => Path.GetFileName(p));
            mockTranscoder.Setup(t => t.PrepareForTransferAsync(track1Path, It.IsAny<AudioTranscodeOptions>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(mfDirect);
            mockTranscoder.Setup(t => t.PrepareForTransferAsync(track2Path, It.IsAny<AudioTranscodeOptions>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(mfNested);
            mockTranscoder.Setup(t => t.PrepareForTransferAsync(track3Path, It.IsAny<AudioTranscodeOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(TranscodedAudioResult.Passthrough(track3Path));

            var mockRepo = new Mock<IDeviceTransferGateway>();
            var sut = new DataTransferApplicationService(mockRepo.Object, audioTranscodeService: mockTranscoder.Object);

            // Act
            var summary = await sut.TransferTracksAsync(
                new DeviceTransferRequest(
                    new[] { track1, track2, track3 },
                    @"\Music",
                    TranscodeOptions: new AudioTranscodeOptions { ConvertFlacToMp3 = true },
                    TargetDevice: mockClient.Object));

            // Assert
            Assert.False(summary.WasAbortedByFatalError);
            Assert.Null(summary.FatalErrorMessage);
            Assert.Equal(1, summary.SuccessCount);
            Assert.Equal(2, summary.FailedItems.Count);
            Assert.All(summary.FailedItems, item => Assert.Equal(DeviceTransferErrorMessageResolver.TRANSCODE_FAILED_MESSAGE, item.ErrorReason));
            Assert.Single(uploadedDestinations);
            Assert.EndsWith("03_Valid.mp3", uploadedDestinations[0], StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// MTP 逆取り込み中に Media Foundation 起因の COMException（0xC00Dxxxx）が発生しても全体取り込みを中断せず後続曲を継続し、
    /// MTP 通信切断系 COMException 発生時は安全中断することを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ImportTracksFromDeviceAsync_MTPでMediaFoundation起因COMException発生時_後続曲を継続し切断時のみ中断すること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_MtpImportMf_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var album = new DeviceAlbum("Album", "Artist", @"\Music\Artist\Album");
            var track1 = new DeviceTrack("01_MfError.m4a", "Artist", "Album", @"\Music\Artist\Album\01_MfError.m4a");
            var track2 = new DeviceTrack("02_Valid.mp3", "Artist", "Album", @"\Music\Artist\Album\02_Valid.mp3");
            var track3 = new DeviceTrack("03_Disconnect.mp3", "Artist", "Album", @"\Music\Artist\Album\03_Disconnect.mp3");
            var track4 = new DeviceTrack("04_NotExecuted.mp3", "Artist", "Album", @"\Music\Artist\Album\04_NotExecuted.mp3");

            var mfEx = (Exception)Activator.CreateInstance(
                typeof(System.Runtime.InteropServices.COMException),
                "MF_E_UNSUPPORTED_BYTESTREAM_TYPE",
                unchecked((int)0xC00D36B4))!;
            var disconnectEx = (Exception)Activator.CreateInstance(
                typeof(System.Runtime.InteropServices.COMException),
                "WPD_E_DEVICE_NOT_CONNECTED",
                unchecked((int)0x8007048F))!;
            var downloadedPaths = new List<string>();

            var mockClient = new Mock<IDeviceStorageClient>();
            mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
            mockClient.Setup(c => c.IsConnected).Returns(true);
            mockClient.Setup(c => c.FileExists(It.IsAny<string>())).Returns(true);
            mockClient.Setup(c => c.DownloadFileAsync(track1.Path, It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(mfEx);
            mockClient.Setup(c => c.DownloadFileAsync(track2.Path, It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<string, string, CancellationToken>((_, dest, _) => downloadedPaths.Add(dest))
                .Returns(Task.CompletedTask);
            mockClient.Setup(c => c.DownloadFileAsync(track3.Path, It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(disconnectEx);
            mockClient.Setup(c => c.DownloadFileAsync(track4.Path, It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<string, string, CancellationToken>((_, dest, _) => downloadedPaths.Add(dest))
                .Returns(Task.CompletedTask);
            mockClient.Setup(c => c.IsFatalTransferException(It.IsAny<string>(), It.IsAny<Exception>()))
                .Returns<string, Exception>((_, ex) => !mockClient.Object.IsConnected || DeviceTransferErrorMessageResolver.IsDeviceDisconnectionException(ex));

            var sut = new DataTransferApplicationService(new Mock<IDeviceTransferGateway>().Object);

            // Act
            var summary = await sut.ImportTracksFromDeviceAsync(
                mockClient.Object,
                @"\Music",
                new[] { (album, track1), (album, track2), (album, track3), (album, track4) },
                tempRoot);

            // Assert: 1 曲目（MF 起因 COMException）は個別エラーとして継続し 2 曲目が成功、3 曲目（切断系 COMException）で安全中断し 4 曲目は未実行
            Assert.True(summary.WasAbortedByFatalError);
            Assert.NotNull(summary.FatalErrorMessage);
            Assert.Contains("取り込みを中断しました。", summary.FatalErrorMessage);
            Assert.Equal(1, summary.SuccessCount);
            Assert.Equal(2, summary.FailedItems.Count);
            Assert.Equal(DeviceTransferErrorMessageResolver.TRANSCODE_FAILED_MESSAGE, summary.FailedItems[0].ErrorReason);
            Assert.Equal(DeviceTransferErrorMessageResolver.MTP_DISCONNECTED_MESSAGE, summary.FailedItems[1].ErrorReason);
            Assert.Single(downloadedPaths);
            mockClient.Verify(
                c => c.DownloadFileAsync(track4.Path, It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// TransferTracksAsync（FileSystem）で DeviceRootPath 境界外パス、.. トラバーサルを含む転送先、
    /// または生成された destPath にトラバーサルが含まれる場合、1 ファイルも書き込まず InvalidOperationException で拒否することを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task TransferTracksAsync_FileSystemでルート境界外またはトラバーサル指定時_1ファイルも書き込まず拒否すること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_FsBoundary_{Guid.NewGuid():N}");
        string deviceRoot = Path.Combine(tempRoot, "Device");
        string siblingPrefixDir = Path.Combine(tempRoot, "Device2");
        string outsideDir = Path.Combine(tempRoot, "Outside");
        Directory.CreateDirectory(deviceRoot);
        Directory.CreateDirectory(siblingPrefixDir);
        Directory.CreateDirectory(outsideDir);

        try
        {
            string trackPath = Path.Combine(tempRoot, "01_Test.mp3");
            File.WriteAllText(trackPath, "audio-bytes");
            var track = new Track { Title = "Test", Artist = "Artist", Album = "Album", FilePath = trackPath };

            var mockClient = new Mock<IDeviceStorageClient>();
            mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.FileSystem);
            mockClient.Setup(c => c.IsConnected).Returns(true);
            mockClient.Setup(c => c.DirectoryExists(It.IsAny<string>())).Returns(false);
            mockClient.Setup(c => c.GetFiles(It.IsAny<string>())).Returns(Array.Empty<string>());

            var sut = new DataTransferApplicationService(new Mock<IDeviceTransferGateway>().Object);

            // Act & Assert 1: 境界外ディレクトリ
            await Assert.ThrowsAsync<InvalidOperationException>(() => sut.TransferTracksAsync(
                new DeviceTransferRequest(
                    new[] { track },
                    outsideDir,
                    TargetDevice: mockClient.Object,
                    DeviceRootPath: deviceRoot)));

            // Act & Assert 2: プレフィックス一致の兄弟ディレクトリ
            await Assert.ThrowsAsync<InvalidOperationException>(() => sut.TransferTracksAsync(
                new DeviceTransferRequest(
                    new[] { track },
                    siblingPrefixDir,
                    TargetDevice: mockClient.Object,
                    DeviceRootPath: deviceRoot)));

            // Act & Assert 3: 転送先パスに .. トラバーサルを含む
            await Assert.ThrowsAsync<InvalidOperationException>(() => sut.TransferTracksAsync(
                new DeviceTransferRequest(
                    new[] { track },
                    Path.Combine(deviceRoot, "..", "Outside"),
                    TargetDevice: mockClient.Object,
                    DeviceRootPath: deviceRoot)));

            // Act & Assert 4: destPath 生成時に .. トラバーサルが混入
            var evilTranscoder = new Mock<IAudioTranscodeService>();
            evilTranscoder.Setup(t => t.ResolveTargetFileName(It.IsAny<string>(), It.IsAny<AudioTranscodeOptions>()))
                .Returns(@"..\..\evil.mp3");
            var sutWithEvilTranscoder = new DataTransferApplicationService(
                new Mock<IDeviceTransferGateway>().Object,
                audioTranscodeService: evilTranscoder.Object);

            await Assert.ThrowsAsync<InvalidOperationException>(() => sutWithEvilTranscoder.TransferTracksAsync(
                new DeviceTransferRequest(
                    new[] { track },
                    deviceRoot,
                    TargetDevice: mockClient.Object,
                    DeviceRootPath: deviceRoot)));

            mockClient.Verify(c => c.CreateDirectory(It.IsAny<string>()), Times.Never);
            mockClient.Verify(
                c => c.UploadFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// TransferTracksAsync（MTP）で DeviceRootPath 境界外パス、.. トラバーサルを含む転送先、
    /// または生成された destPath にトラバーサルが含まれる場合、1 ファイルも書き込まず InvalidOperationException で拒否することを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task TransferTracksAsync_MTPでルート境界外またはトラバーサル指定時_1ファイルも書き込まず拒否すること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_MtpBoundary_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            string trackPath = Path.Combine(tempRoot, "01_Test.mp3");
            File.WriteAllText(trackPath, "audio-bytes");
            var track = new Track { Title = "Test", Artist = "Artist", Album = "Album", FilePath = trackPath };

            var mockClient = new Mock<IDeviceStorageClient>();
            mockClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
            mockClient.Setup(c => c.IsConnected).Returns(true);
            mockClient.Setup(c => c.DirectoryExists(It.IsAny<string>())).Returns(false);
            mockClient.Setup(c => c.GetFiles(It.IsAny<string>())).Returns(Array.Empty<string>());

            var sut = new DataTransferApplicationService(new Mock<IDeviceTransferGateway>().Object);

            // Act & Assert 1: 境界外パス
            await Assert.ThrowsAsync<InvalidOperationException>(() => sut.TransferTracksAsync(
                new DeviceTransferRequest(
                    new[] { track },
                    @"\Other",
                    TargetDevice: mockClient.Object,
                    DeviceRootPath: @"\Music")));

            // Act & Assert 2: プレフィックス一致の別ディレクトリ
            await Assert.ThrowsAsync<InvalidOperationException>(() => sut.TransferTracksAsync(
                new DeviceTransferRequest(
                    new[] { track },
                    @"\Music2",
                    TargetDevice: mockClient.Object,
                    DeviceRootPath: @"\Music")));

            // Act & Assert 3: .. トラバーサルを含む転送先
            await Assert.ThrowsAsync<InvalidOperationException>(() => sut.TransferTracksAsync(
                new DeviceTransferRequest(
                    new[] { track },
                    @"\Music\..\Other",
                    TargetDevice: mockClient.Object,
                    DeviceRootPath: @"\Music")));

            // Act & Assert 4: destPath 生成時に .. トラバーサルが混入
            var evilTranscoder = new Mock<IAudioTranscodeService>();
            evilTranscoder.Setup(t => t.ResolveTargetFileName(It.IsAny<string>(), It.IsAny<AudioTranscodeOptions>()))
                .Returns(@"..\..\evil.mp3");
            var sutWithEvilTranscoder = new DataTransferApplicationService(
                new Mock<IDeviceTransferGateway>().Object,
                audioTranscodeService: evilTranscoder.Object);

            await Assert.ThrowsAsync<InvalidOperationException>(() => sutWithEvilTranscoder.TransferTracksAsync(
                new DeviceTransferRequest(
                    new[] { track },
                    @"\Music",
                    TargetDevice: mockClient.Object,
                    DeviceRootPath: @"\Music")));

            mockClient.Verify(c => c.CreateDirectory(It.IsAny<string>()), Times.Never);
            mockClient.Verify(
                c => c.UploadFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    /// <summary>
    /// TransferTracksAsync でデバイスルート直下およびルート配下サブフォルダを指定した場合、
    /// FileSystem / MTP 双方で正常に転送が完了することを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task TransferTracksAsync_デバイスルート直下およびルート配下サブフォルダ指定時_FileSystemとMTP双方で正常転送できること()
    {
        // Arrange
        string tempRoot = Path.Combine(Path.GetTempPath(), $"AE_ValidBoundary_{Guid.NewGuid():N}");
        string fsRoot = Path.Combine(tempRoot, "FsDevice");
        string fsSub = Path.Combine(fsRoot, "Music");
        Directory.CreateDirectory(fsSub);

        try
        {
            string trackPath = Path.Combine(tempRoot, "01_Valid.mp3");
            File.WriteAllText(trackPath, "audio-bytes");
            var track = new Track { Title = "Valid", Artist = "Artist", Album = "Album", FilePath = trackPath };

            var sut = new DataTransferApplicationService(new Mock<IDeviceTransferGateway>().Object);

            // FileSystem: ルート直下 & サブフォルダ
            var fsUploads = new List<string>();
            var mockFsClient = new Mock<IDeviceStorageClient>();
            mockFsClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.FileSystem);
            mockFsClient.Setup(c => c.IsConnected).Returns(true);
            mockFsClient.Setup(c => c.DirectoryExists(It.IsAny<string>())).Returns(true);
            mockFsClient.Setup(c => c.GetFiles(It.IsAny<string>())).Returns(Array.Empty<string>());
            mockFsClient.Setup(c => c.UploadFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<string, string, CancellationToken>((_, dest, _) => fsUploads.Add(dest))
                .Returns(Task.CompletedTask);

            var fsRootSummary = await sut.TransferTracksAsync(new DeviceTransferRequest(
                new[] { track },
                fsRoot,
                TargetDevice: mockFsClient.Object,
                DeviceRootPath: fsRoot));
            var fsSubSummary = await sut.TransferTracksAsync(new DeviceTransferRequest(
                new[] { track },
                fsSub,
                TargetDevice: mockFsClient.Object,
                DeviceRootPath: fsRoot));

            Assert.Equal(1, fsRootSummary.SuccessCount);
            Assert.Equal(1, fsSubSummary.SuccessCount);
            Assert.Contains(Path.Combine(fsRoot, "Artist", "Album", "01_Valid.mp3"), fsUploads);
            Assert.Contains(Path.Combine(fsSub, "Artist", "Album", "01_Valid.mp3"), fsUploads);

            // MTP: ルート直下 (\) & サブフォルダ (\Music)
            var mtpUploads = new List<string>();
            var mockMtpClient = new Mock<IDeviceStorageClient>();
            mockMtpClient.Setup(c => c.Kind).Returns(ConnectedDeviceKind.Mtp);
            mockMtpClient.Setup(c => c.IsConnected).Returns(true);
            mockMtpClient.Setup(c => c.DirectoryExists(It.IsAny<string>())).Returns(true);
            mockMtpClient.Setup(c => c.GetFiles(It.IsAny<string>())).Returns(Array.Empty<string>());
            mockMtpClient.Setup(c => c.UploadFileAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<string, string, CancellationToken>((_, dest, _) => mtpUploads.Add(dest))
                .Returns(Task.CompletedTask);

            var mtpRootSummary = await sut.TransferTracksAsync(new DeviceTransferRequest(
                new[] { track },
                @"\",
                TargetDevice: mockMtpClient.Object,
                DeviceRootPath: @"\"));
            var mtpSubSummary = await sut.TransferTracksAsync(new DeviceTransferRequest(
                new[] { track },
                @"\Music",
                TargetDevice: mockMtpClient.Object,
                DeviceRootPath: @"\"));

            Assert.Equal(1, mtpRootSummary.SuccessCount);
            Assert.Equal(1, mtpSubSummary.SuccessCount);
            Assert.Contains(@"\Artist\Album\01_Valid.mp3", mtpUploads);
            Assert.Contains(@"\Music\Artist\Album\01_Valid.mp3", mtpUploads);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }
}
