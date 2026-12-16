using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Repository;

namespace AudioEffector.Infrastructure.Tests.Integration;

/// <summary>
/// 同一データディレクトリ上でトラック・プレイリスト・お気に入り・スマートタグの 4 リポジトリを結合し、
/// 楽曲登録・紐づけ・ファイルパス変更（再スキャン復帰）を経ても <see cref="TrackId"/> による横断参照が
/// 破損せず復元されることを検証する結合テスト（IT-PERSIST-007）。
/// </summary>
[Trait("Category", "Integration")]
public sealed class CrossStoreTrackIdentityIntegrationTests : IDisposable
{
    private readonly string _tempDirectory;

    public CrossStoreTrackIdentityIntegrationTests()
    {
        _tempDirectory = Path.Combine(
            Path.GetTempPath(),
            $"AudioEffector_IT_PERSIST_007_{Guid.NewGuid():N}");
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
    /// 楽曲をプレイリスト・お気に入り・スマートタグへ紐づけた後に利用不可化およびファイルパス変更で復帰しても、
    /// 全ストア再読み込み後に同一 TrackId で横断参照が完全に維持されることを検証します。
    /// </summary>
    [Fact]
    public async Task 横断永続化と再スキャン復帰_ファイル移動後に同一TrackIdで更新_全ストアの参照が維持される()
    {
        // Arrange
        var dataDirectoryProvider = new DataDirectoryProvider(_tempDirectory);
        var fileLockHelper = new JsonFileLockHelper();

        var originalPath = AudioPath.Create(@"C:\Music\OldFolder\NightDrive.flac");
        var movedPath = AudioPath.Create(@"D:\Archive\NewFolder\NightDrive_Remastered.flac");
        var trackId = TrackId.New();

        var initialTrack = new Track(
            id: trackId,
            filePath: originalPath,
            title: "Night Drive",
            artist: "SynthWave",
            album: "Midnight",
            duration: TimeSpan.FromSeconds(245),
            year: 2025,
            trackNumber: 3,
            bitrate: 1024,
            sampleRate: 48000,
            bitsPerSample: 24,
            format: "FLAC",
            genre: "Synthwave",
            isFavorite: true,
            isLossless: true,
            isHiRes: true);

        PlaylistId playlistId;
        var tagRepo = new JsonTagRepository(dataDirectoryProvider, fileLockHelper);
        using (var trackRepo = new JsonTrackRepository(dataDirectoryProvider, fileLockHelper))
        using (var playlistRepo = new JsonPlaylistRepository(dataDirectoryProvider, fileLockHelper))
        using (var favoriteRepo = new JsonFavoriteRepository(dataDirectoryProvider, fileLockHelper))
        {
            await trackRepo.SaveAsync(initialTrack);

            var playlist = new UserPlaylist(
                PlaylistId.New(),
                "Drive Mix",
                [trackId],
                DateTime.UtcNow,
                DateTime.UtcNow);
            playlistId = playlist.Id;
            await playlistRepo.SaveAsync(playlist);
            await favoriteRepo.AddAsync(trackId);
            await tagRepo.AddTagAsync(trackId, TagName.From("night-drive"));
            await tagRepo.AddTagAsync(trackId, TagName.From("synthwave"));

            // Act 1: 一時利用不可化（オフライン化）
            initialTrack.MarkUnavailable();
            await trackRepo.SaveAsync(initialTrack);

            // Act 2: ファイル移動後の再スキャン復帰（同一 TrackId・新パスで利用可能状態へ戻す）
            initialTrack.Relocate(movedPath);
            await trackRepo.SaveAsync(initialTrack);
        }

        // Assert: 全リポジトリを新規インスタンスで再読み込みし、横断整合性を検証
        using var sut = new JsonTrackRepository(dataDirectoryProvider, fileLockHelper);
        using var verifyPlaylistRepo = new JsonPlaylistRepository(dataDirectoryProvider, fileLockHelper);
        using var verifyFavoriteRepo = new JsonFavoriteRepository(dataDirectoryProvider, fileLockHelper);
        var verifyTagRepo = new JsonTagRepository(dataDirectoryProvider, fileLockHelper);

        Track? restoredTrack = await sut.GetByIdAsync(trackId);
        UserPlaylist? restoredPlaylist = await verifyPlaylistRepo.GetByIdAsync(playlistId);
        bool isFavorite = await verifyFavoriteRepo.ContainsAsync(trackId);
        IReadOnlyList<TagName> restoredTags = await verifyTagRepo.GetTagsByTrackIdAsync(trackId);

        Assert.NotNull(restoredTrack);
        Assert.Equal(movedPath.Value, restoredTrack.FilePath.Value);
        Assert.True(restoredTrack.IsAvailable);

        Assert.NotNull(restoredPlaylist);
        Assert.Single(restoredPlaylist.TrackIds);
        Assert.Equal(trackId, restoredPlaylist.TrackIds[0]);

        Assert.True(isFavorite);
        Assert.Equal(2, restoredTags.Count);
        Assert.Contains(restoredTags, t => string.Equals(t.Value, "night-drive", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(restoredTags, t => string.Equals(t.Value, "synthwave", StringComparison.OrdinalIgnoreCase));
    }
}
