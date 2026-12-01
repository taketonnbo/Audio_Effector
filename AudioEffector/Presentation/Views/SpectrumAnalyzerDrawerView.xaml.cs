using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// 下部スペクトラムアナライザドロワーの 3 ペイン計測器ビュー。
/// ウィンドウ幅およびユーザー表示設定に応じて左右の計測ペインを自動制御し、中央スペクトラムの視認性を維持します。
/// </summary>
public partial class SpectrumAnalyzerDrawerView : UserControl
{
    /// <summary>
    /// 左右の計測ペインを表示するための最小幅しきい値（px）
    /// </summary>
    public const double SidePaneCollapseWidthThreshold = 1100.0;

    private const double LeftPaneExpandedWidth = 236.0;
    private const double RightPaneExpandedWidth = 252.0;

    private PlayerControlViewModel? _subscribedPlayerControl;

    /// <summary>
    /// SpectrumAnalyzerDrawerView の新しいインスタンスを初期化します
    /// </summary>
    public SpectrumAnalyzerDrawerView()
    {
        InitializeComponent();
        DataContextChanged += OnDrawerDataContextChanged;
        Loaded += OnDrawerLoaded;
        Unloaded += OnDrawerUnloaded;
    }

    private void OnDrawerDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        SubscribePlayerControl(e.NewValue);
        UpdateResponsiveSidePanes(ActualWidth > 0 ? ActualWidth : SidePaneCollapseWidthThreshold);
    }

    private void OnDrawerLoaded(object sender, RoutedEventArgs e)
    {
        SubscribePlayerControl(DataContext);
        UpdateResponsiveSidePanes(ActualWidth > 0 ? ActualWidth : SidePaneCollapseWidthThreshold);
    }

    private void OnDrawerUnloaded(object sender, RoutedEventArgs e)
    {
        UnsubscribePlayerControl();
    }

    private void SubscribePlayerControl(object? dataContext)
    {
        UnsubscribePlayerControl();
        if (dataContext is MainViewModel { PlayerControl: not null } mainVm)
        {
            _subscribedPlayerControl = mainVm.PlayerControl;
            _subscribedPlayerControl.PropertyChanged += OnPlayerControlPropertyChanged;
        }
    }

    private void UnsubscribePlayerControl()
    {
        if (_subscribedPlayerControl is not null)
        {
            _subscribedPlayerControl.PropertyChanged -= OnPlayerControlPropertyChanged;
            _subscribedPlayerControl = null;
        }
    }

    private void OnPlayerControlPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerControlViewModel.ShowSpectrumLeftMeters)
            or nameof(PlayerControlViewModel.ShowSpectrumRightTelemetry))
        {
            UpdateResponsiveSidePanes(ActualWidth > 0 ? ActualWidth : SidePaneCollapseWidthThreshold);
        }
    }

    private void OnDrawerSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveSidePanes(e.NewSize.Width);
    }

    /// <summary>
    /// 現在のドロワー幅およびユーザー表示設定に応じて左右ペインの表示・幅を自動調整します
    /// </summary>
    /// <param name="actualWidth">現在の描画幅（px）</param>
    internal void UpdateResponsiveSidePanes(double actualWidth)
    {
        bool widthAllowsSidePanes = actualWidth >= SidePaneCollapseWidthThreshold;
        bool showLeft = widthAllowsSidePanes && (_subscribedPlayerControl?.ShowSpectrumLeftMeters ?? true);
        bool showRight = widthAllowsSidePanes && (_subscribedPlayerControl?.ShowSpectrumRightTelemetry ?? true);

        LeftMeterPane.Visibility = showLeft ? Visibility.Visible : Visibility.Collapsed;
        RightTelemetryPane.Visibility = showRight ? Visibility.Visible : Visibility.Collapsed;
        LeftPaneColumn.Width = showLeft ? new GridLength(LeftPaneExpandedWidth) : new GridLength(0);
        RightPaneColumn.Width = showRight ? new GridLength(RightPaneExpandedWidth) : new GridLength(0);
    }
}
