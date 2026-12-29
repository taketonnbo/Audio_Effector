using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AudioEffector.Presentation.Controls;
using AudioEffector.Tests.Presentation.Helpers;
using Xunit;

namespace AudioEffector.Tests.Presentation.Controls;

/// <summary>
/// <see cref="VirtualizingWrapPanel"/> の UI 仮想化・リサイクル・スクロール・リサイズ配置を検証する単体テストクラス
/// </summary>
[Trait("Category", "Integration")]
public sealed class VirtualizingWrapPanelTests
{
    private static ListBox CreateVirtualizedListBox(
        ObservableCollection<string> items,
        double itemWidth = 170.0,
        double itemHeight = 180.0,
        bool centerItems = true,
        int cacheRows = 1)
    {
        var panelFactory = new FrameworkElementFactory(typeof(VirtualizingWrapPanel));
        panelFactory.SetValue(Panel.IsItemsHostProperty, true);
        panelFactory.SetValue(VirtualizingWrapPanel.ItemWidthProperty, itemWidth);
        panelFactory.SetValue(VirtualizingWrapPanel.ItemHeightProperty, itemHeight);
        panelFactory.SetValue(VirtualizingWrapPanel.CenterItemsProperty, centerItems);
        panelFactory.SetValue(VirtualizingWrapPanel.CacheRowsProperty, cacheRows);

        var itemsPresenterFactory = new FrameworkElementFactory(typeof(ItemsPresenter));
        var scrollViewerFactory = new FrameworkElementFactory(typeof(ScrollViewer));
        scrollViewerFactory.SetValue(ScrollViewer.CanContentScrollProperty, true);
        scrollViewerFactory.AppendChild(itemsPresenterFactory);
        var listBoxTemplate = new ControlTemplate(typeof(ListBox))
        {
            VisualTree = scrollViewerFactory
        };

        var listBox = new ListBox
        {
            ItemsSource = items,
            Template = listBoxTemplate,
            ItemsPanel = new ItemsPanelTemplate(panelFactory),
            Padding = new Thickness(0),
            BorderThickness = new Thickness(0)
        };
        ScrollViewer.SetCanContentScroll(listBox, true);
        ScrollViewer.SetVerticalScrollBarVisibility(listBox, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(listBox, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(listBox, true);
        VirtualizingPanel.SetVirtualizationMode(listBox, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(listBox, ScrollUnit.Pixel);

        return listBox;
    }

    private static T? FindVisualChild<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            T? found = FindVisualChild<T>(child);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// ビューポート幅とアイテム幅に応じた 1 行あたり列数計算の境界値を検証します。
    /// </summary>
    [Theory]
    [InlineData(850.0, 170.0, 5)]
    [InlineData(849.0, 170.0, 4)]
    [InlineData(100.0, 170.0, 1)]
    [InlineData(0.0, 170.0, 1)]
    [InlineData(800.0, 0.0, 1)]
    public void CalculateItemsPerRow_各種幅指定_正しい列数が算出されること(double viewportWidth, double itemWidth, int expected)
    {
        // Act
        int actual = VirtualizingWrapPanel.CalculateItemsPerRow(viewportWidth, itemWidth);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// 500 件のアイテムを有限ビューポートへバインドした際、可視領域周辺のみコンテナが生成され全件生成されないことを検証します。
    /// </summary>
    [Fact]
    public void MeasureOverride_大量アイテム500件バインド時_可視範囲とバッファ行のみ生成されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var items = new ObservableCollection<string>(Enumerable.Range(0, 500).Select(i => $"Album {i}"));
            var listBox = CreateVirtualizedListBox(items, itemWidth: 170.0, itemHeight: 180.0, cacheRows: 1);

            // Act
            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            var sut = FindVisualChild<VirtualizingWrapPanel>(listBox);

            // Assert
            Assert.NotNull(sut);
            Assert.True(sut!.Children.Count > 0, "可視コンテナが1件も生成されていません。");
            Assert.True(sut.Children.Count < 40, $"UI仮想化が効いておらず過剰なコンテナが生成されました: {sut.Children.Count}");
            Assert.True(sut.ExtentHeight >= 180.0 * 100, $"全体高さが想定より小さいです: {sut.ExtentHeight}");
        });
    }

    /// <summary>
    /// 垂直スクロールオフセットを更新した際、可視アイテムが追従し画面外コンテナがリサイクルされて生成数が一定範囲に抑えられることを検証します。
    /// </summary>
    [Fact]
    public void SetVerticalOffset_スクロール移動時_可視範囲が追従しコンテナ数が抑制されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var items = new ObservableCollection<string>(Enumerable.Range(0, 500).Select(i => $"Album {i}"));
            var listBox = CreateVirtualizedListBox(items, itemWidth: 170.0, itemHeight: 180.0, cacheRows: 1);

            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            var sut = FindVisualChild<VirtualizingWrapPanel>(listBox)!;

            // Act: 中盤（20行目 = 3600px）へスクロール
            sut.SetVerticalOffset(3600.0);
            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            var realizedValues = sut.Children
                .OfType<ListBoxItem>()
                .Select(item => item.DataContext as string)
                .ToList();

            // Assert
            int itemsPerRow = VirtualizingWrapPanel.CalculateItemsPerRow(sut.ViewportWidth, 170.0);
            string expectedVisibleAlbum = $"Album {20 * itemsPerRow}";
            Assert.Equal(3600.0, sut.VerticalOffset, precision: 2);
            Assert.True(sut.Children.Count < 40, $"スクロール後にコンテナ数が増大しています: {sut.Children.Count}");
            Assert.DoesNotContain("Album 0", realizedValues);
            Assert.Contains(expectedVisibleAlbum, realizedValues);
        });
    }

    /// <summary>
    /// ビューポート幅をリサイズした際、列数・全体高さ・中央揃え座標が正しく再計算されることを検証します。
    /// </summary>
    [Fact]
    public void ArrangeOverride_ビューポート幅変更時_列数と全体高さと中央揃え位置が更新されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var items = new ObservableCollection<string>(Enumerable.Range(0, 20).Select(i => $"Album {i}"));
            var listBox = CreateVirtualizedListBox(items, itemWidth: 170.0, itemHeight: 180.0, centerItems: true);

            // Act 1: 幅 850px（5列 × 4行）
            listBox.Measure(new Size(850, 600));
            listBox.Arrange(new Rect(0, 0, 850, 600));
            listBox.UpdateLayout();
            var sut = FindVisualChild<VirtualizingWrapPanel>(listBox)!;
            double extentHeightWide = sut.ExtentHeight;

            // Act 2: 幅 400px（2列 × 10行、余白 60px → 左マージン約 30px）
            listBox.Measure(new Size(400, 600));
            listBox.Arrange(new Rect(0, 0, 400, 600));
            listBox.UpdateLayout();
            double extentHeightNarrow = sut.ExtentHeight;
            var firstContainer = Assert.IsType<ListBoxItem>(sut.Children[0]);
            Point topLeft = firstContainer.TranslatePoint(new Point(0, 0), sut);

            // Assert
            Assert.True(extentHeightNarrow > extentHeightWide, "幅縮小時に総行数・全体高さが増加していません。");
            Assert.True(topLeft.X > 0.0, $"中央揃えオフセットが適用されていません: X={topLeft.X}");
        });
    }

    /// <summary>
    /// アイテム 0 件およびコレクション Clear 後に再追加した場合でも例外なく安全に更新されることを検証します。
    /// </summary>
    [Fact]
    public void OnItemsChanged_空コレクションとReset再追加時_例外なくExtentHeightが更新されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var items = new ObservableCollection<string>();
            var listBox = CreateVirtualizedListBox(items, itemWidth: 170.0, itemHeight: 180.0);

            // Act 1: 0 件でレイアウト
            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();
            var sut = FindVisualChild<VirtualizingWrapPanel>(listBox)!;

            // Assert 1
            Assert.Empty(sut.Children);
            Assert.Equal(0.0, sut.ExtentHeight);

            // Act 2: 追加 → Clear（Reset）
            for (int i = 0; i < 30; i++)
            {
                items.Add($"Album {i}");
            }

            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();
            Assert.True(sut.Children.Count > 0);

            items.Clear();
            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            // Assert 2
            Assert.Empty(sut.Children);
            Assert.Equal(0.0, sut.ExtentHeight);
            Assert.Equal(0.0, sut.VerticalOffset);
        });
    }

    /// <summary>
    /// ListBox 側に VirtualizationMode=Recycling を設定した場合、大きくスクロールしても既存の ListBoxItem インスタンスが再利用されることを検証します。
    /// </summary>
    [Fact]
    public void SetVerticalOffset_Recyclingモード時_ListBoxItemインスタンスが再利用されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var items = new ObservableCollection<string>(Enumerable.Range(0, 500).Select(i => $"Album {i}"));
            var listBox = CreateVirtualizedListBox(items, itemWidth: 170.0, itemHeight: 180.0, cacheRows: 1);

            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            var sut = FindVisualChild<VirtualizingWrapPanel>(listBox)!;
            var initialContainers = sut.Children.OfType<ListBoxItem>().ToList();
            Assert.NotEmpty(initialContainers);

            // Act: 先頭範囲が完全に画面外へ出る位置へスクロール
            sut.SetVerticalOffset(3600.0);
            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            var afterScrollContainers = sut.Children.OfType<ListBoxItem>().ToList();
            bool hasReusedInstance = afterScrollContainers.Any(c => initialContainers.Any(prev => ReferenceEquals(prev, c)));

            // Assert
            Assert.NotEmpty(afterScrollContainers);
            Assert.True(hasReusedInstance, "VirtualizationMode=Recycling なのに既存の ListBoxItem インスタンスが再利用されていません。");
        });
    }

    /// <summary>
    /// ObservableCollection の Move および Remove 操作時に例外なく表示コンテナが整合更新されることを検証します。
    /// </summary>
    [Fact]
    public void OnItemsChanged_MoveとRemove操作時_例外なく表示コンテナが更新されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var items = new ObservableCollection<string>(Enumerable.Range(0, 100).Select(i => $"Album {i}"));
            var listBox = CreateVirtualizedListBox(items, itemWidth: 170.0, itemHeight: 180.0, cacheRows: 1);

            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            var sut = FindVisualChild<VirtualizingWrapPanel>(listBox)!;

            // Act: 要素の移動（先頭→末尾、末尾→先頭）および削除
            items.Move(0, 50);
            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            items.Move(50, 0);
            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            items.RemoveAt(0);
            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            var realizedValues = sut.Children.OfType<ListBoxItem>().Select(i => i.DataContext as string).ToList();

            // Assert
            Assert.DoesNotContain("Album 0", realizedValues);
            Assert.Contains("Album 1", realizedValues);
        });
    }

    /// <summary>
    /// 実行時に ItemWidth と ItemHeight を動的に変更した際、全体高さ・スクロールオフセットのクランプ・子コンテナ配置サイズが即座に再計算されることを検証します。
    /// </summary>
    [Fact]
    public void ItemWidthとItemHeight動的変更時_スクロール範囲と配置サイズが即座に再計算されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var items = new ObservableCollection<string>(Enumerable.Range(0, 60).Select(i => $"Album {i}"));
            var listBox = CreateVirtualizedListBox(items, itemWidth: 250.0, itemHeight: 260.0, cacheRows: 1);

            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            var sut = FindVisualChild<VirtualizingWrapPanel>(listBox)!;
            double extentHeightLarge = sut.ExtentHeight;

            // 最下部付近へスクロールしておく
            sut.SetVerticalOffset(extentHeightLarge);
            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();
            double offsetLarge = sut.VerticalOffset;

            // Act: セル寸法を Small 相当（140×150）へ縮小
            sut.ItemWidth = 140.0;
            sut.ItemHeight = 150.0;
            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            var firstChild = Assert.IsType<ListBoxItem>(sut.Children[0]);

            // Assert
            Assert.True(sut.ExtentHeight < extentHeightLarge, $"縮小後に ExtentHeight が減少していません: before={extentHeightLarge}, after={sut.ExtentHeight}");
            Assert.True(sut.VerticalOffset < offsetLarge, $"縮小後に VerticalOffset が新しい最大値へクランプされていません: before={offsetLarge}, after={sut.VerticalOffset}");
            Assert.Equal(140.0, firstChild.RenderSize.Width, precision: 2);
            Assert.Equal(150.0, firstChild.RenderSize.Height, precision: 2);
        });
    }

    /// <summary>
    /// GeneratorPosition の Offset に応じて、InternalChildren 上の開始インデックスが正しく解決されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(5, 0, 5)]
    [InlineData(-1, 1, 0)]
    [InlineData(3, 2, 4)]
    public void ResolveChildStartIndex_GeneratorPositionのOffset別_正しい開始インデックスを返すこと(
        int index,
        int offset,
        int expected)
    {
        // Arrange
        var position = new System.Windows.Controls.Primitives.GeneratorPosition(index, offset);

        // Act
        int actual = VirtualizingWrapPanel.ResolveChildStartIndex(position);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// 中盤へスクロールして未実現要素と実現済み要素が混在する状態で先頭・中盤の追加・削除・移動を繰り返しても、
    /// リサイクルされたコンテナの DataContext と可視アイテム集合が整合維持されることを検証します。
    /// </summary>
    [Fact]
    public void OnItemsChanged_中盤スクロール中の追加削除移動後_実現コンテナとアイテム整合性が維持されること()
    {
        WpfStaTestHelper.RunInStaThread(() =>
        {
            // Arrange
            var items = new ObservableCollection<string>(Enumerable.Range(0, 121).Select(i => $"Album {i:000}"));
            var listBox = CreateVirtualizedListBox(items, itemWidth: 170.0, itemHeight: 180.0, cacheRows: 1);

            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            var sut = FindVisualChild<VirtualizingWrapPanel>(listBox)!;
            sut.SetVerticalOffset(1800.0);
            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            // Act: 未実現領域（先頭付近）および実現領域（50番台）で追加・削除・移動を実行
            items.RemoveAt(0);
            items.Insert(0, "Album NewFirst");
            items.RemoveAt(50);
            items.Move(52, 48);
            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            // 末尾→中盤へ移動してプール復帰を伴う再レイアウトを実施
            sut.SetVerticalOffset(sut.ExtentHeight);
            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            sut.SetVerticalOffset(1800.0);
            listBox.Measure(new Size(850, 540));
            listBox.Arrange(new Rect(0, 0, 850, 540));
            listBox.UpdateLayout();

            var realizedValues = sut.Children
                .OfType<ListBoxItem>()
                .Select(c => c.DataContext as string)
                .ToList();

            // Assert
            Assert.NotEmpty(realizedValues);
            Assert.All(realizedValues, value => Assert.False(string.IsNullOrEmpty(value)));
            Assert.Equal(realizedValues.Count, realizedValues.Distinct().Count());
            Assert.DoesNotContain("Album 050", realizedValues);
        });
    }
}
