using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AudioEffector.Domain.Services;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Controls;

/// <summary>
/// 64バンドスペクトラム（ピークホールド付き）、Mid/Side 2色重ね合わせ、およびウォーターフォール（スペクトログラム）を
/// 低負荷かつゼロアロケーション志向で描画する軽量カスタムコントロール
/// </summary>
public class SpectrumCanvasControl : FrameworkElement
{
    private const int DefaultBarCount = SpectrumCalculator.DEFAULT_BAR_COUNT;
    private const double MaxDisplayValue = 78.0;
    private const double LeftGridMargin = 32.0;
    private const double TopPadding = 4.0;
    private const double BottomPadding = 2.0;
    private const int WaterfallHistoryRows = 64;

    private static readonly Typeface LabelTypeface = new("Segoe UI");
    private static readonly string[] DbGridLabels = ["0dB", "-20", "-40", "-60"];
    private static readonly double[] DbGridRatios = [0.0, 1.0 / 3.0, 2.0 / 3.0, 1.0];

    private static readonly Pen GridPen = CreateFrozenPen(Color.FromArgb(46, 255, 255, 255), 0.75);
    private static readonly Brush GridLabelBrush = CreateFrozenBrush(Color.FromArgb(150, 203, 213, 225));
    private static readonly Brush PeakCapBrush = CreateFrozenBrush(Color.FromArgb(235, 248, 250, 252));
    private static readonly Brush DefaultBarBrush = CreateFrozenBrush(Color.FromArgb(220, 56, 189, 248));
    private static readonly Brush MidFillBrush = CreateFrozenBrush(Color.FromArgb(200, 56, 189, 248));
    private static readonly Brush SideFillBrush = CreateFrozenBrush(Color.FromArgb(185, 244, 114, 182));
    private static readonly Brush LegendBgBrush = CreateFrozenBrush(Color.FromArgb(145, 10, 13, 20));
    private static readonly Brush LegendTextBrush = CreateFrozenBrush(Color.FromArgb(220, 226, 232, 240));
    private static readonly uint[] HeatmapPalette = CreateHeatmapPalette();

    private WriteableBitmap? _waterfallBitmap;
    private byte[]? _waterfallPixels;
    private int _waterfallStride;
    private Pen? _cachedBarBorderPen;
    private double _cachedTextDpi = -1.0;
    private FormattedText[]? _cachedDbGridTexts;
    private FormattedText? _cachedMidLegendText;
    private FormattedText? _cachedSideLegendText;

