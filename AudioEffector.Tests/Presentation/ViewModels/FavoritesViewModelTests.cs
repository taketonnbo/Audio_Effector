using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Tests.Presentation.Helpers;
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
        favoriteRepoMock.Setup(r => r.AddAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .Callback<TrackId, CancellationToken>((trackId, _) =>
            {
                if (!storedFavorites.Any(e => e.TrackId == trackId))
                {
                    storedFavorites.Add(new FavoriteTrackEntry(trackId));
                }
            })
            .Returns(Task.CompletedTask);
        favoriteRepoMock.Setup(r => r.RemoveAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .Callback<TrackId, CancellationToken>((trackId, _) =>
                storedFavorites.RemoveAll(e => e.TrackId == trackId))
            .Returns(Task.CompletedTask);
        favoriteRepoMock.Setup(r => r.SaveAllAsync(It.IsAny<IReadOnlyList<FavoriteTrackEntry>>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<FavoriteTrackEntry>, CancellationToken>((entries, _) =>
            {
                storedFavorites.Clear();
                storedFavorites.AddRange(entries);
            })
            .Returns(Task.CompletedTask);
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        audioMock.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());

        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            metadataExtractorMock.Object,
            eventBus);

        var libraryVm = new LibraryViewModel(libraryService, audioMock.Object, settingsMock.Object);
        foreach (var track in tracks)
        {
            track.SetFavorite(storedFavorites.Any(e => e.TrackId == track.Id));
            libraryVm.Tracks.Add(track);
        }

        return (libraryVm, audioMock, storedFavorites);
    }

    private static Track CreateTrack(string title, string artist, string album, string genre, int seconds, string filePath, string format = "FLAC")
    {
        return new Track
        {
            Title = title,
            Artist = artist,
            Album = album,
            Genre = genre,
            Duration = TimeSpan.FromSeconds(seconds),
            FilePath = filePath,
            Format = format,
        };
    }

    /// <summary>
    /// お気に入り楽曲のみが抽出され、連番・サマリー・Empty Stateが正しく構築されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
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
        Assert.Same(fav1, sut.DisplayTracks[0].Model);
        Assert.Equal(2, sut.DisplayTracks[1].DisplayNumber);
        Assert.Same(fav2, sut.DisplayTracks[1].Model);
        Assert.Equal("全 2 曲 (5 分)", sut.SummaryText);
        Assert.False(sut.IsEmpty);
        Assert.False(sut.HasNoFavorites);
    }

    /// <summary>
    /// 検索フィルタとお気に入り0件時・検索結果0件時のEmpty State出し分けを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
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
        Assert.Same(fav1, sut.DisplayTracks[0].Model);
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
    [Trait("Category", "Unit")]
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
    [Trait("Category", "Unit")]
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
    [Trait("Category", "Unit")]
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
        audioMock.Verify(
            a => a.PlayPlaylistAsync(
                It.Is<IReadOnlyList<Track>>(l => l.Count == 2),
                fav1,
                null,
                null,
                "お気に入り",
                0,
                It.IsAny<CancellationToken>()),
            Times.Once);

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
    [Trait("Category", "Unit")]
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
        Assert.Same(track2, sut.DisplayTracks[0].Model);

        // Act: Dispose 後はイベントに反応しない
        sut.Dispose();
        library.ToggleFavoriteCommand.Execute(track1);
        Assert.Single(sut.DisplayTracks);
    }

    /// <summary>
    /// 非表示状態（IsActiveView = false）でお気に入り変更が発生した場合は再構築を遅延し、
    /// 表示遷移時（IsActiveView = true）に 1 回のみ最新一覧が反映されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void IsActiveView_非表示中の変更_再構築を遅延し表示遷移時に1回だけ一括反映されること()
    {
        // Arrange
        var track1 = CreateTrack("Song A", "Artist", "Album", "Pop", 180, @"C:\Music\a.flac");
        var track2 = CreateTrack("Song B", "Artist", "Album", "Pop", 180, @"C:\Music\b.flac");
        var (library, audioMock, _) = CreateTestContext([track1, track2], Array.Empty<Track>());
        using var sut = new FavoritesViewModel(library, audioMock.Object, TimeSpan.Zero);
        int resetCount = 0;
        sut.DisplayTracks.CollectionChanged += (_, _) => resetCount++;

        // Act 1: 非表示中はお気に入りを追加しても再構築されない
        library.ToggleFavoriteCommand.Execute(track1);
        library.ToggleFavoriteCommand.Execute(track2);
        int countWhileHidden = sut.DisplayTracks.Count;
        int resetsWhileHidden = resetCount;

        // Act 2: 表示遷移時に 1 回だけ一括反映される
        sut.IsActiveView = true;

        // Assert
        Assert.Equal(0, countWhileHidden);
        Assert.Equal(0, resetsWhileHidden);
        Assert.Equal(2, sut.DisplayTracks.Count);
        Assert.Equal(1, resetCount);
    }

    /// <summary>
    /// 実 FavoritesView に FavoritesViewModel をバインドした際に、XAML バインディングエラーが 0 件であることを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void FavoritesView_実ビューへのバインド_バインディングエラーが0件であること()
    {
        Exception? threadEx = null;
        var thread = new Thread(() =>
        {
            try
            {
                if (System.Windows.Application.Current == null)
                {
                    _ = new System.Windows.Application();
                }

                // Arrange
                var appResources = System.Windows.Application.Current?.Resources;
                if (appResources != null)
                {
                    if (!appResources.Contains("BoolToVis"))
                    {
                        appResources["BoolToVis"] = new AudioEffector.Presentation.Converters.BoolToVisConverter();
                    }

                    if (!appResources.Contains("InvertBool"))
                    {
                        appResources["InvertBool"] = new AudioEffector.Presentation.Converters.InvertBoolConverter();
                    }
                }

                var fav1 = CreateTrack("Binding Test", "Artist", "Album", "Jazz", 210, string.Empty);
                var (library, audioMock, _) = CreateTestContext([fav1], [fav1]);
                using var sut = new FavoritesViewModel(library, audioMock.Object, TimeSpan.Zero);
                sut.IsActiveView = true;

                using var listener = new AudioEffector.Tests.Presentation.Diagnostics.BindingErrorTraceListener();
                var view = new AudioEffector.Presentation.Views.FavoritesView();
                view.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml"),
                });
                view.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/ScrollBarResources.xaml"),
                });
                view.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/CommonControlStyles.xaml"),
                });
                view.DataContext = sut;

                var hostWindow = new System.Windows.Window
                {
                    DataContext = new
                    {
                        IsSelectionMode = false,
                        DeviceBrowser = new { IsTransferring = false },
                    },
                    Content = view,
                };

                // Act
                hostWindow.Measure(new System.Windows.Size(900, 600));
                hostWindow.Arrange(new System.Windows.Rect(0, 0, 900, 600));
                hostWindow.UpdateLayout();

                // Assert
                Assert.False(listener.HasErrors, $"FavoritesView でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
                Assert.Empty(listener.Errors);
            }
            catch (Exception ex)
            {
                threadEx = ex;
            }
            finally
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (threadEx != null)
        {
            throw threadEx;
        }
    }

    /// <summary>
    /// SortByColumnCommand に 6 カラムのキーを指定した際、対象カラムの昇順へ切り替わり SelectedSortOptionItem と同期することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData("Title", "タイトル")]
    [InlineData("Artist", "アーティスト")]
    [InlineData("Album", "アルバム")]
    [InlineData("Duration", "時間")]
    [InlineData("Format", "形式")]
    [InlineData("Genre", "ジャンル")]
    public void SortByColumnCommand_6カラムそれぞれの指定時_対象カラム昇順へ切り替わりツールバー選択項目と同期する(
        string sortKey,
        string expectedDisplayName)
    {
        // Arrange
        // 6 カラムすべてで互いに異なる昇順順序となるようデータを構成する
        var trackC = CreateTrack("Charlie", "Amy", "Moon", "Jazz", 300, @"C:\Music\c.flac", format: "AAC");
        var trackA = CreateTrack("Alpha", "Ken", "Sun", "Ambient", 240, @"C:\Music\a.flac", format: "WAV");
        var trackB = CreateTrack("Bravo", "Zed", "Earth", "Rock", 120, @"C:\Music\b.flac", format: "FLAC");
        var (library, audioMock, _) = CreateTestContext([trackC, trackA, trackB], [trackC, trackA, trackB]);
        using var sut = new FavoritesViewModel(library, audioMock.Object, TimeSpan.Zero);
        sut.IsActiveView = true;

        // Act
        sut.SortByColumnCommand.Execute(sortKey);

        // Assert
        Assert.Equal(sortKey, sut.SelectedSortOption);
        Assert.Equal(sortKey, sut.SelectedSortOptionItem.Key);
        Assert.Equal(expectedDisplayName, sut.SelectedSortOptionItem.DisplayName);
        Assert.True(sut.IsAscending);
        string[] expectedTitles = sortKey switch
        {
            "Title" => ["Alpha", "Bravo", "Charlie"],
            "Artist" => ["Charlie", "Alpha", "Bravo"],
            "Album" => ["Bravo", "Charlie", "Alpha"],
            "Duration" => ["Bravo", "Alpha", "Charlie"],
            "Format" => ["Charlie", "Bravo", "Alpha"],
            "Genre" => ["Alpha", "Charlie", "Bravo"],
            _ => throw new InvalidOperationException(),
        };
        Assert.Equal(expectedTitles, sut.FilteredTracks.Select(t => t.Title).ToArray());
    }

    /// <summary>
    /// 現在ソート中の同一カラムを SortByColumnCommand で再クリックした際、昇順と降順が交互に切り替わることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SortByColumnCommand_同一カラム再クリック時_昇順と降順が交互に切り替わる()
    {
        // Arrange
        var track1 = CreateTrack("Beta", "Artist", "Album", "Pop", 300, @"C:\Music\b.flac");
        var track2 = CreateTrack("Alpha", "Artist", "Album", "Pop", 120, @"C:\Music\a.flac");
        var (library, audioMock, _) = CreateTestContext([track1, track2], [track1, track2]);
        using var sut = new FavoritesViewModel(library, audioMock.Object, TimeSpan.Zero);
        sut.IsActiveView = true;
        sut.SortByColumnCommand.Execute("Duration");
        Assert.True(sut.IsAscending);
        Assert.Equal(["Alpha", "Beta"], sut.FilteredTracks.Select(t => t.Title).ToArray());

        // Act 1: 同一列再クリックで降順へ
        sut.SortByColumnCommand.Execute("Duration");
        var descendingTitles = sut.FilteredTracks.Select(t => t.Title).ToArray();
        bool isAscendingAfterSecondClick = sut.IsAscending;

        // Act 2: 再クリックで昇順へ戻る
        sut.SortByColumnCommand.Execute("Duration");
        var ascendingTitles = sut.FilteredTracks.Select(t => t.Title).ToArray();
        bool isAscendingAfterThirdClick = sut.IsAscending;

        // Assert
        Assert.False(isAscendingAfterSecondClick);
        Assert.Equal(["Beta", "Alpha"], descendingTitles);
        Assert.True(isAscendingAfterThirdClick);
        Assert.Equal(["Alpha", "Beta"], ascendingTitles);
    }

    /// <summary>
    /// 降順ソート中に別カラムへ切り替えた際、昇順へリセットされつつ FilteredTracks の再構築が 1 回のみ実行されることを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void SortByColumnCommand_降順から別カラムへ切替時_昇順へリセットされ再構築が1回のみ実行される()
    {
        // Arrange
        var track1 = CreateTrack("Beta", "Zed", "Album", "Pop", 180, @"C:\Music\b.flac");
        var track2 = CreateTrack("Alpha", "Amy", "Album", "Pop", 180, @"C:\Music\a.flac");
        var (library, audioMock, _) = CreateTestContext([track1, track2], [track1, track2]);
        using var sut = new FavoritesViewModel(library, audioMock.Object, TimeSpan.Zero);
        sut.IsActiveView = true;
        sut.SelectedSortOption = "Title";
        sut.IsAscending = false;
        int refreshCount = 0;
        sut.FilteredTracks.CollectionChanged += (_, _) => refreshCount++;

        // Act
        sut.SortByColumnCommand.Execute("Artist");

        // Assert
        Assert.Equal("Artist", sut.SelectedSortOption);
        Assert.True(sut.IsAscending);
        Assert.Equal(1, refreshCount);
        Assert.Equal(["Alpha", "Beta"], sut.FilteredTracks.Select(t => t.Title).ToArray());
    }

    /// <summary>
    /// SortByColumnCommand に未知キー・空文字・null が渡された場合、例外を送出せず既存のソート状態を維持することを検証します。
    /// </summary>
    [Trait("Category", "Unit")]
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Unknown")]
    [InlineData("Bitrate")]
    public void SortByColumnCommand_不正キーまたはnull指定時_例外を送出せず既存状態を維持する(string? invalidKey)
    {
        // Arrange
        var track1 = CreateTrack("Beta", "Artist", "Album", "Rock", 180, @"C:\Music\b.flac");
        var track2 = CreateTrack("Alpha", "Artist", "Album", "Jazz", 180, @"C:\Music\a.flac");
        var (library, audioMock, _) = CreateTestContext([track1, track2], [track1, track2]);
        using var sut = new FavoritesViewModel(library, audioMock.Object, TimeSpan.Zero);
        sut.IsActiveView = true;
        sut.SelectedSortOption = "Genre";
        sut.IsAscending = false;
        int refreshCount = 0;
        sut.FilteredTracks.CollectionChanged += (_, _) => refreshCount++;

        // Act
        sut.SortByColumnCommand.Execute(invalidKey);

        // Assert
        Assert.Equal("Genre", sut.SelectedSortOption);
        Assert.False(sut.IsAscending);
        Assert.Equal(0, refreshCount);
    }

    /// <summary>
    /// FavoritesView の列ヘッダーボタン操作によりソート基準・方向インジケーターおよびツールバー SortComboBox が連動することを検証します。
    /// </summary>
    [Trait("Category", "Integration")]
    [Fact]
    public void FavoritesView_列ヘッダーボタン操作時_ソート状態とインジケーターおよびSortComboBoxが連動する()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var appResources = System.Windows.Application.Current?.Resources;
            if (appResources != null)
            {
                if (!appResources.Contains("BoolToVis"))
                {
                    appResources["BoolToVis"] = new AudioEffector.Presentation.Converters.BoolToVisConverter();
                }

                if (!appResources.Contains("InvertBool"))
                {
                    appResources["InvertBool"] = new AudioEffector.Presentation.Converters.InvertBoolConverter();
                }
            }

            var track1 = CreateTrack("Beta", "Zed", "Moon", "Rock", 300, string.Empty);
            var track2 = CreateTrack("Alpha", "Amy", "Earth", "Ambient", 120, string.Empty);
            var (library, audioMock, _) = CreateTestContext([track1, track2], [track1, track2]);
            using var sut = new FavoritesViewModel(library, audioMock.Object, TimeSpan.Zero);
            sut.IsActiveView = true;

            using var listener = new AudioEffector.Tests.Presentation.Diagnostics.BindingErrorTraceListener();
            var view = new AudioEffector.Presentation.Views.FavoritesView();
            view.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/DarkTheme.xaml"),
            });
            view.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/ScrollBarResources.xaml"),
            });
            view.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/CommonControlStyles.xaml"),
            });
            view.DataContext = sut;
            view.Measure(new System.Windows.Size(900, 600));
            view.Arrange(new System.Windows.Rect(0, 0, 900, 600));
            view.UpdateLayout();

            var artistButton = Assert.IsType<System.Windows.Controls.Button>(view.FindName("ArtistColumnHeaderButton"));
            var titleIndicator = Assert.IsType<System.Windows.Controls.TextBlock>(view.FindName("TitleSortIndicator"));
            var artistIndicator = Assert.IsType<System.Windows.Controls.TextBlock>(view.FindName("ArtistSortIndicator"));
            var sortComboBox = Assert.IsType<System.Windows.Controls.ComboBox>(view.FindName("SortComboBox"));

            // 初期状態: Registered のため列インジケーターはすべて非表示
            Assert.Equal(System.Windows.Visibility.Collapsed, titleIndicator.Visibility);
            Assert.Equal(System.Windows.Visibility.Collapsed, artistIndicator.Visibility);

            // Act 1: アーティスト列ヘッダーをワンクリック（Artist 昇順）
            Assert.NotNull(artistButton.Command);
            artistButton.Command.Execute(artistButton.CommandParameter);
            view.UpdateLayout();

            var afterFirstClickComboItem = Assert.IsType<AllSongsSortOption>(sortComboBox.SelectedItem);
            var artistVisAfterFirst = artistIndicator.Visibility;
            var artistTextAfterFirst = artistIndicator.Text;

            // Act 2: アーティスト列ヘッダーを再クリック（Artist 降順）
            artistButton.Command.Execute(artistButton.CommandParameter);
            view.UpdateLayout();

            // Assert
            Assert.False(listener.HasErrors, $"FavoritesView でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            Assert.Equal("Artist", afterFirstClickComboItem.Key);
            Assert.Equal(System.Windows.Visibility.Visible, artistVisAfterFirst);
            Assert.Equal("▲", artistTextAfterFirst);
            Assert.False(sut.IsAscending);
            Assert.Equal(System.Windows.Visibility.Visible, artistIndicator.Visibility);
            Assert.Equal("▼", artistIndicator.Text);
            Assert.Equal(["Beta", "Alpha"], sut.FilteredTracks.Select(t => t.Title).ToArray());
        });
    }

    /// <summary>
    /// お気に入り一覧にオフライン楽曲が含まれ、オフライン楽曲への単曲再生・キュー追加・プロパティ・ファイル場所参照・LRC生成が抑止され、
    /// 一括再生／シャッフル再生時は利用可能楽曲のみ対象となり、オフライン楽曲のお気に入り解除は引き続き可能であることを検証します（CN-LIB-INV-004）。
    /// </summary>
    [Trait("Category", "Unit")]
    [Fact]
    public void OfflineFavoriteTracks_一覧含有と操作ガードおよび一括再生フィルタとお気に入り解除_CN_LIB_INV_004を満たすこと()
    {
        // Arrange
        var availableTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"C:\Music\online.flac"),
            title: "Online Fav",
            artist: "Artist A",
            album: "Album A",
            duration: TimeSpan.FromSeconds(180),
            isAvailable: true);
        var offlineTrack = new Track(
            id: TrackId.New(),
            filePath: AudioPath.Create(@"D:\Offline\offline.flac"),
            title: "Offline Fav",
            artist: "Artist B",
            album: "Album B",
            duration: TimeSpan.FromSeconds(240),
            isAvailable: false);

        var trackRepoMock = new Mock<ITrackRepository>();
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        var metadataExtractorMock = new Mock<IMetadataExtractor>();
        var audioMock = new Mock<IAudioService>();
        var settingsMock = new Mock<ISettingsService>();
        var fileSystemMock = new Mock<IFileSystemService>();
        var eventBus = new InMemoryEventBus();

        var storedFavorites = new List<FavoriteTrackEntry>
        {
            new(availableTrack.Id, DateTime.UtcNow.AddMinutes(-2)),
            new(offlineTrack.Id, DateTime.UtcNow.AddMinutes(-1)),
        };

        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([availableTrack, offlineTrack]);
        trackRepoMock.Setup(r => r.GetAvailableAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([availableTrack]);
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => storedFavorites.ToList());
        favoriteRepoMock.Setup(r => r.ContainsAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((TrackId id, CancellationToken _) => storedFavorites.Any(e => e.TrackId == id));
        favoriteRepoMock.Setup(r => r.RemoveAsync(It.IsAny<TrackId>(), It.IsAny<CancellationToken>()))
            .Callback<TrackId, CancellationToken>((id, _) => storedFavorites.RemoveAll(e => e.TrackId == id))
            .Returns(Task.CompletedTask);
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());
        audioMock.SetupGet(a => a.AlbumQueue).Returns(Array.Empty<Track>());
        fileSystemMock.Setup(fs => fs.FileExists(availableTrack.FilePath)).Returns(true);
        fileSystemMock.Setup(fs => fs.FileExists(offlineTrack.FilePath)).Returns(true);

        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            metadataExtractorMock.Object,
            eventBus);
        using var libraryVm = new LibraryViewModel(
            libraryService,
            audioMock.Object,
            settingsMock.Object,
            fileSystemService: fileSystemMock.Object);
        availableTrack.SetFavorite(true);
        libraryVm.Tracks.Add(availableTrack);

        int propertiesCalled = 0;
        int openLocationCalled = 0;
        libraryVm.TrackPropertiesDialogPresenter = (_, _) => propertiesCalled++;
        libraryVm.FileLocationOpener = _ => openLocationCalled++;

        using var sut = new FavoritesViewModel(libraryVm, audioMock.Object, TimeSpan.Zero);
        sut.IsActiveView = true;

        var requestedPlaybackLists = new List<IReadOnlyList<Track>>();
        int enqueueCount = 0;
        int lrcCount = 0;
        sut.PlaybackRequested += (list, _, _, _) => requestedPlaybackLists.Add(list);
        sut.EnqueueRequested += (_, _) => enqueueCount++;
        sut.GenerateLrcRequested += _ => lrcCount++;

        // Assert 1: オフライン曲がお気に入り一覧に含まれること
        Assert.Equal(2, sut.FilteredTracks.Count);
        Assert.Equal([availableTrack.Id, offlineTrack.Id], sut.FilteredTracks.Select(t => t.Id).ToArray());

        // Assert & Act 2: オフライン曲に対する再生・キュー追加・プロパティ・ファイル場所参照・LRC生成が抑止されること
        Assert.False(sut.PlayTrackCommand.CanExecute(offlineTrack));
        Assert.False(sut.PlayNextCommand.CanExecute(offlineTrack));
        Assert.False(sut.EnqueueTrackCommand.CanExecute(offlineTrack));
        Assert.False(sut.ShowTrackPropertiesCommand.CanExecute(offlineTrack));
        Assert.False(sut.OpenFileLocationCommand.CanExecute(offlineTrack));
        Assert.False(sut.GenerateLrcCommand.CanExecute(offlineTrack));

        sut.PlayTrackCommand.Execute(offlineTrack);
        sut.PlayNextCommand.Execute(offlineTrack);
        sut.EnqueueTrackCommand.Execute(offlineTrack);
        sut.ShowTrackPropertiesCommand.Execute(offlineTrack);
        sut.OpenFileLocationCommand.Execute(offlineTrack);
        sut.GenerateLrcCommand.Execute(offlineTrack);

        Assert.Empty(requestedPlaybackLists);
        Assert.Equal(0, enqueueCount);
        Assert.Equal(0, propertiesCalled);
        Assert.Equal(0, openLocationCalled);
        Assert.Equal(0, lrcCount);

        // Act & Assert 3: 一括再生・シャッフル再生では利用可能曲のみ対象となること
        Assert.True(sut.PlayAllCommand.CanExecute(null));
        Assert.True(sut.ShufflePlayCommand.CanExecute(null));
        sut.PlayAllCommand.Execute(null);
        sut.ShufflePlayCommand.Execute(null);

        Assert.Equal(2, requestedPlaybackLists.Count);
        Assert.All(requestedPlaybackLists, list =>
        {
            var onlyTrack = Assert.Single(list);
            Assert.Equal(availableTrack.Id, onlyTrack.Id);
        });

        // Act & Assert 4: 利用可能曲をお気に入り解除しオフライン曲のみ残した場合、一括再生が無効化されること
        sut.ToggleFavoriteCommand.Execute(availableTrack);
        Assert.Single(sut.FilteredTracks);
        Assert.Equal(offlineTrack.Id, sut.FilteredTracks[0].Id);
        Assert.False(sut.PlayAllCommand.CanExecute(null));
        Assert.False(sut.ShufflePlayCommand.CanExecute(null));

        sut.PlayAllCommand.Execute(null);
        sut.ShufflePlayCommand.Execute(null);
        Assert.Equal(2, requestedPlaybackLists.Count);

        // Act & Assert 5: オフライン曲のお気に入り解除は引き続き実行可能であること
        sut.ToggleFavoriteCommand.Execute(offlineTrack);
        Assert.Empty(sut.FilteredTracks);
        Assert.True(sut.HasNoFavorites);
    }
}
