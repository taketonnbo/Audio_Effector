using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AudioEffector.Domain.Services;
using AudioEffector.Presentation.ViewModels;

namespace AudioEffector.Presentation.Controls;

/// <summary>
/// 10バンドイコライザーの合成周波数特性カーブ、A/B ゴーストカーブ、64バンドスペクトラム重ね合わせ、
/// およびマウスドラッグによるインタラクティブゲイン操作を描画・制御する軽量カスタムコントロール
/// </summary>
public class EqualizerCurveControl : FrameworkElement
{
    private const double LEFT_MARGIN = 38.0;
    private const double RIGHT_MARGIN = 14.0;
    private const double TOP_MARGIN = 12.0;
    private const double BOTTOM_MARGIN = 22.0;
    private const int CURVE_SAMPLE_COUNT = 120;
    private const double NODE_RADIUS = 5.5;
    private const double NODE_ACTIVE_RADIUS = 7.5;
    private const double NODE_HIT_RADIUS = 16.0;

    private static readonly double[] GridDbValues = [12.0, 6.0, 0.0, -6.0, -12.0];
    private static readonly Typeface LabelTypeface = new("Segoe UI");

    private readonly float[] _frequenciesWork = new float[10];
    private readonly float[] _gainsWork = new float[10];
    private double[]? _spectrumBars;
    private int _hoveredBandIndex = -1;
    private int _draggingBandIndex = -1;

