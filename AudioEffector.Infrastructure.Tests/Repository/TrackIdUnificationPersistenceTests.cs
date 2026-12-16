using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Enums;
using AudioEffector.Domain.ReadModels;
using AudioEffector.Domain.Services;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Repository;
using Moq;
using Xunit;

namespace AudioEffector.Infrastructure.Tests.Repository;

/// <summary>
/// 楽曲ファイルを別フォルダへ移動・リネームした後に再読み込みしても、
/// お気に入り・スマートタグ・リスニング統計・最近再生した曲の 4 機能がすべて <see cref="TrackId"/> 経由で維持されることを検証する統合テストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class TrackIdUnificationPersistenceTests : IDisposable
{
    private readonly string _tempDir;

    public TrackIdUnificationPersistenceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"AudioEffector_TrackIdUnification_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch
            {
                // テスト終了時のクリーンアップ失敗は無視
            }
        }
    }

    /// <summary>
    /// 楽曲ファイルを別フォルダへ移動・リネームし <see cref="TrackIdentityResolver"/> で同一 <see cref="TrackId"/> を引き継いだ際、
    /// お気に入り・カスタムタグ・累計再生回数／再生履歴・最近再生した曲がすべて維持されることを検証します。
    /// </summary>
    [Fact]
    public async Task ファイル移動およびリネーム再読込後_お気に入りタグ統計最近再生がTrackIdで全て維持されること()
    {
        // Arrange
        var dataProvider = new DataDirectoryProvider(_tempDir);
        using var trackRepo = new JsonTrackRepository(dataProvider);
        using var favRepo = new JsonFavoriteRepository(dataProvider);
        var tagRepo = new JsonTagRepository(dataProvider);
        var statsRepo = new JsonListeningStatsRepository(dataProvider);

        var audioMock = new Mock<IAudioService>();
        var playedAt1 = new DateTime(2026, 12, 1, 20, 0, 0);
        var playedAt2 = new DateTime(2026, 12, 2, 21, 0, 0);
        DateTime currentTime = playedAt1;

        var libraryService = new LibraryApplicationService(
            trackRepo,
            favRepo,
            new Mock<IMetadataExtractor>().Object,
            new Mock<IEventBus>().Object);
        var tagService = new SmartTagsApplicationService(tagRepo);
        using var statsService = new ListeningStatsApplicationService(statsRepo, audioMock.Object, () => currentTime);
        var libraryStatsService = new LibraryStatsApplicationService(statsRepo, () => currentTime, trackRepo);

        var originalTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\OldFolder\01_Original.flac"),
            title: "Midnight Groove",
            artist: "City Lights",
            album: "Night Album",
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
            isHiRes: true,
            contentHash: AudioContentHash.From("abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789"));

        await trackRepo.SaveAsync(originalTrack);
        await libraryService.SetFavoriteStateAsync(originalTrack.Id, true);
        originalTrack.SetFavorite(true);
        tagService.AddTagToTracks([originalTrack.Id], "#Chill");
        tagService.AddTagToTracks([originalTrack.Id], "#NightDrive");
        statsService.RecordPlaybackCompleted(originalTrack);

        // Act: ファイルを別フォルダへ移動・リネームした前提で再スキャン候補を作成し、TrackIdentityResolver で同一性解決
        var movedCandidate = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"D:\Archive\RenamedFolder\Midnight_Groove_Moved.flac"),
            title: "Midnight Groove",
            artist: "City Lights",
            album: "Night Album",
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
            isHiRes: true,
            contentHash: AudioContentHash.From("abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789"));

        await libraryService.SyncLibraryTracksAsync([movedCandidate]);
        Track movedTrack = Assert.Single(await trackRepo.GetAvailableAsync());

        // 移動後に追加で 1 回再生完了
        currentTime = playedAt2;
        statsService.RecordPlaybackCompleted(movedTrack);

        // 別リポジトリインスタンスから再読み込みして JSON 永続化も検証
        using var reloadedFavRepo = new JsonFavoriteRepository(dataProvider);
        var reloadedTagRepo = new JsonTagRepository(dataProvider);
        var reloadedStatsRepo = new JsonListeningStatsRepository(dataProvider);

        // Assert 1: TrackId が維持され、ファイルパスが移動先へ更新されていること
        Assert.Equal(originalTrack.Id, movedTrack.Id);
        Assert.Equal(@"D:\Archive\RenamedFolder\Midnight_Groove_Moved.flac", movedTrack.FilePath);

        // Assert 2: お気に入りが TrackId で維持されていること
        Assert.True(await reloadedFavRepo.ContainsAsync(movedTrack.Id));
        var favorites = await libraryService.GetFavoritesAsync();
        Assert.Single(favorites.Tracks);
        Assert.Equal(movedTrack.Id, favorites.Tracks[0].Id);
        Assert.True(favorites.Tracks[0].IsFavorite);

        // Assert 3: スマートタグが TrackId で維持されていること
        Assert.Equal([TagName.From("Chill"), TagName.From("NightDrive")], await reloadedTagRepo.GetTagsByTrackIdAsync(movedTrack.Id));
        Assert.Single(tagService.FilterTracks([movedTrack], ["Chill"], TagMatchMode.And));

        // Assert 4: リスニング統計・再生履歴・最近再生した曲が TrackId で維持・合算されていること
        TrackListeningStat? reloadedStat = await reloadedStatsRepo.GetTrackStatAsync(movedTrack.Id);
        Assert.NotNull(reloadedStat);
        Assert.Equal(2, reloadedStat!.PlayCount);
        Assert.Equal(TimeSpan.FromSeconds(480), reloadedStat.TotalListeningDuration);
        Assert.Equal(playedAt2, reloadedStat.LastPlayedAt);
        Assert.Equal(playedAt2, reloadedStat.RecentPlayedAt);

        var recentEntries = await ((AudioEffector.Domain.Repositories.IRecentTrackRepository)reloadedStatsRepo).GetRecentAsync();
        Assert.Single(recentEntries);
        Assert.Equal(movedTrack.Id, recentEntries[0].TrackId);

        LibraryStatsSnapshot libSnapshot = libraryStatsService.GetStats(
            new LibraryStatsQuery(PeriodFilter: StatsPeriodFilter.AllTime, LibraryTracks: [movedTrack]));
        Assert.Equal(2, libSnapshot.Summary.TotalPlayCount);
        Assert.Equal(1, libSnapshot.Summary.UniqueTrackCount);
        Assert.Equal(movedTrack.FilePath, libSnapshot.TopTracks[0].FilePath);

        // Assert 5: 永続化 JSON に FilePath キーが主キーとして保存されていないこと
        string favoritesJson = await File.ReadAllTextAsync(dataProvider.GetFilePath("favorites.json"));
        string tagsJson = await File.ReadAllTextAsync(dataProvider.GetFilePath("TrackTags.json"));
        string statsJson = await File.ReadAllTextAsync(dataProvider.GetFilePath("ListeningStats.json"));
        Assert.Contains(movedTrack.Id.Value.ToString(), favoritesJson);
        Assert.DoesNotContain("LastKnownFilePath", favoritesJson);
        Assert.Contains(movedTrack.Id.Value.ToString(), tagsJson);
        Assert.DoesNotContain("OldFolder", tagsJson);
        Assert.Contains(movedTrack.Id.Value.ToString(), statsJson);
        Assert.DoesNotContain("FilePath", statsJson);
    }
}
