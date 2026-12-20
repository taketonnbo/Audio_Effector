using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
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
}
