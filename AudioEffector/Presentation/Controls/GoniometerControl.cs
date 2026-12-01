using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AudioEffector.Presentation.Controls;

/// <summary>
/// ステレオ L/R 波形からリサージュ図形（ゴニオメーター／ベクトルスコープ）を
/// WriteableBitmap 残像処理で軽量描画するカスタムコントロール
/// </summary>
public class GoniometerControl : FrameworkElement
{
    private const int BitmapSize = 96;
    private const int Stride = BitmapSize * 4;
    private const float InvSqrt2 = 0.70710678f;

    private static readonly Typeface LabelTypeface = new("Segoe UI");
    private static readonly Pen OuterPen = CreateFrozenPen(Color.FromArgb(52, 203, 213, 225), 0.75);
    private static readonly Pen GridPen = CreateFrozenPen(Color.FromArgb(36, 203, 213, 225), 0.6);
    private static readonly SolidColorBrush BgBrush = CreateFrozenBrush(Color.FromArgb(110, 6, 10, 18));
    private static readonly SolidColorBrush LabelBrush = CreateFrozenBrush(Color.FromArgb(165, 203, 213, 225));
    private static readonly Color DefaultAccentColor = Color.FromRgb(56, 189, 248);

    private WriteableBitmap? _bitmap;
    private byte[]? _pixels;
    private Color _cachedAccentColor = DefaultAccentColor;
    private double _cachedTextDpi = -1.0;
    private FormattedText? _labelL;
    private FormattedText? _labelR;
    private FormattedText? _labelM;
    private FormattedText? _labelS;

    /// <summary>
    /// 左チャネル波形配列の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty LeftSamplesProperty =
        DependencyProperty.Register(
            nameof(LeftSamples),
            typeof(float[]),
            typeof(GoniometerControl),
            new FrameworkPropertyMetadata(null));

    /// <summary>
    /// 右チャネル波形配列の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty RightSamplesProperty =
        DependencyProperty.Register(
            nameof(RightSamples),
            typeof(float[]),
            typeof(GoniometerControl),
            new FrameworkPropertyMetadata(null));

    /// <summary>
    /// 再生中状態の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty IsPlayingProperty =
        DependencyProperty.Register(
            nameof(IsPlaying),
            typeof(bool),
            typeof(GoniometerControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// アクセント色ブラシの依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty AccentBrushProperty =
        DependencyProperty.Register(
            nameof(AccentBrush),
            typeof(Brush),
            typeof(GoniometerControl),
            new FrameworkPropertyMetadata(null, OnAccentBrushChanged));

    /// <summary>
    /// フレーム更新リビジョン番号の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty FrameRevisionProperty =
        DependencyProperty.Register(
            nameof(FrameRevision),
            typeof(int),
            typeof(GoniometerControl),
            new FrameworkPropertyMetadata(0, OnFrameRevisionChanged));

    /// <summary>
    /// リセットリビジョン番号の依存関係プロパティ
    /// </summary>
    public static readonly DependencyProperty ResetRevisionProperty =
        DependencyProperty.Register(
            nameof(ResetRevision),
            typeof(int),
            typeof(GoniometerControl),
            new FrameworkPropertyMetadata(0, OnResetRevisionChanged));

    /// <summary>
    /// 左チャネル波形配列
    /// </summary>
    public float[]? LeftSamples
    {
        get => (float[]?)GetValue(LeftSamplesProperty);
        set => SetValue(LeftSamplesProperty, value);
    }

    /// <summary>
    /// 右チャネル波形配列
    /// </summary>
    public float[]? RightSamples
    {
        get => (float[]?)GetValue(RightSamplesProperty);
        set => SetValue(RightSamplesProperty, value);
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
    /// アクセント色ブラシ
    /// </summary>
    public Brush? AccentBrush
    {
        get => (Brush?)GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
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
    /// リセットリビジョン番号
    /// </summary>
    public int ResetRevision
    {
        get => (int)GetValue(ResetRevisionProperty);
        set => SetValue(ResetRevisionProperty, value);
    }

    private static void OnAccentBrushChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is GoniometerControl control)
        {
            control._cachedAccentColor = ExtractAccentColor(e.NewValue as Brush);
        }
    }

    private static void OnFrameRevisionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is GoniometerControl control)
        {
            if (control.IsPlaying)
            {
                control.PlotSamples(control.LeftSamples, control.RightSamples);
            }

            control.InvalidateVisual();
        }
    }

