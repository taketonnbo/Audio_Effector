using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// グローバル検索およびコマンドパレットを表示するモーダル風オーバーレイビュー
/// </summary>
public partial class CommandPaletteOverlayView : UserControl
{
    /// <summary>
    /// <see cref="CommandPaletteOverlayView"/> の新しいインスタンスを初期化します
    /// </summary>
    public CommandPaletteOverlayView()
    {
        InitializeComponent();
        IsVisibleChanged += CommandPaletteOverlayView_IsVisibleChanged;
    }

    private void CommandPaletteOverlayView_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            FocusSearchInput();
        }
    }

    /// <summary>
    /// 検索入力欄へフォーカスを移動し、キャレットを文字列末尾へ配置します
    /// </summary>
    public void FocusSearchInput()
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!IsVisible)
            {
                return;
            }

            SearchInputTextBox.Focus();
            Keyboard.Focus(SearchInputTextBox);
            SearchInputTextBox.CaretIndex = SearchInputTextBox.Text?.Length ?? 0;
        }));
    }

    private void BackdropBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is CommandPaletteViewModel vm)
        {
            vm.Close();
            e.Handled = true;
        }
    }

    private void ResultsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ResultsListBox.SelectedItem != null)
        {
            ResultsListBox.ScrollIntoView(ResultsListBox.SelectedItem);
        }
    }

    private void ResultsListBox_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not CommandPaletteViewModel vm)
        {
            return;
        }

        DependencyObject? source = e.OriginalSource as DependencyObject;
        ListBoxItem? container = FindAncestor<ListBoxItem>(source);
        if (container?.DataContext is CommandPaletteItem item)
        {
            vm.ExecuteItem(item);
            e.Handled = true;
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current)
        where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T typed)
            {
                return typed;
            }

            if (current is not Visual && current is not System.Windows.Media.Media3D.Visual3D)
            {
                current = LogicalTreeHelper.GetParent(current);
                continue;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }
}