    /// <summary>
    /// 表示モード（Bars / MidSide / Spectrogram）の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty DisplayModeProperty =
        DependencyProperty.Register(
            nameof(DisplayMode),
            typeof(SpectrumDisplayMode),
            typeof(SpectrumCanvasControl),
            new FrameworkPropertyMetadata(SpectrumDisplayMode.Bars, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// 64バンド現在値の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty BarsProperty =
        DependencyProperty.Register(
            nameof(Bars),
            typeof(double[]),
            typeof(SpectrumCanvasControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// 64バンドピークホールド値の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty PeakBarsProperty =
        DependencyProperty.Register(
            nameof(PeakBars),
            typeof(double[]),
            typeof(SpectrumCanvasControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// 64バンド Mid 成分値の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty MidBarsProperty =
        DependencyProperty.Register(
            nameof(MidBars),
            typeof(double[]),
            typeof(SpectrumCanvasControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// 64バンド Side 成分値の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty SideBarsProperty =
        DependencyProperty.Register(
            nameof(SideBars),
            typeof(double[]),
            typeof(SpectrumCanvasControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// ピークホールド残像キャップ表示有無の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty ShowPeakHoldProperty =
        DependencyProperty.Register(
            nameof(ShowPeakHold),
            typeof(bool),
            typeof(SpectrumCanvasControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// dB 水平グリッド線表示有無の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty ShowDbGridProperty =
        DependencyProperty.Register(
            nameof(ShowDbGrid),
            typeof(bool),
            typeof(SpectrumCanvasControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// 再生中状態の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty IsPlayingProperty =
        DependencyProperty.Register(
            nameof(IsPlaying),
            typeof(bool),
            typeof(SpectrumCanvasControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// バー本体塗りつぶしブラシの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty BarBrushProperty =
        DependencyProperty.Register(
            nameof(BarBrush),
            typeof(Brush),
            typeof(SpectrumCanvasControl),
            new FrameworkPropertyMetadata(DefaultBarBrush, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// バー枠線ブラシの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty BarBorderBrushProperty =
        DependencyProperty.Register(
            nameof(BarBorderBrush),
            typeof(Brush),
            typeof(SpectrumCanvasControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnBarBorderBrushChanged));

    /// <summary>
    /// フレーム更新リビジョン番号の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty FrameRevisionProperty =
        DependencyProperty.Register(
            nameof(FrameRevision),
            typeof(int),
            typeof(SpectrumCanvasControl),
            new FrameworkPropertyMetadata(0, OnFrameRevisionChanged));

    /// <summary>
    /// スペクトラムリセットリビジョン番号の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty ResetRevisionProperty =
        DependencyProperty.Register(
            nameof(ResetRevision),
            typeof(int),
            typeof(SpectrumCanvasControl),
            new FrameworkPropertyMetadata(0, OnResetRevisionChanged));

    /// <summary>
    /// 表示モード
    /// </summary>
    public SpectrumDisplayMode DisplayMode
    {
        get => (SpectrumDisplayMode)GetValue(DisplayModeProperty);
        set => SetValue(DisplayModeProperty, value);
    }

    /// <summary>
    /// 64バンド現在値配列
    /// </summary>
    public double[]? Bars
    {
        get => (double[]?)GetValue(BarsProperty);
        set => SetValue(BarsProperty, value);
    }

    /// <summary>
    /// 64バンドピークホールド値配列
    /// </summary>
    public double[]? PeakBars
    {
        get => (double[]?)GetValue(PeakBarsProperty);
        set => SetValue(PeakBarsProperty, value);
    }

    /// <summary>
    /// 64バンド Mid 成分値配列
    /// </summary>
    public double[]? MidBars
    {
        get => (double[]?)GetValue(MidBarsProperty);
        set => SetValue(MidBarsProperty, value);
    }

    /// <summary>
    /// 64バンド Side 成分値配列
    /// </summary>
    public double[]? SideBars
    {
        get => (double[]?)GetValue(SideBarsProperty);
        set => SetValue(SideBarsProperty, value);
    }

    /// <summary>
    /// ピークホールド残像キャップを表示するかどうか
    /// </summary>
    public bool ShowPeakHold
    {
        get => (bool)GetValue(ShowPeakHoldProperty);
        set => SetValue(ShowPeakHoldProperty, value);
    }

    /// <summary>
    /// dB 水平グリッド線を表示するかどうか
    /// </summary>
    public bool ShowDbGrid
    {
        get => (bool)GetValue(ShowDbGridProperty);
        set => SetValue(ShowDbGridProperty, value);
    }

    /// <summary>
    /// 再生中かどうか
    /// </summary>
    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    /// <summary>
    /// バー本体塗りつぶしブラシ
    /// </summary>
    public Brush? BarBrush
    {
        get => (Brush?)GetValue(BarBrushProperty);
        set => SetValue(BarBrushProperty, value);
    }

    /// <summary>
    /// バー枠線ブラシ
    /// </summary>
    public Brush? BarBorderBrush
    {
        get => (Brush?)GetValue(BarBorderBrushProperty);
        set => SetValue(BarBorderBrushProperty, value);
    }

    /// <summary>
    /// フレーム更新リビジョン番号
    /// </summary>
    public int FrameRevision
    {
        get => (int)GetValue(FrameRevisionProperty);
        set => SetValue(FrameRevisionProperty, value);
    }

    /// <summary>
    /// スペクトラムリセットリビジョン番号
    /// </summary>
    public int ResetRevision
    {
        get => (int)GetValue(ResetRevisionProperty);
        set => SetValue(ResetRevisionProperty, value);
    }

    private static void OnBarBorderBrushChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SpectrumCanvasControl control)
        {
            control.UpdateCachedBarBorderPen(e.NewValue as Brush);
        }
    }

    private void UpdateCachedBarBorderPen(Brush? brush)
    {
        if (brush is null)
        {
            _cachedBarBorderPen = null;
            return;
        }

        Brush effectiveBrush = brush.IsFrozen ? brush : brush.Clone();
        if (effectiveBrush.CanFreeze && !effectiveBrush.IsFrozen)
        {
            effectiveBrush.Freeze();
        }

        var pen = new Pen(effectiveBrush, 1.0);
        if (pen.CanFreeze)
        {
            pen.Freeze();
        }

        _cachedBarBorderPen = pen;
    }

    private void EnsureFormattedTextCache(double pixelsPerDip)
    {
        if (_cachedDbGridTexts is not null && Math.Abs(_cachedTextDpi - pixelsPerDip) < 1e-4)
        {
            return;
        }

        _cachedTextDpi = pixelsPerDip;
        _cachedDbGridTexts = new FormattedText[DbGridLabels.Length];
        for (int i = 0; i < DbGridLabels.Length; i++)
        {
            _cachedDbGridTexts[i] = new FormattedText(
                DbGridLabels[i],
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                LabelTypeface,
                8.5,
                GridLabelBrush,
                pixelsPerDip);
        }

        _cachedMidLegendText = new FormattedText(
            "MID",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            LabelTypeface,
            8.5,
            LegendTextBrush,
            pixelsPerDip);
        _cachedSideLegendText = new FormattedText(
            "SIDE",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            LabelTypeface,
            8.5,
            LegendTextBrush,
            pixelsPerDip);
    }

    private static void OnFrameRevisionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SpectrumCanvasControl control)
        {
            if (control.DisplayMode == SpectrumDisplayMode.Spectrogram && control.IsPlaying)
            {
                control.PushWaterfallRow(control.Bars);
            }

            control.InvalidateVisual();
        }
    }

    private static void OnResetRevisionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is SpectrumCanvasControl control)
        {
            control.ClearWaterfall();
            control.InvalidateVisual();
        }
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 16.0 || height <= 16.0)
        {
            return;
        }

        double left = ShowDbGrid ? LeftGridMargin : 4.0;
        double right = width - 4.0;
        double top = TopPadding;
        double bottom = height - BottomPadding;
        double plotWidth = right - left;
        double plotHeight = bottom - top;
        if (plotWidth <= 8.0 || plotHeight <= 8.0)
        {
            return;
        }

        if (ShowDbGrid && DisplayMode != SpectrumDisplayMode.Spectrogram)
        {
            DrawDbGrid(drawingContext, left, right, top, plotHeight);
        }

        if (!IsPlaying)
        {
            return;
        }

        switch (DisplayMode)
        {
            case SpectrumDisplayMode.MidSide:
                DrawMidSideBars(drawingContext, left, top, plotWidth, plotHeight);
                break;
            case SpectrumDisplayMode.Spectrogram:
                DrawSpectrogram(drawingContext, left, top, plotWidth, plotHeight);
                break;
            default:
                DrawStandardBars(drawingContext, left, top, plotWidth, plotHeight);
                break;
        }
    }

    private void DrawDbGrid(DrawingContext dc, double left, double right, double top, double plotHeight)
    {
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        EnsureFormattedTextCache(pixelsPerDip);

        for (int i = 0; i < DbGridLabels.Length; i++)
        {
            double y = Math.Round(top + (plotHeight * DbGridRatios[i])) + 0.5;
            dc.DrawLine(GridPen, new Point(left, y), new Point(right, y));

            FormattedText text = _cachedDbGridTexts![i];
            double textY = Math.Clamp(y - (text.Height * 0.5), 0.0, Math.Max(0.0, ActualHeight - text.Height));
            dc.DrawText(text, new Point(2.0, textY));
        }
    }

    private void DrawStandardBars(DrawingContext dc, double left, double top, double plotWidth, double plotHeight)
    {
        double[]? bars = Bars;
        if (bars is null || bars.Length == 0)
        {
            return;
        }

        double[]? peaks = PeakBars;
        Brush fillBrush = BarBrush ?? DefaultBarBrush;
        Pen? borderPen = _cachedBarBorderPen;
        int count = bars.Length;
        double slotWidth = plotWidth / count;
        double barWidth = Math.Clamp(slotWidth * 0.58, 2.0, 8.0);
        double barOffset = (slotWidth - barWidth) * 0.5;
        double bottom = top + plotHeight;

        for (int i = 0; i < count; i++)
        {
            double norm = NormalizeBarValue(bars[i]);
            double x = left + (i * slotWidth) + barOffset;

            if (norm > 0.005)
            {
                double barHeight = Math.Max(2.0, norm * plotHeight);
                var rect = new Rect(x, bottom - barHeight, barWidth, barHeight);
                dc.DrawRoundedRectangle(fillBrush, borderPen, rect, 2.0, 2.0);
            }

            if (ShowPeakHold && peaks is not null && i < peaks.Length)
            {
                double peakNorm = NormalizeBarValue(peaks[i]);
                if (peakNorm > 0.01)
                {
                    double peakY = bottom - (peakNorm * plotHeight) - 2.0;
                    peakY = Math.Clamp(peakY, top, bottom - 2.0);
                    dc.DrawRectangle(PeakCapBrush, null, new Rect(x, peakY, barWidth, 2.0));
                }
            }
        }
    }

    private void DrawMidSideBars(DrawingContext dc, double left, double top, double plotWidth, double plotHeight)
    {
        double[]? midBars = MidBars;
        double[]? sideBars = SideBars;
        if ((midBars is null || midBars.Length == 0) && (sideBars is null || sideBars.Length == 0))
        {
            return;
        }

        int count = midBars?.Length ?? sideBars!.Length;
        double slotWidth = plotWidth / count;
        double barWidth = Math.Clamp(slotWidth * 0.62, 2.0, 8.0);
        double barOffset = (slotWidth - barWidth) * 0.5;
        double bottom = top + plotHeight;

        for (int i = 0; i < count; i++)
        {
            double x = left + (i * slotWidth) + barOffset;

            if (midBars is not null && i < midBars.Length)
            {
                double midNorm = NormalizeBarValue(midBars[i]);
                if (midNorm > 0.005)
                {
                    double midH = Math.Max(2.0, midNorm * plotHeight);
                    dc.DrawRoundedRectangle(MidFillBrush, null, new Rect(x, bottom - midH, barWidth, midH), 1.5, 1.5);
                }
            }

            if (sideBars is not null && i < sideBars.Length)
            {
                double sideNorm = NormalizeBarValue(sideBars[i]);
                if (sideNorm > 0.005)
                {
                    double sideH = Math.Max(2.0, sideNorm * plotHeight);
                    double sideWidth = Math.Max(1.5, barWidth * 0.55);
                    double sideX = x + ((barWidth - sideWidth) * 0.5);
                    dc.DrawRoundedRectangle(SideFillBrush, null, new Rect(sideX, bottom - sideH, sideWidth, sideH), 1.0, 1.0);
                }
            }
        }

        // 右上凡例（MID / SIDE）
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        EnsureFormattedTextCache(pixelsPerDip);
        double legendX = left + plotWidth - 88.0;
        double legendY = top + 2.0;
        dc.DrawRoundedRectangle(LegendBgBrush, null, new Rect(legendX, legendY, 84.0, 16.0), 3.0, 3.0);
        dc.DrawRectangle(MidFillBrush, null, new Rect(legendX + 6.0, legendY + 5.0, 7.0, 6.0));
        dc.DrawText(_cachedMidLegendText!, new Point(legendX + 16.0, legendY + 2.5));
        dc.DrawRectangle(SideFillBrush, null, new Rect(legendX + 44.0, legendY + 5.0, 7.0, 6.0));
        dc.DrawText(_cachedSideLegendText!, new Point(legendX + 54.0, legendY + 2.5));
    }

    private void DrawSpectrogram(DrawingContext dc, double left, double top, double plotWidth, double plotHeight)
    {
        EnsureWaterfallBitmap();
        if (_waterfallBitmap is null)
        {
            return;
        }

        dc.DrawImage(_waterfallBitmap, new Rect(left, top, plotWidth, plotHeight));
    }

    private void EnsureWaterfallBitmap()
    {
        if (_waterfallBitmap is not null)
        {
            return;
        }

        _waterfallBitmap = new WriteableBitmap(DefaultBarCount, WaterfallHistoryRows, 96, 96, PixelFormats.Bgra32, null);
        _waterfallStride = DefaultBarCount * 4;
        _waterfallPixels = new byte[_waterfallStride * WaterfallHistoryRows];
    }

    private void PushWaterfallRow(double[]? bars)
    {
        EnsureWaterfallBitmap();
        if (_waterfallBitmap is null || _waterfallPixels is null || bars is null || bars.Length == 0)
        {
            return;
        }

        // 既存行を 1 行下へシフト
        int shiftBytes = _waterfallStride * (WaterfallHistoryRows - 1);
        Buffer.BlockCopy(_waterfallPixels, 0, _waterfallPixels, _waterfallStride, shiftBytes);

        // 最新フレームを最上行（row 0）へ書き込み
        int cols = Math.Min(DefaultBarCount, bars.Length);
        for (int x = 0; x < cols; x++)
        {
            double norm = NormalizeBarValue(bars[x]);
            int paletteIdx = Math.Clamp((int)(norm * 255.0), 0, 255);
            uint bgra = HeatmapPalette[paletteIdx];
            int offset = x * 4;
            _waterfallPixels[offset] = (byte)(bgra & 0xFF);
            _waterfallPixels[offset + 1] = (byte)((bgra >> 8) & 0xFF);
            _waterfallPixels[offset + 2] = (byte)((bgra >> 16) & 0xFF);
            _waterfallPixels[offset + 3] = (byte)((bgra >> 24) & 0xFF);
        }

        _waterfallBitmap.WritePixels(
            new Int32Rect(0, 0, DefaultBarCount, WaterfallHistoryRows),
            _waterfallPixels,
            _waterfallStride,
            0);
    }

    private void ClearWaterfall()
    {
        if (_waterfallBitmap is null || _waterfallPixels is null)
        {
            return;
        }

        Array.Clear(_waterfallPixels, 0, _waterfallPixels.Length);
        _waterfallBitmap.WritePixels(
            new Int32Rect(0, 0, DefaultBarCount, WaterfallHistoryRows),
            _waterfallPixels,
            _waterfallStride,
            0);
    }

    private static double NormalizeBarValue(double value)
    {
        if (!double.IsFinite(value) || value <= 0.0)
        {
            return 0.0;
        }

        return Math.Clamp(value / MaxDisplayValue, 0.0, 1.0);
    }

    private static uint[] CreateHeatmapPalette()
    {
        var palette = new uint[256];
        for (int i = 0; i < 256; i++)
        {
            double t = i / 255.0;
            byte r;
            byte g;
            byte b;
            byte a = (byte)(i < 4 ? 0 : Math.Min(255, 80 + (i * 175 / 255)));

            if (t < 0.25)
            {
                double k = t / 0.25;
                r = (byte)(10 * k);
                g = (byte)(24 * k);
                b = (byte)(40 + (140 * k));
            }
            else if (t < 0.55)
            {
                double k = (t - 0.25) / 0.30;
                r = (byte)(10 + (46 * k));
                g = (byte)(24 + (165 * k));
                b = (byte)(180 + (68 * k));
            }
            else if (t < 0.80)
            {
                double k = (t - 0.55) / 0.25;
                r = (byte)(56 + (194 * k));
                g = (byte)(189 + (45 * k));
                b = (byte)(248 * (1.0 - k));
            }
            else
            {
                double k = (t - 0.80) / 0.20;
                r = 250;
                g = (byte)(234 * (1.0 - (0.68 * k)));
                b = (byte)(40 * k);
            }

            palette[i] = (uint)(b | (g << 8) | (r << 16) | (a << 24));
        }

        return palette;
    }

    private static Pen CreateFrozenPen(Color color, double thickness)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
