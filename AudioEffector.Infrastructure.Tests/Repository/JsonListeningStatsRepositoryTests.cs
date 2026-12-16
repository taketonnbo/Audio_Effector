using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Repository;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Repository;

/// <summary>
/// <see cref="JsonListeningStatsRepository"/> の永続化・旧 RecentTracks.json マイグレーション・
/// 破損 JSON フォールバック・IRecentTrackRepository 互換・2インスタンス間リロード・動的ディレクトリ追従を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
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
    /// 曲別統計と日時毎再生履歴記録を保存した後に読み込むと、同じ内容で正確に復元されることを検証します。
    /// </summary>
    [Fact]
    public async Task RecordPlaybackAndRead_統計と再生記録保存時_同じ内容で復元されること()
    {
        // Arrange
        string statsPath = Path.Combine(_tempDir, "ListeningStats.json");
        var sut = new JsonListeningStatsRepository(statsPath);
        var track = CreateTrack("Midnight City", 243);
        var playedAt = new DateTime(2026, 11, 29, 2, 15, 0);

        // Act
        await sut.RecordPlaybackAsync(track.Id, playedAt, track.Duration);
        TrackListeningStat? single = await sut.GetTrackStatAsync(track.Id);
        var allStats = await sut.GetAllTrackStatsAsync();
        var playRecords = await sut.GetPlayRecordsAsync();

        // Assert
        string rawJson = File.ReadAllText(statsPath);
        Assert.Contains($"\"SchemaVersion\": {JsonListeningStatsRepository.CurrentSchemaVersion}", rawJson, StringComparison.Ordinal);
        Assert.NotNull(single);
        Assert.Single(allStats);
        Assert.Single(playRecords);
        Assert.Equal(track.Id, allStats[0].TrackId);
        Assert.Equal(1, allStats[0].PlayCount);
        Assert.Equal(TimeSpan.FromSeconds(243), allStats[0].TotalListeningDuration);
        Assert.Equal(playedAt, allStats[0].LastPlayedAt);
        Assert.Equal(playedAt, playRecords[0].PlayedAt);
    }

    /// <summary>
    /// 破損した ListeningStats.json を読み込んでも例外を送出せず空データへフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public async Task ReadApis_破損したJSONファイルの場合_空データを返すこと()
    {
        // Arrange
        string statsPath = Path.Combine(_tempDir, "ListeningStats.json");
        File.WriteAllText(statsPath, "{ broken json");
        var sut = new JsonListeningStatsRepository(statsPath);

        // Act
        var trackStats = await sut.GetAllTrackStatsAsync();
        var playRecords = await sut.GetPlayRecordsAsync();

        // Assert
        Assert.Empty(trackStats);
        Assert.Empty(playRecords);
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
        TrackListeningStat? preserved = await sut.GetTrackStatAsync(track.Id);
        var playRecords = await sut.GetPlayRecordsAsync();
        Assert.NotNull(preserved);
        Assert.Equal(1, preserved!.PlayCount);
        Assert.Equal(TimeSpan.FromSeconds(195), preserved.TotalListeningDuration);
        Assert.Null(preserved.RecentPlayedAt);
        Assert.Single(playRecords);
    }

    /// <summary>
    /// 同一 ListeningStats.json を参照する 2 インスタンス間で、一方の更新後に他方が自動リロードで最新データを取得できることを検証します。
    /// </summary>
    [Fact]
    public async Task GetAllTrackStatsAsync_2インスタンス間更新時_他方が自動リロードで最新データを取得できること()
    {
        // Arrange
        string statsPath = Path.Combine(_tempDir, "ListeningStats.json");
        var writer = new JsonListeningStatsRepository(statsPath);
        var sut = new JsonListeningStatsRepository(statsPath);
        Assert.Empty(await sut.GetAllTrackStatsAsync());

        // Act
        var track = CreateTrack("SyncedSong", 210);
        await writer.RecordPlaybackAsync(track.Id, new DateTime(2026, 11, 29, 4, 0, 0), track.Duration);
        var reloaded = await sut.GetAllTrackStatsAsync();

        // Assert
        Assert.Single(reloaded);
        Assert.Equal(track.Id, reloaded[0].TrackId);
    }

    /// <summary>
    /// DataDirectoryProvider の保存先ディレクトリが切り替わった場合、新ディレクトリの ListeningStats.json へ自動追従することを検証します。
    /// </summary>
    [Fact]
    public async Task GetAllTrackStatsAsync_DataDirectoryProvider切替後_新ディレクトリのListeningStatsJsonへ追従すること()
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
        Assert.Empty(await sut.GetAllTrackStatsAsync());
        await sut.RecordPlaybackAsync(trackB.Id, new DateTime(2026, 11, 29, 6, 0, 0), trackB.Duration);

        // Assert
        Assert.True(File.Exists(Path.Combine(dirA, "ListeningStats.json")));
        Assert.True(File.Exists(Path.Combine(dirB, "ListeningStats.json")));
        Assert.Equal(trackB.Id, Assert.Single(await sut.GetAllTrackStatsAsync()).TrackId);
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
        Assert.NotEmpty(await sut.GetAllTrackStatsAsync());

        // Act
        await sut.ClearAllAsync();
        var statsAfterClear = await sut.GetAllTrackStatsAsync();
        var recordsAfterClear = await sut.GetPlayRecordsAsync();
        var freshReader = new JsonListeningStatsRepository(statsPath);
        var reloadedStats = await freshReader.GetAllTrackStatsAsync();
        var reloadedRecords = await freshReader.GetPlayRecordsAsync();

        // Assert
        Assert.Empty(statsAfterClear);
        Assert.Empty(recordsAfterClear);
        Assert.Empty(reloadedStats);
        Assert.Empty(reloadedRecords);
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
        var trackId = TrackId.New();

        // Act
        Task[] tasks = Enumerable.Range(0, totalWrites).Select(i => Task.Run(async () =>
        {
            var repo = new JsonListeningStatsRepository(statsPath);
            await repo.RecordPlaybackAsync(trackId, baseTime.AddMinutes(i), TimeSpan.FromSeconds(180));
        })).ToArray();

        await Task.WhenAll(tasks);

        var sut = new JsonListeningStatsRepository(statsPath);
        TrackListeningStat? stat = await sut.GetTrackStatAsync(trackId);
        var records = await sut.GetPlayRecordsAsync();

        // Assert
        Assert.NotNull(stat);
        Assert.Equal(totalWrites, stat!.PlayCount);
        Assert.Equal(totalWrites, records.Count);
    }

    /// <summary>
    /// 既存の PlayEvents キーを持つ ListeningStats.json を TrackPlayRecord として後方互換読み込みでき、
    /// 再保存後も PlayEvents キー名が維持されることを検証します。
    /// </summary>
    [Fact]
    public async Task GetPlayRecordsAsync_既存PlayEvents形式JSONを読み込みTrackPlayRecordとして復元し再保存互換を維持すること()
    {
        // Arrange
        string statsPath = Path.Combine(_tempDir, "legacy_playevents.json");
        var trackId = TrackId.New();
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
        var records = await sut.GetPlayRecordsAsync();
        await sut.RecordPlaybackAsync(trackId, playedAt.AddMinutes(5), TimeSpan.FromSeconds(180));
        string savedJson = await File.ReadAllTextAsync(statsPath);

        // Assert
        Assert.Single(records);
        Assert.Equal(new TrackPlayRecord(playedAt, trackId, TimeSpan.FromSeconds(215.5)), records[0]);
        Assert.Contains("\"PlayEvents\"", savedJson, StringComparison.Ordinal);
        Assert.Contains("\"PlayedDurationSeconds\"", savedJson, StringComparison.Ordinal);
    }

    /// <summary>
    /// GetPlayRecordsAsync に期間範囲（StatsDateRange）を指定した場合、境界値（開始含む・終了除く）に従って該当レコードのみ抽出されることを検証します。
    /// </summary>
    [Fact]
    public async Task GetPlayRecordsAsync_期間範囲指定時_対象期間内のTrackPlayRecordのみ抽出されること()
    {
        // Arrange
        string statsPath = Path.Combine(_tempDir, "range_filter_stats.json");
        var sut = new JsonListeningStatsRepository(statsPath);
        var trackId = TrackId.New();
        var tBefore = new DateTime(2026, 11, 30, 23, 59, 59);
        var tStart = new DateTime(2026, 12, 1, 0, 0, 0);
        var tMiddle = new DateTime(2026, 12, 3, 12, 0, 0);
        var tEndExclusive = new DateTime(2026, 12, 5, 0, 0, 0);

        await sut.RecordPlaybackAsync(trackId, tBefore, TimeSpan.FromSeconds(180));
        await sut.RecordPlaybackAsync(trackId, tStart, TimeSpan.FromSeconds(180));
        await sut.RecordPlaybackAsync(trackId, tMiddle, TimeSpan.FromSeconds(180));
        await sut.RecordPlaybackAsync(trackId, tEndExclusive, TimeSpan.FromSeconds(180));

        var range = StatsDateRange.ForDateRange(tStart, tEndExclusive);

        // Act
        var filtered = await sut.GetPlayRecordsAsync(range);
        var allByNull = await sut.GetPlayRecordsAsync(null);
        var allByUnbounded = await sut.GetPlayRecordsAsync(StatsDateRange.AllTime);

        // Assert
        Assert.Equal(2, filtered.Count);
        Assert.Equal([tStart, tMiddle], filtered.Select(r => r.PlayedAt).ToArray());
        Assert.Equal(4, allByNull.Count);
        Assert.Equal(4, allByUnbounded.Count);
    }

    /// <summary>
    /// GetTrackStatAsync の返却インスタンスを外部で変更しても、リポジトリ内部キャッシュが汚染されないことを検証します。
    /// </summary>
    [Fact]
    public async Task GetTrackStatAsync_返却インスタンスを変更しても内部キャッシュが汚染されないこと()
    {
        // Arrange
        string statsPath = Path.Combine(_tempDir, "cache_isolation_stats.json");
        var sut = new JsonListeningStatsRepository(statsPath);
        var trackId = TrackId.New();
        var playedAt = new DateTime(2026, 12, 1, 10, 0, 0);
        await sut.RecordPlaybackAsync(trackId, playedAt, TimeSpan.FromSeconds(180));

        // Act
        TrackListeningStat? fetched = await sut.GetTrackStatAsync(trackId);
        Assert.NotNull(fetched);
        fetched!.RecordPlaybackCompleted(playedAt.AddMinutes(5), TimeSpan.FromSeconds(180));
        fetched.ClearRecentPlayed();

        TrackListeningStat? fetchedAgain = await sut.GetTrackStatAsync(trackId);

        // Assert
        Assert.NotNull(fetchedAgain);
        Assert.Equal(1, fetchedAgain!.PlayCount);
        Assert.Equal(playedAt, fetchedAgain.RecentPlayedAt);
    }
}
