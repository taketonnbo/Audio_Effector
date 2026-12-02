using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Helpers;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// BreadcrumbBarView の Dark / Light 両テーマ描画・バインディングエラー 0 件・表示切替・兄弟ドロップダウン UI 仮想化設定を検証する単体テスト
/// </summary>
public sealed class BreadcrumbBarViewTests
{
    /// <summary>
    /// Dark / Light 両テーマで BreadcrumbBarView を実 WPF 描画した際にバインディングエラーが発生せず高さ 28px で描画されることを検証します
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void BreadcrumbBarView_DarkおよびLightテーマ描画時_バインディングエラー0件かつ高さ28pxで表示されること(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var converterScope = WpfStaTestHelper.EnsureAppConverterResources();
            var bindingErrors = new List<string>();
            var listener = new BindingErrorCaptureListener(bindingErrors);
            PresentationTraceSources.DataBindingSource.Listeners.Add(listener);

            var album1 = new Album { Title = "Album One", Artist = "Artist 1" };
            var album2 = new Album { Title = "Album Two", Artist = "Artist 2" };
            var context = new StaticViewTestContext
            {
                CurrentViewType = ViewType.AlbumDetail,
                IsBreadcrumbVisible = true,
                CurrentAlbum = album1,
                Albums = [album1, album2]
            };

            Window? hostWindow = null;
            using var vm = new BreadcrumbBarViewModel(context);
            try
            {
                var sut = new BreadcrumbBarView { DataContext = vm };
                hostWindow = new Window
                {
                    Width = 900,
                    Height = 160,
                    WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false,
                    Left = -10000,
                    Top = -10000,
                    Content = sut
                };
                hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary(themeFileName));

                // Act
                hostWindow.Show();
                hostWindow.UpdateLayout();

                var rootBorder = Assert.IsType<Border>(sut.FindName("BreadcrumbRootBorder"));
                var itemsControl = Assert.IsType<ItemsControl>(sut.FindName("BreadcrumbItemsControl"));

                // Assert
                Assert.Empty(bindingErrors);
                Assert.Equal(Visibility.Visible, sut.Visibility);
                Assert.Equal(28.0, rootBorder.ActualHeight, 1);
                Assert.Equal(3, itemsControl.Items.Count);
            }
            finally
            {
                hostWindow?.Close();
                PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
            }
        });
    }

    /// <summary>
    /// IsVisible が false に切り替わった際に BreadcrumbBarView が Visibility.Collapsed となり描画抑止されることを検証します
    /// </summary>
    [Fact]
    public void BreadcrumbBarView_IsVisibleがFalseの時_VisibilityCollapsedになること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var converterScope = WpfStaTestHelper.EnsureAppConverterResources();
            var context = new StaticViewTestContext
            {
                CurrentViewType = ViewType.Albums,
                IsBreadcrumbVisible = true
            };

            Window? hostWindow = null;
            using var vm = new BreadcrumbBarViewModel(context);
            try
            {
                var sut = new BreadcrumbBarView { DataContext = vm };
                hostWindow = new Window
                {
                    Width = 800,
                    Height = 120,
                    WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false,
                    Left = -10000,
                    Top = -10000,
                    Content = sut
                };
                hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("DarkTheme.xaml"));
                hostWindow.Show();
                hostWindow.UpdateLayout();
                Assert.Equal(Visibility.Visible, sut.Visibility);

                // Act
                context.IsBreadcrumbVisible = false;
                context.NotifyStateChanged();
                hostWindow.UpdateLayout();

                // Assert
                Assert.Equal(Visibility.Collapsed, sut.Visibility);
            }
            finally
            {
                hostWindow?.Close();
            }
        });
    }

    /// <summary>
    /// 兄弟ドロップダウンの Popup 内 ListBox に UI 仮想化 4 属性が正しく設定されていることを検証します
    /// </summary>
    [Fact]
    public void BreadcrumbBarView_兄弟ドロップダウンPopup内ListBox_UI仮想化4属性が設定されていること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var converterScope = WpfStaTestHelper.EnsureAppConverterResources();
            var albums = new List<Album>();
            for (int i = 0; i < 200; i++)
            {
                albums.Add(new Album { Title = $"Album {i:D3}", Artist = $"Artist {i:D3}" });
            }

            var context = new StaticViewTestContext
            {
                CurrentViewType = ViewType.AlbumDetail,
                IsBreadcrumbVisible = true,
                CurrentAlbum = albums[0],
                Albums = albums
            };

            Window? hostWindow = null;
            using var vm = new BreadcrumbBarViewModel(context);
            try
            {
                var sut = new BreadcrumbBarView { DataContext = vm };
                hostWindow = new Window
                {
                    Width = 900,
                    Height = 200,
                    WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false,
                    Left = -10000,
                    Top = -10000,
                    Content = sut
                };
                hostWindow.Resources.MergedDictionaries.Add(WpfStaTestHelper.CreateThemeDictionary("DarkTheme.xaml"));
                hostWindow.Show();
                hostWindow.UpdateLayout();

                var itemsControl = Assert.IsType<ItemsControl>(sut.FindName("BreadcrumbItemsControl"));
                var leafContainer = itemsControl.ItemContainerGenerator.ContainerFromIndex(2);
                Assert.NotNull(leafContainer);

                // Act
                var popup = FindVisualChild<Popup>(leafContainer);
                Assert.NotNull(popup);
                var listBox = FindVisualChild<ListBox>(popup.Child);

                // Assert
                Assert.NotNull(listBox);
                Assert.True(VirtualizingPanel.GetIsVirtualizing(listBox));
                Assert.Equal(VirtualizationMode.Recycling, VirtualizingPanel.GetVirtualizationMode(listBox));
                Assert.Equal(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(listBox));
                Assert.True(ScrollViewer.GetCanContentScroll(listBox));
            }
            finally
            {
                hostWindow?.Close();
            }
        });
    }

    private static T? FindVisualChild<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root == null)
        {
            return null;
        }

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed)
            {
                return typed;
            }

            var nested = FindVisualChild<T>(child);
            if (nested != null)
            {
                return nested;
            }
        }

        return null;
    }

    private sealed class BindingErrorCaptureListener(List<string> errors) : TraceListener
    {
        public override void Write(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                errors.Add(message);
            }
        }

        public override void WriteLine(string? message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                errors.Add(message);
            }
        }
    }

    private sealed class StaticViewTestContext : IBreadcrumbContext
    {
        public ViewType CurrentViewType { get; set; } = ViewType.Albums;
        public bool IsBreadcrumbVisible { get; set; } = true;
        public Album? CurrentAlbum { get; set; }
        public IReadOnlyList<Album> Albums { get; set; } = Array.Empty<Album>();
        public UserPlaylist? SelectedPlaylist { get; set; }
        public string CurrentPlaylistName { get; set; } = string.Empty;
        public IReadOnlyList<UserPlaylist> UserPlaylists { get; set; } = Array.Empty<UserPlaylist>();
        public ArtistGroup? SelectedArtist { get; set; }
        public IReadOnlyList<ArtistGroup> Artists { get; set; } = Array.Empty<ArtistGroup>();
        public string CurrentFolderPath { get; set; } = string.Empty;
        public MainViewModel.DeviceViewModel? SelectedDevice { get; set; }
        public IReadOnlyList<MainViewModel.DeviceViewModel> ConnectedDevices { get; set; } = Array.Empty<MainViewModel.DeviceViewModel>();
        public string CurrentDevicePath { get; set; } = string.Empty;
        public EqualizerPreset? SelectedEqualizerPreset { get; set; }
        public bool IsEqualizerCustom { get; set; }
        public IReadOnlyList<EqualizerPreset> EqualizerPresets { get; set; } = Array.Empty<EqualizerPreset>();

        public event EventHandler? StateChanged;

        public void NotifyStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
        public void SwitchView(ViewType viewType) { }
        public void NavigateToAlbumDetail(Album album) { }
        public void SelectPlaylist(UserPlaylist playlist) { }
        public void ShowPlaylistSelector() { }
        public void SelectArtist(ArtistGroup? artist) { }
        public void NavigateFolderPath(string path) { }
        public void SelectDevice(MainViewModel.DeviceViewModel device) { }
        public void NavigateDevicePath(string path) { }
        public void SelectEqualizerPreset(EqualizerPreset preset) { }
    }
}
