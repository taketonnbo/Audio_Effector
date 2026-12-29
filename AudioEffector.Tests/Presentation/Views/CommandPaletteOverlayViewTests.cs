using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="CommandPaletteOverlayView"/> の実 WPF レンダリング・UI 仮想化・Dark / Light テーマ対応・非表示時 Collapsed を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class CommandPaletteOverlayViewTests
{
    /// <summary>
    /// 実ホスト Window 上で Dark / Light テーマ切替と開閉遷移を行ってもバインディングエラーが発生せず、
    /// 仮想化 ListBox の 4 属性と ViewportHeight が正常に維持されることを検証します
    /// </summary>
    [Fact]
    public void CommandPaletteOverlayView_両テーマ表示と仮想化ListBox_バインディングエラーなく正常にレイアウトされること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var appResourcesScope = WpfStaTestHelper.EnsureAppConverterResources();
            using var listener = new BindingErrorTraceListener();

            Track[] tracks = Enumerable.Range(1, 60)
                .Select(i => new Track
                {
                    Title = $"Sample Track {i:D2}",
                    Artist = $"Artist {i % 5}",
                    Album = $"Album {i % 3}",
                    FilePath = $@"C:\music\sample_{i:D2}.flac"
                })
                .ToArray();

            using var vm = new CommandPaletteViewModel(
                tracksProvider: () => tracks,
                albumsProvider: () => Array.Empty<Album>(),
                playlistsProvider: () => Array.Empty<UserPlaylist>(),
                tagsProvider: () => Array.Empty<(string, int)>(),
                commandsProvider: () => Array.Empty<CommandPaletteActionDescriptor>(),
                onTrackSelected: _ => { },
                onAlbumSelected: _ => { },
                onArtistSelected: _ => { },
                onPlaylistSelected: _ => { },
                onTagSelected: _ => { },
                searchDebounceDelay: TimeSpan.Zero);

            var sut = new CommandPaletteOverlayView
            {
                DataContext = vm
            };

            var hostWindow = new Window
            {
                Width = 1000,
                Height = 650,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Left = -20000,
                Top = -20000,
                Content = sut
            };
            hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("DarkTheme.xaml"));

            try
            {
                // Act & Assert: 初期閉状態は Collapsed
                hostWindow.Show();
                hostWindow.UpdateLayout();
                Assert.Equal(Visibility.Collapsed, sut.Visibility);

                // Act & Assert: 開状態で DarkTheme レンダリング
                vm.Open(CommandPaletteMode.Search);
                hostWindow.UpdateLayout();
                Assert.Equal(Visibility.Visible, sut.Visibility);

                var listBox = Assert.IsType<ListBox>(sut.FindName("ResultsListBox"));
                var backdropBorder = Assert.IsType<Border>(sut.FindName("BackdropBorder"));
                var paletteCardBorder = Assert.IsType<Border>(sut.FindName("PaletteCardBorder"));
                Assert.True(System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(backdropBorder));
                Assert.True(System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(paletteCardBorder));
                Assert.True(VirtualizingPanel.GetIsVirtualizing(listBox));
                Assert.Equal(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(listBox));
                Assert.Equal(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(listBox));
                Assert.True(ScrollViewer.GetCanContentScroll(listBox));
                Assert.Equal(CommandPaletteViewModel.MaxResultCount, listBox.Items.Count);

                ScrollViewer? scrollViewer = FindVisualChild<ScrollViewer>(listBox);
                Assert.NotNull(scrollViewer);
                Assert.True(scrollViewer!.ViewportHeight > 100, $"ViewportHeight が潰れています: {scrollViewer.ViewportHeight}");

                // Act & Assert: LightTheme 切替後もエラー 0 件
                hostWindow.Resources.MergedDictionaries.Clear();
                hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("LightTheme.xaml"));
                hostWindow.UpdateLayout();

                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow.Close();
            }
        });
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed)
            {
                return typed;
            }

            T? found = FindVisualChild<T>(child);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }
}
