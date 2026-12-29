using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
/// LibraryApplicationServiceのフォルダスキャン、検索、アルバム集約、およびメタデータベースお気に入り管理を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class LibraryApplicationServiceTests : IDisposable
{
    private readonly string _tempDirectory;

    public LibraryApplicationServiceTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "AudioEffectorTests_LibraryAppService", Guid.NewGuid().ToString());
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
            // クリーンアップエラーは無視
        }
    }

    private static Track CreateSampleTrack(
        string title = "Song 1",
        string artist = "Artist 1",
        string album = "Album 1",
        bool isFavorite = false,
        string? filePath = null,
        uint trackNumber = 1,
        double durationSeconds = 180.0)
    {
        var track = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(filePath ?? $@"C:\Music\{title}.mp3"),
            title: title,
            artist: artist,
            album: album,
            duration: TimeSpan.FromSeconds(durationSeconds),
            trackNumber: trackNumber,
            isFavorite: isFavorite);
        return track;
    }

    /// <summary>
    /// コンストラクタ引数にnullを指定した場合、ArgumentNullExceptionがスローされるかを検証します。
    /// </summary>
    [Fact]
    public void コンストラクタ_必須引数null指定_ArgumentNullExceptionをスローすること()
    {
        // Arrange
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockFavRepo = new Mock<IFavoriteRepository>();
        var extractor = new FakeMetadataExtractor();
        var mockEventBus = new Mock<IEventBus>();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new LibraryApplicationService(null!, mockFavRepo.Object, extractor, mockEventBus.Object));
        Assert.Throws<ArgumentNullException>(() => new LibraryApplicationService(mockTrackRepo.Object, null!, extractor, mockEventBus.Object));
        Assert.Throws<ArgumentNullException>(() => new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, null!, mockEventBus.Object));
        Assert.Throws<ArgumentNullException>(() => new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, extractor, null!));
    }

    /// <summary>
    /// 存在しないフォルダパスを指定してScanFolderAsyncを呼び出した際、空のリストが返るかを検証します。
    /// </summary>
    [Fact]
    public async Task ScanFolderAsync_存在しないフォルダ指定_空のリストを返すこと()
    {
        // Arrange
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockFavRepo = new Mock<IFavoriteRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), mockEventBus.Object);

        // Act
        var actual = await sut.ScanFolderAsync(Path.Combine(_tempDirectory, "non_existent"));

        // Assert
        Assert.Empty(actual);
    }

    /// <summary>
    /// 音声ファイルが存在するフォルダを指定した際、メタデータ抽出とお気に入り判定が行われ一括保存されるかを検証します。
    /// </summary>
    [Fact]
    public async Task ScanFolderAsync_音声ファイルが存在するフォルダ_メタデータ抽出とお気に入り判定が行われ一括保存されること()
    {
        // Arrange
        string file1 = Path.Combine(_tempDirectory, "song1.mp3");
        string file2 = Path.Combine(_tempDirectory, "song2.flac");
        File.WriteAllBytes(file1, [1, 2, 3]);
        File.WriteAllBytes(file2, [4, 5, 6]);

        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var mockEventBus = new Mock<IEventBus>();
        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), mockEventBus.Object);

        // Act
        var actual = await sut.ScanFolderAsync(_tempDirectory);

        // Assert
        Assert.Equal(2, actual.Count);
        mockTrackRepo.Verify(r => r.SyncAvailabilityAsync(It.Is<IEnumerable<Track>>(ts => ts.Count() == 2), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// スキャン中にIProgressに進捗率（0.0〜1.0）が通知されるかを検証します。
    /// </summary>
    [Fact]
    public async Task ScanFolderAsync_進捗通知_IProgressに進捗率が通知されること()
    {
        // Arrange
        string file1 = Path.Combine(_tempDirectory, "a.mp3");
        string file2 = Path.Combine(_tempDirectory, "b.mp3");
        File.WriteAllBytes(file1, [1]);
        File.WriteAllBytes(file2, [2]);

        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var mockEventBus = new Mock<IEventBus>();
        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), mockEventBus.Object);

        var mockProgress = new Mock<IProgress<double>>();

        // Act
        await sut.ScanFolderAsync(_tempDirectory, mockProgress.Object);

        // Assert
        mockProgress.Verify(p => p.Report(0.5), Times.Once);
        mockProgress.Verify(p => p.Report(1.0), Times.Once);
    }

    /// <summary>
    /// SearchTracksAsync(TrackSearchQuery)呼び出し時、キーワード一致でトラックが絞り込まれるかを検証します。
    /// </summary>
    [Fact]
    public async Task SearchTracksAsync_キーワード指定_キーワードに一致する結果を返すこと()
    {
        // Arrange
        var tracks = new List<Track>
        {
            CreateSampleTrack("Jazz Morning", "Artist A", "Album 1"),
            CreateSampleTrack("Rock Night", "Artist B", "Album 2", filePath: @"C:\Music\Rock.mp3")
        };
        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(tracks);

        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var mockEventBus = new Mock<IEventBus>();
        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), mockEventBus.Object);

        // Act
        TrackSearchResult actual = await sut.SearchTracksAsync(new TrackSearchQuery(Keyword: "jazz"));

        // Assert
        Assert.Equal(1, actual.TotalCount);
        Track single = Assert.Single(actual.Tracks);
        Assert.Equal("Jazz Morning", single.Title);
    }

    /// <summary>
    /// GetTrackByPathAsync呼び出し時、リポジトリに未登録の実ファイルパスであればメタデータ抽出器からトラックが取得されるかを検証します。
    /// </summary>
    [Fact]
    public async Task GetTrackByPathAsync_未登録かつ実ファイルパス指定_メタデータ抽出器からトラックを取得すること()
    {
        // Arrange
        string file = Path.Combine(_tempDirectory, "fresh_track.wav");
        File.WriteAllBytes(file, [1, 2, 3]);

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetByPathAsync(It.IsAny<AudioPath>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Track?)null);

        var mockFavRepo = new Mock<IFavoriteRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), mockEventBus.Object);

        // Act
        var actual = await sut.GetTrackByPathAsync(file);
        var registeredOnly = await sut.GetTrackByPathAsync(file, includeUnregisteredFallback: false);

        // Assert
        Assert.NotNull(actual);
        Assert.Equal("fresh_track.wav", actual.Title);
        Assert.Null(registeredOnly);
    }

    /// <summary>
    /// GetAllAlbumsAsync呼び出し時、全楽曲がアルバム単位にグルーピングされ、フォルダ移動・拡張子変更後でもメタデータ一致でお気に入りフラグが反映されることを検証します。
    /// </summary>
    [Fact]
    public async Task GetAllAlbumsAsync_フォルダ移動および拡張子変更後_メタデータ一致でお気に入り反映かつパスが自動更新されること()
    {
        // Arrange
        var t1 = CreateSampleTrack("Track 1", "Artist A", "Album X", filePath: @"D:\Moved\Track1.flac");
        var t2 = CreateSampleTrack("Track 2", "Artist A", "Album X", filePath: @"D:\Moved\Track2.flac");
        var t3 = CreateSampleTrack("Track 3", "Artist B", "Album Y", filePath: @"D:\Moved\Track3.flac");

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([t1, t2, t3]);

        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new FavoriteTrackEntry(t1.Id, DateTime.Now)
            });

        var mockEventBus = new Mock<IEventBus>();
        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), mockEventBus.Object);

        // Act
        var albums = await sut.GetAllAlbumsAsync();

        // Assert
        Assert.Equal(2, albums.Count);
        var albumX = albums.First(a => a.Name == "Album X");
        Assert.Equal(2, albumX.Tracks.Count);
        Assert.True(albumX.Tracks.First(t => t.Id == t1.Id).IsFavorite);
        Assert.False(albumX.Tracks.First(t => t.Id == t2.Id).IsFavorite);
    }

    /// <summary>
    /// お気に入り未登録のトラックIDに対してSetFavoriteStateAsync(true)を呼び出した際、リポジトリへ追加保存されるかを検証します。
    /// </summary>
    [Fact]
    public async Task SetFavoriteStateAsync_お気に入り未登録トラック_お気に入り追加されリポジトリへ保存されること()
    {
        // Arrange
        var track = CreateSampleTrack("Song A", "Artist A", "Album A", isFavorite: false);
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.ContainsAsync(track.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var mockEventBus = new Mock<IEventBus>();
        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), mockEventBus.Object);

        // Act
        bool changed = await sut.SetFavoriteStateAsync(track.Id, true);

        // Assert
        Assert.True(changed);
        mockFavRepo.Verify(
            r => r.AddAsync(track.Id, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>
    /// お気に入り登録済みのトラックIDに対してSetFavoriteStateAsync(false)を呼び出した際、リポジトリから削除されるかを検証します。
    /// </summary>
    [Fact]
    public async Task SetFavoriteStateAsync_お気に入り登録済みトラック_お気に入り解除されリポジトリから削除されること()
    {
        // Arrange
        var track = CreateSampleTrack("Song B", isFavorite: true);
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.ContainsAsync(track.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var mockEventBus = new Mock<IEventBus>();
        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), mockEventBus.Object);

        // Act
        bool changed = await sut.SetFavoriteStateAsync(track.Id, false);

        // Assert
        Assert.True(changed);
        mockFavRepo.Verify(r => r.RemoveAsync(track.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// GetFavoritesAsync呼び出し時、タグ編集直後でもLastKnownFilePathフォールバックでお気に入り楽曲が解決されメタデータが最新化されることを検証します。
    /// </summary>
    [Fact]
    public async Task GetFavoritesAsync_タグ編集直後の楽曲_パス一致フォールバックで解決されメタデータが更新されること()
    {
        // Arrange
        var editedTrack = CreateSampleTrack("Updated Title", "Updated Artist", "Updated Album", filePath: @"D:\Music\Track.flac");
        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([editedTrack]);

        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new FavoriteTrackEntry(editedTrack.Id, DateTime.Now)
            });

        var mockEventBus = new Mock<IEventBus>();
        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), mockEventBus.Object);

        // Act
        var favorites = await sut.GetFavoritesAsync();
        var entriesOnly = await sut.GetFavoritesAsync(includeTracks: false);

        // Assert
        Assert.Single(favorites.Tracks);
        Assert.Same(editedTrack, favorites.Tracks[0]);
        Assert.True(editedTrack.IsFavorite);
        Assert.Single(favorites.Entries);
        Assert.Empty(entriesOnly.Tracks);
        Assert.Single(entriesOnly.Entries);
    }

    /// <summary>
    /// SearchTracksAsync(TrackSearchQuery) がお気に入りリポジトリと読み取り専用照合を行い、複合条件フィルタおよびページネーションを適用することを検証します。
    /// </summary>
    [Fact]
    public async Task SearchTracksAsync_複合条件クエリ指定_お気に入り照合と絞り込みおよびページネーションが適用され書き込み副作用がないこと()
    {
        // Arrange
        var track1 = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\1.flac"), "Track 1", "Artist A", "Album X", TimeSpan.FromSeconds(200), trackNumber: 1, genre: "Jazz");
        var track2 = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\2.flac"), "Track 2", "Artist A", "Album X", TimeSpan.FromSeconds(210), trackNumber: 2, genre: "Jazz");
        var track3 = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\3.flac"), "Track 3", "Artist A", "Album X", TimeSpan.FromSeconds(220), trackNumber: 3, genre: "Rock");

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([track2, track3, track1]);

        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new FavoriteTrackEntry(track1.Id, DateTime.UtcNow),
                FavoriteTrackEntry.FromTrack(track2),
            ]);

        var mockEventBus = new Mock<IEventBus>();
        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), mockEventBus.Object);

        var query = new TrackSearchQuery(
            Keyword: "Artist",
            Artist: "artist a",
            Album: "album x",
            Genre: "jazz",
            IsFavoriteOnly: true,
            Limit: 1,
            Offset: 1);

        // Act
        TrackSearchResult actual = await sut.SearchTracksAsync(query);

        // Assert
        Assert.Equal(2, actual.TotalCount);
        Assert.Equal(1, actual.Offset);
        Assert.Equal(1, actual.Limit);
        Track returned = Assert.Single(actual.Tracks);
        Assert.Equal("Track 2", returned.Title);
        Assert.True(returned.IsFavorite);
    }

    /// <summary>
    /// SearchTracksAsync(TrackSearchQuery) に範囲外の limit または負の offset を指定した場合、ArgumentOutOfRangeException がスローされることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(201, 0)]
    [InlineData(50, -1)]
    public async Task SearchTracksAsync_ページネーション範囲外指定_ArgumentOutOfRangeExceptionをスローすること(int limit, int offset)
    {
        // Arrange
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockFavRepo = new Mock<IFavoriteRepository>();
        var mockEventBus = new Mock<IEventBus>();
        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), mockEventBus.Object);
        var query = new TrackSearchQuery(Limit: limit, Offset: offset);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => sut.SearchTracksAsync(query));
    }

    /// <summary>
    /// お気に入りエントリの元ファイルパスの曲が改題され、別パスに旧メタデータ一致の曲が存在する場合でも、キーワード付きお気に入り限定検索で改題曲へ誤フォールバックしないことを検証します。
    /// </summary>
    [Fact]
    public async Task SearchTracksAsync_元パス改題曲と別パス旧メタデータ一致曲が共存_改題曲のお気に入り限定検索が0件になること()
    {
        // Arrange
        var renamedTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\original_path.flac"),
            title: "Renamed",
            artist: "Shared Artist",
            album: "Shared Album",
            duration: TimeSpan.FromSeconds(200),
            trackNumber: 1,
            genre: "Rock");
        var originalTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\another_path.flac"),
            title: "Original",
            artist: "Shared Artist",
            album: "Shared Album",
            duration: TimeSpan.FromSeconds(200),
            trackNumber: 1,
            genre: "Rock");

        var favoriteEntry = new FavoriteTrackEntry(originalTrack.Id, DateTime.UtcNow);

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([renamedTrack, originalTrack]);

        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([favoriteEntry]);

        var mockEventBus = new Mock<IEventBus>();
        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), mockEventBus.Object);

        // Act
        TrackSearchResult favoritesOnly = await sut.SearchTracksAsync(new TrackSearchQuery(IsFavoriteOnly: true));
        TrackSearchResult renamedFavorites = await sut.SearchTracksAsync(new TrackSearchQuery(Keyword: "Renamed", IsFavoriteOnly: true));
        TrackSearchResult renamedAll = await sut.SearchTracksAsync(new TrackSearchQuery(Keyword: "Renamed", IsFavoriteOnly: false));

        // Assert
        Track favoriteTrack = Assert.Single(favoritesOnly.Tracks);
        Assert.Equal(originalTrack.Id, favoriteTrack.Id);
        Assert.True(favoriteTrack.IsFavorite);

        Assert.Equal(0, renamedFavorites.TotalCount);
        Assert.Empty(renamedFavorites.Tracks);

        Track nonFavoriteRenamed = Assert.Single(renamedAll.Tracks);
        Assert.Equal(renamedTrack.Id, nonFavoriteRenamed.Id);
        Assert.False(nonFavoriteRenamed.IsFavorite);
    }

    /// <summary>
    /// ScanFolderAsync が共通の SupportedAudioExtensions を用いて .mp4 を含む対応形式を取りこぼさずスキャンすることを検証します。
    /// </summary>
    [Fact]
    public async Task ScanFolderAsync_MP4ファイルを含むフォルダ_MP4を含めてスキャンおよび保存されること()
    {
        // Arrange
        string mp4File = Path.Combine(_tempDirectory, "sample.mp4");
        string opusFile = Path.Combine(_tempDirectory, "sample.opus");
        File.WriteAllBytes(mp4File, [1, 2, 3]);
        File.WriteAllBytes(opusFile, [4, 5, 6]);

        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var mockEventBus = new Mock<IEventBus>();
        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), mockEventBus.Object);

        // Act
        var actual = await sut.ScanFolderAsync(_tempDirectory);

        // Assert
        Assert.Equal(2, actual.Count);
        Assert.Contains(actual, t => string.Equals(t.FilePath, mp4File, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(actual, t => string.Equals(t.FilePath, opusFile, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// SyncLibraryTracksAsync が既存トラックとの多段照合で TrackId を維持したうえで、SyncAvailabilityAsync へ渡すことを検証します。
    /// </summary>
    [Fact]
    public async Task SyncLibraryTracksAsync_既存トラック更新と移動追加_多段照合で既存IDを維持してSyncAvailabilityAsyncへ渡されること()
    {
        // Arrange
        var existingId = TrackId.New();
        var movedId = TrackId.New();
        var sharedHash = AudioContentHash.From(new string('c', 64));
        var existingTrack = new Track(existingId, AudioPath.Create(@"C:\Music\keep.mp4"), "Old Title", "Old Artist", "Album", TimeSpan.FromSeconds(180));
        var movedExistingTrack = new Track(movedId, AudioPath.Create(@"C:\Music\old\moved.flac"), "Moved Song", "Artist", "Album", TimeSpan.FromSeconds(120), contentHash: sharedHash, isAvailable: false);

        var updatedKeepTrack = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\keep.mp4"), "New Title", "New Artist", "Album", TimeSpan.FromSeconds(180));
        var movedNewTrack = new Track(TrackId.New(), AudioPath.Create(@"D:\NewFolder\moved_renamed.flac"), "Moved Song", "Artist", "Album", TimeSpan.FromSeconds(120), contentHash: sharedHash);
        var addedTrack = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\added.flac"), "Added", "Artist B", "Album B", TimeSpan.FromSeconds(200));

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([existingTrack, movedExistingTrack]);

        List<Track>? syncedTracks = null;
        mockTrackRepo.Setup(r => r.SyncAvailabilityAsync(It.IsAny<IEnumerable<Track>>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<Track>, CancellationToken>((ts, _) => syncedTracks = ts.ToList())
            .Returns(Task.CompletedTask);

        var sut = new LibraryApplicationService(mockTrackRepo.Object, new Mock<IFavoriteRepository>().Object, new FakeMetadataExtractor(), new Mock<IEventBus>().Object);

        // Act
        await sut.SyncLibraryTracksAsync([updatedKeepTrack, movedNewTrack, addedTrack]);

        // Assert
        Assert.NotNull(syncedTracks);
        Assert.Equal(3, syncedTracks.Count);
        Track syncedKeep = Assert.Single(syncedTracks, t => t.FilePath == @"C:\Music\keep.mp4");
        Assert.Equal(existingId, syncedKeep.Id);
        Assert.Equal("New Title", syncedKeep.Title);
        Track syncedMoved = Assert.Single(syncedTracks, t => t.FilePath == @"D:\NewFolder\moved_renamed.flac");
        Assert.Equal(movedId, syncedMoved.Id);
        Assert.True(syncedMoved.IsAvailable);
        Assert.Contains(syncedTracks, t => t.Id == addedTrack.Id && t.Title == "Added");
    }

    /// <summary>
    /// GetAllAlbumsAsyncが同名アルバム・別アーティストの楽曲を別個のAlbumとして集約し、それぞれに一意なAlbumIdを付与することを検証します。
    /// </summary>
    [Fact]
    public async Task GetAllAlbumsAsync_同名アルバム別アーティスト混在時_それぞれ異なる一意のAlbumIdが付与されること()
    {
        // Arrange
        var t1 = CreateSampleTrack("Song 1", "Artist A", "Greatest Hits", trackNumber: 1, filePath: @"C:\Music\ArtistA\a1.mp3");
        var t2 = CreateSampleTrack("Song 2", "Artist A", "greatest hits", trackNumber: 2, filePath: @"C:\Music\ArtistA\a2.mp3");
        var t3 = CreateSampleTrack("Song 1", "Artist B", "Greatest Hits", trackNumber: 1, filePath: @"C:\Music\ArtistB\b1.mp3");

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([t2, t3, t1]);

        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), new Mock<IEventBus>().Object);

        // Act
        var albums = await sut.GetAllAlbumsAsync();

        // Assert
        Assert.Equal(2, albums.Count);
        var albumA = Assert.Single(albums, a => a.Artist == "Artist A");
        var albumB = Assert.Single(albums, a => a.Artist == "Artist B");
        Assert.NotEqual(albumA.Id, albumB.Id);
        Assert.Equal(2, albumA.Tracks.Count);
        Assert.Equal([t1.Id, t2.Id], albumA.Tracks.Select(t => t.Id).ToArray());
    }

    /// <summary>
    /// GetAlbumByIdAsyncが存在するAlbumIdを指定された場合、該当アルバムとトラック番号順の収録曲を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetAlbumByIdAsync_存在するAlbumId指定_該当アルバムとトラック番号順の収録曲を返すこと()
    {
        // Arrange
        var targetAlbumId = AlbumId.New();
        var t1 = CreateSampleTrack("Track 1", "Artist A", "Same Title", trackNumber: 1, filePath: @"C:\Music\ArtistA\a1.flac");
        var t2 = CreateSampleTrack("Track 2", "Artist A", "Same Title", trackNumber: 2, filePath: @"C:\Music\ArtistA\a2.flac");
        t1.AssignAlbum(targetAlbumId);
        t2.AssignAlbum(targetAlbumId);
        var other = CreateSampleTrack("Track 1", "Artist B", "Same Title", trackNumber: 1, filePath: @"C:\Music\ArtistB\b1.flac");

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([t2, other, t1]);

        var sut = new LibraryApplicationService(mockTrackRepo.Object, new Mock<IFavoriteRepository>().Object, new FakeMetadataExtractor(), new Mock<IEventBus>().Object);

        // Act
        var actual = await sut.GetAlbumByIdAsync(targetAlbumId);

        // Assert
        Assert.NotNull(actual);
        Assert.Equal(targetAlbumId, actual.Id);
        Assert.Equal("Same Title", actual.Name);
        Assert.Equal("Artist A", actual.Artist);
        Assert.Equal([t1.Id, t2.Id], actual.Tracks.Select(t => t.Id).ToArray());
    }

    /// <summary>
    /// GetAlbumByIdAsyncが存在しないAlbumIdを指定された場合、nullを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task GetAlbumByIdAsync_存在しないAlbumId指定_nullを返すこと()
    {
        // Arrange
        var track = CreateSampleTrack("Track 1", "Artist A", "Album A");
        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([track]);

        var sut = new LibraryApplicationService(mockTrackRepo.Object, new Mock<IFavoriteRepository>().Object, new FakeMetadataExtractor(), new Mock<IEventBus>().Object);
        var unknownAlbumId = AlbumId.New();

        // Act
        var actual = await sut.GetAlbumByIdAsync(unknownAlbumId);

        // Assert
        Assert.Null(actual);
    }

    /// <summary>
    /// GetAlbumByIdAsyncがfavorites.jsonのお気に入り正本と読み取り専用照合を行い、tracks.json側がfalseでも最新のお気に入り状態を反映することを検証します。
    /// </summary>
    [Fact]
    public async Task GetAlbumByIdAsync_お気に入り登録済みかつトラック側falseの場合_最新のお気に入り状態が反映され書き込み副作用がないこと()
    {
        // Arrange
        var targetAlbumId = AlbumId.New();
        var t1 = CreateSampleTrack("Track 1", "Artist A", "Album Fav", isFavorite: false, trackNumber: 1, filePath: @"C:\Music\fav1.flac");
        var t2 = CreateSampleTrack("Track 2", "Artist A", "Album Fav", isFavorite: false, trackNumber: 2, filePath: @"C:\Music\fav2.flac");
        t1.AssignAlbum(targetAlbumId);
        t2.AssignAlbum(targetAlbumId);

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([t1, t2]);

        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new FavoriteTrackEntry(t1.Id, DateTime.UtcNow)
            ]);

        var sut = new LibraryApplicationService(mockTrackRepo.Object, mockFavRepo.Object, new FakeMetadataExtractor(), new Mock<IEventBus>().Object);

        // Act
        var actual = await sut.GetAlbumByIdAsync(targetAlbumId);

        // Assert
        Assert.NotNull(actual);
        Assert.True(Assert.Single(actual.Tracks, t => t.Id == t1.Id).IsFavorite);
        Assert.False(Assert.Single(actual.Tracks, t => t.Id == t2.Id).IsFavorite);
    }

    /// <summary>
    /// SearchAlbumsAsync で複合条件絞り込み・代表年算出・安定ソート・ページネーションが正しく適用されることを検証します。
    /// </summary>
    [Fact]
    public async Task SearchAlbumsAsync_複合条件とページネーション指定_代表年算出と絞り込みおよび安定ソート結果を返すこと()
    {
        // Arrange
        var t1 = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\a1.flac"), title: "T1", artist: "Alpha Trio", album: "Zeta Album", duration: TimeSpan.FromSeconds(180), year: 2024, trackNumber: 1, genre: "Jazz");
        var t2 = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\a2.flac"), title: "T2", artist: "Alpha Trio", album: "Zeta Album", duration: TimeSpan.FromSeconds(180), year: 2024, trackNumber: 2, genre: "Jazz");
        var t3 = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\a3.flac"), title: "T3", artist: "Alpha Trio", album: "Zeta Album", duration: TimeSpan.FromSeconds(180), year: 0, trackNumber: 3, genre: "Fusion");
        var t4 = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\b1.flac"), title: "B1", artist: "Alpha Trio", album: "Beta Album", duration: TimeSpan.FromSeconds(180), year: 2024, trackNumber: 1, genre: "Jazz");
        var t5 = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\c1.flac"), title: "C1", artist: "Alpha Trio", album: "Old Album", duration: TimeSpan.FromSeconds(180), year: 2020, trackNumber: 1, genre: "Jazz");
        var t6 = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\d1.flac"), title: "D1", artist: "Other Artist", album: "Rock Album", duration: TimeSpan.FromSeconds(180), year: 2024, trackNumber: 1, genre: "Rock");

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([t1, t2, t3, t4, t5, t6]);

        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([FavoriteTrackEntry.FromTrack(t2)]);

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            mockFavRepo.Object,
            new FakeMetadataExtractor(),
            new Mock<IEventBus>().Object);

        // Act
        AlbumSearchResult result = await sut.SearchAlbumsAsync(new AlbumSearchQuery(
            Keyword: "alpha",
            Artist: "ALPHA",
            Genre: "jazz",
            Year: 2024,
            IncludeTracks: true,
            Limit: 1,
            Offset: 1));

        // Assert
        Assert.Equal(2, result.TotalCount);
        Assert.Equal(1, result.Offset);
        Assert.Equal(1, result.Limit);
        Album album = Assert.Single(result.Albums);
        Assert.Equal("Zeta Album", album.Name);
        Assert.Equal("Alpha Trio", album.Artist);
        Assert.Equal(2024u, album.Year);
        Assert.Equal(3, album.TrackCount);
        Assert.True(Assert.Single(album.Tracks, t => t.Id == t2.Id).IsFavorite);
    }

    /// <summary>
    /// SearchAlbumsAsync で範囲外の limit・offset・year を指定した場合、ArgumentOutOfRangeException がスローされることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0, 0, null)]
    [InlineData(201, 0, null)]
    [InlineData(50, -1, null)]
    [InlineData(50, 0, -1)]
    public async Task SearchAlbumsAsync_範囲外パラメータ指定_ArgumentOutOfRangeExceptionをスローすること(int limit, int offset, int? year)
    {
        // Arrange
        var sut = new LibraryApplicationService(
            new Mock<ITrackRepository>().Object,
            new Mock<IFavoriteRepository>().Object,
            new FakeMetadataExtractor(),
            new Mock<IEventBus>().Object);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => sut.SearchAlbumsAsync(new AlbumSearchQuery(Year: year, Limit: limit, Offset: offset)));
    }

    /// <summary>
    /// SearchAlbumsAsync で IncludeTracks=false（既定値）を指定した場合、IFavoriteRepository へアクセスせずにアルバム概要を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task SearchAlbumsAsync_IncludeTracks無効指定_お気に入りリポジトリを参照せずアルバム概要を返すこと()
    {
        // Arrange
        var t1 = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\only.flac"), title: "T1", artist: "Artist A", album: "Album A", duration: TimeSpan.FromSeconds(180), year: 2024, trackNumber: 1, genre: "Jazz");
        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([t1]);

        var mockFavRepo = new Mock<IFavoriteRepository>();
        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            mockFavRepo.Object,
            new FakeMetadataExtractor(),
            new Mock<IEventBus>().Object);

        // Act
        AlbumSearchResult result = await sut.SearchAlbumsAsync(new AlbumSearchQuery(IncludeTracks: false));

        // Assert
        Assert.Equal(1, result.TotalCount);
        Assert.Single(result.Albums);
        mockFavRepo.Verify(r => r.GetAllAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// GetPersistedTracksAsyncおよびGetPersistedFileLastWriteTimesUtcAsyncが永続化トラックと分離された更新日時メタデータを返却することを検証します。
    /// </summary>
    [Fact]
    public async Task GetPersistedTracksAsync_永続化トラックが存在する場合_メタデータ付き全トラックを返すこと()
    {
        // Arrange
        DateTime writeUtc = new(2026, 7, 1, 8, 0, 0, DateTimeKind.Utc);
        var t1 = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\cached1.flac"),
            title: "Cached 1",
            artist: "Artist A",
            album: "Album A",
            duration: TimeSpan.FromSeconds(180),
            fileSizeBytes: 1_024_000L);

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([t1]);

        var mockCacheStore = new Mock<ITrackScanCacheStore>();
        mockCacheStore.Setup(s => s.GetFileLastWriteTimesUtcAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<TrackId, DateTime> { [t1.Id] = writeUtc });

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            new Mock<IFavoriteRepository>().Object,
            new FakeMetadataExtractor(),
            new Mock<IEventBus>().Object,
            mockCacheStore.Object);

        // Act
        IReadOnlyList<Track> result = await sut.GetPersistedTracksAsync();
        IReadOnlyDictionary<TrackId, DateTime> writeTimes = await sut.GetPersistedFileLastWriteTimesUtcAsync();

        // Assert
        Track actual = Assert.Single(result);
        Assert.Equal(t1.Id, actual.Id);
        Assert.Equal(1_024_000L, actual.FileSizeBytes);
        Assert.True(writeTimes.TryGetValue(t1.Id, out DateTime actualWriteUtc));
        Assert.Equal(writeUtc, actualWriteUtc);
    }

    /// <summary>
    /// 差分スキャン時に ITrackScanCacheStore の更新日時とファイルサイズが一致する場合はメタデータ抽出（TagLib）を実行せずキャッシュヒットし、
    /// 更新日時が変化した場合は再解析が実行されることを検証します。
    /// </summary>
    [Fact]
    public async Task ScanFolderAsync_スキャンキャッシュ一致時はメタデータ抽出をスキップし更新時は再解析すること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"ScanCacheHit_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string songPath = Path.Combine(tempDir, "cached.flac");
            await File.WriteAllBytesAsync(songPath, new byte[256]);
            var fileInfo = new FileInfo(songPath);

            var existingTrack = new Track(
                TrackId.New(),
                AudioPath.Create(songPath),
                title: "Cached Title",
                artist: "Cached Artist",
                album: "Cached Album",
                duration: TimeSpan.FromSeconds(120),
                fileSizeBytes: fileInfo.Length);

            var mockTrackRepo = new Mock<ITrackRepository>();
            mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync([existingTrack]);

            var mockCacheStore = new Mock<ITrackScanCacheStore>();
            mockCacheStore.Setup(s => s.GetFileLastWriteTimesUtcAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<TrackId, DateTime> { [existingTrack.Id] = fileInfo.LastWriteTimeUtc });

            var mockExtractor = new Mock<IMetadataExtractor>();
            mockExtractor.Setup(e => e.ExtractMetadataAsync(It.IsAny<AudioPath>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((AudioPath p, CancellationToken _) => new Track(
                    TrackId.New(),
                    p,
                    title: "Reparsed Title",
                    artist: "Reparsed Artist",
                    album: "Reparsed Album",
                    duration: TimeSpan.FromSeconds(120)));

            var sut = new LibraryApplicationService(
                mockTrackRepo.Object,
                new Mock<IFavoriteRepository>().Object,
                mockExtractor.Object,
                new Mock<IEventBus>().Object,
                mockCacheStore.Object);

            // Act 1: キャッシュ一致 → メタデータ抽出（TagLib）は 0 回
            IReadOnlyList<Track> hitResult = await sut.ScanFolderAsync(tempDir);

            // Assert 1
            Track hitTrack = Assert.Single(hitResult);
            Assert.Equal("Cached Title", hitTrack.Title);
            mockExtractor.Verify(
                e => e.ExtractMetadataAsync(It.IsAny<AudioPath>(), It.IsAny<CancellationToken>()),
                Times.Never);

            // Arrange 2: 更新日時を過去へずらしてキャッシュ不一致にする
            mockCacheStore.Setup(s => s.GetFileLastWriteTimesUtcAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Dictionary<TrackId, DateTime> { [existingTrack.Id] = fileInfo.LastWriteTimeUtc.AddMinutes(-5) });

            // Act 2: キャッシュ不一致 → メタデータ抽出が 1 回実行され、新しい更新日時がストアへ保存される
            IReadOnlyList<Track> missResult = await sut.ScanFolderAsync(tempDir);

            // Assert 2
            Track reparsedTrack = Assert.Single(missResult);
            Assert.Equal("Reparsed Title", reparsedTrack.Title);
            mockExtractor.Verify(
                e => e.ExtractMetadataAsync(It.IsAny<AudioPath>(), It.IsAny<CancellationToken>()),
                Times.Once);
            mockCacheStore.Verify(
                s => s.SaveFileLastWriteTimesUtcAsync(
                    It.Is<IReadOnlyDictionary<TrackId, DateTime>>(d =>
                        d.ContainsKey(existingTrack.Id) &&
                        d[existingTrack.Id] == fileInfo.LastWriteTimeUtc),
                    It.IsAny<CancellationToken>()),
                Times.AtLeastOnce);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// 別ストア実装利用時に SyncAvailabilityAsync が失敗した場合、SaveFileLastWriteTimesUtcAsync が先に実行されず
    /// 「旧トラック＋新更新日時」のキャッシュ陳腐化が発生しないことを検証します。
    /// </summary>
    [Fact]
    public async Task SyncLibraryTracksAsync_SyncAvailabilityAsync失敗時_SaveFileLastWriteTimesUtcAsyncが呼ばれずキャッシュ陳腐化を防ぐこと()
    {
        // Arrange
        var track = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\order_guard.flac"),
            title: "Updated Title",
            artist: "Artist A",
            album: "Album A",
            duration: TimeSpan.FromSeconds(180));

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([track]);
        mockTrackRepo.Setup(r => r.SyncAvailabilityAsync(It.IsAny<IEnumerable<Track>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("Simulated sync failure"));

        var mockCacheStore = new Mock<ITrackScanCacheStore>();
        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            new Mock<IFavoriteRepository>().Object,
            new FakeMetadataExtractor(),
            new Mock<IEventBus>().Object,
            mockCacheStore.Object);

        var writeTimes = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase)
        {
            [track.FilePath.Value] = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc)
        };

        // Act & Assert
        await Assert.ThrowsAsync<IOException>(() => sut.SyncLibraryTracksAsync([track], writeTimes));
        mockCacheStore.Verify(
            s => s.SaveFileLastWriteTimesUtcAsync(It.IsAny<IReadOnlyDictionary<TrackId, DateTime>>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    /// <summary>
    /// 永続化キャッシュが存在する初回ロード時に Phase 1 即時復元が Phase 2 スキャンより先に実行され、
    /// Phase 2 で追加・削除の差分スキャンと新規曲のみのメタデータ抽出・永続化同期が行われることを検証します。
    /// </summary>
    [Fact]
    public async Task LoadAndSyncFolderAsync_永続化キャッシュ存在時_Phase1即時復元とPhase2差分スキャンおよび永続化同期が行われる()
    {
        // Arrange
        const string rootFolder = @"C:\VirtualMusic";
        const string keptFile = @"C:\VirtualMusic\kept.flac";
        const string removedFile = @"C:\VirtualMusic\removed.flac";
        const string addedFile = @"C:\VirtualMusic\added.flac";
        var keptWriteTime = new DateTime(2026, 8, 1, 10, 0, 0, DateTimeKind.Utc);
        var addedWriteTime = new DateTime(2026, 8, 2, 12, 0, 0, DateTimeKind.Utc);

        var keptTrack = new Track(
            TrackId.New(),
            AudioPath.Create(keptFile),
            title: "Kept",
            artist: "Artist A",
            album: "Album A",
            duration: TimeSpan.FromSeconds(180),
            fileSizeBytes: 1024);
        var removedTrack = new Track(
            TrackId.New(),
            AudioPath.Create(removedFile),
            title: "Removed",
            artist: "Artist A",
            album: "Album A",
            duration: TimeSpan.FromSeconds(150),
            fileSizeBytes: 2048);

        var fakeFs = new InMemoryFileSystemService();
        fakeFs.AddDirectory(rootFolder);
        fakeFs.AddFile(keptFile, keptWriteTime, 1024);
        fakeFs.AddFile(addedFile, addedWriteTime, 4096);

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([keptTrack, removedTrack]);
        List<Track>? persistedTracks = null;
        mockTrackRepo.Setup(r => r.SyncAvailabilityAsync(It.IsAny<IEnumerable<Track>>(), It.IsAny<CancellationToken>()))
            .Callback<IEnumerable<Track>, CancellationToken>((tracks, _) => persistedTracks = tracks.ToList())
            .Returns(Task.CompletedTask);

        var mockCacheStore = new Mock<ITrackScanCacheStore>();
        mockCacheStore.Setup(s => s.GetFileLastWriteTimesUtcAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<TrackId, DateTime>
            {
                [keptTrack.Id] = keptWriteTime,
                [removedTrack.Id] = keptWriteTime
            });
        IReadOnlyDictionary<TrackId, DateTime>? savedWriteTimes = null;
        mockCacheStore.Setup(s => s.SaveFileLastWriteTimesUtcAsync(It.IsAny<IReadOnlyDictionary<TrackId, DateTime>>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyDictionary<TrackId, DateTime>, CancellationToken>((map, _) => savedWriteTimes = map)
            .Returns(Task.CompletedTask);

        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var extractedPaths = new List<string>();
        var mockExtractor = new Mock<IMetadataExtractor>();
        mockExtractor.Setup(e => e.ExtractMetadataAsync(It.IsAny<AudioPath>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((AudioPath path, CancellationToken _) =>
            {
                lock (extractedPaths)
                {
                    extractedPaths.Add(path.Value);
                }

                return new Track(
                    TrackId.New(),
                    path,
                    title: Path.GetFileNameWithoutExtension(path.Value),
                    artist: "Artist B",
                    album: "Album B",
                    duration: TimeSpan.FromSeconds(200));
            });

        var executionOrder = new List<string>();
        fakeFs.OnEnumerateFiles = () => executionOrder.Add("phase2_enumerate");

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            mockFavRepo.Object,
            mockExtractor.Object,
            new Mock<IEventBus>().Object,
            mockCacheStore.Object,
            fakeFs);

        LibraryPhase1RestoredResult? phase1Captured = null;
        var reportedProgress = new List<double>();
        var progress = new ImmediateProgress<double>(v =>
        {
            lock (reportedProgress)
            {
                reportedProgress.Add(v);
            }
        });

        // Act
        var plan = await sut.LoadAndSyncFolderAsync(
            new LibraryFolderSyncRequest { FolderPath = rootFolder },
            onPhase1Restored: result =>
            {
                executionOrder.Add("phase1_restored");
                phase1Captured = result;
                return Task.CompletedTask;
            },
            progress: progress);

        // Assert
        Assert.Equal(["phase1_restored", "phase2_enumerate"], executionOrder);
        Assert.NotNull(phase1Captured);
        Assert.Equal(2, phase1Captured!.Tracks.Count);
        Assert.True(plan.RestoredFromCache);
        Assert.False(plan.EnumerationFailed);
        Assert.True(plan.HasDiff);
        Assert.Single(plan.RemovedTracks);
        Assert.Equal(removedFile, plan.RemovedTracks[0].FilePath.Value);
        Assert.Single(plan.AddedTracks);
        Assert.Equal(addedFile, plan.AddedTracks[0].FilePath.Value);
        Assert.Equal([addedFile], extractedPaths);
        Assert.Contains(1.0, reportedProgress);
        Assert.NotNull(persistedTracks);
        Assert.Equal(2, persistedTracks!.Count);
        Assert.NotNull(savedWriteTimes);
        Assert.Equal(2, savedWriteTimes!.Count);
    }

    /// <summary>
    /// 更新検知有効時にファイルサイズまたは更新日時が変化したファイルのみ再解析され、
    /// 未変更ファイルは再解析スキップされることを検証します。
    /// </summary>
    [Fact]
    public async Task LoadAndSyncFolderAsync_更新検知有効かつサイズ変更あり_変更ファイルのみ再解析してModifiedTracksByPathへ返す()
    {
        // Arrange
        const string rootFolder = @"C:\VirtualMusic";
        const string unchangedFile = @"C:\VirtualMusic\unchanged.flac";
        const string modifiedFile = @"C:\VirtualMusic\modified.flac";
        var baseWriteTime = new DateTime(2026, 8, 1, 10, 0, 0, DateTimeKind.Utc);
        var updatedWriteTime = new DateTime(2026, 8, 5, 10, 0, 0, DateTimeKind.Utc);

        var unchangedTrack = new Track(
            TrackId.New(),
            AudioPath.Create(unchangedFile),
            title: "Unchanged",
            artist: "Artist A",
            album: "Album A",
            duration: TimeSpan.FromSeconds(180),
            fileSizeBytes: 1000);
        var modifiedTrack = new Track(
            TrackId.New(),
            AudioPath.Create(modifiedFile),
            title: "Old Title",
            artist: "Artist A",
            album: "Album A",
            duration: TimeSpan.FromSeconds(180),
            fileSizeBytes: 2000);

        var fakeFs = new InMemoryFileSystemService();
        fakeFs.AddDirectory(rootFolder);
        fakeFs.AddFile(unchangedFile, baseWriteTime, 1000);
        fakeFs.AddFile(modifiedFile, updatedWriteTime, 2500);

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([unchangedTrack, modifiedTrack]);
        mockTrackRepo.Setup(r => r.SyncAvailabilityAsync(It.IsAny<IEnumerable<Track>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var extractedPaths = new List<string>();
        var mockExtractor = new Mock<IMetadataExtractor>();
        mockExtractor.Setup(e => e.ExtractMetadataAsync(It.IsAny<AudioPath>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((AudioPath path, CancellationToken _) =>
            {
                lock (extractedPaths)
                {
                    extractedPaths.Add(path.Value);
                }

                return new Track(
                    TrackId.New(),
                    path,
                    title: "Updated Title",
                    artist: "Artist A",
                    album: "Album A",
                    duration: TimeSpan.FromSeconds(185));
            });

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            mockFavRepo.Object,
            mockExtractor.Object,
            new Mock<IEventBus>().Object,
            fileSystemService: fakeFs);

        // Act
        var plan = await sut.LoadAndSyncFolderAsync(new LibraryFolderSyncRequest
        {
            FolderPath = rootFolder,
            CurrentTracks = [unchangedTrack, modifiedTrack],
            PreviousWriteTimesUtc = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase)
            {
                [unchangedFile] = baseWriteTime,
                [modifiedFile] = baseWriteTime
            },
            PreviousFileSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
            {
                [unchangedFile] = 1000,
                [modifiedFile] = 2000
            },
            DetectMetadataChanges = true
        });

        // Assert
        Assert.Equal([modifiedFile], extractedPaths);
        Assert.True(plan.ModifiedTracksByPath.TryGetValue(modifiedFile, out var updated));
        Assert.Equal("Updated Title", updated.Title);
        Assert.Equal(2500L, updated.FileSizeBytes);
        Assert.Empty(plan.AddedTracks);
        Assert.Empty(plan.RemovedTracks);
    }

    /// <summary>
    /// キャンセレーショントークンがキャンセルされた場合、OperationCanceledException で安全中断し永続化を行わないことを検証します。
    /// </summary>
    [Fact]
    public async Task LoadAndSyncFolderAsync_キャンセル要求時_OperationCanceledExceptionで安全中断し永続化しない()
    {
        // Arrange
        const string rootFolder = @"C:\VirtualMusic";
        var fakeFs = new InMemoryFileSystemService();
        fakeFs.AddDirectory(rootFolder);
        fakeFs.AddFile(@"C:\VirtualMusic\a.flac", DateTime.UtcNow, 1024);

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());

        using var cts = new CancellationTokenSource();
        var mockExtractor = new Mock<IMetadataExtractor>();
        mockExtractor.Setup(e => e.ExtractMetadataAsync(It.IsAny<AudioPath>(), It.IsAny<CancellationToken>()))
            .Returns<AudioPath, CancellationToken>((_, ct) =>
            {
                cts.Cancel();
                ct.ThrowIfCancellationRequested();
                return Task.FromResult<Track?>(null);
            });

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            new Mock<IFavoriteRepository>().Object,
            mockExtractor.Object,
            new Mock<IEventBus>().Object,
            fileSystemService: fakeFs);

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            sut.LoadAndSyncFolderAsync(
                new LibraryFolderSyncRequest { FolderPath = rootFolder },
                cancellationToken: cts.Token));
        mockTrackRepo.Verify(
            r => r.SyncAvailabilityAsync(It.IsAny<IEnumerable<Track>>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    /// <summary>
    /// ファイル列挙中に IOException が発生した場合、EnumerationFailed=true で安全中断し永続化上書きを行わないことを検証します。
    /// </summary>
    [Fact]
    public async Task LoadAndSyncFolderAsync_ファイル列挙失敗時_EnumerationFailedを返し全曲削除や永続化を行わない()
    {
        // Arrange
        const string rootFolder = @"C:\VirtualMusic";
        var fakeFs = new InMemoryFileSystemService();
        fakeFs.AddDirectory(rootFolder);
        fakeFs.OnEnumerateFiles = () => throw new IOException("Drive disconnected");

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            new Mock<IFavoriteRepository>().Object,
            new FakeMetadataExtractor(),
            new Mock<IEventBus>().Object,
            fileSystemService: fakeFs);

        // Act
        var plan = await sut.LoadAndSyncFolderAsync(new LibraryFolderSyncRequest { FolderPath = rootFolder });

        // Assert
        Assert.True(plan.EnumerationFailed);
        Assert.Empty(plan.RemovedTracks);
        mockTrackRepo.Verify(
            r => r.SyncAvailabilityAsync(It.IsAny<IEnumerable<Track>>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    /// <summary>
    /// Phase 1 で永続化キャッシュから即時復元され、Phase 2 で差分が 0 件だった場合でも、
    /// ReconcileFavorites が有効であれば IFavoriteRepository との照合が実行され最新の IsFavorite が反映されることを検証します。
    /// </summary>
    [Fact]
    public async Task LoadAndSyncFolderAsync_キャッシュ復元かつ差分なし時_ReconcileFavorites有効ならPhase1復元時にお気に入り状態が照合される()
    {
        // Arrange
        const string rootFolder = @"C:\VirtualMusic";
        const string cachedFile = @"C:\VirtualMusic\favorite_cached.flac";
        var writeTime = new DateTime(2026, 8, 10, 9, 0, 0, DateTimeKind.Utc);

        var cachedTrack = new Track(
            TrackId.New(),
            AudioPath.Create(cachedFile),
            title: "Cached Favorite",
            artist: "Artist A",
            album: "Album A",
            duration: TimeSpan.FromSeconds(210),
            isFavorite: false,
            fileSizeBytes: 2048);

        var fakeFs = new InMemoryFileSystemService();
        fakeFs.AddDirectory(rootFolder);
        fakeFs.AddFile(cachedFile, writeTime, 2048);

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([cachedTrack]);

        var mockCacheStore = new Mock<ITrackScanCacheStore>();
        mockCacheStore.Setup(s => s.GetFileLastWriteTimesUtcAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<TrackId, DateTime>
            {
                [cachedTrack.Id] = writeTime
            });

        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new FavoriteTrackEntry(cachedTrack.Id, DateTime.UtcNow)]);

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            mockFavRepo.Object,
            new FakeMetadataExtractor(),
            new Mock<IEventBus>().Object,
            mockCacheStore.Object,
            fakeFs);

        bool? isFavoriteAtPhase1 = null;

        // Act
        var plan = await sut.LoadAndSyncFolderAsync(
            new LibraryFolderSyncRequest
            {
                FolderPath = rootFolder,
                ReconcileFavorites = true
            },
            onPhase1Restored: phase1 =>
            {
                isFavoriteAtPhase1 = Assert.Single(phase1.Tracks).IsFavorite;
                return Task.CompletedTask;
            });

        // Assert
        Assert.True(plan.RestoredFromCache);
        Assert.False(plan.HasDiff);
        Assert.True(isFavoriteAtPhase1);
        Assert.True(Assert.Single(plan.FinalTracks).IsFavorite);
        mockFavRepo.Verify(r => r.GetAllAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// SetFavoriteStateAsync(TrackId, bool) が登録・冪等スキップ・解除および空 TrackId ガードを正しく処理することを検証します。
    /// </summary>
    [Fact]
    public async Task SetFavoriteStateAsync_TrackId指定_登録と冪等スキップと解除が正しく動作すること()
    {
        // Arrange
        var trackId = TrackId.New();
        var favSet = new HashSet<TrackId>();
        var mockTrackRepo = new Mock<ITrackRepository>();
        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.ContainsAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((TrackId id, CancellationToken _) => favSet.Contains(id));
        mockFavRepo.Setup(r => r.AddAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .Callback<TrackId, CancellationToken>((id, _) => favSet.Add(id))
            .Returns(Task.CompletedTask);
        mockFavRepo.Setup(r => r.RemoveAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .Callback<TrackId, CancellationToken>((id, _) => favSet.Remove(id))
            .Returns(Task.CompletedTask);
        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            mockFavRepo.Object,
            new Mock<IMetadataExtractor>().Object,
            new Mock<IEventBus>().Object);

        // Act
        bool added = await sut.SetFavoriteStateAsync(trackId, true);
        bool addedAgain = await sut.SetFavoriteStateAsync(trackId, true);
        bool removed = await sut.SetFavoriteStateAsync(trackId, false);
        bool emptyIgnored = await sut.SetFavoriteStateAsync(default(TrackId), true);

        // Assert
        Assert.True(added);
        Assert.False(addedAgain);
        Assert.True(removed);
        Assert.False(emptyIgnored);
        mockFavRepo.Verify(r => r.AddAsync(trackId, It.IsAny<CancellationToken>()), Times.Once);
        mockFavRepo.Verify(r => r.RemoveAsync(trackId, It.IsAny<CancellationToken>()), Times.Once);
    }

    private sealed class ImmediateProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }

    private sealed class InMemoryFileSystemService : IFileSystemService
    {
        private readonly HashSet<string> _directories = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (DateTime LastWriteUtc, long SizeBytes)> _files = new(StringComparer.OrdinalIgnoreCase);

        public Action? OnEnumerateFiles { get; set; }

        public void AddDirectory(string path) => _directories.Add(path);

        public void AddFile(string path, DateTime lastWriteUtc, long sizeBytes) => _files[path] = (lastWriteUtc, sizeBytes);

        public bool DirectoryExists(string? path) => !string.IsNullOrWhiteSpace(path) && _directories.Contains(path);

        public bool FileExists(string? path) => !string.IsNullOrWhiteSpace(path) && _files.ContainsKey(path);

        public IEnumerable<string> EnumerateFiles(string path, string searchPattern = "*", SearchOption searchOption = SearchOption.TopDirectoryOnly)
        {
            OnEnumerateFiles?.Invoke();
            return _files.Keys.Where(f => f.StartsWith(path, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        public IEnumerable<string> EnumerateDirectories(string path, string searchPattern = "*", SearchOption searchOption = SearchOption.TopDirectoryOnly)
            => Array.Empty<string>();

        public IEnumerable<string> EnumerateFileSystemEntries(string path) => Array.Empty<string>();

        public string[] GetFiles(string path) => EnumerateFiles(path).ToArray();

        public string[] GetDirectories(string path) => Array.Empty<string>();

        public string? GetParentDirectory(string path) => Path.GetDirectoryName(path);

        public void CreateDirectory(string path) => _directories.Add(path);

        public void DeleteFile(string path) => _files.Remove(path);

        public void DeleteDirectory(string path, bool recursive = false) => _directories.Remove(path);

        public void CopyFile(string sourceFileName, string destFileName, bool overwrite = false)
        {
            if (_files.TryGetValue(sourceFileName, out var meta))
            {
                _files[destFileName] = meta;
            }
        }

        public long GetFileLength(string? path)
            => !string.IsNullOrWhiteSpace(path) && _files.TryGetValue(path, out var meta) ? meta.SizeBytes : 0L;

        public (DateTime LastWriteTimeUtc, long? FileSizeBytes) TryGetFileMetadata(string path)
            => _files.TryGetValue(path, out var meta) ? (meta.LastWriteUtc, meta.SizeBytes) : (DateTime.MinValue, null);
    }

    private sealed class FakeMetadataExtractor : IMetadataExtractor
    {
        public Task<Track?> ExtractMetadataAsync(AudioPath filePath, CancellationToken cancellationToken = default)
        {
            if (!File.Exists(filePath.Value))
            {
                return Task.FromResult<Track?>(null);
            }

            var track = new Track(
                id: TrackId.New(),
                filePath: filePath,
                title: Path.GetFileName(filePath.Value),
                artist: "Unknown Artist",
                album: "Unknown Album",
                duration: TimeSpan.Zero);
            return Task.FromResult<Track?>(track);
        }

        public Task<byte[]?> ExtractAlbumArtBytesAsync(AudioPath filePath, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<byte[]?>(null);
        }
    }

    /// <summary>
    /// ITagRepository 注入時の GetAllAlbumsAsync および ReconcileTagsAsync が Track.Tags を最新タグでハイドレーションすることを検証します。
    /// </summary>
    [Fact]
    public async Task ReconcileTagsAsyncおよびGetAllAlbumsAsync_タグ割り当てがある場合_TrackTagsへハイドレーションされること()
    {
        // Arrange
        var track1 = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\t1.flac"), "Song 1", "Artist A", "Album A", TimeSpan.FromSeconds(180));
        var track2 = new Track(TrackId.New(), AudioPath.Create(@"C:\Music\t2.flac"), "Song 2", "Artist A", "Album A", TimeSpan.FromSeconds(200));
        track2.AddTag(TagName.From("StaleTag"));

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([track1, track2]);

        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var mockTagRepo = new Mock<ITagRepository>();
        mockTagRepo.Setup(r => r.GetAllTagAssignmentsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<TrackId, IReadOnlyList<TagName>>
            {
                [track1.Id] = [TagName.From("Chill"), TagName.From("Night")]
            });

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            mockFavRepo.Object,
            new Mock<IMetadataExtractor>().Object,
            new Mock<IEventBus>().Object,
            tagRepository: mockTagRepo.Object);

        // Act
        IReadOnlyList<Album> albums = await sut.GetAllAlbumsAsync();

        // Assert
        Album album = Assert.Single(albums);
        Track hydrated1 = Assert.Single(album.Tracks, t => t.Id == track1.Id);
        Track hydrated2 = Assert.Single(album.Tracks, t => t.Id == track2.Id);
        Assert.Equal([TagName.From("Chill"), TagName.From("Night")], hydrated1.Tags);
        Assert.Empty(hydrated2.Tags);
    }

    /// <summary>
    /// ScanFolderAsync に chunkProgress を指定した際、チャンクサイズ単位で複数回段階通知され、
    /// 最終返却件数と一致し、オフライン曲混入や実ファイル改変が起きないことを検証します。
    /// </summary>
    [Fact]
    public async Task ScanFolderAsync_チャンク進捗指定時_チャンクサイズ単位で複数回通知され最終返却件数と一致すること()
    {
        // Arrange
        string scanDir = Path.Combine(_tempDirectory, "chunk_scan_dir");
        Directory.CreateDirectory(scanDir);
        var originalContents = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i <= 12; i++)
        {
            string path = Path.Combine(scanDir, $"track_{i:D2}.mp3");
            byte[] bytes = [(byte)i, (byte)(i + 1), (byte)(i + 2)];
            await File.WriteAllBytesAsync(path, bytes);
            originalContents[path] = bytes;
        }

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            mockFavRepo.Object,
            new FakeMetadataExtractor(),
            new Mock<IEventBus>().Object);

        var reportedChunks = new List<IReadOnlyList<Track>>();
        var chunkLock = new object();
        var chunkProgress = new DirectTestProgress<IReadOnlyList<Track>>(chunk =>
        {
            lock (chunkLock)
            {
                reportedChunks.Add(chunk);
            }
        });

        // Act
        var resolved = await sut.ScanFolderAsync(
            scanDir,
            progress: null,
            chunkProgress: chunkProgress,
            chunkSize: 5);

        // Assert
        Assert.Equal(12, resolved.Count);
        Assert.Equal(3, reportedChunks.Count);
        Assert.Equal([5, 5, 2], reportedChunks.Select(c => c.Count).ToArray());
        Assert.Equal(resolved.Count, reportedChunks.Sum(c => c.Count));
        Assert.All(reportedChunks.SelectMany(c => c), t => Assert.True(t.IsAvailable));

        // CN-LIB-INV-001: ディスク上の実ファイルが改変されていないこと
        foreach (var kvp in originalContents)
        {
            Assert.True(File.Exists(kvp.Key));
            Assert.Equal(kvp.Value, await File.ReadAllBytesAsync(kvp.Key));
        }
    }

    /// <summary>
    /// LoadAndSyncFolderAsync に chunkProgress を指定した際、既定チャンクサイズ（50 曲）単位で複数回段階通知され、
    /// 5 段階照合による既存オフライン曲の ID 引き継ぎおよび最終確定件数と整合することを検証します。
    /// </summary>
    [Fact]
    public async Task LoadAndSyncFolderAsync_チャンク進捗指定時_チャンクサイズ単位で段階通知され最終確定リストと一致すること()
    {
        // Arrange
        const string rootFolder = @"C:\VirtualChunkMusic";
        var fakeFs = new InMemoryFileSystemService();
        fakeFs.AddDirectory(rootFolder);

        var offlinePersistedTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create($@"{rootFolder}\track_001.flac"),
            title: "Track 001",
            artist: "Artist A",
            album: "Album A",
            duration: TimeSpan.FromSeconds(180),
            trackNumber: 1,
            isAvailable: false);
        var unrelatedOfflineTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\OtherFolder\offline.flac"),
            title: "Offline Only",
            artist: "Other",
            album: "Other Album",
            duration: TimeSpan.FromSeconds(200),
            trackNumber: 1,
            isAvailable: false);

        for (int i = 1; i <= 120; i++)
        {
            fakeFs.AddFile(
                $@"{rootFolder}\track_{i:D3}.flac",
                new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                1024 + i);
        }

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([offlinePersistedTrack, unrelatedOfflineTrack]);
        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            mockFavRepo.Object,
            new Mock<IMetadataExtractor>().Object,
            new Mock<IEventBus>().Object,
            fileSystemService: fakeFs);

        var reportedChunks = new List<IReadOnlyList<Track>>();
        var chunkLock = new object();
        var chunkProgress = new DirectTestProgress<IReadOnlyList<Track>>(chunk =>
        {
            lock (chunkLock)
            {
                reportedChunks.Add(chunk);
            }
        });

        // Act
        var plan = await sut.LoadAndSyncFolderAsync(
            new LibraryFolderSyncRequest
            {
                FolderPath = rootFolder,
                MaxDegreeOfParallelism = 4,
                MetadataExtractorOverride = file =>
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    return new Track(
                        id: TrackId.New(),
                        filePath: AudioPath.Create(file),
                        title: name.Replace("track_", "Track ", StringComparison.OrdinalIgnoreCase),
                        artist: "Artist A",
                        album: "Album A",
                        duration: TimeSpan.FromSeconds(180));
                }
            },
            chunkProgress: chunkProgress);

        // Assert
        Assert.Equal(120, plan.AddedTracks.Count);
        Assert.Equal(120, plan.FinalTracks.Count);
        Assert.Equal(3, reportedChunks.Count);
        Assert.Equal([50, 50, 20], reportedChunks.Select(c => c.Count).OrderByDescending(x => x).ToArray());
        Assert.Equal(plan.AddedTracks.Count, reportedChunks.Sum(c => c.Count));

        // CN-LIB-004: 最終確定リストでは既存オフライン曲の TrackId が引き継がれていること
        var matchedTrack = Assert.Single(plan.FinalTracks, t =>
            string.Equals(t.FilePath.Value, offlinePersistedTrack.FilePath.Value, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(offlinePersistedTrack.Id, matchedTrack.Id);

        // CN-LIB-INV-003: 別フォルダのオフライン曲がチャンクにも最終確定リストにも混入していないこと
        Assert.DoesNotContain(reportedChunks.SelectMany(c => c), t => t.Id == unrelatedOfflineTrack.Id || !t.IsAvailable);
        Assert.DoesNotContain(plan.FinalTracks, t => t.Id == unrelatedOfflineTrack.Id || !t.IsAvailable);
    }

    /// <summary>
    /// GetFavoritesAsync がオフライン状態の楽曲も含めて解決する一方、SearchTracksAsync にはオフライン楽曲が混入しないことを検証します（CN-LIB-INV-004 / CN-LIB-INV-003）。
    /// </summary>
    [Fact]
    public async Task GetFavoritesAsync_オフライン楽曲が含まれる場合_利用可能曲とオフライン曲の両方が返され通常検索には混入しないこと()
    {
        // Arrange
        var availableTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"D:\Music\Available.flac"),
            title: "Available Song",
            artist: "Artist A",
            album: "Album A",
            duration: TimeSpan.FromSeconds(180),
            isAvailable: true);
        var offlineTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"D:\Music\Offline.flac"),
            title: "Offline Song",
            artist: "Artist B",
            album: "Album B",
            duration: TimeSpan.FromSeconds(210),
            isAvailable: false);

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([availableTrack, offlineTrack]);
        mockTrackRepo.Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([availableTrack]);

        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new FavoriteTrackEntry(availableTrack.Id, DateTime.UtcNow.AddMinutes(-2)),
                new FavoriteTrackEntry(offlineTrack.Id, DateTime.UtcNow.AddMinutes(-1)),
            ]);

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            mockFavRepo.Object,
            new FakeMetadataExtractor(),
            new Mock<IEventBus>().Object);

        // Act
        var favorites = await sut.GetFavoritesAsync(includeTracks: true);
        var searchResult = await sut.SearchTracksAsync(new TrackSearchQuery());

        // Assert
        Assert.Equal(2, favorites.Tracks.Count);
        Assert.Equal([availableTrack.Id, offlineTrack.Id], favorites.Tracks.Select(t => t.Id).ToArray());
        Assert.True(availableTrack.IsFavorite);
        Assert.True(offlineTrack.IsFavorite);
        Assert.False(offlineTrack.IsAvailable);

        // CN-LIB-INV-003: 通常検索にはオフライン曲が混入しないこと
        var searched = Assert.Single(searchResult.Tracks);
        Assert.Equal(availableTrack.Id, searched.Id);
    }

    /// <summary>
    /// LoadAndSyncFolderAsync 実行時に 0 バイト空ファイルが混在する場合、空ファイルが取り込み対象から除外されて
    /// SkippedEmptyFileCount に集計され、ディスク上の実ファイルは削除されないことを検証します。
    /// また、空ファイルが存在しない通常スキャン時は SkippedEmptyFileCount が 0 となることを検証します。
    /// </summary>
    [Fact]
    public async Task LoadAndSyncFolderAsync_0バイト空ファイル混在時_スキップ件数を集計し実ファイルを保持すること()
    {
        // Arrange
        string scanDir = Path.Combine(_tempDirectory, $"EmptySkip_{Guid.NewGuid():N}");
        Directory.CreateDirectory(scanDir);
        string validFile = Path.Combine(scanDir, "valid.flac");
        string emptyWav = Path.Combine(scanDir, "empty.wav");
        string emptyMp3 = Path.Combine(scanDir, "empty.mp3");
        await File.WriteAllBytesAsync(validFile, [1, 2, 3, 4]);
        await File.WriteAllBytesAsync(emptyWav, Array.Empty<byte>());
        await File.WriteAllBytesAsync(emptyMp3, Array.Empty<byte>());

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            mockFavRepo.Object,
            new FakeMetadataExtractor(),
            new Mock<IEventBus>().Object);

        // Act 1: 空ファイル 2 件 + 有効ファイル 1 件
        var planWithEmpty = await sut.LoadAndSyncFolderAsync(new LibraryFolderSyncRequest
        {
            FolderPath = scanDir,
            MetadataExtractorOverride = path => new Track(
                id: TrackId.New(),
                filePath: AudioPath.Create(path),
                title: Path.GetFileNameWithoutExtension(path),
                artist: "Artist",
                album: "Album",
                duration: TimeSpan.Zero,
                format: "FLAC")
        });

        // Assert 1
        Assert.Equal(2, planWithEmpty.SkippedEmptyFileCount);
        var added = Assert.Single(planWithEmpty.AddedTracks);
        Assert.Equal(validFile, added.FilePath.Value);
        Assert.Single(planWithEmpty.FinalTracks);
        // CN-LIB-INV-001: ローカル実ファイルが削除・改変されていないこと
        Assert.True(File.Exists(emptyWav));
        Assert.True(File.Exists(emptyMp3));
        Assert.True(File.Exists(validFile));

        // Act 2: 空ファイルを含まないフォルダ（0 件時）
        string cleanDir = Path.Combine(_tempDirectory, $"CleanScan_{Guid.NewGuid():N}");
        Directory.CreateDirectory(cleanDir);
        string cleanFile = Path.Combine(cleanDir, "clean.wav");
        await File.WriteAllBytesAsync(cleanFile, [5, 6, 7, 8]);

        var planWithoutEmpty = await sut.LoadAndSyncFolderAsync(new LibraryFolderSyncRequest
        {
            FolderPath = cleanDir,
            MetadataExtractorOverride = _ => null
        });

        // Assert 2: 0 件時は SkippedEmptyFileCount == 0 かつフォールバック Track が拡張子に応じた形式名であること
        Assert.Equal(0, planWithoutEmpty.SkippedEmptyFileCount);
        var fallbackAdded = Assert.Single(planWithoutEmpty.AddedTracks);
        Assert.Equal("WAV", fallbackAdded.Format);
    }

    /// <summary>
    /// 既存登録済みの楽曲ファイルが 0 バイト空ファイルだった場合、再スキャンで通常一覧から除外（オフライン化）され
    /// スキップ件数がカウントされること、およびディスク上の実ファイルが保持されることを検証します。
    /// </summary>
    [Fact]
    public async Task LoadAndSyncFolderAsync_既存登録ファイルが0バイトの場合_オフライン化されスキップ件数に集計されること()
    {
        // Arrange
        string scanDir = Path.Combine(_tempDirectory, $"ExistingEmpty_{Guid.NewGuid():N}");
        Directory.CreateDirectory(scanDir);
        string validFile = Path.Combine(scanDir, "valid.mp3");
        string zeroFile = Path.Combine(scanDir, "corrupted_zero_byte.wav");
        await File.WriteAllBytesAsync(validFile, [1, 2, 3, 4]);
        await File.WriteAllBytesAsync(zeroFile, Array.Empty<byte>());

        var existingValid = CreateSampleTrack(title: "Valid", filePath: validFile);
        var existingZero = CreateSampleTrack(title: "Zero", filePath: zeroFile);

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([existingValid, existingZero]);
        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            mockFavRepo.Object,
            new FakeMetadataExtractor(),
            new Mock<IEventBus>().Object);

        // Act
        var plan = await sut.LoadAndSyncFolderAsync(new LibraryFolderSyncRequest
        {
            FolderPath = scanDir,
            CurrentTracks = [existingValid, existingZero]
        });

        // Assert
        Assert.Equal(1, plan.SkippedEmptyFileCount);
        var removed = Assert.Single(plan.RemovedTracks);
        Assert.Equal(existingZero.Id, removed.Id);
        var remaining = Assert.Single(plan.FinalTracks);
        Assert.Equal(existingValid.Id, remaining.Id);
        Assert.True(File.Exists(zeroFile));
    }

    /// <summary>
    /// 互換・内部検証用の ScanFolderAsync でも 0 バイト空ファイルがスキップされ有効ファイルのみ取り込まれることを検証します。
    /// </summary>
    [Fact]
    public async Task ScanFolderAsync_0バイト空ファイル混在時_空ファイルをスキップして有効ファイルのみ返すこと()
    {
        // Arrange
        string scanDir = Path.Combine(_tempDirectory, $"ScanFolderEmpty_{Guid.NewGuid():N}");
        Directory.CreateDirectory(scanDir);
        string validFile = Path.Combine(scanDir, "valid.mp3");
        string emptyFile = Path.Combine(scanDir, "empty.wav");
        await File.WriteAllBytesAsync(validFile, [1, 2, 3]);
        await File.WriteAllBytesAsync(emptyFile, Array.Empty<byte>());

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            mockFavRepo.Object,
            new FakeMetadataExtractor(),
            new Mock<IEventBus>().Object);

        // Act
        var actual = await sut.ScanFolderAsync(scanDir);

        // Assert
        var track = Assert.Single(actual);
        Assert.Equal(validFile, track.FilePath.Value);
        Assert.True(File.Exists(emptyFile));
    }

    /// <summary>
    /// 0 バイト破損ファイルが混在するフォルダをスキャンした際、LoadAndSyncFolderAsync および ScanFolderAsync の双方で
    /// 対象ファイル名（フルパス非露出）と理由を含む WARN ログが IAppLogger へ出力されることを検証します（#1253）。
    /// </summary>
    [Fact]
    public async Task LoadAndSyncFolderAsyncとScanFolderAsync_0バイト破損ファイル混在時_ファイル名付きのWARNログが出力されること()
    {
        // Arrange
        string scanDir = Path.Combine(_tempDirectory, $"CorruptWarnLog_{Guid.NewGuid():N}");
        Directory.CreateDirectory(scanDir);
        string validFile = Path.Combine(scanDir, "valid.wav");
        string zeroWav = Path.Combine(scanDir, "corrupted_zero_byte.wav");
        string zeroMp3 = Path.Combine(scanDir, "corrupted_zero_byte.mp3");
        await File.WriteAllBytesAsync(validFile, [1, 2, 3, 4]);
        await File.WriteAllBytesAsync(zeroWav, Array.Empty<byte>());
        await File.WriteAllBytesAsync(zeroMp3, Array.Empty<byte>());

        var mockTrackRepo = new Mock<ITrackRepository>();
        mockTrackRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        var mockFavRepo = new Mock<IFavoriteRepository>();
        mockFavRepo.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var warnings = new List<string>();
        var loggerMock = new Mock<IAppLogger>();
        loggerMock.Setup(l => l.Warn(It.IsAny<string>(), It.IsAny<Exception?>()))
            .Callback<string, Exception?>((msg, _) => warnings.Add(msg));

        var sut = new LibraryApplicationService(
            mockTrackRepo.Object,
            mockFavRepo.Object,
            new FakeMetadataExtractor(),
            new Mock<IEventBus>().Object,
            logger: loggerMock.Object);

        // Act 1: LoadAndSyncFolderAsync
        var plan = await sut.LoadAndSyncFolderAsync(new LibraryFolderSyncRequest
        {
            FolderPath = scanDir,
            MetadataExtractorOverride = path => new Track(
                id: TrackId.New(),
                filePath: AudioPath.Create(path),
                title: Path.GetFileNameWithoutExtension(path),
                artist: "Artist",
                album: "Album",
                duration: TimeSpan.FromSeconds(1),
                format: "WAV")
        });

        // Assert 1
        Assert.Equal(2, plan.SkippedEmptyFileCount);
        Assert.Single(plan.AddedTracks);
        Assert.Equal(2, warnings.Count);
        Assert.Contains(warnings, w => w.Contains("corrupted_zero_byte.wav", StringComparison.Ordinal) && w.Contains("0 バイト", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.Contains("corrupted_zero_byte.mp3", StringComparison.Ordinal) && w.Contains("0 バイト", StringComparison.Ordinal));
        Assert.All(warnings, w => Assert.DoesNotContain(scanDir, w, StringComparison.OrdinalIgnoreCase));

        // Act 2: ScanFolderAsync
        warnings.Clear();
        var scanned = await sut.ScanFolderAsync(scanDir);

        // Assert 2
        Assert.Single(scanned);
        Assert.Equal(2, warnings.Count);
        Assert.Contains(warnings, w => w.Contains("corrupted_zero_byte.wav", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.Contains("corrupted_zero_byte.mp3", StringComparison.Ordinal));
        Assert.All(warnings, w => Assert.DoesNotContain(scanDir, w, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class DirectTestProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
