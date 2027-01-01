using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AudioEffector.Application.ApplicationServices;
using AudioEffector.Application.Common;
using AudioEffector.Domain.Entities;
using AudioEffector.Domain.Repositories;
using AudioEffector.Domain.ValueObjects;
using AudioEffector.Infrastructure.Library;
using AudioEffector.Presentation.Converters;
using AudioEffector.Presentation.Settings;
using AudioEffector.Presentation.ViewModels;
using AudioEffector.Presentation.Views;
using AudioEffector.Tests.Presentation.Diagnostics;
using AudioEffector.Tests.Presentation.Helpers;
using Moq;
using Xunit;

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="LibraryView"/> のリスト表示における展開楽曲リストの表示・バインディング・操作分離を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class LibraryViewTests
{
    private sealed class MainWindowHostStub : INotifyPropertyChanged
    {
        private bool _isSelectionMode;

        public event PropertyChangedEventHandler? PropertyChanged;

        public bool IsSelectionMode
        {
            get => _isSelectionMode;
            set
            {
                if (_isSelectionMode != value)
                {
                    _isSelectionMode = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelectionMode)));
                }
            }
        }

        public DeviceBrowserStub DeviceBrowser { get; } = new();
    }

    private sealed class DeviceBrowserStub : INotifyPropertyChanged
    {
        private bool _isTransferring;

        public event PropertyChangedEventHandler? PropertyChanged;

        public bool IsTransferring
        {
            get => _isTransferring;
            set
            {
                if (_isTransferring != value)
                {
                    _isTransferring = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsTransferring)));
                }
            }
        }
    }

    /// <summary>
    /// MainWindowRoot 名を持たない実 Window で <see cref="LibraryView"/> をホストし、
    /// 本番同様の XAML 名前スコープ境界下で <see cref="Window"/> 祖先バインディングを検証するスコープです。
    /// </summary>
    private sealed class HostWindowScope : IDisposable
    {
        public Window Window { get; }

        public HostWindowScope(UIElement content, MainWindowHostStub? dataContext = null)
        {
            Window = new Window
            {
                DataContext = dataContext ?? new MainWindowHostStub(),
                Content = content,
                Width = 960,
                Height = 640,
                Left = -32000,
                Top = -32000,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Opacity = 0,
                ShowInTaskbar = false,
                ShowActivated = false
            };
            Window.Show();
            Window.UpdateLayout();
        }

        public void Measure(Size availableSize) => Window.Measure(availableSize);

        public void Arrange(Rect finalRect) => Window.Arrange(finalRect);

        public void UpdateLayout() => Window.UpdateLayout();

        public void Dispose() => Window.Close();
    }

    private static LibraryViewModel CreateViewModel()
    {
        var trackRepoMock = new Mock<ITrackRepository>();
        var favoriteRepoMock = new Mock<IFavoriteRepository>();
        var metadataExtractor = new TagLibMetadataExtractor();
        var eventBus = new InMemoryEventBus();
        var libraryAppService = new LibraryApplicationService(
            trackRepoMock.Object,
            favoriteRepoMock.Object,
            metadataExtractor,
            eventBus);

        var audioServiceMock = new Mock<IAudioService>();
        var settingsServiceMock = new Mock<ISettingsService>();
        settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AppSettings());

        return new LibraryViewModel(
            libraryAppService,
            audioServiceMock.Object,
            settingsServiceMock.Object);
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

        if (!appResources.Contains("IndexConverter"))
        {
            appResources["IndexConverter"] = new IndexConverter();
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
        target["IndexConverter"] = new IndexConverter();
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in FindVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }

    /// <summary>
    /// リスト表示でアルバムのExpanderを展開した際、ダーク・ライト両テーマで詳細情報（トラック番号・再生中・お気に入り・曲名・アーティスト・再生時間・形式/音質）が表示され、バインディングエラーが0件であることを検証します。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void ListView展開楽曲リスト_Expander展開時_詳細項目が表示されバインディングエラーが0件であること(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = false;

            var track1 = new Track(
                TrackId.New(),
                AudioPath.Create(@"C:\Music\track1.flac"),
                "First Song",
                "Artist A",
                "Test Album",
                TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(34),
                trackNumber: 1,
                sampleRate: 96000,
                bitsPerSample: 24,
                format: "FLAC",
                isFavorite: true,
                isLossless: true,
                isHiRes: true)
            {
                FilePath = string.Empty
            };

            var track2 = new Track(
                TrackId.New(),
                AudioPath.Create(@"C:\Music\track2.wav"),
                "Playing Song",
                "Artist B feat. C",
                "Test Album",
                TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(12),
                trackNumber: 2,
                sampleRate: 44100,
                bitsPerSample: 16,
                format: "WAV",
                isFavorite: false,
                isLossless: true,
                isHiRes: false)
            {
                FilePath = string.Empty
            };

            var track3 = new Track(
                TrackId.New(),
                AudioPath.Create(@"C:\Music\track3.mp3"),
                "Bonus Track",
                "Artist A",
                "Test Album",
                TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(5),
                trackNumber: 0,
                bitrate: 320,
                sampleRate: 44100,
                bitsPerSample: 0,
                format: "MP3",
                isFavorite: false)
            {
                FilePath = string.Empty
            };

            var album = new Album("Test Album", "Artist A");
            album.AddTrack(track1);
            album.AddTrack(track2);
            album.AddTrack(track3);
            vm.SetTrackPlaying(track2, true);
            vm.Albums.Add(album);

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView
            {
                DataContext = vm
            };
            AttachThemeResources(sut.Resources, themeFileName);
            using var host = new HostWindowScope(sut);

            // Act
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var expander = FindVisualChildren<Expander>(sut).First();
            expander.IsExpanded = true;
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var trackNumberTexts = FindVisualChildren<TextBlock>(expander)
                .Where(tb => tb.Name == "TrackNumberText")
                .Select(tb => tb.Text)
                .ToArray();
            var trackTitleTexts = FindVisualChildren<TextBlock>(expander)
                .Where(tb => tb.Name == "TrackTitleText")
                .Select(tb => tb.Text)
                .ToArray();
            var trackArtistTexts = FindVisualChildren<TextBlock>(expander)
                .Where(tb => tb.Name == "TrackArtistText")
                .Select(tb => tb.Text)
                .ToArray();
            var trackDurationTexts = FindVisualChildren<TextBlock>(expander)
                .Where(tb => tb.Name == "TrackDurationText")
                .Select(tb => tb.Text)
                .ToArray();
            var favoriteIcons = FindVisualChildren<Button>(expander)
                .Where(b => b.Name == "FavoriteToggleButton")
                .Select(b => Assert.IsType<TextBlock>(b.Content).Text)
                .ToArray();
            var formatTexts = FindVisualChildren<TextBlock>(expander)
                .Where(tb => tb.Name == "TrackFormatText")
                .Select(tb => tb.Text)
                .ToArray();
            var formatBadgeVisibilities = FindVisualChildren<Border>(expander)
                .Where(b => b.Name == "TrackFormatBadge")
                .Select(b => b.Visibility)
                .ToArray();
            var qualityTexts = FindVisualChildren<TextBlock>(expander)
                .Where(tb => tb.Name == "TrackQualityText")
                .Select(tb => tb.Text)
                .ToArray();
            var qualityBadgeVisibilities = FindVisualChildren<Border>(expander)
                .Where(b => b.Name == "TrackQualityBadge")
                .Select(b => b.Visibility)
                .ToArray();
            var qualityTooltips = FindVisualChildren<StackPanel>(expander)
                .Where(sp => sp.Name == "TrackQualityPanel")
                .Select(sp => sp.ToolTip as string)
                .ToArray();

            // Assert
            Assert.False(listener.HasErrors, $"LibraryView ({themeFileName}) でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            Assert.Equal(["1", "▶", "-"], trackNumberTexts);
            Assert.Equal(["First Song", "Playing Song", "Bonus Track"], trackTitleTexts);
            Assert.Equal(["Artist A", "Artist B feat. C", "Artist A"], trackArtistTexts);
            Assert.Equal(["04:34", "05:12", "03:05"], trackDurationTexts);
            Assert.Equal(["★", "☆", "☆"], favoriteIcons);
            Assert.Equal(["FLAC", "WAV", "MP3"], formatTexts);
            Assert.Equal([Visibility.Visible, Visibility.Visible, Visibility.Visible], formatBadgeVisibilities);
            Assert.Equal(["Hi-Res", "Lossless", ""], qualityTexts);
            Assert.Equal([Visibility.Visible, Visibility.Visible, Visibility.Collapsed], qualityBadgeVisibilities);
            Assert.Equal(
                new string?[]
                {
                    TrackDisplayFormatter.FormatQualityInfo(track1),
                    TrackDisplayFormatter.FormatQualityInfo(track2),
                    TrackDisplayFormatter.FormatQualityInfo(track3)
                },
                qualityTooltips.AsEnumerable());
        });
    }

    /// <summary>
    /// お気に入りトグルボタン押下時に再生要求が誤発火せず、お気に入り状態および表示アイコンが即時更新されることを検証します。
    /// </summary>
    [Fact]
    public void FavoriteToggleButton_実行時_再生要求を発火せずお気に入り状態とアイコンが更新されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = false;

            var playbackFired = false;
            vm.PlaybackRequested += (_, _, _, _) => playbackFired = true;

            var track = new Track(
                TrackId.New(),
                AudioPath.Create(@"C:\Music\fav_test.flac"),
                "Favorite Song",
                "Artist X",
                "Album X",
                TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(20),
                trackNumber: 1,
                format: "FLAC",
                isFavorite: false)
            {
                FilePath = string.Empty
            };
            var album = new Album("Album X", "Artist X");
            album.AddTrack(track);
            vm.Albums.Add(album);

            EnsureApplicationResources();
            var sut = new LibraryView
            {
                DataContext = vm
            };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);

            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var expander = FindVisualChildren<Expander>(sut).First();
            expander.IsExpanded = true;
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var favButton = FindVisualChildren<Button>(expander).Single(b => b.Name == "FavoriteToggleButton");
            var favIcon = Assert.IsType<TextBlock>(favButton.Content);
            Assert.Equal("☆", favIcon.Text);

            // Act
            Assert.False(LibraryView.ShouldTriggerRowPlay(favIcon));
            favButton.Command.Execute(favButton.CommandParameter);
            host.UpdateLayout();

            // Assert
            Assert.True(track.IsFavorite);
            Assert.Equal("★", favIcon.Text);
            Assert.False(playbackFired);
        });
    }

    /// <summary>
    /// クリック元要素の種別に応じて、行クリック再生の発火可否が正しく判定されることを検証します。
    /// </summary>
    [Fact]
    public void ShouldTriggerRowPlay_クリック元要素の種別_子ボタンやCheckBoxはfalseそれ以外はtrueを返すこと()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var titleText = new TextBlock { Text = "Title" };
            var buttonChildText = new TextBlock { Text = "★" };
            var button = new Button { Content = buttonChildText };
            var checkBox = new CheckBox();

            var container = new StackPanel();
            container.Children.Add(titleText);
            container.Children.Add(button);
            container.Children.Add(checkBox);
            container.Measure(new Size(400, 100));
            container.Arrange(new Rect(0, 0, 400, 100));
            container.UpdateLayout();

            // Act
            var fromTitle = LibraryView.ShouldTriggerRowPlay(titleText);
            var fromButtonChild = LibraryView.ShouldTriggerRowPlay(buttonChildText);
            var fromButton = LibraryView.ShouldTriggerRowPlay(button);
            var fromCheckBox = LibraryView.ShouldTriggerRowPlay(checkBox);
            var fromNull = LibraryView.ShouldTriggerRowPlay(null);

            // Assert
            Assert.True(fromTitle);
            Assert.False(fromButtonChild);
            Assert.False(fromButton);
            Assert.False(fromCheckBox);
            Assert.False(fromNull);
        });
    }

    /// <summary>
    /// トラックの Format が空文字の場合、空の形式バッジ枠が表示されず Collapsed になることを検証します。
    /// </summary>
    [Fact]
    public void ListView展開楽曲リスト_Format空文字の場合_形式バッジ枠が非表示になること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = false;

            var track = new Track
            {
                Title = "No Format Song",
                Artist = "Artist Z",
                Album = "Album Z",
                Format = string.Empty,
                FilePath = string.Empty
            };
            var album = new Album("Album Z", "Artist Z");
            album.AddTrack(track);
            vm.Albums.Add(album);

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView
            {
                DataContext = vm
            };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);

            // Act
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var expander = FindVisualChildren<Expander>(sut).First();
            expander.IsExpanded = true;
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var formatBadge = FindVisualChildren<Border>(expander).Single(b => b.Name == "TrackFormatBadge");

            // Assert
            Assert.False(listener.HasErrors, $"バインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            Assert.Equal(Visibility.Collapsed, formatBadge.Visibility);
        });
    }

    /// <summary>
    /// ルーティングイベント経由で行上押下→離上した場合のみ再生が発火し、ボタン押下キャンセルやMouseLeave時は発火しないことを検証します。
    /// </summary>
    [Fact]
    public void ListTrackRow_ルーティングイベント経由のクリック操作_同一行内押下離上のみで再生が発火すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = false;

            var playedTracks = new List<Track?>();
            vm.PlaybackRequested += (_, startTrack, _, _) => playedTracks.Add(startTrack);

            var track = new Track(
                TrackId.New(),
                AudioPath.Create(@"C:\Music\click_test.flac"),
                "Click Song",
                "Artist C",
                "Album C",
                TimeSpan.FromMinutes(4),
                trackNumber: 1,
                format: "FLAC")
            {
                FilePath = string.Empty
            };
            var album = new Album("Album C", "Artist C");
            album.AddTrack(track);
            vm.Albums.Add(album);

            EnsureApplicationResources();
            var sut = new LibraryView
            {
                DataContext = vm
            };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);

            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var expander = FindVisualChildren<Expander>(sut).First();
            expander.IsExpanded = true;
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var rowBorder = FindVisualChildren<Border>(expander).Single(b => b.Name == "TrackRowBorder");
            var titleText = FindVisualChildren<TextBlock>(expander).Single(tb => tb.Name == "TrackTitleText");
            var favButton = FindVisualChildren<Button>(expander).Single(b => b.Name == "FavoriteToggleButton");
            var favIcon = Assert.IsType<TextBlock>(favButton.Content);

            // Act 1: ボタン上で押下し、曲名領域で離上（ボタン押下キャンセル相当）→ 再生されない
            favIcon.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = Mouse.MouseDownEvent,
                Source = favIcon
            });
            titleText.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = Mouse.MouseUpEvent,
                Source = titleText
            });

            // Assert 1
            Assert.Empty(playedTracks);

            // Act 2: 行上で押下後、MouseLeave してから再度離上（ドラッグキャンセル相当）→ 再生されない
            titleText.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = Mouse.MouseDownEvent,
                Source = titleText
            });
            rowBorder.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0)
            {
                RoutedEvent = UIElement.MouseLeaveEvent,
                Source = rowBorder
            });
            titleText.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = Mouse.MouseUpEvent,
                Source = titleText
            });

            // Assert 2
            Assert.Empty(playedTracks);

            // Act 3: 同一行の曲名領域で押下→離上 → 再生が1回発火する
            titleText.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = Mouse.MouseDownEvent,
                Source = titleText
            });
            titleText.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = Mouse.MouseUpEvent,
                Source = titleText
            });

            // Assert 3
            var played = Assert.Single(playedTracks);
            Assert.Same(track, played);
        });
    }

    /// <summary>
    /// リスト表示およびグリッド表示のアルバムコンテキストメニューに「アルバム詳細情報を表示」が含まれ、ShowAlbumInfoCommand へ接続されていることを検証します。
    /// </summary>
    [Theory]
    [InlineData(false, "AlbumListItemGrid")]
    [InlineData(true, "AlbumCardGrid")]
    public void AlbumContextMenu_表示モード別_アルバム詳細情報を表示メニューがShowAlbumInfoCommandに接続されていること(
        bool isGridView,
        string containerGridName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = isGridView;

            Album? requestedAlbum = null;
            vm.AlbumDetailRequested += album => requestedAlbum = album;

            var track = new Track(
                TrackId.New(),
                AudioPath.Create(@"C:\Music\ctx_test.flac"),
                "Context Song",
                "Context Artist",
                "Context Album",
                TimeSpan.FromMinutes(3),
                trackNumber: 1,
                format: "FLAC")
            {
                FilePath = string.Empty
            };
            var album = new Album("Context Album", "Context Artist");
            album.AddTrack(track);
            vm.Albums.Add(album);

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);

            // Act
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var albumGrid = FindVisualChildren<Grid>(sut).Single(g => g.Name == containerGridName);
            var contextMenu = Assert.IsType<ContextMenu>(albumGrid.ContextMenu);
            contextMenu.PlacementTarget = albumGrid;
            contextMenu.DataContext = album;

            var detailMenuItem = contextMenu.Items
                .OfType<MenuItem>()
                .Single(mi => string.Equals(mi.Header as string, "アルバム詳細情報を表示", StringComparison.Ordinal));
            var commandParameterBinding = System.Windows.Data.BindingOperations.GetBinding(
                detailMenuItem,
                MenuItem.CommandParameterProperty);
            detailMenuItem.Command?.Execute(album);

            // Assert
            Assert.False(listener.HasErrors, $"コンテキストメニュー評価でバインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            Assert.Same(vm.ShowAlbumInfoCommand, detailMenuItem.Command);
            Assert.NotNull(commandParameterBinding);
            Assert.Same(album, requestedAlbum);
        });
    }

    /// <summary>
    /// グリッド表示でアルバムアートサイズを Small/Medium/Large/ExtraLarge へ変更した際、
    /// カード幅・高さ、アートクリップ領域、SocketTray の位置・幅、左下/右下オーバーレイボタンが崩れず追従し
    /// バインディングエラー 0 件であることを検証します。
    /// </summary>
    [Theory]
    [InlineData(AlbumArtGridSize.Small, 100, 110, 140, 130)]
    [InlineData(AlbumArtGridSize.Medium, 130, 140, 170, 160)]
    [InlineData(AlbumArtGridSize.Large, 170, 180, 210, 200)]
    [InlineData(AlbumArtGridSize.ExtraLarge, 210, 220, 250, 240)]
    public void AlbumGridCard_アルバムアートサイズ変更時_カード幅とSocketTray位置幅とクリップ領域が追従しバインディングエラーがないこと(
        AlbumArtGridSize targetSize,
        double expectedArtSize,
        double expectedCardWidth,
        double expectedCardHeight,
        double expectedExpanderWidth)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = true;

            var track = new Track(
                TrackId.New(),
                AudioPath.Create(@"C:\Music\grid_size_test.flac"),
                "Grid Size Song",
                "Grid Artist",
                "Grid Album",
                TimeSpan.FromMinutes(3),
                trackNumber: 1,
                format: "FLAC")
            {
                FilePath = string.Empty
            };
            var album = new Album("Grid Album", "Grid Artist");
            album.AddTrack(track);
            vm.Albums.Add(album);

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);

            // Act: 初期レイアウト後にサイズ変更を適用して再レイアウト
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            vm.ApplyAlbumArtSize(targetSize);
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var gridListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumGridListBox");
            var expander = FindVisualChildren<Expander>(gridListBox).Single();
            var cardGrid = FindVisualChildren<Grid>(expander).Single(g => g.Name == "AlbumCardGrid");
            var artBorder = FindVisualChildren<Border>(expander).Single(b => b.Name == "AlbumArtBorder");
            var socketTray = FindVisualChildren<Border>(expander).Single(b => b.Name == "SocketTray");
            var tracksToggle = FindVisualChildren<System.Windows.Controls.Primitives.ToggleButton>(expander)
                .Single(t => t.Name == "AlbumTracksToggleButton");
            var infoButton = FindVisualChildren<Button>(expander).Single(b => b.Name == "AlbumInfoButton");

            // Assert
            Assert.False(listener.HasErrors, $"グリッド表示サイズ切替でバインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            Assert.Equal(expectedExpanderWidth, expander.Width);
            Assert.Equal(expectedCardWidth, cardGrid.Width);
            Assert.Equal(expectedCardHeight, cardGrid.Height);
            Assert.Equal(expectedArtSize, artBorder.ActualWidth);
            Assert.Equal(expectedArtSize, artBorder.ActualHeight);

            var clipGeometry = Assert.IsType<RectangleGeometry>(artBorder.Clip);
            Assert.Equal(expectedArtSize, clipGeometry.Rect.Width);
            Assert.Equal(expectedArtSize, clipGeometry.Rect.Height);

            Assert.Equal(expectedCardWidth, socketTray.Width);
            Assert.Equal(expectedCardHeight, Canvas.GetTop(socketTray));
            Assert.Equal(HorizontalAlignment.Left, tracksToggle.HorizontalAlignment);
            Assert.Equal(VerticalAlignment.Bottom, tracksToggle.VerticalAlignment);
            Assert.Equal(HorizontalAlignment.Right, infoButton.HorizontalAlignment);
            Assert.Equal(VerticalAlignment.Bottom, infoButton.VerticalAlignment);
        });
    }

    /// <summary>
    /// グリッド表示で大量アルバム（200件）をバインドした際、UI仮想化により生成されるビジュアルコンテナ数が全件より大幅に少なく、バインディングエラーが0件であることを検証します。
    /// </summary>
    [Fact]
    public void GridView_大量アルバム200件バインド時_UI仮想化により可視範囲周辺のみ生成されバインディングエラーが0件であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = true;

            for (int i = 0; i < 200; i++)
            {
                var album = new Album($"Album {i}", $"Artist {i}");
                album.AddTrack(new Track
                {
                    Title = $"Track {i}-1",
                    Artist = $"Artist {i}",
                    Album = $"Album {i}",
                    FilePath = string.Empty
                });
                vm.Albums.Add(album);
            }

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);

            // Act
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var gridListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumGridListBox");
            var realizedCardCount = FindVisualChildren<Grid>(gridListBox).Count(g => g.Name == "AlbumCardGrid");

            // Assert
            Assert.False(listener.HasErrors, $"グリッドビュー仮想化時にバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            Assert.True(realizedCardCount > 0, "アルバムカードが1件も生成されていません。");
            Assert.True(realizedCardCount < 50, $"グリッドビューのUI仮想化が有効になっていません: realizedCardCount={realizedCardCount}");
        });
    }

    /// <summary>
    /// グリッド表示で展開中アルバムから中盤へスクロールした際、リサイクルされたコンテナへ展開状態が持ち越されず、トラック0件の空アルバムでもバインディングエラーが発生しないことを検証します。
    /// </summary>
    [Fact]
    public void GridView_スクロールリサイクル時と空トラックアルバム混在時_展開状態が持ち越されずバインディングエラーが0件であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = true;

            for (int i = 0; i < 120; i++)
            {
                var album = new Album($"Album {i}", $"Artist {i}");
                if (i % 10 != 0)
                {
                    album.AddTrack(new Track
                    {
                        Title = $"Track {i}-1",
                        Artist = $"Artist {i}",
                        Album = $"Album {i}",
                        FilePath = string.Empty
                    });
                }

                vm.Albums.Add(album);
            }

            // 先頭アルバムを展開状態にする
            vm.GetOrCreateAlbumItem(vm.Albums[0]).IsTracksExpanded = true;

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);

            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var gridListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumGridListBox");
            var wrapPanel = FindVisualChildren<AudioEffector.Presentation.Controls.VirtualizingWrapPanel>(gridListBox).Single();

            // Act: 先頭アルバムが完全に画面外へ出る位置へスクロールしコンテナをリサイクルさせる
            wrapPanel.SetVerticalOffset(2400.0);
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var visibleExpanders = FindVisualChildren<Expander>(gridListBox).ToList();

            var expandedItems = visibleExpanders
                .Where(exp => exp.IsExpanded)
                .Select(exp => $"{(exp.DataContext as AlbumItemViewModel)?.Title ?? exp.DataContext?.ToString() ?? "null"} (IsTracksExpanded={(exp.DataContext as AlbumItemViewModel)?.IsTracksExpanded})")
                .ToList();

            // Assert
            Assert.False(listener.HasErrors, $"リサイクルおよび空アルバム描画時にバインディングエラーが検出されました: {string.Join("; ", listener.Errors)} / AllLogs: {string.Join(" | ", listener.AllLogs)}");
            Assert.NotEmpty(visibleExpanders);
            Assert.True(expandedItems.Count == 0, $"展開状態が残留した Expander があります (全{visibleExpanders.Count}件中): {string.Join(", ", expandedItems)}");
        });
    }

    /// <summary>
    /// グリッド表示で未展開カードの収録曲リストが事前生成されず、展開時にのみ生成されること、
    /// および許可されたアート背面シャドウ層（AlbumArtShadowBorder）以外に DropShadowEffect が存在しないことを検証します。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void GridView_未展開収録曲遅延生成とEffect排除_折りたたみ時は0件で展開時のみ生成されること(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = true;

            var album = new Album("Lazy Album", "Lazy Artist");
            for (int i = 1; i <= 5; i++)
            {
                album.AddTrack(new Track
                {
                    Title = $"Track {i}",
                    Artist = "Lazy Artist",
                    Album = "Lazy Album",
                    TrackNumber = (uint)i,
                    FilePath = string.Empty
                });
            }

            vm.Albums.Add(album);

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, themeFileName);
            using var host = new HostWindowScope(sut);

            // Act 1: 折りたたみ状態でレイアウト
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var gridListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumGridListBox");
            int collapsedTrackRowCount = FindVisualChildren<Grid>(gridListBox).Count(g => g.Name == "SocketTrackRowRoot");
            var unexpectedDropShadowElements = FindVisualChildren<UIElement>(gridListBox)
                .Where(el => el.Effect is System.Windows.Media.Effects.DropShadowEffect &&
                             !(el is Border { Name: "AlbumArtShadowBorder", Child: null, IsHitTestVisible: false } border && border.Effect.IsFrozen))
                .ToList();

            // Assert 1
            Assert.Equal(0, collapsedTrackRowCount);
            Assert.Empty(unexpectedDropShadowElements);

            // Act 2: カードを展開してレイアウト
            vm.GetOrCreateAlbumItem(album).IsTracksExpanded = true;
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var expandedTrackRows = FindVisualChildren<Grid>(gridListBox).Where(g => g.Name == "SocketTrackRowRoot").ToList();
            int expandedTrackRowCount = expandedTrackRows.Count;
            int socketCheckBoxCount = expandedTrackRows.Sum(row => FindVisualChildren<CheckBox>(row).Count());
            var socketTray = FindVisualChildren<Border>(gridListBox).Single(b => b.Name == "SocketTray");
            var unexpectedTrayDropShadows = FindVisualChildren<UIElement>(socketTray)
                .Where(el => el.Effect is System.Windows.Media.Effects.DropShadowEffect)
                .ToList();

            // Assert 2
            Assert.False(listener.HasErrors, $"グリッド展開時にバインディングエラーが検出されました ({themeFileName}): {string.Join("; ", listener.Errors)}");
            Assert.Equal(5, expandedTrackRowCount);
            Assert.Equal(0, socketCheckBoxCount);
            Assert.Empty(unexpectedTrayDropShadows);
        });
    }

    /// <summary>
    /// グリッド表示で機器選択モード（IsSelectionMode = true）かつ収録曲トレイ展開時でも、
    /// ミニトラックリスト（SocketTrackRowRoot）配下に CheckBox が生成されず、
    /// トラック番号と曲名が 2 列構成（Column 0 / Column 1）で表示されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AlbumGridSocketTracks_選択モード有無にかかわらず_ミニトラックリストにCheckBoxが生成されないこと(bool isSelectionMode)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = true;

            var album = new Album("Socket Album", "Socket Artist");
            for (int i = 1; i <= 3; i++)
            {
                album.AddTrack(new Track
                {
                    Title = $"Track {i}",
                    Artist = "Socket Artist",
                    Album = "Socket Album",
                    TrackNumber = (uint)i,
                    FilePath = string.Empty
                });
            }

            vm.Albums.Add(album);

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut, new MainWindowHostStub { IsSelectionMode = isSelectionMode });

            // Act
            vm.GetOrCreateAlbumItem(album).IsTracksExpanded = true;
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var gridListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumGridListBox");
            var socketRows = FindVisualChildren<Grid>(gridListBox).Where(g => g.Name == "SocketTrackRowRoot").ToList();
            int checkBoxCount = socketRows.Sum(row => FindVisualChildren<CheckBox>(row).Count());

            // Assert
            Assert.False(listener.HasErrors, $"ミニトラックリスト展開時にバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            Assert.Equal(3, socketRows.Count);
            Assert.Equal(0, checkBoxCount);

            foreach (var row in socketRows)
            {
                var trackButton = FindVisualChildren<Button>(row).Single();
                var contentGrid = Assert.IsType<Grid>(trackButton.Content);
                Assert.Equal(2, contentGrid.ColumnDefinitions.Count);

                var indexText = FindVisualChildren<TextBlock>(contentGrid).First();
                var titleMarquee = FindVisualChildren<AudioEffector.Presentation.Controls.MarqueeTextBlock>(contentGrid).Single();
                Assert.Equal(0, Grid.GetColumn(indexText));
                Assert.Equal(1, Grid.GetColumn(titleMarquee));
            }
        });
    }

    /// <summary>
    /// グリッド表示でアルバムアートサイズを 4 サイズ（Small/Medium/Large/ExtraLarge）へ切替えた際、
    /// VirtualizingWrapPanel の ItemWidth / ItemHeight が連動更新され、下部テキスト（アルバム名・アーティスト名）と
    /// オーバーレイボタンが ListBoxItem の描画領域内にクリップされず収まり、バインディングエラーが 0 件であることを検証します。
    /// </summary>
    [Theory]
    [InlineData(AlbumArtGridSize.Small, 140, 150)]
    [InlineData(AlbumArtGridSize.Medium, 170, 180)]
    [InlineData(AlbumArtGridSize.Large, 210, 220)]
    [InlineData(AlbumArtGridSize.ExtraLarge, 250, 260)]
    public void AlbumGridWrapPanel_アルバムアートサイズ切替時_セル寸法が追従し下部テキストとボタンがListBoxItem内に収まること(
        AlbumArtGridSize targetSize,
        double expectedItemWidth,
        double expectedItemHeight)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = true;

            for (int i = 0; i < 12; i++)
            {
                var album = new Album($"Album Title {i}", $"Artist Name {i}");
                album.AddTrack(new Track
                {
                    Title = $"Track {i}-1",
                    Artist = $"Artist Name {i}",
                    Album = $"Album Title {i}",
                    TrackNumber = 1,
                    FilePath = string.Empty
                });
                vm.Albums.Add(album);
            }

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);

            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            // Act: 対象サイズへ切替えて再レイアウト
            vm.ApplyAlbumArtSize(targetSize);
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var gridListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumGridListBox");
            var wrapPanel = FindVisualChildren<AudioEffector.Presentation.Controls.VirtualizingWrapPanel>(gridListBox).Single();
            var firstItem = FindVisualChildren<ListBoxItem>(gridListBox).First();
            var cardGrid = FindVisualChildren<Grid>(firstItem).Single(g => g.Name == "AlbumCardGrid");
            var marqueeTexts = FindVisualChildren<AudioEffector.Presentation.Controls.MarqueeTextBlock>(cardGrid).ToList();
            var tracksToggle = FindVisualChildren<System.Windows.Controls.Primitives.ToggleButton>(cardGrid)
                .Single(t => t.Name == "AlbumTracksToggleButton");
            var infoButton = FindVisualChildren<Button>(cardGrid).Single(b => b.Name == "AlbumInfoButton");

            // Assert
            Assert.False(listener.HasErrors, $"サイズ切替 ({targetSize}) でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            Assert.Equal(expectedItemWidth, wrapPanel.ItemWidth);
            Assert.Equal(expectedItemHeight, wrapPanel.ItemHeight);
            Assert.Equal(expectedItemWidth, firstItem.RenderSize.Width, precision: 2);
            Assert.Equal(expectedItemHeight, firstItem.RenderSize.Height, precision: 2);
            Assert.Equal(2, marqueeTexts.Count);

            foreach (var textControl in marqueeTexts)
            {
                Point topLeft = textControl.TranslatePoint(new Point(0, 0), firstItem);
                double bottom = topLeft.Y + textControl.ActualHeight;
                double right = topLeft.X + textControl.ActualWidth;
                Assert.True(topLeft.Y >= 0.0, $"{targetSize}: テキスト上端が ListBoxItem 外です (Y={topLeft.Y})");
                Assert.True(bottom <= firstItem.RenderSize.Height + 0.5, $"{targetSize}: テキスト下端が ListBoxItem からはみ出しています (bottom={bottom}, itemHeight={firstItem.RenderSize.Height})");
                Assert.True(right <= firstItem.RenderSize.Width + 0.5, $"{targetSize}: テキスト右端が ListBoxItem からはみ出しています (right={right}, itemWidth={firstItem.RenderSize.Width})");
            }

            Point toggleTopLeft = tracksToggle.TranslatePoint(new Point(0, 0), firstItem);
            Point infoTopLeft = infoButton.TranslatePoint(new Point(0, 0), firstItem);
            Assert.True(toggleTopLeft.Y + tracksToggle.ActualHeight <= firstItem.RenderSize.Height + 0.5);
            Assert.True(infoTopLeft.Y + infoButton.ActualHeight <= firstItem.RenderSize.Height + 0.5);
        });
    }

    /// <summary>
    /// アルバム一覧グリッドのアルバムアート Image に高品質スケーリング（Fant）が適用され、
    /// アートサイズ設定および DPI スケール更新に連動して AlbumArtLoader.DecodePixelWidth が切り替わることを検証します。
    /// </summary>
    [Theory]
    [InlineData(AlbumArtGridSize.Small, 1.0, 150)]
    [InlineData(AlbumArtGridSize.Medium, 1.0, 150)]
    [InlineData(AlbumArtGridSize.Medium, 1.5, 300)]
    [InlineData(AlbumArtGridSize.Large, 1.0, 300)]
    [InlineData(AlbumArtGridSize.Large, 2.0, 440)]
    [InlineData(AlbumArtGridSize.ExtraLarge, 1.0, 300)]
    [InlineData(AlbumArtGridSize.ExtraLarge, 1.5, 440)]
    public void AlbumGridArtImage_サイズとDPI連動時_Fantスケーリングと期待デコード解像度が適用されること(
        AlbumArtGridSize targetSize,
        double dpiScale,
        int expectedDecodeWidth)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = true;

            var album = new Album("HighRes Album", "HighRes Artist");
            album.AddTrack(new Track
            {
                Title = "Track 1",
                Artist = "HighRes Artist",
                Album = "HighRes Album",
                TrackNumber = 1,
                FilePath = string.Empty
            });
            vm.Albums.Add(album);

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);

            // Act
            vm.ApplyAlbumArtSize(targetSize);
            vm.UpdateDpiScale(dpiScale);
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var gridListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumGridListBox");
            var artImage = FindVisualChildren<Image>(gridListBox).First();

            // Assert
            Assert.False(listener.HasErrors, $"アルバムアート画像検証でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            Assert.Equal(BitmapScalingMode.Fant, RenderOptions.GetBitmapScalingMode(artImage));
            Assert.Equal(expectedDecodeWidth, AudioEffector.Presentation.AttachedProperties.AlbumArtLoader.GetDecodePixelWidth(artImage));
            Assert.Equal(expectedDecodeWidth, vm.AlbumArtDecodePixelWidth);
        });
    }

    /// <summary>
    /// リスト表示で機器選択モードの有無（IsSelectionMode = false / true）にかかわらず、
    /// Expander 展開後の列ヘッダーと展開楽曲行（TrackRowBorder）配下に CheckBox やスペーサーが生成されず、
    /// 8 列構成で整列しかつバインディングエラーが 0 件であることを検証します。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ListView展開楽曲リスト_選択モード有無にかかわらず_CheckBoxが生成されず8列構成でバインディングエラーが0件であること(bool isSelectionMode)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = false;

            var album = new Album("List Album", "List Artist");
            for (int i = 1; i <= 3; i++)
            {
                album.AddTrack(new Track(
                    TrackId.New(),
                    AudioPath.Create($@"C:\Music\list_{i}.flac"),
                    $"List Track {i}",
                    "List Artist",
                    "List Album",
                    TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(i * 10),
                    trackNumber: (uint)i,
                    format: "FLAC")
                {
                    FilePath = string.Empty
                });
            }

            vm.Albums.Add(album);

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut, new MainWindowHostStub { IsSelectionMode = isSelectionMode });

            // Act
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var expander = FindVisualChildren<Expander>(sut).First();
            expander.IsExpanded = true;
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var headerGrid = FindVisualChildren<Grid>(expander).Single(g => g.Name == "ListTrackHeaderGrid");
            var trackRows = FindVisualChildren<Border>(expander).Where(b => b.Name == "TrackRowBorder").ToList();
            int trackRowCheckBoxCount = trackRows.Sum(row => FindVisualChildren<CheckBox>(row).Count());

            // Assert
            Assert.False(listener.HasErrors, $"リスト展開楽曲リスト検証でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            Assert.Equal(8, headerGrid.ColumnDefinitions.Count);
            Assert.Empty(FindVisualChildren<Border>(headerGrid));
            Assert.Equal(3, trackRows.Count);
            Assert.Equal(0, trackRowCheckBoxCount);

            foreach (var row in trackRows)
            {
                var rowGrid = Assert.IsType<Grid>(row.Child);
                Assert.Equal(8, rowGrid.ColumnDefinitions.Count);
                for (int col = 0; col < 8; col++)
                {
                    Assert.Equal(headerGrid.ColumnDefinitions[col].Width, rowGrid.ColumnDefinitions[col].Width);
                }

                Assert.Equal(1, Grid.GetColumn(FindVisualChildren<TextBlock>(rowGrid).Single(tb => tb.Name == "TrackNumberText")));
                Assert.Equal(2, Grid.GetColumn(FindVisualChildren<Button>(rowGrid).Single(b => b.Name == "FavoriteToggleButton")));
                Assert.Equal(3, Grid.GetColumn(FindVisualChildren<TextBlock>(rowGrid).Single(tb => tb.Name == "TrackTitleText")));
                Assert.Equal(4, Grid.GetColumn(FindVisualChildren<TextBlock>(rowGrid).Single(tb => tb.Name == "TrackArtistText")));
                Assert.Equal(5, Grid.GetColumn(FindVisualChildren<StackPanel>(rowGrid).Single(sp => sp.Name == "TrackQualityPanel")));
                Assert.Equal(6, Grid.GetColumn(FindVisualChildren<TextBlock>(rowGrid).Single(tb => tb.Name == "TrackDurationText")));
                Assert.Equal(7, Grid.GetColumn(FindVisualChildren<Button>(rowGrid).Single(b => b.Name == "AddToPlaylistButton")));
            }
        });
    }

    /// <summary>
    /// 上部ツールバーがダーク・ライト両テーマで統一コンテナ・NeonComboBoxStyle・ツールバーボタンスタイル・テーマ連動アイコン色で描画され、バインディングエラーが0件であることを検証します。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void Toolbar_ダークライト両テーマ_統一コンテナとNeonComboBoxStyleおよびテーマ連動アイコンが適用されること(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();

            var expectedComboStyle = new Style(typeof(ComboBox));
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, themeFileName);
            sut.Resources["NeonComboBoxStyle"] = expectedComboStyle;
            using var host = new HostWindowScope(sut);

            // Act
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var toolbarBorder = FindVisualChildren<Border>(sut).Single(b => b.Name == "ToolbarBorder");
            var toolbarGrid = FindVisualChildren<Grid>(toolbarBorder).Single(g => g.Name == "ToolbarGrid");
            var sortComboBox = FindVisualChildren<ComboBox>(toolbarBorder).Single(cb => cb.Name == "SortComboBox");
            var sortDirectionButton = FindVisualChildren<Button>(toolbarBorder).Single(b => b.Name == "ToggleSortDirectionButton");
            var toggleToGridButton = FindVisualChildren<Button>(toolbarBorder).Single(b => b.Name == "ToggleToGridViewButton");
            var toggleToListButton = FindVisualChildren<Button>(toolbarBorder).Single(b => b.Name == "ToggleToListViewButton");

            var expectedPanelBrush = Assert.IsAssignableFrom<Brush>(sut.FindResource("SurfacePanelBrush"));
            var expectedBorderBrush = Assert.IsAssignableFrom<Brush>(sut.FindResource("SurfacePanelBorderBrush"));
            var expectedTextBrush = Assert.IsAssignableFrom<Brush>(sut.FindResource("TextForegroundBrush"));
            var expectedButtonStyle = Assert.IsType<Style>(sut.FindResource("SecondaryButtonStyle"));

            // Assert
            Assert.False(listener.HasErrors, $"ツールバー描画検証でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            Assert.Equal(expectedPanelBrush, toolbarBorder.Background);
            Assert.Equal(expectedBorderBrush, toolbarBorder.BorderBrush);
            Assert.Equal(new Thickness(0, 0, 0, 1), toolbarBorder.BorderThickness);
            Assert.Equal(new Thickness(12, 10, 12, 10), toolbarBorder.Padding);

            Assert.Equal(3, toolbarGrid.ColumnDefinitions.Count);
            Assert.True(toolbarGrid.ColumnDefinitions[0].Width.IsAuto);
            Assert.True(toolbarGrid.ColumnDefinitions[1].Width.IsStar);
            Assert.True(toolbarGrid.ColumnDefinitions[2].Width.IsAuto);

            Assert.Same(expectedComboStyle, sortComboBox.Style);
            Assert.Equal(160, sortComboBox.Width);
            Assert.Equal(28, sortComboBox.Height);
            Assert.True(sortComboBox.ActualWidth <= 160.1, $"SortComboBox が横幅いっぱいに引き伸ばされています (ActualWidth={sortComboBox.ActualWidth})");

            Assert.Same(expectedButtonStyle, sortDirectionButton.Style);
            Assert.Same(expectedButtonStyle, toggleToGridButton.Style);
            Assert.Same(expectedButtonStyle, toggleToListButton.Style);
            Assert.Equal(28, sortDirectionButton.Height);
            Assert.Equal(28, toggleToGridButton.Height);
            Assert.Equal(28, toggleToListButton.Height);

            var sortPath = Assert.IsType<System.Windows.Shapes.Path>(sortDirectionButton.Content);
            var gridPath = Assert.IsType<System.Windows.Shapes.Path>(toggleToGridButton.Content);
            var listPath = Assert.IsType<System.Windows.Shapes.Path>(toggleToListButton.Content);
            Assert.Equal(expectedTextBrush, sortPath.Fill);
            Assert.Equal(expectedTextBrush, gridPath.Fill);
            Assert.Equal(expectedTextBrush, listPath.Fill);
        });
    }

    /// <summary>
    /// グリッド表示とリスト表示を切り替えた際、表示切替ボタンが排他的に表示・非表示となることを検証します。
    /// </summary>
    [Fact]
    public void Toolbar_表示切替時_グリッドとリスト切替ボタンが排他的に表示されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            EnsureApplicationResources();

            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);

            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var toggleToGridButton = FindVisualChildren<Button>(sut).Single(b => b.Name == "ToggleToGridViewButton");
            var toggleToListButton = FindVisualChildren<Button>(sut).Single(b => b.Name == "ToggleToListViewButton");

            // Assert (初期: GridView)
            Assert.True(vm.IsGridView);
            Assert.Equal(Visibility.Collapsed, toggleToGridButton.Visibility);
            Assert.Equal(Visibility.Visible, toggleToListButton.Visibility);

            // Act (ListView へ切替)
            vm.ToggleViewCommand.Execute(null);
            host.UpdateLayout();

            // Assert (ListView)
            Assert.False(vm.IsGridView);
            Assert.Equal(Visibility.Visible, toggleToGridButton.Visibility);
            Assert.Equal(Visibility.Collapsed, toggleToListButton.Visibility);
        });
    }

    /// <summary>
    /// ツールバーのアルバム検索ボックス・プレースホルダー・クリアボタン・空状態メッセージが
    /// ダーク・ライト両テーマでバインディングエラー 0 件で描画され、入力とクリアに連動することを検証します。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void Toolbar_検索ボックス_ダークライト両テーマで描画されキーワード入力とクリアと空状態メッセージが連動すること(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.AlbumSearchDebounceDelay = TimeSpan.Zero;
            vm.Albums.Add(new Album("Discovery", "Daft Punk"));
            vm.Albums.Add(new Album("Currents", "Tame Impala"));

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();

            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, themeFileName);
            using var host = new HostWindowScope(sut);

            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var searchTextBox = FindVisualChildren<TextBox>(sut).Single(tb => tb.Name == "AlbumSearchTextBox");
            var placeholder = FindVisualChildren<TextBlock>(sut).Single(tb => tb.Name == "AlbumSearchPlaceholder");
            var clearButton = FindVisualChildren<Button>(sut).Single(b => b.Name == "ClearAlbumSearchButton");
            var emptyMessage = FindVisualChildren<StackPanel>(sut).Single(sp => sp.Name == "AlbumEmptyStatePanel");
            var emptyTitle = FindVisualChildren<TextBlock>(emptyMessage).Single(tb => tb.Name == "EmptyAlbumMessageTitle");
            var gridListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumGridListBox");
            var listListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumListBox");

            // Assert (初期状態: キーワード空)
            Assert.False(listener.HasErrors, $"検索ボックス描画でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            Assert.Same(vm.FilteredAlbums, gridListBox.ItemsSource);
            Assert.Same(vm.FilteredAlbums, listListBox.ItemsSource);
            Assert.Equal(Visibility.Visible, placeholder.Visibility);
            Assert.Equal(Visibility.Collapsed, clearButton.Visibility);
            Assert.Equal(Visibility.Collapsed, emptyMessage.Visibility);

            // Act 1: 一致しないキーワードを入力
            searchTextBox.Text = "NotFoundAlbum";
            host.UpdateLayout();

            // Assert 1
            Assert.Equal("NotFoundAlbum", vm.AlbumSearchKeyword);
            Assert.Empty(vm.FilteredAlbums);
            Assert.Equal(Visibility.Collapsed, placeholder.Visibility);
            Assert.Equal(Visibility.Visible, clearButton.Visibility);
            Assert.Equal(Visibility.Visible, emptyMessage.Visibility);
            Assert.Equal("一致するアルバムが見つかりません", emptyTitle.Text);

            // Act 2: クリアボタンのコマンドを実行
            clearButton.Command.Execute(null);
            host.UpdateLayout();

            // Assert 2
            Assert.Equal(string.Empty, vm.AlbumSearchKeyword);
            Assert.Equal(2, vm.FilteredAlbums.Count);
            Assert.Equal(Visibility.Visible, placeholder.Visibility);
            Assert.Equal(Visibility.Collapsed, clearButton.Visibility);
            Assert.Equal(Visibility.Collapsed, emptyMessage.Visibility);
            Assert.False(listener.HasErrors, $"検索クリア後にバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// ツールバー右端の作品数サマリー（AlbumSummaryTextBlock）がダーク・ライト両テーマで
    /// SecondaryTextForegroundBrush 適用・バインディングエラー 0 件で描画され、追加・検索・クリアに即時連動することを検証します。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void Toolbar_作品数サマリー_ダークライト両テーマで描画され追加と検索絞り込みに連動すること(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.AlbumSearchDebounceDelay = TimeSpan.Zero;
            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();

            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, themeFileName);
            using var host = new HostWindowScope(sut);

            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var summaryBlock = FindVisualChildren<TextBlock>(sut).Single(tb => tb.Name == "AlbumSummaryTextBlock");
            var expectedSecondaryBrush = Assert.IsAssignableFrom<Brush>(sut.FindResource("SecondaryTextForegroundBrush"));

            // Assert (初期)
            Assert.False(listener.HasErrors, $"作品数サマリー描画でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            Assert.Equal(2, Grid.GetColumn(summaryBlock));
            Assert.Equal(12, summaryBlock.FontSize);
            Assert.Equal(expectedSecondaryBrush, summaryBlock.Foreground);
            Assert.Equal("全 0 作品", summaryBlock.Text);

            // Act 1: アルバム追加
            vm.Albums.Add(new Album("Discovery", "Daft Punk"));
            vm.Albums.Add(new Album("Currents", "Tame Impala"));
            host.UpdateLayout();
            Assert.Equal("全 2 作品", summaryBlock.Text);

            // Act 2: 検索絞り込み
            vm.AlbumSearchKeyword = "Daft";
            host.UpdateLayout();
            Assert.Equal("1 / 2 作品", summaryBlock.Text);

            // Act 3: 検索クリア
            vm.ClearAlbumSearchCommand.Execute(null);
            host.UpdateLayout();
            Assert.Equal("全 2 作品", summaryBlock.Text);
            Assert.False(listener.HasErrors, $"作品数サマリー更新後にバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// SortComboBox に 7 種類の日本語ラベルがバインドされ、選択変更により並び順が切り替わること、および両テーマでバインディングエラーが 0 件であることを検証します。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void Toolbar_SortComboBox_7種類の日本語ラベルが表示され選択変更で並び順が切り替わること(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            var albumOldSmall = new Album("Alpha", "Artist B", year: 2001, tracks: new[]
            {
                new Track { Title = "T1", FilePath = string.Empty, Duration = TimeSpan.FromMinutes(3), FileSizeBytes = 5_000_000L }
            });
            var albumNewLarge = new Album("Beta", "Artist A", year: 2024, tracks: new[]
            {
                new Track { Title = "T2", FilePath = string.Empty, Duration = TimeSpan.FromMinutes(6), FileSizeBytes = 50_000_000L, IsHiRes = true, IsLossless = true },
                new Track { Title = "T3", FilePath = string.Empty, Duration = TimeSpan.FromMinutes(4), FileSizeBytes = 40_000_000L }
            });
            vm.Albums.Add(albumNewLarge);
            vm.Albums.Add(albumOldSmall);

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();

            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, themeFileName);
            using var host = new HostWindowScope(sut);

            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var sortComboBox = FindVisualChildren<ComboBox>(sut).Single(cb => cb.Name == "SortComboBox");
            var options = sortComboBox.Items.Cast<AlbumSortOption>().ToArray();

            // Assert (初期: 7項目日本語ラベル & Artist 選択)
            Assert.False(listener.HasErrors, $"SortComboBox 描画でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            Assert.Equal(
                ["アーティスト", "アルバム名", "リリース年", "収録数", "収録時間", "ハイレゾ・ロスレス", "データサイズ"],
                options.Select(o => o.DisplayName).ToArray());
            Assert.Equal("Artist", Assert.IsType<AlbumSortOption>(sortComboBox.SelectedItem).Key);

            // Act 1: リリース年（昇順）へ変更 → 2001 (Alpha) → 2024 (Beta)
            sortComboBox.SelectedItem = options.Single(o => o.Key == "ReleaseYear");
            host.UpdateLayout();

            // Assert 1
            Assert.Equal("ReleaseYear", vm.SelectedSortOption);
            Assert.Equal(["Alpha", "Beta"], vm.FilteredAlbums.Select(a => a.Title).ToArray());

            // Act 2: データサイズ（降順）へ変更 → Beta (90MB) → Alpha (5MB)
            sortComboBox.SelectedItem = options.Single(o => o.Key == "DataSize");
            vm.ToggleSortDirectionCommand.Execute(null);
            host.UpdateLayout();

            // Assert 2
            Assert.Equal("DataSize", vm.SelectedSortOption);
            Assert.False(vm.IsAscending);
            Assert.Equal(["Beta", "Alpha"], vm.FilteredAlbums.Select(a => a.Title).ToArray());
            Assert.False(listener.HasErrors, $"SortComboBox 操作後にバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// リスト表示で XAML 名前スコープに MainWindowRoot が存在しない Window ホスト下でも、
    /// IsSelectionMode および DeviceBrowser.IsTransferring に応じてアルバム選択 CheckBox が正しく制御され、
    /// バインディングエラーが 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void ListViewアルバム選択CheckBox_MainWindowRoot不在のWindowホスト下_選択モードと転送中状態に追従しBindingErrorが0件であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = false;

            var album = new Album("Selection Test Album", "Artist A");
            album.AddTrack(new Track(
                TrackId.New(),
                AudioPath.Create(@"C:\Music\sel1.flac"),
                "Song 1",
                "Artist A",
                "Selection Test Album",
                TimeSpan.FromMinutes(3),
                trackNumber: 1,
                format: "FLAC")
            {
                FilePath = string.Empty
            });
            vm.Albums.Add(album);

            var hostStub = new MainWindowHostStub
            {
                IsSelectionMode = false
            };

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();

            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut, hostStub);

            var checkBox = FindVisualChildren<CheckBox>(sut).First();

            // Assert (通常時: 非表示・有効)
            Assert.Equal(Visibility.Collapsed, checkBox.Visibility);
            Assert.True(checkBox.IsEnabled);
            Assert.False(listener.HasErrors, $"通常描画でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");

            // Act 1: 選択モード ON
            hostStub.IsSelectionMode = true;
            host.UpdateLayout();

            // Assert 1 (選択モード: 表示・有効)
            Assert.Equal(Visibility.Visible, checkBox.Visibility);
            Assert.True(checkBox.IsEnabled);
            Assert.False(listener.HasErrors, $"選択モード切替後にバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");

            // Act 2: 機器転送中 ON
            hostStub.DeviceBrowser.IsTransferring = true;
            host.UpdateLayout();

            // Assert 2 (機器転送中: 表示・無効)
            Assert.Equal(Visibility.Visible, checkBox.Visibility);
            Assert.False(checkBox.IsEnabled);
            Assert.False(listener.HasErrors, $"転送開始後にバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");

            // Act 3: 機器転送中 OFF / 選択モード OFF
            hostStub.DeviceBrowser.IsTransferring = false;
            hostStub.IsSelectionMode = false;
            host.UpdateLayout();

            // Assert 3 (復帰後: 非表示・有効)
            Assert.Equal(Visibility.Collapsed, checkBox.Visibility);
            Assert.True(checkBox.IsEnabled);
            Assert.False(listener.HasErrors, $"復帰後にバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// 仮想化リサイクル（VirtualizationMode=Recycling）が有効なリスト表示およびグリッド表示で、
    /// 大量アルバムのスクロール・表示切替・削除を行っても XAML バインディングエラーが 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void AlbumLists_仮想化リサイクル下でスクロールと切替を実施した際_BindingErrorが0件であること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = false;

            for (int i = 0; i < 40; i++)
            {
                var album = new Album($"Album {i:00}", $"Artist {i:00}");
                album.AddTrack(new Track(
                    TrackId.New(),
                    AudioPath.Create($@"C:\Music\album_{i:00}.flac"),
                    $"Track {i:00}",
                    $"Artist {i:00}",
                    $"Album {i:00}",
                    TimeSpan.FromMinutes(3),
                    trackNumber: 1,
                    format: "FLAC")
                {
                    FilePath = string.Empty
                });
                vm.Albums.Add(album);
            }

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();

            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);

            // Act 1: リスト表示で先頭→末尾→先頭スクロール
            var listBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumListBox");
            var listScrollViewer = FindVisualChildren<ScrollViewer>(listBox).First();
            listScrollViewer.ScrollToEnd();
            host.UpdateLayout();
            listScrollViewer.ScrollToHome();
            host.UpdateLayout();

            // Act 2: グリッド表示へ切り替え、先頭→末尾→先頭スクロール
            vm.IsGridView = true;
            host.UpdateLayout();
            var gridListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumGridListBox");
            var gridScrollViewer = FindVisualChildren<ScrollViewer>(gridListBox).First();
            gridScrollViewer.ScrollToEnd();
            host.UpdateLayout();
            gridScrollViewer.ScrollToHome();
            host.UpdateLayout();

            // Act 3: コレクションクリア（デタッチ・リサイクル発生）
            vm.Albums.Clear();
            host.UpdateLayout();

            // Assert
            Assert.False(listener.HasErrors, $"仮想化リサイクル操作中にバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// グリッド表示でスクロール往復・小刻み逆スクロール・リサイズ・ソート・検索・タブ切替を行っても、
    /// すべての表示中アルバムカードで正方形アート比率・再生アイコンサイズ・各種コマンド参照が維持されることを検証します。
    /// </summary>
    [Fact]
    public void GridView_コンテナリサイクルとレイアウト変動後_全表示カードの比率と再生アイコンサイズとコマンドが正常に維持されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = true;
            vm.AlbumSearchDebounceDelay = TimeSpan.Zero;

            // 最終行に端数（1件）が生じる 121 件を登録し、末尾スクロールで確実にコンテナがリサイクルプールへ待機する状態を作る
            for (int i = 0; i < 121; i++)
            {
                var album = new Album($"Album {i:000}", $"Artist {i % 15:00}");
                album.AddTrack(new Track(
                    TrackId.New(),
                    AudioPath.Create($@"C:\Music\grid_recycle_{i:000}.flac"),
                    $"Track {i:000}",
                    $"Artist {i % 15:00}",
                    $"Album {i:000}",
                    TimeSpan.FromMinutes(3),
                    trackNumber: 1,
                    format: "FLAC")
                {
                    FilePath = string.Empty
                });
                vm.Albums.Add(album);
            }

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();

            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);

            var gridListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumGridListBox");
            var wrapPanel = FindVisualChildren<AudioEffector.Presentation.Controls.VirtualizingWrapPanel>(gridListBox).Single();

            void AssertAllRealizedCardsHealthy(string phase)
            {
                var expanders = FindVisualChildren<Expander>(gridListBox).ToList();
                Assert.True(expanders.Count > 0, $"[{phase}] Expander が 0 件です。");

                var failures = new List<string>();
                foreach (var exp in expanders)
                {
                    var title = (exp.DataContext as AlbumItemViewModel)?.Title ?? exp.DataContext?.ToString() ?? "null";
                    if (Math.Abs(exp.Width - vm.AlbumExpanderWidth) > 0.1)
                    {
                        failures.Add($"{title}: Expander.Width={exp.Width} (expected {vm.AlbumExpanderWidth})");
                    }

                    var cardGrid = FindVisualChildren<Grid>(exp).FirstOrDefault(g => g.Name == "AlbumCardGrid");
                    if (cardGrid == null)
                    {
                        failures.Add($"{title}: AlbumCardGrid not found");
                        continue;
                    }

                    if (Math.Abs(cardGrid.Width - vm.AlbumCardWidth) > 0.1 || Math.Abs(cardGrid.Height - vm.AlbumCardHeight) > 0.1)
                    {
                        failures.Add($"{title}: CardGrid={cardGrid.Width}x{cardGrid.Height} (expected {vm.AlbumCardWidth}x{vm.AlbumCardHeight})");
                    }

                    if (cardGrid.RowDefinitions.Count > 0 && cardGrid.RowDefinitions[0].Height != vm.AlbumArtRowHeight)
                    {
                        failures.Add($"{title}: Row0.Height={cardGrid.RowDefinitions[0].Height} (expected {vm.AlbumArtRowHeight})");
                    }

                    var artBorder = FindVisualChildren<Border>(cardGrid).FirstOrDefault(b => b.Name == "AlbumArtBorder");
                    if (artBorder != null)
                    {
                        if (Math.Abs(artBorder.ActualWidth - vm.AlbumArtDisplaySize) > 0.5 ||
                            Math.Abs(artBorder.ActualHeight - vm.AlbumArtDisplaySize) > 0.5)
                        {
                            failures.Add($"{title}: ArtBorder.Actual={artBorder.ActualWidth}x{artBorder.ActualHeight} (expected {vm.AlbumArtDisplaySize}x{vm.AlbumArtDisplaySize})");
                        }

                        var playButton = FindVisualChildren<Button>(artBorder)
                            .FirstOrDefault(b => b.Name == "AlbumPlayOverlayButton");
                        if (playButton == null)
                        {
                            failures.Add($"{title}: AlbumPlayOverlayButton not found");
                        }
                        else
                        {
                            if (!ReferenceEquals(playButton.Command, vm.PlayAlbumCommand))
                            {
                                failures.Add($"{title}: PlayButton.Command={(playButton.Command == null ? "null" : "mismatch")}");
                            }

                            var overlayGrid = playButton.Content as Grid;
                            var paths = overlayGrid != null
                                ? overlayGrid.Children.OfType<System.Windows.Shapes.Path>().ToList()
                                : new List<System.Windows.Shapes.Path>();
                            if (paths.Count != 3)
                            {
                                failures.Add($"{title}: PlayPath count={paths.Count} (expected 3)");
                            }

                            foreach (var p in paths)
                            {
                                if (Math.Abs(p.Width - vm.AlbumPlayIconSize) > 0.1 || Math.Abs(p.Height - vm.AlbumPlayIconSize) > 0.1)
                                {
                                    failures.Add($"{title}: PlayPath={p.Width}x{p.Height} (expected {vm.AlbumPlayIconSize})");
                                }
                            }
                        }
                    }

                    var toggleBtn = FindVisualChildren<System.Windows.Controls.Primitives.ToggleButton>(cardGrid)
                        .FirstOrDefault(t => t.Name == "AlbumTracksToggleButton");
                    if (toggleBtn != null && !ReferenceEquals(toggleBtn.Command, vm.ToggleAlbumTracksCommand))
                    {
                        failures.Add($"{title}: ToggleButton.Command={(toggleBtn.Command == null ? "null" : "mismatch")}");
                    }

                    var infoBtn = FindVisualChildren<Button>(cardGrid)
                        .FirstOrDefault(b => b.Name == "AlbumInfoButton");
                    if (infoBtn != null && !ReferenceEquals(infoBtn.Command, vm.ShowAlbumInfoCommand))
                    {
                        failures.Add($"{title}: InfoButton.Command={(infoBtn.Command == null ? "null" : "mismatch")}");
                    }
                }

                Assert.True(failures.Count == 0, $"[{phase}] 不具合カード検出 ({failures.Count}件 / 全{expanders.Count}カード): {string.Join(" | ", failures.Take(10))}");
            }

            void FlushAndUpdate()
            {
                host.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher(System.Windows.Threading.DispatcherPriority.ContextIdle);
                host.UpdateLayout();
            }

            // Act & Assert 1: 初期表示（中盤で上下バッファ両方が効くコンテナを生成させる）
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            FlushAndUpdate();
            AssertAllRealizedCardsHealthy("Initial");

            wrapPanel.SetVerticalOffset(900.0);
            FlushAndUpdate();
            var midContainers = wrapPanel.Children.OfType<ListBoxItem>().ToList();
            AssertAllRealizedCardsHealthy("Mid_900");

            // Act & Assert 2: 末尾（最終行1件）へ移動してコンテナ数を減らし、余剰コンテナをプール待機＆Unloaded させる
            wrapPanel.SetVerticalOffset(wrapPanel.ExtentHeight);
            FlushAndUpdate();
            var endContainers = wrapPanel.Children.OfType<ListBoxItem>().ToList();
            var pooledContainers = midContainers.Where(c => !endContainers.Any(e => ReferenceEquals(e, c))).ToList();
            Assert.True(pooledContainers.Count > 0, $"プール待機コンテナが 0 件です (mid={midContainers.Count}, end={endContainers.Count})");
            AssertAllRealizedCardsHealthy("ScrollEnd_WithPooled");

            // Act & Assert 3: 中盤へ戻り、プール待機＋Unloaded を経たコンテナを復帰させる
            wrapPanel.SetVerticalOffset(1800.0);
            FlushAndUpdate();
            var resumedContainers = wrapPanel.Children.OfType<ListBoxItem>().ToList();
            var resumedFromPool = resumedContainers.FirstOrDefault(c => pooledContainers.Any(p => ReferenceEquals(p, c)));
            Assert.NotNull(resumedFromPool);
            AssertAllRealizedCardsHealthy("ResumedFromPool_1800");

            // プール復帰コンテナ上の再生・収録曲展開・詳細情報・ソケット内楽曲再生コマンド実行を検証
            var playedTracks = new List<Track?>();
            Album? requestedDetailAlbum = null;
            vm.PlaybackRequested += (_, startTrack, _, _) => playedTracks.Add(startTrack);
            vm.AlbumDetailRequested += album => requestedDetailAlbum = album;

            var resumedAlbumItem = Assert.IsType<AlbumItemViewModel>(resumedFromPool!.DataContext);
            var resumedPlayBtn = FindVisualChildren<Button>(resumedFromPool).Single(b => b.Name == "AlbumPlayOverlayButton");
            Assert.True(resumedPlayBtn.Command.CanExecute(resumedPlayBtn.CommandParameter));
            resumedPlayBtn.Command.Execute(resumedPlayBtn.CommandParameter);
            Assert.Single(playedTracks);
            Assert.Same(resumedAlbumItem.Model.Tracks[0], playedTracks[0]);

            var resumedInfoBtn = FindVisualChildren<Button>(resumedFromPool).Single(b => b.Name == "AlbumInfoButton");
            resumedInfoBtn.Command.Execute(resumedInfoBtn.CommandParameter);
            Assert.Same(resumedAlbumItem.Model, requestedDetailAlbum);

            var resumedToggleBtn = FindVisualChildren<System.Windows.Controls.Primitives.ToggleButton>(resumedFromPool)
                .Single(t => t.Name == "AlbumTracksToggleButton");
            resumedToggleBtn.Command.Execute(resumedToggleBtn.CommandParameter);
            FlushAndUpdate();
            Assert.True(resumedAlbumItem.IsTracksExpanded);

            var socketTrackBtn = FindVisualChildren<Grid>(resumedFromPool)
                .Where(g => g.Name == "SocketTrackRowRoot")
                .SelectMany(FindVisualChildren<Button>)
                .First();
            Assert.Same(vm.PlayTrackCommand, socketTrackBtn.Command);
            socketTrackBtn.Command.Execute(socketTrackBtn.CommandParameter);
            Assert.Equal(2, playedTracks.Count);
            resumedToggleBtn.Command.Execute(resumedToggleBtn.CommandParameter);
            FlushAndUpdate();

            // Act & Assert 4: 48px ずつ小刻みに上下スクロール（MouseWheel 相当）
            for (int step = 0; step < 12; step++)
            {
                wrapPanel.MouseWheelUp();
                FlushAndUpdate();
            }

            AssertAllRealizedCardsHealthy("AfterMouseWheelUp");

            for (int step = 0; step < 12; step++)
            {
                wrapPanel.MouseWheelDown();
                FlushAndUpdate();
            }

            AssertAllRealizedCardsHealthy("AfterMouseWheelDown");

            // Act & Assert 5: ウィンドウ幅を狭くしてコンテナをプール待機＆Unloaded → 元に戻して復帰
            host.Window.Width = 360;
            FlushAndUpdate();
            AssertAllRealizedCardsHealthy("NarrowWindow_360");
            host.Window.Width = 960;
            FlushAndUpdate();
            AssertAllRealizedCardsHealthy("RestoredWindow_960");

            // Act & Assert 6: ソート切替（ReplaceAll / Reset）
            vm.ToggleSortDirectionCommand.Execute(null);
            FlushAndUpdate();
            wrapPanel.SetVerticalOffset(900.0);
            FlushAndUpdate();
            AssertAllRealizedCardsHealthy("AfterSort");

            // Act & Assert 7: 検索絞り込み → クリア
            vm.AlbumSearchKeyword = "Album 001";
            FlushAndUpdate();
            AssertAllRealizedCardsHealthy("AfterSearchNarrow");
            vm.ClearAlbumSearchCommand.Execute(null);
            FlushAndUpdate();
            AssertAllRealizedCardsHealthy("AfterSearchClear");

            // Act & Assert 8: 非表示（タブ切替相当）→ 4サイズ全切替 → 再表示
            foreach (var targetSize in new[]
            {
                AlbumArtGridSize.Small,
                AlbumArtGridSize.Medium,
                AlbumArtGridSize.Large,
                AlbumArtGridSize.ExtraLarge
            })
            {
                sut.Visibility = Visibility.Collapsed;
                FlushAndUpdate();
                vm.ApplyAlbumArtSize(targetSize);
                sut.Visibility = Visibility.Visible;
                FlushAndUpdate();
                AssertAllRealizedCardsHealthy($"AfterTabSwitch_{targetSize}");
            }

            // Act & Assert 9: リスト表示切替 → グリッド復帰 → スクロール
            vm.IsGridView = false;
            FlushAndUpdate();
            vm.IsGridView = true;
            FlushAndUpdate();
            wrapPanel.SetVerticalOffset(1200.0);
            FlushAndUpdate();
            AssertAllRealizedCardsHealthy("AfterViewToggleAndScroll");

            Assert.False(listener.HasErrors, $"バインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// LibraryView の DataContext を初期 null から後付け・差し替えした場合でも、
    /// BindingProxy が最新 ViewModel へ追従して全カードの比率・再生アイコンサイズ・コマンドが正常動作し、
    /// バインディングエラーが 0 件であることを検証します。
    /// </summary>
    [Fact]
    public void GridView_DataContext後付けおよび差し替え時_BindingProxyが追従し全カードの比率とコマンドが正常動作すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm1 = CreateViewModel();
            vm1.IsGridView = true;
            vm1.ApplyAlbumArtSize(AlbumArtGridSize.Small);
            var album1 = new Album("First Album", "First Artist");
            album1.AddTrack(new Track { Title = "Track 1", Artist = "First Artist", Album = "First Album", FilePath = string.Empty });
            vm1.Albums.Add(album1);

            using var vm2 = CreateViewModel();
            vm2.IsGridView = true;
            vm2.ApplyAlbumArtSize(AlbumArtGridSize.ExtraLarge);
            var album2 = new Album("Second Album", "Second Artist");
            album2.AddTrack(new Track { Title = "Track 2", Artist = "Second Artist", Album = "Second Album", FilePath = string.Empty });
            vm2.Albums.Add(album2);

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();

            // 初期 DataContext = null をローカル明示設定して親 Window の DataContext を誤継承しない状態でホストへ配置
            var sut = new LibraryView { DataContext = null };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);
            host.UpdateLayout();

            // Act 1: vm1 (Small: Art=100, Icon=38) を後付け
            sut.DataContext = vm1;
            host.UpdateLayout();
            WpfStaTestHelper.FlushDispatcher(System.Windows.Threading.DispatcherPriority.ContextIdle);
            host.UpdateLayout();

            var gridListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumGridListBox");
            var artBorder1 = FindVisualChildren<Border>(gridListBox).Single(b => b.Name == "AlbumArtBorder");
            var playBtn1 = FindVisualChildren<Button>(gridListBox).Single(b => b.Name == "AlbumPlayOverlayButton");
            var paths1 = Assert.IsType<Grid>(playBtn1.Content).Children.OfType<System.Windows.Shapes.Path>().ToList();

            // Assert 1
            Assert.Equal(100.0, artBorder1.ActualWidth, precision: 1);
            Assert.Equal(100.0, artBorder1.ActualHeight, precision: 1);
            Assert.Same(vm1.PlayAlbumCommand, playBtn1.Command);
            Assert.Equal(3, paths1.Count);
            Assert.All(paths1, p =>
            {
                Assert.Equal(38.0, p.Width);
                Assert.Equal(38.0, p.Height);
            });

            // Act 2: vm2 (ExtraLarge: Art=210, Icon=78) へ差し替え
            var playedInVm2 = new List<Track?>();
            vm2.PlaybackRequested += (_, startTrack, _, _) => playedInVm2.Add(startTrack);
            sut.DataContext = vm2;
            host.UpdateLayout();
            WpfStaTestHelper.FlushDispatcher(System.Windows.Threading.DispatcherPriority.ContextIdle);
            host.UpdateLayout();

            var artBorder2 = FindVisualChildren<Border>(gridListBox).Single(b => b.Name == "AlbumArtBorder");
            var playBtn2 = FindVisualChildren<Button>(gridListBox).Single(b => b.Name == "AlbumPlayOverlayButton");
            var paths2 = Assert.IsType<Grid>(playBtn2.Content).Children.OfType<System.Windows.Shapes.Path>().ToList();
            playBtn2.Command.Execute(playBtn2.CommandParameter);

            // Assert 2
            Assert.Equal(210.0, artBorder2.ActualWidth, precision: 1);
            Assert.Equal(210.0, artBorder2.ActualHeight, precision: 1);
            Assert.Same(vm2.PlayAlbumCommand, playBtn2.Command);
            Assert.Equal(3, paths2.Count);
            Assert.All(paths2, p =>
            {
                Assert.Equal(78.0, p.Width);
                Assert.Equal(78.0, p.Height);
            });
            Assert.Single(playedInVm2);
            Assert.Same(album2.Tracks[0], playedInVm2[0]);
            Assert.False(listener.HasErrors, $"DataContext 切替時にバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// グリッド表示で最下段アルバムの収録曲トレイを展開した際、4 段階アートサイズすべてで上方向へ自動反転（Canvas.Top = -140）し、
    /// 上段アルバムでは下方向（Canvas.Top = AlbumCardHeight）へ展開されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(AlbumArtGridSize.Small, 140.0)]
    [InlineData(AlbumArtGridSize.Medium, 170.0)]
    [InlineData(AlbumArtGridSize.Large, 210.0)]
    [InlineData(AlbumArtGridSize.ExtraLarge, 250.0)]
    public void AlbumGridSocketTray_上段と最下段で展開時_4段階アートサイズで上下スマート反転すること(
        AlbumArtGridSize targetSize,
        double expectedCardHeight)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = true;
            vm.ApplyAlbumArtSize(targetSize);

            for (int i = 0; i < 60; i++)
            {
                var album = new Album($"Album {i:00}", $"Artist {i:00}");
                for (int t = 1; t <= 5; t++)
                {
                    album.AddTrack(new Track
                    {
                        Title = $"Track {i:00}-{t}",
                        Artist = $"Artist {i:00}",
                        Album = album.Title,
                        TrackNumber = (uint)t,
                        FilePath = string.Empty
                    });
                }

                vm.Albums.Add(album);
            }

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);

            void FlushLayout()
            {
                host.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher(System.Windows.Threading.DispatcherPriority.ContextIdle);
                host.UpdateLayout();
            }

            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            FlushLayout();

            var gridListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumGridListBox");
            var wrapPanel = FindVisualChildren<AudioEffector.Presentation.Controls.VirtualizingWrapPanel>(gridListBox).Single();

            // Act 1: 最上段アルバムを展開 -> 下向き（Canvas.Top = AlbumCardHeight）
            var topAlbum = vm.FilteredAlbums.First().Model;
            var topItem = vm.GetOrCreateAlbumItem(topAlbum);
            vm.ToggleAlbumTracks(topAlbum);
            FlushLayout();

            var topContainer = Assert.IsAssignableFrom<ListBoxItem>(gridListBox.ItemContainerGenerator.ContainerFromItem(topItem));
            var topTray = FindVisualChildren<Border>(topContainer).Single(b => b.Name == "SocketTray");

            // Assert 1
            Assert.False(topItem.IsTrayFlippedUp);
            Assert.Equal(expectedCardHeight, Canvas.GetTop(topTray));
            Assert.Equal(Visibility.Visible, topTray.Visibility);
            Assert.Equal(100, Panel.GetZIndex(topContainer));

            // Act 2: 最下段までスクロールして最終アルバムを展開 -> 上向き反転（Canvas.Top = -140）
            wrapPanel.SetVerticalOffset(wrapPanel.ExtentHeight);
            FlushLayout();

            var bottomAlbum = vm.FilteredAlbums.Last().Model;
            var bottomItem = vm.GetOrCreateAlbumItem(bottomAlbum);
            vm.ToggleAlbumTracks(bottomAlbum);
            FlushLayout();

            var bottomContainer = Assert.IsAssignableFrom<ListBoxItem>(gridListBox.ItemContainerGenerator.ContainerFromItem(bottomItem));
            var bottomTray = FindVisualChildren<Border>(bottomContainer).Single(b => b.Name == "SocketTray");

            // Assert 2
            Assert.False(topItem.IsTracksExpanded);
            Assert.False(topItem.IsTrayFlippedUp);
            Assert.True(bottomItem.IsTracksExpanded);
            Assert.True(bottomItem.IsTrayFlippedUp);
            Assert.Equal(-LibraryView.SocketTrayHeight, Canvas.GetTop(bottomTray));
            Assert.Equal(Visibility.Visible, bottomTray.Visibility);
            Assert.Equal(100, Panel.GetZIndex(bottomContainer));
            Assert.False(listener.HasErrors, $"上下スマート反転でバインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// Dark / Light 両テーマで SocketTray の背景が OverlayTraySurfaceBrush、曲名 MarqueeTextBlock の文字色が OverlayForegroundBrush を参照し、
    /// 十分なコントラスト比とバインディングエラー 0 件を満たすことを検証します。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml")]
    [InlineData("LightTheme.xaml")]
    public void AlbumGridSocketTray_両テーマで展開時_高不透明背景と明色曲名文字色で十分なコントラストを確保すること(string themeFileName)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = true;

            var album = new Album("Theme Album", "Theme Artist");
            album.AddTrack(new Track
            {
                Title = "Contrast Check Track",
                Artist = "Theme Artist",
                Album = "Theme Album",
                TrackNumber = 1,
                FilePath = string.Empty
            });
            vm.Albums.Add(album);

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, themeFileName);
            using var host = new HostWindowScope(sut);

            // Act
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            vm.ToggleAlbumTracks(album);
            host.UpdateLayout();
            WpfStaTestHelper.FlushDispatcher(System.Windows.Threading.DispatcherPriority.ContextIdle);
            host.UpdateLayout();

            var expectedTrayBg = Assert.IsType<SolidColorBrush>(sut.FindResource("OverlayTraySurfaceBrush"));
            var expectedTrackFg = Assert.IsType<SolidColorBrush>(sut.FindResource("OverlayForegroundBrush"));
            var socketTray = FindVisualChildren<Border>(sut).Single(b => b.Name == "SocketTray");
            var actualTrayBg = Assert.IsType<SolidColorBrush>(socketTray.Background);
            var trackRowRoot = FindVisualChildren<Grid>(socketTray).First(g => g.Name == "SocketTrackRowRoot");
            var trackMarquee = FindVisualChildren<AudioEffector.Presentation.Controls.MarqueeTextBlock>(trackRowRoot).Single();
            var actualTrackFg = Assert.IsType<SolidColorBrush>(trackMarquee.Foreground);

            // 白背景上でのアルファ合成色を考慮して最悪ケースのコントラスト比を評価
            var compositedBg = Color.FromRgb(
                (byte)(((actualTrayBg.Color.R * actualTrayBg.Color.A) + (255 * (255 - actualTrayBg.Color.A))) / 255),
                (byte)(((actualTrayBg.Color.G * actualTrayBg.Color.A) + (255 * (255 - actualTrayBg.Color.A))) / 255),
                (byte)(((actualTrayBg.Color.B * actualTrayBg.Color.A) + (255 * (255 - actualTrayBg.Color.A))) / 255));
            double contrastRatio = CalculateContrastRatio(actualTrackFg.Color, compositedBg);

            // Assert
            Assert.False(listener.HasErrors, $"テーマ {themeFileName} でバインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            Assert.Equal(expectedTrayBg.Color, actualTrayBg.Color);
            Assert.Equal(expectedTrackFg.Color, actualTrackFg.Color);
            Assert.True(actualTrayBg.Color.A >= 0xE6, $"トレイ背景の不透明度が不足しています: Alpha={actualTrayBg.Color.A}");
            Assert.True(contrastRatio >= 4.5, $"曲名文字色のコントラスト比が不足しています ({themeFileName}): {contrastRatio:F2}");
        });
    }

    /// <summary>
    /// ウィンドウ高さのリサイズにより下端余白が変化した際、展開中の収録曲トレイが自動で上下反転・復帰し、
    /// CloseExpandedAlbum 後に状態が残留しないことを検証します。
    /// </summary>
    [Fact]
    public void AlbumGridSocketTray_ウィンドウリサイズ時_展開中トレイの反転状態が自動追従し格納時にリセットされること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = true;

            for (int i = 0; i < 30; i++)
            {
                var album = new Album($"Resize Album {i:00}", "Resize Artist");
                album.AddTrack(new Track { Title = $"Track {i:00}", Artist = "Resize Artist", Album = album.Title, FilePath = string.Empty });
                vm.Albums.Add(album);
            }

            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "LightTheme.xaml");
            using var host = new HostWindowScope(sut);

            void FlushLayout()
            {
                host.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher(System.Windows.Threading.DispatcherPriority.ContextIdle);
                host.UpdateLayout();
            }

            // 2 行目（cardTop ≈ 180）が十分な高さ（700px）では下向き、縮小高さ（420px）では上向きになる位置を検証
            host.Window.Height = 700;
            FlushLayout();

            var gridListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumGridListBox");
            var wrapPanel = FindVisualChildren<AudioEffector.Presentation.Controls.VirtualizingWrapPanel>(gridListBox).Single();
            int itemsPerRow = AudioEffector.Presentation.Controls.VirtualizingWrapPanel.CalculateItemsPerRow(
                wrapPanel.ViewportWidth,
                vm.AlbumGridItemWidth);
            var secondRowAlbum = vm.FilteredAlbums[itemsPerRow].Model;
            var item = vm.GetOrCreateAlbumItem(secondRowAlbum);

            vm.ToggleAlbumTracks(secondRowAlbum);
            FlushLayout();
            Assert.False(item.IsTrayFlippedUp);

            // Act 1: 2 行目の下端余白が 148px 未満になるよう高さを縮小 -> 上向き反転
            host.Window.Height = 420;
            FlushLayout();
            var flippedWhileSmall = item.IsTrayFlippedUp;
            var containerSmall = Assert.IsAssignableFrom<ListBoxItem>(gridListBox.ItemContainerGenerator.ContainerFromItem(item));
            var traySmall = FindVisualChildren<Border>(containerSmall).Single(b => b.Name == "SocketTray");
            WaitForTrayAnimationSettled(traySmall);
            var topWhileSmall = Canvas.GetTop(traySmall);
            var visibilityWhileSmall = traySmall.Visibility;
            var opacityWhileSmall = traySmall.Opacity;
            var translateYWhileSmall = Assert.IsType<TranslateTransform>(traySmall.RenderTransform).Y;

            // Act 2: 十分な高さへ拡大 -> 下向き復帰（MultiDataTrigger 競合で不可視化しないことも検証）
            host.Window.Height = 700;
            FlushLayout();
            var flippedAfterExpand = item.IsTrayFlippedUp;
            var containerExpanded = Assert.IsAssignableFrom<ListBoxItem>(gridListBox.ItemContainerGenerator.ContainerFromItem(item));
            var trayExpanded = FindVisualChildren<Border>(containerExpanded).Single(b => b.Name == "SocketTray");
            WaitForTrayAnimationSettled(trayExpanded);
            var topAfterExpand = Canvas.GetTop(trayExpanded);
            var visibilityAfterExpand = trayExpanded.Visibility;
            var opacityAfterExpand = trayExpanded.Opacity;
            var translateYAfterExpand = Assert.IsType<TranslateTransform>(trayExpanded.RenderTransform).Y;

            // Act 3: 格納 -> リセット
            vm.CloseExpandedAlbum();
            FlushLayout();

            // Assert
            Assert.True(flippedWhileSmall);
            Assert.Equal(-LibraryView.SocketTrayHeight, topWhileSmall);
            Assert.Equal(Visibility.Visible, visibilityWhileSmall);
            Assert.Equal(1.0, opacityWhileSmall, precision: 3);
            Assert.Equal(0.0, translateYWhileSmall, precision: 3);

            Assert.False(flippedAfterExpand);
            Assert.Equal(vm.AlbumCardHeight, topAfterExpand);
            Assert.Equal(Visibility.Visible, visibilityAfterExpand);
            Assert.Equal(1.0, opacityAfterExpand, precision: 3);
            Assert.Equal(0.0, translateYAfterExpand, precision: 3);

            Assert.False(item.IsTracksExpanded);
            Assert.False(item.IsTrayFlippedUp);
        });
    }

    private static void WaitForTrayAnimationSettled(Border socketTray, int minWaitMs = 300, int timeoutMs = 1500)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var translate = Assert.IsType<TranslateTransform>(socketTray.RenderTransform);

        while (stopwatch.ElapsedMilliseconds < timeoutMs)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            void OnRendering(object? _, EventArgs __) => frame.Continue = false;
            CompositionTarget.Rendering += OnRendering;
            try
            {
                System.Windows.Threading.Dispatcher.PushFrame(frame);
            }
            finally
            {
                CompositionTarget.Rendering -= OnRendering;
            }

            if (stopwatch.ElapsedMilliseconds >= minWaitMs &&
                Math.Abs(socketTray.Opacity - 1.0) < 0.001 &&
                Math.Abs(translate.Y) < 0.01)
            {
                return;
            }
        }
    }

    /// <summary>
    /// 展開中に AlbumArtSize を変更した際、レイアウト更新後に再評価されて正しい上下反転状態へ追従することを検証します。
    /// </summary>
    [Fact]
    public void AlbumGridSocketTray_展開中のAlbumArtSize変更時_レイアウト更新後に反転状態が追従すること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = true;
            vm.ApplyAlbumArtSize(AlbumArtGridSize.Small);

            for (int i = 0; i < 30; i++)
            {
                var album = new Album($"Size Flip Album {i:00}", "Size Artist");
                album.AddTrack(new Track { Title = $"Track {i:00}", Artist = "Size Artist", Album = album.Title, FilePath = string.Empty });
                vm.Albums.Add(album);
            }

            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, "DarkTheme.xaml");
            using var host = new HostWindowScope(sut);

            void FlushLayout()
            {
                host.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher(System.Windows.Threading.DispatcherPriority.ContextIdle);
                host.UpdateLayout();
            }

            host.Window.Height = 560;
            FlushLayout();

            var gridListBox = FindVisualChildren<ListBox>(sut).Single(lb => lb.Name == "AlbumGridListBox");
            var wrapPanel = FindVisualChildren<AudioEffector.Presentation.Controls.VirtualizingWrapPanel>(gridListBox).Single();
            int itemsPerRow = AudioEffector.Presentation.Controls.VirtualizingWrapPanel.CalculateItemsPerRow(
                wrapPanel.ViewportWidth,
                vm.AlbumGridItemWidth);
            var secondRowAlbum = vm.FilteredAlbums[itemsPerRow].Model;
            var item = vm.GetOrCreateAlbumItem(secondRowAlbum);

            // Small (itemHeight=150, cardHeight=140): 2行目は下端余白十分 -> 下向き
            vm.ToggleAlbumTracks(secondRowAlbum);
            FlushLayout();
            Assert.False(item.IsTrayFlippedUp);

            // Act: ExtraLarge (itemHeight=260, cardHeight=250) へ拡大 -> レイアウト更新後に下端余白不足を検知して上向き反転
            vm.ApplyAlbumArtSize(AlbumArtGridSize.ExtraLarge);
            FlushLayout();
            WpfStaTestHelper.FlushDispatcher(System.Windows.Threading.DispatcherPriority.Loaded);
            FlushLayout();

            // Assert
            Assert.True(item.IsTrayFlippedUp);
            var container = Assert.IsAssignableFrom<ListBoxItem>(gridListBox.ItemContainerGenerator.ContainerFromItem(item));
            var tray = FindVisualChildren<Border>(container).Single(b => b.Name == "SocketTray");
            Assert.Equal(-LibraryView.SocketTrayHeight, Canvas.GetTop(tray));
        });
    }

    /// <summary>
    /// ダーク・ライト両テーマおよびグリッド・リスト両表示モードで、
    /// アルバム 0 件時は空状態パネル（アイコン・見出し・補足・フォルダスキャンボタン）が表示され、
    /// アルバム追加時は非表示になり、検索一致 0 件時はスキャンボタンなしで検索用文言が表示され、
    /// バインディングエラーが 0 件であることを検証します。
    /// </summary>
    [Theory]
    [InlineData("DarkTheme.xaml", true)]
    [InlineData("DarkTheme.xaml", false)]
    [InlineData("LightTheme.xaml", true)]
    [InlineData("LightTheme.xaml", false)]
    public void AlbumEmptyStatePanel_空状態と通常状態と検索0件_表示と文言とボタンが切り替わりバインディングエラーがないこと(
        string themeFileName,
        bool isGridView)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = isGridView;
            vm.AlbumSearchDebounceDelay = TimeSpan.Zero;

            var folderScanRequested = false;
            vm.FolderScanRequested += () => folderScanRequested = true;

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, themeFileName);
            sut.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AudioEffector;component/Presentation/Themes/Icons.xaml")
            });
            using var host = new HostWindowScope(sut);

            // Act 1: 初期状態（アルバム 0 件）
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var emptyPanel = FindVisualChildren<StackPanel>(sut).Single(sp => sp.Name == "AlbumEmptyStatePanel");
            var emptyIcon = FindVisualChildren<System.Windows.Shapes.Path>(emptyPanel).Single(p => p.Name == "AlbumEmptyStateIcon");
            var titleText = FindVisualChildren<TextBlock>(emptyPanel).Single(tb => tb.Name == "EmptyAlbumMessageTitle");
            var subtitleText = FindVisualChildren<TextBlock>(emptyPanel).Single(tb => tb.Name == "EmptyAlbumMessageSubtitle");
            var scanButton = FindVisualChildren<Button>(emptyPanel).Single(b => b.Name == "EmptyAlbumScanFolderButton");

            // Assert 1: ライブラリ空状態の表示・リソース解決・コマンド動作
            Assert.Equal(Visibility.Visible, emptyPanel.Visibility);
            Assert.NotNull(emptyIcon.Data);
            Assert.Equal("表示するアルバムがありません", titleText.Text);
            Assert.Equal("フォルダをスキャンして楽曲を追加してください", subtitleText.Text);
            Assert.Equal(Visibility.Visible, scanButton.Visibility);
            Assert.IsType<SolidColorBrush>(titleText.Foreground);
            Assert.IsType<SolidColorBrush>(subtitleText.Foreground);

            var windowBg = Assert.IsType<SolidColorBrush>(sut.FindResource("WindowBackgroundBrush")).Color;
            var titleFg = ((SolidColorBrush)titleText.Foreground).Color;
            Assert.True(
                CalculateContrastRatio(titleFg, windowBg) >= 4.5,
                $"({themeFileName}) 空状態見出しのコントラスト比が不足しています: {CalculateContrastRatio(titleFg, windowBg):F2}");

            scanButton.Command.Execute(scanButton.CommandParameter);
            Assert.True(folderScanRequested);

            // Act 2: アルバムを 1 件追加
            var album = new Album("Sample Album", "Sample Artist");
            album.AddTrack(new Track { Title = "Sample Track", Artist = "Sample Artist", Album = "Sample Album", FilePath = string.Empty });
            vm.Albums.Add(album);
            host.UpdateLayout();

            // Assert 2: 通常状態では空状態パネルが非表示
            Assert.Equal(Visibility.Collapsed, emptyPanel.Visibility);

            // Act 3: 検索一致 0 件
            vm.AlbumSearchKeyword = "NoMatchKeyword";
            host.UpdateLayout();

            // Assert 3: 検索一致 0 件時は文言が切り替わり、フォルダスキャンボタンは非表示
            Assert.Equal(Visibility.Visible, emptyPanel.Visibility);
            Assert.Equal("一致するアルバムが見つかりません", titleText.Text);
            Assert.Equal("検索キーワードを変更またはクリアしてください", subtitleText.Text);
            Assert.Equal(Visibility.Collapsed, scanButton.Visibility);
            Assert.False(listener.HasErrors, $"LibraryView ({themeFileName}, Grid={isGridView}) でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
        });
    }

    /// <summary>
    /// グリッド表示およびリスト表示のアルバムアートにおいて、シャドウ用 Border がアートの角丸クリップおよび画像描画から分離された背面兄弟として配置され、
    /// DarkTheme / LightTheme 両方で静的 DropShadowEffect が適用されバインディングエラーが0件であることを検証します（Issue #199）。
    /// </summary>
    [Theory]
    [InlineData(true, "DarkTheme.xaml", "AlbumArtShadowBorder", "AlbumArtBorder", "AlbumGridArtDropShadowEffect", 3.0)]
    [InlineData(true, "LightTheme.xaml", "AlbumArtShadowBorder", "AlbumArtBorder", "AlbumGridArtDropShadowEffect", 3.0)]
    [InlineData(false, "DarkTheme.xaml", "ListAlbumArtShadowBorder", "ListAlbumArtBorder", "AlbumListArtDropShadowEffect", 2.0)]
    [InlineData(false, "LightTheme.xaml", "ListAlbumArtShadowBorder", "ListAlbumArtBorder", "AlbumListArtDropShadowEffect", 2.0)]
    public void AlbumArtShadow_表示モードとテーマ別_背面兄弟Borderに静的DropShadowEffectが分離適用されクリップされないこと(
        bool isGridView,
        string themeFileName,
        string shadowBorderName,
        string artBorderName,
        string expectedResourceKey,
        double expectedCornerRadius)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var vm = CreateViewModel();
            vm.IsGridView = isGridView;

            var album = new Album("Shadow Album", "Shadow Artist");
            album.AddTrack(new Track
            {
                Title = "Shadow Track",
                Artist = "Shadow Artist",
                Album = "Shadow Album",
                FilePath = string.Empty
            });
            vm.Albums.Add(album);

            using var listener = new BindingErrorTraceListener();
            EnsureApplicationResources();
            var sut = new LibraryView { DataContext = vm };
            AttachThemeResources(sut.Resources, themeFileName);
            using var host = new HostWindowScope(sut);

            // Act
            host.Measure(new Size(960, 640));
            host.Arrange(new Rect(0, 0, 960, 640));
            host.UpdateLayout();

            var shadowBorder = FindVisualChildren<Border>(sut).Single(b => b.Name == shadowBorderName);
            var artBorder = FindVisualChildren<Border>(sut).Single(b => b.Name == artBorderName);
            var expectedEffect = Assert.IsType<System.Windows.Media.Effects.DropShadowEffect>(sut.TryFindResource(expectedResourceKey));
            var parentGrid = Assert.IsType<Grid>(VisualTreeHelper.GetParent(shadowBorder));

            // Assert
            Assert.False(listener.HasErrors, $"LibraryView ({themeFileName}, Grid={isGridView}) でバインディングエラーが検出されました: {string.Join("; ", listener.Errors)}");
            Assert.Same(parentGrid, VisualTreeHelper.GetParent(artBorder));
            Assert.True(parentGrid.Children.IndexOf(shadowBorder) < parentGrid.Children.IndexOf(artBorder));
            Assert.Null(shadowBorder.Child);
            Assert.False(shadowBorder.IsHitTestVisible);
            Assert.False(shadowBorder.ClipToBounds);
            Assert.Null(shadowBorder.Clip);
            Assert.Same(expectedEffect, shadowBorder.Effect);
            Assert.True(expectedEffect.IsFrozen);
            Assert.Equal(new CornerRadius(expectedCornerRadius), shadowBorder.CornerRadius);

            Assert.Null(artBorder.Effect);
            Assert.True(artBorder.ClipToBounds);
            Assert.IsType<RectangleGeometry>(artBorder.Clip);
            Assert.Equal(new CornerRadius(expectedCornerRadius), artBorder.CornerRadius);
        });
    }

    private static double CalculateContrastRatio(Color foreground, Color background)
    {
        static double RelativeLuminance(Color c)
        {
            static double Linearize(byte channel)
            {
                double s = channel / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }

            return (0.2126 * Linearize(c.R)) + (0.7152 * Linearize(c.G)) + (0.0722 * Linearize(c.B));
        }

        double l1 = RelativeLuminance(foreground);
        double l2 = RelativeLuminance(background);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }
}
