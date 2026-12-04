using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Presentation.ViewModels;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.ViewModels;

/// <summary>
/// <see cref="FavoritesViewModel"/> の検索・ソート・再生・リアルタイム同期・Empty State・破棄動作を検証する単体テスト。
/// </summary>
public class FavoritesViewModelTests
{
    private static (LibraryViewModel Library, Mock<IAudioService> AudioMock, List<FavoriteTrackEntry> StoredFavorites) CreateTestContext(
        IEnumerable<Track> tracks,
        IEnumerable<Track>? initialFavorites = null)
    {
        var trackRepoMock = new Mock<ITrackRepository>();
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        var metadataExtractorMock = new Mock<IMetadataExtractor>();
        var audioMock = new Mock<IAudioService>();
        var settingsMock = new Mock<ISettingsService>();
        var eventBus = new InMemoryEventBus();

        var storedFavorites = (initialFavorites ?? Array.Empty<Track>())
            .Select(t => FavoriteTrackEntry.FromTrack(t))
            .ToList();

        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(tracks.ToList());
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => storedFavorites.ToList());
        favoriteRepoMock.Setup(r => r.AddOrUpdateAsync(It.IsAny<FavoriteTrackEntry>(), It.IsAny<CancellationToken>()))
            .Callback<FavoriteTrackEntry, CancellationToken>((entry, _) => storedFavorites.Add(entry))
            .Returns(Task.CompletedTask);
        favoriteRepoMock.Setup(r => r.RemoveAsync(It.IsAny<Track>(), It.IsAny<CancellationToken>()))
            .Callback<Track, CancellationToken>((track, _) =>
                storedFavorites.RemoveAll(e => string.Equals(e.LastKnownFilePath, track.FilePath, StringComparison.OrdinalIgnoreCase)))
            .Returns(Task.CompletedTask);
        favoriteRepoMock.Setup(r => r.SaveAllAsync(It.IsAny<IReadOnlyList<FavoriteTrackEntry>>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<FavoriteTrackEntry>, CancellationToken>((entries, _) =>
            {
                storedFavorites.Clear();
                storedFavorites.AddRange(entries);
            })
            .Returns(Task.CompletedTask);
        settingsMock.Setup(s => s.LoadSettings()).Returns(new AppSettings());
        audioMock.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            metadataExtractorMock.Object,
            eventBus);

        var libraryVm = new LibraryViewModel(libraryService, audioMock.Object, settingsMock.Object);
        foreach (var track in tracks)
        {
            track.SetFavorite(storedFavorites.Any(e =>
                string.Equals(e.LastKnownFilePath, track.FilePath, StringComparison.OrdinalIgnoreCase)));
            libraryVm.Tracks.Add(track);
        }

        return (libraryVm, audioMock, storedFavorites);
    }

    private static Track CreateTrack(string title, string artist, string album, string genre, int seconds, string filePath)
    {
        return new Track
        {
            Title = title,
            Artist = artist,
            Album = album,
            Genre = genre,
            Duration = TimeSpan.FromSeconds(seconds),
            FilePath = filePath,
            Format = "FLAC",
        };
    }

    /// <summary>
    /// お気に入り楽曲のみが抽出され、連番・サマリー・Empty Stateが正しく構築されることを検証します。
    /// </summary>
    [Fact]
    public void RefreshTracks_お気に入り楽曲あり_お気に入りのみ抽出され連番とサマリーが更新されること()
    {
        // Arrange
        var fav1 = CreateTrack("Beta", "Artist B", "Album 1", "Rock", 180, @"C:\Music\fav1.flac");
        var fav2 = CreateTrack("Alpha", "Artist A", "Album 2", "Jazz", 120, @"C:\Music\fav2.flac");
        var nonFav = CreateTrack("Gamma", "Artist C", "Album 3", "Pop", 240, @"C:\Music\nonfav.flac");
        var (library, audioMock, _) = CreateTestContext([fav1, fav2, nonFav], [fav1, fav2]);
        using var sut = new FavoritesViewModel(library, audioMock.Object, TimeSpan.Zero);

        // Act
        sut.IsActiveView = true;

        // Assert
        Assert.Equal(2, sut.DisplayTracks.Count);
        Assert.Equal(1, sut.DisplayTracks[0].DisplayNumber);
        Assert.Same(fav1, sut.DisplayTracks[0].Track);
        Assert.Equal(2, sut.DisplayTracks[1].DisplayNumber);
        Assert.Same(fav2, sut.DisplayTracks[1].Track);
        Assert.Equal("全 2 曲 (5 分)", sut.SummaryText);
        Assert.False(sut.IsEmpty);
        Assert.False(sut.HasNoFavorites);
    }

