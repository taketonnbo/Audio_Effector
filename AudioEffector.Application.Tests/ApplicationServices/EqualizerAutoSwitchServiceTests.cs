using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Application.Events;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using Moq;
using Xunit;

namespace AudioEffector.Application.Tests.ApplicationServices;

/// <summary>
/// <see cref="EqualizerAutoSwitchService"/> の優先順位ルール（スマートタグ ＞ ジャンル ＞ 出力デバイス）・OFF 無介入・削除済みプリセットフォールバックを検証するテストクラス
/// </summary>
[Trait("Category", "Unit")]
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

    /// <summary>
    /// 明示的な出力デバイスが設定されておりアクティブな場合は、OS 既定デバイスではなく指定デバイスで自動切替ルールが評価され、
    /// 未接続時は OS 既定デバイスへフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public async Task EvaluateAndApplyAsync_明示出力デバイス指定時_アクティブなら指定デバイス優先で未接続時は既定デバイスへフォールバックすること()
    {
        // Arrange
        var activeDevices = new List<AudioOutputDeviceInfo>
        {
            new("dev-default", "Speakers"),
            new("dev-dac", "USB DAC")
        };

        var currentSettings = AppSettings.Default
            .WithPlayback(p => p.WithOutputDevice("dev-dac", "USB DAC"))
            .WithEqualizer(eq => eq
                .WithEnableAutoSwitch(true)
                .WithDevicePresetMappings(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["USB DAC"] = "Jazz",
                    ["Speakers"] = "Flat"
                }));

        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => currentSettings);

        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<TagName>());

        var monitorMock = new Mock<IAudioOutputDeviceMonitor>();
        monitorMock.Setup(m => m.GetDefaultOutputDevice())
            .Returns(new AudioOutputDeviceInfo("dev-default", "Speakers"));
        monitorMock.Setup(m => m.GetActiveOutputDevices())
            .Returns(() => activeDevices);

        var engineMock = new Mock<IAudioEngine>();
        var settingsRepoMock = new Mock<ISettingsRepository>();
        var eventBus = new InMemoryEventBus();
        var eqService = new EqualizerApplicationService(engineMock.Object, settingsRepoMock.Object, eventBus);
        var audioServiceMock = new Mock<IAudioService>();
        using var sut = new EqualizerAutoSwitchService(
            eqService,
            settingsServiceMock.Object,
            tagRepoMock.Object,
            monitorMock.Object,
            audioServiceMock.Object);

        // Act 1: 明示指定デバイス（USB DAC）が接続中
        var dacStatus = await sut.EvaluateAndApplyAsync();

        // Assert 1: OS 既定（Speakers）ではなく USB DAC が評価対象となること
        Assert.Equal("USB DAC", dacStatus.CurrentDeviceName);
        Assert.Equal(EqualizerAutoSwitchReason.OutputDevice, dacStatus.Reason);
        Assert.Equal("Jazz", dacStatus.AppliedPresetName);

        // Act 2: USB DAC を取り外し（アクティブ一覧から除外）
        activeDevices.RemoveAll(d => d.DeviceId == "dev-dac");
        var fallbackStatus = await sut.EvaluateAndApplyAsync();

        // Assert 2: システム既定（Speakers）へフォールバックして評価されること
        Assert.Equal("Speakers", fallbackStatus.CurrentDeviceName);
        Assert.Equal(EqualizerAutoSwitchReason.OutputDevice, fallbackStatus.Reason);
        Assert.Equal("Flat", fallbackStatus.AppliedPresetName);
    }

    /// <summary>
    /// SettingsFileDocument で OutputDeviceId / OutputDeviceName の往復保存および未定義旧 JSON からの互換読み込みができることを検証します。
    /// </summary>
    [Fact]
    public void SettingsFileDocument_出力デバイス設定の往復シリアライズと旧JSON互換読み込みが正常に動作すること()
    {
        // Arrange: 旧形式 JSON（OutputDeviceId / OutputDeviceName なし）
        const string legacyJson = """{"Settings":{"Volume":0.8,"SampleRate":48000},"Values":{}}""";

        // Act 1: 旧形式読み込み
        var legacyDoc = SettingsFileDocument.Parse(legacyJson);
        var legacyDomain = legacyDoc.ToDomainSettings();

        // Assert 1: 未定義時はシステム既定（null）になること
        Assert.Null(legacyDomain.Playback.OutputDeviceId);
        Assert.Null(legacyDomain.Playback.OutputDeviceName);

        // Act 2: 出力デバイス設定を適用してシリアライズ・再パース
        var updatedDomain = legacyDomain.WithPlayback(p => p.WithOutputDevice("dev-usb-dac", "USB DAC Pro"));
        var saveDoc = new SettingsFileDocument();
        saveDoc.ApplyDomainSettings(updatedDomain);
        string serialized = System.Text.Json.JsonSerializer.Serialize(saveDoc, SettingsFileDocument.SerializerOptions);
        var roundTripped = SettingsFileDocument.Parse(serialized).ToDomainSettings();

        // Assert 2: OutputDeviceId / OutputDeviceName が保持されること
        Assert.Equal("dev-usb-dac", roundTripped.Playback.OutputDeviceId);
        Assert.Equal("USB DAC Pro", roundTripped.Playback.OutputDeviceName);
    }

    /// <summary>
    /// タグ別プリセットマッピングおよび SettingsFileDocument 往復保存が、タグ名の大文字・小文字を区別して独立評価・保持されることを検証します。
    /// </summary>
    [Fact]
    public async Task EvaluateAndApplyAsync_タグマッピング大小文字区別_別プリセット適用および不一致時フォールバックすること()
    {
        // Arrange
        var engineMock = new Mock<IAudioEngine>();
        var eqService = new EqualizerApplicationService(engineMock.Object, Mock.Of<ISettingsRepository>(), new InMemoryEventBus());

        var initialSettings = AppSettings.Default.WithEqualizer(eq => eq
            .WithEnableAutoSwitch(true)
            .WithTagPresetMappings(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Chill"] = "Jazz",
                ["chill"] = "Rock"
            })
            .WithGenrePresetMappings(new Dictionary<string, string> { ["Pop"] = "Pop" }));

        // SettingsFileDocument 往復シリアライズでも大小別キーが共存保持されること
        var saveDoc = new SettingsFileDocument();
        saveDoc.ApplyDomainSettings(initialSettings);
        string json = System.Text.Json.JsonSerializer.Serialize(saveDoc, SettingsFileDocument.SerializerOptions);
        var roundTripped = SettingsFileDocument.Parse(json).ToDomainSettings();
        Assert.Equal(2, roundTripped.Equalizer.TagPresetMappings.Count);
        Assert.Equal("Jazz", roundTripped.Equalizer.TagPresetMappings["Chill"]);
        Assert.Equal("Rock", roundTripped.Equalizer.TagPresetMappings["chill"]);

        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(roundTripped);

        var trackUpper = CreateTrack(@"C:\Music\upper.flac", "Pop");
        var trackLower = CreateTrack(@"C:\Music\lower.flac", "Pop");
        var trackMismatch = CreateTrack(@"C:\Music\mismatch.flac", "Pop");

        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(trackUpper.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync([TagName.From("Chill")]);
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(trackLower.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync([TagName.From("chill")]);
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(trackMismatch.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync([TagName.From("CHILL")]);

        using var sut = new EqualizerAutoSwitchService(eqService, settingsServiceMock.Object, tagRepoMock.Object);

        // Act
        var upperStatus = await sut.EvaluateAndApplyAsync(trackUpper);
        var lowerStatus = await sut.EvaluateAndApplyAsync(trackLower);
        var mismatchStatus = await sut.EvaluateAndApplyAsync(trackMismatch);

        // Assert
        Assert.Equal(EqualizerAutoSwitchReason.SmartTag, upperStatus.Reason);
        Assert.Equal("Jazz", upperStatus.AppliedPresetName);
        Assert.Equal(EqualizerAutoSwitchReason.SmartTag, lowerStatus.Reason);
        Assert.Equal("Rock", lowerStatus.AppliedPresetName);
        Assert.Equal(EqualizerAutoSwitchReason.Genre, mismatchStatus.Reason);
        Assert.Equal("Pop", mismatchStatus.AppliedPresetName);
    }

    /// <summary>
    /// 自動切替で適用中のカスタムプリセットを上書き編集・名称変更した際、曲切替やデバイス変更を待たずに
    /// 即座に再評価され最新のゲイン設定および新名称が反映されることを検証します（CN-EQ-INV-005）。
    /// </summary>
    [Fact]
    public async Task カタログ変更通知_参照中カスタムプリセットの上書き編集と名称変更時_即座に再評価され最新設定が反映されること()
    {
        // Arrange
        var engineMock = new Mock<IAudioEngine>();
        string? storedPresetsJson = null;
        var settingsRepoMock = new Mock<ISettingsRepository>();
        settingsRepoMock.Setup(r => r.GetValueAsync("Equalizer_CustomPresets", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => storedPresetsJson);
        settingsRepoMock.Setup(r => r.UpdateValueAsync("Equalizer_CustomPresets", It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, Func<string?, string?> updater, CancellationToken _) =>
            {
                string? previous = storedPresetsJson;
                storedPresetsJson = updater(previous);
                return !string.Equals(previous, storedPresetsJson, StringComparison.Ordinal);
            });

        var currentSettings = AppSettings.Default.WithEqualizer(eq => eq
            .WithEnableAutoSwitch(true)
            .WithGenrePresetMappings(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Jazz"] = "Night Custom"
            }));
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => currentSettings);
        settingsServiceMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback((Func<AppSettings, AppSettings> updater, CancellationToken _) => currentSettings = updater(currentSettings))
            .Returns(Task.CompletedTask);

        var eventBus = new InMemoryEventBus();
        var eqService = new EqualizerApplicationService(
            engineMock.Object,
            settingsRepoMock.Object,
            eventBus,
            settingsService: settingsServiceMock.Object);

        var initialPreset = EqualizerPreset.Create10Band(
            "Night Custom",
            [1.0f, 0.5f, 0f, 0f, 0f, 0f, 0f, 0f, 0.5f, 1.0f],
            isCustom: true);
        await eqService.SaveCustomPresetAsync(initialPreset);

        var track = CreateTrack(@"C:\Music\night.flac", "Jazz");
        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(track.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<TagName>());
        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.SetupGet(a => a.CurrentTrack).Returns(track);

        using var sut = new EqualizerAutoSwitchService(
            eqService,
            settingsServiceMock.Object,
            tagRepoMock.Object,
            audioService: audioServiceMock.Object,
            eventBus: eventBus);

        var statusHistory = new List<EqualizerAutoSwitchStatus>();
        sut.StatusChanged += (_, s) => statusHistory.Add(s);

        var initialStatus = await sut.EvaluateAndApplyAsync();
        Assert.Equal("Night Custom", initialStatus.AppliedPresetName);
        Assert.Equal(1.0f, eqService.CurrentPreset.Bands[0].Gain.Value, 3);

        engineMock.Invocations.Clear();
        statusHistory.Clear();

        // Act 1: 適用中カスタムプリセットのゲインを上書き保存
        var editedPreset = new EqualizerPreset(
            initialPreset.Id,
            "Night Custom",
            EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Select((f, idx) =>
                new FrequencyBand(f, Gain.FromDecibels(idx == 0 ? 5.5f : idx == 9 ? -3.0f : 0f))),
            isCustom: true);
        await eqService.SaveCustomPresetAsync(editedPreset);

        // Assert 1: 曲切替を待たずに即座に編集後ゲインへ反映されること
        Assert.Equal("Night Custom", eqService.CurrentPreset.Name);
        Assert.Equal(5.5f, eqService.CurrentPreset.Bands[0].Gain.Value, 3);
        Assert.Equal(-3.0f, eqService.CurrentPreset.Bands[9].Gain.Value, 3);
        Assert.NotEmpty(statusHistory);
        Assert.Equal("Night Custom", statusHistory[^1].AppliedPresetName);
        engineMock.Verify(
            e => e.SetEqualizerAllGainsAsync(
                It.Is<float[]>(g => Math.Abs(g[0] - 5.5f) < 0.001f && Math.Abs(g[9] - (-3.0f)) < 0.001f),
                It.IsAny<CancellationToken>()),
            Times.Once);

        // Act 2: カスタムプリセットを名称変更（自動切替ルール参照名も追従更新される）
        statusHistory.Clear();
        Result<EqualizerPreset> renameResult = await eqService.RenameCustomPresetAsync("Night Custom", "Midnight Lounge");

        // Assert 2: 名称変更直後に即座に再評価され、新名称が適用ステータスへ反映されること
        Assert.True(renameResult.IsSuccess);
        Assert.NotEmpty(statusHistory);
        Assert.Equal("Midnight Lounge", statusHistory[^1].AppliedPresetName);
        Assert.Equal(EqualizerAutoSwitchReason.Genre, statusHistory[^1].Reason);
        Assert.Equal("Midnight Lounge", eqService.CurrentPreset.Name);
    }

    /// <summary>
    /// 自動切替ルール参照中のカスタムプリセットを削除した際、他に一致ルールがない場合は例外・再生中断を起こさず
    /// 現在の有効設定を維持したままステータスが即時更新され、次優先順位ルールがある場合は即時フォールバックすることを検証します（CN-EQ-INV-005）。
    /// </summary>
    [Fact]
    public async Task カタログ変更通知_参照中カスタムプリセット削除時_現在設定を安全維持または次優先ルールへ即時遷移すること()
    {
        // Arrange
        var engineMock = new Mock<IAudioEngine>();
        string? storedPresetsJson = null;
        var settingsRepoMock = new Mock<ISettingsRepository>();
        settingsRepoMock.Setup(r => r.GetValueAsync("Equalizer_CustomPresets", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => storedPresetsJson);
        settingsRepoMock.Setup(r => r.UpdateValueAsync("Equalizer_CustomPresets", It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, Func<string?, string?> updater, CancellationToken _) =>
            {
                string? previous = storedPresetsJson;
                storedPresetsJson = updater(previous);
                return !string.Equals(previous, storedPresetsJson, StringComparison.Ordinal);
            });

        var currentSettings = AppSettings.Default.WithEqualizer(eq => eq
            .WithEnableAutoSwitch(true)
            .WithTagPresetMappings(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["SoloTag"] = "DisposablePreset"
            }));
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => currentSettings);

        var eventBus = new InMemoryEventBus();
        var eqService = new EqualizerApplicationService(engineMock.Object, settingsRepoMock.Object, eventBus);
        var disposablePreset = EqualizerPreset.Create10Band(
            "DisposablePreset",
            [4.0f, 2.0f, 0f, 0f, 0f, 0f, 0f, 0f, 2.0f, 4.0f],
            isCustom: true);
        await eqService.SaveCustomPresetAsync(disposablePreset);

        var track = CreateTrack(@"C:\Music\solo.flac", "Ambient");
        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(track.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync([TagName.From("SoloTag")]);
        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.SetupGet(a => a.CurrentTrack).Returns(track);

        using var sut = new EqualizerAutoSwitchService(
            eqService,
            settingsServiceMock.Object,
            tagRepoMock.Object,
            audioService: audioServiceMock.Object,
            eventBus: eventBus);

        var applied = await sut.EvaluateAndApplyAsync();
        Assert.Equal("DisposablePreset", applied.AppliedPresetName);
        engineMock.Invocations.Clear();

        EqualizerAutoSwitchStatus? latestStatus = null;
        sut.StatusChanged += (_, s) => latestStatus = s;

        // Act 1: 他に一致ルールがない状態で参照中プリセットを削除
        bool deleted = await eqService.DeleteCustomPresetAsync("DisposablePreset");

        // Assert 1: 現在の有効ゲインを破壊せず維持したまま、ステータスのみ即時更新されること
        Assert.True(deleted);
        Assert.NotNull(latestStatus);
        Assert.Null(latestStatus!.AppliedPresetName);
        Assert.Equal(EqualizerAutoSwitchReason.None, latestStatus.Reason);
        Assert.Equal("一致ルールなし（手動維持）", latestStatus.ReasonLabel);
        Assert.Equal(4.0f, eqService.CurrentPreset.Bands[0].Gain.Value, 3);
        engineMock.Verify(
            e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()),
            Times.Never);

        // Act 2: 次優先順位ルール（ジャンル）を追加し、新規プリセットを保存→削除したとき次優先順位へ即時フォールバックすること
        var fallbackTarget = EqualizerPreset.Create10Band("TempTop", [3.0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 3.0f], isCustom: true);
        currentSettings = currentSettings.WithEqualizer(eq => eq
            .WithTagPresetMappings(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["SoloTag"] = "TempTop" })
            .WithGenrePresetMappings(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Ambient"] = "Classic" }));
        await eqService.SaveCustomPresetAsync(fallbackTarget);
        Assert.Equal("TempTop", sut.CurrentStatus.AppliedPresetName);

        await eqService.DeleteCustomPresetAsync("TempTop");

        // Assert 2: 削除直後に次優先順位（Classic）へ即時フォールバックすること
        Assert.Equal(EqualizerAutoSwitchReason.Genre, sut.CurrentStatus.Reason);
        Assert.Equal("Classic", sut.CurrentStatus.AppliedPresetName);
        Assert.Equal("Classic", eqService.CurrentPreset.Name);
    }

    /// <summary>
    /// 外部同期イベント（Synced）で即時再評価されること、自動切替 OFF 時はプリセット変更に無介入であること、
    /// および Dispose 後はカタログ変更イベントに反応しないことを検証します。
    /// </summary>
    [Fact]
    public async Task カタログ変更通知_外部同期反映およびOFF時無介入とDispose後の購読解除が機能すること()
    {
        // Arrange
        var engineMock = new Mock<IAudioEngine>();
        string? storedPresetsJson = null;
        var settingsRepoMock = new Mock<ISettingsRepository>();
        settingsRepoMock.Setup(r => r.GetValueAsync("Equalizer_CustomPresets", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => storedPresetsJson);
        settingsRepoMock.Setup(r => r.UpdateValueAsync("Equalizer_CustomPresets", It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, Func<string?, string?> updater, CancellationToken _) =>
            {
                string? previous = storedPresetsJson;
                storedPresetsJson = updater(previous);
                return !string.Equals(previous, storedPresetsJson, StringComparison.Ordinal);
            });

        var currentSettings = AppSettings.Default.WithEqualizer(eq => eq
            .WithEnableAutoSwitch(false)
            .WithGenrePresetMappings(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Rock"] = "ExternalSyncPreset"
            }));
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => currentSettings);

        var eventBus = new InMemoryEventBus();
        var eqService = new EqualizerApplicationService(engineMock.Object, settingsRepoMock.Object, eventBus);
        var track = CreateTrack(@"C:\Music\rock.flac", "Rock");
        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(track.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<TagName>());
        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.SetupGet(a => a.CurrentTrack).Returns(track);

        var sut = new EqualizerAutoSwitchService(
            eqService,
            settingsServiceMock.Object,
            tagRepoMock.Object,
            audioService: audioServiceMock.Object,
            eventBus: eventBus);

        // Act 1: 自動切替 OFF の状態でカスタムプリセット保存 → 適用されないこと
        var syncedPreset = EqualizerPreset.Create10Band(
            "ExternalSyncPreset",
            [6.0f, 4.0f, 0f, 0f, 0f, 0f, 0f, 0f, 2.0f, 3.0f],
            isCustom: true);
        await eqService.SaveCustomPresetAsync(syncedPreset);

        Assert.False(sut.CurrentStatus.IsEnabled);
        Assert.Null(sut.CurrentStatus.AppliedPresetName);
        engineMock.Verify(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()), Times.Never);

        // Act 2: 自動切替 ON へ切替後、外部同期イベント（Synced）発行 → 即座に再評価・適用されること
        currentSettings = currentSettings.WithEqualizer(eq => eq.WithEnableAutoSwitch(true));
        await eventBus.PublishAsync(new EqualizerPresetsCatalogChangedEvent(EqualizerPresetCatalogChangeKind.Synced));

        Assert.True(sut.CurrentStatus.IsEnabled);
        Assert.Equal("ExternalSyncPreset", sut.CurrentStatus.AppliedPresetName);
        Assert.Equal(6.0f, eqService.CurrentPreset.Bands[0].Gain.Value, 3);

        // Act 3: Dispose 後はイベント発行しても無介入であること
        int statusCountAfterDispose = 0;
        sut.StatusChanged += (_, _) => statusCountAfterDispose++;
        sut.Dispose();
        engineMock.Invocations.Clear();

        await eventBus.PublishAsync(new EqualizerPresetsCatalogChangedEvent(EqualizerPresetCatalogChangeKind.Synced));

        Assert.Equal(0, statusCountAfterDispose);
        engineMock.Verify(e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// 自動切替ルールからも現在適用中プリセットからも参照されていないカスタムプリセットを保存・名称変更・削除した場合、
    /// 自動切替が再評価・強制上書きせず手動選択中の設定をそのまま維持することを検証します。
    /// </summary>
    [Fact]
    public async Task カタログ変更通知_ルール非参照カスタムプリセットの保存名称変更削除時_手動設定を上書きせず無介入であること()
    {
        // Arrange
        var engineMock = new Mock<IAudioEngine>();
        string? storedPresetsJson = null;
        var settingsRepoMock = new Mock<ISettingsRepository>();
        settingsRepoMock.Setup(r => r.GetValueAsync("Equalizer_CustomPresets", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => storedPresetsJson);
        settingsRepoMock.Setup(r => r.UpdateValueAsync("Equalizer_CustomPresets", It.IsAny<Func<string?, string?>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, Func<string?, string?> updater, CancellationToken _) =>
            {
                string? previous = storedPresetsJson;
                storedPresetsJson = updater(previous);
                return !string.Equals(previous, storedPresetsJson, StringComparison.Ordinal);
            });

        var currentSettings = AppSettings.Default.WithEqualizer(eq => eq
            .WithEnableAutoSwitch(true)
            .WithGenrePresetMappings(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Jazz"] = "Rule Preset A"
            }));
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => currentSettings);
        settingsServiceMock.Setup(s => s.UpdateSettingsAsync(It.IsAny<Func<AppSettings, AppSettings>>(), It.IsAny<CancellationToken>()))
            .Callback((Func<AppSettings, AppSettings> updater, CancellationToken _) => currentSettings = updater(currentSettings))
            .Returns(Task.CompletedTask);

        var eventBus = new InMemoryEventBus();
        var eqService = new EqualizerApplicationService(
            engineMock.Object,
            settingsRepoMock.Object,
            eventBus,
            settingsService: settingsServiceMock.Object);

        var rulePresetA = EqualizerPreset.Create10Band(
            "Rule Preset A",
            [1.0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 1.0f],
            isCustom: true);
        var unrelatedPresetB = EqualizerPreset.Create10Band(
            "Unrelated Preset B",
            [5.0f, 4.0f, 0f, 0f, 0f, 0f, 0f, 0f, 4.0f, 5.0f],
            isCustom: true);
        await eqService.SaveCustomPresetAsync(rulePresetA);
        await eqService.SaveCustomPresetAsync(unrelatedPresetB);

        var track = CreateTrack(@"C:\Music\jazz.flac", "Jazz");
        var tagRepoMock = new Mock<ITagRepository>();
        tagRepoMock.Setup(r => r.GetTagsByTrackIdAsync(track.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<TagName>());
        var audioServiceMock = new Mock<IAudioService>();
        audioServiceMock.SetupGet(a => a.CurrentTrack).Returns(track);

        using var sut = new EqualizerAutoSwitchService(
            eqService,
            settingsServiceMock.Object,
            tagRepoMock.Object,
            audioService: audioServiceMock.Object,
            eventBus: eventBus);

        // 初期評価で Rule Preset A が自動適用された後、ユーザーが手動で Unrelated Preset B を適用した状態
        await sut.EvaluateAndApplyAsync();
        await eqService.ApplyPresetAsync(unrelatedPresetB);
        engineMock.Invocations.Clear();

        int statusChangedCount = 0;
        sut.StatusChanged += (_, _) => statusChangedCount++;

        // Act: ルール非参照の Unrelated Preset B を上書き保存 → 名称変更 → 削除
        var editedB = new EqualizerPreset(
            unrelatedPresetB.Id,
            "Unrelated Preset B",
            EqualizerPreset.STANDARD_10_BAND_FREQUENCIES.Select((f, idx) =>
                new FrequencyBand(f, Gain.FromDecibels(idx == 0 ? 6.0f : 0f))),
            isCustom: true);
        await eqService.SaveCustomPresetAsync(editedB);
        Result<EqualizerPreset> renameResult = await eqService.RenameCustomPresetAsync("Unrelated Preset B", "Unrelated Preset B2");
        bool deleted = await eqService.DeleteCustomPresetAsync("Unrelated Preset B2");

        // Assert: 自動切替が再評価・強制上書きを行わず、手動適用中の設定が維持されていること
        Assert.True(renameResult.IsSuccess);
        Assert.True(deleted);
        Assert.Equal(0, statusChangedCount);
        Assert.Equal("Unrelated Preset B2", eqService.CurrentPreset.Name);
        Assert.Equal(5.0f, eqService.CurrentPreset.Bands[0].Gain.Value, 3);
        engineMock.Verify(
            e => e.SetEqualizerAllGainsAsync(It.IsAny<float[]>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
