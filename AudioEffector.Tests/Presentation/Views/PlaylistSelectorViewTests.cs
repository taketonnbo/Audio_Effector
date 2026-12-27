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
using AudioEffector.Presentation.Controls;
using AudioEffector.Presentation.Converters;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;
using Track = AudioEffector.Domain.Entities.Track;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="PlaylistSelectorView"/> の詳細ヘッダーツールバーのレスポンシブ配置、
/// 検索入力／クリア操作、およびテーマ別バインディング整合性を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class PlaylistSelectorViewTests
{
    private static PlaylistViewModel CreateViewModel(out UserPlaylist playlist)
    {
        var track1 = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\pl_01.flac"),
            "Midnight City",
            "M83",
            "Hurry Up, We're Dreaming",
            TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(3),
            format: "FLAC")
        {
            FilePath = string.Empty
        };

        var track2 = new Track(
            TrackId.New(),
            AudioPath.Create(@"C:\Music\pl_02.mp3"),
            "Starboy",
            "The Weeknd",
            "Starboy",
            TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(50),
            format: "MP3")
        {
            FilePath = string.Empty
        };

        playlist = new UserPlaylist(PlaylistId.New(), "Driving Beats", [track1.Id, track2.Id]);
        var playlistList = new List<UserPlaylist> { playlist };

        var trackRepoMock = new Mock<ITrackRepository>();
        trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([track1, track2]);

        var playlistRepoMock = new Mock<IPlaylistRepository>();
        playlistRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(playlistList);

        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        favoriteRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<FavoriteTrackEntry>());

        var eventBus = new InMemoryEventBus();
        var metadataExtractor = new TagLibMetadataExtractor();
        var audioServiceMock = new Mock<IAudioService>();
        var playlistAppService = new PlaylistApplicationService(playlistRepoMock.Object, trackRepoMock.Object, eventBus);
        var libraryAppService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            metadataExtractor,
            eventBus);

        var viewModel = new PlaylistViewModel(
            playlistAppService,
            libraryAppService,
            audioServiceMock.Object,
            eventBus);
        viewModel.UserPlaylists.Add(playlist);
        viewModel.SelectedPlaylist = playlist;
        return viewModel;
    }

    private static void EnsureApplicationResources()
    {
        var appResources = System.Windows.Application.Current?.Resources;
        if (appResources == null)
        {
            return;
        }

        if (!appResources.Contains("BoolToVis"))
        {
            appResources["BoolToVis"] = new BoolToVisConverter();
        }

        if (!appResources.Contains("InvertBool"))
        {
            appResources["InvertBool"] = new InvertBoolConverter();
        }

        if (!appResources.Contains("NullToVis"))
        {
            appResources["NullToVis"] = new NullToVisConverter();
        }
    }

    private static void AttachThemeResources(ResourceDictionary target, string themeFileName)
    {
        target.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/AudioEffector;component/Presentation/Themes/{themeFileName}")
        });
        target.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/CommonControlStyles.xaml")
        });
        target.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/ScrollBarResources.xaml")
        });
        target["BoolToVis"] = new BoolToVisConverter();
        target["InvertBool"] = new InvertBoolConverter();
        target["NullToVis"] = new NullToVisConverter();
    }

    private static void RunWithHostWindow(
        PlaylistSelectorView view,
        double width,
        Action<Window> action)
    {
        var hostWindow = new Window
        {
            Content = view,
            Width = width,
            Height = 640,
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
            action(hostWindow);
        }
        finally
        {
            hostWindow.Close();
        }
    }

    /// <summary>
    /// ダーク・ライト両テーマで狭幅（1000px ウィンドウ＋左サイドバー展開相当）とワイド幅を切り替えた際、
    /// バインディングエラー 0 件で 2 段 ⇔ 1 行が自動切替され、検索欄・クリアボタンが見切れないことを検証します。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void HeroToolbarPanel_幅変更時_狭幅は2段かつワイド幅は1行右寄せでバインディングエラー0件であること(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel(out _);
            vm.TrackSearchKeyword = "Star";

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();

            var sut = new PlaylistSelectorView { DataContext = vm };
            AttachThemeResources(sut.Resources, themeFileName);

            // Act & Assert
            RunWithHostWindow(sut, width: 800, hostWindow =>
            {
                var toolbar = Assert.IsType<ResponsiveToolbarPanel>(sut.FindName("HeroToolbarPanel"));
                var actionButtons = Assert.IsType<WrapPanel>(sut.FindName("HeroActionButtonsPanel"));
                var searchBorder = Assert.IsType<Border>(sut.FindName("TrackSearchBoxBorder"));
                var clearButton = Assert.IsType<Button>(sut.FindName("ClearTrackSearchButton"));

                // Assert 1: 狭幅（1000px - サイドバー 200px 相当）は 2 段配置で見切れなし
                Assert.True(
                    toolbar.IsWrapped,
                    $"狭幅 ({hostWindow.Width}px) で 2 段折り返しになっていません。toolbar={toolbar.ActualWidth:F1}, buttons={actionButtons.ActualWidth:F1}, search={searchBorder.ActualWidth:F1}, hasSelected={vm.HasSelectedPlaylist}, loaded={toolbar.IsLoaded}");
                var buttonsPosNarrow = actionButtons.TranslatePoint(new Point(0, 0), toolbar);
                var searchPosNarrow = searchBorder.TranslatePoint(new Point(0, 0), toolbar);
                var clearPosNarrow = clearButton.TranslatePoint(new Point(clearButton.ActualWidth, 0), toolbar);

                Assert.True(searchPosNarrow.Y >= buttonsPosNarrow.Y + actionButtons.ActualHeight - 0.5);
                Assert.Equal(0, searchPosNarrow.X, 1);
                Assert.InRange(searchBorder.ActualWidth, 160.0, 280.0);
                Assert.Equal(Visibility.Visible, clearButton.Visibility);
                Assert.True(clearPosNarrow.X <= toolbar.ActualWidth + 0.5, "狭幅時にクリアボタンが右端で見切れています。");

                // Act 2: ワイド幅へ変更 -> 1 行右寄せ配置
                hostWindow.Width = 1280;
                hostWindow.UpdateLayout();

                Assert.False(toolbar.IsWrapped, $"ワイド幅 ({hostWindow.Width}px) で 1 行配置になっていません。");
                var buttonsPosWide = actionButtons.TranslatePoint(new Point(0, 0), toolbar);
                var searchPosWide = searchBorder.TranslatePoint(new Point(0, 0), toolbar);
                var searchRightWide = searchPosWide.X + searchBorder.ActualWidth;

                Assert.True(Math.Abs(searchPosWide.Y - buttonsPosWide.Y) < 10.0);
                Assert.Equal(toolbar.ActualWidth, searchRightWide, 1);
                Assert.InRange(searchBorder.ActualWidth, 160.0, 280.0);
                Assert.False(listener.HasErrors, $"PlaylistSelectorView ({themeFileName}) でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            });
        });
    }

    /// <summary>
    /// 検索キーワード入力時のみクリアボタンが表示され、クリアコマンド実行でキーワードが空になり非表示へ戻ることを検証します。
    /// </summary>
    [Fact]
    public void ClearTrackSearchButton_検索入力とクリア実行時_表示状態とキーワードが連動すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel(out _);
            EnsureApplicationResources();

            var sut = new PlaylistSelectorView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");

            // Act & Assert
            RunWithHostWindow(sut, width: 800, _ =>
            {
                var searchBox = Assert.IsType<TextBox>(sut.FindName("TrackSearchTextBox"));
                var clearButton = Assert.IsType<Button>(sut.FindName("ClearTrackSearchButton"));

                // Assert 1: 初期状態は空文字・クリアボタン非表示
                Assert.Equal(string.Empty, vm.TrackSearchKeyword);
                Assert.Equal(Visibility.Collapsed, clearButton.Visibility);

                // Act 2: キーワード入力
                searchBox.Text = "Midnight";
                sut.UpdateLayout();

                Assert.Equal("Midnight", vm.TrackSearchKeyword);
                Assert.Equal(Visibility.Visible, clearButton.Visibility);
                Assert.True(clearButton.Command.CanExecute(null));

                // Act 3: クリアコマンド実行
                clearButton.Command.Execute(null);
                sut.UpdateLayout();

                Assert.Equal(string.Empty, vm.TrackSearchKeyword);
                Assert.Equal(Visibility.Collapsed, clearButton.Visibility);
            });
        });
    }

    /// <summary>
    /// 狭幅・中幅・ワイド幅を切り替えた際、左ペイン幅制限・詳細ヘッダー縦積み・補助列段階的非表示・
    /// ヘッダーと行の列幅完全同期・タイトル列確保・空状態折り返し・UI仮想化維持が機能し、
    /// バインディングエラーが 0 件であることを検証します。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void ResponsiveColumns_幅変更時_左ペインとヘッダーと列幅が同期しタイトル列が潰れないこと(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel(out _);
            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();

            var sut = new PlaylistSelectorView { DataContext = vm };
            AttachThemeResources(sut.Resources, themeFileName);

            RunWithHostWindow(sut, width: 620, hostWindow =>
            {
                var leftColumn = Assert.IsType<ColumnDefinition>(sut.FindName("LeftPaneColumn"));
                var heroCover = Assert.IsType<Border>(sut.FindName("HeroCoverBorder"));
                var heroTitle = Assert.IsType<TextBlock>(sut.FindName("HeroPlaylistTitleText"));
                var narrowHost = Assert.IsType<Border>(sut.FindName("HeroToolbarNarrowHost"));
                var headerGrid = Assert.IsType<Grid>(sut.FindName("ColumnHeaderGrid"));
                var listBox = Assert.IsType<ListBox>(sut.FindName("PlaylistTracksListBox"));

                // Assert 1: UI 仮想化 4 属性維持
                Assert.True(VirtualizingPanel.GetIsVirtualizing(listBox));
                Assert.Equal(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(listBox));
                Assert.Equal(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(listBox));
                Assert.True(ScrollViewer.GetCanContentScroll(listBox));

                // Assert 2: 極狭幅（620px）では左ペイン上限が制限され、ヘッダー縦積み＋タイトル折り返しになる
                Assert.True(leftColumn.MaxWidth <= 220.0, $"狭幅時の左ペイン MaxWidth ({leftColumn.MaxWidth:F1}) が過大です。");
                Assert.Equal(56.0, heroCover.Width);
                Assert.Equal(TextWrapping.Wrap, heroTitle.TextWrapping);
                Assert.Equal(Visibility.Visible, narrowHost.Visibility);

                // ヘッダーと行の列幅が同期し、アルバム・形式・アーティスト非表示でタイトル列が潰れないこと
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[7].Width.Value);
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[8].Width.Value);
                Assert.Equal(0.0, headerGrid.ColumnDefinitions[10].Width.Value);
                Assert.True(headerGrid.ColumnDefinitions[6].ActualWidth > 120.0, $"狭幅時のタイトル列幅 ({headerGrid.ColumnDefinitions[6].ActualWidth:F1}px) が狭すぎます。");

                var firstItem = Assert.IsType<ListBoxItem>(listBox.ItemContainerGenerator.ContainerFromIndex(0));
                var rowGrid = FindVisualDescendants<Grid>(firstItem).First(g => g.ColumnDefinitions.Count == 12);
                Assert.Equal(headerGrid.ColumnDefinitions[7].Width, rowGrid.ColumnDefinitions[7].Width);
                Assert.Equal(headerGrid.ColumnDefinitions[8].Width, rowGrid.ColumnDefinitions[8].Width);
                Assert.Equal(headerGrid.ColumnDefinitions[10].Width, rowGrid.ColumnDefinitions[10].Width);

                // Assert 3: ワイド幅（1280px）へ戻すと全列表示・通常ヘッダーへ可逆復帰すること
                hostWindow.Width = 1280;
                hostWindow.UpdateLayout();

                Assert.Equal(420.0, leftColumn.MaxWidth);
                Assert.Equal(84.0, heroCover.Width);
                Assert.Equal(Visibility.Collapsed, narrowHost.Visibility);
                Assert.True(headerGrid.ColumnDefinitions[7].Width.IsStar);
                Assert.True(headerGrid.ColumnDefinitions[8].Width.IsStar);
                Assert.Equal(60.0, headerGrid.ColumnDefinitions[10].Width.Value);
                Assert.Equal(headerGrid.ColumnDefinitions[7].Width, rowGrid.ColumnDefinitions[7].Width);
                Assert.Equal(headerGrid.ColumnDefinitions[8].Width, rowGrid.ColumnDefinitions[8].Width);
                Assert.Equal(headerGrid.ColumnDefinitions[10].Width, rowGrid.ColumnDefinitions[10].Width);

                // Assert 4: 空状態文言に TextWrapping.Wrap が適用されていること
                var wrappedEmptyTexts = FindVisualDescendants<TextBlock>(sut)
                    .Where(tb => tb.Text == "プレイリストを選択してください" || tb.Text == "左の一覧からプレイリストを選択するか、新規プレイリストを作成してください")
                    .ToArray();
                Assert.Equal(2, wrappedEmptyTexts.Length);
                Assert.All(wrappedEmptyTexts, tb => Assert.Equal(TextWrapping.Wrap, tb.TextWrapping));

                Assert.False(listener.HasErrors, $"PlaylistSelectorView ({themeFileName}) でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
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