    /// <summary>
    /// 検索フィルタとお気に入り0件時・検索結果0件時のEmpty State出し分けを検証します。
    /// </summary>
    [Fact]
    public void SearchKeyword_フィルタ適用とクリア_一致曲のみ表示されEmptyStateが適切に切り替わること()
    {
        // Arrange
        var fav1 = CreateTrack("Midnight Blue", "Miles", "Kind", "Jazz", 200, @"C:\Music\jazz.flac");
        var fav2 = CreateTrack("Sunrise", "Queen", "Day", "Rock", 180, @"C:\Music\rock.flac");
        var (library, audioMock, _) = CreateTestContext([fav1, fav2], [fav1, fav2]);
        using var sut = new FavoritesViewModel(library, audioMock.Object, TimeSpan.Zero);
        sut.IsActiveView = true;

        // Act & Assert: ジャンル一致
        sut.SearchKeyword = "Jazz";
        Assert.Single(sut.DisplayTracks);
        Assert.Same(fav1, sut.DisplayTracks[0].Track);
        Assert.False(sut.IsEmpty);

        // Act & Assert: 検索ヒット 0 件（お気に入り自体は存在）
        sut.SearchKeyword = "NotFoundKeyword";
        Assert.True(sut.IsEmpty);
        Assert.False(sut.HasNoFavorites);
        Assert.Equal("条件に一致するお気に入り楽曲がありません", sut.EmptyTitle);

        // Act & Assert: 検索クリア
        sut.ClearSearchCommand.Execute(null);
        Assert.Equal(string.Empty, sut.SearchKeyword);
        Assert.Equal(2, sut.DisplayTracks.Count);
        Assert.False(sut.IsEmpty);
    }

    /// <summary>
    /// お気に入りが 0 件の場合に未登録用の Empty State テキストが表示されることを検証します。
    /// </summary>
    [Fact]
    public void RefreshTracks_お気に入り0件_未登録用のEmptyStateが表示されること()
    {
        // Arrange
        var nonFav = CreateTrack("Normal", "Artist", "Album", "Pop", 180, @"C:\Music\normal.flac");
        var (library, audioMock, _) = CreateTestContext([nonFav], Array.Empty<Track>());
        using var sut = new FavoritesViewModel(library, audioMock.Object, TimeSpan.Zero);

        // Act
        sut.IsActiveView = true;

        // Assert
        Assert.True(sut.IsEmpty);
        Assert.True(sut.HasNoFavorites);
        Assert.Equal("お気に入りの楽曲がありません", sut.EmptyTitle);
        Assert.Equal("全 0 曲 (0 分)", sut.SummaryText);
    }

