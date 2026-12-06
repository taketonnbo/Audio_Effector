using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Infrastructure.Repository;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Repository;

/// <summary>
/// <see cref="JsonListeningStatsRepository"/> の永続化・旧 RecentTracks.json マイグレーション・
/// 破損 JSON フォールバック・IRecentTrackRepository 互換・2インスタンス間リロード・動的ディレクトリ追従を検証するテストクラス
/// </summary>
public sealed class JsonListeningStatsRepositoryTests : IDisposable
{
    private readonly string _tempDir;

    public JsonListeningStatsRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"listening_stats_repo_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static Track CreateTrack(string title, double durationSeconds = 200)
    {
        return new Track
        {
            FilePath = $@"C:\Music\{title}.flac",
            Title = title,
            Artist = "Artist A",
            Album = "Album A",
            Duration = TimeSpan.FromSeconds(durationSeconds),
        };
    }

    /// <summary>
    /// 曲別統計と日時毎再生履歴イベントを保存した後に読み込むと、同じ内容で正確に復元されることを検証します。
    /// </summary>
    [Fact]
    public async Task RecordPlaybackAndGetSnapshot_統計と再生イベント保存時_同じ内容で復元されること()
    {
        // Arrange
        string statsPath = Path.Combine(_tempDir, "ListeningStats.json");
        var sut = new JsonListeningStatsRepository(statsPath);
        var track = CreateTrack("Midnight City", 243);
        var playedAt = new DateTime(2026, 11, 29, 2, 15, 0);

        // Act
        await sut.RecordPlaybackAsync(track.Id, playedAt, track.Duration);
        ListeningStatsData loaded = await sut.GetSnapshotAsync();
        TrackListeningStat? single = await sut.GetTrackStatAsync(track.Id);
        var allStats = await sut.GetAllTrackStatsAsync();
        var playEvents = await sut.GetPlayEventsAsync();

        // Assert
        string rawJson = File.ReadAllText(statsPath);
        Assert.Contains($"\"SchemaVersion\": {JsonListeningStatsRepository.CurrentSchemaVersion}", rawJson, StringComparison.Ordinal);
        Assert.Single(loaded.TrackStats);
        Assert.Single(loaded.PlayEvents);
        Assert.NotNull(single);
        Assert.Single(allStats);
        Assert.Single(playEvents);
        Assert.Equal(track.Id, loaded.TrackStats[0].TrackId);
        Assert.Equal(1, loaded.TrackStats[0].PlayCount);
        Assert.Equal(TimeSpan.FromSeconds(243), loaded.TrackStats[0].TotalListeningDuration);
        Assert.Equal(playedAt, loaded.TrackStats[0].LastPlayedAt);
        Assert.Equal(playedAt, loaded.PlayEvents[0].PlayedAt);
    }

    /// <summary>
    /// 破損した ListeningStats.json を読み込んでも例外を送出せず空データへフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public async Task GetSnapshotAsync_破損したJSONファイルの場合_空データを返すこと()
    {
        // Arrange
        string statsPath = Path.Combine(_tempDir, "ListeningStats.json");
        File.WriteAllText(statsPath, "{ broken json");
        var sut = new JsonListeningStatsRepository(statsPath);

        // Act
        ListeningStatsData loaded = await sut.GetSnapshotAsync();

        // Assert
        Assert.Empty(loaded.TrackStats);
        Assert.Empty(loaded.PlayEvents);
    }

