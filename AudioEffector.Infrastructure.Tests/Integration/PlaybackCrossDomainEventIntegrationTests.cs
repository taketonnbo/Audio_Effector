using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Repository;
using Moq;

namespace AudioEffector.Infrastructure.Tests.Integration;

/// <summary>
/// 楽曲再生イベントを起点に、イコライザー自動切替（<see cref="EqualizerAutoSwitchService"/>）・
/// リスニング統計（<see cref="ListeningStatsApplicationService"/>）・実 JSON 永続化リポジトリが
/// クロスドメインで連動することを検証する結合テスト（IT-DI-005）。
/// </summary>
[Trait("Category", "Integration")]
public sealed class PlaybackCrossDomainEventIntegrationTests : IDisposable
{
    private readonly string _tempDirectory;

    public PlaybackCrossDomainEventIntegrationTests()
    {
        _tempDirectory = Path.Combine(
            Path.GetTempPath(),
            $"AudioEffector_IT_DI_005_{Guid.NewGuid():N}");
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
    /// 楽曲切替から再生完了までのイベント連鎖で、スマートタグに基づく EQ 自動切替と
    /// リスニング統計・最近再生した曲の JSON 永続化が一貫して連動し二重計上されないことを検証します。
    /// </summary>
    [Fact]
    public async Task 再生開始から完了イベント連動_スマートタグ一致楽曲_EQ自動切替と統計および最近再生履歴が永続化される()
    {
        // Arrange
        var dataDirectoryProvider = new DataDirectoryProvider(_tempDirectory);
        var fileLockHelper = new JsonFileLockHelper();
        var eventBus = new InMemoryEventBus();

        var tagRepository = new JsonTagRepository(dataDirectoryProvider, fileLockHelper);
        var statsRepository = new JsonListeningStatsRepository(dataDirectoryProvider, fileLockHelper);
        using var settingsRepository = new JsonSettingsRepository(Path.Combine(_tempDirectory, "settings.json"), fileLockHelper);
        using var settingsService = new SettingsApplicationService(settingsRepository, dataDirectoryProvider, fileLockHelper);

        AppSettings appSettings = AppSettings.Default.WithEqualizer(eq => eq
            .WithEnableAutoSwitch(true)
            .WithTagPresetMappings(new Dictionary<string, string> { ["jazz"] = "Jazz" }));
        await settingsService.SaveSettingsAsync(appSettings);

        var engineMock = new Mock<IAudioEngine>();
        var audioMock = new Mock<IAudioService>();
        Track currentTrack = CreateSampleTrack("Blue in Green", "Miles Davis", "Kind of Blue", "Jazz", TimeSpan.FromSeconds(327));
        audioMock.SetupGet(a => a.CurrentTrack).Returns(currentTrack);

        await tagRepository.AddTagAsync(currentTrack.Id, TagName.From("jazz"));

        var equalizerService = new EqualizerApplicationService(
            engineMock.Object,
            settingsRepository,
            eventBus);

        using var sut = new EqualizerAutoSwitchService(
            equalizerService,
            settingsService,
            tagRepository,
            deviceMonitor: null,
            audioService: audioMock.Object,
            eventBus: eventBus);

        var fixedNow = new DateTime(2026, 12, 16, 10, 30, 0, DateTimeKind.Local);
        using var statsService = new ListeningStatsApplicationService(
            statsRepository,
            audioMock.Object,
            clock: () => fixedNow);

        var autoSwitchCompleted = new TaskCompletionSource<EqualizerAutoSwitchStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        sut.StatusChanged += (_, status) =>
        {
            if (status.Reason == EqualizerAutoSwitchReason.SmartTag
                && string.Equals(status.AppliedPresetName, "Jazz", StringComparison.Ordinal))
            {
                autoSwitchCompleted.TrySetResult(status);
            }
        };

        // Act
        audioMock.Raise(a => a.TrackChanged += null, currentTrack);
        EqualizerAutoSwitchStatus appliedStatus = await autoSwitchCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        audioMock.Raise(a => a.TrackPlaybackEnded += null, currentTrack);

        // Assert: EQ 自動切替
        Assert.Equal(EqualizerAutoSwitchReason.SmartTag, appliedStatus.Reason);
        Assert.Equal("Jazz", appliedStatus.AppliedPresetName);
        Assert.Equal("Jazz", equalizerService.CurrentPreset.Name);

        // Assert: 別インスタンスのリポジトリから永続化結果を再読込して統計・最近再生履歴を検証（二重計上なし）
        var verifyStatsRepo = new JsonListeningStatsRepository(dataDirectoryProvider, fileLockHelper);

        TrackListeningStat? persistedStat = await verifyStatsRepo.GetTrackStatAsync(currentTrack.Id);
        IReadOnlyList<RecentTrackEntry> recentEntries = await ((IRecentTrackRepository)verifyStatsRepo).GetRecentAsync();

        Assert.NotNull(persistedStat);
        Assert.Equal(1, persistedStat.PlayCount);
        Assert.Equal(TimeSpan.FromSeconds(327), persistedStat.TotalListeningDuration);
        Assert.Single(recentEntries);
        Assert.Equal(currentTrack.Id, recentEntries[0].TrackId);
    }

    private static Track CreateSampleTrack(
        string title,
        string artist,
        string album,
        string genre,
        TimeSpan duration)
    {
        return new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create($@"C:\Music\{title}.flac"),
            title: title,
            artist: artist,
            album: album,
            duration: duration,
            year: 1959,
            trackNumber: 1,
            bitrate: 1000,
            sampleRate: 96000,
            bitsPerSample: 24,
            format: "FLAC",
            genre: genre,
            isFavorite: false,
            isLossless: true,
            isHiRes: true);
    }
}
