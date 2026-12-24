using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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

namespace AudioEffector.Tests.Presentation.Views;

/// <summary>
/// <see cref="RecentView"/> の右端「時間」列の余白・列幅・右端揃え整合・テーマ対応およびバインディングエラー 0 件を検証するテストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class RecentViewTests
{
    /// <summary>
    /// 右側パネル開閉ハンドル（MainWindow.xaml の RightPanelToggleButton 内 HandleBorder）の通常幅
    /// </summary>
    private const double RightPanelHandleWidth = 18.0;

    /// <summary>
    /// 右側パネル開閉ハンドルのホバー拡張幅
    /// </summary>
    private const double RightPanelHandleHoverWidth = 24.0;

    /// <summary>
    /// 期待する時間列の固定幅
    /// </summary>
    private const double ExpectedDurationColumnWidth = 80.0;

    /// <summary>
    /// 期待する時間列の右余白
    /// </summary>
    private const double ExpectedDurationRightMargin = 28.0;

    /// <summary>
    /// ダーク／ライト両テーマで RecentView を描画した際、スクロールバー非表示時および表示時のいずれでも
    /// ヘッダと行テンプレートの右端「時間」列が列幅 80px・右余白 28px で右側パネル開閉ハンドル幅（18px／ホバー24px）を上回り、
    /// ヘッダ「時間」と各行の再生時間の右端揃え位置が一致し、BindingError が 0 件であることを検証します。
    /// </summary>
    [Theory]
    [InlineData("Presentation/Themes/DarkTheme.xaml", 6)]
    [InlineData("Presentation/Themes/LightTheme.xaml", 6)]
    [InlineData("Presentation/Themes/DarkTheme.xaml", 25)]
    [InlineData("Presentation/Themes/LightTheme.xaml", 25)]
    public void RecentView_右端時間列_ハンドル幅を上回る右余白と右端揃え一致およびBindingError0件であること(string themePath, int trackCount)
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            using var listener = new BindingErrorTraceListener();
            var themeDict = WpfStaTestHelper.CreateThemeDictionary(themePath);
            var commonStylesDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/CommonControlStyles.xaml");
            var scrollBarDict = WpfStaTestHelper.CreateThemeDictionary("Presentation/Themes/ScrollBarResources.xaml");
            using var converterResources = WpfStaTestHelper.EnsureAppConverterResources();

            var tracks = Enumerable.Range(1, trackCount)
                .Select(i => new Track
                {
                    FilePath = $@"C:\music\Artist\Album\Track_{i}.flac",
                    Title = i == 4 ? "Long Sine 660Hz 8s" : $"Track {i}",
                    Artist = "System Test Artist",
                    Album = "Unknown Album",
                    Duration = i == 1 ? TimeSpan.FromSeconds(3600 + 23 * 60 + 45) : TimeSpan.FromSeconds(8),
                })
                .ToList();

            var baseTime = new DateTime(2026, 12, 23, 10, 12, 0);
            var recentEntries = tracks
                .Select((t, idx) => new RecentTrackEntry(t.Id, baseTime.AddMinutes(-idx)))
                .ToList();

            var trackRepoMock = new Mock<ITrackRepository>();
            trackRepoMock.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(tracks);
            var favoriteRepoMock = new Mock<IFavoriteRepository>();
            var libraryService = new LibraryApplicationService(
                trackRepoMock.Object,
                favoriteRepoMock.Object,
                new TagLibMetadataExtractor(),
                new InMemoryEventBus());

            var audioServiceMock = new Mock<IAudioService>();
            var settingsServiceMock = new Mock<ISettingsService>();
            settingsServiceMock.Setup(s => s.LoadSettingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(AppSettings.Default);

            var recentRepoMock = new Mock<IRecentTrackRepository>();
            recentRepoMock.Setup(r => r.GetRecentAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(recentEntries);

            var statsRepoMock = new Mock<IListeningStatsRepository>();

            using var libraryVm = new LibraryViewModel(libraryService, audioServiceMock.Object, settingsServiceMock.Object);
            foreach (var track in tracks)
            {
                libraryVm.Tracks.Add(track);
            }

            using var statsService = new ListeningStatsApplicationService(
                statsRepoMock.Object,
                audioServiceMock.Object,
                recentTrackRepository: recentRepoMock.Object);
            using var vm = new RecentViewModel(
                statsService,
                libraryVm,
                audioServiceMock.Object,
                () => baseTime,
                libraryService: libraryService);
            vm.IsActiveView = true;

            Window? hostWindow = null;
            try
            {
                var sut = new RecentView { DataContext = vm };
                sut.Resources.MergedDictionaries.Add(themeDict);
                sut.Resources.MergedDictionaries.Add(commonStylesDict);
                sut.Resources.MergedDictionaries.Add(scrollBarDict);

                // 1000×650 既定幅で右側パネルが閉じた状態の中央ペイン相当サイズ
                hostWindow = new Window
                {
                    Width = 936,
                    Height = 420,
                    ShowInTaskbar = false,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = true,
                    Opacity = 0,
                    Content = sut,
                };

                // Act
                hostWindow.Show();
                hostWindow.UpdateLayout();
                WpfStaTestHelper.FlushDispatcher();
                hostWindow.UpdateLayout();

                // Assert 1: ヘッダ時間列の列幅と右余白
                var headerGrid = Assert.IsType<Grid>(sut.FindName("ColumnHeaderGrid"));
                Assert.Equal(ExpectedDurationColumnWidth, headerGrid.ColumnDefinitions[7].Width.Value);

                var headerDurationText = headerGrid.Children
                    .OfType<TextBlock>()
                    .Single(tb => Grid.GetColumn(tb) == 7);
                Assert.Equal("時間", headerDurationText.Text);
                Assert.Equal(HorizontalAlignment.Right, headerDurationText.HorizontalAlignment);
                Assert.Equal(ExpectedDurationRightMargin, headerDurationText.Margin.Right);
                Assert.True(headerDurationText.Margin.Right > RightPanelHandleWidth);
                Assert.True(headerDurationText.Margin.Right > RightPanelHandleHoverWidth);

                // Assert 2: ListBox と ScrollViewer の表示状態および行テンプレートの時間列
                var listBox = Assert.IsType<ListBox>(sut.FindName("RecentListBox"));
                var scrollViewer = Assert.IsType<ScrollViewer>(FindVisualDescendants<ScrollViewer>(listBox).First());
                bool expectVerticalScrollBar = trackCount > 15;
                Assert.Equal(
                    expectVerticalScrollBar ? Visibility.Visible : Visibility.Collapsed,
                    scrollViewer.ComputedVerticalScrollBarVisibility);

                double headerRight = headerDurationText
                    .TransformToAncestor(sut)
                    .Transform(new Point(headerDurationText.ActualWidth, 0))
                    .X;

                double listRightEdge = listBox
                    .TransformToAncestor(sut)
                    .Transform(new Point(listBox.ActualWidth, 0))
                    .X;

                int verifiedRows = 0;
                for (int i = 0; i < Math.Min(trackCount, 6); i++)
                {
                    var itemContainer = listBox.ItemContainerGenerator.ContainerFromIndex(i) as ListBoxItem;
                    Assert.NotNull(itemContainer);

                    var rowGrid = FindVisualDescendants<Grid>(itemContainer!)
                        .First(g => g.ColumnDefinitions.Count == 8);
                    Assert.Equal(ExpectedDurationColumnWidth, rowGrid.ColumnDefinitions[7].Width.Value);

                    var rowDurationText = rowGrid.Children
                        .OfType<TextBlock>()
                        .Single(tb => Grid.GetColumn(tb) == 7);
                    Assert.Equal(HorizontalAlignment.Right, rowDurationText.HorizontalAlignment);
                    Assert.Equal(ExpectedDurationRightMargin, rowDurationText.Margin.Right);
                    Assert.True(rowDurationText.Margin.Right > RightPanelHandleWidth);
                    Assert.True(rowDurationText.Margin.Right > RightPanelHandleHoverWidth);

                    // テキスト領域幅（80 - 4 - 28 = 48px）内でクリッピングされず描画されていること
                    Assert.True(rowDurationText.ActualWidth <= 48.0, $"再生時間テキスト幅 ({rowDurationText.ActualWidth:F1}px) が列内表示幅 48px を超えています: {rowDurationText.Text}");

                    double rowRight = rowDurationText
                        .TransformToAncestor(sut)
                        .Transform(new Point(rowDurationText.ActualWidth, 0))
                        .X;

                    // ヘッダと行の右端揃え位置が完全に一致していること
                    Assert.True(
                        Math.Abs(headerRight - rowRight) <= 0.5,
                        $"ヘッダ「時間」右端 ({headerRight:F2}) と行 {i} ({rowDurationText.Text}) 右端 ({rowRight:F2}) がずれています。");

                    // リスト右端から再生時間右端までの距離がハンドル幅（通常 18px / ホバー 24px）を上回ること
                    double clearanceFromRight = listRightEdge - rowRight;
                    Assert.True(
                        clearanceFromRight > RightPanelHandleWidth,
                        $"行 {i} ({rowDurationText.Text}) の右端余白 ({clearanceFromRight:F2}px) がハンドル幅 ({RightPanelHandleWidth:F1}px) を下回っています。");
                    Assert.True(
                        clearanceFromRight > RightPanelHandleHoverWidth,
                        $"行 {i} ({rowDurationText.Text}) の右端余白 ({clearanceFromRight:F2}px) がホバー時ハンドル幅 ({RightPanelHandleHoverWidth:F1}px) を下回っています。");

                    verifiedRows++;
                }

                Assert.Equal(Math.Min(trackCount, 6), verifiedRows);
                Assert.False(listener.HasErrors, $"バインディングエラーが発生しました: {string.Join("; ", listener.Errors)}");
            }
            finally
            {
                hostWindow?.Close();
            }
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
