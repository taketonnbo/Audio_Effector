using System;
using System.IO;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure;
using AudioEffector.Infrastructure.Repository;
using Microsoft.Extensions.DependencyInjection;

namespace AudioEffector.Infrastructure.Tests.Integration;

/// <summary>
/// データ保存先移行（<see cref="DataDirectoryMigrationService"/>）完了後に
/// <see cref="IDataDirectoryProvider"/> の動的パス更新を通じて DI 登録済みの全 JSON リポジトリが
/// 新ディレクトリからデータを即座に読み出せ、設定ファイル本体は既定ディレクトリに残留することを検証する結合テスト（IT-DI-006）。
/// </summary>
[Trait("Category", "Integration")]
public sealed class DataDirectoryMigrationReloadIntegrationTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _sourceDir;
    private readonly string _targetDir;

    public DataDirectoryMigrationReloadIntegrationTests()
    {
        _tempRoot = Path.Combine(
            Path.GetTempPath(),
            $"AudioEffector_IT_DI_006_{Guid.NewGuid():N}");
        _sourceDir = Path.Combine(_tempRoot, "default_data");
        _targetDir = Path.Combine(_tempRoot, "custom_data");
        Directory.CreateDirectory(_sourceDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // 一時ディレクトリ削除エラーは無視
        }
    }

    /// <summary>
    /// DI フル登録された全 JSON リポジトリへデータを保存したのち保存先を移行すると、
    /// 新ディレクトリへ全管理対象ファイルがコピーされて同一リポジトリインスタンスから読み出せ、
    /// settings.json は既定ディレクトリに残留することを検証します。
    /// </summary>
    [Fact]
    public async Task ChangeDataDirectoryAsync_DI登録済み全リポジトリ保存後に移行実行_新ディレクトリから即座に読み出せ設定は既定ディレクトリに残留する()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddInfrastructureServices(dataDirectory: _sourceDir);
        using ServiceProvider provider = services.BuildServiceProvider();

        var dataDirectoryProvider = provider.GetRequiredService<IDataDirectoryProvider>();
        var fileLockHelper = provider.GetRequiredService<IJsonFileLockHelper>();
        var settingsRepository = provider.GetRequiredService<ISettingsRepository>();
        using var settingsService = new SettingsApplicationService(settingsRepository, dataDirectoryProvider, fileLockHelper);

        var trackRepo = provider.GetRequiredService<ITrackRepository>();
        var playlistRepo = provider.GetRequiredService<IPlaylistRepository>();
        var favoriteRepo = provider.GetRequiredService<IFavoriteRepository>();
        var tagRepo = provider.GetRequiredService<ITagRepository>();
        var statsRepo = provider.GetRequiredService<IListeningStatsRepository>();
        var recentRepo = provider.GetRequiredService<IRecentTrackRepository>();

        var track = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\MigrationTrack.flac"),
            title: "MigrationTrack",
            artist: "MigrationArtist",
            album: "MigrationAlbum",
            duration: TimeSpan.FromSeconds(210),
            year: 2026,
            trackNumber: 1,
            bitrate: 1000,
            sampleRate: 48000,
            bitsPerSample: 24,
            format: "FLAC",
            genre: "Rock",
            isFavorite: true,
            isLossless: true,
            isHiRes: true);

        await trackRepo.SaveAsync(track);
        var playlist = new UserPlaylist(PlaylistId.New(), "MigratedPlaylist", [track.Id], DateTime.UtcNow, DateTime.UtcNow);
        await playlistRepo.SaveAsync(playlist);
        await favoriteRepo.AddAsync(track.Id);
        await tagRepo.AddTagAsync(track.Id, TagName.From("favorite-rock"));
        await statsRepo.RecordPlaybackAsync(track.Id, DateTime.Now, TimeSpan.FromSeconds(210));
        await recentRepo.RecordPlayedAsync(track.Id, DateTime.Now);

        // 既定ディレクトリへ settings.json を保存
        await settingsService.SaveSettingsAsync(AppSettings.Default);
        Assert.True(File.Exists(Path.Combine(_sourceDir, "settings.json")));

        var sut = new DataDirectoryMigrationService(dataDirectoryProvider, settingsService, fileLockHelper);

        // Act
        DataDirectoryChangeResult result = await sut.ChangeDataDirectoryAsync(_targetDir, DataMigrationMode.Copy);

        // Assert: 移行結果とファイル配置（settings.json は既定ディレクトリ残留、管理対象ファイルは新ディレクトリへコピー）
        Assert.True(result.Succeeded, result.ErrorMessage);
        Assert.True(result.Changed);
        Assert.Equal(_targetDir, dataDirectoryProvider.DataDirectory);
        Assert.True(File.Exists(Path.Combine(_sourceDir, "settings.json")));
        Assert.False(File.Exists(Path.Combine(_targetDir, "settings.json")));
        Assert.True(File.Exists(Path.Combine(_targetDir, "tracks.json")));
        Assert.True(File.Exists(Path.Combine(_targetDir, "playlists.json")));
        Assert.True(File.Exists(Path.Combine(_targetDir, "favorites.json")));
        Assert.True(File.Exists(Path.Combine(_targetDir, "TrackTags.json")));
        Assert.True(File.Exists(Path.Combine(_targetDir, "ListeningStats.json")));

        // Assert: 元ディレクトリのデータファイルを削除しても DI 登録済みの全リポジトリが新ディレクトリから即座に読み出せる
        foreach (string fileName in DataDirectoryMigrationService.DefaultManagedFileNames)
        {
            string oldPath = Path.Combine(_sourceDir, fileName);
            if (File.Exists(oldPath))
            {
                File.Delete(oldPath);
            }
        }

        Assert.Single(await trackRepo.GetAllAsync());
        Assert.Single(await playlistRepo.GetAllAsync());
        Assert.True(await favoriteRepo.ContainsAsync(track.Id));
        var tags = await tagRepo.GetTagsByTrackIdAsync(track.Id);
        Assert.Contains(tags, t => string.Equals(t.Value, "favorite-rock", StringComparison.OrdinalIgnoreCase));
        TrackListeningStat? migratedStat = await statsRepo.GetTrackStatAsync(track.Id);
        Assert.NotNull(migratedStat);
        Assert.Equal(1, migratedStat.PlayCount);
        Assert.Single(await recentRepo.GetRecentAsync());
    }
}
