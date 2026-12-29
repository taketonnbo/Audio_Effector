using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// ライブラリのアルバム一覧を表示するビュー
/// </summary>
public partial class LibraryView : UserControl
{
    /// <summary>
    /// 収録曲ソケットトレイ（<c>SocketTray</c>）の高さ（px）
    /// </summary>
    public const double SocketTrayHeight = 140.0;

    /// <summary>
    /// 収録曲ソケットトレイの上下反転判定に用いる安全余白（px）
    /// </summary>
    public const double SocketTrayMargin = 8.0;

    private Border? _pressedTrackRow;
    private LibraryViewModel? _subscribedViewModel;
    private ScrollViewer? _gridScrollViewer;
    private bool _isLoaded;

    /// <summary>
    /// インスタンスを初期化します
    /// </summary>
    public LibraryView()
    {
        InitializeComponent();
        Loaded += LibraryView_Loaded;
        Unloaded += LibraryView_Unloaded;
        DataContextChanged += LibraryView_DataContextChanged;
    }

    private void LibraryView_Loaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = true;
        UpdateViewModelDpiScale();
        SubscribeViewModel(DataContext as LibraryViewModel);
        AttachGridScrollViewer();
        UpdateExpandedTrayPlacement();
    }

    private void LibraryView_Unloaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = false;
        UnsubscribeViewModel();
        DetachGridScrollViewer();
    }

    private void LibraryView_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        UpdateViewModelDpiScale();
        SubscribeViewModel(e.NewValue as LibraryViewModel);
        UpdateExpandedTrayPlacement();
    }

    private void SubscribeViewModel(LibraryViewModel? viewModel)
    {
        if (ReferenceEquals(_subscribedViewModel, viewModel))
        {
            return;
        }

        UnsubscribeViewModel();
        _subscribedViewModel = viewModel;
        if (_subscribedViewModel != null)
        {
            _subscribedViewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void UnsubscribeViewModel()
    {
        if (_subscribedViewModel != null)
        {
            _subscribedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _subscribedViewModel = null;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryViewModel.ExpandedAlbum))
        {
            UpdateExpandedTrayPlacement();
            return;
        }

        if (e.PropertyName == nameof(LibraryViewModel.AlbumArtSize) &&
            sender is LibraryViewModel sourceVm &&
            sourceVm.ExpandedAlbum != null &&
            _isLoaded &&
            !Dispatcher.HasShutdownStarted &&
            !Dispatcher.HasShutdownFinished)
        {
            // AlbumArtSize 通知は AlbumCardHeight 等・Measure/Arrange 再計算より先に同期発火するため、レイアウト更新後に再評価する
            Dispatcher.BeginInvoke(
                DispatcherPriority.Loaded,
                new Action(() =>
                {
                    if (!_isLoaded ||
                        !ReferenceEquals(DataContext, sourceVm) ||
                        sourceVm.ExpandedAlbum == null)
                    {
                        return;
                    }

                    UpdateExpandedTrayPlacement();
                }));
        }
    }

    private void AlbumGridListBox_Loaded(object sender, RoutedEventArgs e)
    {
        AttachGridScrollViewer();
        UpdateExpandedTrayPlacement();
    }

    private void AlbumGridListBox_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateExpandedTrayPlacement();
    }

    private void AttachGridScrollViewer()
    {
        var scrollViewer = FindVisualChild<ScrollViewer>(AlbumGridListBox);
        if (ReferenceEquals(_gridScrollViewer, scrollViewer))
        {
            return;
        }

        DetachGridScrollViewer();
        _gridScrollViewer = scrollViewer;
        if (_gridScrollViewer != null)
        {
            _gridScrollViewer.ScrollChanged += OnGridScrollChanged;
        }
    }

    private void DetachGridScrollViewer()
    {
        if (_gridScrollViewer != null)
        {
            _gridScrollViewer.ScrollChanged -= OnGridScrollChanged;
            _gridScrollViewer = null;
        }
    }

    private void OnGridScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, _gridScrollViewer) ||
            (e.VerticalChange == 0.0 && e.ViewportHeightChange == 0.0 && e.ExtentHeightChange == 0.0))
        {
            return;
        }

        if (DataContext is LibraryViewModel { ExpandedAlbum: not null })
        {
            UpdateExpandedTrayPlacement();
        }
    }

    private void AlbumTracksToggleButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is ToggleButton toggleButton &&
            toggleButton.DataContext is AlbumItemViewModel item &&
            !item.IsTracksExpanded)
        {
            var cardGrid = FindVisualAncestor<Grid>(toggleButton, g => g.Name == "AlbumCardGrid");
            if (cardGrid != null)
            {
                item.IsTrayFlippedUp = EvaluateShouldFlipTrayUp(cardGrid);
            }
        }
    }

    /// <summary>
    /// 可視領域下端の余白に応じて収録曲トレイを上方向へ反転展開すべきか判定します
    /// </summary>
    /// <param name="cardTop">可視領域上端を基準としたアルバムカード上端の Y 座標（px）</param>
    /// <param name="cardHeight">アルバムカード全体の高さ（px）</param>
    /// <param name="viewportHeight">グリッド可視領域の高さ（px）</param>
    /// <param name="trayHeight">収録曲トレイの高さ（px）</param>
    /// <param name="margin">見切れ防止用の安全余白（px）</param>
    /// <returns>上方向へ反転展開すべき場合は true、下方向へ展開する場合は false</returns>
    public static bool ShouldFlipTrayUp(
        double cardTop,
        double cardHeight,
        double viewportHeight,
        double trayHeight = SocketTrayHeight,
        double margin = SocketTrayMargin)
    {
        if (viewportHeight <= 0.0 ||
            double.IsNaN(cardTop) || double.IsInfinity(cardTop) ||
            double.IsNaN(cardHeight) || double.IsInfinity(cardHeight) ||
            double.IsNaN(viewportHeight) || double.IsInfinity(viewportHeight))
        {
            return false;
        }

        double requiredSpace = trayHeight + margin;
        double availableBelow = viewportHeight - (cardTop + cardHeight);
        if (availableBelow >= requiredSpace)
        {
            return false;
        }

        double availableAbove = cardTop;
        return availableAbove >= requiredSpace || availableAbove > availableBelow;
    }

    /// <summary>
    /// 現在展開中のアルバム収録曲トレイの上下反転状態を現在の可視領域座標から再評価します
    /// </summary>
    public void UpdateExpandedTrayPlacement()
    {
        if (DataContext is not LibraryViewModel { ExpandedAlbum: { } expandedAlbum } vm)
        {
            return;
        }

        var albumItem = vm.GetOrCreateAlbumItem(expandedAlbum);
        if (AlbumGridListBox.ItemContainerGenerator.ContainerFromItem(albumItem) is not FrameworkElement container)
        {
            return;
        }

        var cardGrid = FindVisualChild<Grid>(container, g => g.Name == "AlbumCardGrid");
        if (cardGrid == null)
        {
            return;
        }

        albumItem.IsTrayFlippedUp = EvaluateShouldFlipTrayUp(cardGrid);
    }

    private bool EvaluateShouldFlipTrayUp(FrameworkElement cardGrid)
    {
        FrameworkElement? viewportElement =
            FindVisualChild<ScrollContentPresenter>(AlbumGridListBox) ??
            (FrameworkElement?)FindVisualChild<ScrollViewer>(AlbumGridListBox) ??
            AlbumGridListBox;

        if (viewportElement == null || !viewportElement.IsAncestorOf(cardGrid))
        {
            return false;
        }

        double cardHeight = cardGrid.ActualHeight > 0.0
            ? cardGrid.ActualHeight
            : (DataContext is LibraryViewModel vm ? vm.AlbumCardHeight : 0.0);
        double viewportHeight = viewportElement.ActualHeight;
        if (viewportHeight <= 0.0 || cardHeight <= 0.0)
        {
            return false;
        }

        Point cardOrigin = cardGrid.TransformToAncestor(viewportElement).Transform(new Point(0, 0));
        return ShouldFlipTrayUp(cardOrigin.Y, cardHeight, viewportHeight);
    }

    /// <summary>
    /// モニター移動などで DPI スケールが変化した際、アルバムアートのデコード解像度を追従更新します
    /// </summary>
    /// <param name="oldDpi">変更前の DPI スケール</param>
    /// <param name="newDpi">変更後の DPI スケール</param>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        UpdateViewModelDpiScale(newDpi.DpiScaleX);
    }

    private void UpdateViewModelDpiScale(double? explicitDpiScale = null)
    {
        if (DataContext is not LibraryViewModel vm)
        {
            return;
        }

        double dpiScale = explicitDpiScale ?? VisualTreeHelper.GetDpi(this).DpiScaleX;
        vm.UpdateDpiScale(dpiScale);
    }

    private void AlbumGridListBox_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is LibraryViewModel vm && vm.ExpandedAlbum != null)
        {
            if (e.OriginalSource is DependencyObject dep)
            {
                // クリックされた要素が SocketTray または AlbumTracksToggleButton の内部かどうかを判定
                var inTray = FindVisualAncestor<Border>(dep, b => b.Name == "SocketTray");
                var inToggle = FindVisualAncestor<ToggleButton>(dep, t => t.Name == "AlbumTracksToggleButton");

                if (inTray == null && inToggle == null)
                {
                    vm.CloseExpandedAlbum();
                }
            }
        }
    }

    /// <summary>
    /// アルバムアート枠のサイズ変更に追従して角丸クリップ領域を更新します
    /// </summary>
    private void AlbumArtBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is Border border && e.NewSize.Width > 0 && e.NewSize.Height > 0)
        {
            var clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 3, 3);
            clip.Freeze();
            border.Clip = clip;
        }
    }

    /// <summary>
    /// リスト表示の展開楽曲行で左ボタンが押下された際、子ボタン・チェックボックス以外の領域であれば押下行を記録します
    /// </summary>
    private void ListTrackRow_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pressedTrackRow = ShouldTriggerRowPlay(e.OriginalSource as DependencyObject)
            ? sender as Border
            : null;
    }

    /// <summary>
    /// 押下中の展開楽曲行からカーソルが離れた場合、ドラッグキャンセル扱いとして押下記録をクリアします
    /// </summary>
    private void ListTrackRow_MouseLeave(object sender, MouseEventArgs e)
    {
        if (ReferenceEquals(_pressedTrackRow, sender))
        {
            _pressedTrackRow = null;
        }
    }

    /// <summary>
    /// リスト表示の展開楽曲行クリック時、同一行上での押下・離上かつ子ボタン・チェックボックス以外の領域であれば楽曲を再生します
    /// </summary>
    private void ListTrackRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var pressedRow = _pressedTrackRow;
        _pressedTrackRow = null;

        if (!ReferenceEquals(pressedRow, sender) || !ShouldTriggerRowPlay(e.OriginalSource as DependencyObject))
        {
            return;
        }

        if (sender is FrameworkElement fe &&
            LibraryViewModel.UnwrapTrack(fe.DataContext) is { } track &&
            DataContext is LibraryViewModel vm &&
            vm.PlayTrackCommand.CanExecute(track))
        {
            vm.PlayTrackCommand.Execute(track);
            e.Handled = true;
        }
    }

    /// <summary>
    /// クリック元要素が楽曲行クリック再生を発火すべき対象かどうかを判定します
    /// </summary>
    /// <param name="originalSource">クリックされた元の要素</param>
    /// <returns>子ボタンやチェックボックス以外の領域であれば true</returns>
    public static bool ShouldTriggerRowPlay(DependencyObject? originalSource)
    {
        return originalSource != null && FindVisualAncestor<ButtonBase>(originalSource) == null;
    }

    private static T? FindVisualChild<T>(DependencyObject? root, Func<T, bool>? predicate = null)
        where T : DependencyObject
    {
        if (root == null)
        {
            return null;
        }

        int childCount = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < childCount; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match && (predicate == null || predicate(match)))
            {
                return match;
            }

            var descendant = FindVisualChild(child, predicate);
            if (descendant != null)
            {
                return descendant;
            }
        }

        return null;
    }

    private static T? FindVisualAncestor<T>(DependencyObject? current, Func<T, bool>? predicate = null)
        where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match && (predicate == null || predicate(match)))
            {
                return match;
            }

            if (current is Visual || current is System.Windows.Media.Media3D.Visual3D)
            {
                current = VisualTreeHelper.GetParent(current);
            }
            else
            {
                current = LogicalTreeHelper.GetParent(current);
            }
        }
        return null;
    }
}