    /// <summary>
    /// IRecentTrackRepository 経由で履歴を削除・全消去しても、TrackStats の累計再生統計や PlayEvents が保持されることを検証します。
    /// </summary>
    [Fact]
    public async Task IRecentTrackRepository互換操作_履歴クリア実行時_累計統計と再生イベントが破壊されず保持されること()
    {
        // Arrange
        string statsPath = Path.Combine(_tempDir, "ListeningStats.json");
        var sut = new JsonListeningStatsRepository(statsPath);
        IRecentTrackRepository recentRepo = sut;
        var track = CreateTrack("PreservedSong", 195);
        var playedAt = new DateTime(2026, 11, 29, 3, 0, 0);

        await sut.RecordPlaybackAsync(track.Id, playedAt, track.Duration);

        // Act
        await recentRepo.ClearAsync();

        // Assert
        Assert.Empty(await recentRepo.GetRecentAsync());
        ListeningStatsData afterClear = await sut.GetSnapshotAsync();
        TrackListeningStat? preserved = afterClear.FindTrackStat(track.Id);
        Assert.NotNull(preserved);
        Assert.Equal(1, preserved!.PlayCount);
        Assert.Equal(TimeSpan.FromSeconds(195), preserved.TotalListeningDuration);
        Assert.Null(preserved.RecentPlayedAt);
        Assert.Single(afterClear.PlayEvents);
    }

    /// <summary>
    /// 同一 ListeningStats.json を参照する 2 インスタンス間で、一方の更新後に他方が自動リロードで最新データを取得できることを検証します。
    /// </summary>
    [Fact]
    public async Task GetSnapshotAsync_2インスタンス間更新時_他方が自動リロードで最新データを取得できること()
    {
        // Arrange
        string statsPath = Path.Combine(_tempDir, "ListeningStats.json");
        var writer = new JsonListeningStatsRepository(statsPath);
        var sut = new JsonListeningStatsRepository(statsPath);
        Assert.Empty((await sut.GetSnapshotAsync()).TrackStats);

        // Act
        var track = CreateTrack("SyncedSong", 210);
        await writer.RecordPlaybackAsync(track.Id, new DateTime(2026, 11, 29, 4, 0, 0), track.Duration);
        ListeningStatsData reloaded = await sut.GetSnapshotAsync();

        // Assert
        Assert.Single(reloaded.TrackStats);
        Assert.Equal(track.Id, reloaded.TrackStats[0].TrackId);
    }

    /// <summary>
    /// DataDirectoryProvider の保存先ディレクトリが切り替わった場合、新ディレクトリの ListeningStats.json へ自動追従することを検証します。
    /// </summary>
    [Fact]
    public async Task GetSnapshotAsync_DataDirectoryProvider切替後_新ディレクトリのListeningStatsJsonへ追従すること()
    {
        // Arrange
        string dirA = Path.Combine(_tempDir, "DirA");
        string dirB = Path.Combine(_tempDir, "DirB");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        var provider = new DataDirectoryProvider(dirA);
        var sut = new JsonListeningStatsRepository(provider);
        var trackA = CreateTrack("TrackA");
        var trackB = CreateTrack("TrackB");

        await sut.RecordPlaybackAsync(trackA.Id, new DateTime(2026, 11, 29, 5, 0, 0), trackA.Duration);

        // Act
        provider.UpdateDataDirectory(dirB);
        Assert.Empty((await sut.GetSnapshotAsync()).TrackStats);
        await sut.RecordPlaybackAsync(trackB.Id, new DateTime(2026, 11, 29, 6, 0, 0), trackB.Duration);

        // Assert
        Assert.True(File.Exists(Path.Combine(dirA, "ListeningStats.json")));
        Assert.True(File.Exists(Path.Combine(dirB, "ListeningStats.json")));
        Assert.Equal(trackB.Id, Assert.Single((await sut.GetSnapshotAsync()).TrackStats).TrackId);
    }

    /// <summary>
    /// ClearAllAsync 実行時に ListeningStats.json の曲別統計および日時毎再生履歴が完全に初期化されることを検証します。
    /// </summary>
    [Fact]
    public async Task ClearAllAsync_統計存在時_全データを初期化すること()
    {
        // Arrange
        string statsPath = Path.Combine(_tempDir, "ListeningStats.json");
        var sut = new JsonListeningStatsRepository(statsPath);
        var track = CreateTrack("CurrentTrack");
        await sut.RecordPlaybackAsync(track.Id, new DateTime(2026, 5, 10, 20, 0, 0), TimeSpan.FromMinutes(3));
        Assert.NotEmpty((await sut.GetSnapshotAsync()).TrackStats);

        // Act
        await sut.ClearAllAsync();
        ListeningStatsData afterClear = await sut.GetSnapshotAsync();
        var freshReader = new JsonListeningStatsRepository(statsPath);
        ListeningStatsData reloaded = await freshReader.GetSnapshotAsync();

        // Assert
        Assert.Empty(afterClear.TrackStats);
        Assert.Empty(afterClear.PlayEvents);
        Assert.Empty(reloaded.TrackStats);
        Assert.Empty(reloaded.PlayEvents);
        Assert.Empty(await ((IRecentTrackRepository)freshReader).GetRecentAsync());
    }