    private static void OnResetRevisionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is GoniometerControl control)
        {
            control.ClearBitmap();
            control.InvalidateVisual();
        }
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 16.0)
        {
            return;
        }

        double offsetX = (ActualWidth - size) * 0.5;
        double offsetY = (ActualHeight - size) * 0.5;
        double cx = offsetX + (size * 0.5);
        double cy = offsetY + (size * 0.5);
        double radius = (size * 0.5) - 2.0;

        // 背景円およびグリッド（縦横中心線＋±45° L/R 軸）
        drawingContext.DrawEllipse(BgBrush, OuterPen, new Point(cx, cy), radius, radius);
        drawingContext.DrawLine(GridPen, new Point(cx, offsetY + 2.0), new Point(cx, offsetY + size - 2.0));
        drawingContext.DrawLine(GridPen, new Point(offsetX + 2.0, cy), new Point(offsetX + size - 2.0, cy));

        double diag = radius * InvSqrt2;
        drawingContext.DrawLine(GridPen, new Point(cx - diag, cy - diag), new Point(cx + diag, cy + diag));
        drawingContext.DrawLine(GridPen, new Point(cx + diag, cy - diag), new Point(cx - diag, cy + diag));

        if (IsPlaying)
        {
            EnsureBitmap();
            if (_bitmap is not null)
            {
                drawingContext.DrawImage(_bitmap, new Rect(offsetX, offsetY, size, size));
            }
        }

        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        EnsureLabels(pixelsPerDip);

        drawingContext.DrawText(_labelL!, new Point(offsetX + 4.0, offsetY + 2.0));
        drawingContext.DrawText(_labelR!, new Point(offsetX + size - _labelR!.Width - 4.0, offsetY + 2.0));
        drawingContext.DrawText(_labelM!, new Point(cx - (_labelM!.Width * 0.5), offsetY + 1.0));
        drawingContext.DrawText(_labelS!, new Point(offsetX + size - _labelS!.Width - 3.0, cy - (_labelS!.Height * 0.5)));
    }

    private void EnsureBitmap()
    {
        if (_bitmap is not null)
        {
            return;
        }

        _bitmap = new WriteableBitmap(BitmapSize, BitmapSize, 96, 96, PixelFormats.Bgra32, null);
        _pixels = new byte[Stride * BitmapSize];
    }

    private void PlotSamples(float[]? left, float[]? right)
    {
        EnsureBitmap();
        if (_bitmap is null || _pixels is null)
        {
            return;
        }

        // 残像減衰（約 74% 保持）
        for (int i = 3; i < _pixels.Length; i += 4)
        {
            byte a = _pixels[i];
            if (a > 0)
            {
                byte decayed = (byte)((a * 190) >> 8);
                _pixels[i] = decayed < 6 ? (byte)0 : decayed;
            }
        }

        if (left is not null && right is not null)
        {
            int count = Math.Min(left.Length, right.Length);
            int step = count > 512 ? 2 : 1;
            const float half = (BitmapSize - 1) * 0.5f;
            const float scale = half * 0.88f;

            byte rCol = _cachedAccentColor.R;
            byte gCol = _cachedAccentColor.G;
            byte bCol = _cachedAccentColor.B;

            for (int i = 0; i < count; i += step)
            {
                float l = left[i];
                float r = right[i];
                if (!float.IsFinite(l) || !float.IsFinite(r))
                {
                    continue;
                }

                // 縦軸 = Mid (L+R)/√2、横軸 = Side (R-L)/√2（Lのみ左上 -45°、Rのみ右上 +45°、同相は縦一直線）
                float mid = (l + r) * InvSqrt2;
                float side = (r - l) * InvSqrt2;

                int px = (int)MathF.Round(half + (side * scale));
                int py = (int)MathF.Round(half - (mid * scale));
                if ((uint)px >= BitmapSize || (uint)py >= BitmapSize)
                {
                    continue;
                }

                int idx = (py * Stride) + (px * 4);
                _pixels[idx] = bCol;
                _pixels[idx + 1] = gCol;
                _pixels[idx + 2] = rCol;
                int newAlpha = _pixels[idx + 3] + 140;
                _pixels[idx + 3] = (byte)(newAlpha > 255 ? 255 : newAlpha);
            }
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, BitmapSize, BitmapSize), _pixels, Stride, 0);
    }

    private void ClearBitmap()
    {
        if (_bitmap is null || _pixels is null)
        {
            return;
        }

        Array.Clear(_pixels, 0, _pixels.Length);
        _bitmap.WritePixels(new Int32Rect(0, 0, BitmapSize, BitmapSize), _pixels, Stride, 0);
    }

    private void EnsureLabels(double pixelsPerDip)
    {
        if (_labelL is not null && Math.Abs(_cachedTextDpi - pixelsPerDip) < 1e-4)
        {
            return;
        }

        _cachedTextDpi = pixelsPerDip;
        _labelL = CreateLabel("L", pixelsPerDip);
        _labelR = CreateLabel("R", pixelsPerDip);
        _labelM = CreateLabel("M", pixelsPerDip);
        _labelS = CreateLabel("S", pixelsPerDip);
    }

    private static FormattedText CreateLabel(string text, double pixelsPerDip)
    {
        return new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            LabelTypeface,
            7.5,
            LabelBrush,
            pixelsPerDip);
    }

    private static Color ExtractAccentColor(Brush? brush)
    {
        if (brush is SolidColorBrush solid)
        {
            return solid.Color;
        }

        if (brush is GradientBrush gradient && gradient.GradientStops.Count > 0)
        {
            return gradient.GradientStops[0].Color;
        }

        return DefaultAccentColor;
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
