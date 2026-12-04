using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// プレイリスト一覧（左ペイン）と選択中プレイリスト詳細＆楽曲一覧（右ペイン）を統合表示する2ペインビュー
/// </summary>
public partial class PlaylistSelectorView : UserControl
{
    private const double DefaultVerticalScrollBarWidth = 8.0;

    private ScrollViewer? _tracksScrollViewer;

    /// <summary>
    /// インスタンスを初期化します
    /// </summary>
    public PlaylistSelectorView()
    {
        InitializeComponent();
        Loaded += OnViewLoaded;
        Unloaded += OnViewUnloaded;
    }

    private void OnViewLoaded(object sender, RoutedEventArgs e)
    {
        AttachScrollViewer();
        UpdateColumnHeaderMargin();
        if (DataContext is PlaylistViewModel viewModel)
        {
            viewModel.EnsureInitialPlaylistSelected();
        }
    }

    private void OnViewUnloaded(object sender, RoutedEventArgs e)
    {
        DetachScrollViewer();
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
            AllSongsTrackItem row => row.Track,
            AudioEffector.Domain.Entities.Track entity => entity,
            _ => null,
        };
        if (track != null && viewModel.PlayTrackFromPlaylistCommand.CanExecute(track))
        {
            viewModel.PlayTrackFromPlaylistCommand.Execute(track);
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
