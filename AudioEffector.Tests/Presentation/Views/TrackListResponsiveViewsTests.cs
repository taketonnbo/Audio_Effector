using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;
using Track = AudioEffector.Domain.Entities.Track;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// 全曲一覧・お気に入り・アルバム詳細・最近再生した曲の各ビューにおける
/// レスポンシブ列切替・列幅同期・空状態折り返し・UI 仮想化維持を検証する統合テストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class TrackListResponsiveViewsTests
{
    private static Track CreateSampleTrack(string fileName, string title, string artist, string album, string genre = "Electronic") =>
        new(
            TrackId.New(),
            AudioPath.Create($@"C:\Music\{fileName}"),
            title,
            artist,
            album,
            TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(45),
            trackNumber: 1,
            year: 2024,
            genre: genre,
            format: "FLAC",
            isFavorite: true,
            isLossless: true,
            isHiRes: true)
        {
            FilePath = string.Empty
        };

    private static (LibraryViewModel LibraryVm, LibraryApplicationService LibraryService, Mock<IAudioService> AudioMock) CreateLibraryDeps(params Track[] tracks)
    {
        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(tracks);
        var favoriteEntries = tracks
            .Where(t => t.IsFavorite)
            .Select(t => FavoriteTrackEntry.FromTrack(t))
            .ToList();
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(favoriteEntries);
        var libraryService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            new TagLibMetadataExtractor(),
            new InMemoryEventBus());
        var audioMock = new Mock<IAudioService>();
        var settingsMock = new Mock<ISettingsService>();
        settingsMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default);

        var libraryVm = new LibraryViewModel(libraryService, audioMock.Object, settingsMock.Object);
        foreach (var track in tracks)
        {
            libraryVm.Tracks.Add(track);
        }

        return (libraryVm, libraryService, audioMock);
    }

    private static void RunWithHostWindow(UserControl view, double width, Action<Window> action)
    {
        var hostWindow = new Window
        {
            Content = view,
            Width = width,
            Height = 600,
            Left = -32000,
            Top = -32000,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Opacity = 0,
            ShowInTaskbar = false,
            ShowActivated = false
        };

        try
        {
            hostWindow.Show();
            hostWindow.UpdateLayout();
            WpfStaTestHelper.FlushDispatcher();
            hostWindow.UpdateLayout();
            action(hostWindow);
        }
        finally
        {
            hostWindow.Close();
        }
    }

    private static void AttachResources(FrameworkElement view, string themePath)
    {
        view.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary(themePath));
        view.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml"));
        view.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/ScrollBarResources.xaml"));
    }

    /// <summary>
    /// AllSongsView で &lt; 760px（ジャンル非表示）→ &lt; 600px（アルバム・形式非表示）→ &lt; 440px（アーティスト非表示）→
    /// 通常幅復帰が動作し、ヘッダーと行の列幅同期・UI仮想化維持・空状態折り返し・BindingError 0件であることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml")]
    [InlineData("Presentation/Themes/LightTheme.xaml")]
    public void AllSongsView_幅変更時_段階的列切替と列同期と仮想化維持とBindingError0件であること(string themePath)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var track = CreateSampleTrack("as_01.flac", "Very Long Track Title For Narrow Width Check", "Daft Punk", "Discovery");
            var (libraryVm, _, audioMock) = CreateLibraryDeps(track);
            using var disposableLib = libraryVm;
            using var vm = new AllSongsViewModel(libraryVm, audioMock.Object)
            {
                IsActiveView = true
            };
            vm.RefreshTracks();
            using var listener = new BindingErrorTraceListener();
            using var converters = WpfStaTestHelper.EnsureAppConverterResources();

            var sut = new AllSongsView { DataContext = vm };
            AttachResources(sut, themePath);

            // Act & Assert
            RunWithHostWindow(sut, width: 900, hostWindow =>
            {
                var headerGrid = Assert.IsType<Grid>(sut.FindName("ColumnHeaderGrid"));
                var listBox = Assert.IsType<ListBox>(sut.FindName("TracksListBox"));
                var searchBorder = Assert.IsType<Border>(sut.FindName("ToolbarSearchBorder"));

                Assert.True(VirtualizingPanel.GetIsVirtualizing(listBox));
                Assert.Equal(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(listBox));
                Assert.Equal(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(listBox));
                Assert.True(ScrollViewer.GetCanContentScroll(listBox));

                // 900px: 全列表示・ツールバー 1 行
                Assert.Equal(100.0, headerGrid.ColumnDefinitions[9].Width.Value);
                Assert.Equal(64.0, headerGrid.ColumnDefinitions[8].Width.Value);
                Assert.True(headerGrid.ColumnDefinitions[6].Width.IsStar);
                Assert.Equal(0, Grid.GetRow(searchBorder));

                var firstItem = Assert.IsType<ListBoxItem>(listBox.ItemContainerGenerator.ContainerFromIndex(0));
                var rowGrid = FindVisualDescendants<Grid>(firstItem).First(g => g.ColumnDefinitions.Count == 10);

                // 700px: ジャンル非表示・ツールバー 2 段
                hostWindow.Width = 700;
                hostWindow.UpdateLayout();
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[9].Width.Value);
                Assert.Equal(0.0, rowGrid.ColumnDefinitions[9].Width.Value);
                Assert.Equal(64.0, headerGrid.ColumnDefinitions[8].Width.Value);
                Assert.Equal(1, Grid.GetRow(searchBorder));

                // 550px: アルバム・形式も非表示
                hostWindow.Width = 550;
                hostWindow.UpdateLayout();
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[6].Width.Value);
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[8].Width.Value);
                Assert.Equal(0.0, rowGrid.ColumnDefinitions[6].Width.Value);
                Assert.Equal(0.0, rowGrid.ColumnDefinitions[8].Width.Value);
                Assert.True(headerGrid.ColumnDefinitions[5].Width.IsStar);

                // 400px: アーティストも非表示・タイトル列が十分確保されること
                hostWindow.Width = 400;
                hostWindow.UpdateLayout();
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[5].Width.Value);
                Assert.Equal(0.0, rowGrid.ColumnDefinitions[5].Width.Value);
                Assert.True(headerGrid.ColumnDefinitions[4].ActualWidth > 180.0);

                // 900px へ戻すと全列・1 行へ可逆復帰
                hostWindow.Width = 900;
                hostWindow.UpdateLayout();
                Assert.Equal(100.0, headerGrid.ColumnDefinitions[9].Width.Value);
                Assert.Equal(64.0, headerGrid.ColumnDefinitions[8].Width.Value);
                Assert.True(headerGrid.ColumnDefinitions[6].Width.IsStar);
                Assert.True(headerGrid.ColumnDefinitions[5].Width.IsStar);
                Assert.Equal(0, Grid.GetRow(searchBorder));

                var emptyText = FindVisualDescendants<TextBlock>(sut)
                    .Single(tb => tb.Text == "表示する楽曲がありません");
                Assert.Equal(TextWrapping.Wrap, emptyText.TextWrapping);

                Assert.False(listener.HasErrors, $"AllSongsView ({themePath}) でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            });
        });
    }

    /// <summary>
    /// FavoritesView で &lt; 760px（ジャンル非表示）→ &lt; 600px（アルバム・形式非表示）→ &lt; 440px（アーティスト非表示）が機能し、
    /// ヘッダーと行の列幅同期・UI仮想化維持・BindingError 0件であることを検証します。
    /// </summary>
    [Fact]
    public void FavoritesView_幅変更時_段階的列切替と列同期と仮想化維持とBindingError0件であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var track = CreateSampleTrack("fav_01.flac", "Favorite Long Track Title", "M83", "Hurry Up");
            var (libraryVm, _, audioMock) = CreateLibraryDeps(track);
            using var disposableLib = libraryVm;
            using var vm = new FavoritesViewModel(libraryVm, audioMock.Object)
            {
                IsActiveView = true
            };
            vm.RefreshTracks();
            using var listener = new BindingErrorTraceListener();
            using var converters = WpfStaTestHelper.EnsureAppConverterResources();

            var sut = new FavoritesView { DataContext = vm };
            AttachResources(sut, "Presentation/Themes/DarkTheme.xaml");

            // Act & Assert
            RunWithHostWindow(sut, width: 900, hostWindow =>
            {
                var headerGrid = Assert.IsType<Grid>(sut.FindName("ColumnHeaderGrid"));
                var listBox = Assert.IsType<ListBox>(sut.FindName("TracksListBox"));

                Assert.True(VirtualizingPanel.GetIsVirtualizing(listBox));
                Assert.Equal(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(listBox));
                Assert.Equal(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(listBox));
                Assert.True(ScrollViewer.GetCanContentScroll(listBox));

                var firstItem = Assert.IsType<ListBoxItem>(listBox.ItemContainerGenerator.ContainerFromIndex(0));
                var rowGrid = FindVisualDescendants<Grid>(firstItem).First(g => g.ColumnDefinitions.Count == 11);

                // 700px: ジャンル (Col 10) 非表示
                hostWindow.Width = 700;
                hostWindow.UpdateLayout();
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[10].Width.Value);
                Assert.Equal(0.0, rowGrid.ColumnDefinitions[10].Width.Value);

                // 550px: アルバム (Col 7) と形式 (Col 9) も非表示
                hostWindow.Width = 550;
                hostWindow.UpdateLayout();
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[7].Width.Value);
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[9].Width.Value);
                Assert.Equal(0.0, rowGrid.ColumnDefinitions[7].Width.Value);
                Assert.Equal(0.0, rowGrid.ColumnDefinitions[9].Width.Value);

                // 400px: アーティスト (Col 6) も非表示
                hostWindow.Width = 400;
                hostWindow.UpdateLayout();
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[6].Width.Value);
                Assert.Equal(0.0, rowGrid.ColumnDefinitions[6].Width.Value);
                Assert.True(headerGrid.ColumnDefinitions[5].ActualWidth > 180.0);

                // 900px へ戻すと復元
                hostWindow.Width = 900;
                hostWindow.UpdateLayout();
                Assert.Equal(100.0, headerGrid.ColumnDefinitions[10].Width.Value);
                Assert.Equal(64.0, headerGrid.ColumnDefinitions[9].Width.Value);
                Assert.True(headerGrid.ColumnDefinitions[7].Width.IsStar);

                Assert.False(listener.HasErrors, $"FavoritesView でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            });
        });
    }

    /// <summary>
    /// AlbumDetailView で狭幅時にカバーアート縮小・クリップ領域同期・アクションボタン全幅化・補助列非表示が機能し、
    /// バインディングエラーが 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void AlbumDetailView_狭幅時_Hero縮小とクリップ同期と列切替が機能しBindingError0件であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var track = CreateSampleTrack("ad_01.flac", "One More Time", "Daft Punk", "Discovery");
            var (libraryVm, _, audioMock) = CreateLibraryDeps(track);
            using var disposableLib = libraryVm;
            using var detailVm = new AlbumDetailViewModel(
                libraryVm,
                audioMock.Object,
                playlistViewModel: null,
                artworkBytesLoader: (_, _) => System.Threading.Tasks.Task.FromResult<byte[]?>(null));
            var album = new Album("Discovery With A Very Long Album Title", "Daft Punk", 2001);
            album.AddTrack(track);
            detailVm.SetAlbum(album);

            using var listener = new BindingErrorTraceListener();
            using var converters = WpfStaTestHelper.EnsureAppConverterResources();

            var sut = new AlbumDetailView { DataContext = detailVm };
            AttachResources(sut, "Presentation/Themes/DarkTheme.xaml");

            // Act & Assert
            RunWithHostWindow(sut, width: 960, hostWindow =>
            {
                var artBorder = Assert.IsType<Border>(sut.FindName("AlbumArtBorder"));
                var clip = Assert.IsType<RectangleGeometry>(sut.FindName("AlbumCoverClipGeometry"));
                var narrowActionsHost = Assert.IsType<Border>(sut.FindName("HeroActionsNarrowHost"));
                var headerGrid = Assert.IsType<Grid>(sut.FindName("ColumnHeaderGrid"));
                var titleText = Assert.IsType<TextBlock>(sut.FindName("AlbumTitleText"));

                Assert.Equal(TextWrapping.Wrap, titleText.TextWrapping);
                Assert.Equal(200.0, artBorder.Width);
                Assert.Equal(198.0, clip.Rect.Width);
                Assert.Equal(Visibility.Collapsed, narrowActionsHost.Visibility);
                Assert.Equal(130.0, headerGrid.ColumnDefinitions[6].Width.Value);

                // 550px: アート縮小・アクションボタン全幅・形式列非表示
                hostWindow.Width = 550;
                hostWindow.UpdateLayout();
                Assert.Equal(120.0, artBorder.Width);
                Assert.Equal(118.0, clip.Rect.Width);
                Assert.Equal(Visibility.Visible, narrowActionsHost.Visibility);
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[6].Width.Value);

                // 420px: 極狭幅アート縮小・アーティスト列非表示
                hostWindow.Width = 420;
                hostWindow.UpdateLayout();
                Assert.Equal(84.0, artBorder.Width);
                Assert.Equal(82.0, clip.Rect.Width);
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[5].Width.Value);
                Assert.True(headerGrid.ColumnDefinitions[4].ActualWidth > 160.0);

                // 960px 復帰
                hostWindow.Width = 960;
                hostWindow.UpdateLayout();
                Assert.Equal(200.0, artBorder.Width);
                Assert.Equal(198.0, clip.Rect.Width);
                Assert.Equal(Visibility.Collapsed, narrowActionsHost.Visibility);
                Assert.Equal(130.0, headerGrid.ColumnDefinitions[6].Width.Value);

                Assert.False(listener.HasErrors, $"AlbumDetailView でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            });
        });
    }

    /// <summary>
    /// RecentView で狭幅時にツールバー 2 段化・アルバム／再生日時／アーティストの段階的非表示が機能し、
    /// 時間列幅 80px・右余白 28px・列数 8・UI 仮想化維持・BindingError 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void RecentView_幅変更時_段階的列切替と時間列余白維持とBindingError0件であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var track = CreateSampleTrack("rc_01.flac", "Recent Long Track Title", "Daft Punk", "Random Access Memories");
            var baseTime = new DateTime(2026, 12, 27, 10, 0, 0);
            var (libraryVm, libraryService, audioMock) = CreateLibraryDeps(track);
            using var disposableLib = libraryVm;
            var recentRepoMock = new Mock<IRecentTrackRepository>();
            recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync([new RecentTrackEntry(track.Id, baseTime)]);
            var statsRepoMock = new Mock<IListeningStatsRepository>();
            using var statsService = new ListeningStatsApplicationService(statsRepoMock.Object, audioMock.Object, recentTrackRepository: recentRepoMock.Object);
            using var vm = new RecentViewModel(statsService, libraryVm, audioMock.Object, () => baseTime, libraryService: libraryService)
            {
                IsActiveView = true
            };
            using var listener = new BindingErrorTraceListener();
            using var converters = WpfStaTestHelper.EnsureAppConverterResources();

            var sut = new RecentView { DataContext = vm };
            AttachResources(sut, "Presentation/Themes/DarkTheme.xaml");

            // Act & Assert
            RunWithHostWindow(sut, width: 900, hostWindow =>
            {
                var headerGrid = Assert.IsType<Grid>(sut.FindName("ColumnHeaderGrid"));
                var listBox = Assert.IsType<ListBox>(sut.FindName("RecentListBox"));
                var searchBorder = Assert.IsType<Border>(sut.FindName("ToolbarSearchBorder"));

                Assert.Equal(8, headerGrid.ColumnDefinitions.Count);
                Assert.True(VirtualizingPanel.GetIsVirtualizing(listBox));
                Assert.Equal(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(listBox));
                Assert.Equal(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(listBox));
                Assert.True(ScrollViewer.GetCanContentScroll(listBox));

                // 650px: アルバム非表示・ツールバー 2 段
                hostWindow.Width = 650;
                hostWindow.UpdateLayout();
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[6].Width.Value);
                Assert.Equal(125.0, headerGrid.ColumnDefinitions[2].Width.Value);
                Assert.Equal(80.0, headerGrid.ColumnDefinitions[7].Width.Value);
                Assert.Equal(1, Grid.GetRow(searchBorder));

                // 500px: 再生日時も非表示
                hostWindow.Width = 500;
                hostWindow.UpdateLayout();
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[2].Width.Value);
                Assert.Equal(80.0, headerGrid.ColumnDefinitions[7].Width.Value);

                // 400px: アーティストも非表示・タイトル列確保
                hostWindow.Width = 400;
                hostWindow.UpdateLayout();
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[5].Width.Value);
                Assert.True(headerGrid.ColumnDefinitions[4].ActualWidth > 180.0);
                Assert.Equal(80.0, headerGrid.ColumnDefinitions[7].Width.Value);

                // 900px 復帰
                hostWindow.Width = 900;
                hostWindow.UpdateLayout();
                Assert.Equal(125.0, headerGrid.ColumnDefinitions[2].Width.Value);
                Assert.True(headerGrid.ColumnDefinitions[5].Width.IsStar);
                Assert.True(headerGrid.ColumnDefinitions[6].Width.IsStar);
                Assert.Equal(0, Grid.GetRow(searchBorder));

                Assert.False(listener.HasErrors, $"RecentView でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            });
        });
    }

    private static IEnumerable<T> FindVisualDescendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in FindVisualDescendants<T>(child))
            {
                yield return descendant;
            }
        }
    }
}
