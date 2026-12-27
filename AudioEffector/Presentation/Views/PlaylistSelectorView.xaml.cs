using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using AudioEffector.Presentation.AttachedProperties;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// プレイリスト一覧（左ペイン）と選択中プレイリスト詳細＆楽曲一覧（右ペイン）を統合表示する2ペインビュー
/// </summary>
public partial class PlaylistSelectorView : UserControl
{
    private const double DefaultVerticalScrollBarWidth = 8.0;
    private const double AutoScrollEdgeMargin = 28.0;
    private const double AutoScrollStep = 14.0;
    private const double CompactLeftPaneBreakpoint = 720.0;
    private const double DefaultLeftPaneMaxWidth = 420.0;
    private const double CompactLeftPaneMaxWidth = 220.0;
    private const double LeftPaneMinWidth = 160.0;
    private const double StackedHeaderBreakpoint = 480.0;
    private const double NormalHeroCoverSize = 84.0;
    private const double CompactHeroCoverSize = 56.0;
    private const string PlaylistDragFormat = "AudioEffector.PlaylistTrackReorderToken";

    private readonly TrackListColumnState _columnState;
    private ScrollViewer? _tracksScrollViewer;
    private Point _dragStartPoint;
    private int _dragSourceIndex = -1;
    private string? _activeDragToken;
    private bool _isDragging;
    private bool _isHeaderStacked;
    private QueueInsertionAdorner? _insertionAdorner;

    /// <summary>
    /// インスタンスを初期化します
    /// </summary>
    public PlaylistSelectorView()
    {
        InitializeComponent();
        _columnState = (TrackListColumnState)Resources["ColumnState"];
        Loaded += OnViewLoaded;
        Unloaded += OnViewUnloaded;
        SizeChanged += OnViewSizeChanged;
    }

    private void OnViewLoaded(object sender, RoutedEventArgs e)
    {
        AttachScrollViewer();
        UpdateLeftPaneConstraints(ActualWidth);
        UpdateResponsiveDetailLayout(DetailPaneGrid.ActualWidth);
        UpdateColumnHeaderMargin();
        if (DataContext is PlaylistViewModel viewModel)
        {
            viewModel.EnsureInitialPlaylistSelected();
        }
    }

    private void OnViewUnloaded(object sender, RoutedEventArgs e)
    {
        RemoveInsertionAdorner();
        ResetDragState();
        DetachScrollViewer();
    }

