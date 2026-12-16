using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Presentation.Controls;
using AudioEffector.Presentation.ViewModels;
using Xunit;

namespace AudioEffector.Tests.Presentation.Controls;

/// <summary>
/// <see cref="CachedViewHost"/> の遅延生成・インスタンス保持・Collapsed 抑止・共有キャッシュキー・解放処理を検証する単体テストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class CachedViewHostTests
{
    private static void RunInStaThread(Action action)
    {
        Exception? threadEx = null;
        var thread = new Thread(() =>
        {
            try
            {
                System.Threading.SynchronizationContext.SetSynchronizationContext(
                    new System.Windows.Threading.DispatcherSynchronizationContext(
                        System.Windows.Threading.Dispatcher.CurrentDispatcher));

                if (System.Windows.Application.Current == null)
                {
                    _ = new System.Windows.Application
                    {
                        ShutdownMode = ShutdownMode.OnExplicitShutdown
                    };
                }

                action();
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

    private static DataTemplate CreateTaggedBorderTemplate(string tag)
    {
        var factory = new FrameworkElementFactory(typeof(Border));
        factory.SetValue(FrameworkElement.TagProperty, tag);
        return new DataTemplate { VisualTree = factory };
    }

    private static CachedViewHost CreateHostWithAllViewTypes()
    {
        var host = new CachedViewHost();
        host.Entries.Add(new CachedViewEntry { ViewType = ViewType.AllSongs, Template = CreateTaggedBorderTemplate("AllSongs") });
        host.Entries.Add(new CachedViewEntry { ViewType = ViewType.Albums, Template = CreateTaggedBorderTemplate("Albums") });
        host.Entries.Add(new CachedViewEntry { ViewType = ViewType.AlbumDetail, Template = CreateTaggedBorderTemplate("AlbumDetail") });
        host.Entries.Add(new CachedViewEntry { ViewType = ViewType.Artists, Template = CreateTaggedBorderTemplate("Artists") });
        host.Entries.Add(new CachedViewEntry { ViewType = ViewType.Folders, Template = CreateTaggedBorderTemplate("Folders") });
        host.Entries.Add(new CachedViewEntry { ViewType = ViewType.Favorites, CacheKey = "PlaylistTracks", Template = CreateTaggedBorderTemplate("PlaylistTracks") });
        host.Entries.Add(new CachedViewEntry { ViewType = ViewType.Playlists, Template = CreateTaggedBorderTemplate("Playlists") });
        host.Entries.Add(new CachedViewEntry { ViewType = ViewType.PlaylistTracks, CacheKey = "PlaylistTracks", Template = CreateTaggedBorderTemplate("PlaylistTracks") });
        host.Entries.Add(new CachedViewEntry { ViewType = ViewType.Recent, Template = CreateTaggedBorderTemplate("Recent") });
        host.Entries.Add(new CachedViewEntry { ViewType = ViewType.ListeningStats, Template = CreateTaggedBorderTemplate("ListeningStats") });
        host.Entries.Add(new CachedViewEntry { ViewType = ViewType.Equalizer, Template = CreateTaggedBorderTemplate("Equalizer") });
        host.Entries.Add(new CachedViewEntry { ViewType = ViewType.DeviceSync, Template = CreateTaggedBorderTemplate("DeviceSync") });
        return host;
    }

    /// <summary>
    /// 初回レイアウト時に現在の ViewType（Albums）のみが遅延生成され、未訪問タブの View は生成されないことを検証します。
    /// </summary>
    [Fact]
    public void MeasureOverride_初回表示時_現在ViewTypeのみ生成され未訪問タブは未生成であること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateHostWithAllViewTypes();

            // Act
            sut.Measure(new Size(800, 600));
            sut.Arrange(new Rect(0, 0, 800, 600));

            // Assert
            Assert.Equal(1, sut.CachedViewCount);
            Assert.NotNull(sut.GetCachedView(ViewType.Albums));
            Assert.Equal(Visibility.Visible, sut.GetCachedView(ViewType.Albums)!.Visibility);
            Assert.Null(sut.GetCachedView(ViewType.AllSongs));
            Assert.Null(sut.GetCachedView(ViewType.Equalizer));
        });
    }

    /// <summary>
    /// タブを往復切り替えした際、既存の View インスタンスが再生成されず再利用され、非アクティブ View は Visibility.Collapsed になることを検証します。
    /// </summary>
    [Fact]
    public void CurrentViewType_タブ往復切替時_インスタンスが再利用され非表示タブはCollapsedになること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateHostWithAllViewTypes();
            sut.Measure(new Size(800, 600));
            UIElement initialAlbumsView = Assert.IsAssignableFrom<UIElement>(sut.GetCachedView(ViewType.Albums));

            // Act 1: AllSongs へ切り替え
            sut.CurrentViewType = ViewType.AllSongs;
            UIElement allSongsView = Assert.IsAssignableFrom<UIElement>(sut.GetCachedView(ViewType.AllSongs));

            // Assert 1
            Assert.Equal(2, sut.CachedViewCount);
            Assert.Equal(Visibility.Collapsed, initialAlbumsView.Visibility);
            Assert.Equal(Visibility.Visible, allSongsView.Visibility);

            // Act 2: Albums へ復帰
            sut.CurrentViewType = ViewType.Albums;
            UIElement returnedAlbumsView = Assert.IsAssignableFrom<UIElement>(sut.GetCachedView(ViewType.Albums));

            // Assert 2
            Assert.Equal(2, sut.CachedViewCount);
            Assert.Same(initialAlbumsView, returnedAlbumsView);
            Assert.Equal(Visibility.Visible, returnedAlbumsView.Visibility);
            Assert.Equal(Visibility.Collapsed, allSongsView.Visibility);
        });
    }

    /// <summary>
    /// 同一 CacheKey を持つ Favorites と PlaylistTracks の間で同一 View インスタンスが共有されることを検証します。
    /// </summary>
    [Fact]
    public void CurrentViewType_共有CacheKey切替時_同一Viewインスタンスが共有されること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateHostWithAllViewTypes();

            // Act
            sut.CurrentViewType = ViewType.Favorites;
            UIElement favoritesView = Assert.IsAssignableFrom<UIElement>(sut.GetCachedView(ViewType.Favorites));

            sut.CurrentViewType = ViewType.PlaylistTracks;
            UIElement playlistTracksView = Assert.IsAssignableFrom<UIElement>(sut.GetCachedView(ViewType.PlaylistTracks));

            // Assert
            Assert.Equal(1, sut.CachedViewCount);
            Assert.Same(favoritesView, playlistTracksView);
            Assert.Equal(Visibility.Visible, playlistTracksView.Visibility);
        });
    }

    /// <summary>
    /// 全 12 種類の ViewType へ順次遷移した後、ClearCache でキャッシュおよび子要素が完全に解放されることを検証します。
    /// </summary>
    [Fact]
    public void ClearCache_全12画面遷移後_キャッシュと子要素がすべて解放されること()
    {
        RunInStaThread(() =>
        {
            // Arrange
            var sut = CreateHostWithAllViewTypes();

            foreach (ViewType viewType in Enum.GetValues<ViewType>())
            {
                sut.CurrentViewType = viewType;
                UIElement? activeView = sut.GetCachedView(viewType);
                Assert.NotNull(activeView);
                Assert.Equal(Visibility.Visible, activeView!.Visibility);
            }

            // Favorites と PlaylistTracks が共有されるため 12 - 1 = 11 インスタンス
            Assert.Equal(11, sut.CachedViewCount);

            // Act
            sut.ClearCache();

            // Assert
            Assert.Equal(0, sut.CachedViewCount);
            Assert.Empty(sut.Children);
            Assert.Null(sut.GetCachedView(ViewType.Albums));
        });
    }
}
