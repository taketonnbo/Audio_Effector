using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AudioEffector.Presentation.AttachedProperties;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// お気に入り楽曲一覧を表示する専用ビュー
/// </summary>
public partial class FavoritesView : UserControl
{
    private const double DefaultVerticalScrollBarWidth = 8.0;

    private readonly TrackListColumnState _columnState;
    private ScrollViewer? _tracksScrollViewer;
    private bool _isToolbarWrapped;

    /// <summary>
    /// インスタンスを初期化します
    /// </summary>
    public FavoritesView()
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
        UpdateResponsiveLayout(ActualWidth);
        UpdateColumnHeaderMargin();
    }

    private void OnViewUnloaded(object sender, RoutedEventArgs e)
    {
        DetachScrollViewer();
    }

    private void OnViewSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged)
        {
            UpdateResponsiveLayout(e.NewSize.Width);
        }
    }

    private void UpdateResponsiveLayout(double viewWidth)
    {
        if (!double.IsFinite(viewWidth) || viewWidth <= 0.0)
        {
            return;
        }

        _columnState.UpdateWidth(viewWidth);

        bool shouldWrap = viewWidth < TrackListColumnLayout.StandardHideGenreWidth;
        if (_isToolbarWrapped == shouldWrap)
        {
            return;
        }

        _isToolbarWrapped = shouldWrap;
        if (shouldWrap)
        {
            Grid.SetRow(ToolbarSummaryText, 0);
            Grid.SetColumn(ToolbarSummaryText, 2);
            Grid.SetColumnSpan(ToolbarSummaryText, 2);

            Grid.SetRow(ToolbarSearchBorder, 1);
            Grid.SetColumn(ToolbarSearchBorder, 0);
            Grid.SetColumnSpan(ToolbarSearchBorder, 2);
            ToolbarSearchBorder.MaxWidth = double.PositiveInfinity;
            ToolbarSearchBorder.Margin = new Thickness(0, 8, 8, 0);

            Grid.SetRow(ToolbarSortPanel, 1);
            Grid.SetColumn(ToolbarSortPanel, 2);
            Grid.SetColumnSpan(ToolbarSortPanel, 2);
            ToolbarSortPanel.Margin = new Thickness(0, 8, 0, 0);
        }
        else
        {
            Grid.SetRow(ToolbarSearchBorder, 0);
            Grid.SetColumn(ToolbarSearchBorder, 1);
            Grid.SetColumnSpan(ToolbarSearchBorder, 1);
            ToolbarSearchBorder.MaxWidth = 360.0;
            ToolbarSearchBorder.Margin = new Thickness(0, 0, 12, 0);

            Grid.SetRow(ToolbarSortPanel, 0);
            Grid.SetColumn(ToolbarSortPanel, 2);
            Grid.SetColumnSpan(ToolbarSortPanel, 1);
            ToolbarSortPanel.Margin = new Thickness(0, 0, 12, 0);

            Grid.SetRow(ToolbarSummaryText, 0);
            Grid.SetColumn(ToolbarSummaryText, 3);
            Grid.SetColumnSpan(ToolbarSummaryText, 1);
        }
    }

    private void AttachScrollViewer()
    {
        if (_tracksScrollViewer != null)
        {
            return;
        }

        _tracksScrollViewer = FindVisualChild<ScrollViewer>(TracksListBox);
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

    private void TracksListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not FavoritesViewModel viewModel)
        {
            return;
        }

        // お気に入りボタン・チェックボックス・スクロールバー・空白領域のダブルクリックによる誤再生を防止
        var item = FindClickedTrackItem(e.OriginalSource as DependencyObject);
        var track = item?.DataContext switch
        {
            AllSongsTrackItem row => row.Model,
            TrackItemViewModel trackItem => trackItem.Model,
            AudioEffector.Domain.Entities.Track entity => entity,
            _ => null,
        };
        if (track != null &&
            viewModel.PlayTrackCommand.CanExecute(track))
        {
            viewModel.PlayTrackCommand.Execute(track);
            e.Handled = true;
        }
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
