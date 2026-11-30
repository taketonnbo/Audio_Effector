using System.Windows;
using System.Windows.Controls;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// 下部スペクトラムアナライザドロワーの 3 ペイン計測器ビュー。
/// ウィンドウ幅に応じて左右の計測ペインを自動縮退し、中央スペクトラムの視認性を維持します。
/// </summary>
public partial class SpectrumAnalyzerDrawerView : UserControl
{
    /// <summary>
    /// 左右の計測ペインを表示するための最小幅しきい値（px）
    /// </summary>
    public const double SidePaneCollapseWidthThreshold = 1100.0;

    /// <summary>
    /// SpectrumAnalyzerDrawerView の新しいインスタンスを初期化します
    /// </summary>
    public SpectrumAnalyzerDrawerView()
    {
        InitializeComponent();
    }

    private void OnDrawerSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveSidePanes(e.NewSize.Width);
    }

    /// <summary>
    /// 現在のドロワー幅に応じて左右ペインの表示・幅を自動調整します
    /// </summary>
    /// <param name="actualWidth">現在の描画幅（px）</param>
    internal void UpdateResponsiveSidePanes(double actualWidth)
    {
        bool showSidePanes = actualWidth >= SidePaneCollapseWidthThreshold;

        LeftMeterPane.Visibility = showSidePanes ? Visibility.Visible : Visibility.Collapsed;
        RightTelemetryPane.Visibility = showSidePanes ? Visibility.Visible : Visibility.Collapsed;
        LeftPaneColumn.Width = showSidePanes ? new GridLength(220) : new GridLength(0);
        RightPaneColumn.Width = showSidePanes ? new GridLength(240) : new GridLength(0);
    }
}
