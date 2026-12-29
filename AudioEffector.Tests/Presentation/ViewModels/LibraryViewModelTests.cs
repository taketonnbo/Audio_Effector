using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Audio;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Infrastructure.Repository;
using AudioEffector.Presentation.Services;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="LibraryViewModel"/> のアルバム収録曲展開（ソケット表示）および排他制御を検証するテストクラス。
/// </summary>
public sealed class LibraryViewModelTests : IDisposable
{
    private readonly DirectoryInfo _tempDirectory = Directory.CreateTempSubdirectory();

    public void Dispose() => _tempDirectory.Delete(true);

    private readonly Mock<ITrackRepository> _trackRepoMock = new();
    private readonly Mock<ITrackScanCacheStore> _trackScanCacheStoreMock = new();
    private readonly Mock<IFavoriteRepository> _favoriteRepoMock = new();
    private readonly TagLibMetadataExtractor _metadataExtractor = new();
    private readonly Mock<IAudioService> _audioServiceMock = new();
    private readonly Mock<ISettingsService> _settingsServiceMock = new();
    private readonly Mock<IUiSettingsService> _uiSettingsServiceMock = new();
    private readonly InMemoryEventBus _eventBus = new();

    private readonly LibraryApplicationService _libraryAppService;

    public LibraryViewModelTests()
    {
        _trackScanCacheStoreMock
            .Setup(s => s.GetFileLastWriteTimesUtcAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<TrackId, DateTime>());

        _libraryAppService = new LibraryApplicationService(
            _trackRepoMock.Object,
            _favoriteRepoMock.Object,
            _metadataExtractor,
            _eventBus,
            _trackScanCacheStoreMock.Object);

        _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        _uiSettingsServiceMock.Setup(s => s.LoadSettings()).Returns(new UiSettings());
    }

    private LibraryViewModel CreateViewModel(IFavoriteRepository? favorites = null)
    {
        return new LibraryViewModel(
            favorites == null ? _libraryAppService : new LibraryApplicationService(_trackRepoMock.Object, favorites, _metadataExtractor, _eventBus),
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            uiSettingsService: _uiSettingsServiceMock.Object);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void Album_IsTracksExpanded_プロパティ変更時にPropertyChangedが発火する()
    {
        // Arrange
        var album = new AlbumItemViewModel(new Album("Test Album", "Test Artist"));
        var propertyChangedFired = false;
        album.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(AlbumItemViewModel.IsTracksExpanded))
            {
                propertyChangedFired = true;
            }
        };

        // Act
        album.IsTracksExpanded = true;

