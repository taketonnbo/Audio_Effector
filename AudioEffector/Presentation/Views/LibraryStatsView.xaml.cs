using System;
using System.Windows;
using System.Windows.Controls;

namespace AudioEffector.Presentation.Views;

/// <summary>
/// 左側メイン画面「リスニング統計」ビューのコードビハインド。
/// 描画幅に応じて KPI サマリカード・ランキング・グラフ領域の列数およびカード見出し行の段組みを切り替えます。
/// </summary>
public partial class LibraryStatsView : UserControl
{
    /// <summary>
    /// 狭幅レスポンシブレイアウト（KPI 2×2・ランキング／グラフ 1 列縦積み）へ切り替えるビュー幅しきい値（px）
    /// </summary>
    internal const double NarrowLayoutWidthThreshold = 780.0;

    /// <summary>
    /// ランキングカードのヘッダー行を 2 段構成へ切り替える推定カード内側幅しきい値（px）
    /// </summary>
    internal const double RankingHeaderStackCardInnerWidthThreshold = 390.0;

    /// <summary>
    /// グラフカードのヘッダー行を 2 段構成へ切り替える推定カード内側幅しきい値（px）
    /// </summary>
    internal const double ChartHeaderStackCardInnerWidthThreshold = 310.0;

    private const double ScrollViewerHorizontalPadding = 40.0;
    private const double VerticalScrollBarReserveWidth = 16.0;
    private const double TwoColumnGapWidth = 16.0;
    private const double CardHorizontalPadding = 32.0;

    private bool _hasAppliedResponsiveLayout;
    private bool _isNarrowLayout;
    private bool _isRankingHeaderStacked;
    private bool _isChartHeaderStacked;

    /// <summary>
    /// <see cref="LibraryStatsView"/> の新しいインスタンスを初期化します
    /// </summary>
    public LibraryStatsView()
    {
        InitializeComponent();
        Loaded += OnLibraryStatsViewLoaded;
        SizeChanged += OnLibraryStatsViewSizeChanged;
    }

    /// <summary>
    /// 現在狭幅レスポンシブレイアウト（KPI 2×2・ランキング／グラフ 1 列縦積み）が適用中かどうかを取得します
    /// </summary>
    internal bool IsNarrowLayout => _isNarrowLayout;

    /// <summary>
    /// ビュー幅から 1 枚あたりの推定カード内側幅（px）を算出します
    /// </summary>
    /// <param name="viewWidth">ビュー全体の描画幅（px）</param>
    /// <param name="isNarrow">狭幅（1 列縦積み）レイアウト時は <c>true</c></param>
    /// <returns>推定カード内側幅（px）</returns>
    internal static double EstimateCardInnerWidth(double viewWidth, bool isNarrow)
    {
        double contentWidth = Math.Max(0.0, viewWidth - ScrollViewerHorizontalPadding - VerticalScrollBarReserveWidth);
        double cardOuterWidth = isNarrow ? contentWidth : Math.Max(0.0, (contentWidth - TwoColumnGapWidth) / 2.0);
        return Math.Max(0.0, cardOuterWidth - CardHorizontalPadding);
    }

    /// <summary>
    /// 指定されたビュー幅に応じて KPI サマリ列数・ランキング／グラフ配置・カード見出し行の段組みを更新します
    /// </summary>
    /// <param name="actualWidth">現在のビュー幅（px）</param>
    internal void UpdateResponsiveLayout(double actualWidth)
    {
        if (actualWidth <= 0 || double.IsNaN(actualWidth) || double.IsInfinity(actualWidth))
        {
            return;
        }

        bool isNarrow = actualWidth < NarrowLayoutWidthThreshold;
        double cardInnerWidth = EstimateCardInnerWidth(actualWidth, isNarrow);
        bool isRankingHeaderStacked = cardInnerWidth < RankingHeaderStackCardInnerWidthThreshold;
        bool isChartHeaderStacked = cardInnerWidth < ChartHeaderStackCardInnerWidthThreshold;

        if (_hasAppliedResponsiveLayout
            && isNarrow == _isNarrowLayout
            && isRankingHeaderStacked == _isRankingHeaderStacked
            && isChartHeaderStacked == _isChartHeaderStacked)
        {
            return;
        }

        _hasAppliedResponsiveLayout = true;
        _isNarrowLayout = isNarrow;
        _isRankingHeaderStacked = isRankingHeaderStacked;
        _isChartHeaderStacked = isChartHeaderStacked;

        ApplyKpiSummaryLayout(isNarrow);
        ApplyTwoColumnOrStackedLayout(RankingsLayoutGrid, TopTracksCard, TopArtistsAlbumsCard, isNarrow);
        ApplyTwoColumnOrStackedLayout(ChartsLayoutGrid, TrendChartCard, HabitChartCard, isNarrow);
        ApplyHeaderLayout(TopTracksTitleText, TopTracksHintText, isRankingHeaderStacked);
        ApplyHeaderLayout(TopRightRankingTitleText, TopRightRankingTabPanel, isRankingHeaderStacked);
        ApplyHeaderLayout(TrendChartTitleText, TrendChartTabPanel, isChartHeaderStacked);
        ApplyHeaderLayout(HabitChartTitleText, HabitChartTabPanel, isChartHeaderStacked);
    }

