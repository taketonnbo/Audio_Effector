using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AudioEffector.Domain.Entities;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// ライブラリのアルバム一覧を表示するビュー
/// </summary>
public partial class LibraryView : UserControl
{
    private Border? _pressedTrackRow;

    /// <summary>
    /// インスタンスを初期化します
    /// </summary>
    public LibraryView()
    {
        InitializeComponent();
        Loaded += LibraryView_Loaded;
        DataContextChanged += LibraryView_DataContextChanged;
    }

    private void LibraryView_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateViewModelDpiScale();
    }

    private void LibraryView_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        UpdateViewModelDpiScale();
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