    /// <summary>
    /// 10 バンド ViewModel コレクションの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty BandsProperty =
        DependencyProperty.Register(
            nameof(Bands),
            typeof(ObservableCollection<BandViewModel>),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// A/B 比較の非アクティブ側スロットゲイン配列の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty InactiveSlotGainsProperty =
        DependencyProperty.Register(
            nameof(InactiveSlotGains),
            typeof(float[]),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// イコライザー有効状態の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty IsEqualizerEnabledProperty =
        DependencyProperty.Register(
            nameof(IsEqualizerEnabled),
            typeof(bool),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// スペクトラム重ね合わせ表示有効状態の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty IsSpectrumOverlayEnabledProperty =
        DependencyProperty.Register(
            nameof(IsSpectrumOverlayEnabled),
            typeof(bool),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// 再描画トリガー用リビジョン番号の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty CurveRevisionProperty =
        DependencyProperty.Register(
            nameof(CurveRevision),
            typeof(int),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// ホバー／ドラッグ中のバンド情報文字列の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty HoveredBandInfoProperty =
        DependencyProperty.Register(
            nameof(HoveredBandInfo),
            typeof(string),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>
    /// プロット領域背景ブラシの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty PlotBackgroundBrushProperty =
        DependencyProperty.Register(
            nameof(PlotBackgroundBrush),
            typeof(Brush),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// グリッド線ブラシの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty GridLineBrushProperty =
        DependencyProperty.Register(
            nameof(GridLineBrush),
            typeof(Brush),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// 0dB 基準線ブラシの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty ZeroLineBrushProperty =
        DependencyProperty.Register(
            nameof(ZeroLineBrush),
            typeof(Brush),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// アクティブ周波数特性カーブブラシの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty CurveBrushProperty =
        DependencyProperty.Register(
            nameof(CurveBrush),
            typeof(Brush),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(Brushes.Cyan, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// バイパス時カーブブラシの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty BypassCurveBrushProperty =
        DependencyProperty.Register(
            nameof(BypassCurveBrush),
            typeof(Brush),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// A/B 非アクティブ側ゴーストカーブブラシの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty GhostCurveBrushProperty =
        DependencyProperty.Register(
            nameof(GhostCurveBrush),
            typeof(Brush),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// スペクトラム重ね合わせ描画ブラシの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty SpectrumBrushProperty =
        DependencyProperty.Register(
            nameof(SpectrumBrush),
            typeof(Brush),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(Brushes.Cyan, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// 制御ノード塗りつぶしブラシの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty NodeFillBrushProperty =
        DependencyProperty.Register(
            nameof(NodeFillBrush),
            typeof(Brush),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// 制御ノード枠線ブラシの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty NodeStrokeBrushProperty =
        DependencyProperty.Register(
            nameof(NodeStrokeBrush),
            typeof(Brush),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(Brushes.Cyan, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// 軸ラベル文字色ブラシの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty LabelBrushProperty =
        DependencyProperty.Register(
            nameof(LabelBrush),
            typeof(Brush),
            typeof(EqualizerCurveControl),
            new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// 10 バンド ViewModel コレクション
    /// </summary>
    public ObservableCollection<BandViewModel>? Bands
    {
        get => (ObservableCollection<BandViewModel>?)GetValue(BandsProperty);
        set => SetValue(BandsProperty, value);
    }

    /// <summary>
    /// A/B 非アクティブ側スロットのゲイン配列
    /// </summary>
    public float[]? InactiveSlotGains
    {
        get => (float[]?)GetValue(InactiveSlotGainsProperty);
        set => SetValue(InactiveSlotGainsProperty, value);
    }

    /// <summary>
    /// イコライザー有効状態
    /// </summary>
    public bool IsEqualizerEnabled
    {
        get => (bool)GetValue(IsEqualizerEnabledProperty);
        set => SetValue(IsEqualizerEnabledProperty, value);
    }

    /// <summary>
    /// スペクトラム重ね合わせ表示有効状態
    /// </summary>
    public bool IsSpectrumOverlayEnabled
    {
        get => (bool)GetValue(IsSpectrumOverlayEnabledProperty);
        set => SetValue(IsSpectrumOverlayEnabledProperty, value);
    }

    /// <summary>
    /// 再描画トリガー用リビジョン番号
    /// </summary>
    public int CurveRevision
    {
        get => (int)GetValue(CurveRevisionProperty);
        set => SetValue(CurveRevisionProperty, value);
    }

    /// <summary>
    /// ホバー／ドラッグ中のバンド情報文字列
    /// </summary>
    public string HoveredBandInfo
    {
        get => (string)GetValue(HoveredBandInfoProperty);
        set => SetValue(HoveredBandInfoProperty, value);
    }

    /// <summary>プロット背景ブラシ</summary>
    public Brush PlotBackgroundBrush
    {
        get => (Brush)GetValue(PlotBackgroundBrushProperty);
        set => SetValue(PlotBackgroundBrushProperty, value);
    }

    /// <summary>グリッド線ブラシ</summary>
    public Brush GridLineBrush
    {
        get => (Brush)GetValue(GridLineBrushProperty);
        set => SetValue(GridLineBrushProperty, value);
    }

    /// <summary>0dB 基準線ブラシ</summary>
    public Brush ZeroLineBrush
    {
        get => (Brush)GetValue(ZeroLineBrushProperty);
        set => SetValue(ZeroLineBrushProperty, value);
    }

    /// <summary>カーブ描画ブラシ</summary>
    public Brush CurveBrush
    {
        get => (Brush)GetValue(CurveBrushProperty);
        set => SetValue(CurveBrushProperty, value);
    }

    /// <summary>バイパス時カーブブラシ</summary>
    public Brush BypassCurveBrush
    {
        get => (Brush)GetValue(BypassCurveBrushProperty);
        set => SetValue(BypassCurveBrushProperty, value);
    }

    /// <summary>ゴーストカーブブラシ</summary>
    public Brush GhostCurveBrush
    {
        get => (Brush)GetValue(GhostCurveBrushProperty);
        set => SetValue(GhostCurveBrushProperty, value);
    }

    /// <summary>スペクトラムブラシ</summary>
    public Brush SpectrumBrush
    {
        get => (Brush)GetValue(SpectrumBrushProperty);
        set => SetValue(SpectrumBrushProperty, value);
    }

    /// <summary>ノード塗りつぶしブラシ</summary>
    public Brush NodeFillBrush
    {
        get => (Brush)GetValue(NodeFillBrushProperty);
        set => SetValue(NodeFillBrushProperty, value);
    }

    /// <summary>ノード枠線ブラシ</summary>
    public Brush NodeStrokeBrush
    {
        get => (Brush)GetValue(NodeStrokeBrushProperty);
        set => SetValue(NodeStrokeBrushProperty, value);
    }

    /// <summary>軸ラベル文字色ブラシ</summary>
    public Brush LabelBrush
    {
        get => (Brush)GetValue(LabelBrushProperty);
        set => SetValue(LabelBrushProperty, value);
    }

    /// <summary>
    /// EqualizerCurveControl の新しいインスタンスを初期化します
    /// </summary>
    public EqualizerCurveControl()
    {
        ClipToBounds = true;
    }

    /// <summary>
    /// 64 バンドスペクトラム振幅データを更新して再描画を要求します
    /// </summary>
    /// <param name="bars">0.0〜1.0 に正規化されたスペクトラム振幅配列</param>
    public void UpdateSpectrum(double[]? bars)
    {
        _spectrumBars = bars;
        if (IsVisible && IsSpectrumOverlayEnabled)
        {
            InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= LEFT_MARGIN + RIGHT_MARGIN + 20.0 || height <= TOP_MARGIN + BOTTOM_MARGIN + 20.0)
        {
            return;
        }

        Rect plot = GetPlotRect(width, height);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // 1. 背景
        drawingContext.DrawRoundedRectangle(PlotBackgroundBrush, null, new Rect(0, 0, width, height), 6, 6);

        // 2. グリッド線・軸ラベル
        DrawGridAndLabels(drawingContext, plot, dpi);

        // 3. スペクトラム重ね合わせ（背景半透明バー）
        if (IsSpectrumOverlayEnabled && _spectrumBars is { Length: > 0 } spectrum)
        {
            DrawSpectrumOverlay(drawingContext, plot, spectrum);
        }

        var bands = Bands;
        if (bands == null || bands.Count == 0)
        {
            return;
        }

        int count = Math.Min(bands.Count, _frequenciesWork.Length);
        for (int i = 0; i < count; i++)
        {
            _frequenciesWork[i] = bands[i].Frequency;
            _gainsWork[i] = bands[i].Gain;
        }

        // 4. A/B 非アクティブ側ゴーストカーブ（破線）
        var ghostGains = InactiveSlotGains;
        if (ghostGains != null && ghostGains.Length >= count)
        {
            DrawResponseCurve(
                drawingContext,
                plot,
                _frequenciesWork.AsSpan(0, count),
                ghostGains.AsSpan(0, count),
                GhostCurveBrush,
                thickness: 1.5,
                dashed: true,
                fillArea: false,
                opacity: 0.45);
        }

        // 5. メイン合成周波数特性カーブ
        if (IsEqualizerEnabled)
        {
            DrawResponseCurve(
                drawingContext,
                plot,
                _frequenciesWork.AsSpan(0, count),
                _gainsWork.AsSpan(0, count),
                CurveBrush,
                thickness: 2.2,
                dashed: false,
                fillArea: true,
                opacity: 1.0);
        }
        else
        {
            // バイパス時はフラット 0dB 破線＋ミュート色表示
            Span<float> flatGains = stackalloc float[count];
            DrawResponseCurve(
                drawingContext,
                plot,
                _frequenciesWork.AsSpan(0, count),
                flatGains,
                BypassCurveBrush,
                thickness: 1.8,
                dashed: true,
                fillArea: false,
                opacity: 0.75);
        }

        // 6. 制御ノード（10 点）
        DrawBandNodes(drawingContext, plot, bands, count);
    }

    private static Rect GetPlotRect(double width, double height)
    {
        return new Rect(
            LEFT_MARGIN,
            TOP_MARGIN,
            Math.Max(1.0, width - LEFT_MARGIN - RIGHT_MARGIN),
            Math.Max(1.0, height - TOP_MARGIN - BOTTOM_MARGIN));
    }

    private void DrawGridAndLabels(DrawingContext dc, Rect plot, double dpi)
    {
        var gridPen = new Pen(GridLineBrush, 1.0);
        gridPen.Freeze();
        var zeroPen = new Pen(ZeroLineBrush, 1.2);
        zeroPen.Freeze();

        // 水平 dB グリッド
        foreach (double db in GridDbValues)
        {
            double y = plot.Top + (EqualizerCurveCalculator.GainDbToNormalizedY(db) * plot.Height);
            Pen pen = Math.Abs(db) < 0.01 ? zeroPen : gridPen;
            dc.PushOpacity(Math.Abs(db) < 0.01 ? 0.65 : 0.35);
            dc.DrawLine(pen, new Point(plot.Left, y), new Point(plot.Right, y));
            dc.Pop();

            string dbLabel = db > 0 ? $"+{db:0}" : $"{db:0}";
            var ft = new FormattedText(
                dbLabel,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                LabelTypeface,
                10.0,
                LabelBrush,
                dpi);
            dc.DrawText(ft, new Point(plot.Left - ft.Width - 6.0, y - (ft.Height * 0.5)));
        }

        // 垂直周波数グリッド（10 バンド位置）
        var bands = Bands;
        if (bands == null)
        {
            return;
        }

        for (int i = 0; i < bands.Count; i++)
        {
            double nx = EqualizerCurveCalculator.FrequencyToNormalizedX(bands[i].Frequency);
            double x = plot.Left + (nx * plot.Width);
            dc.PushOpacity(0.28);
            dc.DrawLine(gridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            dc.Pop();

            var ft = new FormattedText(
                bands[i].Label,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                LabelTypeface,
                10.0,
                LabelBrush,
                dpi);
            dc.DrawText(ft, new Point(x - (ft.Width * 0.5), plot.Bottom + 4.0));
        }
    }

    private void DrawSpectrumOverlay(DrawingContext dc, Rect plot, double[] spectrum)
    {
        int barCount = spectrum.Length;
        double barStep = plot.Width / barCount;
        double barWidth = Math.Max(1.0, barStep - 1.0);

        dc.PushOpacity(0.22);
        for (int i = 0; i < barCount; i++)
        {
            double norm = Math.Clamp(spectrum[i], 0.0, 1.0);
            if (norm <= 0.005)
            {
                continue;
            }

            double barHeight = norm * plot.Height;
            double x = plot.Left + (i * barStep);
            double y = plot.Bottom - barHeight;
            dc.DrawRectangle(SpectrumBrush, null, new Rect(x, y, barWidth, barHeight));
        }

        dc.Pop();
    }

    private static void DrawResponseCurve(
        DrawingContext dc,
        Rect plot,
        ReadOnlySpan<float> frequencies,
        ReadOnlySpan<float> gainsDb,
        Brush strokeBrush,
        double thickness,
        bool dashed,
        bool fillArea,
        double opacity)
    {
        var geometry = new StreamGeometry();
        double zeroY = plot.Top + (EqualizerCurveCalculator.GainDbToNormalizedY(0.0) * plot.Height);

        using (StreamGeometryContext ctx = geometry.Open())
        {
            for (int i = 0; i <= CURVE_SAMPLE_COUNT; i++)
            {
                double nx = (double)i / CURVE_SAMPLE_COUNT;
                double freq = EqualizerCurveCalculator.NormalizedXToFrequency(nx);
                double db = EqualizerCurveCalculator.EvaluateCompositeResponseDb(freq, frequencies, gainsDb);
                double x = plot.Left + (nx * plot.Width);
                double y = plot.Top + (EqualizerCurveCalculator.GainDbToNormalizedY(db) * plot.Height);

                if (i == 0)
                {
                    ctx.BeginFigure(new Point(x, y), isFilled: false, isClosed: false);
                }
                else
                {
                    ctx.LineTo(new Point(x, y), isStroked: true, isSmoothJoin: true);
                }
            }
        }

        geometry.Freeze();

        if (fillArea)
        {
            var areaGeometry = new StreamGeometry();
            using (StreamGeometryContext ctx = areaGeometry.Open())
            {
                ctx.BeginFigure(new Point(plot.Left, zeroY), isFilled: true, isClosed: true);
                for (int i = 0; i <= CURVE_SAMPLE_COUNT; i++)
                {
                    double nx = (double)i / CURVE_SAMPLE_COUNT;
                    double freq = EqualizerCurveCalculator.NormalizedXToFrequency(nx);
                    double db = EqualizerCurveCalculator.EvaluateCompositeResponseDb(freq, frequencies, gainsDb);
                    double x = plot.Left + (nx * plot.Width);
                    double y = plot.Top + (EqualizerCurveCalculator.GainDbToNormalizedY(db) * plot.Height);
                    ctx.LineTo(new Point(x, y), isStroked: false, isSmoothJoin: true);
                }

                ctx.LineTo(new Point(plot.Right, zeroY), isStroked: false, isSmoothJoin: false);
            }

            areaGeometry.Freeze();
            dc.PushOpacity(0.14 * opacity);
            dc.DrawGeometry(strokeBrush, null, areaGeometry);
            dc.Pop();
        }

        var pen = new Pen(strokeBrush, thickness)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        if (dashed)
        {
            pen.DashStyle = DashStyles.Dash;
        }

        pen.Freeze();

        dc.PushOpacity(opacity);
        dc.DrawGeometry(null, pen, geometry);
        dc.Pop();
    }

    private void DrawBandNodes(DrawingContext dc, Rect plot, ObservableCollection<BandViewModel> bands, int count)
    {
        Brush stroke = IsEqualizerEnabled ? NodeStrokeBrush : BypassCurveBrush;
        var normalPen = new Pen(stroke, 1.8);
        normalPen.Freeze();
        var activePen = new Pen(stroke, 2.5);
        activePen.Freeze();

        double opacity = IsEqualizerEnabled ? 1.0 : 0.55;
        dc.PushOpacity(opacity);

        for (int i = 0; i < count; i++)
        {
            Point center = GetBandNodePoint(plot, bands[i]);
            bool isActive = i == _draggingBandIndex || i == _hoveredBandIndex;
            double radius = isActive ? NODE_ACTIVE_RADIUS : NODE_RADIUS;

            if (isActive)
            {
                dc.PushOpacity(0.25);
                dc.DrawEllipse(stroke, null, center, radius + 4.0, radius + 4.0);
                dc.Pop();
            }

            dc.DrawEllipse(NodeFillBrush, isActive ? activePen : normalPen, center, radius, radius);
        }

        dc.Pop();
    }

    private static Point GetBandNodePoint(Rect plot, BandViewModel band)
    {
        double nx = EqualizerCurveCalculator.FrequencyToNormalizedX(band.Frequency);
        double ny = EqualizerCurveCalculator.GainDbToNormalizedY(band.Gain);
        return new Point(plot.Left + (nx * plot.Width), plot.Top + (ny * plot.Height));
    }

    private int HitTestBandNode(Point pos)
    {
        var bands = Bands;
        if (bands == null || bands.Count == 0)
        {
            return -1;
        }

        Rect plot = GetPlotRect(ActualWidth, ActualHeight);
        int nearestIndex = -1;
        double nearestDistSq = NODE_HIT_RADIUS * NODE_HIT_RADIUS;

        for (int i = 0; i < bands.Count; i++)
        {
            Point center = GetBandNodePoint(plot, bands[i]);
            double dx = pos.X - center.X;
            double dy = pos.Y - center.Y;
            double distSq = (dx * dx) + (dy * dy);
            if (distSq <= nearestDistSq)
            {
                nearestDistSq = distSq;
                nearestIndex = i;
            }
        }

        return nearestIndex;
    }

    private void UpdateHoveredBandInfo(int bandIndex)
    {
        var bands = Bands;
        if (bands != null && bandIndex >= 0 && bandIndex < bands.Count)
        {
            var band = bands[bandIndex];
            HoveredBandInfo = $"{band.Label}Hz: {band.GainText} dB";
        }
        else
        {
            HoveredBandInfo = string.Empty;
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);

        Point pos = e.GetPosition(this);
        int hitIndex = HitTestBandNode(pos);
        if (hitIndex < 0)
        {
            return;
        }

        var bands = Bands;
        if (bands == null || hitIndex >= bands.Count)
        {
            return;
        }

        if (e.ClickCount >= 2)
        {
            bands[hitIndex].Gain = 0.0f;
            UpdateHoveredBandInfo(hitIndex);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        _draggingBandIndex = hitIndex;
        _hoveredBandIndex = hitIndex;
        CaptureMouse();
        Cursor = Cursors.SizeNS;
        UpdateHoveredBandInfo(hitIndex);
        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        Point pos = e.GetPosition(this);
        var bands = Bands;
        if (_draggingBandIndex >= 0 && bands != null && _draggingBandIndex < bands.Count)
        {
            Rect plot = GetPlotRect(ActualWidth, ActualHeight);
            double ny = (pos.Y - plot.Top) / plot.Height;
            float newGain = EqualizerCurveCalculator.NormalizedYToBandGainDb(ny);
            bands[_draggingBandIndex].Gain = newGain;
            UpdateHoveredBandInfo(_draggingBandIndex);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        int hitIndex = HitTestBandNode(pos);
        if (hitIndex != _hoveredBandIndex)
        {
            _hoveredBandIndex = hitIndex;
            Cursor = hitIndex >= 0 ? Cursors.SizeNS : Cursors.Arrow;
            UpdateHoveredBandInfo(hitIndex);
            InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        EndDrag();
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        EndDrag();
    }

    /// <inheritdoc/>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_draggingBandIndex < 0 && _hoveredBandIndex >= 0)
        {
            _hoveredBandIndex = -1;
            Cursor = Cursors.Arrow;
            HoveredBandInfo = string.Empty;
            InvalidateVisual();
        }
    }

    private void EndDrag()
    {
        if (_draggingBandIndex < 0)
        {
            return;
        }

        _draggingBandIndex = -1;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        Cursor = _hoveredBandIndex >= 0 ? Cursors.SizeNS : Cursors.Arrow;
        InvalidateVisual();
    }
}
