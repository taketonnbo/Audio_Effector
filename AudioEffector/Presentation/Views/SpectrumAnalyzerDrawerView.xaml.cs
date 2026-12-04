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

    private SpectrumAnalyzerViewModel? _subscribedSpectrumAnalyzer;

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
        SubscribeSpectrumAnalyzer(e.NewValue);
        UpdateResponsiveSidePanes(ActualWidth > 0 ? ActualWidth : SidePaneCollapseWidthThreshold);
    }

    private void OnDrawerLoaded(object sender, RoutedEventArgs e)
    {
        SubscribeSpectrumAnalyzer(DataContext);
        UpdateResponsiveSidePanes(ActualWidth > 0 ? ActualWidth : SidePaneCollapseWidthThreshold);
    }

    private void OnDrawerUnloaded(object sender, RoutedEventArgs e)
    {
        UnsubscribeSpectrumAnalyzer();
    }

    private void SubscribeSpectrumAnalyzer(object? dataContext)
    {
        UnsubscribeSpectrumAnalyzer();
        if (dataContext is MainViewModel { SpectrumAnalyzer: not null } mainVm)
        {
            _subscribedSpectrumAnalyzer = mainVm.SpectrumAnalyzer;
            _subscribedSpectrumAnalyzer.PropertyChanged += OnSpectrumAnalyzerPropertyChanged;
        }
    }

    private void UnsubscribeSpectrumAnalyzer()
    {
        if (_subscribedSpectrumAnalyzer is not null)
        {
            _subscribedSpectrumAnalyzer.PropertyChanged -= OnSpectrumAnalyzerPropertyChanged;
            _subscribedSpectrumAnalyzer = null;
        }
    }

    private void OnSpectrumAnalyzerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SpectrumAnalyzerViewModel.ShowSpectrumLeftMeters)
            or nameof(SpectrumAnalyzerViewModel.ShowSpectrumRightTelemetry))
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
        bool showLeft = widthAllowsSidePanes && (_subscribedSpectrumAnalyzer?.ShowSpectrumLeftMeters ?? true);
        bool showRight = widthAllowsSidePanes && (_subscribedSpectrumAnalyzer?.ShowSpectrumRightTelemetry ?? true);

        LeftMeterPane.Visibility = showLeft ? Visibility.Visible : Visibility.Collapsed;
        RightTelemetryPane.Visibility = showRight ? Visibility.Visible : Visibility.Collapsed;
        LeftPaneColumn.Width = showLeft ? new GridLength(LeftPaneExpandedWidth) : new GridLength(0);
        RightPaneColumn.Width = showRight ? new GridLength(RightPaneExpandedWidth) : new GridLength(0);
    }
}
