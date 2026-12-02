using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// 中央ワークスペース上部のパンくずリストおよび兄弟ドロップダウンを表示するUserControl
/// </summary>
public partial class BreadcrumbBarView : UserControl
{
    /// <summary>
    /// BreadcrumbBarViewを初期化します
    /// </summary>
    public BreadcrumbBarView()
    {
        InitializeComponent();
    }

    private void SiblingPopup_Opened(object? sender, EventArgs e)
    {
        if (sender is not Popup popup || popup.Child is not DependencyObject child)
        {
            return;
        }

        var listBox = FindVisualChild<ListBox>(child);
        if (listBox == null)
        {
            return;
        }

        if (popup.DataContext is BreadcrumbItemViewModel item)
        {
            var selected = item.SiblingItems.FirstOrDefault(s => s.IsSelected);
            if (selected != null)
            {
                listBox.SelectedItem = selected;
                listBox.ScrollIntoView(selected);
            }
        }

        listBox.Focus();
    }

    private void SiblingListBox_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBox)
        {
            return;
        }

        var listBoxItem = FindVisualParent<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (listBoxItem?.DataContext is BreadcrumbSiblingItemViewModel sibling
            && sibling.SelectCommand.CanExecute(null))
        {
            sibling.SelectCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void SiblingListBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not ListBox listBox)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (listBox.DataContext is BreadcrumbItemViewModel item)
            {
                item.IsDropDownOpen = false;
            }

            e.Handled = true;
            return;
        }

        if (e.Key is Key.Enter or Key.Space)
        {
            if (listBox.SelectedItem is BreadcrumbSiblingItemViewModel sibling
                && sibling.SelectCommand.CanExecute(null))
            {
                sibling.SelectCommand.Execute(null);
                e.Handled = true;
            }
        }
    }

    private static T? FindVisualChild<T>(DependencyObject root)
        where T : DependencyObject
    {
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

    private static T? FindVisualParent<T>(DependencyObject? current)
        where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T typed)
            {
                return typed;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }
}