    /// <summary>
    /// ソート項目および昇降順切替コマンドにより並び順が正しく反映されることを検証します。
    /// </summary>
    [Fact]
    public void Sort_タイトルおよび昇降順切替_表示順序が正しく更新されること()
    {
        // Arrange
        var fav1 = CreateTrack("Zebra", "Artist B", "Album 2", "Rock", 300, @"C:\Music\z.flac");
        var fav2 = CreateTrack("Apple", "Artist A", "Album 1", "Jazz", 100, @"C:\Music\a.flac");
        var (library, audioMock, _) = CreateTestContext([fav1, fav2], [fav1, fav2]);
        using var sut = new FavoritesViewModel(library, audioMock.Object, TimeSpan.Zero);
        sut.IsActiveView = true;

        // Act: タイトル昇順
        sut.SelectedSortOption = "Title";
        Assert.Equal("Apple", sut.DisplayTracks[0].Track.Title);
        Assert.Equal("Zebra", sut.DisplayTracks[1].Track.Title);

        // Act: 降順へ切替
        sut.ToggleSortDirectionCommand.Execute(null);
        Assert.False(sut.IsAscending);
        Assert.Equal("Zebra", sut.DisplayTracks[0].Track.Title);
        Assert.Equal("Apple", sut.DisplayTracks[1].Track.Title);
    }

    /// <summary>
    /// 一括再生・シャッフル再生・個別再生・キュー追加・LRC生成イベントが正しく発火することを検証します。
    /// </summary>
    [Fact]
    public void PlaybackCommands_一括再生と個別操作_AudioServiceおよびイベントが正しく呼び出されること()
    {
        // Arrange
        var fav1 = CreateTrack("Song 1", "Artist 1", "Album 1", "Pop", 180, @"C:\Music\s1.flac");
        var fav2 = CreateTrack("Song 2", "Artist 2", "Album 2", "Pop", 200, @"C:\Music\s2.flac");
        var (library, audioMock, _) = CreateTestContext([fav1, fav2], [fav1, fav2]);
        using var sut = new FavoritesViewModel(library, audioMock.Object, TimeSpan.Zero);
        sut.IsActiveView = true;

        string? lastListName = null;
        bool? lastPlayNext = null;
        Track? lrcTrack = null;
        sut.PlaybackRequested += (_, _, name, _) => lastListName = name;
        sut.EnqueueRequested += (_, playNext) => lastPlayNext = playNext;
        sut.GenerateLrcRequested += track => lrcTrack = track;

        // Act
        sut.PlayAllCommand.Execute(null);
        Assert.Equal("お気に入り", lastListName);
        audioMock.Verify(a => a.PlayTrack(fav1), Times.Once);

        sut.ShufflePlayCommand.Execute(null);
        Assert.Equal("お気に入り（シャッフル）", lastListName);

        sut.PlayNextCommand.Execute(fav2);
        Assert.True(lastPlayNext);

        sut.EnqueueTrackCommand.Execute(fav2);
        Assert.False(lastPlayNext);

        sut.GenerateLrcCommand.Execute(fav1);
        Assert.Same(fav1, lrcTrack);
    }

    /// <summary>
    /// 他画面からのお気に入り追加・解除がリアルタイムに反映され、Dispose後は更新されないことを検証します。
    /// </summary>
    [Fact]
    public void FavoriteToggled_リアルタイム同期およびDispose後抑止_正しく反映されること()
    {
        // Arrange
        var track1 = CreateTrack("Track 1", "Artist", "Album", "Pop", 180, @"C:\Music\t1.flac");
        var track2 = CreateTrack("Track 2", "Artist", "Album", "Pop", 180, @"C:\Music\t2.flac");
        var (library, audioMock, _) = CreateTestContext([track1, track2], [track1]);
        var sut = new FavoritesViewModel(library, audioMock.Object, TimeSpan.Zero);
        sut.IsActiveView = true;
        Assert.Single(sut.DisplayTracks);

        // Act: 他画面からお気に入り追加
        library.ToggleFavoriteCommand.Execute(track2);

        // Assert
        Assert.Equal(2, sut.DisplayTracks.Count);

        // Act: お気に入り解除（確認なしで即時消去）
        sut.ToggleFavoriteCommand.Execute(track1);

        // Assert
        Assert.Single(sut.DisplayTracks);
        Assert.Same(track2, sut.DisplayTracks[0].Track);

        // Act: Dispose 後はイベントに反応しない
        sut.Dispose();
        library.ToggleFavoriteCommand.Execute(track1);
        Assert.Single(sut.DisplayTracks);
    }
}