    private void OnLibraryStatsViewLoaded(object sender, RoutedEventArgs e)
    {
        UpdateResponsiveLayout(ActualWidth);
    }

    private void OnLibraryStatsViewSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveLayout(e.NewSize.Width);
    }

    private void ApplyKpiSummaryLayout(bool isNarrow)
    {
        if (isNarrow)
        {
            KpiSummaryGrid.Columns = 2;
            KpiCard1.Margin = new Thickness(0, 0, 6, 12);
            KpiCard2.Margin = new Thickness(6, 0, 0, 12);
            KpiCard3.Margin = new Thickness(0, 0, 6, 0);
            KpiCard4.Margin = new Thickness(6, 0, 0, 0);
        }
        else
        {
            KpiSummaryGrid.Columns = 4;
            KpiCard1.Margin = new Thickness(0, 0, 10, 0);
            KpiCard2.Margin = new Thickness(5, 0, 5, 0);
            KpiCard3.Margin = new Thickness(5, 0, 5, 0);
            KpiCard4.Margin = new Thickness(10, 0, 0, 0);
        }
    }

    private static void ApplyTwoColumnOrStackedLayout(
        Grid layoutGrid,
        FrameworkElement firstCard,
        FrameworkElement secondCard,
        bool isNarrow)
    {
        if (isNarrow)
        {
            layoutGrid.ColumnDefinitions[1].Width = new GridLength(0);
            layoutGrid.ColumnDefinitions[2].Width = new GridLength(0);
            layoutGrid.RowDefinitions[1].Height = new GridLength(TwoColumnGapWidth);

            Grid.SetRow(firstCard, 0);
            Grid.SetColumn(firstCard, 0);
            Grid.SetRow(secondCard, 2);
            Grid.SetColumn(secondCard, 0);
        }
        else
        {
            layoutGrid.ColumnDefinitions[1].Width = new GridLength(TwoColumnGapWidth);
            layoutGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
            layoutGrid.RowDefinitions[1].Height = new GridLength(0);

            Grid.SetRow(firstCard, 0);
            Grid.SetColumn(firstCard, 0);
            Grid.SetRow(secondCard, 0);
            Grid.SetColumn(secondCard, 2);
        }
    }

    private static void ApplyHeaderLayout(
        FrameworkElement titleElement,
        FrameworkElement trailingElement,
        bool isStacked)
    {
        if (isStacked)
        {
            Grid.SetRow(titleElement, 0);
            Grid.SetColumn(titleElement, 0);
            Grid.SetColumnSpan(titleElement, 2);
            titleElement.Margin = new Thickness(0);

            Grid.SetRow(trailingElement, 1);
            Grid.SetColumn(trailingElement, 0);
            Grid.SetColumnSpan(trailingElement, 2);
            trailingElement.HorizontalAlignment = HorizontalAlignment.Left;
            trailingElement.Margin = new Thickness(0, 6, 0, 0);
        }
        else
        {
            Grid.SetRow(titleElement, 0);
            Grid.SetColumn(titleElement, 0);
            Grid.SetColumnSpan(titleElement, 1);
            titleElement.Margin = new Thickness(0, 0, 12, 0);

            Grid.SetRow(trailingElement, 0);
            Grid.SetColumn(trailingElement, 1);
            Grid.SetColumnSpan(trailingElement, 1);
            trailingElement.HorizontalAlignment = HorizontalAlignment.Right;
            trailingElement.Margin = new Thickness(0);
        }
    }
}
