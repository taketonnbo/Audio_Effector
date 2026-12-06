using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using Moq;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// <see cref="EqualizerAutoSwitchService"/> の優先順位ルール（スマートタグ ＞ ジャンル ＞ 出力デバイス）・OFF 無介入・削除済みプリセットフォールバックを検証するテストクラス
/// </summary>
public sealed class EqualizerAutoSwitchServiceTests
{
    private static Track CreateTrack(string path, string genre)
    {
        return new Track
        {
            FilePath = path,
            Title = "Test Track",
            Artist = "Test Artist",
            Album = "Test Album",
            Genre = genre
        };
    }

    /// <summary>
    /// スマートタグ・ジャンル・出力デバイスのすべてに一致ルールがある場合、優先順位 1 位のスマートタグが適用されることを検証します。
    /// </summary>
    [Fact]
    public async Task EvaluateAndApplyAsync_全ルール一致時_スマートタグ優先ルールが適用されること()
    {
        // Arrange
        var engineMock = new Mock<IAudioEngine>();
        var settingsRepoMock = new Mock<ISettingsRepository>();
        var eventBus = new InMemoryEventBus();
        var eqService = new EqualizerApplicationService(engineMock.Object, settingsRepoMock.Object, eventBus);

        var settings = AppSettings.Default.WithEqualizer(eq => eq
            .WithEnableAutoSwitch(true)
            .WithTagPresetMappings(new Dictionary<string, string> { ["LateNight"] = "Jazz" })
            .WithGenrePresetMappings(new Dictionary<string, string> { ["Rock"] = "Rock" })
            .WithDevicePresetMappings(new Dictionary<string, string> { ["Headphones"] = "Bass Boost" }));
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(settings);

        var track = CreateTrack(@"C:\Music\track1.flac", "Rock");
        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(track.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync([TagName.From("LateNight")]);

        var monitorMock = new Mock<IAudioOutputDeviceMonitor>();
        monitorMock.Setup(m => m.GetDefaultOutputDevice()).Returns(new AudioOutputDeviceInfo("dev-1", "Headphones"));

        using var sut = new EqualizerAutoSwitchService(eqService, settingsServiceMock.Object, tagRepoMock.Object, monitorMock.Object);

        // Act
        var status = await sut.EvaluateAndApplyAsync(track);

        // Assert
        Assert.Equal(EqualizerAutoSwitchReason.SmartTag, status.Reason);
        Assert.Equal("Jazz", status.AppliedPresetName);
        Assert.Equal("Jazz", eqService.CurrentPreset.Name);
        engineMock.Verify(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// タグの紐づけ先プリセットが削除済みだった場合、クラッシュせず次優先順位（ジャンル → 出力デバイス）へフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public async Task EvaluateAndApplyAsync_削除済みプリセット参照時_安全に次優先順位へフォールバックすること()
    {
        // Arrange
        var engineMock = new Mock<IAudioEngine>();
        var settingsRepoMock = new Mock<ISettingsRepository>();
        var eqService = new EqualizerApplicationService(engineMock.Object, settingsRepoMock.Object, new InMemoryEventBus());

        var settings = AppSettings.Default.WithEqualizer(eq => eq
            .WithEnableAutoSwitch(true)
            .WithTagPresetMappings(new Dictionary<string, string> { ["DeletedTag"] = "NonExistentPreset" })
            .WithGenrePresetMappings(new Dictionary<string, string> { ["Pop"] = "Pop" })
            .WithDevicePresetMappings(new Dictionary<string, string> { ["Speakers"] = "Classic" }));
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(settings);

        var track = CreateTrack(@"C:\Music\track2.mp3", "Pop");
        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(track.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync([TagName.From("DeletedTag")]);

        var monitorMock = new Mock<IAudioOutputDeviceMonitor>();
        monitorMock.Setup(m => m.GetDefaultOutputDevice()).Returns(new AudioOutputDeviceInfo("dev-2", "Speakers"));

        using var sut = new EqualizerAutoSwitchService(eqService, settingsServiceMock.Object, tagRepoMock.Object, monitorMock.Object);

        // Act
        var status = await sut.EvaluateAndApplyAsync(track);

        // Assert
        Assert.Equal(EqualizerAutoSwitchReason.Genre, status.Reason);
        Assert.Equal("Pop", status.AppliedPresetName);
        Assert.Equal("Pop", eqService.CurrentPreset.Name);
    }

    /// <summary>
    /// タグ・ジャンルが一致しない場合、出力デバイス紐づけルールに従ってプリセットが適用されることを検証します。
    /// </summary>
    [Fact]
    public async Task EvaluateAndApplyAsync_タグとジャンル不一致時_出力デバイスルールが適用されること()
    {
        // Arrange
        var engineMock = new Mock<IAudioEngine>();
        var eqService = new EqualizerApplicationService(engineMock.Object, Mock.Of<ISettingsRepository>(), new InMemoryEventBus());

        var settings = AppSettings.Default.WithEqualizer(eq => eq
            .WithEnableAutoSwitch(true)
            .WithDevicePresetMappings(new Dictionary<string, string> { ["DAC-01"] = "Vocal" }));
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(settings);

        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<TagName>());

        var monitorMock = new Mock<IAudioOutputDeviceMonitor>();
        monitorMock.Setup(m => m.GetDefaultOutputDevice()).Returns(new AudioOutputDeviceInfo("id-dac", "DAC-01"));

        using var sut = new EqualizerAutoSwitchService(eqService, settingsServiceMock.Object, tagRepoMock.Object, monitorMock.Object);

        // Act
        var status = await sut.EvaluateAndApplyAsync(CreateTrack(@"C:\Music\track3.wav", "Ambient"));

        // Assert
        Assert.Equal(EqualizerAutoSwitchReason.OutputDevice, status.Reason);
        Assert.Equal("Vocal", status.AppliedPresetName);
        Assert.Equal("Vocal", eqService.CurrentPreset.Name);
    }

    /// <summary>
    /// 自動切替が OFF の場合、ルールに一致するトラックやデバイスであってもプリセットを変更せず無介入であることを検証します。
    /// </summary>
    [Fact]
    public async Task EvaluateAndApplyAsync_自動切替OFF時_プリセットを自動変更しないこと()
    {
        // Arrange
        var engineMock = new Mock<IAudioEngine>();
        var eqService = new EqualizerApplicationService(engineMock.Object, Mock.Of<ISettingsRepository>(), new InMemoryEventBus());

        var settings = AppSettings.Default.WithEqualizer(eq => eq
            .WithEnableAutoSwitch(false)
            .WithGenrePresetMappings(new Dictionary<string, string> { ["Rock"] = "Rock" }));
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(settings);

        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<TagName>());

        using var sut = new EqualizerAutoSwitchService(eqService, settingsServiceMock.Object, tagRepoMock.Object);

        // Act
        var status = await sut.EvaluateAndApplyAsync(CreateTrack(@"C:\Music\rock.flac", "Rock"));

        // Assert
        Assert.False(status.IsEnabled);
        Assert.Equal(EqualizerAutoSwitchReason.None, status.Reason);
        Assert.Null(status.AppliedPresetName);
        engineMock.Verify(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// 曲停止（TrackChanged(null)）時に前回のトラック情報がクリアされ、出力デバイスルールへフォールバックすること、
    /// および Dispose 後はイベント発火しても無介入であることを検証します。
    /// </summary>
    [Fact]
    public async Task TrackChangedおよびDispose_曲停止で前曲情報がクリアされDispose後は無介入であること()
    {
        // Arrange
        var engineMock = new Mock<IAudioEngine>();
        var eqService = new EqualizerApplicationService(engineMock.Object, Mock.Of<ISettingsRepository>(), new InMemoryEventBus());
        var settings = AppSettings.Default.WithEqualizer(eq => eq
            .WithEnableAutoSwitch(true)
            .WithGenrePresetMappings(new Dictionary<string, string> { ["Rock"] = "Rock" })
            .WithDevicePresetMappings(new Dictionary<string, string> { ["Speakers"] = "Classic" }));
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(settings);
        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<TagName>());
        var monitorMock = new Mock<IAudioOutputDeviceMonitor>();
        monitorMock.Setup(m => m.GetDefaultOutputDevice()).Returns(new AudioOutputDeviceInfo("dev-sp", "Speakers"));
        var audioServiceMock = new Mock<IAudioService>();

        var sut = new EqualizerAutoSwitchService(
            eqService,
            settingsServiceMock.Object,
            tagRepoMock.Object,
            monitorMock.Object,
            audioServiceMock.Object);

        // Act 1: Rock 曲再生
        var trackStatus = await sut.EvaluateAndApplyAsync(CreateTrack(@"C:\Music\rock.mp3", "Rock"));
        Assert.Equal("Rock", trackStatus.AppliedPresetName);

        // Act 2: TrackChanged(null) で曲停止を通知
        var stopTcs = new TaskCompletionSource<EqualizerAutoSwitchStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        sut.StatusChanged += (_, s) => stopTcs.TrySetResult(s);
        audioServiceMock.Raise(a => a.TrackChanged += null!, (Track?)null!);
        var stoppedStatus = await stopTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));

        // Assert 2: 前曲のジャンルが残留せず出力デバイスルール（Classic）へ切り替わること
        Assert.Equal(string.Empty, stoppedStatus.CurrentTrackGenre);
        Assert.Equal(EqualizerAutoSwitchReason.OutputDevice, stoppedStatus.Reason);
        Assert.Equal("Classic", stoppedStatus.AppliedPresetName);

        // Act 3: Dispose 後にイベント発火しても例外・再評価されないこと
        sut.Dispose();
        var ex = Record.Exception(() => monitorMock.Raise(m => m.DefaultOutputDeviceChanged += null!, monitorMock.Object, new AudioOutputDeviceInfo("dev-2", "Other")));
        Assert.Null(ex);
    }
}
