using System;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace AudioEffector.Presentation.Controls;

/// <summary>
/// 固定サイズのアイテムを水平方向へ折り返し配置しつつ、WPF の UI 仮想化およびコンテナリサイクルを行うカスタムパネルです。
/// </summary>
public class VirtualizingWrapPanel : VirtualizingPanel, IScrollInfo
{
    private const double MouseWheelScrollDelta = 48.0;
    private const double LineScrollDelta = 24.0;

    private Size _extent = new(0, 0);
    private Size _viewport = new(0, 0);
    private Point _offset = new(0, 0);

    #region Dependency Properties

    /// <summary>
    /// 1 アイテムの水平占有幅（px）を識別する依存関係プロパティ。
    /// </summary>
    public static readonly DependencyProperty ItemWidthProperty =
        DependencyProperty.Register(
            nameof(ItemWidth),
            typeof(double),
            typeof(VirtualizingWrapPanel),
            new FrameworkPropertyMetadata(170.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>
    /// 1 アイテムの垂直占有高さ（px）を識別する依存関係プロパティ。
    /// </summary>
    public static readonly DependencyProperty ItemHeightProperty =
        DependencyProperty.Register(
            nameof(ItemHeight),
            typeof(double),
            typeof(VirtualizingWrapPanel),
            new FrameworkPropertyMetadata(180.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>
    /// 各行のアイテム群を水平中央揃えにするかどうかを識別する依存関係プロパティ。
    /// </summary>
    public static readonly DependencyProperty CenterItemsProperty =
        DependencyProperty.Register(
            nameof(CenterItems),
            typeof(bool),
            typeof(VirtualizingWrapPanel),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>
    /// 可視領域の上下に追加で実現するバッファ行数を識別する依存関係プロパティ。
    /// </summary>
    public static readonly DependencyProperty CacheRowsProperty =
        DependencyProperty.Register(
            nameof(CacheRows),
            typeof(int),
            typeof(VirtualizingWrapPanel),
            new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>
    /// 1 アイテムの水平占有幅（px）を取得または設定します。
    /// </summary>
    public double ItemWidth
    {
        get => (double)GetValue(ItemWidthProperty);
        set => SetValue(ItemWidthProperty, value);
    }

    /// <summary>
    /// 1 アイテムの垂直占有高さ（px）を取得または設定します。
    /// </summary>
    public double ItemHeight
    {
        get => (double)GetValue(ItemHeightProperty);
        set => SetValue(ItemHeightProperty, value);
    }

    /// <summary>
    /// 各行のアイテム群を水平中央揃えにするかどうかを取得または設定します。
    /// </summary>
    public bool CenterItems
    {
        get => (bool)GetValue(CenterItemsProperty);
        set => SetValue(CenterItemsProperty, value);
    }

    /// <summary>
    /// 可視領域の上下に追加で実現するバッファ行数を取得または設定します。
    /// </summary>
    public int CacheRows
    {
        get => (int)GetValue(CacheRowsProperty);
        set => SetValue(CacheRowsProperty, value);
    }

    #endregion

    #region IScrollInfo Properties

    /// <inheritdoc/>
    public bool CanVerticallyScroll { get; set; }

    /// <inheritdoc/>
    public bool CanHorizontallyScroll { get; set; }

    /// <inheritdoc/>
    public double ExtentWidth => _extent.Width;

    /// <inheritdoc/>
    public double ExtentHeight => _extent.Height;

    /// <inheritdoc/>
    public double ViewportWidth => _viewport.Width;

    /// <inheritdoc/>
    public double ViewportHeight => _viewport.Height;

    /// <inheritdoc/>
    public double HorizontalOffset => _offset.X;

    /// <inheritdoc/>
    public double VerticalOffset => _offset.Y;

    /// <inheritdoc/>
    public ScrollViewer? ScrollOwner { get; set; }

    #endregion

    #region Layout Overrides

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        // InternalChildren へアクセスして WPF の ItemContainerGenerator を確実に初期化する
        UIElementCollection children = InternalChildren;
        IItemContainerGenerator? generator = ItemContainerGenerator;
        ItemsControl? itemsControl = ItemsControl.GetItemsOwner(this);

        int itemCount = itemsControl?.HasItems == true ? itemsControl.Items.Count : 0;
        double itemWidth = ItemWidth;
        double itemHeight = ItemHeight;

        double viewportWidth = double.IsInfinity(availableSize.Width)
            ? (itemCount > 0 && itemWidth > 0 ? itemCount * itemWidth : 0.0)
            : Math.Max(0.0, availableSize.Width);

        if (itemCount == 0 || itemWidth <= 0.0 || itemHeight <= 0.0 || generator == null)
        {
            CleanUpAllChildren(children, generator);
            UpdateScrollInfo(
                new Size(viewportWidth, 0.0),
                new Size(viewportWidth, double.IsInfinity(availableSize.Height) ? 0.0 : Math.Max(0.0, availableSize.Height)),
                new Point(0.0, 0.0));
            return new Size(
                double.IsInfinity(availableSize.Width) ? 0.0 : availableSize.Width,
                0.0);
        }

        int itemsPerRow = CalculateItemsPerRow(viewportWidth, itemWidth);
        int totalRows = (itemCount + itemsPerRow - 1) / itemsPerRow;
        double extentHeight = totalRows * itemHeight;
        double viewportHeight = double.IsInfinity(availableSize.Height) ? extentHeight : Math.Max(0.0, availableSize.Height);

        double maxVerticalOffset = Math.Max(0.0, extentHeight - viewportHeight);
        double clampedVerticalOffset = Math.Clamp(_offset.Y, 0.0, maxVerticalOffset);

        UpdateScrollInfo(
            new Size(viewportWidth, extentHeight),
            new Size(viewportWidth, viewportHeight),
            new Point(0.0, clampedVerticalOffset));

        // 可視範囲（上下バッファ行含む）のアイテムインデックス範囲を算出
        int firstVisibleIndex;
        int lastVisibleIndex;
        if (double.IsInfinity(availableSize.Height))
        {
            firstVisibleIndex = 0;
            lastVisibleIndex = itemCount - 1;
        }
        else
        {
            int cacheRows = Math.Max(0, CacheRows);
            int firstRow = Math.Max(0, (int)Math.Floor(clampedVerticalOffset / itemHeight) - cacheRows);
            int lastRow = Math.Min(totalRows - 1, (int)Math.Floor((clampedVerticalOffset + viewportHeight) / itemHeight) + cacheRows);
            firstVisibleIndex = firstRow * itemsPerRow;
            lastVisibleIndex = Math.Min(itemCount - 1, ((lastRow + 1) * itemsPerRow) - 1);
        }

        // 先に範囲外の既存コンテナをリサイクルまたは削除
        CleanUpItemsOutsideRange(children, generator, firstVisibleIndex, lastVisibleIndex);

        // 可視範囲のコンテナを生成・再利用して計測
        GeneratorPosition startPos = generator.GeneratorPositionFromIndex(firstVisibleIndex);
        int childIndex = ResolveChildStartIndex(startPos);
        Size childMeasureSize = new(itemWidth, itemHeight);

        using (generator.StartAt(startPos, GeneratorDirection.Forward, allowStartAtRealizedItem: true))
        {
            for (int itemIndex = firstVisibleIndex; itemIndex <= lastVisibleIndex; itemIndex++, childIndex++)
            {
                UIElement? child = generator.GenerateNext(out bool isNewlyRealized) as UIElement;
                if (child == null)
                {
                    continue;
                }

                if (isNewlyRealized)
                {
                    if (childIndex >= children.Count)
                    {
                        AddInternalChild(child);
                    }
                    else
                    {
                        InsertInternalChild(childIndex, child);
                    }

                    generator.PrepareItemContainer(child);
                }
                else
                {
                    int existingIndex = children.IndexOf(child);
                    if (existingIndex < 0)
                    {
                        // リサイクルプールから復帰したコンテナはビジュアルツリーへ再追加し、新しいアイテムで必ず初期化する
                        if (childIndex >= children.Count)
                        {
                            AddInternalChild(child);
                        }
                        else
                        {
                            InsertInternalChild(childIndex, child);
                        }

                        generator.PrepareItemContainer(child);
                    }
                    else if (existingIndex != childIndex)
                    {
                        RemoveInternalChildRange(existingIndex, 1);
                        if (existingIndex < childIndex)
                        {
                            childIndex--;
                        }

                        if (childIndex >= children.Count)
                        {
                            AddInternalChild(child);
                        }
                        else
                        {
                            InsertInternalChild(childIndex, child);
                        }
                    }
                }

                child.Measure(childMeasureSize);
            }
        }

        double desiredWidth = double.IsInfinity(availableSize.Width) ? viewportWidth : availableSize.Width;
        double desiredHeight = double.IsInfinity(availableSize.Height) ? extentHeight : availableSize.Height;
        return new Size(desiredWidth, desiredHeight);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        UIElementCollection children = InternalChildren;
        IItemContainerGenerator? generator = ItemContainerGenerator;
        ItemsControl? itemsControl = ItemsControl.GetItemsOwner(this);

        int itemCount = itemsControl?.HasItems == true ? itemsControl.Items.Count : 0;
        double itemWidth = ItemWidth;
        double itemHeight = ItemHeight;

        if (itemCount == 0 || itemWidth <= 0.0 || itemHeight <= 0.0 || generator == null)
        {
            return finalSize;
        }

        int itemsPerRow = CalculateItemsPerRow(finalSize.Width, itemWidth);
        int effectiveColumns = Math.Min(itemsPerRow, itemCount);
        double xMargin = CenterItems
            ? Math.Max(0.0, (finalSize.Width - (effectiveColumns * itemWidth)) / 2.0)
            : 0.0;

        for (int i = 0; i < children.Count; i++)
        {
            UIElement child = children[i];
            int itemIndex = generator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (itemIndex < 0)
            {
                continue;
            }

            int row = itemIndex / itemsPerRow;
            int col = itemIndex % itemsPerRow;

            double x = xMargin + (col * itemWidth);
            double y = (row * itemHeight) - _offset.Y;

            child.Arrange(new Rect(x, y, itemWidth, itemHeight));
        }

        return finalSize;
    }

    /// <inheritdoc/>
    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        base.OnItemsChanged(sender, args);

        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Remove:
            case NotifyCollectionChangedAction.Replace:
                RemoveChildrenSafely(ResolveChildStartIndex(args.Position), args.ItemUICount);
                break;

            case NotifyCollectionChangedAction.Move:
                RemoveChildrenSafely(ResolveChildStartIndex(args.OldPosition), args.ItemUICount);
                break;

            case NotifyCollectionChangedAction.Reset:
                _offset = new Point(0.0, 0.0);
                ScrollOwner?.InvalidateScrollInfo();
                break;
        }

        InvalidateMeasure();
    }

    #endregion

    #region IScrollInfo Methods

    /// <inheritdoc/>
    public void LineUp() => SetVerticalOffset(_offset.Y - LineScrollDelta);

    /// <inheritdoc/>
    public void LineDown() => SetVerticalOffset(_offset.Y + LineScrollDelta);

    /// <inheritdoc/>
    public void LineLeft() => SetHorizontalOffset(_offset.X - LineScrollDelta);

    /// <inheritdoc/>
    public void LineRight() => SetHorizontalOffset(_offset.X + LineScrollDelta);

    /// <inheritdoc/>
    public void PageUp() => SetVerticalOffset(_offset.Y - Math.Max(ItemHeight, _viewport.Height));

    /// <inheritdoc/>
    public void PageDown() => SetVerticalOffset(_offset.Y + Math.Max(ItemHeight, _viewport.Height));

    /// <inheritdoc/>
    public void PageLeft() => SetHorizontalOffset(_offset.X - _viewport.Width);

    /// <inheritdoc/>
    public void PageRight() => SetHorizontalOffset(_offset.X + _viewport.Width);

    /// <inheritdoc/>
    public void MouseWheelUp() => SetVerticalOffset(_offset.Y - MouseWheelScrollDelta);

    /// <inheritdoc/>
    public void MouseWheelDown() => SetVerticalOffset(_offset.Y + MouseWheelScrollDelta);

    /// <inheritdoc/>
    public void MouseWheelLeft() => SetHorizontalOffset(_offset.X - MouseWheelScrollDelta);

    /// <inheritdoc/>
    public void MouseWheelRight() => SetHorizontalOffset(_offset.X + MouseWheelScrollDelta);

    /// <inheritdoc/>
    public void SetHorizontalOffset(double offset)
    {
        double maxOffset = Math.Max(0.0, _extent.Width - _viewport.Width);
        double clamped = Math.Clamp(offset, 0.0, maxOffset);
        if (Math.Abs(_offset.X - clamped) > 0.01)
        {
            _offset = new Point(clamped, _offset.Y);
            ScrollOwner?.InvalidateScrollInfo();
            InvalidateMeasure();
        }
    }

    /// <inheritdoc/>
    public void SetVerticalOffset(double offset)
    {
        double maxOffset = Math.Max(0.0, _extent.Height - _viewport.Height);
        double clamped = Math.Clamp(offset, 0.0, maxOffset);
        if (Math.Abs(_offset.Y - clamped) > 0.01)
        {
            _offset = new Point(_offset.X, clamped);
            ScrollOwner?.InvalidateScrollInfo();
            InvalidateMeasure();
        }
    }

    /// <inheritdoc/>
    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        if (ItemContainerGenerator == null)
        {
            return rectangle;
        }

        // visual 自身または祖先から、本パネルの直接の子コンテナを特定する
        DependencyObject? current = visual;
        UIElement? directChild = null;
        while (current != null && !ReferenceEquals(current, this))
        {
            DependencyObject? parent = VisualTreeHelper.GetParent(current);
            if (ReferenceEquals(parent, this))
            {
                directChild = current as UIElement;
                break;
            }

            current = parent;
        }

        if (directChild == null)
        {
            return rectangle;
        }

        int childIndex = InternalChildren.IndexOf(directChild);
        if (childIndex < 0)
        {
            return rectangle;
        }

        int itemIndex = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(childIndex, 0));
        if (itemIndex < 0)
        {
            return rectangle;
        }

        int itemsPerRow = CalculateItemsPerRow(_viewport.Width, ItemWidth);
        int row = itemIndex / itemsPerRow;
        double itemTop = row * ItemHeight;
        double itemBottom = itemTop + ItemHeight;

        if (itemTop < _offset.Y)
        {
            SetVerticalOffset(itemTop);
        }
        else if (itemBottom > _offset.Y + _viewport.Height)
        {
            SetVerticalOffset(itemBottom - _viewport.Height);
        }

        return rectangle;
    }

    #endregion

    #region Helpers

    /// <summary>
    /// ビューポート幅とアイテム幅から 1 行あたりの配置列数を計算します。
    /// </summary>
    /// <param name="viewportWidth">ビューポート幅（px）</param>
    /// <param name="itemWidth">アイテム幅（px）</param>
    /// <returns>1 以上の列数</returns>
    public static int CalculateItemsPerRow(double viewportWidth, double itemWidth)
    {
        if (viewportWidth <= 0.0 || itemWidth <= 0.0 || double.IsInfinity(viewportWidth))
        {
            return 1;
        }

        return Math.Max(1, (int)Math.Floor(viewportWidth / itemWidth));
    }

    /// <summary>
    /// <see cref="GeneratorPosition"/> から <see cref="Panel.InternalChildren"/> 上の開始インデックスを解決します。
    /// </summary>
    /// <param name="position">ジェネレーター位置</param>
    /// <returns>開始インデックス</returns>
    internal static int ResolveChildStartIndex(GeneratorPosition position) =>
        position.Offset == 0 ? position.Index : position.Index + 1;

    private bool IsRecyclingMode()
    {
        ItemsControl? owner = ItemsControl.GetItemsOwner(this);
        if (owner != null)
        {
            return GetVirtualizationMode(owner) == VirtualizationMode.Recycling;
        }

        return GetVirtualizationMode(this) == VirtualizationMode.Recycling;
    }

    private void RemoveChildrenSafely(int startIndex, int count)
    {
        if (count <= 0 || startIndex < 0 || startIndex >= InternalChildren.Count)
        {
            return;
        }

        int safeCount = Math.Min(count, InternalChildren.Count - startIndex);
        if (safeCount > 0)
        {
            RemoveInternalChildRange(startIndex, safeCount);
        }
    }

    private void CleanUpAllChildren(UIElementCollection children, IItemContainerGenerator? generator)
    {
        if (children.Count == 0)
        {
            return;
        }

        IRecyclingItemContainerGenerator? recyclingGenerator = generator as IRecyclingItemContainerGenerator;
        bool isRecycling = IsRecyclingMode() && recyclingGenerator != null;

        if (generator != null)
        {
            for (int i = children.Count - 1; i >= 0; i--)
            {
                GeneratorPosition childPos = new(i, 0);
                int itemIndex = generator.IndexFromGeneratorPosition(childPos);
                if (itemIndex >= 0)
                {
                    if (isRecycling)
                    {
                        recyclingGenerator!.Recycle(childPos, 1);
                    }
                    else
                    {
                        generator.Remove(childPos, 1);
                    }
                }

                RemoveInternalChildRange(i, 1);
            }
        }
        else
        {
            RemoveInternalChildRange(0, children.Count);
        }
    }

    private void CleanUpItemsOutsideRange(
        UIElementCollection children,
        IItemContainerGenerator generator,
        int minDesiredIndex,
        int maxDesiredIndex)
    {
        IRecyclingItemContainerGenerator? recyclingGenerator = generator as IRecyclingItemContainerGenerator;
        bool isRecycling = IsRecyclingMode() && recyclingGenerator != null;

        for (int i = children.Count - 1; i >= 0; i--)
        {
            GeneratorPosition childPos = new(i, 0);
            int itemIndex = generator.IndexFromGeneratorPosition(childPos);

            if (itemIndex < minDesiredIndex || itemIndex > maxDesiredIndex)
            {
                if (itemIndex >= 0)
                {
                    if (isRecycling)
                    {
                        recyclingGenerator!.Recycle(childPos, 1);
                    }
                    else
                    {
                        generator.Remove(childPos, 1);
                    }
                }

                RemoveInternalChildRange(i, 1);
            }
        }
    }

    private void UpdateScrollInfo(Size newExtent, Size newViewport, Point newOffset)
    {
        bool changed =
            Math.Abs(_extent.Width - newExtent.Width) > 0.01 ||
            Math.Abs(_extent.Height - newExtent.Height) > 0.01 ||
            Math.Abs(_viewport.Width - newViewport.Width) > 0.01 ||
            Math.Abs(_viewport.Height - newViewport.Height) > 0.01 ||
            Math.Abs(_offset.X - newOffset.X) > 0.01 ||
            Math.Abs(_offset.Y - newOffset.Y) > 0.01;

        _extent = newExtent;
        _viewport = newViewport;
        _offset = newOffset;

        if (changed)
        {
            ScrollOwner?.InvalidateScrollInfo();
        }
    }

    #endregion
}