    private void OnViewSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            UpdateLeftPaneConstraints(e.NewSize.Width);
        }
    }

    private void DetailPaneGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            UpdateResponsiveDetailLayout(e.NewSize.Width);
        }
    }

    private void UpdateLeftPaneConstraints(double totalWidth)
    {
        if (!double.IsFinite(totalWidth) || totalWidth <= 0.0)
        {
            return;
        }

        double maxWidth = totalWidth < CompactLeftPaneBreakpoint
            ? Math.Clamp(totalWidth * 0.34, LeftPaneMinWidth, CompactLeftPaneMaxWidth)
            : DefaultLeftPaneMaxWidth;

        if (LeftPaneColumn.MaxWidth != maxWidth)
        {
            LeftPaneColumn.MaxWidth = maxWidth;
        }
    }

    private void UpdateResponsiveDetailLayout(double detailWidth)
    {
        if (!double.IsFinite(detailWidth) || detailWidth <= 0.0)
        {
            return;
        }

        _columnState.UpdateWidth(detailWidth);

        bool shouldStack = detailWidth < StackedHeaderBreakpoint;
        if (_isHeaderStacked == shouldStack)
        {
            return;
        }

        _isHeaderStacked = shouldStack;
        if (shouldStack)
        {
            HeroCoverBorder.Width = CompactHeroCoverSize;
            HeroCoverBorder.Height = CompactHeroCoverSize;
            HeroCoverBorder.Margin = new Thickness(0, 0, 12, 0);
            HeroPlaylistTitleText.FontSize = 16;
            HeroPlaylistSummaryText.Margin = new Thickness(0, 2, 0, 0);
            HeroHeaderBorder.Padding = new Thickness(12, 10, 12, 10);

            if (HeroToolbarWideHost.Child == HeroToolbarPanel)
            {
                HeroToolbarWideHost.Child = null;
                HeroToolbarNarrowHost.Child = HeroToolbarPanel;
            }

            HeroToolbarWideHost.Visibility = Visibility.Collapsed;
            HeroToolbarNarrowHost.Visibility = Visibility.Visible;
        }
        else
        {
            HeroCoverBorder.Width = NormalHeroCoverSize;
            HeroCoverBorder.Height = NormalHeroCoverSize;
            HeroCoverBorder.Margin = new Thickness(0, 0, 16, 0);
            HeroPlaylistTitleText.FontSize = 20;
            HeroPlaylistSummaryText.Margin = new Thickness(0, 3, 0, 10);
            HeroHeaderBorder.Padding = new Thickness(16, 12, 16, 12);

            if (HeroToolbarNarrowHost.Child == HeroToolbarPanel)
            {
                HeroToolbarNarrowHost.Child = null;
                HeroToolbarWideHost.Child = HeroToolbarPanel;
            }

            HeroToolbarNarrowHost.Visibility = Visibility.Collapsed;
            HeroToolbarWideHost.Visibility = Visibility.Visible;
        }
    }

    private void AttachScrollViewer()
    {
        if (_tracksScrollViewer != null)
        {
            return;
        }

        _tracksScrollViewer = FindVisualChild<ScrollViewer>(PlaylistTracksListBox);
        if (_tracksScrollViewer != null)
        {
            _tracksScrollViewer.ScrollChanged += OnTracksScrollChanged;
            _tracksScrollViewer.SizeChanged += OnTracksSizeChanged;
        }
    }

    private void DetachScrollViewer()
    {
        if (_tracksScrollViewer != null)
        {
            _tracksScrollViewer.ScrollChanged -= OnTracksScrollChanged;
            _tracksScrollViewer.SizeChanged -= OnTracksSizeChanged;
            _tracksScrollViewer = null;
        }
    }

    private void OnTracksScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        UpdateColumnHeaderMargin();
    }

    private void OnTracksSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateColumnHeaderMargin();
    }

    private void UpdateColumnHeaderMargin()
    {
        if (_tracksScrollViewer == null)
        {
            return;
        }

        double rightOffset = 0.0;
        if (_tracksScrollViewer.ComputedVerticalScrollBarVisibility == Visibility.Visible)
        {
            var verticalScrollBar = _tracksScrollViewer.Template?.FindName("PART_VerticalScrollBar", _tracksScrollViewer) as ScrollBar;
            rightOffset = verticalScrollBar != null && verticalScrollBar.ActualWidth > 0
                ? verticalScrollBar.ActualWidth
                : DefaultVerticalScrollBarWidth;
        }

        if (ColumnHeaderGrid.Margin.Right != rightOffset)
        {
            ColumnHeaderGrid.Margin = new Thickness(0, 0, rightOffset, 0);
        }
    }

    private void PlaylistTracksListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not PlaylistViewModel viewModel)
        {
            return;
        }

        // ボタン・チェックボックス・スクロールバー・空白領域のダブルクリックによる誤再生を防止
        var item = FindClickedTrackItem(e.OriginalSource as DependencyObject);
        var track = item?.DataContext switch
        {
            AllSongsTrackItem row => row.Model,
            TrackItemViewModel trackItem => trackItem.Model,
            AudioEffector.Domain.Entities.Track entity => entity,
            _ => null,
        };
        if (track != null && viewModel.PlayTrackFromPlaylistCommand.CanExecute(track))
        {
            viewModel.PlayTrackFromPlaylistCommand.Execute(track);
            e.Handled = true;
        }
    }

    private void PlaylistTracksListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount > 1 || DataContext is not PlaylistViewModel viewModel || !viewModel.CanReorderTracks)
        {
            ResetDragState();
            return;
        }

        var item = FindClickedTrackItem(e.OriginalSource as DependencyObject);
        if (item == null)
        {
            ResetDragState();
            return;
        }

        int index = PlaylistTracksListBox.ItemContainerGenerator.IndexFromContainer(item);
        if (index < 0)
        {
            ResetDragState();
            return;
        }

        _dragStartPoint = e.GetPosition(PlaylistTracksListBox);
        _dragSourceIndex = index;
    }

    private void PlaylistTracksListBox_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_isDragging || _dragSourceIndex < 0)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            ResetDragState();
            return;
        }

        if (DataContext is not PlaylistViewModel viewModel || !viewModel.CanReorderTracks)
        {
            ResetDragState();
            return;
        }

        Point currentPoint = e.GetPosition(PlaylistTracksListBox);
        Vector diff = currentPoint - _dragStartPoint;
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        string token = Guid.NewGuid().ToString("N");
        var dataObject = new DataObject();
        dataObject.SetData(PlaylistDragFormat, token);

        _activeDragToken = token;
        _isDragging = true;

        try
        {
            DragDrop.DoDragDrop(PlaylistTracksListBox, dataObject, DragDropEffects.Move);
        }
        finally
        {
            RemoveInsertionAdorner();
            ResetDragState();
        }
    }

    private void PlaylistTracksListBox_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging)
        {
            ResetDragState();
        }
    }

    private void PlaylistTracksListBox_DragOver(object sender, DragEventArgs e)
    {
        if (!IsValidActiveDrag(e) || DataContext is not PlaylistViewModel viewModel || !viewModel.CanReorderTracks)
        {
            e.Effects = DragDropEffects.None;
            RemoveInsertionAdorner();
            e.Handled = true;
            return;
        }

        Point position = e.GetPosition(PlaylistTracksListBox);
        HandleAutoScroll(position);
        var (_, indicatorY) = ResolveDropPosition(position);
        ShowOrUpdateInsertionAdorner(indicatorY);

        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void PlaylistTracksListBox_DragLeave(object sender, DragEventArgs e)
    {
        Point pos = e.GetPosition(PlaylistTracksListBox);
        if (pos.X < 0 || pos.Y < 0 || pos.X > PlaylistTracksListBox.ActualWidth || pos.Y > PlaylistTracksListBox.ActualHeight)
        {
            RemoveInsertionAdorner();
        }
    }

    private void PlaylistTracksListBox_Drop(object sender, DragEventArgs e)
    {
        RemoveInsertionAdorner();

        if (!IsValidActiveDrag(e) || DataContext is not PlaylistViewModel viewModel || !viewModel.CanReorderTracks)
        {
            e.Handled = true;
            return;
        }

        int sourceIndex = _dragSourceIndex;
        var (insertIndex, _) = ResolveDropPosition(e.GetPosition(PlaylistTracksListBox));
        int targetIndex = insertIndex > sourceIndex ? insertIndex - 1 : insertIndex;
        targetIndex = Math.Clamp(targetIndex, 0, Math.Max(0, viewModel.PlaylistTracks.Count - 1));

        if (sourceIndex >= 0 && sourceIndex != targetIndex)
        {
            _ = viewModel.ReorderTrackAsync(sourceIndex, targetIndex);
        }

        e.Handled = true;
    }

    private bool IsValidActiveDrag(DragEventArgs e)
    {
        if (!_isDragging || string.IsNullOrEmpty(_activeDragToken) || !e.Data.GetDataPresent(PlaylistDragFormat))
        {
            return false;
        }

        return e.Data.GetData(PlaylistDragFormat) is string token
            && string.Equals(token, _activeDragToken, StringComparison.Ordinal);
    }

    private (int InsertIndex, double IndicatorY) ResolveDropPosition(Point positionInListBox)
    {
        int itemCount = PlaylistTracksListBox.Items.Count;
        if (itemCount == 0)
        {
            return (0, 0.0);
        }

        int insertIndex = itemCount;
        double indicatorY = PlaylistTracksListBox.ActualHeight;

        for (int i = 0; i < itemCount; i++)
        {
            if (PlaylistTracksListBox.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem container)
            {
                continue;
            }

            if (container.RenderSize.Height <= 0)
            {
                continue;
            }

            Point topLeft = container.TranslatePoint(new Point(0, 0), PlaylistTracksListBox);
            double bottom = topLeft.Y + container.RenderSize.Height;
            double midY = topLeft.Y + (container.RenderSize.Height / 2.0);

            if (positionInListBox.Y < midY)
            {
                return (i, Math.Max(0.0, topLeft.Y));
            }

            insertIndex = i + 1;
            indicatorY = bottom;
        }

        return (insertIndex, Math.Min(indicatorY, PlaylistTracksListBox.ActualHeight));
    }

    private void ShowOrUpdateInsertionAdorner(double indicatorY)
    {
        if (_insertionAdorner == null)
        {
            var adornerLayer = AdornerLayer.GetAdornerLayer(PlaylistTracksListBox);
            if (adornerLayer == null)
            {
                return;
            }

            _insertionAdorner = new QueueInsertionAdorner(PlaylistTracksListBox, indicatorY);
            adornerLayer.Add(_insertionAdorner);
        }
        else
        {
            _insertionAdorner.UpdateY(indicatorY);
        }
    }

    private void RemoveInsertionAdorner()
    {
        if (_insertionAdorner != null)
        {
            var adornerLayer = AdornerLayer.GetAdornerLayer(PlaylistTracksListBox);
            adornerLayer?.Remove(_insertionAdorner);
            _insertionAdorner = null;
        }
    }

    private void HandleAutoScroll(Point positionInListBox)
    {
        if (_tracksScrollViewer == null)
        {
            return;
        }

        if (positionInListBox.Y < AutoScrollEdgeMargin)
        {
            _tracksScrollViewer.ScrollToVerticalOffset(Math.Max(0, _tracksScrollViewer.VerticalOffset - AutoScrollStep));
        }
        else if (positionInListBox.Y > PlaylistTracksListBox.ActualHeight - AutoScrollEdgeMargin)
        {
            _tracksScrollViewer.ScrollToVerticalOffset(Math.Min(_tracksScrollViewer.ScrollableHeight, _tracksScrollViewer.VerticalOffset + AutoScrollStep));
        }
    }

    private void ResetDragState()
    {
        _isDragging = false;
        _dragSourceIndex = -1;
        _activeDragToken = null;
    }

    private static ListBoxItem? FindClickedTrackItem(DependencyObject? source)
    {
        var current = source;
        while (current != null)
        {
            if (current is ButtonBase or ScrollBar)
            {
                return null;
            }

            if (current is ListBoxItem item)
            {
                return item;
            }

            current = GetParentObject(current);
        }

        return null;
    }

    private static DependencyObject? GetParentObject(DependencyObject current)
    {
        if (current is FrameworkContentElement contentElement)
        {
            return contentElement.Parent;
        }

        if (current is Visual || current is System.Windows.Media.Media3D.Visual3D)
        {
            return VisualTreeHelper.GetParent(current);
        }

        return LogicalTreeHelper.GetParent(current);
    }

    private static T? FindVisualChild<T>(DependencyObject parent)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed)
            {
                return typed;
            }

            var descendant = FindVisualChild<T>(child);
            if (descendant != null)
            {
                return descendant;
            }
        }

        return null;
    }
}