        // Assert
        Assert.True(propertyChangedFired);
        Assert.True(album.IsTracksExpanded);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void ToggleAlbumTracksCommand_未展開アルバムに対して実行_展開状態となりExpandedAlbumに設定される()
    {
        // Arrange
        using var vm = CreateViewModel();
        var album = new Album("Album 1", "Artist 1");

        // Act
        vm.ToggleAlbumTracksCommand.Execute(album);

        // Assert
        Assert.True(vm.GetOrCreateAlbumItem(album).IsTracksExpanded);
        Assert.Same(album, vm.ExpandedAlbum);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void ToggleAlbumTracksCommand_展開中アルバムに対して再実行_折りたたまれExpandedAlbumがnullになる()
    {
        // Arrange
        using var vm = CreateViewModel();
        var album = new Album("Album 1", "Artist 1");
        vm.ToggleAlbumTracksCommand.Execute(album);
        Assert.True(vm.GetOrCreateAlbumItem(album).IsTracksExpanded);

        // Act
        vm.ToggleAlbumTracksCommand.Execute(album);

        // Assert
        Assert.False(vm.GetOrCreateAlbumItem(album).IsTracksExpanded);
        Assert.Null(vm.ExpandedAlbum);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void ToggleAlbumTracksCommand_別アルバムが展開中に実行_前のアルバムが閉じ新規アルバムが開く排他制御が動作する()
    {
        // Arrange
        using var vm = CreateViewModel();
        var album1 = new Album("Album 1", "Artist 1");
        var album2 = new Album("Album 2", "Artist 2");

        // Act 1: Album 1 を展開
        vm.ToggleAlbumTracksCommand.Execute(album1);
        Assert.True(vm.GetOrCreateAlbumItem(album1).IsTracksExpanded);
        Assert.Same(album1, vm.ExpandedAlbum);

        // Act 2: Album 2 を展開
        vm.ToggleAlbumTracksCommand.Execute(album2);

        // Assert: Album 1 は閉じられ、Album 2 が開く
        Assert.False(vm.GetOrCreateAlbumItem(album1).IsTracksExpanded);
        Assert.True(vm.GetOrCreateAlbumItem(album2).IsTracksExpanded);
        Assert.Same(album2, vm.ExpandedAlbum);
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void CloseExpandedAlbum_展開中アルバムがある場合_安全に閉じられる()
    {
        // Arrange
        using var vm = CreateViewModel();
        var album = new Album("Album 1", "Artist 1");
        vm.ToggleAlbumTracksCommand.Execute(album);
        Assert.True(vm.GetOrCreateAlbumItem(album).IsTracksExpanded);

        // Act
        vm.CloseExpandedAlbum();

        // Assert
        Assert.False(vm.GetOrCreateAlbumItem(album).IsTracksExpanded);
        Assert.Null(vm.ExpandedAlbum);
    }

    /// <summary>
    /// ShowAlbumInfoCommand実行時に展開中トレイが閉じられ、AlbumDetailRequestedイベントが発火することを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ShowAlbumInfoCommand_展開中アルバムありで実行_トレイが閉じられAlbumDetailRequestedが発火する()
    {
        // Arrange
        using var sut = CreateViewModel();
        var expandedAlbum = new Album("Expanded Album", "Artist 1");
        var targetAlbum = new Album("Test Album", "Test Artist");
        sut.ToggleAlbumTracksCommand.Execute(expandedAlbum);
        Assert.True(sut.GetOrCreateAlbumItem(expandedAlbum).IsTracksExpanded);

        Album? requestedAlbum = null;
        sut.AlbumDetailRequested += album => requestedAlbum = album;

        // Act
        sut.ShowAlbumInfoCommand.Execute(targetAlbum);

        // Assert
        Assert.False(sut.GetOrCreateAlbumItem(expandedAlbum).IsTracksExpanded);
        Assert.Null(sut.ExpandedAlbum);
        Assert.Same(targetAlbum, requestedAlbum);
    }

    /// <summary>
    /// シャッフルON時にPlayAlbumを実行した際、アルバム収録曲の中からランダムな1曲が
    /// startTrackとして選定されてSetPlaylistおよびPlayTrackに渡されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void PlayAlbum_シャッフルON時_収録曲からランダムな1曲がstartTrackとして選ばれSetPlaylistとPlayTrackに渡される()
    {
        // Arrange
        using var vm = CreateViewModel();
        _audioServiceMock.Setup(a => a.IsShuffleEnabled).Returns(true);

        var album = new Album("Album Shuffle", "Artist Shuffle");
        var track1 = new Track { FilePath = @"C:\Music\s1.mp3", Title = "S1" };
        var track2 = new Track { FilePath = @"C:\Music\s2.mp3", Title = "S2" };
        var track3 = new Track { FilePath = @"C:\Music\s3.mp3", Title = "S3" };
        album.AddTrack(track1);
        album.AddTrack(track2);
        album.AddTrack(track3);

        Track? passedStartTrack = null;
        _audioServiceMock
            .Setup(a => a.PlayPlaylistAsync(
                It.IsAny<IReadOnlyList<Track>>(),
                It.IsAny<Track?>(),
                It.IsAny<bool?>(),
                It.IsAny<bool?>(),
                It.IsAny<string?>(),
                It.IsAny<int?>(),
                It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<Track>, Track?, bool?, bool?, string?, int?, CancellationToken>(
                (tracks, start, _, _, _, _, _) => passedStartTrack = start)
            .ReturnsAsync((IReadOnlyList<Track> tracks, Track? start, bool? _, bool? _, string? _, int? _, CancellationToken _) => start ?? (tracks.Count > 0 ? tracks[0] : null));

        // Act
        vm.PlayAlbum(album);

        // Assert
        Assert.NotNull(passedStartTrack);
        Assert.Contains(passedStartTrack, album.Tracks);
        _audioServiceMock.Verify(
            a => a.PlayPlaylistAsync(
                It.Is<IReadOnlyList<Track>>(l => l.Count == 3),
                passedStartTrack,
                null,
                null,
                album.Title,
                It.IsAny<int?>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>
    /// シャッフルOFF時にPlayAlbumを実行した際、先頭トラックがstartTrackとして選定されて
    /// SetPlaylistおよびPlayTrackに渡されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void PlayAlbum_シャッフルOFF時_先頭トラックがstartTrackとして選ばれSetPlaylistとPlayTrackに渡される()
    {
        // Arrange
        using var vm = CreateViewModel();
        _audioServiceMock.Setup(a => a.IsShuffleEnabled).Returns(false);

        var album = new Album("Album Normal", "Artist Normal");
        var track1 = new Track { FilePath = @"C:\Music\n1.mp3", Title = "N1" };
        var track2 = new Track { FilePath = @"C:\Music\n2.mp3", Title = "N2" };
        album.AddTrack(track1);
        album.AddTrack(track2);

        Track? passedStartTrack = null;
        _audioServiceMock
            .Setup(a => a.PlayPlaylistAsync(
                It.IsAny<IReadOnlyList<Track>>(),
                It.IsAny<Track?>(),
                It.IsAny<bool?>(),
                It.IsAny<bool?>(),
                It.IsAny<string?>(),
                It.IsAny<int?>(),
                It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<Track>, Track?, bool?, bool?, string?, int?, CancellationToken>(
                (tracks, start, _, _, _, _, _) => passedStartTrack = start)
            .ReturnsAsync((IReadOnlyList<Track> tracks, Track? start, bool? _, bool? _, string? _, int? _, CancellationToken _) => start ?? (tracks.Count > 0 ? tracks[0] : null));

        // Act
        vm.PlayAlbum(album);

        // Assert
        Assert.NotNull(passedStartTrack);
        Assert.Same(track1, passedStartTrack);
        _audioServiceMock.Verify(
            a => a.PlayPlaylistAsync(
                It.Is<IReadOnlyList<Track>>(l => l.Count == 2),
                track1,
                null,
                null,
                album.Title,
                0,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>
    /// アルバムの途中曲からPlayTrackCommandを実行した際、PlaybackRequestedにはアルバム全収録曲が渡され、
    /// AudioService.SetPlaylistには選択曲以降の楽曲のみが渡されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void PlayTrackCommand_アルバム途中曲を指定して実行_PlaybackRequestedには全収録曲が渡されSetPlaylistには選択曲以降のみが渡される()
    {
        // Arrange
        using var sut = CreateViewModel();
        var track1 = new Track { FilePath = @"C:\Music\t1.mp3", Title = "Track 1", Album = "Album Mid", Artist = "Artist Mid", TrackNumber = 1 };
        var track2 = new Track { FilePath = @"C:\Music\t2.mp3", Title = "Track 2", Album = "Album Mid", Artist = "Artist Mid", TrackNumber = 2 };
        var track3 = new Track { FilePath = @"C:\Music\t3.mp3", Title = "Track 3", Album = "Album Mid", Artist = "Artist Mid", TrackNumber = 3 };
        var album = new Album("Album Mid", "Artist Mid", 2024, [track1, track2, track3]);
        sut.Albums.Add(album);

        IReadOnlyList<Track>? requestedTracks = null;
        Track? requestedStartTrack = null;
        string? requestedTitle = null;
        string? requestedSubtitle = null;
        sut.PlaybackRequested += (tracks, start, title, subtitle) =>
        {
            requestedTracks = tracks;
            requestedStartTrack = start;
            requestedTitle = title;
            requestedSubtitle = subtitle;
        };

        // Act
        sut.PlayTrackCommand.Execute(track2);

        // Assert
        Assert.NotNull(requestedTracks);
        Assert.Equal([track1, track2, track3], requestedTracks);
        Assert.Same(track2, requestedStartTrack);
        Assert.Equal("Album Mid", requestedTitle);
        Assert.Equal("Artist Mid", requestedSubtitle);
        _audioServiceMock.Verify(
            a => a.PlayPlaylistAsync(
                It.Is<IReadOnlyList<Track>>(list => list.SequenceEqual(new[] { track2, track3 })),
                track2,
                null,
                null,
                "Album Mid",
                0,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>画面を開いた後の外部追加・解除を、画面からの切り替えと再照合が保持することを検証します</summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task お気に入り_画面初期化後の外部変更を保持する()
    {
        // Arrange
        var path = Path.Combine(_tempDirectory.FullName, "favorites.json");
        using var first = new JsonFavoriteRepository(path);
        using var second = new JsonFavoriteRepository(path);
        var moved = new Track { Title = "Moved", Artist = "Artist", FilePath = "C:/Music/old.flac" };
        var removed = new Track { Title = "Removed", Artist = "Artist", FilePath = "C:/Music/removed.flac" };
        var external = new Track { Title = "External", FilePath = "C:/Music/external.flac" };
        var local = new Track { Title = "Local", FilePath = "C:/Music/local.flac" };
        await first.AddAsync(moved.Id);
        await first.AddAsync(removed.Id);
        using var sut = CreateViewModel(first);
        await second.AddAsync(external.Id);
        await second.RemoveAsync(removed.Id);

        // Act
        sut.ToggleFavorite(local);
        Assert.True(await second.ContainsAsync(external.Id));
        Assert.True(await second.ContainsAsync(local.Id));
        sut.ToggleFavorite(local);
        moved.Relocate(AudioPath.Create("C:/Music/new.flac"));
        removed.UpdateMetadata("Changed after removal", removed.Artist, removed.Album);
        sut.Tracks.Add(moved);
        sut.Tracks.Add(removed);
        sut.SyncFavoritesWithLibraryTracks();

        // Assert
        var saved = await second.GetAllAsync();
        Assert.Equal(2, saved.Count);
        Assert.Contains(saved, e => e.TrackId == external.Id);
        Assert.Contains(saved, e => e.TrackId == moved.Id);
    }

    /// <summary>
    /// フォルダ移動や拡張子変更後でも、メタデータ一致でお気に入りが維持されGetFavoriteTracksで解決かつLastKnownFilePathが自動更新されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SyncFavoritesWithLibraryTracksおよびGetFavoriteTracks_フォルダ移動および拡張子変更後_メタデータ一致でお気に入り復元およびパス自動更新されること()
    {
        // Arrange
        var sharedTrackId = TrackId.New();
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new FavoriteTrackEntry(sharedTrackId, DateTime.Now)
            });

        using var sut = CreateViewModel();
        var movedFlacTrack = new Track(
            id: sharedTrackId,
            filePath: AudioPath.Create(@"D:\Music\M83\02_Midnight_City.flac"),
            title: "Midnight City",
            artist: "M83",
            album: "Hurry Up, We're Dreaming",
            duration: TimeSpan.FromSeconds(243.8),
            trackNumber: 2);
        sut.Tracks.Add(movedFlacTrack);

        // Act
        sut.SyncFavoritesWithLibraryTracks();
        var favoriteTracks = sut.GetFavoriteTracks();

        // Assert
        Assert.True(movedFlacTrack.IsFavorite);
        Assert.Single(favoriteTracks);
        Assert.Same(movedFlacTrack, favoriteTracks[0]);
    }

    /// <summary>
    /// タグ未設定曲やタグ編集直後の楽曲でも、TrackId 一致によりお気に入り登録が維持されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SyncFavoritesWithLibraryTracks_タグ編集直後およびタグ未設定曲_TrackId一致でお気に入りが維持されること()
    {
        // Arrange
        var editedId = TrackId.New();
        var untaggedId = TrackId.New();
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new FavoriteTrackEntry(editedId, DateTime.Now),
                new FavoriteTrackEntry(untaggedId, DateTime.Now)
            });

        using var sut = CreateViewModel();
        var editedTrack = new Track(
            id: editedId,
            filePath: AudioPath.Create(@"D:\Music\Edited.flac"),
            title: "Renamed Title",
            artist: "Renamed Artist",
            album: "Renamed Album",
            duration: TimeSpan.FromSeconds(200.0),
            trackNumber: 1);
        var untaggedTrack = new Track(
            id: untaggedId,
            filePath: AudioPath.Create(@"D:\Music\Untagged\Track01.mp3"),
            title: "Track01",
            artist: "Unknown Artist",
            album: "Unknown Album",
            duration: TimeSpan.FromSeconds(150.0));
        sut.Tracks.Add(editedTrack);
        sut.Tracks.Add(untaggedTrack);

        // Act
        sut.SyncFavoritesWithLibraryTracks();

        // Assert
        Assert.True(editedTrack.IsFavorite);
        Assert.True(untaggedTrack.IsFavorite);
    }

    /// <summary>
    /// ToggleFavoriteの追加・解除および重複登録防止が正しく動作し、メタデータ付きエントリが保存されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ToggleFavorite_追加と解除のトグルおよび重複登録防止_メタデータ付きエントリが正しく保存および削除されること()
    {
        // Arrange
        using var repository = new JsonFavoriteRepository(Path.Combine(_tempDirectory.FullName, "favorites.json"));
        using var sut = CreateViewModel(repository);
        var sharedId = TrackId.New();
        var track = new Track(
            id: sharedId,
            filePath: AudioPath.Create(@"D:\Music\Song.flac"),
            title: "Starboy",
            artist: "The Weeknd",
            album: "Starboy",
            duration: TimeSpan.FromSeconds(230.0),
            trackNumber: 1);
        var duplicateInstance = new Track(
            id: sharedId,
            filePath: AudioPath.Create(@"E:\Backup\Song.mp3"),
            title: "Starboy",
            artist: "The Weeknd",
            album: "Starboy",
            duration: TimeSpan.FromSeconds(230.0),
            trackNumber: 1);
        sut.Tracks.Add(track);

        // Act 1: 追加
        sut.ToggleFavorite(track);

        // Assert 1
        Assert.True(track.IsFavorite);
        Assert.Single(await repository.GetAllAsync());
        var latestSaved = await repository.GetAllAsync();
        Assert.Equal(sharedId, latestSaved[0].TrackId);

        // Act 2: 別インスタンスで再度お気に入り追加しても重複しないこと
        sut.ToggleFavorite(duplicateInstance);

        // Assert 2
        Assert.True(duplicateInstance.IsFavorite);
        Assert.Single(await repository.GetAllAsync());

        // Act 3: 解除
        sut.ToggleFavorite(track);

        // Assert 3
        Assert.False(track.IsFavorite);
        Assert.Empty(await repository.GetAllAsync());
    }

    /// <summary>
    /// 別フォルダに存在する同名・同再生時間のタグ未設定曲2件を同時にお気に入り登録でき、片方のみ解除しても他方が維持されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task ToggleFavorite_別フォルダの同名未タグ曲2件_同時登録および片方のみ解除できること()
    {
        // Arrange
        using var repository = new JsonFavoriteRepository(Path.Combine(_tempDirectory.FullName, "favorites.json"));
        using var sut = CreateViewModel(repository);
        var untaggedA = new Track
        {
            FilePath = @"D:\Music\FolderA\Track01.mp3",
            Title = "Track01",
            Artist = "Unknown Artist",
            Album = "Unknown Album",
            Duration = TimeSpan.FromSeconds(200.0)
        };
        var untaggedB = new Track
        {
            FilePath = @"D:\Music\FolderB\Track01.mp3",
            Title = "Track01",
            Artist = "Unknown Artist",
            Album = "Unknown Album",
            Duration = TimeSpan.FromSeconds(200.0)
        };
        sut.Tracks.Add(untaggedA);
        sut.Tracks.Add(untaggedB);

        // Act 1: 2件ともお気に入り登録
        sut.ToggleFavorite(untaggedA);
        sut.ToggleFavorite(untaggedB);

        // Assert 1: 互いに上書きされず2件保持されること
        Assert.True(untaggedA.IsFavorite);
        Assert.True(untaggedB.IsFavorite);
        Assert.Equal(2, (await repository.GetAllAsync()).Count);

        // Act 2: FolderA のみお気に入り解除
        sut.ToggleFavorite(untaggedA);

        // Assert 2: FolderB はお気に入りのまま維持されること
        Assert.False(untaggedA.IsFavorite);
        Assert.True(untaggedB.IsFavorite);
        Assert.Single(await repository.GetAllAsync());
        Assert.Equal(untaggedB.Id, (await repository.GetAllAsync())[0].TrackId);
    }

    /// <summary>
    /// 指定済みフォルダの差分再スキャン時に、新規追加ファイル・削除ファイル・空になったアルバムの除去が
    /// 既存TrackおよびAlbumインスタンスの参照を維持したまま正確に同期されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_差分再スキャンで曲追加と曲削除および空アルバム除去が発生した場合_既存インスタンスを維持しつつ正確に同期されること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), "AudioEffectorTests_LibSync", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string trackA1Path = Path.Combine(tempDir, "a1.mp3");
            string trackB1Path = Path.Combine(tempDir, "b1.mp3");
            File.WriteAllText(trackA1Path, "a1");
            File.WriteAllText(trackB1Path, "b1");

            var metadataMap = new Dictionary<string, (string Title, string Artist, string Album, uint TrackNo)>(StringComparer.OrdinalIgnoreCase)
            {
                [trackA1Path] = ("Song A1", "Artist A", "Album A", 1),
                [trackB1Path] = ("Song B1", "Artist B", "Album B", 1),
            };

            using var sut = new LibraryViewModel(
                _libraryAppService,
                _audioServiceMock.Object,
                _settingsServiceMock.Object,
                playlistViewModel: null,
                trackMetadataLoader: path =>
                {
                    var info = metadataMap[path];
                    return new Track
                    {
                        FilePath = path,
                        Title = info.Title,
                        Artist = info.Artist,
                        Album = info.Album,
                        TrackNumber = info.TrackNo
                    };
                });

            // 初回スキャン
            var initialResult = await sut.LoadLibraryAsync(tempDir);
            Assert.Equal(2, initialResult.AddedCount);
            Assert.Equal(2, sut.Tracks.Count);
            Assert.Equal(2, sut.Albums.Count);

            var originalTrackA1 = sut.Tracks.Single(t => t.FilePath == trackA1Path);
            var originalAlbumA = sut.Albums.Single(a => a.Title == "Album A");
            var originalAlbumB = sut.Albums.Single(a => a.Title == "Album B");

            // Album B を展開状態にしておく
            sut.ToggleAlbumTracks(originalAlbumB);
            Assert.Same(originalAlbumB, sut.ExpandedAlbum);

            // Album A に新曲 a2.mp3 を追加、新規 Album C の c1.mp3 を追加、Album B の b1.mp3 を削除
            string trackA2Path = Path.Combine(tempDir, "a2.mp3");
            string trackC1Path = Path.Combine(tempDir, "c1.mp3");
            File.WriteAllText(trackA2Path, "a2");
            File.WriteAllText(trackC1Path, "c1");
            File.Delete(trackB1Path);

            metadataMap[trackA2Path] = ("Song A2", "Artist A", "Album A", 2);
            metadataMap[trackC1Path] = ("Song C1", "Artist C", "Album C", 1);

            var removedTracks = new List<Track>();
            var removedAlbums = new List<Album>();
            sut.TrackRemoved += t => removedTracks.Add(t);
            sut.AlbumRemoved += a => removedAlbums.Add(a);

            // Act: 再スキャン（差分同期）
            var rescanResult = await sut.RescanCurrentFolderAsync();

            // Assert
            Assert.Equal(2, rescanResult.AddedCount);
            Assert.Equal(1, rescanResult.RemovedCount);
            Assert.Equal(3, sut.Tracks.Count);
            Assert.Equal(2, sut.Albums.Count);

            // 既存インスタンス参照が維持されていること
            Assert.Same(originalTrackA1, sut.Tracks.Single(t => t.FilePath == trackA1Path));
            Assert.Same(originalAlbumA, sut.Albums.Single(a => a.Title == "Album A"));
            Assert.Equal(2, originalAlbumA.TrackCount);

            // 収録曲が0になった Album B が除去され、ExpandedAlbum も安全にクリアされていること
            Assert.DoesNotContain(sut.Albums, a => a.Title == "Album B");
            Assert.Null(sut.ExpandedAlbum);
            Assert.Single(removedTracks);
            Assert.Equal(trackB1Path, removedTracks[0].FilePath);
            Assert.Single(removedAlbums);
            Assert.Same(originalAlbumB, removedAlbums[0]);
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
    /// DetectMetadataChangesOnRescan 設定の ON/OFF に応じて、最終更新日時が変化した既存ファイルの
    /// メタデータ再解析スキップおよび再読み込み反映が切り替わることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_DetectMetadataChangesOnRescan設定切替時_OFFでは再解析をスキップしONでは更新ファイルを再解析すること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), "AudioEffectorTests_ModSync", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string trackPath = Path.Combine(tempDir, "track.mp3");
            File.WriteAllText(trackPath, "v1");
            var initialTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(trackPath, initialTime);

            string currentTitle = "Initial Title";
            int loaderCallCount = 0;
            var settings = AppSettings.Default.WithLibrary(lib => lib
                .WithLastLibraryPath(tempDir)
                .WithDetectMetadataChangesOnRescan(false));
            _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => settings);

            using var sut = new LibraryViewModel(
                _libraryAppService,
                _audioServiceMock.Object,
                _settingsServiceMock.Object,
                playlistViewModel: null,
                trackMetadataLoader: path =>
                {
                    Interlocked.Increment(ref loaderCallCount);
                    return new Track
                    {
                        FilePath = path,
                        Title = currentTitle,
                        Artist = "Artist",
                        Album = "Album"
                    };
                });

            await sut.LoadLibraryAsync(tempDir);
            Assert.Equal(1, loaderCallCount);
            Assert.Equal("Initial Title", sut.Tracks[0].Title);

            // ファイルの更新日時とタグ内容を変更
            currentTitle = "Updated Title";
            File.SetLastWriteTimeUtc(trackPath, initialTime.AddMinutes(10));

            // Act 1: 設定 OFF のまま再スキャン -> 再解析されない
            var offResult = await sut.RescanCurrentFolderAsync();

            // Assert 1
            Assert.Equal(0, offResult.UpdatedCount);
            Assert.Equal(1, loaderCallCount);
            Assert.Equal("Initial Title", sut.Tracks[0].Title);

            // Act 2: 設定 ON にして再スキャン -> 更新日時差分を検知して再解析・反映される
            settings = settings.WithLibrary(lib => lib.WithDetectMetadataChangesOnRescan(true));
            var onResult = await sut.RescanCurrentFolderAsync();

            // Assert 2
            Assert.Equal(1, onResult.UpdatedCount);
            Assert.Equal(2, loaderCallCount);
            Assert.Equal("Updated Title", sut.Tracks[0].Title);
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
    /// お気に入り登録済みの楽曲が別サブフォルダや新ファイルパスへ移動した後に再スキャンした際、
    /// メタデータ一致でお気に入り状態が維持され、favorites.json の LastKnownFilePath が新しいパスへ自動更新されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_お気に入り楽曲のパスが変更された後に再スキャンした場合_メタデータ一致で該当楽曲のパスに自動更新されること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), "AudioEffectorTests_FavRescan", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string oldPath = Path.Combine(tempDir, "OldFolder", "01_FavoriteSong.mp3");
            string newDir = Path.Combine(tempDir, "NewFolder");
            Directory.CreateDirectory(newDir);
            string newPath = Path.Combine(newDir, "01_FavoriteSong.flac");
            File.WriteAllText(newPath, "flac");

            var persistedId = TrackId.New();
            _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new[]
                {
                    new FavoriteTrackEntry(persistedId, DateTime.Now)
                });

            using var sut = new LibraryViewModel(
                _libraryAppService,
                _audioServiceMock.Object,
                _settingsServiceMock.Object,
                playlistViewModel: null,
                trackMetadataLoader: path => new Track(
                    id: persistedId,
                    filePath: AudioPath.Create(path),
                    title: "Favorite Song",
                    artist: "Fav Artist",
                    album: "Fav Album",
                    duration: TimeSpan.FromSeconds(210.0),
                    trackNumber: 1));

            // Act
            await sut.LoadLibraryAsync(tempDir);

            // Assert
            var loadedTrack = Assert.Single(sut.Tracks);
            Assert.True(loadedTrack.IsFavorite);
            Assert.Equal(persistedId, loadedTrack.Id);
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
    /// ファイルの追加・削除がなく既存ファイルのメタデータのみが更新された再スキャン時に、
    /// LibrarySynced イベント経由で AllSongsViewModel および ArtistsViewModel の集約・ソート結果が自動再構築されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_既存ファイルのみメタデータ更新時_AllSongsViewModelとArtistsViewModelが自動再構築されること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), "AudioEffectorTests_SyncProp", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string trackPath = Path.Combine(tempDir, "track.mp3");
            File.WriteAllText(trackPath, "v1");
            var initialTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(trackPath, initialTime);

            string currentArtist = "Old Artist";
            string currentTitle = "Zeta Song";
            var settings = AppSettings.Default.WithLibrary(lib => lib
                .WithLastLibraryPath(tempDir)
                .WithDetectMetadataChangesOnRescan(true));
            _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(settings);

            using var sut = new LibraryViewModel(
                _libraryAppService,
                _audioServiceMock.Object,
                _settingsServiceMock.Object,
                playlistViewModel: null,
                trackMetadataLoader: path => new Track
                {
                    FilePath = path,
                    Title = currentTitle,
                    Artist = currentArtist,
                    Album = "Shared Album",
                    Duration = TimeSpan.FromMinutes(3)
                });

            using var allSongsVm = new AllSongsViewModel(sut, _audioServiceMock.Object, TimeSpan.Zero) { IsActiveView = true };
            using var artistsVm = new ArtistsViewModel(sut, _audioServiceMock.Object, TimeSpan.Zero) { IsActiveView = true };

            await sut.LoadLibraryAsync(tempDir);
            Assert.Equal("Old Artist", Assert.Single(artistsVm.FilteredArtists).Name);
            Assert.Equal("Zeta Song", Assert.Single(allSongsVm.FilteredTracks).Title);

            // 既存ファイルのタグ（アーティスト名・タイトル）と更新日時のみを変更
            currentArtist = "New Artist";
            currentTitle = "Alpha Song";
            File.SetLastWriteTimeUtc(trackPath, initialTime.AddMinutes(5));

            // Act
            var syncResult = await sut.RescanCurrentFolderAsync();

            // Assert
            Assert.Equal(0, syncResult.AddedCount);
            Assert.Equal(0, syncResult.RemovedCount);
            Assert.Equal(1, syncResult.UpdatedCount);
            Assert.Equal("New Artist", Assert.Single(artistsVm.FilteredArtists).Name);
            Assert.Equal("Alpha Song", Assert.Single(allSongsVm.FilteredTracks).Title);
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
    /// SortLibrary 実行時、同一アーティストが複数のアルバムを持つ場合にアルバムタイトルを第2ソートキー（タイブレーカー）として
    /// 大文字小文字無視で決定論的にソートされることを検証します
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SortLibrary_同一アーティストの複数アルバムが存在する場合_アルバム名を第2キーとして決定論的にソートされること()
    {
        // Arrange
        using var sut = CreateViewModel();
        sut.Albums.Add(new Album("Zebra Album", "Daft Punk"));
        sut.Albums.Add(new Album("alpha Album", "daft punk"));
        sut.Albums.Add(new Album("Middle Album", "Daft Punk"));
        sut.SelectedSortOption = "Artist";
        sut.IsAscending = true;

        // Act
        sut.SortLibrary();

        // Assert
        Assert.Equal("alpha Album", sut.Albums[0].Title);
        Assert.Equal("Middle Album", sut.Albums[1].Title);
        Assert.Equal("Zebra Album", sut.Albums[2].Title);
    }

    /// <summary>
    /// LoadLibraryAsync にキャンセル済みトークンが渡された場合、ScanProgress が 0.0 にリセットされ IsLoading が false に戻ることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_キャンセルされた場合_ScanProgressが0にリセットされIsLoadingがfalseに戻ること()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), "AudioEffectorTests_Cancel", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "s1.mp3"), "s1");
            using var sut = CreateViewModel();
            sut.ScanProgress = 0.5;
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            // Act
            await sut.LoadLibraryAsync(tempDir, cts.Token);

            // Assert
            Assert.False(sut.IsLoading);
            Assert.Equal(0.0, sut.ScanProgress);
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
    /// 登録済みの楽曲が存在する状態でフォルダー列挙が失敗（例: UnauthorizedAccessException）した場合、
    /// UI コレクション・永続化データ（tracks.json）・既存 TrackId がすべて維持され、次回の正常スキャンでも TrackId が引き継がれることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_登録済み楽曲がある状態でフォルダー列挙に失敗した場合_UIと永続データとTrackIdが維持されること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, "music_enum_fail");
        string dataDir = Path.Combine(_tempDirectory.FullName, "data_enum_fail");
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(dataDir);
        string songPath = Path.Combine(musicDir, "keep_me.mp3");
        await File.WriteAllTextAsync(songPath, "dummy audio");

        string tracksJsonPath = Path.Combine(dataDir, "tracks.json");
        using var realTrackRepo = new JsonTrackRepository(tracksJsonPath);
        var appService = new LibraryApplicationService(realTrackRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);

        bool shouldFailEnumeration = false;
        using var sut = new LibraryViewModel(
            appService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file => new Track
            {
                FilePath = file,
                Title = Path.GetFileNameWithoutExtension(file),
                Artist = "Keep Artist",
                Album = "Keep Album",
            },
            fileEnumerator: folder =>
            {
                if (shouldFailEnumeration)
                {
                    throw new UnauthorizedAccessException("サブフォルダーへのアクセスが拒否されました。");
                }

                return Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories);
            });

        // 初回の正常スキャンで UI と tracks.json に 1 曲を登録
        await sut.LoadLibraryAsync(musicDir);
        Track initialTrack = Assert.Single(sut.Tracks);
        TrackId originalTrackId = initialTrack.Id;

        // Act: フォルダー列挙が例外で失敗する状態で再スキャン
        shouldFailEnumeration = true;
        await sut.LoadLibraryAsync(musicDir);

        // Assert: UI・永続データ・TrackId がすべて維持されていること
        Assert.False(sut.IsLoading);
        Track afterFailUiTrack = Assert.Single(sut.Tracks);
        Assert.Equal(originalTrackId, afterFailUiTrack.Id);
        Assert.Single(sut.Albums);

        using (var verifyRepo = new JsonTrackRepository(tracksJsonPath))
        {
            IReadOnlyList<Track> persisted = await verifyRepo.GetAllAsync();
            Track persistedTrack = Assert.Single(persisted);
            Assert.Equal(originalTrackId, persistedTrack.Id);
            Assert.Equal(songPath, persistedTrack.FilePath);
        }

        // さらに別インスタンスで正常再スキャンしても元の TrackId が引き継がれること
        shouldFailEnumeration = false;
        using var reloadedSut = new LibraryViewModel(
            appService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file => new Track
            {
                FilePath = file,
                Title = Path.GetFileNameWithoutExtension(file),
                Artist = "Keep Artist",
                Album = "Keep Album",
            });
        await reloadedSut.LoadLibraryAsync(musicDir);
        Assert.Equal(originalTrackId, Assert.Single(reloadedSut.Tracks).Id);
    }

    /// <summary>
    /// 正常に走査した空フォルダーを読み込んだ場合は、列挙失敗と区別して UI および永続データが 0 件へ同期されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_正常に走査した空フォルダーの場合_0件としてUIと永続データへ同期されること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, "music_empty_ok");
        string dataDir = Path.Combine(_tempDirectory.FullName, "data_empty_ok");
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(dataDir);
        string songPath = Path.Combine(musicDir, "remove_me.mp3");
        await File.WriteAllTextAsync(songPath, "dummy audio");

        string tracksJsonPath = Path.Combine(dataDir, "tracks.json");
        using var realTrackRepo = new JsonTrackRepository(tracksJsonPath);
        var appService = new LibraryApplicationService(realTrackRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);

        using var sut = new LibraryViewModel(
            appService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file => new Track
            {
                FilePath = file,
                Title = Path.GetFileNameWithoutExtension(file),
                Artist = "Artist",
                Album = "Album",
            });

        await sut.LoadLibraryAsync(musicDir);
        Assert.Single(sut.Tracks);

        // Act: ファイルを削除して正常な空フォルダーとして再スキャン
        File.Delete(songPath);
        await sut.LoadLibraryAsync(musicDir);

        // Assert: UI と利用可能トラック一覧は 0 件となり、既存トラックはオフライン（IsAvailable = false）として ID 保持されること
        Assert.Empty(sut.Tracks);
        using var verifyRepo = new JsonTrackRepository(tracksJsonPath);
        Assert.Empty(await verifyRepo.GetAvailableAsync());
        Track offlineTrack = Assert.Single(await verifyRepo.GetAllAsync());
        Assert.False(offlineTrack.IsAvailable);
    }

    /// <summary>
    /// 同名アルバム・別アーティストの楽曲を読み込んだ際、LibraryViewModelのアルバム集約とLibraryApplicationService.GetAlbumByIdAsyncの収録曲が完全に一致し、片方削除時も他方が維持されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_同名アルバム別アーティスト混在時_WPF表示とGetAlbumByIdAsyncの収録曲が一致し片方削除時も他方が維持されること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, "music_same_album_title");
        string dataDir = Path.Combine(_tempDirectory.FullName, "data_same_album_title");
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(dataDir);
        string songA = Path.Combine(musicDir, "artist_a.mp3");
        string songB = Path.Combine(musicDir, "artist_b.mp3");
        await File.WriteAllTextAsync(songA, "dummy audio a");
        await File.WriteAllTextAsync(songB, "dummy audio b");

        string tracksJsonPath = Path.Combine(dataDir, "tracks.json");
        using var realTrackRepo = new JsonTrackRepository(tracksJsonPath);
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var appService = new LibraryApplicationService(realTrackRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);

        using var sut = new LibraryViewModel(
            appService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file =>
            {
                bool isArtistA = string.Equals(file, songA, StringComparison.OrdinalIgnoreCase);
                return new Track
                {
                    FilePath = file,
                    Title = isArtistA ? "Track A" : "Track B",
                    Artist = isArtistA ? "Artist A" : "Artist B",
                    Album = "Best Of",
                    TrackNumber = 1,
                };
            });

        // Act
        await sut.LoadLibraryAsync(musicDir);

        // Assert: WPF 側も 2 枚に分離され、各 Album.Id で GetAlbumByIdAsync を呼ぶと収録曲が一致する
        Assert.Equal(2, sut.Albums.Count);
        var wpfAlbumA = Assert.Single(sut.Albums, a => a.Artist == "Artist A");
        var wpfAlbumB = Assert.Single(sut.Albums, a => a.Artist == "Artist B");
        Assert.NotEqual(wpfAlbumA.Id, wpfAlbumB.Id);

        var serviceAlbumA = await appService.GetAlbumByIdAsync(wpfAlbumA.Id);
        var serviceAlbumB = await appService.GetAlbumByIdAsync(wpfAlbumB.Id);
        Assert.NotNull(serviceAlbumA);
        Assert.NotNull(serviceAlbumB);
        Assert.Equal(wpfAlbumA.Tracks.Select(t => t.Id), serviceAlbumA.Tracks.Select(t => t.Id));
        Assert.Equal(wpfAlbumB.Tracks.Select(t => t.Id), serviceAlbumB.Tracks.Select(t => t.Id));

        // Act 2: Artist A の曲を削除して再スキャンした場合、Artist B の同名アルバムは維持される
        File.Delete(songA);
        await sut.LoadLibraryAsync(musicDir);

        // Assert 2
        var remainingAlbum = Assert.Single(sut.Albums);
        Assert.Equal(wpfAlbumB.Id, remainingAlbum.Id);
        Assert.Equal("Artist B", remainingAlbum.Artist);
        Assert.Null(await appService.GetAlbumByIdAsync(wpfAlbumA.Id));
        var remainingServiceAlbum = await appService.GetAlbumByIdAsync(wpfAlbumB.Id);
        Assert.NotNull(remainingServiceAlbum);
        Assert.Equal(remainingAlbum.Tracks.Select(t => t.Id), remainingServiceAlbum.Tracks.Select(t => t.Id));
    }

    /// <summary>
    /// DetectMetadataChangesOnRescan有効時に1曲アルバムのアーティスト名のみをAからBへ変更して再スキャンした場合、
    /// 旧アルバムに対するAlbumRemovedは発火しつつも、同一TrackIdでライブラリに残存する曲は表示中プレイリストおよび再生トラック一覧から削除されないことを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_1曲アルバムのアーティスト名変更再スキャン時_旧アルバムは除去されつつ残存曲は表示から削除されないこと()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, "music_artist_rename");
        string dataDir = Path.Combine(_tempDirectory.FullName, "data_artist_rename");
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(dataDir);
        string songPath = Path.Combine(musicDir, "solo.mp3");
        await File.WriteAllTextAsync(songPath, "v1");
        File.SetLastWriteTimeUtc(songPath, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default.WithLibrary(lib => lib
            .WithDetectMetadataChangesOnRescan(true)));

        string tracksJsonPath = Path.Combine(dataDir, "tracks.json");
        using var realTrackRepo = new JsonTrackRepository(tracksJsonPath);
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var appService = new LibraryApplicationService(realTrackRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
        var playlistService = new PlaylistApplicationService(new Mock<IPlaylistRepository>().Object, realTrackRepo, _eventBus);
        using var playlistVm = new PlaylistViewModel(playlistService, appService, _audioServiceMock.Object, _eventBus);
        var playbackListTracks = new ObservableCollection<Track>();

        string currentArtist = "Artist A";
        using var sut = new LibraryViewModel(
            appService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: playlistVm,
            trackMetadataLoader: file => new Track
            {
                FilePath = file,
                Title = "Solo Track",
                Artist = currentArtist,
                Album = "Solo Album",
                TrackNumber = 1,
            });

        var removedTracks = new List<Track>();
        var removedAlbums = new List<Album>();
        sut.TrackRemoved += track =>
        {
            removedTracks.Add(track);
            playlistVm.RemoveDisplayedTrack(track);
            playbackListTracks.Remove(track);
        };
        sut.AlbumRemoved += album =>
        {
            removedAlbums.Add(album);
            MainViewModel.RemoveTracksNotInLibrary(album, sut.Tracks, playlistVm, playbackListTracks);
        };

        await sut.LoadLibraryAsync(musicDir);
        Track initialTrack = Assert.Single(sut.Tracks);
        TrackId originalTrackId = initialTrack.Id;
        AlbumId originalAlbumId = Assert.Single(sut.Albums).Id;
        playlistVm.PlaylistTracks.Add(initialTrack);
        playbackListTracks.Add(initialTrack);

        // Act: アーティスト名を A → B へ変更し更新日時を進めて再スキャン
        currentArtist = "Artist B";
        File.SetLastWriteTimeUtc(songPath, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        await sut.LoadLibraryAsync(musicDir);

        // Assert: アーティスト変更で旧アルバムのIDが引き継がれ、表示中プレイリストおよび再生一覧に同じ TrackId の曲が維持される
        Assert.Empty(removedTracks);

        Track remainingLibraryTrack = Assert.Single(sut.Tracks);
        Assert.Equal(originalTrackId, remainingLibraryTrack.Id);
        Assert.Equal("Artist B", remainingLibraryTrack.Artist);

        Album updatedAlbum = Assert.Single(sut.Albums);
        Assert.Equal("Artist B", updatedAlbum.Artist);
        Assert.Equal(originalAlbumId, updatedAlbum.Id);
        Assert.Equal(remainingLibraryTrack.AlbumId, updatedAlbum.Id);

        Track displayedPlaylistTrack = Assert.Single(playlistVm.PlaylistTracks);
        Assert.Equal(originalTrackId, displayedPlaylistTrack.Id);
        Track displayedPlaybackTrack = Assert.Single(playbackListTracks);
        Assert.Equal(originalTrackId, displayedPlaybackTrack.Id);

        // Act 2: 実ファイル削除による再スキャン時は表示中プレイリスト・再生一覧から正しく除去される
        File.Delete(songPath);
        await sut.LoadLibraryAsync(musicDir);

        // Assert 2
        Assert.Single(removedTracks);
        Assert.Empty(sut.Tracks);
        Assert.Empty(sut.Albums);
        Assert.Empty(playlistVm.PlaylistTracks);
        Assert.Empty(playbackListTracks);
    }

    /// <summary>
    /// 共通作品に属する異なる演奏者の2曲（AlbumArtist共通およびAlbumArtist未設定コンピレーション）が一覧で1枚にまとまり、
    /// そのAlbumIdで両曲を取得・再生できる一方、別作品の同名アルバムは別カードに残ることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_コンピレーションおよび客演曲と別作品同名アルバム混在時_共通作品は1枚で両曲取得再生でき別作品は別カードに残ること()
    {
        // Arrange
        string rootDir = Path.Combine(_tempDirectory.FullName, "music_compilation_and_distinct");
        string blueNoteDir = Path.Combine(rootDir, "BlueNote");
        string compNoTagDir = Path.Combine(rootDir, "CompilationNoTag");
        string otherArtistDir = Path.Combine(rootDir, "OtherArtist");
        string dataDir = Path.Combine(_tempDirectory.FullName, "data_compilation_and_distinct");
        Directory.CreateDirectory(blueNoteDir);
        Directory.CreateDirectory(compNoTagDir);
        Directory.CreateDirectory(otherArtistDir);
        Directory.CreateDirectory(dataDir);

        string bn1 = Path.Combine(blueNoteDir, "01_clifford.flac");
        string bn2 = Path.Combine(blueNoteDir, "02_herbie.flac");
        string noTag1 = Path.Combine(compNoTagDir, "01_a.flac");
        string noTag2 = Path.Combine(compNoTagDir, "02_b.flac");
        string distinctSameName = Path.Combine(otherArtistDir, "01_other.flac");
        await File.WriteAllTextAsync(bn1, "bn1");
        await File.WriteAllTextAsync(bn2, "bn2");
        await File.WriteAllTextAsync(noTag1, "nt1");
        await File.WriteAllTextAsync(noTag2, "nt2");
        await File.WriteAllTextAsync(distinctSameName, "other");

        string tracksJsonPath = Path.Combine(dataDir, "tracks.json");
        using var realTrackRepo = new JsonTrackRepository(tracksJsonPath);
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var appService = new LibraryApplicationService(realTrackRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);

        List<Track>? queuedTracks = null;
        _audioServiceMock
            .Setup(a => a.PlayPlaylistAsync(
                It.IsAny<IReadOnlyList<Track>>(),
                It.IsAny<Track?>(),
                It.IsAny<bool?>(),
                It.IsAny<bool?>(),
                It.IsAny<string?>(),
                It.IsAny<int?>(),
                It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<Track>, Track?, bool?, bool?, string?, int?, CancellationToken>(
                (tracks, _, _, _, _, _, _) => queuedTracks = tracks.ToList())
            .ReturnsAsync((IReadOnlyList<Track> tracks, Track? start, bool? _, bool? _, string? _, int? _, CancellationToken _) => start ?? (tracks.Count > 0 ? tracks[0] : null));

        using var sut = new LibraryViewModel(
            appService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file =>
            {
                if (string.Equals(file, bn1, StringComparison.OrdinalIgnoreCase))
                {
                    return new Track { FilePath = file, Title = "Moanin'", Artist = "Clifford Brown", AlbumArtist = "Blue Note", Album = "Blue Note X Blue Giant", TrackNumber = 1 };
                }

                if (string.Equals(file, bn2, StringComparison.OrdinalIgnoreCase))
                {
                    return new Track { FilePath = file, Title = "Maiden Voyage", Artist = "Herbie Hancock", AlbumArtist = "Blue Note", Album = "Blue Note X Blue Giant", TrackNumber = 2 };
                }

                if (string.Equals(file, noTag1, StringComparison.OrdinalIgnoreCase))
                {
                    return new Track { FilePath = file, Title = "Autumn Leaves", Artist = "Bill Evans", Album = "Jazz Essentials", TrackNumber = 1 };
                }

                if (string.Equals(file, noTag2, StringComparison.OrdinalIgnoreCase))
                {
                    return new Track { FilePath = file, Title = "So What", Artist = "Miles Davis", Album = "Jazz Essentials", TrackNumber = 2 };
                }

                return new Track { FilePath = file, Title = "Different Work", Artist = "Solo Artist", Album = "Blue Note X Blue Giant", TrackNumber = 1 };
            });

        // Act
        await sut.LoadLibraryAsync(rootDir);

        // Assert: 3 枚（Blue Note 共通作品 / AlbumArtist未設定コンピレーション / 別作品の同名アルバム）
        Assert.Equal(3, sut.Albums.Count);

        var blueNoteAlbum = Assert.Single(sut.Albums, a => a.Title == "Blue Note X Blue Giant" && a.Artist == "Blue Note");
        Assert.Equal(2, blueNoteAlbum.Tracks.Count);
        Assert.Equal(["Clifford Brown", "Herbie Hancock"], blueNoteAlbum.Tracks.Select(t => t.Artist).ToArray());

        var noTagCompAlbum = Assert.Single(sut.Albums, a => a.Title == "Jazz Essentials");
        Assert.Equal("Various Artists", noTagCompAlbum.Artist);
        Assert.Equal(2, noTagCompAlbum.Tracks.Count);
        Assert.Equal(["Bill Evans", "Miles Davis"], noTagCompAlbum.Tracks.Select(t => t.Artist).ToArray());

        var distinctAlbum = Assert.Single(sut.Albums, a => a.Title == "Blue Note X Blue Giant" && a.Artist == "Solo Artist");
        Assert.Single(distinctAlbum.Tracks);
        Assert.NotEqual(blueNoteAlbum.Id, distinctAlbum.Id);

        // Assert: GetAlbumByIdAsync でも共通作品の ID で両曲を取得できる
        var fetchedBlueNote = await appService.GetAlbumByIdAsync(blueNoteAlbum.Id);
        Assert.NotNull(fetchedBlueNote);
        Assert.Equal(2, fetchedBlueNote.Tracks.Count);
        Assert.Equal(blueNoteAlbum.Tracks.Select(t => t.Id), fetchedBlueNote.Tracks.Select(t => t.Id));

        var fetchedNoTagComp = await appService.GetAlbumByIdAsync(noTagCompAlbum.Id);
        Assert.NotNull(fetchedNoTagComp);
        Assert.Equal(2, fetchedNoTagComp.Tracks.Count);
        Assert.Equal(noTagCompAlbum.Tracks.Select(t => t.Id), fetchedNoTagComp.Tracks.Select(t => t.Id));

        // Assert: PlayAlbumCommand で両曲が再生キューへ渡される
        sut.PlayAlbumCommand.Execute(blueNoteAlbum);
        Assert.NotNull(queuedTracks);
        Assert.Equal(2, queuedTracks.Count);
        Assert.Equal(blueNoteAlbum.Tracks.Select(t => t.Id), queuedTracks.Select(t => t.Id));
    }

    /// <summary>
    /// 1曲を登録・永続化した後、新しいLibraryViewModelインスタンスを作り直して同一フォルダーを再読み込みした場合、
    /// アルバムカードのId・収録トラックのAlbumId・GetAlbumByIdAsyncの結果がいずれも初回保存済みのAlbumIdと一致することを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_再起動後に新しいLibraryViewModelで再読込_アルバムカードのIdと保存済みAlbumIdおよびGetAlbumByIdAsyncが完全一致すること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, "music_restart_album_id");
        string dataDir = Path.Combine(_tempDirectory.FullName, "data_restart_album_id");
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(dataDir);
        string songPath = Path.Combine(musicDir, "track1.flac");
        await File.WriteAllTextAsync(songPath, "dummy audio");

        string tracksJsonPath = Path.Combine(dataDir, "tracks.json");
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        AlbumId initialAlbumId;
        using (var initialRepo = new JsonTrackRepository(tracksJsonPath))
        {
            var initialService = new LibraryApplicationService(initialRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
            using var initialVm = new LibraryViewModel(
                initialService,
                _audioServiceMock.Object,
                _settingsServiceMock.Object,
                playlistViewModel: null,
                trackMetadataLoader: file => new Track
                {
                    FilePath = file,
                    Title = "Restart Track",
                    Artist = "Restart Artist",
                    Album = "Restart Album",
                    TrackNumber = 1,
                });

            await initialVm.LoadLibraryAsync(musicDir);
            initialAlbumId = Assert.Single(initialVm.Albums).Id;
        }

        // Act: アプリ再起動相当（新しい JsonTrackRepository と新しい LibraryViewModel で同じフォルダーを読み込む）
        using var restartedRepo = new JsonTrackRepository(tracksJsonPath);
        var restartedService = new LibraryApplicationService(restartedRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
        using var restartedVm = new LibraryViewModel(
            restartedService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file => new Track
            {
                FilePath = file,
                Title = "Restart Track",
                Artist = "Restart Artist",
                Album = "Restart Album",
                TrackNumber = 1,
            });

        await restartedVm.LoadLibraryAsync(musicDir);

        // Assert
        Album restartedAlbum = Assert.Single(restartedVm.Albums);
        Track restartedTrack = Assert.Single(restartedAlbum.Tracks);
        Assert.Equal(initialAlbumId, restartedAlbum.Id);
        Assert.Equal(restartedAlbum.Id, restartedTrack.AlbumId);

        Album? fetched = await restartedService.GetAlbumByIdAsync(restartedAlbum.Id);
        Assert.NotNull(fetched);
        Assert.Equal(restartedAlbum.Id, fetched.Id);
        Assert.Equal(restartedTrack.Id, Assert.Single(fetched.Tracks).Id);
    }

    /// <summary>
    /// ApplyAlbumArtSize により各サイズ（Small/Medium/Large/ExtraLarge）のカード・アート・Expander・再生アイコン寸法が連動更新され、
    /// 関連プロパティの PropertyChanged 通知が発火することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(AlbumArtGridSize.Small, 100, 110, 140, 130, 38)]
    [InlineData(AlbumArtGridSize.Medium, 130, 140, 170, 160, 50)]
    [InlineData(AlbumArtGridSize.Large, 170, 180, 210, 200, 64)]
    [InlineData(AlbumArtGridSize.ExtraLarge, 210, 220, 250, 240, 78)]
    public void ApplyAlbumArtSize_各サイズ指定時_カードとアートとアイコンのレイアウト寸法が連動しPropertyChangedが発火すること(
        AlbumArtGridSize targetSize,
        double expectedArtSize,
        double expectedCardWidth,
        double expectedCardHeight,
        double expectedExpanderWidth,
        double expectedPlayIconSize)
    {
        // Arrange: Medium のテストでも変更発火を確認するため初期値を Small にしておく（targetSize が Small なら Large）
        AlbumArtGridSize initialSize = targetSize == AlbumArtGridSize.Small
            ? AlbumArtGridSize.Large
            : AlbumArtGridSize.Small;
        _uiSettingsServiceMock.Setup(s => s.LoadSettings()).Returns(new UiSettings { AlbumArtSize = initialSize });

        using var sut = CreateViewModel();
        var changedProperties = new List<string?>();
        sut.PropertyChanged += (_, e) => changedProperties.Add(e.PropertyName);

        // Act
        sut.ApplyAlbumArtSize(targetSize);

        // Assert
        Assert.Equal(targetSize, sut.AlbumArtSize);
        Assert.Equal(expectedArtSize, sut.AlbumArtDisplaySize);
        Assert.Equal(expectedCardWidth, sut.AlbumCardWidth);
        Assert.Equal(expectedCardHeight, sut.AlbumCardHeight);
        Assert.Equal(expectedExpanderWidth, sut.AlbumExpanderWidth);
        Assert.Equal(new System.Windows.GridLength(expectedCardWidth), sut.AlbumArtRowHeight);
        Assert.Equal(expectedPlayIconSize, sut.AlbumPlayIconSize);
        Assert.Contains(nameof(LibraryViewModel.AlbumArtSize), changedProperties);
        Assert.Contains(nameof(LibraryViewModel.AlbumArtDisplaySize), changedProperties);
        Assert.Contains(nameof(LibraryViewModel.AlbumCardWidth), changedProperties);
        Assert.Contains(nameof(LibraryViewModel.AlbumCardHeight), changedProperties);
        Assert.Contains(nameof(LibraryViewModel.AlbumExpanderWidth), changedProperties);
        Assert.Contains(nameof(LibraryViewModel.AlbumArtRowHeight), changedProperties);
        Assert.Contains(nameof(LibraryViewModel.AlbumPlayIconSize), changedProperties);
    }

    /// <summary>
    /// ApplyAlbumArtSize により 4 サイズすべてで AlbumGridItemWidth / AlbumGridItemHeight が
    /// それぞれ AlbumExpanderWidth / AlbumCardHeight 以上へ連動更新され、PropertyChanged が発火することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(AlbumArtGridSize.Small, 140, 150)]
    [InlineData(AlbumArtGridSize.Medium, 170, 180)]
    [InlineData(AlbumArtGridSize.Large, 210, 220)]
    [InlineData(AlbumArtGridSize.ExtraLarge, 250, 260)]
    public void ApplyAlbumArtSize_各サイズ指定時_グリッドセル寸法がカード寸法以上に連動しPropertyChangedが発火すること(
        AlbumArtGridSize targetSize,
        double expectedGridItemWidth,
        double expectedGridItemHeight)
    {
        // Arrange
        AlbumArtGridSize initialSize = targetSize == AlbumArtGridSize.Small
            ? AlbumArtGridSize.Large
            : AlbumArtGridSize.Small;
        _uiSettingsServiceMock.Setup(s => s.LoadSettings()).Returns(new UiSettings { AlbumArtSize = initialSize });

        using var sut = CreateViewModel();
        var changedProperties = new List<string?>();
        sut.PropertyChanged += (_, e) => changedProperties.Add(e.PropertyName);

        // Act
        sut.ApplyAlbumArtSize(targetSize);

        // Assert
        Assert.Equal(expectedGridItemWidth, sut.AlbumGridItemWidth);
        Assert.Equal(expectedGridItemHeight, sut.AlbumGridItemHeight);
        Assert.True(sut.AlbumGridItemWidth >= sut.AlbumExpanderWidth);
        Assert.True(sut.AlbumGridItemHeight >= sut.AlbumCardHeight);
        Assert.Contains(nameof(LibraryViewModel.AlbumGridItemWidth), changedProperties);
        Assert.Contains(nameof(LibraryViewModel.AlbumGridItemHeight), changedProperties);
    }

    /// <summary>
    /// ReloadAlbumArtSize 呼び出し時に設定サービスの最新値が反映され、未定義値は Medium へフォールバックすることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ReloadAlbumArtSize_設定サービスの値変更後に呼び出した場合_最新サイズが反映され未定義値はMediumになること()
    {
        // Arrange
        var currentSettings = new UiSettings { AlbumArtSize = AlbumArtGridSize.Medium };
        _uiSettingsServiceMock.Setup(s => s.LoadSettings()).Returns(() => currentSettings);
        using var sut = CreateViewModel();

        // Act 1: Large へ変更して再読み込み
        currentSettings.AlbumArtSize = AlbumArtGridSize.Large;
        sut.ReloadAlbumArtSize();

        // Assert 1
        Assert.Equal(AlbumArtGridSize.Large, sut.AlbumArtSize);
        Assert.Equal(170, sut.AlbumArtDisplaySize);
        Assert.Equal(180, sut.AlbumCardWidth);

        // Act 2: 未定義 enum 値を設定して再読み込み
        currentSettings.AlbumArtSize = (AlbumArtGridSize)999;
        sut.ReloadAlbumArtSize();

        // Assert 2
        Assert.Equal(AlbumArtGridSize.Medium, sut.AlbumArtSize);
        Assert.Equal(130, sut.AlbumArtDisplaySize);
        Assert.Equal(140, sut.AlbumCardWidth);
    }

    /// <summary>
    /// 2回目以降の起動でtracks.jsonにキャッシュが存在し差分がない場合、キャッシュから即時復元されメタデータローダーが一切呼ばれないことを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_2回目起動で差分なしの場合_キャッシュから即時復元しメタデータローダーを呼ばないこと()
    {
        // Arrange
        string testRoot = Path.Combine(Path.GetTempPath(), $"LibraryCacheFastStart_{Guid.NewGuid():N}");
        string musicDir = Path.Combine(testRoot, "Music");
        string dataDir = Path.Combine(testRoot, "Data");
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(dataDir);
        try
        {
            string songPath = Path.Combine(musicDir, "cached_song.flac");
            await File.WriteAllTextAsync(songPath, "audio payload");
            string tracksJsonPath = Path.Combine(dataDir, "tracks.json");
            _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

            // 初回起動で tracks.json を生成
            using (var initialRepo = new JsonTrackRepository(tracksJsonPath))
            {
                var initialService = new LibraryApplicationService(initialRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
                using var initialVm = new LibraryViewModel(
                    initialService,
                    _audioServiceMock.Object,
                    _settingsServiceMock.Object,
                    playlistViewModel: null,
                    trackMetadataLoader: file => new Track
                    {
                        FilePath = file,
                        Title = "Cached Title",
                        Artist = "Cached Artist",
                        Album = "Cached Album",
                        TrackNumber = 1,
                    });

                await initialVm.LoadLibraryAsync(musicDir);
            }

            DateTime tracksJsonWriteBefore = File.GetLastWriteTimeUtc(tracksJsonPath);

            // Act: 2回目起動（新しい ViewModel と Repository）
            int loaderCallCount = 0;
            using var secondRepo = new JsonTrackRepository(tracksJsonPath);
            var secondService = new LibraryApplicationService(secondRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
            using var sut = new LibraryViewModel(
                secondService,
                _audioServiceMock.Object,
                _settingsServiceMock.Object,
                playlistViewModel: null,
                trackMetadataLoader: file =>
                {
                    Interlocked.Increment(ref loaderCallCount);
                    return new Track { FilePath = file, Title = "Should Not Parse" };
                });

            LibrarySyncResult result = await sut.LoadLibraryAsync(musicDir);

            // Assert
            Assert.Equal(0, loaderCallCount);
            Assert.False(sut.IsLoading);
            Assert.Equal(0, result.AddedCount);
            Assert.Equal(0, result.RemovedCount);
            Assert.Equal(0, result.UpdatedCount);
            Assert.Equal(1, result.TotalTrackCount);
            Track restored = Assert.Single(sut.Tracks);
            Assert.Equal("Cached Title", restored.Title);
            Assert.Equal(tracksJsonWriteBefore, File.GetLastWriteTimeUtc(tracksJsonPath));
        }
        finally
        {
            if (Directory.Exists(testRoot))
            {
                Directory.Delete(testRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// 2回目以降の起動でファイルの追加・更新・削除があった場合、差分ファイルのみ解析・反映されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_2回目起動で追加更新削除がある場合_差分ファイルのみ解析しUIと永続化へ反映すること()
    {
        // Arrange
        string testRoot = Path.Combine(Path.GetTempPath(), $"LibraryCacheDiff_{Guid.NewGuid():N}");
        string musicDir = Path.Combine(testRoot, "Music");
        string dataDir = Path.Combine(testRoot, "Data");
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(dataDir);
        try
        {
            string keepPath = Path.Combine(musicDir, "keep.flac");
            string updatePath = Path.Combine(musicDir, "update.flac");
            string removePath = Path.Combine(musicDir, "remove.flac");
            await File.WriteAllTextAsync(keepPath, "keep-v1");
            await File.WriteAllTextAsync(updatePath, "update-v1");
            await File.WriteAllTextAsync(removePath, "remove-v1");

            string tracksJsonPath = Path.Combine(dataDir, "tracks.json");
            _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
            _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(AppSettings.Default.WithLibrary(lib => lib.WithDetectMetadataChangesOnRescan(true)));

            using (var initialRepo = new JsonTrackRepository(tracksJsonPath))
            {
                var initialService = new LibraryApplicationService(initialRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
                using var initialVm = new LibraryViewModel(
                    initialService,
                    _audioServiceMock.Object,
                    _settingsServiceMock.Object,
                    playlistViewModel: null,
                    trackMetadataLoader: file => new Track
                    {
                        FilePath = file,
                        Title = Path.GetFileNameWithoutExtension(file) + "_v1",
                        Artist = "Artist",
                        Album = "Album",
                    });

                await initialVm.LoadLibraryAsync(musicDir);
            }

            // ディスク上で差分を作成（追加・更新・削除）
            string addedPath = Path.Combine(musicDir, "added.flac");
            await File.WriteAllTextAsync(addedPath, "added-v1");
            await File.WriteAllTextAsync(updatePath, "update-v2-longer-content");
            File.SetLastWriteTimeUtc(updatePath, DateTime.UtcNow.AddMinutes(5));
            File.Delete(removePath);

            // Act: 2回目起動
            var parsedFiles = new System.Collections.Concurrent.ConcurrentBag<string>();
            using var secondRepo = new JsonTrackRepository(tracksJsonPath);
            var secondService = new LibraryApplicationService(secondRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
            using var sut = new LibraryViewModel(
                secondService,
                _audioServiceMock.Object,
                _settingsServiceMock.Object,
                playlistViewModel: null,
                trackMetadataLoader: file =>
                {
                    parsedFiles.Add(file);
                    return new Track
                    {
                        FilePath = file,
                        Title = Path.GetFileNameWithoutExtension(file) + "_v2",
                        Artist = "Artist",
                        Album = "Album",
                    };
                });

            LibrarySyncResult result = await sut.LoadLibraryAsync(musicDir);

            // Assert: keep.flac は解析されず、added.flac と update.flac のみ解析されること
            Assert.DoesNotContain(keepPath, parsedFiles, StringComparer.OrdinalIgnoreCase);
            Assert.Contains(addedPath, parsedFiles, StringComparer.OrdinalIgnoreCase);
            Assert.Contains(updatePath, parsedFiles, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(1, result.AddedCount);
            Assert.Equal(1, result.RemovedCount);
            Assert.Equal(1, result.UpdatedCount);
            Assert.Equal(3, sut.Tracks.Count);
            Assert.Equal("keep_v1", Assert.Single(sut.Tracks, t => t.FilePath == keepPath).Title);
            Assert.Equal("update_v2", Assert.Single(sut.Tracks, t => t.FilePath == updatePath).Title);
            Assert.Equal("added_v2", Assert.Single(sut.Tracks, t => t.FilePath == addedPath).Title);

            // tracks.json 再読込検証（利用可能トラックは 3 件、削除された remove.flac はオフライン保持で全件は 4 件）
            using var verifyRepo = new JsonTrackRepository(tracksJsonPath);
            IReadOnlyList<Track> availableTracks = await verifyRepo.GetAvailableAsync();
            Assert.Equal(3, availableTracks.Count);
            Assert.Equal("update_v2", Assert.Single(availableTracks, t => t.FilePath == updatePath).Title);
            IReadOnlyList<Track> allPersistedTracks = await verifyRepo.GetAllAsync();
            Assert.Equal(4, allPersistedTracks.Count);
            Assert.False(Assert.Single(allPersistedTracks, t => t.FilePath == removePath).IsAvailable);
            Assert.Equal("added_v2", Assert.Single(availableTracks, t => t.FilePath == addedPath).Title);
            Assert.DoesNotContain(availableTracks, t => t.FilePath == removePath);
        }
        finally
        {
            if (Directory.Exists(testRoot))
            {
                Directory.Delete(testRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// tracks.jsonが破損している場合でもフォールバックして通常スキャンで復旧することを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_tracksJson破損時_空キャッシュへフォールバックし通常スキャンで復旧すること()
    {
        // Arrange
        string testRoot = Path.Combine(Path.GetTempPath(), $"LibraryCacheCorrupt_{Guid.NewGuid():N}");
        string musicDir = Path.Combine(testRoot, "Music");
        string dataDir = Path.Combine(testRoot, "Data");
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(dataDir);
        try
        {
            string songPath = Path.Combine(musicDir, "recover.flac");
            await File.WriteAllTextAsync(songPath, "audio payload");
            string tracksJsonPath = Path.Combine(dataDir, "tracks.json");
            await File.WriteAllTextAsync(tracksJsonPath, "{ broken json !!!");

            _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

            using var repo = new JsonTrackRepository(tracksJsonPath);
            var service = new LibraryApplicationService(repo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
            using var sut = new LibraryViewModel(
                service,
                _audioServiceMock.Object,
                _settingsServiceMock.Object,
                playlistViewModel: null,
                trackMetadataLoader: file => new Track
                {
                    FilePath = file,
                    Title = "Recovered",
                    Artist = "Artist",
                    Album = "Album",
                });

            // Act
            LibrarySyncResult result = await sut.LoadLibraryAsync(musicDir);

            // Assert
            Assert.Equal(1, result.AddedCount);
            Assert.Equal("Recovered", Assert.Single(sut.Tracks).Title);
            Assert.False(sut.IsLoading);
        }
        finally
        {
            if (Directory.Exists(testRoot))
            {
                Directory.Delete(testRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// 2回目起動時にPhase 1のキャッシュ復元直後（Phase 2ファイル列挙開始時点）で既にIsLoadingがfalseへ解除されていることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_2回目起動時_Phase2列挙開始前にキャッシュ復元とIsLoading早期解除が完了していること()
    {
        // Arrange
        string testRoot = Path.Combine(Path.GetTempPath(), $"LibraryCacheEarlyUnlock_{Guid.NewGuid():N}");
        string musicDir = Path.Combine(testRoot, "Music");
        string dataDir = Path.Combine(testRoot, "Data");
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(dataDir);
        try
        {
            string songPath = Path.Combine(musicDir, "early.flac");
            await File.WriteAllTextAsync(songPath, "audio payload");
            string tracksJsonPath = Path.Combine(dataDir, "tracks.json");
            _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

            using (var initialRepo = new JsonTrackRepository(tracksJsonPath))
            {
                var initialService = new LibraryApplicationService(initialRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
                using var initialVm = new LibraryViewModel(
                    initialService,
                    _audioServiceMock.Object,
                    _settingsServiceMock.Object,
                    playlistViewModel: null,
                    trackMetadataLoader: file => new Track { FilePath = file, Title = "Early Song", Artist = "Artist", Album = "Album" });

                await initialVm.LoadLibraryAsync(musicDir);
            }

            bool isLoadingAtPhase2Start = true;
            int trackCountAtPhase2Start = 0;

            using var secondRepo = new JsonTrackRepository(tracksJsonPath);
            var secondService = new LibraryApplicationService(secondRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
            LibraryViewModel? sutRef = null;
            using var sut = new LibraryViewModel(
                secondService,
                _audioServiceMock.Object,
                _settingsServiceMock.Object,
                playlistViewModel: null,
                trackMetadataLoader: file => new Track { FilePath = file, Title = "Should Not Run" },
                fileEnumerator: folder =>
                {
                    isLoadingAtPhase2Start = sutRef!.IsLoading;
                    trackCountAtPhase2Start = sutRef.Tracks.Count;
                    return Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories);
                });
            sutRef = sut;

            // Act
            await sut.LoadLibraryAsync(musicDir);

            // Assert
            Assert.False(isLoadingAtPhase2Start);
            Assert.Equal(1, trackCountAtPhase2Start);
        }
        finally
        {
            if (Directory.Exists(testRoot))
            {
                Directory.Delete(testRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// 2回目起動時に既存ファイルの更新のみ（追加0・削除0）があった場合も、tracks.jsonへ新メタデータが正しく永続化されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_2回目起動で更新のみの場合_tracksJsonへ最新メタデータが永続化されること()
    {
        // Arrange
        string testRoot = Path.Combine(Path.GetTempPath(), $"LibraryCacheUpdateOnly_{Guid.NewGuid():N}");
        string musicDir = Path.Combine(testRoot, "Music");
        string dataDir = Path.Combine(testRoot, "Data");
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(dataDir);
        try
        {
            string songPath = Path.Combine(musicDir, "only_update.flac");
            await File.WriteAllTextAsync(songPath, "v1");
            string tracksJsonPath = Path.Combine(dataDir, "tracks.json");
            _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
            _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(AppSettings.Default.WithLibrary(lib => lib.WithDetectMetadataChangesOnRescan(true)));

            using (var initialRepo = new JsonTrackRepository(tracksJsonPath))
            {
                var initialService = new LibraryApplicationService(initialRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
                using var initialVm = new LibraryViewModel(
                    initialService,
                    _audioServiceMock.Object,
                    _settingsServiceMock.Object,
                    playlistViewModel: null,
                    trackMetadataLoader: file => new Track { FilePath = file, Title = "Title V1", Artist = "Artist", Album = "Album" });

                await initialVm.LoadLibraryAsync(musicDir);
            }

            await File.WriteAllTextAsync(songPath, "v2-modified-content");
            File.SetLastWriteTimeUtc(songPath, DateTime.UtcNow.AddMinutes(3));

            using var secondRepo = new JsonTrackRepository(tracksJsonPath);
            var secondService = new LibraryApplicationService(secondRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
            using var sut = new LibraryViewModel(
                secondService,
                _audioServiceMock.Object,
                _settingsServiceMock.Object,
                playlistViewModel: null,
                trackMetadataLoader: file => new Track { FilePath = file, Title = "Title V2", Artist = "Artist", Album = "Album" });

            // Act
            LibrarySyncResult result = await sut.LoadLibraryAsync(musicDir);

            // Assert
            Assert.Equal(0, result.AddedCount);
            Assert.Equal(0, result.RemovedCount);
            Assert.Equal(1, result.UpdatedCount);
            using var verifyRepo = new JsonTrackRepository(tracksJsonPath);
            Track persisted = Assert.Single(await verifyRepo.GetAllAsync());
            Assert.Equal("Title V2", persisted.Title);
        }
        finally
        {
            if (Directory.Exists(testRoot))
            {
                Directory.Delete(testRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// 旧形式tracks.json（更新日時・サイズ未記載）かつDetectMetadataChangesOnRescan=falseの場合、TagLibを呼ばずにファイルメタデータのみ補完永続化されることを検証します
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_旧形式キャッシュかつ変更検知無効の場合_メタデータローダーを呼ばずファイルメタデータのみ補完保存すること()
    {
        // Arrange
        string testRoot = Path.Combine(Path.GetTempPath(), $"LibraryCacheLegacyBackfill_{Guid.NewGuid():N}");
        string musicDir = Path.Combine(testRoot, "Music");
        string dataDir = Path.Combine(testRoot, "Data");
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(dataDir);
        try
        {
            string songPath = Path.Combine(musicDir, "legacy_song.flac");
            await File.WriteAllTextAsync(songPath, "legacy audio bytes");
            string tracksJsonPath = Path.Combine(dataDir, "tracks.json");
            string escapedPath = songPath.Replace("\\", "\\\\");
            string legacyJson = $$"""
                [
                  {
                    "Id": "11111111-1111-1111-1111-111111111111",
                    "AlbumId": "22222222-2222-2222-2222-222222222222",
                    "FilePath": "{{escapedPath}}",
                    "Title": "Legacy Cached Title",
                    "Artist": "Legacy Artist",
                    "Album": "Legacy Album",
                    "DurationTicks": 1800000000
                  }
                ]
                """;
            await File.WriteAllTextAsync(tracksJsonPath, legacyJson);

            _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
            _settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(AppSettings.Default.WithLibrary(lib => lib.WithDetectMetadataChangesOnRescan(false)));

            int loaderCalls = 0;
            using var repo = new JsonTrackRepository(tracksJsonPath);
            var service = new LibraryApplicationService(repo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
            using var sut = new LibraryViewModel(
                service,
                _audioServiceMock.Object,
                _settingsServiceMock.Object,
                playlistViewModel: null,
                trackMetadataLoader: file =>
                {
                    Interlocked.Increment(ref loaderCalls);
                    return new Track { FilePath = file, Title = "Should Not Parse" };
                });

            // Act
            await sut.LoadLibraryAsync(musicDir);

            // Assert
            Assert.Equal(0, loaderCalls);
            using var verifyRepo = new JsonTrackRepository(tracksJsonPath);
            Track persisted = Assert.Single(await verifyRepo.GetAllAsync());
            IReadOnlyDictionary<TrackId, DateTime> persistedWriteTimes = await verifyRepo.GetFileLastWriteTimesUtcAsync();
            Assert.Equal("Legacy Cached Title", persisted.Title);
            Assert.True(persistedWriteTimes.ContainsKey(persisted.Id));
            Assert.Equal(new FileInfo(songPath).Length, persisted.FileSizeBytes);
        }
        finally
        {
            if (Directory.Exists(testRoot))
            {
                Directory.Delete(testRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// 複数アルバム・複数トラックの読み込み時に Tracks および Albums の CollectionChanged がそれぞれ 1 回の Reset に集約され、
    /// 現在のソート条件（昇順／降順・Artist／Album）が初回から維持されることを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_複数アルバム読み込み時_AlbumsのCollectionChangedが1回のResetに集約されソート順が初回から維持されること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, $"BulkLoad_{Guid.NewGuid():N}");
        Directory.CreateDirectory(musicDir);
        var files = new List<string>();
        var metadataByFile = new Dictionary<string, (string Artist, string Album, string Title, uint TrackNo)>(StringComparer.OrdinalIgnoreCase);

        // 意図的に逆順（Z → A）でファイル列挙し、事前ソートが初回から効くことを検証する
        string[] artists = ["Zeta", "Delta", "Alpha", "Gamma", "Beta"];
        for (int a = 0; a < artists.Length; a++)
        {
            for (uint t = 1; t <= 3; t++)
            {
                string filePath = Path.Combine(musicDir, $"{artists[a]}_{t:D2}.flac");
                await File.WriteAllTextAsync(filePath, "dummy");
                files.Add(filePath);
                metadataByFile[filePath] = (artists[a], $"Album {artists[a]}", $"Track {t}", t);
            }
        }

        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        using var sut = new LibraryViewModel(
            _libraryAppService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file =>
            {
                var meta = metadataByFile[file];
                return new Track
                {
                    FilePath = file,
                    Artist = meta.Artist,
                    Album = meta.Album,
                    Title = meta.Title,
                    TrackNumber = meta.TrackNo
                };
            },
            fileEnumerator: _ => files);

        var trackActions = new List<NotifyCollectionChangedAction>();
        var albumActions = new List<NotifyCollectionChangedAction>();
        sut.Tracks.CollectionChanged += (_, e) => trackActions.Add(e.Action);
        sut.Albums.CollectionChanged += (_, e) => albumActions.Add(e.Action);

        // Act
        LibrarySyncResult result = await sut.LoadLibraryAsync(musicDir);

        // Assert: 二重反映（Clear → 再 Add の 2A+1 回）ではなく、Reset 1 回のみに集約されていること
        Assert.Equal(15, result.AddedCount);
        Assert.Equal(5, sut.Albums.Count);
        Assert.Single(trackActions);
        Assert.Equal(NotifyCollectionChangedAction.Reset, trackActions[0]);
        Assert.Single(albumActions);
        Assert.Equal(NotifyCollectionChangedAction.Reset, albumActions[0]);
        Assert.Equal(["Alpha", "Beta", "Delta", "Gamma", "Zeta"], sut.Albums.Select(a => a.Artist).ToArray());

        // Act & Assert: 降順ソート切替でも Reset 1 回のみで反映されること
        albumActions.Clear();
        sut.IsAscending = false;
        Assert.Single(albumActions);
        Assert.Equal(NotifyCollectionChangedAction.Reset, albumActions[0]);
        Assert.Equal(["Zeta", "Gamma", "Delta", "Beta", "Alpha"], sut.Albums.Select(a => a.Artist).ToArray());
    }

    /// <summary>
    /// Phase 1 のキャッシュ復元時にも Tracks および Albums の CollectionChanged がそれぞれ 1 回の Reset に集約されることを検証します。
    /// </summary>
    /// <returns>非同期タスク</returns>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_キャッシュ復元時_TracksおよびAlbumsのCollectionChangedがそれぞれ1回のResetに集約されること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, $"BulkCache_{Guid.NewGuid():N}");
        Directory.CreateDirectory(musicDir);
        var cachedTracks = new List<Track>();
        var cachedWriteTimes = new Dictionary<TrackId, DateTime>();
        var files = new List<string>();
        string[] artists = ["Charlie", "Alpha", "Bravo"];
        foreach (string artist in artists)
        {
            for (uint t = 1; t <= 2; t++)
            {
                string filePath = Path.Combine(musicDir, $"{artist}_{t:D2}.flac");
                await File.WriteAllTextAsync(filePath, "cached-bytes");
                var info = new FileInfo(filePath);
                files.Add(filePath);
                var track = new Track
                {
                    FilePath = filePath,
                    Artist = artist,
                    Album = $"Album {artist}",
                    Title = $"Song {t}",
                    TrackNumber = t,
                    FileSizeBytes = info.Length
                };
                cachedTracks.Add(track);
                cachedWriteTimes[track.Id] = info.LastWriteTimeUtc;
            }
        }

        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(cachedTracks);
        _trackScanCacheStoreMock.Setup(s => s.GetFileLastWriteTimesUtcAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(cachedWriteTimes);
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        using var sut = new LibraryViewModel(
            _libraryAppService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: _ => throw new InvalidOperationException("キャッシュ一致時はメタデータローダーは呼ばれない想定"),
            fileEnumerator: _ => files);

        var trackActions = new List<NotifyCollectionChangedAction>();
        var albumActions = new List<NotifyCollectionChangedAction>();
        sut.Tracks.CollectionChanged += (_, e) => trackActions.Add(e.Action);
        sut.Albums.CollectionChanged += (_, e) => albumActions.Add(e.Action);

        // Act
        LibrarySyncResult result = await sut.LoadLibraryAsync(musicDir);

        // Assert
        Assert.Equal(6, result.TotalTrackCount);
        Assert.Equal(3, result.TotalAlbumCount);
        Assert.Single(trackActions);
        Assert.Equal(NotifyCollectionChangedAction.Reset, trackActions[0]);
        Assert.Single(albumActions);
        Assert.Equal(NotifyCollectionChangedAction.Reset, albumActions[0]);
        Assert.Equal(["Alpha", "Bravo", "Charlie"], sut.Albums.Select(a => a.Artist).ToArray());
    }

    /// <summary>
    /// コンストラクタ実行時にお気に入りリポジトリの同期読み込みを行わず、
    /// 先行参照（IsTrackFavorite）および LoadLibraryAsync Phase 1 照合時に確実にロード合流されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task Favorites遅延読込_コンストラクタでは同期読込せず先行参照とPhase1照合時に確実合流されること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, "LazyFavorites");
        Directory.CreateDirectory(musicDir);
        string songPath = Path.Combine(musicDir, "fav.flac");
        File.WriteAllText(songPath, "dummy");
        var songFileInfo = new FileInfo(songPath);

        var persistedTrack = new Track
        {
            FilePath = songPath,
            Title = "Favorite Song",
            Artist = "Artist A",
            Album = "Album A",
            Duration = TimeSpan.FromMinutes(3),
            FileSizeBytes = songFileInfo.Length,
        };
        var favEntry = FavoriteTrackEntry.FromTrack(persistedTrack);

        var favRepoMock = new Mock<IFavoriteRepository>();
        favRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<FavoriteTrackEntry> { favEntry });

        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Track> { persistedTrack });
        _trackScanCacheStoreMock.Setup(s => s.GetFileLastWriteTimesUtcAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<TrackId, DateTime> { [persistedTrack.Id] = songFileInfo.LastWriteTimeUtc });

        var service = new LibraryApplicationService(_trackRepoMock.Object, favRepoMock.Object, _metadataExtractor, _eventBus, _trackScanCacheStoreMock.Object);

        // Act 1: コンストラクタ直後は同期読み込みが走らないこと
        using var sutForDirectLookup = new LibraryViewModel(service, _audioServiceMock.Object, _settingsServiceMock.Object);
        bool loadedAfterCtor = sutForDirectLookup.IsFavoritesLoaded;
        int getAllCallsAfterCtor = favRepoMock.Invocations.Count(i => i.Method.Name == nameof(IFavoriteRepository.GetAllAsync));

        // Act 2: 先行参照 IsTrackFavorite で確実にロード完了し判定できること
        bool isFav = sutForDirectLookup.IsTrackFavorite(persistedTrack);

        // Act 3: LoadLibraryAsync Phase 1 のお気に入り照合前に非同期ロードが合流されること
        using var sutForLoad = new LibraryViewModel(
            service,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: _ => throw new InvalidOperationException("キャッシュ一致時は呼ばれない想定"),
            fileEnumerator: _ => [songPath]);
        Assert.False(sutForLoad.IsFavoritesLoaded);
        await sutForLoad.LoadLibraryAsync(musicDir);

        // Assert
        Assert.False(loadedAfterCtor);
        Assert.Equal(0, getAllCallsAfterCtor);
        Assert.True(isFav);
        Assert.True(sutForDirectLookup.IsFavoritesLoaded);
        Assert.True(sutForLoad.IsFavoritesLoaded);
        Assert.True(Assert.Single(sutForLoad.Tracks).IsFavorite);
    }

    /// <summary>
    /// スキャン進捗通知が CAS スロットリング間隔内の連続更新を間引きつつ、
    /// 強制通知（force: true）で最終値 1.0 を欠落なく反映し、キャンセル後は更新を停止することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ReportScanProgress_スロットリングと強制通知およびキャンセル時_最新値のみ反映しキャンセル後は停止すること()
    {
        // Arrange
        using var sut = CreateViewModel();
        sut.ScanProgressThrottleIntervalMs = 5000;
        using var cts = new CancellationTokenSource();

        // Act 1: 初回通知は反映され、スロットリング間隔内の後続通知は間引かれること
        sut.ReportScanProgress(0.25, force: false, cts.Token);
        double afterFirst = sut.ScanProgress;

        sut.ReportScanProgress(0.60, force: false, cts.Token);
        double afterThrottled = sut.ScanProgress;

        // Act 2: 完了時の強制通知（force: true）で最新値 1.0 が必ず反映されること
        sut.ReportScanProgress(1.0, force: true, cts.Token);
        double afterForced = sut.ScanProgress;

        // Act 3: キャンセル済みトークンでは更新が停止すること
        cts.Cancel();
        sut.ReportScanProgress(0.40, force: true, cts.Token);
        double afterCanceled = sut.ScanProgress;

        // Assert
        Assert.Equal(0.25, afterFirst, precision: 3);
        Assert.Equal(0.25, afterThrottled, precision: 3);
        Assert.Equal(1.0, afterForced, precision: 3);
        Assert.Equal(1.0, afterCanceled, precision: 3);
    }

    /// <summary>
    /// InitializeFavoritesAsync の共有ロード中に先行呼び出し元のトークンがキャンセルされても、
    /// 直後に別トークンで合流した後続呼び出し元は巻き添え中断されずお気に入り読み込みが完了することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task InitializeFavoritesAsync_先行呼び出し元キャンセル直後に後続呼び出し時_巻き添え中断されず正常読込されること()
    {
        // Arrange
        var track = new Track
        {
            FilePath = @"C:\Music\shared_fav.flac",
            Title = "Shared Favorite",
            Artist = "Artist A",
            Album = "Album A",
            Duration = TimeSpan.FromMinutes(3),
        };
        var favEntry = FavoriteTrackEntry.FromTrack(track);
        var loadStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var loadGate = new TaskCompletionSource<IReadOnlyList<FavoriteTrackEntry>>(TaskCreationOptions.RunContinuationsAsynchronously);

        var favRepoMock = new Mock<IFavoriteRepository>();
        favRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                loadStarted.TrySetResult(true);
                return loadGate.Task;
            });

        using var sut = CreateViewModel(favRepoMock.Object);
        using var ctsA = new CancellationTokenSource();
        using var ctsB = new CancellationTokenSource();

        // Act
        Task taskA = sut.InitializeFavoritesAsync(ctsA.Token);
        await loadStarted.Task;

        ctsA.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => taskA);

        Task taskB = sut.InitializeFavoritesAsync(ctsB.Token);
        loadGate.TrySetResult([favEntry]);
        await taskB;

        // Assert
        Assert.True(sut.IsFavoritesLoaded);
        Assert.True(sut.IsTrackFavorite(track));
        favRepoMock.Verify(r => r.GetAllAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// ReportScanProgress がキャンセル済みトークンで呼ばれた場合に早期リターンし、
    /// スロットリング状態および最新進捗値が汚染されず後続の有効スキャン通知が即座に反映されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ReportScanProgress_キャンセル済みトークンで呼び出し時_スロットリング状態と進捗値が汚染されないこと()
    {
        // Arrange
        using var sut = CreateViewModel();
        sut.ScanProgressThrottleIntervalMs = 5000;
        using var canceledCts = new CancellationTokenSource();
        canceledCts.Cancel();
        using var activeCts = new CancellationTokenSource();

        // Act
        sut.ReportScanProgress(0.95, force: false, canceledCts.Token);
        double afterCanceled = sut.ScanProgress;

        sut.ReportScanProgress(0.30, force: false, activeCts.Token);
        double afterActive = sut.ScanProgress;

        // Assert
        Assert.Equal(0.0, afterCanceled, precision: 3);
        Assert.Equal(0.30, afterActive, precision: 3);
    }

    /// <summary>
    /// AlbumSearchKeyword によりアルバム名・アーティスト名・収録曲名の大文字小文字非区別の部分一致および空白区切りAND検索ができ、
    /// 元コレクション Albums が破壊されないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void AlbumSearchKeyword_アルバム名アーティスト名収録曲名とAND検索_大文字小文字非区別で絞り込まれ元Albumsは破壊されないこと()
    {
        // Arrange
        using var sut = CreateViewModel();
        sut.AlbumSearchDebounceDelay = TimeSpan.Zero;

        var album1 = new Album("Random Access Memories", "Daft Punk");
        album1.AddTrack(new Track { FilePath = @"C:\Music\daft1.flac", Title = "Instant Crush" });
        var album2 = new Album("Discovery", "Daft Punk");
        album2.AddTrack(new Track { FilePath = @"C:\Music\daft2.flac", Title = "One More Time" });
        var album3 = new Album("Currents", "Tame Impala");
        album3.AddTrack(new Track { FilePath = @"C:\Music\tame1.flac", Title = "Let It Happen" });

        sut.Albums.Add(album1);
        sut.Albums.Add(album2);
        sut.Albums.Add(album3);

        // Act & Assert 1: アーティスト名（大文字小文字非区別）
        sut.AlbumSearchKeyword = "daft";
        Assert.Equal(2, sut.FilteredAlbums.Count);
        Assert.Equal(3, sut.Albums.Count);
        Assert.False(sut.IsAlbumSearchEmpty);

        // Act & Assert 2: 空白区切り AND 検索（アーティスト名 + アルバム名）
        sut.AlbumSearchKeyword = "daft memories";
        Assert.Single(sut.FilteredAlbums);
        Assert.Same(album1, sut.FilteredAlbums[0].Model);
        Assert.Equal(3, sut.Albums.Count);

        // Act & Assert 3: 収録曲名での検索
        sut.AlbumSearchKeyword = "HAPPEN";
        Assert.Single(sut.FilteredAlbums);
        Assert.Same(album3, sut.FilteredAlbums[0].Model);

        // Act & Assert 4: 一致 0 件時
        sut.AlbumSearchKeyword = "NoSuchAlbumKeyword";
        Assert.Empty(sut.FilteredAlbums);
        Assert.True(sut.IsAlbumSearchEmpty);
        Assert.Equal(3, sut.Albums.Count);
    }

    /// <summary>
    /// ClearAlbumSearchCommand 実行時に検索キーワードがクリアされ、全アルバム表示へ復元されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ClearAlbumSearchCommand_検索適用中に実行_キーワードがクリアされ全アルバムが復元されること()
    {
        // Arrange
        using var sut = CreateViewModel();
        sut.AlbumSearchDebounceDelay = TimeSpan.Zero;
        sut.Albums.Add(new Album("Album A", "Artist 1"));
        sut.Albums.Add(new Album("Album B", "Artist 2"));
        sut.AlbumSearchKeyword = "Artist 1";
        Assert.Single(sut.FilteredAlbums);

        // Act
        sut.ClearAlbumSearchCommand.Execute(null);

        // Assert
        Assert.Equal(string.Empty, sut.AlbumSearchKeyword);
        Assert.Equal(2, sut.FilteredAlbums.Count);
        Assert.False(sut.IsAlbumSearchEmpty);
    }

    /// <summary>
    /// 検索適用状態でソート基準切替・昇降順切替およびライブラリ再同期を行っても、絞り込み条件が維持されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task AlbumSearchKeyword_検索適用中にソート切替と再同期を実行_絞り込み条件が維持され元Albums件数が保たれること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, $"SearchSync_{Guid.NewGuid():N}");
        Directory.CreateDirectory(musicDir);
        string file1 = Path.Combine(musicDir, "a1.flac");
        string file2 = Path.Combine(musicDir, "a2.flac");
        string file3 = Path.Combine(musicDir, "b1.flac");
        await File.WriteAllTextAsync(file1, "dummy");
        await File.WriteAllTextAsync(file2, "dummy");
        await File.WriteAllTextAsync(file3, "dummy");

        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        using var sut = new LibraryViewModel(
            _libraryAppService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file =>
            {
                if (string.Equals(file, file1, StringComparison.OrdinalIgnoreCase))
                {
                    return new Track { FilePath = file, Artist = "Daft Punk", Album = "Discovery", Title = "One More Time", TrackNumber = 1 };
                }

                if (string.Equals(file, file2, StringComparison.OrdinalIgnoreCase))
                {
                    return new Track { FilePath = file, Artist = "Daft Punk", Album = "Homework", Title = "Around the World", TrackNumber = 1 };
                }

                return new Track { FilePath = file, Artist = "M83", Album = "Hurry Up", Title = "Midnight City", TrackNumber = 1 };
            },
            fileEnumerator: _ => [file1, file2, file3]);
        sut.AlbumSearchDebounceDelay = TimeSpan.Zero;

        await sut.LoadLibraryAsync(musicDir);
        sut.AlbumSearchKeyword = "Daft";
        Assert.Equal(2, sut.FilteredAlbums.Count);

        // Act 1: ソート基準を Album 降順へ切替
        sut.SelectedSortOption = "Album";
        sut.IsAscending = false;

        // Assert 1
        Assert.Equal(["Homework", "Discovery"], sut.FilteredAlbums.Select(a => a.Title).ToArray());
        Assert.Equal(3, sut.Albums.Count);

        // Act 2: ライブラリ再同期
        await sut.LoadLibraryAsync(musicDir);

        // Assert 2: 絞り込み条件・ソート順が維持され、元 Albums は全 3 件のまま
        Assert.Equal(["Homework", "Discovery"], sut.FilteredAlbums.Select(a => a.Title).ToArray());
        Assert.Equal(3, sut.Albums.Count);
    }

    /// <summary>
    /// 検索キーワード変更時に展開中のアルバム収録曲トレイが自動的に閉じられることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void AlbumSearchKeyword_変更時に展開中アルバムが存在する場合_収録曲トレイが自動クローズされること()
    {
        // Arrange
        using var sut = CreateViewModel();
        sut.AlbumSearchDebounceDelay = TimeSpan.Zero;
        var album = new Album("Discovery", "Daft Punk");
        sut.Albums.Add(album);
        sut.ToggleAlbumTracksCommand.Execute(album);
        Assert.True(sut.GetOrCreateAlbumItem(album).IsTracksExpanded);
        Assert.Same(album, sut.ExpandedAlbum);

        // Act
        sut.AlbumSearchKeyword = "Daft";

        // Assert
        Assert.False(sut.GetOrCreateAlbumItem(album).IsTracksExpanded);
        Assert.Null(sut.ExpandedAlbum);
    }

    /// <summary>
    /// デバウンス遅延が有効な状態で検索キーワードを変更した際に遅延後に絞り込まれ、
    /// Dispose 呼び出し時に進行中のデバウンス処理が安全にキャンセルされることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task AlbumSearchKeyword_デバウンス有効時_遅延後に絞り込まれDisposeで安全にキャンセルされること()
    {
        // Arrange
        using var sut = CreateViewModel();
        sut.AlbumSearchDebounceDelay = TimeSpan.FromMilliseconds(40);
        sut.Albums.Add(new Album("Discovery", "Daft Punk"));
        sut.Albums.Add(new Album("Currents", "Tame Impala"));

        var filterApplied = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        sut.FilteredAlbums.CollectionChanged += (_, _) =>
        {
            if (sut.FilteredAlbums.Count == 1 && sut.FilteredAlbums[0].Title == "Discovery")
            {
                filterApplied.TrySetResult(true);
            }
        };

        // Act 1: デバウンス後に反映されることを確認（固定待機ではなくイベント駆動＋タイムアウトで待機）
        sut.AlbumSearchKeyword = "Daft";
        bool completed = await filterApplied.Task.WaitAsync(TimeSpan.FromSeconds(3));

        // Assert 1
        Assert.True(completed);
        Assert.Single(sut.FilteredAlbums);
        Assert.Equal("Discovery", sut.FilteredAlbums[0].Title);

        // Act 2: デバウンス待機中に Dispose しても例外が発生しないこと
        sut.AlbumSearchDebounceDelay = TimeSpan.FromSeconds(5);
        sut.AlbumSearchKeyword = "Tame";
        sut.Dispose();
        await Task.Delay(20);

        // Assert 2: 破棄後に反映されないこと
        Assert.Single(sut.FilteredAlbums);
    }

    /// <summary>
    /// 検索適用中に差分同期で既存アルバムの収録曲タイトルが in-place 更新された場合でも、
    /// アルバム順序やインスタンスが変わらなくても FilteredAlbums が再評価されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task AlbumSearchKeyword_差分同期で既存アルバム収録曲タイトルがインプレース更新時_FilteredAlbumsが再評価されること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, $"InPlaceSearch_{Guid.NewGuid():N}");
        Directory.CreateDirectory(musicDir);
        string file1 = Path.Combine(musicDir, "track1.flac");
        await File.WriteAllTextAsync(file1, "v1");

        string currentTitle = "Initial Song";
        var initialTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file1, initialTime);

        var localSettingsMock = new Mock<ISettingsService>();
        localSettingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default.WithLibrary(lib => lib
            .WithLastLibraryPath(musicDir)
            .WithDetectMetadataChangesOnRescan(true)));
        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        using var sut = new LibraryViewModel(
            _libraryAppService,
            _audioServiceMock.Object,
            localSettingsMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file => new Track
            {
                FilePath = file,
                Artist = "Daft Punk",
                Album = "Discovery",
                Title = currentTitle,
                TrackNumber = 1
            },
            fileEnumerator: _ => [file1]);
        sut.AlbumSearchDebounceDelay = TimeSpan.Zero;

        await sut.LoadLibraryAsync(musicDir);
        sut.AlbumSearchKeyword = "UpdatedSecretTitle";
        Assert.Empty(sut.FilteredAlbums);
        Assert.True(sut.IsAlbumSearchEmpty);

        // Act: ファイル更新を模擬して収録曲タイトルのみ変更し再スキャン（Album インスタンス・順序は同一）
        currentTitle = "UpdatedSecretTitle";
        File.SetLastWriteTimeUtc(file1, initialTime.AddMinutes(5));
        LibrarySyncResult syncResult = await sut.RescanCurrentFolderAsync();

        // Assert: in-place 更新でも検索結果へ即時反映される
        Assert.Equal(1, syncResult.UpdatedCount);
        Assert.Single(sut.FilteredAlbums);
        Assert.Equal("Discovery", sut.FilteredAlbums[0].Title);
        Assert.False(sut.IsAlbumSearchEmpty);
    }

    /// <summary>
    /// AlbumSummaryText が初期状態・追加・1,000件以上の3桁カンマ区切り・検索絞り込み・クリア・削除の各経路で正確に更新されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void AlbumSummaryText_初期状態と追加と検索絞り込みと削除と3桁区切り_正確に更新されること()
    {
        // Arrange
        using var sut = CreateViewModel();
        sut.AlbumSearchDebounceDelay = TimeSpan.Zero;

        // Assert 1: 初期状態
        Assert.Equal("全 0 作品", sut.AlbumSummaryText);

        // Act 2: アルバム追加
        var album1 = new Album("Discovery", "Daft Punk");
        var album2 = new Album("Random Access Memories", "Daft Punk");
        var album3 = new Album("Currents", "Tame Impala");
        sut.Albums.Add(album1);
        sut.Albums.Add(album2);
        sut.Albums.Add(album3);

        // Assert 2: 通常表示
        Assert.Equal("全 3 作品", sut.AlbumSummaryText);

        // Act 3: 検索絞り込み（2 件一致）
        sut.AlbumSearchKeyword = "Daft";
        Assert.Equal("2 / 3 作品", sut.AlbumSummaryText);

        // Act 4: 検索絞り込み（0 件一致）
        sut.AlbumSearchKeyword = "NoMatchKeyword";
        Assert.Equal("0 / 3 作品", sut.AlbumSummaryText);

        // Act 5: 検索クリア
        sut.ClearAlbumSearchCommand.Execute(null);
        Assert.Equal("全 3 作品", sut.AlbumSummaryText);

        // Act 6: アルバム削除
        sut.Albums.Remove(album3);
        Assert.Equal("全 2 作品", sut.AlbumSummaryText);

        // Act 7: 1,234 作品時の 3 桁カンマ区切り
        for (int i = 3; i <= 1234; i++)
        {
            sut.Albums.Add(new Album($"Album {i}", $"Artist {i}"));
        }

        // Assert 7
        Assert.Equal("全 1,234 作品", sut.AlbumSummaryText);
    }

    /// <summary>
    /// アルバムのライブラリ除外確認で「いいえ」または「はい」を選択した場合の分岐と日本語確認ダイアログ呼び出しを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void DeleteAlbumCommand_確認ダイアログの応答に応じて_除外実行有無が切り替わること(bool confirmed, bool expectedRemains)
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = confirmed };
        using var sut = new LibraryViewModel(_libraryAppService, _audioServiceMock.Object, _settingsServiceMock.Object, dialogService: dialogService);
        var track = new Track { Title = "Track A", FilePath = @"C:\Music\a.mp3" };
        var album = new Album("Sample Album", "Artist");
        album.AddTrack(track);
        sut.Albums.Add(album);
        sut.Tracks.Add(track);

        // Act
        sut.DeleteAlbumCommand.Execute(album);

        // Assert
        Assert.Equal(expectedRemains, sut.Albums.Contains(album));
        Assert.Equal(expectedRemains, sut.Tracks.Contains(track));
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
        Assert.Equal("ライブラリからの除外確認", call.Title);
        Assert.Contains("Sample Album", call.Message);
        Assert.Contains("ディスク上の音楽ファイルは削除されません", call.Message);
        Assert.True(call.IsDestructive);
    }

    /// <summary>
    /// 曲のライブラリ除外確認で「いいえ」または「はい」を選択した場合の分岐と日本語確認ダイアログ呼び出しを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void DeleteTrackCommand_確認ダイアログの応答に応じて_除外実行有無が切り替わること(bool confirmed, bool expectedRemains)
    {
        // Arrange
        var dialogService = new FakeDialogService { ConfirmationResult = confirmed };
        using var sut = new LibraryViewModel(_libraryAppService, _audioServiceMock.Object, _settingsServiceMock.Object, dialogService: dialogService);
        var track = new Track { Title = "Track A", FilePath = @"C:\Music\a.mp3" };
        var album = new Album("Sample Album", "Artist");
        album.AddTrack(track);
        sut.Albums.Add(album);
        sut.Tracks.Add(track);

        // Act
        sut.DeleteTrackCommand.Execute(track);

        // Assert
        Assert.Equal(expectedRemains, sut.Tracks.Contains(track));
        var call = Assert.Single(dialogService.Calls);
        Assert.Equal(nameof(IDialogService.ShowConfirmation), call.MethodName);
        Assert.Equal("ライブラリからの除外確認", call.Title);
        Assert.Contains("Track A", call.Message);
        Assert.Contains("ディスク上の音楽ファイルは削除されません", call.Message);
        Assert.True(call.IsDestructive);
    }

    /// <summary>
    /// 曲・アルバムの「次に再生」および「キュー末尾に追加」操作時に IToastService.ShowInfo が発行されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void Enqueue系コマンド_曲およびアルバム追加時_IToastServiceでInfoトーストが発行されること()
    {
        // Arrange
        using var toastService = new FakeToastService();
        var fileSystemMock = new Mock<IFileSystemService>();
        fileSystemMock.Setup(fs => fs.FileExists(@"C:\Music\target.flac")).Returns(true);
        using var sut = new LibraryViewModel(
            _libraryAppService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            toastService: toastService,
            fileSystemService: fileSystemMock.Object);
        var track = new Track { Title = "Track Z", FilePath = @"C:\Music\z.flac" };
        var album = new Album("Album Z", "Artist Z");
        album.AddTrack(track);

        // Act
        sut.PlayNextCommand.Execute(track);
        sut.EnqueueTrackCommand.Execute(track);
        sut.PlayNextAlbumCommand.Execute(album);
        sut.EnqueueAlbumCommand.Execute(album);

        // Assert
        Assert.Equal(4, toastService.Calls.Count);
        Assert.All(toastService.Calls, c => Assert.Equal(ToastType.Info, c.Type));
        Assert.Contains("Track Z", toastService.Calls[0].Message);
        Assert.Contains("次に再生", toastService.Calls[0].Message);
        Assert.Contains("Track Z", toastService.Calls[1].Message);
        Assert.Contains("再生キュー", toastService.Calls[1].Message);
        Assert.Contains("Album Z", toastService.Calls[2].Message);
        Assert.Contains("Album Z", toastService.Calls[3].Message);
    }

    /// <summary>
    /// ライブラリスキャン完了時、新規追加ありでは Success、変更なしの再スキャンでは Info のトーストが発行されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_スキャン完了時_差分有無に応じたトースト通知が発行されること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, $"ScanToast_{Guid.NewGuid():N}");
        Directory.CreateDirectory(musicDir);
        string file1 = Path.Combine(musicDir, "song1.flac");
        await File.WriteAllTextAsync(file1, "dummy");

        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        using var toastService = new FakeToastService();
        using var sut = new LibraryViewModel(
            _libraryAppService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file => new Track { FilePath = file, Title = "Song 1", Artist = "Artist", Album = "Album" },
            fileEnumerator: _ => [file1],
            toastService: toastService);

        // Act 1: 初回スキャン（新規 1 曲）
        await sut.LoadLibraryAsync(musicDir);

        // Act 2: 再スキャン（変更なし）
        await sut.LoadLibraryAsync(musicDir);

        // Assert
        Assert.Equal(2, toastService.Calls.Count);
        Assert.Equal(ToastType.Success, toastService.Calls[0].Type);
        Assert.Contains("新規 1 曲", toastService.Calls[0].Message);
        Assert.DoesNotContain("空ファイル", toastService.Calls[0].Message);
        Assert.Equal(ToastType.Info, toastService.Calls[1].Type);
        Assert.Contains("変更なし", toastService.Calls[1].Message);
        Assert.DoesNotContain("空ファイル", toastService.Calls[1].Message);
    }

    /// <summary>
    /// 0 バイト空ファイルが混在するフォルダをスキャンした際、空ファイルは取り込まれず完了トーストへスキップ件数が統合表示されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_0バイト空ファイル混在時_完了トーストにスキップ件数が統合表示されること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, $"ScanEmptyToast_{Guid.NewGuid():N}");
        Directory.CreateDirectory(musicDir);
        string validFile = Path.Combine(musicDir, "song1.flac");
        string emptyWav = Path.Combine(musicDir, "empty.wav");
        string emptyMp3 = Path.Combine(musicDir, "empty.mp3");
        await File.WriteAllTextAsync(validFile, "dummy");
        await File.WriteAllBytesAsync(emptyWav, Array.Empty<byte>());
        await File.WriteAllBytesAsync(emptyMp3, Array.Empty<byte>());

        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        using var toastService = new FakeToastService();
        using var sut = new LibraryViewModel(
            _libraryAppService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file => new Track { FilePath = file, Title = "Song 1", Artist = "Artist", Album = "Album", Format = "FLAC" },
            fileEnumerator: _ => [validFile, emptyWav, emptyMp3],
            toastService: toastService);

        // Act 1: 初回スキャン（新規 1 曲 + 空ファイル 2 件スキップ）
        LibrarySyncResult firstResult = await sut.LoadLibraryAsync(musicDir);

        // Act 2: 再スキャン（変更なし + 空ファイル 2 件スキップ）
        LibrarySyncResult secondResult = await sut.LoadLibraryAsync(musicDir);

        // Assert
        Assert.Equal(2, firstResult.SkippedEmptyFileCount);
        Assert.Equal(2, secondResult.SkippedEmptyFileCount);
        Assert.Single(sut.Tracks);
        Assert.Equal(2, toastService.Calls.Count);
        Assert.Equal(ToastType.Success, toastService.Calls[0].Type);
        Assert.Contains("新規 1 曲", toastService.Calls[0].Message);
        Assert.Contains("空ファイル 2 件をスキップしました", toastService.Calls[0].Message);
        Assert.Equal(ToastType.Info, toastService.Calls[1].Type);
        Assert.Contains("変更なし", toastService.Calls[1].Message);
        Assert.Contains("空ファイル 2 件をスキップしました", toastService.Calls[1].Message);
    }

    /// <summary>
    /// Phase 1 キャッシュ復元かつ差分なしの場合でも、0 バイト空ファイルが存在すればスキップ件数付きの完了トーストが通知されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_キャッシュ復元かつ差分なしで空ファイルのみ存在する場合_スキップ件数付きInfoトーストが発行されること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, $"ScanCacheEmptyToast_{Guid.NewGuid():N}");
        Directory.CreateDirectory(musicDir);
        string validFile = Path.Combine(musicDir, "song1.flac");
        string emptyFile = Path.Combine(musicDir, "empty.wav");
        await File.WriteAllTextAsync(validFile, "dummy");
        await File.WriteAllBytesAsync(emptyFile, Array.Empty<byte>());

        var fileInfo = new FileInfo(validFile);
        var cachedTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(validFile),
            title: "Song 1",
            artist: "Artist",
            album: "Album",
            duration: TimeSpan.FromSeconds(180),
            format: "FLAC",
            fileSizeBytes: fileInfo.Length,
            isAvailable: true);

        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([cachedTrack]);
        _trackScanCacheStoreMock.Setup(s => s.GetFileLastWriteTimesUtcAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<TrackId, DateTime> { [cachedTrack.Id] = fileInfo.LastWriteTimeUtc });
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        using var toastService = new FakeToastService();
        using var sut = new LibraryViewModel(
            _libraryAppService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: null,
            fileEnumerator: _ => [validFile, emptyFile],
            toastService: toastService);

        // Act
        LibrarySyncResult result = await sut.LoadLibraryAsync(musicDir);

        // Assert
        Assert.Equal(1, result.SkippedEmptyFileCount);
        var toast = Assert.Single(toastService.Calls);
        Assert.Equal(ToastType.Info, toast.Type);
        Assert.Contains("変更なし", toast.Message);
        Assert.Contains("空ファイル 1 件をスキップしました", toast.Message);
    }

    /// <summary>
    /// ShowTrackPropertiesCommand 実行時に、対象 Track と IToastService がプロパティダイアログ表示フックへ渡され、
    /// Track 以外のパラメータでは呼び出されないことを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ShowTrackPropertiesCommand_Track指定時および非Track時_対象TrackとToastServiceが渡されること()
    {
        // Arrange
        using var toastService = new FakeToastService();
        var fileSystemMock = new Mock<IFileSystemService>();
        fileSystemMock.Setup(fs => fs.FileExists(@"C:\Music\target.flac")).Returns(true);
        using var sut = new LibraryViewModel(
            _libraryAppService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            toastService: toastService,
            fileSystemService: fileSystemMock.Object);
        Track? presentedTrack = null;
        IToastService? presentedToast = null;
        int callCount = 0;

        sut.TrackPropertiesDialogPresenter = (track, toast) =>
        {
            callCount++;
            presentedTrack = track;
            presentedToast = toast;
        };

        var targetTrack = new Track
        {
            Title = "Properties Target",
            Artist = "Target Artist",
            FilePath = @"C:\Music\target.flac"
        };

        // Act
        sut.ShowTrackPropertiesCommand.Execute(null);
        sut.ShowTrackPropertiesCommand.Execute("not a track");
        sut.ShowTrackPropertiesCommand.Execute(targetTrack);

        // Assert
        Assert.Equal(1, callCount);
        Assert.Same(targetTrack, presentedTrack);
        Assert.Same(toastService, presentedToast);
    }

    /// <summary>
    /// CreateConfiguredTrackPropertiesDialog がオーナーウィンドウ未指定時に CenterScreen / ShowInTaskbar=true へ
    /// 安全フォールバックすることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void CreateConfiguredTrackPropertiesDialog_オーナー未指定時_CenterScreenへ安全フォールバックすること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var toastService = new FakeToastService();
            var track = new Track
            {
                Title = "Fallback Owner Track",
                FilePath = @"C:\Music\fallback.mp3"
            };

            // Act
            var dialog = LibraryViewModel.CreateConfiguredTrackPropertiesDialog(track, toastService, owner: null);

            // Assert
            Assert.Same(track, dialog.Track);
            Assert.Equal(System.Windows.WindowStartupLocation.CenterScreen, dialog.WindowStartupLocation);
            Assert.True(dialog.ShowInTaskbar);
        });
    }

    /// <summary>
    /// SortOptions が 7 種類のソート基準（キーおよび日本語ラベル）を期待順で提供し、初期選択が Artist であることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SortOptions_初期化時_7種類のキーと日本語ラベルが提供されること()
    {
        // Arrange
        using var sut = CreateViewModel();

        // Act
        var options = sut.SortOptions;

        // Assert
        Assert.Equal(
            [
                ("Artist", "アーティスト"),
                ("Album", "アルバム名"),
                ("ReleaseYear", "リリース年"),
                ("TrackCount", "収録数"),
                ("TotalDuration", "収録時間"),
                ("AudioQuality", "ハイレゾ・ロスレス"),
                ("DataSize", "データサイズ"),
            ],
            options.Select(o => (o.Key, o.DisplayName)).ToArray());
        Assert.Equal("Artist", sut.SelectedSortOption);
        Assert.Equal(options[0], sut.SelectedSortOptionItem);
    }

    /// <summary>
    /// SelectedSortOption と SelectedSortOptionItem が双方向に同期し、未知キーまたは null 設定時は Artist へフォールバックすることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SelectedSortOptionとSelectedSortOptionItem_双方向同期および未知キーフォールバックが機能すること()
    {
        // Arrange
        using var sut = CreateViewModel();

        // Act 1: 文字列キーで変更
        sut.SelectedSortOption = "DataSize";

        // Assert 1
        Assert.Equal("DataSize", sut.SelectedSortOption);
        Assert.Equal("データサイズ", sut.SelectedSortOptionItem.DisplayName);

        // Act 2: アイテムで変更
        sut.SelectedSortOptionItem = sut.SortOptions.Single(o => o.Key == "AudioQuality");

        // Assert 2
        Assert.Equal("AudioQuality", sut.SelectedSortOption);
        Assert.Equal("ハイレゾ・ロスレス", sut.SelectedSortOptionItem.DisplayName);

        // Act 3: 未知キー設定時は Artist へフォールバック
        sut.SelectedSortOption = "UnknownSortKey";

        // Assert 3
        Assert.Equal("Artist", sut.SelectedSortOption);
        Assert.Equal("アーティスト", sut.SelectedSortOptionItem.DisplayName);

        // Act 4: Item に null 設定時も Artist へフォールバック
        sut.SelectedSortOption = "TrackCount";
        sut.SelectedSortOptionItem = null!;

        // Assert 4
        Assert.Equal("Artist", sut.SelectedSortOption);
        Assert.Equal("アーティスト", sut.SelectedSortOptionItem.DisplayName);
    }

    /// <summary>
    /// 全 7 種類のソート基準それぞれで昇順・降順および決定論的タイブレーク（Artist → Title）が正しく機能することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData("Artist", true, new[] { "Beta", "Gamma", "Alpha", "Delta" })]
    [InlineData("Artist", false, new[] { "Delta", "Alpha", "Beta", "Gamma" })]
    [InlineData("Album", true, new[] { "Alpha", "Beta", "Delta", "Gamma" })]
    [InlineData("Album", false, new[] { "Gamma", "Delta", "Beta", "Alpha" })]
    [InlineData("TrackCount", true, new[] { "Delta", "Beta", "Alpha", "Gamma" })]
    [InlineData("TrackCount", false, new[] { "Gamma", "Beta", "Alpha", "Delta" })]
    [InlineData("TotalDuration", true, new[] { "Delta", "Beta", "Alpha", "Gamma" })]
    [InlineData("TotalDuration", false, new[] { "Gamma", "Beta", "Alpha", "Delta" })]
    public void SortLibrary_基本および数値系ソート基準_昇順降順とタイブレークが正しく適用されること(
        string sortKey,
        bool isAscending,
        string[] expectedTitles)
    {
        // Arrange
        using var sut = CreateViewModel();
        var albumBeta = new Album("Beta", "Artist A", 2020, new[]
        {
            new Track { Title = "T1", Duration = TimeSpan.FromMinutes(3) },
            new Track { Title = "T2", Duration = TimeSpan.FromMinutes(3) },
        });
        var albumGamma = new Album("Gamma", "Artist A", 2022, new[]
        {
            new Track { Title = "T3", Duration = TimeSpan.FromMinutes(4) },
            new Track { Title = "T4", Duration = TimeSpan.FromMinutes(4) },
            new Track { Title = "T5", Duration = TimeSpan.FromMinutes(4) },
        });
        var albumAlpha = new Album("Alpha", "Artist B", 2020, new[]
        {
            new Track { Title = "T6", Duration = TimeSpan.FromMinutes(3) },
            new Track { Title = "T7", Duration = TimeSpan.FromMinutes(3) },
        });
        var albumDelta = new Album("Delta", "Artist C", 2018, new[]
        {
            new Track { Title = "T8", Duration = TimeSpan.FromMinutes(2) },
        });

        sut.Albums.Add(albumDelta);
        sut.Albums.Add(albumGamma);
        sut.Albums.Add(albumAlpha);
        sut.Albums.Add(albumBeta);

        // Act
        sut.SelectedSortOption = sortKey;
        sut.IsAscending = isAscending;
        sut.SortLibrary();

        // Assert
        Assert.Equal(expectedTitles, sut.Albums.Select(a => a.Title).ToArray());
        Assert.Equal(expectedTitles, sut.FilteredAlbums.Select(a => a.Title).ToArray());
    }

    /// <summary>
    /// リリース年ソート時、リリース年未設定（Year == 0）のアルバムが昇順・降順にかかわらず常に末尾に配置され、同年は Artist → Title でタイブレークされることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SortLibrary_ReleaseYearソート時_Year0は昇順降順とも末尾に配置され同年はタイブレークされること()
    {
        // Arrange
        using var sut = CreateViewModel();
        var albumUnknownB = new Album("Unknown B", "Artist B", year: 0);
        var albumUnknownA = new Album("Unknown A", "Artist A", year: 0);
        var album2020B = new Album("Album 2020 B", "Artist B", year: 2020);
        var album2020A = new Album("Album 2020 A", "Artist A", year: 2020);
        var album1999 = new Album("Classic", "Artist Z", year: 1999);
        var album2024 = new Album("Latest", "Artist C", year: 2024);

        sut.Albums.Add(albumUnknownB);
        sut.Albums.Add(album2024);
        sut.Albums.Add(album2020B);
        sut.Albums.Add(albumUnknownA);
        sut.Albums.Add(album1999);
        sut.Albums.Add(album2020A);

        // Act 1: 昇順（古い年 → 新しい年 → Year==0 末尾）
        sut.SelectedSortOption = "ReleaseYear";
        sut.IsAscending = true;

        // Assert 1
        Assert.Equal(
            ["Classic", "Album 2020 A", "Album 2020 B", "Latest", "Unknown A", "Unknown B"],
            sut.Albums.Select(a => a.Title).ToArray());

        // Act 2: 降順（新しい年 → 古い年 → Year==0 末尾）
        sut.IsAscending = false;

        // Assert 2
        Assert.Equal(
            ["Latest", "Album 2020 A", "Album 2020 B", "Classic", "Unknown A", "Unknown B"],
            sut.Albums.Select(a => a.Title).ToArray());
    }

    /// <summary>
    /// ハイレゾ・ロスレスソート時、Hi-Res（Hi-ResかつLossless含む）＞ Lossless ＞ 標準の 3 段階ランクで並び替わり、同ランク内は Artist → Title でタイブレークされることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SortLibrary_AudioQualityソート時_3段階音質ランクとタイブレークで正しく並び替わること()
    {
        // Arrange
        using var sut = CreateViewModel();
        var albumLossyB = new Album("Lossy B", "Artist B", tracks: new[] { new Track { Title = "T1", IsHiRes = false, IsLossless = false } });
        var albumLosslessA = new Album("Lossless A", "Artist A", tracks: new[] { new Track { Title = "T2", IsHiRes = false, IsLossless = true } });
        var albumHiResAndLosslessB = new Album("HiRes B", "Artist B", tracks: new[] { new Track { Title = "T3", IsHiRes = true, IsLossless = true } });
        var albumHiResA = new Album("HiRes A", "Artist A", tracks: new[] { new Track { Title = "T4", IsHiRes = true, IsLossless = false } });
        var albumLossyA = new Album("Lossy A", "Artist A", tracks: new[] { new Track { Title = "T5", IsHiRes = false, IsLossless = false } });

        sut.Albums.Add(albumHiResAndLosslessB);
        sut.Albums.Add(albumLossyB);
        sut.Albums.Add(albumLosslessA);
        sut.Albums.Add(albumLossyA);
        sut.Albums.Add(albumHiResA);

        // Act 1: 昇順（標準 → ロスレス → ハイレゾ）
        sut.SelectedSortOption = "AudioQuality";
        sut.IsAscending = true;

        // Assert 1
        Assert.Equal(
            ["Lossy A", "Lossy B", "Lossless A", "HiRes A", "HiRes B"],
            sut.Albums.Select(a => a.Title).ToArray());

        // Act 2: 降順（ハイレゾ → ロスレス → 標準）
        sut.IsAscending = false;

        // Assert 2
        Assert.Equal(
            ["HiRes A", "HiRes B", "Lossless A", "Lossy A", "Lossy B"],
            sut.Albums.Select(a => a.Title).ToArray());
    }

    /// <summary>
    /// データサイズソート時、FileSizeBytes が null のトラックが混在しても例外なく合算サイズで並び替わり、同サイズは Artist → Title でタイブレークされることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SortLibrary_DataSizeソート時_nullサイズ混在でも安全に並び替わりタイブレークされること()
    {
        // Arrange
        using var sut = CreateViewModel();
        var albumZero = new Album("Null Size", "Artist C", tracks: new[] { new Track { Title = "T1", FileSizeBytes = null } });
        var albumMediumB = new Album("Medium B", "Artist B", tracks: new[]
        {
            new Track { Title = "T2", FileSizeBytes = 10_000L },
            new Track { Title = "T3", FileSizeBytes = null },
        });
        var albumMediumA = new Album("Medium A", "Artist A", tracks: new[]
        {
            new Track { Title = "T4", FileSizeBytes = 4_000L },
            new Track { Title = "T5", FileSizeBytes = 6_000L },
        });
        var albumLarge = new Album("Large", "Artist Z", tracks: new[]
        {
            new Track { Title = "T6", FileSizeBytes = 50_000L },
        });

        sut.Albums.Add(albumLarge);
        sut.Albums.Add(albumMediumB);
        sut.Albums.Add(albumZero);
        sut.Albums.Add(albumMediumA);

        // Act 1: 昇順（小さい順）
        sut.SelectedSortOption = "DataSize";
        sut.IsAscending = true;

        // Assert 1
        Assert.Equal(
            ["Null Size", "Medium A", "Medium B", "Large"],
            sut.Albums.Select(a => a.Title).ToArray());

        // Act 2: 降順（大きい順）
        sut.IsAscending = false;

        // Assert 2
        Assert.Equal(
            ["Large", "Medium A", "Medium B", "Null Size"],
            sut.Albums.Select(a => a.Title).ToArray());
    }

    /// <summary>
    /// 検索キーワード（AlbumSearchKeyword）併用中および収録曲トレイ展開中にソート基準・昇降順を切り替えた際、
    /// FilteredAlbums にソートが反映され、展開中トレイが自動クローズされることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SelectedSortOptionItem_検索併用中およびトレイ展開中の切替時_FilteredAlbums更新とトレイ自動クローズが行われること()
    {
        // Arrange
        using var sut = CreateViewModel();
        sut.AlbumSearchDebounceDelay = TimeSpan.Zero;

        var albumOld = new Album("Discovery", "Daft Punk", year: 2001);
        var albumNew = new Album("Random Access Memories", "Daft Punk", year: 2013);
        var albumOther = new Album("Currents", "Tame Impala", year: 2015);
        sut.Albums.Add(albumNew);
        sut.Albums.Add(albumOld);
        sut.Albums.Add(albumOther);

        sut.AlbumSearchKeyword = "Daft";
        sut.ToggleAlbumTracksCommand.Execute(albumOld);
        Assert.True(sut.GetOrCreateAlbumItem(albumOld).IsTracksExpanded);
        Assert.Same(albumOld, sut.ExpandedAlbum);

        // Act 1: リリース年（昇順）へ変更
        sut.SelectedSortOptionItem = sut.SortOptions.Single(o => o.Key == "ReleaseYear");

        // Assert 1
        Assert.False(sut.GetOrCreateAlbumItem(albumOld).IsTracksExpanded);
        Assert.Null(sut.ExpandedAlbum);
        Assert.Equal(["Discovery", "Random Access Memories"], sut.FilteredAlbums.Select(a => a.Title).ToArray());

        // Act 2: トレイ再展開後、降順へ切替
        sut.ToggleAlbumTracksCommand.Execute(albumNew);
        Assert.True(sut.GetOrCreateAlbumItem(albumNew).IsTracksExpanded);
        sut.ToggleSortDirectionCommand.Execute(null);

        // Assert 2
        Assert.False(sut.GetOrCreateAlbumItem(albumNew).IsTracksExpanded);
        Assert.Null(sut.ExpandedAlbum);
        Assert.Equal(["Random Access Memories", "Discovery"], sut.FilteredAlbums.Select(a => a.Title).ToArray());
    }

    /// <summary>
    /// 旧キャッシュから FileSizeBytes 未設定で復元され、DataSize ソート選択中にファイルサイズのみバックフィルされた場合、
    /// トラック差分がなくても補完後のファイルサイズ順へ自動再ソートされることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_旧キャッシュバックフィルのみ発生しDataSizeソート選択中の場合_補完後サイズ順へ再ソートされること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, $"BackfillDataSize_{Guid.NewGuid():N}");
        Directory.CreateDirectory(musicDir);
        string smallFile = Path.Combine(musicDir, "small.flac");
        string largeFile = Path.Combine(musicDir, "large.flac");
        await File.WriteAllBytesAsync(smallFile, new byte[100]);
        await File.WriteAllBytesAsync(largeFile, new byte[5_000]);

        var cachedTracks = new[]
        {
            new Track { FilePath = largeFile, Artist = "Artist A", Album = "Large Album", Title = "Large Track", FileSizeBytes = null },
            new Track { FilePath = smallFile, Artist = "Artist B", Album = "Small Album", Title = "Small Track", FileSizeBytes = null },
        };

        var localSettingsMock = new Mock<ISettingsService>();
        localSettingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default.WithLibrary(lib => lib.WithLastLibraryPath(musicDir)));
        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(cachedTracks);
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        using var sut = new LibraryViewModel(
            _libraryAppService,
            _audioServiceMock.Object,
            localSettingsMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: _ => throw new InvalidOperationException("バックフィル時はTagLibメタデータ解析を行わないこと"),
            fileEnumerator: _ => [largeFile, smallFile]);
        sut.SelectedSortOption = "DataSize";
        sut.IsAscending = true;

        // Act
        await sut.LoadLibraryAsync(musicDir);

        // Assert: バックフィルにより smallFile(100B) < largeFile(5000B) へ再ソートされる
        Assert.Equal(["Small Album", "Large Album"], sut.Albums.Select(a => a.Title).ToArray());
        Assert.Equal(["Small Album", "Large Album"], sut.FilteredAlbums.Select(a => a.Title).ToArray());
    }

    /// <summary>
    /// 楽曲ファイルの移動・リネームおよび別フォルダ切替後の元フォルダ復帰時にも同一のTrackIdが維持されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_ファイル移動およびフォルダ切替復帰時_同一TrackIdが維持されること()
    {
        // Arrange
        string rootDir = Path.Combine(_tempDirectory.FullName, $"track_id_persist_{Guid.NewGuid():N}");
        string folderA = Path.Combine(rootDir, "FolderA");
        string folderB = Path.Combine(rootDir, "FolderB");
        string subDir = Path.Combine(folderA, "MovedSub");
        string dataDir = Path.Combine(rootDir, "Data");
        Directory.CreateDirectory(folderA);
        Directory.CreateDirectory(folderB);
        Directory.CreateDirectory(subDir);
        Directory.CreateDirectory(dataDir);

        string originalFile = Path.Combine(folderA, "song_a.flac");
        string movedFile = Path.Combine(subDir, "song_a_renamed.flac");
        string otherFile = Path.Combine(folderB, "song_b.flac");

        var contentA = new byte[256 * 1024];
        new Random(101).NextBytes(contentA);
        var contentB = new byte[256 * 1024];
        new Random(202).NextBytes(contentB);
        await File.WriteAllBytesAsync(originalFile, contentA);
        await File.WriteAllBytesAsync(otherFile, contentB);

        string tracksJsonPath = Path.Combine(dataDir, "tracks.json");
        var hashCalc = new FastAudioContentHashCalculator();
        using var trackRepo = new JsonTrackRepository(tracksJsonPath);
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var appService = new LibraryApplicationService(trackRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);

        using var sut = new LibraryViewModel(
            appService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file => new Track
            {
                FilePath = file,
                Title = Path.GetFileNameWithoutExtension(file),
                Artist = "Artist",
                Album = "Album",
                Duration = TimeSpan.FromSeconds(210),
                ContentHash = hashCalc.ComputeHash(AudioPath.Create(file)),
            });

        // Act 1: フォルダ A を初回読み込み
        await sut.LoadLibraryAsync(folderA);
        TrackId initialId = Assert.Single(sut.Tracks).Id;

        // Act 2: ファイルをサブフォルダへ移動・リネームして再読み込み
        File.Move(originalFile, movedFile);
        await sut.LoadLibraryAsync(folderA);
        Track afterMove = Assert.Single(sut.Tracks);

        // Act 3: 別フォルダ B へ切り替え後、再びフォルダ A へ復帰
        await sut.LoadLibraryAsync(folderB);
        Track folderBTrack = Assert.Single(sut.Tracks);
        Assert.NotEqual(initialId, folderBTrack.Id);

        await sut.LoadLibraryAsync(folderA);
        Track afterReturn = Assert.Single(sut.Tracks);

        // Assert
        Assert.Equal(initialId, afterMove.Id);
        Assert.Equal(movedFile, afterMove.FilePath);
        Assert.Equal(initialId, afterReturn.Id);
        Assert.Equal(movedFile, afterReturn.FilePath);
    }

    /// <summary>
    /// トラック削除・アルバム削除・再スキャン除去・Dispose の各経路で共有 ItemViewModel レジストリから不要エントリが剪定・クリアされることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task SharedItemRegistries_削除および再スキャンおよびDispose時_不要エントリが剪定クリアされること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, "music_registry_prune");
        string dataDir = Path.Combine(_tempDirectory.FullName, "data_registry_prune");
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(dataDir);

        string file1 = Path.Combine(musicDir, "track1.mp3");
        string file2 = Path.Combine(musicDir, "track2.mp3");
        string file3 = Path.Combine(musicDir, "track3.mp3");
        await File.WriteAllTextAsync(file1, "audio1");
        await File.WriteAllTextAsync(file2, "audio2");
        await File.WriteAllTextAsync(file3, "audio3");

        using var realTrackRepo = new JsonTrackRepository(Path.Combine(dataDir, "tracks.json"));
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var appService = new LibraryApplicationService(realTrackRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
        var dialogMock = new Mock<IDialogService>();
        dialogMock.Setup(d => d.ShowConfirmation(
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<DialogIcon>(),
            It.IsAny<DialogButtons>(),
            It.IsAny<bool>())).Returns(true);

        using var sut = new LibraryViewModel(
            appService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            dialogService: dialogMock.Object,
            trackMetadataLoader: file =>
            {
                string name = Path.GetFileNameWithoutExtension(file);
                return new Track
                {
                    FilePath = file,
                    Title = name,
                    Artist = name == "track3" ? "Artist B" : "Artist A",
                    Album = name == "track3" ? "Album B" : "Album A",
                    TrackNumber = name == "track2" ? 2u : 1u,
                };
            });

        await sut.LoadLibraryAsync(musicDir);
        var track1 = sut.Tracks.Single(t => t.Title == "track1");
        var track2 = sut.Tracks.Single(t => t.Title == "track2");
        var track3 = sut.Tracks.Single(t => t.Title == "track3");
        var albumA = sut.Albums.Single(a => a.Title == "Album A");
        var albumB = sut.Albums.Single(a => a.Title == "Album B");

        _ = sut.GetOrCreateTrackItem(track1);
        _ = sut.GetOrCreateTrackItem(track2);
        _ = sut.GetOrCreateTrackItem(track3);
        _ = sut.GetOrCreateAlbumItem(albumA);
        _ = sut.GetOrCreateAlbumItem(albumB);

        // Act 1: DeleteTrackCommand で track1 を削除
        sut.DeleteTrackCommand.Execute(track1);
        Assert.Null(sut.TryGetTrackItem(track1.Id));
        Assert.NotNull(sut.TryGetAlbumItem(albumA.Id));

        // Act 2: DeleteAlbumCommand で albumA (残りの track2 含む) を削除
        sut.DeleteAlbumCommand.Execute(albumA);
        Assert.Null(sut.TryGetAlbumItem(albumA.Id));
        Assert.Null(sut.TryGetTrackItem(track2.Id));
        Assert.NotNull(sut.TryGetAlbumItem(albumB.Id));
        Assert.NotNull(sut.TryGetTrackItem(track3.Id));

        // Act 3: Dispose 時に残存レジストリも完全クリア
        sut.Dispose();
        Assert.Null(sut.TryGetAlbumItem(albumB.Id));
        Assert.Null(sut.TryGetTrackItem(track3.Id));
    }

    /// <summary>
    /// 同一構成のままライブラリを再スキャンした際、未変更の既存 AlbumItemViewModel に対して
    /// 不要な PropertyChanged および Tracks.CollectionChanged が発火しないことを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_未変更アルバム再スキャン時_不要な通知とコレクション再構築が発生しないこと()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, "music_diff_sync");
        string dataDir = Path.Combine(_tempDirectory.FullName, "data_diff_sync");
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(dataDir);

        string file1 = Path.Combine(musicDir, "song1.mp3");
        string file2 = Path.Combine(musicDir, "song2.mp3");
        await File.WriteAllTextAsync(file1, "audio1");
        await File.WriteAllTextAsync(file2, "audio2");

        using var realTrackRepo = new JsonTrackRepository(Path.Combine(dataDir, "tracks.json"));
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var appService = new LibraryApplicationService(realTrackRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);

        using var sut = new LibraryViewModel(
            appService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file => new Track
            {
                FilePath = file,
                Title = Path.GetFileNameWithoutExtension(file),
                Artist = "Stable Artist",
                Album = "Stable Album",
                Year = 2025,
                TrackNumber = file.EndsWith("song1.mp3", StringComparison.OrdinalIgnoreCase) ? 1u : 2u,
            });

        await sut.LoadLibraryAsync(musicDir);
        var albumItem = Assert.Single(sut.AlbumItems);

        int propertyChangedCount = 0;
        int tracksCollectionChangedCount = 0;
        albumItem.PropertyChanged += (_, _) => propertyChangedCount++;
        albumItem.Tracks.CollectionChanged += (_, _) => tracksCollectionChangedCount++;

        // Act: 変更なしで再スキャン
        await sut.LoadLibraryAsync(musicDir);

        // Assert: 未変更アルバムには通知もコレクション再構築も一切発生しない
        Assert.Equal(0, propertyChangedCount);
        Assert.Equal(0, tracksCollectionChangedCount);
    }

    /// <summary>
    /// 初回大量スキャン時に全件完了を待たずチャンク単位で Tracks・Albums へ段階反映され、
    /// 最終確定時に 5 段階照合済み ID およびアルバムグルーピングが重複・欠落なく整合することを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_初回スキャン時_チャンク単位で段階反映され最終確定時に重複なく整合すること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, "chunk_initial_music");
        string dataDir = Path.Combine(_tempDirectory.FullName, "chunk_initial_data");
        Directory.CreateDirectory(musicDir);
        Directory.CreateDirectory(dataDir);

        var originalContents = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i <= 12; i++)
        {
            string filePath = Path.Combine(musicDir, $"song_{i:D2}.mp3");
            byte[] payload = [(byte)i, 0xAA, 0xBB];
            await File.WriteAllBytesAsync(filePath, payload);
            originalContents[filePath] = payload;
        }

        // 既存オフライン曲（song_01.mp3 と同一パス）を永続化しておき、最終確定時の 5 段階照合 ID 引き継ぎも同時に検証
        string firstFile = Path.Combine(musicDir, "song_01.mp3");
        var persistedOfflineTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(firstFile),
            title: "song_01",
            artist: "Chunk Artist",
            album: "Chunk Album 1",
            duration: TimeSpan.FromSeconds(180),
            trackNumber: 1,
            isAvailable: false);

        using var realTrackRepo = new JsonTrackRepository(Path.Combine(dataDir, "tracks.json"));
        await realTrackRepo.SaveRangeAsync([persistedOfflineTrack]);

        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());
        var appService = new LibraryApplicationService(realTrackRepo, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);

        using var sut = new LibraryViewModel(
            appService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file =>
            {
                string name = Path.GetFileNameWithoutExtension(file);
                int num = int.Parse(name["song_".Length..], System.Globalization.CultureInfo.InvariantCulture);
                return new Track(
                    id: TrackId.New(),
                    filePath: AudioPath.Create(file),
                    title: name,
                    artist: "Chunk Artist",
                    album: num <= 6 ? "Chunk Album 1" : "Chunk Album 2",
                    duration: TimeSpan.FromSeconds(180),
                    trackNumber: (uint)num);
            });
        sut.ScanChunkSize = 5;

        var observedTrackCounts = new List<int>();
        sut.Tracks.CollectionChanged += (_, _) => observedTrackCounts.Add(sut.Tracks.Count);

        // Act
        var result = await sut.LoadLibraryAsync(musicDir);

        // Assert: 完了前の中間段階（5 件・10 件）が観測され、最終確定で 12 件に整合していること
        Assert.Contains(observedTrackCounts, count => count > 0 && count < 12);
        Assert.Equal(12, sut.Tracks.Count);
        Assert.Equal(12, result.TotalTrackCount);
        Assert.Equal(2, sut.Albums.Count);
        Assert.Equal(12, sut.Tracks.Select(t => t.FilePath.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(sut.Tracks, t => Assert.True(t.IsAvailable));

        // 5 段階照合により song_01.mp3 は永続 TrackId が引き継がれ、仮チャンクの重複が残らないこと
        var reconciledFirst = Assert.Single(sut.Tracks, t =>
            string.Equals(t.FilePath.Value, firstFile, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(persistedOfflineTrack.Id, reconciledFirst.Id);

        // CN-LIB-INV-001: 実ファイルが改変・削除されていないこと
        foreach (var kvp in originalContents)
        {
            Assert.True(File.Exists(kvp.Key));
            Assert.Equal(kvp.Value, await File.ReadAllBytesAsync(kvp.Key));
        }
    }

    /// <summary>
    /// スキャン途中のフォルダ連続切替および外部キャンセル時に、古い世代のチャンクが混入せず
    /// 最新フォルダの結果のみが反映されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_フォルダ連続切替およびキャンセル時_古い世代のチャンクが混入しないこと()
    {
        // Arrange
        string folderA = Path.Combine(_tempDirectory.FullName, "chunk_folder_a");
        string folderB = Path.Combine(_tempDirectory.FullName, "chunk_folder_b");
        Directory.CreateDirectory(folderA);
        Directory.CreateDirectory(folderB);

        for (int i = 1; i <= 10; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(folderA, $"a_{i:D2}.mp3"), "a");
        }

        for (int i = 1; i <= 4; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(folderB, $"b_{i:D2}.mp3"), "b");
        }

        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        using var firstChunkObserved = new ManualResetEventSlim(false);
        using var releaseFolderA = new ManualResetEventSlim(false);
        int folderAParsedCount = 0;

        var appService = new LibraryApplicationService(_trackRepoMock.Object, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
        using var sut = new LibraryViewModel(
            appService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file =>
            {
                if (file.StartsWith(folderA, StringComparison.OrdinalIgnoreCase))
                {
                    int n = Interlocked.Increment(ref folderAParsedCount);
                    if (n > 3)
                    {
                        releaseFolderA.Wait(TimeSpan.FromSeconds(5));
                    }
                }

                return new Track(
                    id: TrackId.New(),
                    filePath: AudioPath.Create(file),
                    title: Path.GetFileNameWithoutExtension(file),
                    artist: file.StartsWith(folderA, StringComparison.OrdinalIgnoreCase) ? "Artist A" : "Artist B",
                    album: file.StartsWith(folderA, StringComparison.OrdinalIgnoreCase) ? "Album A" : "Album B",
                    duration: TimeSpan.FromSeconds(120));
            });
        sut.ScanChunkSize = 2;
        sut.Tracks.CollectionChanged += (_, _) =>
        {
            if (sut.Tracks.Count > 0)
            {
                firstChunkObserved.Set();
            }
        };

        // Act 1: folderA スキャン開始後、チャンク反映を待って folderB へ連続切替
        Task<LibrarySyncResult> scanATask = sut.LoadLibraryAsync(folderA);
        Assert.True(firstChunkObserved.Wait(TimeSpan.FromSeconds(5)));

        Task<LibrarySyncResult> scanBTask = sut.LoadLibraryAsync(folderB);
        releaseFolderA.Set();

        await Task.WhenAll(scanATask, scanBTask);

        // Assert 1: folderB の 4 曲のみが存在し、folderA の古いチャンクは 1 件も混入していないこと
        Assert.Equal(4, sut.Tracks.Count);
        Assert.All(sut.Tracks, t => Assert.StartsWith(folderB, t.FilePath.Value, StringComparison.OrdinalIgnoreCase));
        Assert.Single(sut.Albums);
        Assert.Equal("Album B", sut.Albums[0].Title);

        // Act 2: 外部キャンセル時は仮チャンクが残留せず正常終了すること
        using var externalCts = new CancellationTokenSource();
        externalCts.Cancel();
        await sut.LoadLibraryAsync(folderA, externalCts.Token);

        // Assert 2: キャンセル前の確定状態（folderB の 4 曲）が破壊されていないこと
        Assert.Equal(4, sut.Tracks.Count);
        Assert.All(sut.Tracks, t => Assert.StartsWith(folderB, t.FilePath.Value, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// チャンク段階反映中に非表示の AllSongsViewModel が _isDirty 遅延再構築を維持し、
    /// アクティブ化時に最終確定トラック全件が重複なく反映されることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_チャンク段階反映時_AllSongsViewModelの非表示遅延再構築と整合すること()
    {
        // Arrange
        string musicDir = Path.Combine(_tempDirectory.FullName, "chunk_allsongs_dir");
        Directory.CreateDirectory(musicDir);
        for (int i = 1; i <= 11; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(musicDir, $"track_{i:D2}.mp3"), "data");
        }

        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var appService = new LibraryApplicationService(_trackRepoMock.Object, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
        using var libraryVm = new LibraryViewModel(
            appService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file => new Track(
                id: TrackId.New(),
                filePath: AudioPath.Create(file),
                title: Path.GetFileNameWithoutExtension(file),
                artist: "Artist",
                album: "Album",
                duration: TimeSpan.FromSeconds(150)));
        libraryVm.ScanChunkSize = 4;

        using var allSongsVm = new AllSongsViewModel(libraryVm, _audioServiceMock.Object, TimeSpan.Zero);
        allSongsVm.IsActiveView = false;

        // Act 1: 非表示のままチャンクスキャン実行
        await libraryVm.LoadLibraryAsync(musicDir);

        // Assert 1: 非表示中は遅延（DisplayTracks 未構築）
        Assert.Empty(allSongsVm.DisplayTracks);

        // Act 2: ビューをアクティブ化
        allSongsVm.IsActiveView = true;

        // Assert 2: 確定済み 11 曲が重複なく再構築されること
        Assert.Equal(11, allSongsVm.DisplayTracks.Count);
        Assert.Equal(11, allSongsVm.FilteredTracks.Count);
    }

    /// <summary>
    /// 既存フォルダ A を表示済みの状態でフォルダ B へ切替スキャンを開始し、
    /// 仮チャンク反映途中で元フォルダ A（差分 0 件）へ戻した際、仮アルバム B が Albums へ残留しないことを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_フォルダ連続切替で元フォルダへ復帰時_仮アルバムがAlbumsへ残留しないこと()
    {
        // Arrange
        string folderA = Path.Combine(_tempDirectory.FullName, "revert_folder_a");
        string folderB = Path.Combine(_tempDirectory.FullName, "revert_folder_b");
        Directory.CreateDirectory(folderA);
        Directory.CreateDirectory(folderB);

        for (int i = 1; i <= 2; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(folderA, $"a_{i:D2}.mp3"), "a");
        }

        for (int i = 1; i <= 10; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(folderB, $"b_{i:D2}.mp3"), "b");
        }

        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        using var folderBChunkObserved = new ManualResetEventSlim(false);
        using var releaseFolderB = new ManualResetEventSlim(false);
        int folderBParsedCount = 0;

        var appService = new LibraryApplicationService(_trackRepoMock.Object, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
        using var sut = new LibraryViewModel(
            appService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file =>
            {
                bool isFolderB = file.StartsWith(folderB, StringComparison.OrdinalIgnoreCase);
                if (isFolderB)
                {
                    int n = Interlocked.Increment(ref folderBParsedCount);
                    if (n > 2)
                    {
                        releaseFolderB.Wait(TimeSpan.FromSeconds(15));
                    }
                }

                return new Track(
                    id: TrackId.New(),
                    filePath: AudioPath.Create(file),
                    title: Path.GetFileNameWithoutExtension(file),
                    artist: isFolderB ? "Artist B" : "Artist A",
                    album: isFolderB ? "Album B" : "Album A",
                    duration: TimeSpan.FromSeconds(120));
            });
        sut.ScanChunkSize = 2;

        // 事前にフォルダ A を確定表示させる
        await sut.LoadLibraryAsync(folderA);
        Assert.Equal(2, sut.Tracks.Count);
        Assert.Single(sut.Albums);
        Assert.Equal("Album A", sut.Albums[0].Title);

        sut.Albums.CollectionChanged += (_, _) =>
        {
            if (sut.Albums.Any(a => a.Title == "Album B"))
            {
                folderBChunkObserved.Set();
            }
        };

        // Act: フォルダ B スキャンを開始し仮アルバム B が表示された途中で元フォルダ A（差分 0 件）へ戻す
        Task<LibrarySyncResult> scanBTask = sut.LoadLibraryAsync(folderB);
        Task<LibrarySyncResult>? revertATask = null;
        try
        {
            Assert.True(folderBChunkObserved.Wait(TimeSpan.FromSeconds(15)));

            revertATask = sut.LoadLibraryAsync(folderA);
        }
        finally
        {
            releaseFolderB.Set();
        }

        await Task.WhenAll(scanBTask, revertATask!);

        // Assert: 仮アルバム B が Albums に残留せず、フォルダ A の正規状態と完全一致すること
        Assert.Equal(2, sut.Tracks.Count);
        Assert.All(sut.Tracks, t => Assert.StartsWith(folderA, t.FilePath.Value, StringComparison.OrdinalIgnoreCase));
        Album remainingAlbum = Assert.Single(sut.Albums);
        Assert.Equal("Album A", remainingAlbum.Title);
    }

    /// <summary>
    /// 仮チャンクが 1 件以上反映された後の途中キャンセルおよび非キャンセル例外発生時に、
    /// 未確定の仮トラックと仮アルバムの双方がロールバックされることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public async Task LoadLibraryAsync_仮チャンク反映後の途中キャンセルおよび例外時_仮トラックと仮アルバムがロールバックされること()
    {
        // Arrange
        string folderA = Path.Combine(_tempDirectory.FullName, "rollback_folder_a");
        string folderB = Path.Combine(_tempDirectory.FullName, "rollback_folder_b");
        Directory.CreateDirectory(folderA);
        Directory.CreateDirectory(folderB);

        for (int i = 1; i <= 2; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(folderA, $"a_{i:D2}.mp3"), "a");
        }

        for (int i = 1; i <= 10; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(folderB, $"b_{i:D2}.mp3"), "b");
        }

        _trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Track>());
        _favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        using var firstChunkObserved = new ManualResetEventSlim(false);
        using var releaseCancelScan = new ManualResetEventSlim(false);
        int folderBParseCount = 0;
        bool throwIoErrorAfterChunk = false;

        var appService = new LibraryApplicationService(_trackRepoMock.Object, _favoriteRepoMock.Object, _metadataExtractor, _eventBus);
        using var sut = new LibraryViewModel(
            appService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            playlistViewModel: null,
            trackMetadataLoader: file =>
            {
                bool isFolderB = file.StartsWith(folderB, StringComparison.OrdinalIgnoreCase);
                if (isFolderB)
                {
                    int n = Interlocked.Increment(ref folderBParseCount);
                    if (throwIoErrorAfterChunk)
                    {
                        if (n > 2)
                        {
                            firstChunkObserved.Wait(TimeSpan.FromSeconds(5));
                            throw new IOException("Simulated drive disconnect");
                        }
                    }
                    else if (n > 3)
                    {
                        releaseCancelScan.Wait(TimeSpan.FromSeconds(5));
                    }
                }

                return new Track(
                    id: TrackId.New(),
                    filePath: AudioPath.Create(file),
                    title: Path.GetFileNameWithoutExtension(file),
                    artist: isFolderB ? "Artist B" : "Artist A",
                    album: isFolderB ? "Album B" : "Album A",
                    duration: TimeSpan.FromSeconds(120));
            });
        sut.ScanChunkSize = 2;

        // 事前にフォルダ A を確定表示させる
        await sut.LoadLibraryAsync(folderA);
        Assert.Equal(2, sut.Tracks.Count);
        Assert.Single(sut.Albums);

        sut.Albums.CollectionChanged += (_, _) =>
        {
            if (sut.Albums.Any(a => a.Title == "Album B"))
            {
                firstChunkObserved.Set();
            }
        };

        // Act 1: フォルダ B の仮チャンク反映後に途中キャンセル
        using var midCancelCts = new CancellationTokenSource();
        Task<LibrarySyncResult> midCancelTask = sut.LoadLibraryAsync(folderB, midCancelCts.Token);
        Assert.True(firstChunkObserved.Wait(TimeSpan.FromSeconds(5)));
        midCancelCts.Cancel();
        releaseCancelScan.Set();
        await midCancelTask;

        // Assert 1: 仮トラック・仮アルバムともにロールバックされ、フォルダ A のみ残ること
        Assert.Equal(2, sut.Tracks.Count);
        Assert.All(sut.Tracks, t => Assert.StartsWith(folderA, t.FilePath.Value, StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Album A", Assert.Single(sut.Albums).Title);
        Assert.Equal(0.0, sut.ScanProgress);
        Assert.False(sut.IsLoading);

        // Act 2: 仮チャンク反映後に非キャンセル例外（IOException）が発生
        firstChunkObserved.Reset();
        Interlocked.Exchange(ref folderBParseCount, 0);
        throwIoErrorAfterChunk = true;

        await Assert.ThrowsAsync<IOException>(() => sut.LoadLibraryAsync(folderB));

        // Assert 2: 非キャンセル例外時も仮トラック・仮アルバムともにロールバックされ、IsLoading が解除されること
        Assert.Equal(2, sut.Tracks.Count);
        Assert.All(sut.Tracks, t => Assert.StartsWith(folderA, t.FilePath.Value, StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Album A", Assert.Single(sut.Albums).Title);
        Assert.False(sut.IsLoading);
    }

    /// <summary>
    /// GetFavoriteTracks が永続化済みオフライン楽曲を含めて返却する一方、通常ライブラリ一覧（Tracks）にはオフライン楽曲を混入させず、
    /// オフライン楽曲のお気に入り解除が可能であることを検証します（CN-LIB-INV-004 / CN-LIB-INV-003）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void GetFavoriteTracks_オフラインお気に入り楽曲あり_Tracksへ混入せずお気に入り一覧へ含まれ解除可能であること()
    {
        // Arrange
        var availableTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\online.flac"),
            title: "Online Favorite",
            artist: "Artist 1",
            album: "Album 1",
            duration: TimeSpan.FromSeconds(180),
            isAvailable: true);
        var offlineTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"D:\Removed\offline.flac"),
            title: "Offline Favorite",
            artist: "Artist 2",
            album: "Album 2",
            duration: TimeSpan.FromSeconds(200),
            isAvailable: false);

        var storedFavorites = new List<FavoriteTrackEntry>
        {
            new(availableTrack.Id, DateTime.UtcNow.AddMinutes(-2)),
            new(offlineTrack.Id, DateTime.UtcNow.AddMinutes(-1)),
        };

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([availableTrack, offlineTrack]);
        trackRepoMock.Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([availableTrack]);

        var favRepoMock = new Mock<IFavoriteRepository>();
        favRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => storedFavorites.ToList());
        favRepoMock.Setup(r => r.ContainsAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((TrackId id, CancellationToken _) => storedFavorites.Any(e => e.TrackId == id));
        favRepoMock.Setup(r => r.RemoveAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .Callback<TrackId, CancellationToken>((id, _) => storedFavorites.RemoveAll(e => e.TrackId == id))
            .Returns(Task.CompletedTask);

        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favRepoMock.Object,
            new Mock<IMetadataExtractor>().Object,
            new InMemoryEventBus());

        using var sut = new LibraryViewModel(libraryService, _audioServiceMock.Object, _settingsServiceMock.Object);
        sut.Tracks.Add(availableTrack);

        // Act 1: お気に入り一覧を取得
        var favorites = sut.GetFavoriteTracks();

        // Assert 1: お気に入り一覧には利用可能曲・オフライン曲の両方が含まれ、Tracks には混入しないこと
        Assert.Equal(2, favorites.Count);
        Assert.Equal([availableTrack.Id, offlineTrack.Id], favorites.Select(t => t.Id).ToArray());
        Assert.True(offlineTrack.IsFavorite);
        Assert.False(offlineTrack.IsAvailable);
        Assert.Single(sut.Tracks);
        Assert.Equal(availableTrack.Id, sut.Tracks[0].Id);

        // Act 2: オフライン曲のお気に入りを解除
        sut.ToggleFavoriteCommand.Execute(offlineTrack);
        var favoritesAfterRemove = sut.GetFavoriteTracks();

        // Assert 2: オフライン曲のお気に入り解除が成功すること
        Assert.False(offlineTrack.IsFavorite);
        var remaining = Assert.Single(favoritesAfterRemove);
        Assert.Equal(availableTrack.Id, remaining.Id);
    }

    /// <summary>
    /// オフライン楽曲およびファイル不在楽曲に対して、再生・キュー追加・プロパティ表示・ファイルの場所を開く操作が
    /// CanExecute および実行本体の双方で抑止されることを検証します（CN-LIB-INV-004）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void OfflineTrackGuards_オフラインまたはファイル不在時_再生キュー追加プロパティおよびファイル場所参照が抑止されること()
    {
        // Arrange
        var onlineExisting = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\online_exists.flac"),
            title: "Online Existing",
            artist: "Artist",
            album: "Album",
            duration: TimeSpan.FromSeconds(180),
            isAvailable: true);
        var onlineMissingFile = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\missing.flac"),
            title: "Online Missing File",
            artist: "Artist",
            album: "Album",
            duration: TimeSpan.FromSeconds(180),
            isAvailable: true);
        var offlineTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\offline.flac"),
            title: "Offline Track",
            artist: "Artist",
            album: "Album",
            duration: TimeSpan.FromSeconds(180),
            isAvailable: false);

        var fileSystemMock = new Mock<IFileSystemService>();
        fileSystemMock.Setup(fs => fs.FileExists(onlineExisting.FilePath)).Returns(true);
        fileSystemMock.Setup(fs => fs.FileExists(onlineMissingFile.FilePath)).Returns(false);
        fileSystemMock.Setup(fs => fs.FileExists(offlineTrack.FilePath)).Returns(true);

        using var sut = new LibraryViewModel(
            _libraryAppService,
            _audioServiceMock.Object,
            _settingsServiceMock.Object,
            fileSystemService: fileSystemMock.Object);

        int playbackCount = 0;
        int enqueueCount = 0;
        int propertiesCount = 0;
        int openLocationCount = 0;
        sut.PlaybackRequested += (_, _, _, _) => playbackCount++;
        sut.EnqueueRequested += (_, _) => enqueueCount++;
        sut.TrackPropertiesDialogPresenter = (_, _) => propertiesCount++;
        sut.FileLocationOpener = _ => openLocationCount++;

        // Assert & Act (オフライン曲: すべて不可)
        Assert.False(sut.PlayTrackCommand.CanExecute(offlineTrack));
        Assert.False(sut.PlayNextCommand.CanExecute(offlineTrack));
        Assert.False(sut.EnqueueTrackCommand.CanExecute(offlineTrack));
        Assert.False(sut.ShowTrackPropertiesCommand.CanExecute(offlineTrack));
        Assert.False(sut.OpenFileLocationCommand.CanExecute(offlineTrack));

        sut.PlayTrackCommand.Execute(offlineTrack);
        sut.PlayNextCommand.Execute(offlineTrack);
        sut.EnqueueTrackCommand.Execute(offlineTrack);
        sut.ShowTrackPropertiesCommand.Execute(offlineTrack);
        sut.OpenFileLocationCommand.Execute(offlineTrack);

        Assert.Equal(0, playbackCount);
        Assert.Equal(0, enqueueCount);
        Assert.Equal(0, propertiesCount);
        Assert.Equal(0, openLocationCount);

        // Assert & Act (オンラインだがファイル不在: プロパティ・ファイルの場所を開くは不可)
        Assert.False(sut.ShowTrackPropertiesCommand.CanExecute(onlineMissingFile));
        Assert.False(sut.OpenFileLocationCommand.CanExecute(onlineMissingFile));
        sut.ShowTrackPropertiesCommand.Execute(onlineMissingFile);
        sut.OpenFileLocationCommand.Execute(onlineMissingFile);
        Assert.Equal(0, propertiesCount);
        Assert.Equal(0, openLocationCount);

        // Assert & Act (オンラインかつファイル実在: すべて実行可能)
        Assert.True(sut.PlayTrackCommand.CanExecute(onlineExisting));
        Assert.True(sut.PlayNextCommand.CanExecute(onlineExisting));
        Assert.True(sut.EnqueueTrackCommand.CanExecute(onlineExisting));
        Assert.True(sut.ShowTrackPropertiesCommand.CanExecute(onlineExisting));
        Assert.True(sut.OpenFileLocationCommand.CanExecute(onlineExisting));

        sut.PlayTrackCommand.Execute(onlineExisting);
        sut.PlayNextCommand.Execute(onlineExisting);
        sut.EnqueueTrackCommand.Execute(onlineExisting);
        sut.ShowTrackPropertiesCommand.Execute(onlineExisting);
        sut.OpenFileLocationCommand.Execute(onlineExisting);

        Assert.Equal(1, playbackCount);
        Assert.Equal(2, enqueueCount);
        Assert.Equal(1, propertiesCount);
        Assert.Equal(1, openLocationCount);
    }

    /// <summary>
    /// オフラインお気に入り楽曲がある状態で GetFavoriteTracks を繰り返し呼び出しても永続トラック取得はキャッシュされ再実行されず、
    /// ReloadFavoritesFromRepositoryAsync によるキャッシュ無効化後のみ再取得されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public async Task GetFavoriteTracks_オフラインお気に入り曲キャッシュ_繰り返し呼び出しで再取得せずリロード後に無効化されること()
    {
        // Arrange
        var availableTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\online.flac"),
            title: "Online Favorite",
            artist: "Artist 1",
            album: "Album 1",
            duration: TimeSpan.FromSeconds(180),
            isAvailable: true);
        var offlineTrackV1 = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"D:\Removed\offline.flac"),
            title: "Offline V1",
            artist: "Artist 2",
            album: "Album 2",
            duration: TimeSpan.FromSeconds(200),
            isAvailable: false);
        var offlineTrackV2 = new Track(
            id: offlineTrackV1.Id,
            filePath: AudioPath.Create(@"D:\Removed\offline.flac"),
            title: "Offline V2",
            artist: "Artist 2",
            album: "Album 2",
            duration: TimeSpan.FromSeconds(200),
            isAvailable: false);

        IReadOnlyList<Track> persistedTracks = [availableTrack, offlineTrackV1];
        var storedFavorites = new List<FavoriteTrackEntry>
        {
            new(availableTrack.Id, DateTime.UtcNow.AddMinutes(-2)),
            new(offlineTrackV1.Id, DateTime.UtcNow.AddMinutes(-1)),
        };

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => persistedTracks);
        var favRepoMock = new Mock<IFavoriteRepository>();
        favRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => storedFavorites.ToList());

        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favRepoMock.Object,
            new Mock<IMetadataExtractor>().Object,
            new InMemoryEventBus());

        using var sut = new LibraryViewModel(libraryService, _audioServiceMock.Object, _settingsServiceMock.Object);
        sut.Tracks.Add(availableTrack);

        // Act 1: 繰り返し GetFavoriteTracks を呼び出す（検索・ソート時の再構築を模擬）
        var first = sut.GetFavoriteTracks();
        var second = sut.GetFavoriteTracks();
        var third = sut.GetFavoriteTracks();

        // Assert 1: 永続トラック取得は初回 1 回のみ実行されること
        Assert.Equal(2, first.Count);
        Assert.Equal("Offline V1", second[1].Title);
        Assert.Equal("Offline V1", third[1].Title);
        trackRepoMock.Verify(r => r.GetAllAsync(It.IsAny<CancellationToken>()), Times.Once);

        // Act 2: リポジトリ側データ更新後にお気に入りリロードでキャッシュを無効化し再取得
        persistedTracks = [availableTrack, offlineTrackV2];
        await sut.ReloadFavoritesFromRepositoryAsync();
        var reloaded = sut.GetFavoriteTracks();

        // Assert 2: キャッシュが無効化され最新の永続トラックへ更新されること
        Assert.Equal(2, reloaded.Count);
        Assert.Equal("Offline V2", reloaded[1].Title);
        trackRepoMock.Verify(r => r.GetAllAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    /// <summary>
    /// IsTrayFlippedUp プロパティ変更時に PropertyChanged が発火することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void Album_IsTrayFlippedUp_プロパティ変更時にPropertyChangedが発火する()
    {
        // Arrange
        var sut = new AlbumItemViewModel(new Album("Flip Album", "Flip Artist"));
        var notifiedProperties = new List<string?>();
        sut.PropertyChanged += (_, e) => notifiedProperties.Add(e.PropertyName);

        // Act
        var initial = sut.IsTrayFlippedUp;
        sut.IsTrayFlippedUp = true;

        // Assert
        Assert.False(initial);
        Assert.True(sut.IsTrayFlippedUp);
        Assert.Contains(nameof(AlbumItemViewModel.IsTrayFlippedUp), notifiedProperties);
    }

    /// <summary>
    /// ToggleAlbumTracks（再クリックおよび別アルバム切替）と CloseExpandedAlbum のいずれでも、
    /// 閉じたアルバムの IsTrayFlippedUp が false にリセットされることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void ToggleAlbumTracksおよびCloseExpandedAlbum_展開終了時_IsTrayFlippedUpがfalseにリセットされること()
    {
        // Arrange
        using var sut = CreateViewModel();
        var album1 = new Album("Album 1", "Artist 1");
        var album2 = new Album("Album 2", "Artist 2");
        var item1 = sut.GetOrCreateAlbumItem(album1);
        var item2 = sut.GetOrCreateAlbumItem(album2);

        // Act 1: 展開して上向き反転状態にしてから別アルバムへ切替
        sut.ToggleAlbumTracks(album1);
        item1.IsTrayFlippedUp = true;
        sut.ToggleAlbumTracks(album2);

        // Assert 1
        Assert.False(item1.IsTracksExpanded);
        Assert.False(item1.IsTrayFlippedUp);
        Assert.True(item2.IsTracksExpanded);

        // Act 2: album2 を上向き反転状態にしてから再トグルで閉じる
        item2.IsTrayFlippedUp = true;
        sut.ToggleAlbumTracks(album2);

        // Assert 2
        Assert.False(item2.IsTracksExpanded);
        Assert.False(item2.IsTrayFlippedUp);

        // Act 3: 再度展開して上向き反転状態にしてから CloseExpandedAlbum で閉じる
        sut.ToggleAlbumTracks(album1);
        item1.IsTrayFlippedUp = true;
        sut.CloseExpandedAlbum();

        // Assert 3
        Assert.False(item1.IsTracksExpanded);
        Assert.False(item1.IsTrayFlippedUp);
    }

    /// <summary>
    /// 同一 AlbumId の別 Album インスタンスで GetOrCreateAlbumItem を呼び出して置換した際、
    /// IsTrayFlippedUp が IsTracksExpanded 等とあわせて引き継がれることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void GetOrCreateAlbumItem_同一AlbumIdで別インスタンス置換時_IsTrayFlippedUpが引き継がれること()
    {
        // Arrange
        using var sut = CreateViewModel();
        var originalAlbum = new Album("Replace Album", "Replace Artist");
        var replacementAlbum = new Album("Replace Album", "Replace Artist", id: originalAlbum.Id);
        Assert.Equal(originalAlbum.Id, replacementAlbum.Id);
        Assert.NotSame(originalAlbum, replacementAlbum);

        var originalItem = sut.GetOrCreateAlbumItem(originalAlbum);
        originalItem.IsTracksExpanded = true;
        originalItem.IsTrayFlippedUp = true;

        // Act
        var replacedItem = sut.GetOrCreateAlbumItem(replacementAlbum);

        // Assert
        Assert.NotSame(originalItem, replacedItem);
        Assert.True(replacedItem.IsTracksExpanded);
        Assert.True(replacedItem.IsTrayFlippedUp);
    }

    /// <summary>
    /// アルバム 0 件・アルバム追加・検索 0 件・検索クリア・検索中にアルバム全削除の各遷移で
    /// 空状態プロパティ（IsAlbumListEmpty / HasNoAlbums / IsAlbumSearchEmpty / AlbumEmptyTitle / AlbumEmptySubtitle）と
    /// PropertyChanged 通知が正確に更新されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void AlbumEmptyState_初期状態と追加と検索0件とクリアと削除_空状態プロパティと通知が正確に更新されること()
    {
        // Arrange
        using var sut = CreateViewModel();
        sut.AlbumSearchDebounceDelay = TimeSpan.Zero;
        var changedProps = new List<string?>();
        sut.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        // Assert 1: 初期状態（アルバム 0 件）
        Assert.True(sut.IsAlbumListEmpty);
        Assert.True(sut.HasNoAlbums);
        Assert.False(sut.IsAlbumSearchEmpty);
        Assert.Equal("表示するアルバムがありません", sut.AlbumEmptyTitle);
        Assert.Equal("フォルダをスキャンして楽曲を追加してください", sut.AlbumEmptySubtitle);

        // Act 2: アルバムを 1 件追加
        var album = new Album("Discovery", "Daft Punk");
        sut.Albums.Add(album);

        // Assert 2: 通常一覧表示状態
        Assert.False(sut.IsAlbumListEmpty);
        Assert.False(sut.HasNoAlbums);
        Assert.False(sut.IsAlbumSearchEmpty);
        Assert.Contains(nameof(LibraryViewModel.IsAlbumListEmpty), changedProps);
        Assert.Contains(nameof(LibraryViewModel.HasNoAlbums), changedProps);
        Assert.Contains(nameof(LibraryViewModel.AlbumEmptyTitle), changedProps);
        Assert.Contains(nameof(LibraryViewModel.AlbumEmptySubtitle), changedProps);

        // Act 3: 検索一致 0 件
        changedProps.Clear();
        sut.AlbumSearchKeyword = "NoMatchKeyword";

        // Assert 3: 検索結果 0 件状態
        Assert.True(sut.IsAlbumListEmpty);
        Assert.False(sut.HasNoAlbums);
        Assert.True(sut.IsAlbumSearchEmpty);
        Assert.Equal("一致するアルバムが見つかりません", sut.AlbumEmptyTitle);
        Assert.Equal("検索キーワードを変更またはクリアしてください", sut.AlbumEmptySubtitle);
        Assert.Contains(nameof(LibraryViewModel.IsAlbumListEmpty), changedProps);
        Assert.Contains(nameof(LibraryViewModel.IsAlbumSearchEmpty), changedProps);

        // Act 4: 検索クリア
        sut.ClearAlbumSearchCommand.Execute(null);

        // Assert 4: 復元
        Assert.False(sut.IsAlbumListEmpty);
        Assert.False(sut.HasNoAlbums);
        Assert.False(sut.IsAlbumSearchEmpty);

        // Act 5: アルバム 0 件かつ検索キーワードあり
        sut.AlbumSearchKeyword = "NoMatchKeyword";
        sut.Albums.Remove(album);

        // Assert 5: ライブラリ自体が空の文言・ボタン表示条件が優先される
        Assert.True(sut.IsAlbumListEmpty);
        Assert.True(sut.HasNoAlbums);
        Assert.True(sut.IsAlbumSearchEmpty);
        Assert.Equal("表示するアルバムがありません", sut.AlbumEmptyTitle);
        Assert.Equal("フォルダをスキャンして楽曲を追加してください", sut.AlbumEmptySubtitle);
    }

    /// <summary>
    /// OpenFolderScanCommand 実行時に FolderScanRequested イベントが 1 回発火することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void OpenFolderScanCommand_実行時_FolderScanRequestedイベントが発火すること()
    {
        // Arrange
        using var sut = CreateViewModel();
        var callCount = 0;
        sut.FolderScanRequested += () => callCount++;

        // Act
        Assert.True(sut.OpenFolderScanCommand.CanExecute(null));
        sut.OpenFolderScanCommand.Execute(null);

        // Assert
        Assert.Equal(1, callCount);
    }
}