    /// <summary>
    /// 複数インスタンスから同一 ListeningStats.json へ並行して RecordPlaybackAsync を実行しても、ロストアップデートや破損が発生しないことを検証します。
    /// </summary>
    [Fact]
    public async Task RecordPlaybackAsync_複数インスタンスからの並行書き込み_全再生イベントが欠損なく保存されること()
    {
        // Arrange
        string statsPath = Path.Combine(_tempDir, "concurrent_stats.json");
        const int totalWrites = 12;
        var baseTime = new DateTime(2026, 11, 29, 10, 0, 0);
        var trackId = AudioEffector.Domain.ValueObjects.TrackId.New();

        // Act
        Task[] tasks = Enumerable.Range(0, totalWrites).Select(i => Task.Run(async () =>
        {
            var repo = new JsonListeningStatsRepository(statsPath);
            await repo.RecordPlaybackAsync(trackId, baseTime.AddMinutes(i), TimeSpan.FromSeconds(180));
        })).ToArray();

        await Task.WhenAll(tasks);

        var sut = new JsonListeningStatsRepository(statsPath);
        TrackListeningStat? stat = await sut.GetTrackStatAsync(trackId);
        var events = await sut.GetPlayEventsAsync();

        // Assert
        Assert.NotNull(stat);
        Assert.Equal(totalWrites, stat!.PlayCount);
        Assert.Equal(totalWrites, events.Count);
    }

    /// <summary>
    /// 既存の PlayEvents キーを持つ ListeningStats.json を TrackPlayRecord として後方互換読み込みでき、
    /// 再保存後も PlayEvents キー名が維持されることを検証します。
    /// </summary>
    [Fact]
    public async Task GetPlayEventsAsync_既存PlayEvents形式JSONを読み込みTrackPlayRecordとして復元し再保存互換を維持すること()
    {
        // Arrange
        string statsPath = Path.Combine(_tempDir, "legacy_playevents.json");
        var trackId = AudioEffector.Domain.ValueObjects.TrackId.New();
        var playedAt = new DateTime(2026, 12, 1, 20, 15, 0);
        string legacyJson = $$"""
        {
          "SchemaVersion": 1,
          "TrackStats": [
            {
              "TrackId": "{{trackId.Value}}",
              "PlayCount": 1,
              "TotalListeningSeconds": 215.5,
              "LastPlayedAt": "2026-12-01T20:15:00",
              "RecentPlayedAt": "2026-12-01T20:15:00"
            }
          ],
          "PlayEvents": [
            {
              "PlayedAt": "2026-12-01T20:15:00",
              "TrackId": "{{trackId.Value}}",
              "PlayedDurationSeconds": 215.5
            }
          ]
        }
        """;
        await File.WriteAllTextAsync(statsPath, legacyJson);

        var sut = new JsonListeningStatsRepository(statsPath);

        // Act
        var records = await sut.GetPlayEventsAsync();
        await sut.RecordPlaybackAsync(trackId, playedAt.AddMinutes(5), TimeSpan.FromSeconds(180));
        string savedJson = await File.ReadAllTextAsync(statsPath);

        // Assert
        Assert.Single(records);
        Assert.Equal(new AudioEffector.Domain.ValueObjects.TrackPlayRecord(playedAt, trackId, TimeSpan.FromSeconds(215.5)), records[0]);
        Assert.Contains("\"PlayEvents\"", savedJson, StringComparison.Ordinal);
        Assert.Contains("\"PlayedDurationSeconds\"", savedJson, StringComparison.Ordinal);
    }
}
